using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Core.GameFlow;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// W11 T11.5e canonical party/experience host persistence over DataKernel kind
/// gamePartyExperience keyed by chat session. Stores structured party roster,
/// NPC roster, companions/noncombatants and experience/class-tree overlay state
/// with CAS revision; every read/write validates gateway session/campaign/party
/// scope against GameFlowStore (fail closed). Class-tree updates delegate to
/// MarinaraClassTreeCore and persist the resulting overlay.
/// </summary>
public sealed class PartyExperienceStore
{
    public const string Owner = "rpg";
    public const string KindName = "gamePartyExperience";
    public const int SchemaVersion = 1;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;

    public PartyExperienceStore(DataKernel kernel, GameFlowStore flow)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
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

    Refusal? CheckScope(string sessionId, OperationContext context, out ChatSessionNode? session)
    {
        session = null;
        if (string.IsNullOrWhiteSpace(sessionId))
            return new Refusal("invalid_payload", "sessionId is required");
        if (string.IsNullOrWhiteSpace(context.ChatSessionId))
            return new Refusal("scope_mismatch", "context chatSessionId header is required (fail closed)");
        if (string.IsNullOrWhiteSpace(context.CampaignId))
            return new Refusal("scope_mismatch", "context campaignId header is required (fail closed)");
        if (!string.Equals(context.ChatSessionId!.Trim(), sessionId.Trim(), StringComparison.Ordinal))
            return new Refusal("scope_mismatch", $"sessionId \"{sessionId}\" does not match context chatSessionId (fail closed)");
        session = _flow.GetChatSession(sessionId.Trim());
        if (session is null)
            return new Refusal("chat_session_not_found", $"Chat session \"{sessionId}\" not found");
        if (!string.Equals(session.CampaignId, context.CampaignId!.Trim(), StringComparison.Ordinal))
            return new Refusal("scope_mismatch", $"chat session campaign \"{session.CampaignId}\" does not match context campaignId (fail closed)");
        return null;
    }

    bool ActorInSession(string actorId, ChatSessionNode session)
    {
        if (session.CharacterIds.Contains(actorId)) return true;
        var party = _flow.GetPartyForChat(session.Id);
        return party is not null && (party.LeaderCharacterId == actorId || party.Members.Any(m => m.CharacterId == actorId));
    }

    public ReadResult<JsonObject> Read(string sessionId, OperationContext context)
    {
        if (CheckScope(sessionId, context, out _) is { } scopeRefusal)
            return ReadResult<JsonObject>.Refused(scopeRefusal);
        var record = _kernel.GetRecord(KindName, sessionId.Trim());
        if (record?.Data is not JsonObject data)
            return ReadResult<JsonObject>.Refused(new Refusal("not_found", $"party experience state \"{sessionId}\" not found"));
        return ReadResult<JsonObject>.Success(new JsonObject
        {
            ["revision"] = record.Revision,
            ["state"] = JsonNode.Parse(data.ToJsonString()),
        });
    }

    public MutationResult<JsonObject> Save(JsonObject state, int? expectedRevision, OperationContext context)
    {
        if (state is null) return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "state is required"));
        var sessionId = state["sessionId"] is JsonValue sv && sv.TryGetValue<string>(out var sid) ? sid.Trim() : "";
        if (CheckScope(sessionId, context, out var session) is { } scopeRefusal)
            return MutationResult<JsonObject>.Refused(scopeRefusal);
        if (state["chatId"] is JsonValue cv && cv.TryGetValue<string>(out var chatId)
            && chatId.Length > 0 && !string.Equals(chatId, session!.ChatRef.ChatId, StringComparison.Ordinal))
            return MutationResult<JsonObject>.Refused(new Refusal("scope_mismatch", "state chatId does not match chat session chatId (fail closed)"));
        if (state["partyCharacterIds"] is JsonArray partyIds)
            foreach (var n in partyIds)
            {
                var actorId = n is JsonValue av && av.TryGetValue<string>(out var a) ? a.Trim() : "";
                if (actorId.Length == 0)
                    return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "partyCharacterIds entries must be non-empty strings"));
                if (!ActorInSession(actorId, session!))
                    return MutationResult<JsonObject>.Refused(new Refusal("scope_mismatch",
                        $"character \"{actorId}\" is not in chat session \"{session!.Id}\" (fail closed)"));
            }
        var existing = _kernel.GetRecord(KindName, sessionId);
        var current = existing?.Revision ?? 0;
        if (expectedRevision.HasValue && expectedRevision.Value != current)
            return MutationResult<JsonObject>.Refused(new Refusal("stale_revision", "party experience revision is stale"));
        var payload = (JsonObject)JsonNode.Parse(state.ToJsonString())!;
        payload["revision"] = (int)(current + 1);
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

    /// <summary>
    /// Applies a structured Marinara class-tree change to the stored party
    /// experience overlay (canonical host consumer of MarinaraClassTreeCore).
    /// Refuses out-of-scope actors and class-tree refusals; persists the updated
    /// overlay under CAS in the same party-experience record.
    /// </summary>
    public MutationResult<JsonObject> ApplyClassTreeChange(
        string sessionId, string characterId, JsonObject input, JsonObject classCatalog,
        int? expectedRevision, OperationContext context)
    {
        var actorId = (characterId ?? "").Trim();
        if (actorId.Length == 0)
            return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "characterId is required"));
        if (CheckScope(sessionId, context, out var session) is { } scopeRefusal)
            return MutationResult<JsonObject>.Refused(scopeRefusal);
        if (!ActorInSession(actorId, session!))
            return MutationResult<JsonObject>.Refused(new Refusal("scope_mismatch",
                $"character \"{actorId}\" is not in chat session \"{session!.Id}\" (fail closed)"));
        if (classCatalog is null || classCatalog["classes"] is not JsonObject)
            return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "classCatalog.classes is required"));
        var existing = _kernel.GetRecord(KindName, sessionId.Trim());
        if (expectedRevision.HasValue && expectedRevision.Value != (existing?.Revision ?? 0))
            return MutationResult<JsonObject>.Refused(new Refusal("stale_revision", "party experience revision is stale"));
        var state = existing?.Data is JsonObject data
            ? (JsonObject)JsonNode.Parse(data.ToJsonString())!
            : new JsonObject { ["sessionId"] = sessionId.Trim(), ["partyCharacterIds"] = new JsonArray() };
        var overlay = state["classTreeOverlay"] is JsonObject ov ? ov
            : (JsonObject)(state["classTreeOverlay"] = new JsonObject());
        var current = overlay[actorId] as JsonObject;
        var changed = MarinaraClassTreeCore.ChangeClassTree(current, input, classCatalog);
        if (changed["refusal"] is JsonValue rv && rv.TryGetValue<string>(out var refusalText) && refusalText.Length > 0)
            return MutationResult<JsonObject>.Refused(new Refusal("class_tree_refused", refusalText));
        overlay[actorId] = JsonNode.Parse(changed["progression"]!.ToJsonString());
        var saved = Save(state, expectedRevision, context);
        if (!saved.Ok) return saved;
        var patch = new JsonObject
        {
            ["progression"] = JsonNode.Parse(changed["progression"]!.ToJsonString()),
            ["patch"] = JsonNode.Parse(changed["patch"]!.ToJsonString()),
            ["dropped"] = JsonNode.Parse(changed["dropped"]!.ToJsonString()),
            ["partyRevision"] = saved.Value!["revision"] is JsonValue revv && revv.TryGetValue<int>(out var rev) ? rev : 0,
        };
        return saved.Status == MutationStatus.Replayed
            ? MutationResult<JsonObject>.Replayed(patch, saved.Receipt!)
            : MutationResult<JsonObject>.Committed(patch, saved.Receipt!);
    }
}
