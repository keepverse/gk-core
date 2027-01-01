using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// W11 T11.5c canonical-sheet mutation adapter consuming stored
/// combatResultApplication records: validates combatant changes against the
/// canonical CharacterAttributes sheet and expectedRevision CAS (preflight
/// before the application record commits), applies atomically across combatants
/// in RpgStore, and records an idempotent marker in the canonical DataKernel.
/// </summary>
public sealed class CombatResultSheetMutationAdapter : CombatResultSheetMutationPort
{
    public const string Owner = "rpg";
    public const string MarkerKind = "combatSheetApplication";
    public const int MarkerSchemaVersion = 1;

    readonly DataKernel _kernel;
    readonly RpgStore _store;
    readonly GameFlowStore _flow;

    public CombatResultSheetMutationAdapter(
        DataKernel kernel, RpgStore store, GameFlowStore flow)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        if (_kernel.ListKinds().All(k => k.Kind != MarkerKind))
            _kernel.RegisterKind(new KindDefinition(MarkerKind, Owner, MarkerSchemaVersion, (data, _) => ValidateMarker(data)));
    }

    static IReadOnlyList<string>? ValidateMarker(JsonNode? node)
    {
        if (node is not JsonObject o) return new[] { "combat sheet marker must be an object" };
        var issues = new List<string>();
        if (o["encounterId"] is not JsonValue ev || !ev.TryGetValue<string>(out var id) || string.IsNullOrWhiteSpace(id))
            issues.Add("encounterId is required");
        if (o["appliedCharacterIds"] is not JsonArray) issues.Add("appliedCharacterIds must be an array");
        if (o["characterRevisions"] is not JsonObject) issues.Add("characterRevisions must be an object");
        return issues.Count == 0 ? null : issues;
    }

    (HashSet<string>? Actors, Refusal? Refusal) ResolveEncounterScope(string encounterId, OperationContext context)
    {
        _flow.GetState().Encounters.TryGetValue(encounterId, out var encounter);
        if (encounter is null) return (null, null); // application store reports encounter_not_found
        var sessionId = encounter.ChatSessionId ?? context.ChatSessionId;
        if (string.IsNullOrWhiteSpace(sessionId))
            return (null, new Refusal("scope_mismatch", "combat result target scope has no chat session (fail closed)"));
        var session = _flow.GetChatSession(sessionId.Trim());
        if (session is null)
            return (null, new Refusal("chat_session_not_found", $"chat session \"{sessionId}\" not found"));
        if (!string.IsNullOrWhiteSpace(context.CampaignId) && session.CampaignId != context.CampaignId)
            return (null, new Refusal("scope_mismatch", "context campaignId does not match encounter chat session campaign (fail closed)"));
        var actors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in session.CharacterIds)
            if (!string.IsNullOrWhiteSpace(id)) actors.Add(id.Trim());
        var party = _flow.GetPartyForChat(session.Id);
        if (party is not null)
        {
            if (!string.IsNullOrWhiteSpace(party.LeaderCharacterId)) actors.Add(party.LeaderCharacterId.Trim());
            foreach (var member in party.Members)
                if (!string.IsNullOrWhiteSpace(member.CharacterId)) actors.Add(member.CharacterId.Trim());
        }
        return (actors, null);
    }

    public Task<Refusal?> PreflightAsync(CombatResultApplyRequest request, OperationContext context)
    {
        if (_kernel.GetRecord(MarkerKind, request.EncounterId) is not null)
            return Task.FromResult<Refusal?>(null);
        if (!CharacterAttributeRulesHub.IsConfigured)
            return Task.FromResult<Refusal?>(new Refusal("rules_unconfigured", "character attribute rules are not configured"));
        var rules = CharacterAttributeRulesHub.Rules;
        var (scopeActors, scopeRefusal) = ResolveEncounterScope(request.EncounterId, context);
        if (scopeRefusal is not null) return Task.FromResult<Refusal?>(scopeRefusal);
        var batches = ParseBatches(request.Combatants, out var parseRefusal);
        if (parseRefusal is not null) return Task.FromResult<Refusal?>(parseRefusal);
        foreach (var batch in batches)
        {
            var state = _store.GetUniqueActorAttributes(batch.CharacterId);
            if (_store.GetUniqueActor(batch.CharacterId) is null)
                return Task.FromResult<Refusal?>(new Refusal("character_not_found", $"character \"{batch.CharacterId}\" not found"));
            if (scopeActors is not null && !scopeActors.Contains(batch.CharacterId))
                return Task.FromResult<Refusal?>(new Refusal("scope_mismatch",
                    $"combatant \"{batch.CharacterId}\" is not in encounter session scope (fail closed)"));
            if (state is null) continue; // will be seeded at apply time
            var result = CharacterSheetMutationCore.ApplyChanges(state, batch.Changes, batch.ExpectedRevision, rules);
            if (!result.Accepted)
                return Task.FromResult<Refusal?>(new Refusal(result.Code, result.Message));
        }
        return Task.FromResult<Refusal?>(null);
    }

    public Task<MutationResult<CombatResultSheetMutationResult>> ApplyStoredAsync(
        string encounterId, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(encounterId))
            return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Refused(
                new Refusal("invalid_request", "encounterId is required")));
        if (_kernel.GetRecord(MarkerKind, encounterId)?.Data is JsonObject marker)
        {
            var prior = ResultFromMarker(marker, encounterId, context);
            return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Replayed(prior, MarkerReceipt(encounterId, context, marker)));
        }
        if (!CharacterAttributeRulesHub.IsConfigured)
            return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Refused(
                new Refusal("rules_unconfigured", "character attribute rules are not configured")));
        var record = _kernel.GetRecord(CombatResultApplicationStore.KindName, encounterId);
        if (record?.Data is not JsonObject data)
            return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Refused(
                new Refusal("not_found", $"combatResultApplication record for encounter \"{encounterId}\" not found")));
        var combatants = new List<CombatantResultChange>();
        if (data["combatants"] is JsonArray arr)
        {
            foreach (var node in arr)
            {
                if (node is not JsonObject c) continue;
                var cid = c["characterId"] is JsonValue cv && cv.TryGetValue<string>(out var cs) ? cs : "";
                var exp = c["expectedRevision"] is JsonValue ev && ev.TryGetValue<int>(out var ei) ? ei : 0;
                var changes = c["changes"] as JsonArray ?? new JsonArray();
                combatants.Add(new CombatantResultChange(cid, exp, changes.OfType<JsonObject>().ToList()));
            }
        }
        var batches = ParseBatches(combatants, out var parseRefusal);
        if (parseRefusal is not null)
            return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Refused(parseRefusal));
        var batchResult = _store.ApplyUniqueActorSheetMutationBatch(
            batches, CharacterAttributeRulesHub.Rules, context.RequestId);
        if (!batchResult.Accepted)
            return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Refused(
                new Refusal(batchResult.Code, batchResult.Message)));
        var revisions = new JsonObject();
        for (var i = 0; i < batchResult.CharacterIds.Count; i++)
            revisions[batchResult.CharacterIds[i]] = batchResult.States[i].Revision;
        var ids = new JsonArray();
        foreach (var id in batchResult.CharacterIds) ids.Add(id);
        var payload = new JsonObject
        {
            ["encounterId"] = encounterId,
            ["appliedCharacterIds"] = ids,
            ["characterRevisions"] = revisions,
        };
        var commit = _kernel.Commit(new CommitRequest(
            Owner,
            $"combatSheetApplication:{encounterId}",
            CanonicalJson.ComputeIntentHash(payload),
            new KernelOperation[] { new PutOperation(MarkerKind, encounterId, MarkerSchemaVersion, payload, 0) }));
        var result = new CombatResultSheetMutationResult(
            batchResult.CharacterIds,
            revisions.ToDictionary(p => p.Key, p => p.Value!.GetValue<int>(), StringComparer.Ordinal));
        switch (commit)
        {
            case CommitResult.Committed committed:
                return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Committed(
                    result, new ReceiptRef(committed.Receipt.ReceiptId, context.RequestId,
                        committed.Receipt.IntentHash, committed.Receipt.Profile)));
            case CommitResult.Replayed replayed:
                return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Replayed(
                    result, new ReceiptRef(replayed.Receipt.ReceiptId, context.RequestId,
                        replayed.Receipt.IntentHash, replayed.Receipt.Profile)));
            case CommitResult.Refused refused:
                return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Refused(
                    refused.RefusalDetail ?? new Refusal("invalid_request", "combat sheet marker commit refused")));
            default:
                return Task.FromResult(MutationResult<CombatResultSheetMutationResult>.Refused(
                    new Refusal("invalid_request", "unknown kernel commit result")));
        }
    }

    static List<(string CharacterId, int? ExpectedRevision, JsonArray Changes)> ParseBatches(
        IReadOnlyList<CombatantResultChange>? combatants, out Refusal? refusal)
    {
        refusal = null;
        var batches = new List<(string, int?, JsonArray)>();
        if (combatants is null) { refusal = new Refusal("invalid_payload", "combatants required"); return batches; }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in combatants)
        {
            if (c is null || string.IsNullOrWhiteSpace(c.CharacterId))
            { refusal = new Refusal("invalid_payload", "combatants[].characterId must be non-empty"); return batches; }
            var id = c.CharacterId.Trim();
            if (!seen.Add(id)) { refusal = new Refusal("invalid_payload", $"duplicate combatant \"{id}\""); return batches; }
            batches.Add((id, (int)c.ExpectedRevision, new JsonArray(c.Changes.Select(ch => (JsonNode?)JsonNode.Parse(ch.ToJsonString())).ToArray())));
        }
        return batches;
    }

    static CombatResultSheetMutationResult ResultFromMarker(JsonObject marker, string encounterId, OperationContext context)
    {
        var ids = (marker["appliedCharacterIds"] as JsonArray)?.Select(n => n?.GetValue<string>() ?? "").ToArray()
            ?? Array.Empty<string>();
        var revs = (marker["characterRevisions"] as JsonObject)?.ToDictionary(p => p.Key, p => p.Value?.GetValue<int>() ?? 0, StringComparer.Ordinal)
            ?? new Dictionary<string, int>(StringComparer.Ordinal);
        return new CombatResultSheetMutationResult(ids, revs);
    }
    static ReceiptRef MarkerReceipt(string encounterId, OperationContext context, JsonObject marker) =>
        new($"rc:combat_sheet:{encounterId}", context.RequestId, CanonicalJson.ComputeIntentHash(marker), null);
}
