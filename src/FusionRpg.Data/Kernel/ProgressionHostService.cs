using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.Progression;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// W11 T11.5e canonical progression host adapter: folds structured practice
/// events + normalized config through ProgressionFoldCore and persists the
/// resulting meta/build per (chat session, character) in DataKernel kind
/// gameProgressionState. Scope is validated against GameFlowStore (required
/// chat session + campaign headers, actor membership); no prose/tag parsing,
/// no second progression store.
/// </summary>
public sealed class ProgressionHostService
{
    public const string Owner = "rpg";
    public const string KindName = "gameProgressionState";
    public const int SchemaVersion = 1;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;

    public ProgressionHostService(DataKernel kernel, GameFlowStore flow)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        if (_kernel.ListKinds().All(k => k.Kind != KindName))
            _kernel.RegisterKind(new KindDefinition(KindName, Owner, SchemaVersion, (data, _) => ValidatePayload(data)));
    }

    static IReadOnlyList<string>? ValidatePayload(JsonNode? node)
    {
        if (node is not JsonObject o) return new[] { "progression state must be an object" };
        var issues = new List<string>();
        if (o["sessionId"] is not JsonValue sv || !sv.TryGetValue<string>(out var sid) || string.IsNullOrWhiteSpace(sid))
            issues.Add("sessionId is required");
        if (o["characterId"] is not JsonValue cv || !cv.TryGetValue<string>(out var cid) || string.IsNullOrWhiteSpace(cid))
            issues.Add("characterId is required");
        if (o["meta"] is not JsonObject) issues.Add("meta must be an object");
        return issues.Count == 0 ? null : issues;
    }

    static bool ActorInSession(GameFlowStore flow, string actorId, string sessionId)
    {
        var session = flow.GetChatSession(sessionId);
        if (session is null) return false;
        if (session.CharacterIds.Contains(actorId)) return true;
        var party = flow.GetPartyForChat(session.Id);
        return party is not null && (party.LeaderCharacterId == actorId || party.Members.Any(m => m.CharacterId == actorId));
    }

    Refusal? CheckScope(string sessionId, string characterId, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return new Refusal("invalid_payload", "sessionId is required");
        if (string.IsNullOrWhiteSpace(characterId)) return new Refusal("invalid_payload", "characterId is required");
        if (string.IsNullOrWhiteSpace(context.ChatSessionId))
            return new Refusal("scope_mismatch", "context chatSessionId header is required (fail closed)");
        if (string.IsNullOrWhiteSpace(context.CampaignId))
            return new Refusal("scope_mismatch", "context campaignId header is required (fail closed)");
        if (!string.Equals(context.ChatSessionId!.Trim(), sessionId.Trim(), StringComparison.Ordinal))
            return new Refusal("scope_mismatch", $"sessionId \"{sessionId}\" does not match context chatSessionId (fail closed)");
        var session = _flow.GetChatSession(sessionId.Trim());
        if (session is null) return new Refusal("chat_session_not_found", $"Chat session \"{sessionId}\" not found");
        if (!string.Equals(session.CampaignId, context.CampaignId!.Trim(), StringComparison.Ordinal))
            return new Refusal("scope_mismatch", $"chat session campaign \"{session.CampaignId}\" does not match context campaignId (fail closed)");
        if (!ActorInSession(_flow, characterId.Trim(), session.Id))
            return new Refusal("scope_mismatch", $"character \"{characterId}\" is not in chat session \"{session.Id}\" (fail closed)");
        return null;
    }

    public MutationResult<JsonObject> Fold(
        string sessionId, string characterId, JsonObject input, int? expectedRevision, OperationContext context)
    {
        if (CheckScope(sessionId, characterId, context) is { } scopeRefusal)
            return MutationResult<JsonObject>.Refused(scopeRefusal);
        if (input is null) return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "fold input is required"));
        if (input["events"] is not JsonArray events)
            return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "fold input requires structured events array"));
        var key = $"{sessionId.Trim()}:{characterId.Trim()}";
        var existing = _kernel.GetRecord(KindName, key);
        var current = existing?.Revision ?? 0;
        if (expectedRevision.HasValue && expectedRevision.Value != current)
            return MutationResult<JsonObject>.Refused(new Refusal("stale_revision", "progression state revision is stale"));
        var existingData = existing?.Data as JsonObject;
        var meta = existingData?["meta"] is JsonObject m ? (JsonObject)JsonNode.Parse(m.ToJsonString())! : new JsonObject();
        var build = existingData?["build"] is JsonObject b ? (JsonObject)JsonNode.Parse(b.ToJsonString())! : new JsonObject();
        var fold = ProgressionFoldCore.Fold(
            input["config"], events, meta, build,
            input["confirmedEvents"] as JsonArray,
            input["context"] as JsonObject,
            input["turnRef"] is JsonValue tv && tv.TryGetValue<string>(out var turnRef) ? turnRef : null,
            input["atMinute"] is JsonValue av && av.TryGetValue<double>(out var at) ? at : null,
            input["manualTracks"] as JsonArray,
            input["sourceRef"] as JsonObject);
        var payload = new JsonObject
        {
            ["sessionId"] = sessionId.Trim(),
            ["characterId"] = characterId.Trim(),
            ["meta"] = JsonNode.Parse(fold["meta"]!.ToJsonString()),
            ["build"] = JsonNode.Parse(fold["build"]!.ToJsonString()),
        };
        var commit = _kernel.Commit(new CommitRequest(Owner, context.RequestId,
            CanonicalJson.ComputeIntentHash(payload),
            new KernelOperation[] { new PutOperation(KindName, key, SchemaVersion, payload, current) }));
        JsonObject Result(int revision)
        {
            var copy = (JsonObject)JsonNode.Parse(fold.ToJsonString())!;
            copy["stateRevision"] = revision;
            return copy;
        }
        switch (commit)
        {
            case CommitResult.Committed committed:
                return MutationResult<JsonObject>.Committed(Result((int)(current + 1)),
                    new ReceiptRef(committed.Receipt.ReceiptId, committed.Receipt.RequestId, committed.Receipt.IntentHash, committed.Receipt.Profile));
            case CommitResult.Replayed replayed:
                return MutationResult<JsonObject>.Replayed(Result((int)(current + 1)),
                    new ReceiptRef(replayed.Receipt.ReceiptId, replayed.Receipt.RequestId, replayed.Receipt.IntentHash, replayed.Receipt.Profile));
            case CommitResult.Refused refused:
                return MutationResult<JsonObject>.Refused(
                    refused.RefusalDetail ?? new Refusal("invalid_request", "progression state commit refused"));
            default:
                return MutationResult<JsonObject>.Refused(new Refusal("invalid_request", "unknown kernel commit result"));
        }
    }

    public ReadResult<JsonObject> Read(string sessionId, string characterId, OperationContext context)
    {
        if (CheckScope(sessionId, characterId, context) is { } scopeRefusal)
            return ReadResult<JsonObject>.Refused(scopeRefusal);
        var record = _kernel.GetRecord(KindName, $"{sessionId.Trim()}:{characterId.Trim()}");
        if (record?.Data is not JsonObject data)
            return ReadResult<JsonObject>.Refused(new Refusal("not_found", "progression state not found"));
        return ReadResult<JsonObject>.Success(new JsonObject
        {
            ["revision"] = record.Revision,
            ["state"] = JsonNode.Parse(data.ToJsonString()),
        });
    }
}
