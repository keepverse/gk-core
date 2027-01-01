using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// W11 T11.5e canonical party/experience host persistence over DataKernel kind
/// gamePartyExperience keyed by chat session. Stores structured party roster,
/// NPC roster, companions/noncombatants and experience/class-tree overlay state
/// with CAS revision; no second party store.
/// </summary>
public sealed class PartyExperienceStore
{
    public const string Owner = "rpg";
    public const string KindName = "gamePartyExperience";
    public const int SchemaVersion = 1;
    readonly DataKernel _kernel;

    public PartyExperienceStore(DataKernel kernel)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        if (_kernel.ListKinds().All(k => k.Kind != KindName))
            _kernel.RegisterKind(new KindDefinition(KindName, Owner, SchemaVersion, (data, _) => ValidatePayload(data)));
    }
    static IReadOnlyList<string>? ValidatePayload(JsonNode? node)
    {
        if (node is not JsonObject o) return new[] { "party experience state must be an object" };
        var issues = new List<string>();
        if (o["sessionId"] is not JsonValue sv || !sv.TryGetValue<string>(out var sid) || string.IsNullOrWhiteSpace(sid))
            issues.Add("sessionId is required");
        if (o["partyCharacterIds"] is not JsonArray) issues.Add("partyCharacterIds must be an array");
        if (o["gameNpcs"] is not null && o["gameNpcs"] is not JsonArray) issues.Add("gameNpcs must be an array");
        if (o["classTreeOverlay"] is not null && o["classTreeOverlay"] is not JsonObject) issues.Add("classTreeOverlay must be an object");
        return issues.Count == 0 ? null : issues;
    }

    public JsonObject? Read(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return null;
        var record = _kernel.GetRecord(KindName, sessionId.Trim());
        if (record?.Data is not JsonObject data) return null;
        return new JsonObject
        {
            ["revision"] = record.Revision,
            ["state"] = JsonNode.Parse(data.ToJsonString()),
        };
    }

    public MutationResult<JsonObject> Save(JsonObject state, int? expectedRevision, OperationContext context)
    {
        if (state is null) return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "state is required"));
        var sessionId = state["sessionId"] is JsonValue sv && sv.TryGetValue<string>(out var sid) ? sid.Trim() : "";
        if (sessionId.Length == 0) return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "sessionId is required"));
        var existing = _kernel.GetRecord(KindName, sessionId);
        var current = existing?.Revision ?? 0;
        if (expectedRevision.HasValue && expectedRevision.Value != current)
            return MutationResult<JsonObject>.Refused(new Refusal("stale_revision", "party experience revision is stale"));
        var payload = (JsonObject)JsonNode.Parse(state.ToJsonString())!;
        payload["revision"] = current + 1;
        var commit = _kernel.Commit(new CommitRequest(Owner, context.RequestId,
            CanonicalJson.ComputeIntentHash(payload),
            new KernelOperation[] { new PutOperation(KindName, sessionId, SchemaVersion, payload, current) }));
        return commit switch
        {
            CommitResult.Committed committed => MutationResult<JsonObject>.Committed(payload,
                new ReceiptRef(committed.Receipt.ReceiptId, committed.Receipt.RequestId, committed.Receipt.IntentHash, committed.Receipt.Profile)),
            CommitResult.Replayed replayed => MutationResult<JsonObject>.Replayed(payload,
                new ReceiptRef(replayed.Receipt.ReceiptId, replayed.Receipt.RequestId, replayed.Receipt.IntentHash, replayed.Receipt.Profile)),
            CommitResult.Refused refused => MutationResult<JsonObject>.Refused(
                refused.RefusalDetail ?? new Refusal("invalid_request", "party experience save refused")),
            _ => MutationResult<JsonObject>.Refused(new Refusal("invalid_request", "unknown kernel commit result")),
        };
    }
}
