using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Core.GameFlow;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// W11 T11.5c canonical reward mutation adapter consuming stored
/// rewardApplication grants. Non-XP effects (canonical carried inventory
/// stacks + scoped reward flags + pending marker) commit atomically in one
/// DataKernel transaction; XP is applied exactly once per reward application
/// through RpgStore.ApplyRewardXpOnce's durable operation ledger, then the
/// marker is finalized. Any crash/retry replays the pending marker without
/// double inventory or XP grants. Target/scope are derived from the canonical
/// GameFlow chat session party; flags are namespaced by campaign/session/encounter.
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

    /// <summary>Test-only seam (InternalsVisibleTo Data.Tests): invoked after the pending
    /// marker/inventory/flag commit and before XP application, to simulate a failure
    /// (e.g. concurrent actor retirement) and verify compensation.</summary>
    internal Action<string>? AfterPendingCommitForTests { get; set; }

    sealed record ScopeInfo(string SessionId, string CampaignId, string ScopeKey, List<string> Actors);
    sealed record FlagPlan(string Target, string TargetId, string Key, JsonNode? Value, string FlagId);
    sealed record RewardPlan(
        ScopeInfo Scope,
        List<string> Applied,
        Dictionary<string, int> XpGrants,
        Dictionary<string, List<(string ItemId, int Quantity, ContentRef? Ref)>> InventoryAdds,
        List<FlagPlan> Flags,
        Dictionary<string, int> PredictedInventoryRevisions);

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
            _kernel.RegisterKind(new KindDefinition(FlagKind, Owner, MarkerSchemaVersion, (data, _) => ValidateFlag(data)));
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

    static IReadOnlyList<string>? ValidateFlag(JsonNode? node)
    {
        if (node is not JsonObject o) return new[] { "reward flag payload must be an object" };
        var issues = new List<string>();
        if (o["scopeKey"] is not JsonValue sv || !sv.TryGetValue<string>(out var scope) || string.IsNullOrWhiteSpace(scope))
            issues.Add("scopeKey is required");
        if (o["key"] is not JsonValue kv || !kv.TryGetValue<string>(out var key) || string.IsNullOrWhiteSpace(key))
            issues.Add("reward flag payload requires key");
        if (o["target"] is not JsonValue) issues.Add("target is required");
        return issues.Count == 0 ? null : issues;
    }

    public static string ScopeKeyOf(string campaignId, string sessionId, string encounterId) =>
        $"{campaignId?.Trim()}:{sessionId?.Trim()}:{encounterId?.Trim()}";

    static string FlagIdOf(string scopeKey, string target, string targetId, string key) =>
        $"{scopeKey}:{target}:{targetId}:{key}";

    (ScopeInfo? Scope, Refusal? Refusal) ResolveScope(
        string encounterId, OperationContext context, List<string>? extraActors = null)
    {
        var normalizedEncounterId = (encounterId ?? "").Trim();
        if (normalizedEncounterId.Length == 0)
            return (null, new Refusal("invalid_payload", "encounterId is required"));
        var encounter = _flow.GetState().Encounters.TryGetValue(normalizedEncounterId, out var e) ? e : null;
        if (encounter is null)
            return (null, new Refusal("not_found", $"encounter \"{normalizedEncounterId}\" not found"));
        if (!string.IsNullOrWhiteSpace(context.EncounterId)
            && !string.Equals(context.EncounterId!.Trim(), normalizedEncounterId, StringComparison.Ordinal))
            return (null, new Refusal("scope_mismatch", "context encounterId does not match reward encounter (fail closed)"));
        var sessionId = string.IsNullOrWhiteSpace(encounter.ChatSessionId) ? context.ChatSessionId?.Trim() : encounter.ChatSessionId.Trim();
        if (string.IsNullOrWhiteSpace(sessionId))
            return (null, new Refusal("scope_mismatch", "reward target party requires a chat session"));
        if (!string.IsNullOrWhiteSpace(context.ChatSessionId)
            && !string.Equals(context.ChatSessionId!.Trim(), sessionId, StringComparison.Ordinal))
            return (null, new Refusal("scope_mismatch", "context chatSessionId does not match reward chat session (fail closed)"));
        var session = _flow.GetChatSession(sessionId!);
        if (session is null)
            return (null, new Refusal("chat_session_not_found", $"chat session \"{sessionId}\" not found"));
        if (!string.IsNullOrWhiteSpace(context.CampaignId)
            && !string.Equals(context.CampaignId!.Trim(), session.CampaignId, StringComparison.Ordinal))
            return (null, new Refusal("scope_mismatch", "context campaignId does not match reward chat session campaign (fail closed)"));
        if (!string.IsNullOrWhiteSpace(encounter.CampaignId)
            && !string.Equals(encounter.CampaignId, session.CampaignId, StringComparison.Ordinal))
            return (null, new Refusal("scope_mismatch", "encounter campaign does not match reward chat session campaign (fail closed)"));
        var campaignId = session.CampaignId ?? "";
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
        if (extraActors is not null) foreach (var id in extraActors) Add(id);
        if (actors.Count == 0)
            return (null, new Refusal("no_party", "no characters available for reward grants"));
        return (new ScopeInfo(session.Id, campaignId, ScopeKeyOf(campaignId, session.Id, normalizedEncounterId), actors), null);
    }

    Refusal? ValidatePlan(string encounterId, RewardApplyRequest request, OperationContext context, out RewardPlan? plan)
    {
        plan = null;
        if (request.Resolution is null) return new Refusal("invalid_payload", "reward resolution is required");
        var (scope, scopeRefusal) = ResolveScope(encounterId, context);
        if (scopeRefusal is not null) return scopeRefusal;
        var applied = new List<string>();
        var xpGrants = new Dictionary<string, int>(StringComparer.Ordinal);
        var invAdds = new Dictionary<string, List<(string ItemId, int Quantity, ContentRef? Ref)>>(StringComparer.Ordinal);
        var flagByKey = new Dictionary<string, FlagPlan>(StringComparer.Ordinal);
        var flags = new List<FlagPlan>();
        void EnsureActor(string actorId)
        {
            if (!applied.Contains(actorId)) applied.Add(actorId);
        }
        foreach (var grant in request.Resolution.Grants)
        {
            if (grant is null) continue;
            if (grant.Kind == "flag")
            {
                var target = (grant.Target ?? "").Trim();
                var key = (grant.Key ?? "").Trim();
                if (key.Length == 0) return new Refusal("invalid_payload", "flag reward requires key");
                var targetId = (grant.TargetId ?? "").Trim();
                switch (target)
                {
                    case "campaign":
                        if (targetId.Length > 0 && targetId != scope!.CampaignId)
                            return new Refusal("scope_mismatch", $"campaign flag target \"{targetId}\" is outside reward campaign scope");
                        targetId = scope!.CampaignId;
                        break;
                    case "party":
                        if (targetId.Length > 0 && targetId != scope!.SessionId)
                            return new Refusal("scope_mismatch", $"party flag target \"{targetId}\" is outside reward session scope");
                        targetId = scope!.SessionId;
                        break;
                    case "character":
                        if (targetId.Length == 0 && scope!.Actors.Count == 1) targetId = scope.Actors[0];
                        if (targetId.Length == 0)
                            return new Refusal("invalid_payload", "character flag reward requires targetId");
                        if (!scope!.Actors.Contains(targetId))
                            return new Refusal(_store.GetUniqueActor(targetId) is null ? "character_not_found" : "scope_mismatch",
                                $"character flag target \"{targetId}\" is not in the reward encounter party (fail closed)");
                        break;
                    default:
                        return new Refusal("invalid_payload", $"flag reward target \"{target}\" is invalid");
                }
                var flagId = FlagIdOf(scope!.ScopeKey, target, targetId, key);
                var value = grant.Value is null ? null : JsonNode.Parse(grant.Value.ToJsonString());
                if (flagByKey.TryGetValue(flagId, out var existing))
                {
                    if (!JsonNode.DeepEquals(existing.Value, value))
                        return new Refusal("invalid_payload", $"conflicting duplicate flag reward \"{key}\"");
                    continue;
                }
                var fp = new FlagPlan(target, targetId, key, value, flagId);
                flagByKey[flagId] = fp;
                flags.Add(fp);
                continue;
            }
            if (grant.Kind is not ("xp" or "currency" or "item"))
                return new Refusal("invalid_payload", $"unsupported reward grant kind \"{grant.Kind}\"");
            List<string> targets;
            if (grant.Target == "party") targets = scope!.Actors;
            else if (grant.Target == "character")
            {
                var targetId = string.IsNullOrWhiteSpace(grant.TargetId) ? null : grant.TargetId!.Trim();
                if (targetId is null && scope!.Actors.Count == 1) targetId = scope.Actors[0];
                if (targetId is null) return new Refusal("invalid_payload", "character reward target requires targetId");
                if (!scope!.Actors.Contains(targetId))
                    return new Refusal(_store.GetUniqueActor(targetId) is null ? "character_not_found" : "scope_mismatch",
                        _store.GetUniqueActor(targetId) is null
                            ? $"character \"{targetId}\" not found"
                            : $"character \"{targetId}\" is not in the encounter session party (fail closed)");
                targets = new List<string> { targetId };
            }
            else return new Refusal("invalid_payload", $"reward grant target \"{grant.Target}\" cannot apply to a sheet");
            foreach (var actor in targets)
            {
                var actorRecord = _store.GetUniqueActor(actor);
                if (actorRecord is null)
                    return new Refusal("character_not_found", $"character \"{actor}\" not found");
                if (string.Equals(actorRecord.Phase, UniqueActorPhases.Retired, StringComparison.Ordinal))
                    return new Refusal("phase.retired", $"character \"{actor}\" is retired and cannot receive rewards");
                EnsureActor(actor);
                if (grant.Kind == "xp")
                {
                    var amount = grant.Amount ?? 0;
                    if (amount < 0) return new Refusal("invalid_payload", "xp reward amount must be non-negative");
                    if (amount > 0)
                    {
                        if (xpGrants.TryGetValue(actor, out var prev) && prev > int.MaxValue - amount)
                            return new Refusal("invalid_payload", "xp reward total overflows integer range");
                        xpGrants[actor] = (xpGrants.TryGetValue(actor, out var cur) ? cur : 0) + amount;
                    }
                }
                else if (grant.Kind == "currency")
                {
                    var amount = grant.Amount ?? 0;
                    if (amount < 0) return new Refusal("invalid_payload", "currency reward amount must be non-negative");
                    if (string.IsNullOrWhiteSpace(grant.CurrencyRef?.Id))
                        return new Refusal("invalid_payload", "currency reward requires currencyRef");
                    if (amount > 0)
                    {
                        if (!invAdds.TryGetValue(actor, out var list)) invAdds[actor] = list = new();
                        list.Add((grant.CurrencyRef!.Id, amount, grant.CurrencyRef));
                    }
                }
                else if (grant.Kind == "item")
                {
                    var quantity = grant.Quantity ?? 0;
                    if (quantity <= 0) return new Refusal("invalid_payload", "item reward requires positive quantity");
                    if (string.IsNullOrWhiteSpace(grant.ItemRef?.Id))
                        return new Refusal("invalid_payload", "item reward requires itemRef");
                    if (!invAdds.TryGetValue(actor, out var list)) invAdds[actor] = list = new();
                    list.Add((grant.ItemRef!.Id, quantity, grant.ItemRef));
                }
            }
        }
        foreach (var pair in xpGrants.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (pair.Value <= 0) continue;
            if (!CharacterAttributeRulesHub.IsConfigured) return new Refusal("rules_unconfigured", "character attribute rules are not configured");
            if (!CharacterXpTuningHub.IsConfigured) return new Refusal("rules_unconfigured", "character XP tuning is not configured");
            var actorRecord = _store.GetUniqueActor(pair.Key)!;
            if (string.Equals(actorRecord.Phase, UniqueActorPhases.Retired, StringComparison.Ordinal))
                return new Refusal("phase.retired", $"character \"{pair.Key}\" is retired and cannot receive rewards");
            var attrs = _store.GetUniqueActorAttributes(pair.Key) ?? new CharacterAttributeState
            {
                InstanceId = pair.Key,
                Scores = new Dictionary<string, int>(StringComparer.Ordinal),
                Revision = 1,
            };
            var trial = CharacterAttributeSheetEngine.GrantXp(
                attrs, (int)Math.Max(1, actorRecord.Level), (int)Math.Max(0, actorRecord.Xp),
                pair.Value, expectedRevision: null, CharacterAttributeRulesHub.Rules, CharacterXpTuningHub.Tuning);
            if (!trial.Accepted) return new Refusal(trial.Code, trial.Message);
        }
        var invRevisions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in invAdds.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var (payload, expected) = _inventory.BuildAddItemsPayload(pair.Key, pair.Value);
            invRevisions[pair.Key] = expected + 1;
            _ = payload;
        }
        plan = new RewardPlan(scope!, applied, xpGrants, invAdds, flags, invRevisions);
        return null;
    }

    public Task<Refusal?> PreflightAsync(RewardApplyRequest request, OperationContext context)
    {
        if (request.Resolution is null) return Task.FromResult<Refusal?>(new Refusal("invalid_payload", "reward resolution is required"));
        var recordKey = $"{request.EncounterId}:{request.Resolution.RewardDigest}";
        if (_kernel.GetRecord(MarkerKind, recordKey) is not null)
            return Task.FromResult<Refusal?>(null);
        return Task.FromResult(ValidatePlan(request.EncounterId, request, context, out _));
    }

    public Task<MutationResult<RewardSheetMutationResult>> ApplyStoredAsync(
        string encounterId, string rewardDigest, OperationContext context)
    {
        var recordKey = $"{encounterId}:{rewardDigest}";
        var existingMarker = _kernel.GetRecord(MarkerKind, recordKey);
        if (existingMarker?.Data is JsonObject existingData)
        {
            var state = StrOf(existingData["state"]);
            if (state == "completed" || string.IsNullOrEmpty(state))
                return Task.FromResult(MutationResult<RewardSheetMutationResult>.Replayed(
                    ResultFromMarker(existingData), MarkerReceipt(recordKey, context, existingData)));
            return Task.FromResult(FinishPendingAsync(recordKey, context, replay: true));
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
        if (ValidatePlan(encounterId, request, context, out var plan) is { } validationRefusal)
            return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(validationRefusal));
        var payload = new JsonObject
        {
            ["encounterId"] = encounterId,
            ["rewardDigest"] = rewardDigest,
            ["state"] = "pending",
            ["scopeKey"] = plan!.Scope.ScopeKey,
            ["campaignId"] = plan.Scope.CampaignId,
            ["sessionId"] = plan.Scope.SessionId,
            ["appliedCharacterIds"] = new JsonArray(plan.Applied.Select(id => (JsonNode?)id).ToArray()),
            ["inventoryRevisions"] = new JsonObject(plan.PredictedInventoryRevisions
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new KeyValuePair<string, JsonNode?>(p.Key, p.Value))),
            ["xpGrants"] = new JsonObject(plan.XpGrants
                .Where(p => p.Value > 0)
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new KeyValuePair<string, JsonNode?>(p.Key, p.Value))),
            ["flags"] = new JsonArray(plan.Flags.Select(f => (JsonNode?)new JsonObject
            {
                ["target"] = f.Target, ["targetId"] = f.TargetId, ["key"] = f.Key,
                ["value"] = f.Value is null ? null : NodeClone(f.Value),
            }).ToArray()),
        };
        var invBefore = new JsonObject();
        var flagBefore = new JsonArray();
        var operations = new List<KernelOperation>
        {
            new PutOperation(MarkerKind, recordKey, MarkerSchemaVersion, payload, 0),
        };
        foreach (var pair in plan.InventoryAdds.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var existingInv = _kernel.GetRecord(CharacterCarriedInventoryStore.KindName, pair.Key);
            var (invPayload, expected) = _inventory.BuildAddItemsPayload(pair.Key, pair.Value);
            invBefore[pair.Key] = new JsonObject
            {
                ["existed"] = existingInv is not null,
                ["revision"] = existingInv?.Revision ?? 0,
                ["data"] = existingInv?.Data is null ? null : JsonNode.Parse(existingInv.Data.ToJsonString()),
            };
            operations.Add(new PutOperation(CharacterCarriedInventoryStore.KindName, pair.Key,
                CharacterCarriedInventoryStore.SchemaVersion, invPayload, expected));
        }
        foreach (var flag in plan.Flags)
        {
            var existingFlag = _kernel.GetRecord(FlagKind, flag.FlagId);
            flagBefore.Add(new JsonObject
            {
                ["flagId"] = flag.FlagId,
                ["existed"] = existingFlag is not null,
                ["revision"] = existingFlag?.Revision ?? 0,
                ["data"] = existingFlag?.Data is null ? null : JsonNode.Parse(existingFlag.Data.ToJsonString()),
            });
            var flagPayload = new JsonObject
            {
                ["scopeKey"] = plan.Scope.ScopeKey,
                ["campaignId"] = plan.Scope.CampaignId,
                ["sessionId"] = plan.Scope.SessionId,
                ["encounterId"] = encounterId,
                ["target"] = flag.Target,
                ["targetId"] = flag.TargetId,
                ["key"] = flag.Key,
                ["value"] = flag.Value is null ? null : NodeClone(flag.Value),
            };
            operations.Add(new PutOperation(FlagKind, flag.FlagId, MarkerSchemaVersion, flagPayload,
                existingFlag?.Revision ?? 0));
        }
        payload["inventoryBefore"] = invBefore;
        payload["flagsBefore"] = flagBefore;
        var commit = _kernel.Commit(new CommitRequest(
            Owner,
            $"rewardSheetApplication:{recordKey}:prepare",
            CanonicalJson.ComputeIntentHash(payload),
            operations.ToArray()));
        switch (commit)
        {
            case CommitResult.Committed:
                AfterPendingCommitForTests?.Invoke(recordKey);
                return Task.FromResult(FinishPendingAsync(recordKey, context, replay: false));
            case CommitResult.Replayed:
                return Task.FromResult(FinishPendingAsync(recordKey, context, replay: true));
            case CommitResult.Refused:
                if (_kernel.GetRecord(MarkerKind, recordKey)?.Data is JsonObject raced)
                {
                    if (StrOf(raced["state"]) == "completed" || string.IsNullOrEmpty(StrOf(raced["state"])))
                        return Task.FromResult(MutationResult<RewardSheetMutationResult>.Replayed(
                            ResultFromMarker(raced), MarkerReceipt(recordKey, context, raced)));
                    return Task.FromResult(FinishPendingAsync(recordKey, context, replay: true));
                }
                return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(
                    (commit as CommitResult.Refused)?.RefusalDetail ?? new Refusal("invalid_request", "reward sheet pending commit refused")));
            default:
                return Task.FromResult(MutationResult<RewardSheetMutationResult>.Refused(
                    new Refusal("invalid_request", "unknown kernel commit result")));
        }
    }

    MutationResult<RewardSheetMutationResult> FinishPendingAsync(
        string recordKey, OperationContext context, bool replay)
    {
        var pendingRecord = _kernel.GetRecord(MarkerKind, recordKey);
        if (pendingRecord?.Data is not JsonObject pending)
            return MutationResult<RewardSheetMutationResult>.Refused(
                new Refusal("invalid_request", "reward pending marker disappeared"));
        if (StrOf(pending["state"]) == "completed" || string.IsNullOrEmpty(StrOf(pending["state"])))
            return MutationResult<RewardSheetMutationResult>.Replayed(
                ResultFromMarker(pending), MarkerReceipt(recordKey, context, pending));
        var xpGrants = new Dictionary<string, int>(StringComparer.Ordinal);
        if (pending["xpGrants"] is JsonObject xpObj)
            foreach (var pair in xpObj)
            {
                if (pair.Value is JsonValue v && v.TryGetValue<int>(out var amount) && amount > 0)
                    xpGrants[pair.Key] = amount;
                else if (pair.Value is JsonValue vl && vl.TryGetValue<long>(out var amountL) && amountL > 0 && amountL <= int.MaxValue)
                    xpGrants[pair.Key] = (int)amountL;
            }
        var xpResult = _store.ApplyRewardXpOnce(recordKey, xpGrants, context.RequestId);
        if (!xpResult.Ok)
        {
            var compensated = CompensatePending(recordKey, pendingRecord!, pending, context);
            var refusal = new Refusal(xpResult.Code, xpResult.Message);
            if (!compensated)
                refusal = new Refusal(xpResult.Code, xpResult.Message + " (pending compensation could not be committed; retry will resume/compensate)");
            return MutationResult<RewardSheetMutationResult>.Refused(refusal);
        }
        var ids = (pending["appliedCharacterIds"] as JsonArray)?
            .Select(n => StrOf(n) ?? "").Where(s => s.Length > 0).ToArray() ?? Array.Empty<string>();
        var revisions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (xpResult.Revisions.TryGetValue(id, out var rev)) revisions[id] = rev;
            else revisions[id] = _store.GetUniqueActorAttributes(id)?.Revision ?? 0;
        }
        var invRevisions = new Dictionary<string, int>(StringComparer.Ordinal);
        if (pending["inventoryRevisions"] is JsonObject invObj)
            foreach (var pair in invObj)
                invRevisions[pair.Key] = IntOf(pair.Value);
        var completed = (JsonObject)JsonNode.Parse(pending.ToJsonString())!;
        completed["state"] = "completed";
        completed["characterRevisions"] = new JsonObject(revisions
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new KeyValuePair<string, JsonNode?>(p.Key, p.Value)));
        var finalize = _kernel.Commit(new CommitRequest(
            Owner,
            $"rewardSheetApplication:{recordKey}:finalize",
            CanonicalJson.ComputeIntentHash(completed),
            new KernelOperation[]
            {
                new PutOperation(MarkerKind, recordKey, MarkerSchemaVersion, completed, pendingRecord!.Revision),
            }));
        var result = new RewardSheetMutationResult(ids, revisions, invRevisions);
        switch (finalize)
        {
            case CommitResult.Committed committed:
                var receipt = new ReceiptRef(committed.Receipt.ReceiptId, context.RequestId,
                    committed.Receipt.IntentHash, committed.Receipt.Profile);
                return replay
                    ? MutationResult<RewardSheetMutationResult>.Replayed(result, receipt)
                    : MutationResult<RewardSheetMutationResult>.Committed(result, receipt);
            case CommitResult.Replayed replayed:
                return MutationResult<RewardSheetMutationResult>.Replayed(result,
                    new ReceiptRef(replayed.Receipt.ReceiptId, context.RequestId,
                        replayed.Receipt.IntentHash, replayed.Receipt.Profile));
            case CommitResult.Refused:
                var fresh = _kernel.GetRecord(MarkerKind, recordKey);
                if (fresh?.Data is JsonObject freshData && StrOf(freshData["state"]) == "completed")
                    return MutationResult<RewardSheetMutationResult>.Replayed(
                        ResultFromMarker(freshData), MarkerReceipt(recordKey, context, freshData));
                return MutationResult<RewardSheetMutationResult>.Refused(
                    (finalize as CommitResult.Refused)?.RefusalDetail ?? new Refusal("invalid_request", "reward marker finalize refused"));
            default:
                return MutationResult<RewardSheetMutationResult>.Refused(
                    new Refusal("invalid_request", "unknown kernel commit result"));
        }
    }

    bool CompensatePending(string recordKey, RecordEnvelope pendingRecord, JsonObject pending, OperationContext context)
    {
        var ops = new List<KernelOperation>();
        if (pending["inventoryBefore"] is JsonObject invBefore)
            foreach (var pair in invBefore)
            {
                if (pair.Value is not JsonObject entry) continue;
                var existed = entry["existed"] is JsonValue ev && ev.TryGetValue<bool>(out var eb) && eb;
                var expected = (entry["revision"] is JsonValue rv && rv.TryGetValue<long>(out var rl) ? rl
                    : (entry["revision"] is JsonValue ri && ri.TryGetValue<int>(out var rint) ? rint : 0L)) + 1;
                if (existed)
                {
                    if (entry["data"] is not JsonObject data) continue;
                    ops.Add(new PutOperation(CharacterCarriedInventoryStore.KindName, pair.Key,
                        CharacterCarriedInventoryStore.SchemaVersion, NodeClone(data)!, expected));
                }
                else ops.Add(new DeleteOperation(CharacterCarriedInventoryStore.KindName, pair.Key, expected));
            }
        if (pending["flagsBefore"] is JsonArray flagBefore)
            foreach (var node in flagBefore.OfType<JsonObject>())
            {
                var flagId = StrOf(node["flagId"]) ?? "";
                if (flagId.Length == 0) continue;
                var existed = node["existed"] is JsonValue ev && ev.TryGetValue<bool>(out var eb) && eb;
                var expected = (node["revision"] is JsonValue rv && rv.TryGetValue<long>(out var rl) ? rl
                    : (node["revision"] is JsonValue ri && ri.TryGetValue<int>(out var rint) ? rint : 0L)) + 1;
                if (existed)
                {
                    if (node["data"] is not JsonObject data) continue;
                    ops.Add(new PutOperation(FlagKind, flagId, MarkerSchemaVersion, NodeClone(data)!, expected));
                }
                else ops.Add(new DeleteOperation(FlagKind, flagId, expected));
            }
        ops.Add(new DeleteOperation(MarkerKind, recordKey, pendingRecord.Revision));
        var marker = new JsonObject
        {
            ["encounterId"] = pending["encounterId"]?.DeepClone(),
            ["rewardDigest"] = pending["rewardDigest"]?.DeepClone(),
            ["operation"] = "compensate",
        };
        var commit = _kernel.Commit(new CommitRequest(Owner,
            $"rewardSheetApplication:{recordKey}:compensate",
            CanonicalJson.ComputeIntentHash(marker), ops.ToArray()));
        return commit is CommitResult.Committed or CommitResult.Replayed;
    }

    public JsonNode? ReadFlag(string scopeKey, string target, string targetId, string key)
    {
        if (string.IsNullOrWhiteSpace(scopeKey)) return null;
        var rec = _kernel.GetRecord(FlagKind, FlagIdOf(scopeKey.Trim(), target ?? "", targetId ?? "", key ?? ""));
        if (rec?.Data is not JsonObject data) return null;
        if (StrOf(data["scopeKey"]) != scopeKey.Trim()) return null;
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
