using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// End-of-encounter combat result apply adapter (T6.4, blueprint
/// `CombatResultApplyPort`): ends/abandons the game-flow encounter and
/// durably records every combatant change in the W2 kernel under kind
/// `combatResultApplication` (owner `rpg`), idempotent by requestId.
/// Character-sheet mutation belongs to the character/progression lane; the
/// canonical application record is what that lane consumes once it lands.
/// </summary>
public sealed class CombatResultApplicationStore : CombatResultApplyPort
{
    public const string Owner = "rpg";
    public const string KindName = "combatResultApplication";
    public const int SchemaVersion = 1;

    readonly GameFlowStore _flow;
    readonly DataKernel _kernel;

    public CombatResultApplicationStore(GameFlowStore flow, DataKernel kernel)
    {
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        if (_kernel.ListKinds().All(k => k.Kind != KindName))
        {
            _kernel.RegisterKind(new KindDefinition(
                KindName, Owner, SchemaVersion, (data, _) => ValidatePayload(data)));
        }
    }

    public Task<MutationResult<CombatResultApplyResult>> ApplyCombatResultAsync(
        CombatResultApplyRequest request, OperationContext context) =>
        Task.FromResult(Apply(request, context));

    MutationResult<CombatResultApplyResult> Apply(CombatResultApplyRequest? request, OperationContext? context)
    {
        if (context is null || string.IsNullOrWhiteSpace(context.RequestId))
            return Refused(new Refusal("invalid_request", "requestId must be a non-empty string"));
        if (request is null)
            return Refused(new Refusal("invalid_payload", "apply_combat_result payload is required"));
        if (ValidateRequest(request) is { } requestIssue)
            return Refused(requestIssue);
        if (context.CampaignId != request.CampaignId)
            return Refused(new Refusal("scope_mismatch",
                $"payload campaignId \"{request.CampaignId}\" does not match context campaignId \"{context.CampaignId ?? "(missing)"}\" (fail closed)"));
        if (context.EncounterId != request.EncounterId)
            return Refused(new Refusal("scope_mismatch",
                $"payload encounterId \"{request.EncounterId}\" does not match context encounterId \"{context.EncounterId ?? "(missing)"}\" (fail closed)"));

        var state = _flow.GetState();
        if (!state.Encounters.TryGetValue(request.EncounterId, out var encounter))
        {
            return Refused(new Refusal("encounter_not_found",
                $"Encounter \"{request.EncounterId}\" not found",
                Details(("encounterId", request.EncounterId))));
        }
        if (encounter.CampaignId != request.CampaignId)
        {
            return Refused(new Refusal("campaign_mismatch",
                $"Encounter \"{request.EncounterId}\" belongs to campaign \"{encounter.CampaignId}\", not \"{request.CampaignId}\"",
                Details(("encounterId", request.EncounterId), ("campaignId", request.CampaignId))));
        }
        if (context.ChatSessionId is not null && encounter.ChatSessionId is not null
            && context.ChatSessionId != encounter.ChatSessionId)
        {
            return Refused(new Refusal("scope_mismatch",
                $"context chatSessionId \"{context.ChatSessionId}\" does not match encounter chatSessionId \"{encounter.ChatSessionId}\" (fail closed)"));
        }
        if (encounter.SpecDigest is not null && encounter.SpecDigest != request.SpecDigest)
        {
            return Refused(new Refusal("spec_digest_mismatch",
                $"payload specDigest \"{request.SpecDigest}\" does not match encounter specDigest \"{encounter.SpecDigest}\"",
                Details(("encounterId", request.EncounterId), ("specDigest", request.SpecDigest))));
        }

        // End/abandon first: a domain refusal (not found/not active/...) writes nothing.
        GameFlowCommand command = request.Outcome == "ended"
            ? new GameFlowCommand.EndEncounter(request.EncounterId, request.ResultRef)
            : new GameFlowCommand.AbandonEncounter(request.EncounterId);
        var flowResult = _flow.ApplyCommand(command, new GameFlowCommitOptions { RequestId = context.RequestId });
        if (flowResult is GameFlowCommitResult.Refused refused)
        {
            return MutationResult<CombatResultApplyResult>.Refused(
                new Refusal(refused.Refusal.Code, refused.Refusal.Message, refused.Refusal.Details),
                refused.Receipt is null ? null : ToRef(refused.Receipt));
        }

        var appliedIds = request.Combatants.Select(c => c.CharacterId).ToArray();
        var payload = BuildPayload(request, appliedIds);
        // ExpectedRevision is always 0: the kernel checks the receipt (same
        // requestId + identical body) before applying operations, so a replay
        // returns the stored receipt; a different requestId on an existing
        // record then loses the CAS instead of overwriting the application.
        var commit = _kernel.Commit(new CommitRequest(
            Owner,
            context.RequestId,
            CanonicalJson.ComputeIntentHash(payload),
            new KernelOperation[]
            {
                new PutOperation(
                    KindName,
                    request.EncounterId,
                    SchemaVersion,
                    payload,
                    0),
            }));

        switch (commit)
        {
            case CommitResult.Committed committed:
                return MutationResult<CombatResultApplyResult>.Committed(
                    new CombatResultApplyResult(appliedIds), ToRef(committed.Receipt));
            case CommitResult.Replayed replayed:
                var stored = _kernel.GetRecord(KindName, request.EncounterId)?.Data;
                var replayedIds = AppliedIdsOf(stored) ?? appliedIds;
                return MutationResult<CombatResultApplyResult>.Replayed(
                    new CombatResultApplyResult(replayedIds), ToRef(replayed.Receipt));
            case CommitResult.Refused kernelRefused:
                return MutationResult<CombatResultApplyResult>.Refused(
                    kernelRefused.RefusalDetail ?? new Refusal("invalid_request", "kernel refused"),
                    kernelRefused.Receipt is null ? null : ToRef(kernelRefused.Receipt));
            default:
                return Refused(new Refusal("invalid_request", "unknown kernel commit result"));
        }
    }

    static Refusal? ValidateRequest(CombatResultApplyRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.EncounterId))
            return new Refusal("invalid_payload", "apply_combat_result requires a non-empty encounterId");
        if (string.IsNullOrWhiteSpace(request.CampaignId))
            return new Refusal("invalid_payload", "apply_combat_result requires a non-empty campaignId");
        if (request.Outcome is not ("ended" or "abandoned"))
            return new Refusal("invalid_payload", "apply_combat_result outcome must be ended|abandoned");
        if (string.IsNullOrWhiteSpace(request.SpecDigest))
            return new Refusal("invalid_payload", "apply_combat_result requires a non-empty specDigest");
        if (request.ResultRef is not null && string.IsNullOrWhiteSpace(request.ResultRef))
            return new Refusal("invalid_payload", "apply_combat_result resultRef must be non-empty when present");
        if (request.Combatants is null)
            return new Refusal("invalid_payload", "apply_combat_result combatants must be an array");
        foreach (var combatant in request.Combatants)
        {
            if (combatant is null || string.IsNullOrWhiteSpace(combatant.CharacterId))
                return new Refusal("invalid_payload", "combatants[].characterId must be a non-empty string");
            if (combatant.ExpectedRevision < 0)
                return new Refusal("invalid_payload", "combatants[].expectedRevision must be a non-negative integer");
            if (combatant.Changes is null || combatant.Changes.Any(change => change is null))
                return new Refusal("invalid_payload", "combatants[].changes must be an array of change objects");
            if (combatant.CombatantId is not null && string.IsNullOrWhiteSpace(combatant.CombatantId))
                return new Refusal("invalid_payload", "combatants[].combatantId must be non-empty when present");
        }
        return null;
    }

    static JsonObject BuildPayload(CombatResultApplyRequest request, IReadOnlyList<string> appliedIds)
    {
        var combatants = new JsonArray();
        foreach (var combatant in request.Combatants)
        {
            var changes = new JsonArray();
            foreach (var change in combatant.Changes)
                changes.Add(FusionRpg.Contracts.CanonicalJson.DeepClone(change));
            var node = new JsonObject
            {
                ["characterId"] = combatant.CharacterId,
                ["expectedRevision"] = combatant.ExpectedRevision,
                ["changes"] = changes,
            };
            if (combatant.CombatantId is not null) node["combatantId"] = combatant.CombatantId;
            combatants.Add(node);
        }
        var ids = new JsonArray();
        foreach (var id in appliedIds) ids.Add(JsonValue.Create(id));
        var payload = new JsonObject
        {
            ["encounterId"] = request.EncounterId,
            ["campaignId"] = request.CampaignId,
            ["outcome"] = request.Outcome,
            ["specDigest"] = request.SpecDigest,
            ["combatants"] = combatants,
            ["appliedCharacterIds"] = ids,
        };
        if (request.ResultRef is not null) payload["resultRef"] = request.ResultRef;
        return payload;
    }

    static IReadOnlyList<string>? AppliedIdsOf(JsonNode? data)
    {
        if (data is not JsonObject o || o["appliedCharacterIds"] is not JsonArray arr) return null;
        var ids = new List<string>();
        foreach (var item in arr)
        {
            if (item is null || FusionRpg.Contracts.CanonicalJson.KindOfPublic(item) != System.Text.Json.JsonValueKind.String) return null;
            ids.Add(item.GetValue<string>());
        }
        return ids;
    }

    static IReadOnlyList<string> ValidatePayload(JsonNode? data)
    {
        var issues = new List<string>();
        if (data is not JsonObject o)
        {
            issues.Add("combat result application payload must be an object");
            return issues;
        }
        string? Str(string field) => KindString(o[field]);
        if (string.IsNullOrWhiteSpace(Str("encounterId"))) issues.Add("encounterId must be a non-empty string");
        if (string.IsNullOrWhiteSpace(Str("campaignId"))) issues.Add("campaignId must be a non-empty string");
        if (Str("outcome") is not ("ended" or "abandoned")) issues.Add("outcome must be ended|abandoned");
        if (string.IsNullOrWhiteSpace(Str("specDigest"))) issues.Add("specDigest must be a non-empty string");
        if (o["resultRef"] is not null && Str("resultRef") is null) issues.Add("resultRef must be a string when present");
        if (o["combatants"] is not JsonArray combatants)
        {
            issues.Add("combatants must be an array");
        }
        else
        {
            for (var i = 0; i < combatants.Count; i++)
            {
                if (combatants[i] is not JsonObject c || string.IsNullOrWhiteSpace(KindString(c["characterId"]))
                    || !IsNonNegativeInteger(c["expectedRevision"]) || c["changes"] is not JsonArray changes
                    || changes.Any(change => change is not JsonObject))
                {
                    issues.Add($"combatants[{i}] must contain characterId, expectedRevision and changes");
                }
            }
        }
        if (o["appliedCharacterIds"] is not JsonArray ids
            || ids.Any(id => id is null || KindString(id) is null || string.IsNullOrWhiteSpace(KindString(id))))
        {
            issues.Add("appliedCharacterIds must be an array of non-empty strings");
        }
        return issues;
    }

    static string? KindString(JsonNode? node) =>
        node is not null && FusionRpg.Contracts.CanonicalJson.KindOfPublic(node) == System.Text.Json.JsonValueKind.String
            ? node.GetValue<string>() : null;

    static bool IsNonNegativeInteger(JsonNode? node)
    {
        if (node is null || FusionRpg.Contracts.CanonicalJson.KindOfPublic(node) != System.Text.Json.JsonValueKind.Number) return false;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<long>(out var l)) return l >= 0;
        if (v.TryGetValue<int>(out var i)) return i >= 0;
        if (v.TryGetValue<double>(out var d)) return d >= 0 && d.Equals(Math.Truncate(d));
        return false;
    }

    static Dictionary<string, JsonNode?> Details(params (string Key, string? Value)[] pairs)
    {
        var map = new Dictionary<string, JsonNode?>();
        foreach (var (key, value) in pairs) map[key] = value is null ? null : JsonValue.Create(value);
        return map;
    }

    static ReceiptRef ToRef(Receipt receipt) =>
        new(receipt.ReceiptId, receipt.RequestId, receipt.IntentHash, receipt.Profile);

    static MutationResult<CombatResultApplyResult> Refused(Refusal refusal) =>
        MutationResult<CombatResultApplyResult>.Refused(refusal, null);
}
