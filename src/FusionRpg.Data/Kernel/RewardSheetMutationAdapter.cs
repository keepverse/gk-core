using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Core.GameFlow;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// W11 T11.5c canonical reward mutation adapter consuming stored
/// rewardApplication grants: XP through RpgStore AwardUniqueActorXp, currency
/// and item grants through canonical CharacterCarriedInventoryStore stacks;
/// flags recorded in the application marker. Target party/character actors come
/// from the canonical GameFlow chat session party. Idempotent marker in
/// DataKernel prevents double grant on gateway replay.
/// </summary>
public sealed class RewardSheetMutationAdapter : RewardSheetMutationPort
{
    public const string Owner = "rpg";
    public const string MarkerKind = "rewardSheetApplication";
    public const string FlagKind = "rewardFlag";
    public const int MarkerSchemaVersion = 1;

    readonly DataKernel _kernel;
    readonly RpgStore _store;
    readonly GameFlowStore _flow;
    readonly CharacterCarriedInventoryStore _inventory;

    public RewardSheetMutationAdapter(
        DataKernel kernel, RpgStore store, GameFlowStore flow, CharacterCarriedInventoryStore inventory)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        if (_kernel.ListKinds().All(k => k.Kind != MarkerKind))
            _kernel.RegisterKind(new KindDefinition(MarkerKind, Owner, MarkerSchemaVersion, (data, _) => ValidateMarker(data)));
        if (_kernel.ListKinds().All(k => k.Kind != FlagKind))
            _kernel.RegisterKind(new KindDefinition(FlagKind, Owner, MarkerSchemaVersion, (data, _) =>
                data is JsonObject o && o["key"] is JsonValue kv && kv.TryGetValue<string>(out var key) && !string.IsNullOrWhiteSpace(key)
                    ? null : new[] { "reward flag payload requires key" }));
    }

    static IReadOnlyList<string>? ValidateMarker(JsonNode? node)
    {
        if (node is not JsonObject o) return new[] { "reward sheet marker must be an object" };
        var issues = new List<string>();
        if (o["encounterId"] is not JsonValue ev || !ev.TryGetValue<string>(out var id) || string.IsNullOrWhiteSpace(id))
            issues.Add("encounterId is required");
        if (o["rewardDigest"] is not JsonValue dv || !dv.TryGetValue<string>(out var d) || string.IsNullOrWhiteSpace(d))
            issues.Add("rewardDigest is required");
        if (o["appliedCharacterIds"] is not JsonArray) issues.Add("appliedCharacterIds must be an array");
        return issues.Count == 0 ? null : issues;
    }

    List<string> ResolveActors(string encounterId, OperationContext context, out Refusal? refusal)
    {
        refusal = null;
        var encounter = _flow.GetState().Encounters.TryGetValue(encounterId, out var e) ? e : null;
        var sessionId = encounter?.ChatSessionId ?? context.ChatSessionId;
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            refusal = new Refusal("scope_mismatch", "reward target party requires a chat session");
            return new List<string>();
        }
        var session = _flow.GetChatSession(sessionId.Trim());
        if (session is null)
        {
            refusal = new Refusal("chat_session_not_found", $"chat session \"{sessionId}\" not found");
            return new List<string>();
        }
        var party = _flow.GetPartyForChat(session.Id);
        var actors = new List<string>();
        void Add(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            var trimmed = id.Trim();
            if (!actors.Contains(trimmed)) actors.Add(trimmed);
        }
        if (party is not null)
        {
            Add(party.LeaderCharacterId);
            foreach (var m in party.Members) Add(m.CharacterId);
        }
        else foreach (var id in session.CharacterIds) Add(id);
        if (actors.Count == 0) refusal = new Refusal("no_party", "no characters available for reward grants");
        return actors;
    }

    (List<(string ActorId, RewardGrant Grant)> Applications, List<JsonObject> Flags, Refusal? Refusal)
        BuildPlan(string encounterId, RewardApplyRequest request, OperationContext context)
    {
        var actors = ResolveActors(encounterId, context, out var actorRefusal);
        var apps = new List<(string, RewardGrant)>();
        var flags = new List<JsonObject>();
        if (actorRefusal is not null) return (apps, flags, actorRefusal);
        foreach (var grant in request.Resolution.Grants)
        {
            if (grant is null) continue;
            if (grant.Kind == "flag")
            {
                flags.Add(new JsonObject
                {
                    ["target"] = grant.Target ?? "",
                    ["key"] = grant.Key ?? "",
                    ["targetId"] = grant.TargetId,
                    ["value"] = grant.Value is null ? null : JsonNode.Parse(grant.Value.ToJsonString()),
                });
                continue;
            }
            if (grant.Kind is not ("xp" or "currency" or "item"))
                return (apps, flags, new Refusal("invalid_payload", $"unsupported reward grant kind \"{grant.Kind}\""));
            List<string> targets;
            if (grant.Target == "party") targets = actors;
            else if (grant.Target == "character")
            {
                var targetId = string.IsNullOrWhiteSpace(grant.TargetId) ? null : grant.TargetId!.Trim();
                if (targetId is null && actors.Count == 1) targetId = actors[0];
                if (targetId is null) return (apps, flags, new Refusal("invalid_payload", "character reward target requires targetId"));
                if (!actors.Contains(targetId))
                    return (apps, flags, new Refusal(_store.GetUniqueActor(targetId) is null ? "character_not_found" : "scope_mismatch",
                        _store.GetUniqueActor(targetId) is null
                            ? $"character \"{targetId}\" not found"
                            : $"character \"{targetId}\" is not in the encounter session party (fail closed)"));
                targets = new List<string> { targetId };
            }
            else return (apps, flags, new Refusal("invalid_payload", $"reward grant target \"{grant.Target}\" cannot apply to a sheet"));
            foreach (var actor in targets)
            {
                if (_store.GetUniqueActor(actor) is null)
                    return (apps, flags, new Refusal("character_not_found", $"character \"{actor}\" not found"));
                apps.Add((actor, grant));
            }
        }
        return (apps, flags, null);
    }

    Refusal? ValidatePlan(RewardApplyRequest request, OperationContext context, out List<(string ActorId, RewardGrant Grant)> apps, out List<JsonObject> flags)
    {
        apps = new List<(string, RewardGrant)>();
        flags = new List<JsonObject>();
        if (request.Resolution is null) return new Refusal("invalid_payload", "reward resolution is required");
        var plan = BuildPlan(request.EncounterId, request, context);
        if (plan.Refusal is not null) return plan.Refusal;
        apps = plan.Applications; flags = plan.Flags;
        foreach (var (actor, grant) in apps)
        {
            if (_store.GetUniqueActor(actor) is null)
                return new Refusal("character_not_found", $"character \"{actor}\" not found");
            if (grant.Kind == "xp")
            {
                var amount = grant.Amount ?? 0;
                if (amount < 0) return new Refusal("invalid_payload", "xp reward amount must be non-negative");
                if (amount > 0)
                {
                    if (!CharacterAttributeRulesHub.IsConfigured) return new Refusal("rules_unconfigured", "character attribute rules are not configured");
                    if (!CharacterXpTuningHub.IsConfigured) return new Refusal("rules_unconfigured", "character XP tuning is not configured");
                    var actorRecord = _store.GetUniqueActor(actor)!;
                    var attrs = _store.GetUniqueActorAttributes(actor) ?? new CharacterAttributeState
                    {
                        InstanceId = actor,
                        Scores = new Dictionary<string, int>(StringComparer.Ordinal),
                        Revision = 1,
                    };
                    var trial = CharacterAttributeSheetEngine.GrantXp(
                        attrs, (int)Math.Max(1, actorRecord.Level), (int)Math.Max(0, actorRecord.Xp),
                        (int)amount, expectedRevision: null, CharacterAttributeRulesHub.Rules, CharacterXpTuningHub.Tuning);
                    if (!trial.Accepted) return new Refusal(trial.Code, trial.Message);
                }
            }
            else if (grant.Kind == "currency")
            {
                var amount = grant.Amount ?? 0;
                if (amount < 0) return new Refusal("invalid_payload", "currency reward amount must be non-negative");
                if (string.IsNullOrWhiteSpace(grant.CurrencyRef?.Id))
                    return new Refusal("invalid_payload", "currency reward requires currencyRef");
            }
            else if (grant.Kind == "item")
            {
                var quantity = grant.Quantity ?? 0;
                if (quantity <= 0) return new Refusal("invalid_payload", "item reward requires positive quantity");
                if (string.IsNullOrWhiteSpace(grant.ItemRef?.Id))
                    return new Refusal("invalid_payload", "item reward requires itemRef");
            }
            else return new Refusal("invalid_payload", $"unsupported reward grant kind \"{grant.Kind}\"");
        }
        foreach (var flag in flags)
        {
            if (string.IsNullOrWhiteSpace(flag["key"]?.GetValue<string>()))
                return new Refusal("invalid_payload", "flag reward requires key");
            var target = flag["target"]?.GetValue<string>() ?? "";
            if (target is not ("campaign" or "party" or "character"))
                return new Refusal("invalid_payload", $"flag reward target \"{target}\" is invalid");
        }
        return null;
    }

    public Task<Refusal?> PreflightAsync(RewardApplyRequest request, OperationContext context)
    {
        if (request.Resolution is null) return Task.FromResult<Refusal?>(new Refusal("invalid_payload", "reward resolution is required"));
        var recordKey = $"{request.EncounterId}:{request.Resolution.RewardDigest}";
        if (_kernel.GetRecord(MarkerKind, recordKey) is not null)
            return Task.FromResult<Refusal?>(null);
        return Task.FromResult(ValidatePlan(request, context, out _, out _));
    }

    public Task<MutationResult<RewardSheetMutationResult>> ApplyStoredAsync(
        string encounterId, string rewardDigest, OperationContext context)
    {
        var recordKey = $"{encounterId}:{rewardDigest}";
        if (_kernel.GetRecord(MarkerKind, recordKey)?.Data is JsonObject marker)
        {
            var prior = ResultFromMarker(marker);
            return Task.FromResult(MutationResult<RewardSheetMutationResult>.Replayed(prior, MarkerReceipt(recordKey, context, marker)));
        }
        var record = _kernel.GetRecord(RewardApplicationStore.KindName, recordKey);
        if (record?.Data is not JsonObject data)
            return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(
                new Refusal("not_found", $"rewardApplication record \"{recordKey}\" not found")));
        var resolution = ParseResolution(data);
        if (resolution is null)
            return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(
                new Refusal("invalid_payload", "stored reward resolution is malformed")));
        var request = new RewardApplyRequest(encounterId,
            data["outcome"] is JsonValue ov && ov.TryGetValue<string>(out var os) ? os : resolution.Outcome,
            resolution);
        if (ValidatePlan(request, context, out var planApps, out var planFlags) is { } validationRefusal)
            return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(validationRefusal));
        var revisions = new Dictionary<string, int>(StringComparer.Ordinal);
        var invRevisions = new Dictionary<string, int>(StringComparer.Ordinal);
        var applied = new List<string>();
        foreach (var (actor, grant) in planApps)
        {
            if (!applied.Contains(actor)) applied.Add(actor);
            if (grant.Kind == "xp")
            {
                var amount = grant.Amount ?? 0;
                if (amount > 0)
                {
                    var award = _store.AwardUniqueActorXp(actor, amount);
                    if (!award.Ok)
                        return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(
                            new Refusal(award.Reason, $"XP reward failed for \"{actor}\": {award.Reason}")));
                    var attrs = _store.GetUniqueActorAttributes(actor);
                    if (attrs is not null) revisions[actor] = attrs.Revision;
                }
            }
            else
            {
                var itemId = grant.Kind == "currency"
                    ? (grant.CurrencyRef?.Id ?? "")
                    : (grant.ItemRef?.Id ?? "");
                var amount = grant.Kind == "currency" ? (grant.Amount ?? 0) : (grant.Quantity ?? 0);
                if (amount <= 0) { if (_store.GetUniqueActorAttributes(actor) is { } a0 && !revisions.ContainsKey(actor)) revisions[actor] = a0.Revision; continue; }
                var added = _inventory.AddItem(actor, itemId, amount,
                    grant.Kind == "currency" ? grant.CurrencyRef : grant.ItemRef);
                if (!added.Ok)
                    return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(added.Refusal!));
                invRevisions[actor] = added.Value;
            }
            if (_store.GetUniqueActorAttributes(actor) is { } a && !revisions.ContainsKey(actor))
                revisions[actor] = a.Revision;
        }
        var payload = new JsonObject
        {
            ["encounterId"] = encounterId,
            ["rewardDigest"] = rewardDigest,
            ["appliedCharacterIds"] = new JsonArray(applied.Select(id => (JsonNode?)id).ToArray()),
            ["characterRevisions"] = new JsonObject(revisions.Select(p => new KeyValuePair<string, JsonNode?>(p.Key, p.Value))),
            ["inventoryRevisions"] = new JsonObject(invRevisions.Select(p => new KeyValuePair<string, JsonNode?>(p.Key, p.Value))),
            ["flags"] = new JsonArray(planFlags.Select(f => (JsonNode?)f).ToArray()),
        };
        var operations = new List<KernelOperation>
        {
            new PutOperation(MarkerKind, recordKey, MarkerSchemaVersion, payload, 0),
        };
        foreach (var flag in planFlags)
        {
            var target = flag["target"]?.GetValue<string>() ?? "";
            var targetId = flag["targetId"] is JsonValue tiv && tiv.TryGetValue<string>(out var ti) ? ti : "";
            var key = flag["key"]!.GetValue<string>();
            var flagId = $"{target}:{targetId}:{key}";
            var existingFlag = _kernel.GetRecord(FlagKind, flagId);
            var flagPayload = new JsonObject
            {
                ["target"] = target,
                ["targetId"] = targetId,
                ["key"] = key,
                ["value"] = flag.ContainsKey("value") ? NodeClone(flag["value"]) : null,
            };
            operations.Add(new PutOperation(FlagKind, flagId, MarkerSchemaVersion, flagPayload, existingFlag?.Revision ?? 0));
        }
        var commit = _kernel.Commit(new CommitRequest(
            Owner,
            $"rewardSheetApplication:{recordKey}",
            CanonicalJson.ComputeIntentHash(payload),
            operations.ToArray()));
        var result = new RewardSheetMutationResult(applied, revisions, invRevisions);
        switch (commit)
        {
            case CommitResult.Committed committed:
                return Task.FromResult(MutationResult<RewardSheetMutationResult>.Committed(
                    result, new ReceiptRef(committed.Receipt.ReceiptId, context.RequestId,
                        committed.Receipt.IntentHash, committed.Receipt.Profile)));
            case CommitResult.Replayed replayed:
                return Task.FromResult(MutationResult<RewardSheetMutationResult>.Replayed(
                    result, new ReceiptRef(replayed.Receipt.ReceiptId, context.RequestId,
                        replayed.Receipt.IntentHash, replayed.Receipt.Profile)));
            case CommitResult.Refused refused:
                return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(
                    refused.RefusalDetail ?? new Refusal("invalid_request", "reward sheet marker commit refused")));
            default:
                return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(
                    new Refusal("invalid_request", "unknown kernel commit result")));
        }
    }

    public JsonNode? ReadFlag(string target, string targetId, string key)
    {
        var rec = _kernel.GetRecord(FlagKind, $"{target}:{targetId}:{key}");
        if (rec?.Data is not JsonObject data) return null;
        return data.ContainsKey("value") ? NodeClone(data["value"]) : null;
    }
    static JsonNode? NodeClone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static string? StrOf(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static RewardResolution? ParseResolution(JsonObject data)
    {
        if (data["resolution"] is not JsonObject res) return null;
        var outcome = res["outcome"] is JsonValue ov && ov.TryGetValue<string>(out var os) ? os : "";
        var digest = res["rewardDigest"] is JsonValue dv && dv.TryGetValue<string>(out var ds) ? ds : "";
        if (res["grants"] is not JsonArray grantsArr) return null;
        var grants = new List<RewardGrant>();
        foreach (var gn in grantsArr)
        {
            if (gn is not JsonObject g) continue;
            var kind = g["kind"] is JsonValue kv && kv.TryGetValue<string>(out var ks) ? ks : "";
            var target = g["target"] is JsonValue tv && tv.TryGetValue<string>(out var ts) ? ts : "";
            ContentRef? Ref(JsonNode? node)
            {
                if (node is not JsonObject ro) return null;
                string S(string k) => ro[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
                return new ContentRef(S("kind"), S("id"), S("version"),
                    ro["digest"] is JsonValue dv2 && dv2.TryGetValue<string>(out var d) ? d : null);
            }
            int? IntOrNull(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
            var targetId = g["targetId"] is JsonValue tiv && tiv.TryGetValue<string>(out var ti) ? ti : null;
            JsonNode? value = g.ContainsKey("value") && g["value"] is not null ? JsonNode.Parse(g["value"]!.ToJsonString()) : null;
            grants.Add(new RewardGrant(kind, target,
                Amount: IntOrNull(g["amount"]),
                CurrencyRef: Ref(g["currencyRef"]),
                ItemRef: Ref(g["itemRef"]),
                Quantity: IntOrNull(g["quantity"]),
                Key: g["key"] is JsonValue keyv && keyv.TryGetValue<string>(out var keys) ? keys : null,
                Value: value,
                TargetId: targetId));
        }
        return new RewardResolution(outcome, grants, Array.Empty<RollRecord>(), digest, Array.Empty<AutoFilledField>());
    }

    static int IntOf(JsonNode? node)
    {
        if (node is not JsonValue v) return 0;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return (int)l;
        if (v.TryGetValue<double>(out var d)) return (int)d;
        return 0;
    }

    static RewardSheetMutationResult ResultFromMarker(JsonObject marker)
    {
        var ids = (marker["appliedCharacterIds"] as JsonArray)?.Select(n => n is JsonValue sv && sv.TryGetValue<string>(out var s) ? s : "").ToArray() ?? Array.Empty<string>();
        Dictionary<string, int> Revs(string key) =>
            (marker[key] as JsonObject)?.ToDictionary(p => p.Key, p => IntOf(p.Value), StringComparer.Ordinal)
            ?? new Dictionary<string, int>(StringComparer.Ordinal);
        return new RewardSheetMutationResult(ids, Revs("characterRevisions"), Revs("inventoryRevisions"));
    }
    static ReceiptRef MarkerReceipt(string recordKey, OperationContext context, JsonObject marker) =>
        new($"rc:reward_sheet:{recordKey}", context.RequestId, CanonicalJson.ComputeIntentHash(marker), null);
}
