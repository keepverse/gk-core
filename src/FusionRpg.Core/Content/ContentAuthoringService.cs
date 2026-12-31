using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// ContentAuthoringPort (blueprint `authoring-service.ts`): JSON-Pointer edits
/// over the pack documents tree; preview validates and digests the draft,
/// apply requires the preview digest and commits a new patch snapshot.
/// </summary>
public sealed class ContentAuthoringService : ContentAuthoringPort
{
    readonly ContentStore _store;
    readonly MutationLedger _ledger;

    public ContentAuthoringService(ContentStore store, MutationLedger ledger)
    {
        _store = store;
        _ledger = ledger;
    }

    sealed record EditComputation(ContentEditPreview Preview, ContentPackSnapshot NextSnapshot);

    public Task<ReadResult<ContentEditPreview>> PreviewEditAsync(ContentEditPlan plan, OperationContext context)
    {
        var computed = ComputeEditPlan(_store, plan);
        return Task.FromResult(computed.Ok
            ? ReadResult<ContentEditPreview>.Success(computed.Value!.Preview)
            : ReadResult<ContentEditPreview>.Refused(computed.Refusal!));
    }

    public Task<MutationResult<ContentPackPin>> ApplyEditAsync(ContentEditPlan plan, string previewDigest, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(context.RequestId))
        {
            return Task.FromResult(MutationResult<ContentPackPin>.Refused(new Refusal(
                "invalid_context", "applyEdit requires OperationContext with a non-empty requestId."), null));
        }
        if (string.IsNullOrWhiteSpace(previewDigest))
        {
            return Task.FromResult(MutationResult<ContentPackPin>.Refused(new Refusal(
                "invalid_preview_digest",
                "applyEdit requires the previewDigest returned by previewEdit for this exact plan."), null));
        }

        var intentHash = MutationLedger.MutationIntentHash("applyEdit", new JsonObject
        {
            ["plan"] = PlanNode(plan),
            ["previewDigest"] = previewDigest,
        });
        var inspected = _ledger.Inspect<ContentPackPin>(context.RequestId, "applyEdit", intentHash);
        if (inspected is LedgerInspect<ContentPackPin>.Replay replay)
            return Task.FromResult(MutationResult<ContentPackPin>.Replayed(replay.Value, replay.Receipt));
        if (inspected is LedgerInspect<ContentPackPin>.Conflict conflict)
        {
            return Task.FromResult(MutationResult<ContentPackPin>.Refused(new Refusal(
                "idempotency_conflict",
                $"requestId \"{context.RequestId}\" was already used for a different authoring intent.",
                new Dictionary<string, JsonNode?> { ["requestId"] = JsonValue.Create(context.RequestId) }),
                conflict.Receipt));
        }

        var computed = ComputeEditPlan(_store, plan);
        if (!computed.Ok) return Task.FromResult(MutationResult<ContentPackPin>.Refused(computed.Refusal!, null));
        if (computed.Value!.Preview.PreviewDigest != previewDigest)
        {
            return Task.FromResult(MutationResult<ContentPackPin>.Refused(new Refusal(
                "preview_digest_mismatch",
                "previewDigest does not match the current pack/base digest and edit plan. Re-run previewEdit and apply with the returned digest.",
                new Dictionary<string, JsonNode?>
                {
                    ["expected"] = JsonValue.Create(computed.Value.Preview.PreviewDigest),
                    ["actual"] = JsonValue.Create(previewDigest),
                    ["baseDigest"] = JsonValue.Create(computed.Value.Preview.BaseDigest),
                }), null));
        }

        var snapshot = computed.Value.NextSnapshot;
        _store.CommitSnapshot(snapshot);
        var pin = ContentModel.SnapshotPin(snapshot);
        var recorded = _ledger.Record(context.RequestId, "applyEdit", intentHash, pin);
        return Task.FromResult(MutationResult<ContentPackPin>.Committed(recorded.Value, recorded.Receipt));
    }

    /// <summary>Reverts the last applied edit snapshot (additive, not part of the port).</summary>
    public Task<MutationResult<ContentPackPin>> UndoLastEditAsync(OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(context.RequestId))
        {
            return Task.FromResult(MutationResult<ContentPackPin>.Refused(new Refusal(
                "invalid_context", "undoLastEdit requires OperationContext with a non-empty requestId."), null));
        }
        var intentHash = MutationLedger.MutationIntentHash("undoLastEdit", new JsonObject());
        var inspected = _ledger.Inspect<ContentPackPin>(context.RequestId, "undoLastEdit", intentHash);
        if (inspected is LedgerInspect<ContentPackPin>.Replay replay)
            return Task.FromResult(MutationResult<ContentPackPin>.Replayed(replay.Value, replay.Receipt));
        if (inspected is LedgerInspect<ContentPackPin>.Conflict conflict)
        {
            return Task.FromResult(MutationResult<ContentPackPin>.Refused(new Refusal(
                "idempotency_conflict",
                $"requestId \"{context.RequestId}\" was already used for a different authoring intent.",
                new Dictionary<string, JsonNode?> { ["requestId"] = JsonValue.Create(context.RequestId) }),
                conflict.Receipt));
        }

        var restored = _store.UndoLastSnapshot();
        if (restored is null)
        {
            var current = _store.CurrentSnapshot;
            return Task.FromResult(MutationResult<ContentPackPin>.Refused(new Refusal(
                "nothing_to_undo",
                "No applied authoring snapshot is available to undo; the store is at its base pack snapshot.",
                new Dictionary<string, JsonNode?>
                {
                    ["packId"] = JsonValue.Create(current.Id),
                    ["version"] = JsonValue.Create(current.Version),
                }), null));
        }
        var pin = ContentModel.SnapshotPin(restored);
        var recorded = _ledger.Record(context.RequestId, "undoLastEdit", intentHash, pin);
        return Task.FromResult(MutationResult<ContentPackPin>.Committed(recorded.Value, recorded.Receipt));
    }

    static JsonObject PlanNode(ContentEditPlan plan)
    {
        var edits = new JsonArray();
        foreach (var edit in plan.Edits)
        {
            var node = new JsonObject { ["op"] = edit.Op, ["path"] = edit.Path };
            if (edit.Value is not null) node["value"] = CanonicalJson.DeepClone(edit.Value);
            edits.Add(node);
        }
        return new JsonObject
        {
            ["packPin"] = new JsonObject
            {
                ["id"] = plan.PackPin.Id,
                ["version"] = plan.PackPin.Version,
                ["digest"] = plan.PackPin.Digest,
                ["integrity"] = plan.PackPin.Integrity is null ? null : JsonValue.Create(plan.PackPin.Integrity),
            },
            ["baseDigest"] = plan.BaseDigest,
            ["edits"] = edits,
        };
    }

    static ReadResult<EditComputation> ComputeEditPlan(ContentStore store, ContentEditPlan plan)
    {
        if (plan.Edits is null)
        {
            return ReadResult<EditComputation>.Refused(new Refusal(
                "invalid_edit_plan", "ContentEditPlan.edits must be an array of ContentEdit objects."));
        }
        if (string.IsNullOrWhiteSpace(plan.BaseDigest))
        {
            return ReadResult<EditComputation>.Refused(new Refusal(
                "invalid_edit_plan", "ContentEditPlan.baseDigest is required."));
        }
        var pinCheck = ValidatePlanPin(store, plan.PackPin, plan.BaseDigest);
        if (!pinCheck.Ok) return ReadResult<EditComputation>.Refused(pinCheck.Refusal!);
        var baseSnapshot = pinCheck.Value!;

        var editable = ContentModel.EditableRecordsOf(baseSnapshot);
        var changedPaths = new List<string>();
        var changedDocKeys = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < plan.Edits.Count; index++)
        {
            var applied = ApplyOneEdit(editable, plan.Edits[index], index);
            if (!applied.Ok) return ReadResult<EditComputation>.Refused(applied.Refusal!);
            changedPaths.Add(applied.Value!.Path);
            changedDocKeys.Add(applied.Value.DocKey);
        }

        var nextSnapshot = ContentModel.BuildSnapshot(new SnapshotBuildInput(
            baseSnapshot.SchemaVersion,
            baseSnapshot.Id,
            ContentModel.BumpPatchVersion(baseSnapshot.Version),
            baseSnapshot.License,
            baseSnapshot.Provenance,
            ContentModel.StoredDocumentsFromEditable(
                editable.ToDictionary(
                    kv => kv.Key,
                    kv => (IReadOnlyDictionary<string, EditableDocumentRecord>)kv.Value,
                    StringComparer.Ordinal))));

        var schemaErrors = new List<string>();
        foreach (var key in changedDocKeys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!nextSnapshot.Documents.TryGetValue(key, out var doc)) continue;
            schemaErrors.AddRange(ContentValidation.ValidateDocument(doc.Kind, doc.Id, doc.Data));
        }
        if (schemaErrors.Count > 0)
        {
            var diagnostics = new JsonArray();
            foreach (var error in schemaErrors) diagnostics.Add(error);
            return ReadResult<EditComputation>.Refused(new Refusal(
                "invalid_content_document",
                $"Edited content is invalid: {schemaErrors[0]}. Fix the edit value or path and preview again.",
                new Dictionary<string, JsonNode?> { ["diagnostics"] = diagnostics }));
        }

        var diagnosticsList = CollectDraftDiagnostics(nextSnapshot, changedDocKeys);
        return ReadResult<EditComputation>.Success(new EditComputation(
            new ContentEditPreview(baseSnapshot.Digest, nextSnapshot.Digest, changedPaths, diagnosticsList),
            nextSnapshot));
    }

    static ReadResult<ContentPackSnapshot> ValidatePlanPin(ContentStore store, ContentPackPin pin, string baseDigest)
    {
        if (string.IsNullOrWhiteSpace(pin.Id) || string.IsNullOrWhiteSpace(pin.Version) || string.IsNullOrWhiteSpace(pin.Digest))
        {
            return ReadResult<ContentPackSnapshot>.Refused(new Refusal(
                "invalid_pack_pin",
                "ContentEditPlan.packPin must have non-empty id, version and digest (optional integrity)."));
        }
        var current = store.CurrentSnapshot;
        if (pin.Id != current.Id || pin.Version != current.Version)
        {
            return ReadResult<ContentPackSnapshot>.Refused(new Refusal(
                "pack_pin_mismatch",
                $"Edit plan targets pack \"{pin.Id}\" {pin.Version}, but the editable snapshot is \"{current.Id}\" {current.Version}. Rebuild the plan from the current pin.",
                new Dictionary<string, JsonNode?>
                {
                    ["currentVersion"] = JsonValue.Create(current.Version),
                    ["planVersion"] = JsonValue.Create(pin.Version),
                }));
        }
        if (pin.Digest != current.Digest)
        {
            return ReadResult<ContentPackSnapshot>.Refused(new Refusal(
                "pack_pin_mismatch",
                "Edit plan packPin digest does not match the current editable snapshot.",
                ContentStore.ContentResultDetails(("expected", current.Digest), ("actual", pin.Digest))));
        }
        if (pin.Integrity is not null && pin.Integrity != current.Integrity)
        {
            return ReadResult<ContentPackSnapshot>.Refused(new Refusal(
                "pack_pin_mismatch",
                "Edit plan packPin integrity does not match the current editable snapshot.",
                ContentStore.ContentResultDetails(("expected", current.Integrity), ("actual", pin.Integrity))));
        }
        if (baseDigest != current.Digest)
        {
            return ReadResult<ContentPackSnapshot>.Refused(new Refusal(
                "digest_mismatch",
                "ContentEditPlan.baseDigest does not match the current pack digest; re-read the pack pin before previewing edits.",
                ContentStore.ContentResultDetails(("expected", current.Digest), ("actual", baseDigest))));
        }
        return ReadResult<ContentPackSnapshot>.Success(current);
    }

    sealed record AppliedEdit(string Path, string DocKey);

    static ReadResult<AppliedEdit> ApplyOneEdit(
        Dictionary<string, Dictionary<string, EditableDocumentRecord>> editable, ContentEdit edit, int index)
    {
        ReadResult<AppliedEdit> Refuse(string code, string message, Dictionary<string, JsonNode?>? details = null) =>
            ReadResult<AppliedEdit>.Refused(new Refusal(code, message, details));

        Dictionary<string, JsonNode?> IndexPath(string path) => new()
        {
            ["index"] = JsonValue.Create(index),
            ["path"] = JsonValue.Create(path),
        };

        if (edit.Op is not ("add" or "replace" or "remove"))
        {
            return Refuse("invalid_content_edit",
                $"Edit at index {index} has unsupported op \"{edit.Op}\"; use add, replace or remove.",
                new Dictionary<string, JsonNode?> { ["index"] = JsonValue.Create(index) });
        }
        if (string.IsNullOrWhiteSpace(edit.Path))
        {
            return Refuse("invalid_content_edit",
                $"Edit at index {index} needs a non-empty JSON Pointer path.",
                new Dictionary<string, JsonNode?> { ["index"] = JsonValue.Create(index) });
        }
        if (edit.Op != "remove" && edit.Value is null)
        {
            return Refuse("invalid_content_edit",
                $"Edit {edit.Op} at \"{edit.Path}\" requires a value.", IndexPath(edit.Path));
        }
        if (edit.Op != "remove" && edit.Value is not null && !ContentGuards.IsJsonValue(edit.Value))
        {
            return Refuse("invalid_content_edit",
                $"Edit {edit.Op} at \"{edit.Path}\" value must be a JSON value (no undefined/functions/NaN).",
                IndexPath(edit.Path));
        }

        var tokens = ParsePointer(edit.Path);
        if (tokens is null || tokens.Length < 3 || tokens[0] != "documents")
        {
            return Refuse("invalid_edit_path",
                $"Edit path \"{edit.Path}\" must target /documents/<kind>/<id>[/data/...] using JSON Pointer escaping.",
                new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
        }
        var kind = tokens[1];
        var id = tokens[2];
        if (!ContentKinds.IsContentKind(kind))
        {
            return Refuse("unknown_content_kind",
                $"Edit path \"{edit.Path}\" names unknown content kind \"{kind}\".",
                new Dictionary<string, JsonNode?>
                {
                    ["path"] = JsonValue.Create(edit.Path),
                    ["kind"] = JsonValue.Create(kind),
                });
        }
        if (id.Length == 0 || id.Contains('/'))
        {
            return Refuse("invalid_edit_path",
                $"Edit path \"{edit.Path}\" has an invalid document id.",
                new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
        }

        var docKey = $"{kind}/{id}";
        var docRest = tokens.Skip(3).ToArray();
        var value = edit.Value is null ? null : CanonicalJson.DeepClone(edit.Value);

        if (docRest.Length == 0)
        {
            var whole = ApplyWholeDocument(editable, kind, id, edit.Op, value);
            return whole.Ok
                ? ReadResult<AppliedEdit>.Success(new AppliedEdit(edit.Path, docKey))
                : ReadResult<AppliedEdit>.Refused(whole.Refusal!);
        }

        if (!editable.TryGetValue(kind, out var byKind) || !byKind.TryGetValue(id, out var targetDoc))
        {
            return Refuse("edit_path_not_found",
                $"Edit path \"{edit.Path}\" targets missing document {kind}/{id}. Add the whole document first (op add at /documents/{kind}/{id}).",
                IndexPath(edit.Path));
        }

        var field = docRest[0];
        if (field is "title" or "schemaVersion")
        {
            if (docRest.Length != 1)
            {
                return Refuse("invalid_edit_path",
                    $"Edit path \"{edit.Path}\" cannot descend below {field}.",
                    new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
            }
            if (field == "title")
            {
                if (edit.Op == "remove")
                {
                    byKind[id] = targetDoc with { Title = null };
                }
                else
                {
                    var title = value is not null && CanonicalJson.KindOfPublic(value) == System.Text.Json.JsonValueKind.String ? value.GetValue<string>() : null;
                    if (string.IsNullOrWhiteSpace(title))
                    {
                        return Refuse("invalid_content_edit",
                            $"title at \"{edit.Path}\" must be a non-empty string.",
                            new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
                    }
                    byKind[id] = targetDoc with { Title = title };
                }
            }
            else
            {
                if (edit.Op == "remove")
                {
                    return Refuse("invalid_edit_path",
                        $"schemaVersion cannot be removed at \"{edit.Path}\".",
                        new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
                }
                if (!ContentGuards.IsPositiveInteger(value))
                {
                    return Refuse("invalid_content_edit",
                        $"schemaVersion at \"{edit.Path}\" must be a positive integer.",
                        new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
                }
                byKind[id] = targetDoc with { SchemaVersion = (int)ContentGuards.FiniteNumber(value)!.Value };
            }
            return ReadResult<AppliedEdit>.Success(new AppliedEdit(edit.Path, docKey));
        }

        if (field != "data")
        {
            return Refuse("invalid_edit_path",
                $"Edit path \"{edit.Path}\" must target title, schemaVersion or data under /documents/{kind}/{id}.",
                new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
        }

        if (docRest.Length == 1)
        {
            if (edit.Op == "remove")
            {
                return Refuse("invalid_edit_path",
                    $"Document data cannot be removed at \"{edit.Path}\"; remove the whole document instead.",
                    new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
            }
            if (value is not JsonObject)
            {
                return Refuse("invalid_content_edit",
                    $"Document data at \"{edit.Path}\" must be a JSON object.",
                    new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
            }
            byKind[id] = targetDoc with { Data = value };
            return ReadResult<AppliedEdit>.Success(new AppliedEdit(edit.Path, docKey));
        }

        var patched = ApplyJsonPatch(targetDoc.Data, docRest.Skip(1).ToArray(), edit.Op, value);
        if (!patched.Ok)
        {
            return Refuse(patched.Code!, patched.Message!,
                new Dictionary<string, JsonNode?> { ["path"] = JsonValue.Create(edit.Path) });
        }
        byKind[id] = targetDoc with { Data = patched.Value };
        return ReadResult<AppliedEdit>.Success(new AppliedEdit(edit.Path, docKey));
    }

    static ReadResult<bool> ApplyWholeDocument(
        Dictionary<string, Dictionary<string, EditableDocumentRecord>> editable,
        string kind, string id, string op, JsonNode? value)
    {
        ReadResult<bool> Refuse(string code, string message) =>
            ReadResult<bool>.Refused(new Refusal(code, message));

        if (!editable.TryGetValue(kind, out var byKind))
        {
            byKind = new Dictionary<string, EditableDocumentRecord>(StringComparer.Ordinal);
            editable[kind] = byKind;
        }
        var exists = byKind.ContainsKey(id);
        if (op == "remove")
        {
            if (!exists) return Refuse("edit_path_not_found", $"Cannot remove missing document {kind}/{id}.");
            byKind.Remove(id);
            return ReadResult<bool>.Success(true);
        }
        if (op == "replace" && !exists)
            return Refuse("edit_path_not_found", $"Cannot replace missing document {kind}/{id}; use op add to create it.");
        if (value is not JsonObject record || record["data"] is not JsonObject)
        {
            return Refuse("invalid_content_edit",
                $"Whole document edit for {kind}/{id} requires an object value {{ title?, schemaVersion?, data: {{...}} }}.");
        }
        var title = record["title"] is not null && CanonicalJson.KindOfPublic(record["title"]) == System.Text.Json.JsonValueKind.String ? record["title"]!.GetValue<string>() : null;
        if (record["title"] is not null && string.IsNullOrWhiteSpace(title))
            return Refuse("invalid_content_edit", $"Whole document edit for {kind}/{id} title must be a non-empty string.");
        var schemaVersionNode = record["schemaVersion"];
        if (schemaVersionNode is not null && !ContentGuards.IsPositiveInteger(schemaVersionNode))
            return Refuse("invalid_content_edit", $"Whole document edit for {kind}/{id} schemaVersion must be a positive integer.");

        byKind[id] = new EditableDocumentRecord(
            schemaVersionNode is null ? 1 : (int)ContentGuards.FiniteNumber(schemaVersionNode)!.Value,
            CanonicalJson.DeepClone(record["data"]),
            title);
        return ReadResult<bool>.Success(true);
    }

    sealed record PatchResult(bool Ok, JsonNode? Value, string? Code, string? Message)
    {
        public static PatchResult Done(JsonNode? value) => new(true, value, null, null);
        public static PatchResult Failed(string code, string message) => new(false, null, code, message);
    }

    static PatchResult ApplyJsonPatch(JsonNode? root, string[] tokens, string op, JsonNode? value)
    {
        if (tokens.Length == 0)
        {
            if (op == "remove") return PatchResult.Failed("invalid_edit_path", "Cannot remove the document data root.");
            return PatchResult.Done(value);
        }

        JsonNode? current = root;
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            var token = tokens[i];
            if (current is JsonArray arr)
            {
                var index = ParseArrayIndex(token, arr.Count, allowAppend: false);
                if (index is null) return PatchResult.Failed("edit_path_not_found", $"Array index \"{token}\" is out of range or invalid.");
                if (index.Value >= arr.Count) return PatchResult.Failed("edit_path_not_found", $"Array index \"{token}\" not found.");
                current = arr[index.Value];
            }
            else if (current is JsonObject obj)
            {
                if (!obj.ContainsKey(token)) return PatchResult.Failed("edit_path_not_found", $"Path segment \"{token}\" does not exist.");
                current = obj[token];
            }
            else
            {
                return PatchResult.Failed("edit_path_not_found", $"Cannot descend into non-container value at \"{token}\".");
            }
        }

        var last = tokens[^1];
        if (current is JsonArray array)
        {
            if (op == "add" && last == "-")
            {
                array.Add(value is null ? null : CanonicalJson.DeepClone(value));
                return PatchResult.Done(root);
            }
            var index = ParseArrayIndex(last, array.Count, allowAppend: op == "add");
            if (index is null)
                return PatchResult.Failed("edit_path_not_found", $"Array index \"{last}\" is out of range for {op}.");
            if (op == "add") array.Insert(index.Value, value is null ? null : CanonicalJson.DeepClone(value));
            else if (op == "replace") array[index.Value] = value is null ? null : CanonicalJson.DeepClone(value);
            else array.RemoveAt(index.Value);
            return PatchResult.Done(root);
        }
        if (current is not JsonObject mutable)
            return PatchResult.Failed("edit_path_not_found", $"Cannot apply {op} to non-container value.");

        var exists = mutable.ContainsKey(last);
        if (op == "remove")
        {
            if (!exists) return PatchResult.Failed("edit_path_not_found", $"Path segment \"{last}\" does not exist.");
            mutable.Remove(last);
            return PatchResult.Done(root);
        }
        if (op == "replace" && !exists)
            return PatchResult.Failed("edit_path_not_found", $"Cannot replace missing path segment \"{last}\".");
        mutable[last] = value is null ? null : CanonicalJson.DeepClone(value);
        return PatchResult.Done(root);
    }

    static int? ParseArrayIndex(string token, int length, bool allowAppend)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(token, "^(0|[1-9]\\d*)$")) return null;
        if (!int.TryParse(token, out var index) || index < 0) return null;
        return allowAppend ? (index <= length ? index : null) : (index < length ? index : null);
    }

    static string[]? ParsePointer(string path)
    {
        if (!path.StartsWith('/')) return null;
        return path[1..].Split('/').Select(token => token.Replace("~1", "/").Replace("~0", "~")).ToArray();
    }

    static IReadOnlyList<string> CollectDraftDiagnostics(ContentPackSnapshot snapshot, HashSet<string> changedDocKeys)
    {
        var diagnostics = new SortedSet<string>(StringComparer.Ordinal);
        var keys = snapshot.Documents.Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var doc in snapshot.Documents.Values)
        {
            foreach (var warning in ContentValidation.CollectUnresolvedRefs(keys, doc.Kind, doc.Id, doc.Data))
                diagnostics.Add(warning);
        }
        foreach (var key in changedDocKeys)
        {
            if (!snapshot.Documents.ContainsKey(key))
                diagnostics.Add($"removed document {key.Replace("/", ":")}");
        }
        return diagnostics.ToArray();
    }
}
