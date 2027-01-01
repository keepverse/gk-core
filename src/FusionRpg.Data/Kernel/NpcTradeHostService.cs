using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Trade;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// W11 T11.5e NPC trade host adapter and record owner: NPC trade state and
/// idempotent trade receipts live in the canonical DataKernel; player state
/// comes from the canonical CharacterCarriedInventoryStore and is committed in
/// the same kernel transaction as the NPC state/receipt (no second bag/coin
/// store). Trade decisions delegate to TradeTransactionCore; no prose parsing.
/// </summary>
public sealed class NpcTradeHostService
{
    public const string Owner = "rpg";
    public const string NpcKind = "npcTradeState";
    public const string ReceiptKind = "npcTradeReceipt";
    public const int SchemaVersion = 1;
    static readonly JsonObject CoinFields = new()
    {
        ["cp"] = "coinCp", ["sp"] = "coinSp", ["gp"] = "coinGp", ["pp"] = "coinPp",
    };

    readonly DataKernel _kernel;
    readonly CharacterCarriedInventoryStore _inventory;
    readonly RpgStore _store;
    readonly GameFlowStore _flow;

    public NpcTradeHostService(
        DataKernel kernel, CharacterCarriedInventoryStore inventory, RpgStore store, GameFlowStore flow)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        if (_kernel.ListKinds().All(k => k.Kind != NpcKind))
            _kernel.RegisterKind(new KindDefinition(NpcKind, Owner, SchemaVersion, (data, _) => ValidateNpc(data)));
        if (_kernel.ListKinds().All(k => k.Kind != ReceiptKind))
            _kernel.RegisterKind(new KindDefinition(ReceiptKind, Owner, SchemaVersion, (data, _) => ValidateReceipt(data)));
    }

    static IReadOnlyList<string>? ValidateNpc(JsonNode? node)
    {
        if (node is not JsonObject o) return new[] { "npc trade state must be an object" };
        var issues = new List<string>();
        if (o["campaignId"] is not JsonValue cv || !cv.TryGetValue<string>(out var c) || string.IsNullOrWhiteSpace(c))
            issues.Add("campaignId is required");
        if (o["npcId"] is not JsonValue nv || !nv.TryGetValue<string>(out var n) || string.IsNullOrWhiteSpace(n))
            issues.Add("npcId is required");
        if (o["data"] is not JsonObject) issues.Add("data must be an object");
        return issues.Count == 0 ? null : issues;
    }
    static IReadOnlyList<string>? ValidateReceipt(JsonNode? node)
    {
        if (node is not JsonObject o) return new[] { "npc trade receipt must be an object" };
        var issues = new List<string>();
        if (o["requestId"] is not JsonValue rv || !rv.TryGetValue<string>(out var r) || string.IsNullOrWhiteSpace(r))
            issues.Add("requestId is required");
        if (o["requestHash"] is not JsonValue hv2 || !hv2.TryGetValue<string>(out var hash) || string.IsNullOrWhiteSpace(hash))
            issues.Add("requestHash is required");
        if (o["outcome"] is not JsonObject) issues.Add("outcome must be an object");
        return issues.Count == 0 ? null : issues;
    }

    public MutationResult<JsonObject> PutNpc(
        string campaignId, string npcId, JsonObject data, int? expectedRevision, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(campaignId) || string.IsNullOrWhiteSpace(npcId))
            return MutationResult<JsonObject>.Refused(new Refusal("invalid_request", "campaignId and npcId are required"));
        if (data is null) return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "data is required"));
        if (string.IsNullOrWhiteSpace(context.CampaignId) || context.CampaignId.Trim() != campaignId.Trim())
            return MutationResult<JsonObject>.Refused(new Refusal("scope_mismatch", "context campaignId does not match NPC trade campaignId (fail closed)"));
        if (string.IsNullOrWhiteSpace(context.ChatSessionId))
            return MutationResult<JsonObject>.Refused(new Refusal("scope_mismatch", "context chatSessionId header is required for NPC state writes (fail closed)"));
        var putSession = _flow.GetChatSession(context.ChatSessionId!.Trim());
        if (putSession is null)
            return MutationResult<JsonObject>.Refused(new Refusal("scope_mismatch", "context chat session not found (fail closed)"));
        if (putSession.CampaignId != campaignId.Trim())
            return MutationResult<JsonObject>.Refused(new Refusal("scope_mismatch", "chat session campaign does not match NPC trade campaign (fail closed)"));
        var id = $"{campaignId.Trim()}:{npcId.Trim()}";
        var existing = _kernel.GetRecord(NpcKind, id);
        var current = existing?.Revision ?? 0;
        if (expectedRevision.HasValue && expectedRevision.Value != current)
            return MutationResult<JsonObject>.Refused(new Refusal("stale_revision", "npc trade state revision is stale"));
        var payload = new JsonObject
        {
            ["campaignId"] = campaignId.Trim(),
            ["npcId"] = npcId.Trim(),
            ["data"] = JsonNode.Parse(data.ToJsonString()),
        };
        var commit = _kernel.Commit(new CommitRequest(Owner, context.RequestId,
            CanonicalJson.ComputeIntentHash(payload),
            new KernelOperation[] { new PutOperation(NpcKind, id, SchemaVersion, payload, current) }));
        return commit switch
        {
            CommitResult.Committed committed => MutationResult<JsonObject>.Committed(payload,
                new ReceiptRef(committed.Receipt.ReceiptId, committed.Receipt.RequestId, committed.Receipt.IntentHash, committed.Receipt.Profile)),
            CommitResult.Replayed replayed => MutationResult<JsonObject>.Replayed(payload,
                new ReceiptRef(replayed.Receipt.ReceiptId, replayed.Receipt.RequestId, replayed.Receipt.IntentHash, replayed.Receipt.Profile)),
            CommitResult.Refused refused => MutationResult<JsonObject>.Refused(
                refused.RefusalDetail ?? new Refusal("invalid_request", "npc trade state put refused")),
            _ => MutationResult<JsonObject>.Refused(new Refusal("invalid_request", "unknown kernel commit result")),
        };
    }

    public ReadResult<JsonObject> ReadNpc(string campaignId, string npcId, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(campaignId) || string.IsNullOrWhiteSpace(npcId))
            return ReadResult<JsonObject>.Refused(new Refusal("invalid_payload", "campaignId and npcId are required"));
        if (string.IsNullOrWhiteSpace(context.ChatSessionId))
            return ReadResult<JsonObject>.Refused(new Refusal("scope_mismatch", "context chatSessionId header is required for NPC state reads (fail closed)"));
        if (string.IsNullOrWhiteSpace(context.CampaignId) || context.CampaignId.Trim() != campaignId.Trim())
            return ReadResult<JsonObject>.Refused(new Refusal("scope_mismatch", "context campaignId does not match NPC trade campaignId (fail closed)"));
        var session = _flow.GetChatSession(context.ChatSessionId!.Trim());
        if (session is null) return ReadResult<JsonObject>.Refused(new Refusal("scope_mismatch", "context chat session not found (fail closed)"));
        if (session.CampaignId != campaignId.Trim())
            return ReadResult<JsonObject>.Refused(new Refusal("scope_mismatch", "chat session campaign does not match NPC trade campaign (fail closed)"));
        var rec = _kernel.GetRecord(NpcKind, $"{campaignId.Trim()}:{npcId.Trim()}");
        if (rec is null) return ReadResult<JsonObject>.Refused(new Refusal("not_found", $"NPC trade state \"{campaignId}:{npcId}\" not found"));
        if (rec.Data is not JsonObject payload)
            return ReadResult<JsonObject>.Refused(new Refusal("invalid_payload", "NPC trade state is malformed"));
        return ReadResult<JsonObject>.Success(new JsonObject
        {
            ["revision"] = rec.Revision,
            ["campaignId"] = JsonNode.Parse(payload["campaignId"]!.ToJsonString()),
            ["npcId"] = JsonNode.Parse(payload["npcId"]!.ToJsonString()),
            ["data"] = JsonNode.Parse(payload["data"]!.ToJsonString()),
        });
    }

    static JsonObject Refuse(string code, string message) =>
        new() { ["ok"] = false, ["status"] = "refused", ["refusal"] = new JsonObject { ["code"] = code, ["message"] = message }, ["receipt"] = null };

    public JsonObject ExecuteTrade(JsonObject request, OperationContext context, TradeItemLookup? lookup = null)
    {
        if (request is null) return Refuse("invalid_request", "trade request is required");
        string? S(string key) => request[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : null;
        var kind = S("kind") ?? "";
        var campaignId = S("campaignId") ?? "";
        var characterId = S("characterId") ?? "";
        var npcId = S("npcId") ?? "";
        var requestId = S("requestId") ?? "";
        if (kind is not ("sell" or "buy" or "barter") || campaignId.Length == 0 || characterId.Length == 0
            || npcId.Length == 0 || requestId.Length == 0)
            return Refuse("invalid_request", "trade requires kind sell|buy|barter, campaignId, characterId, npcId, requestId");
        if (string.IsNullOrWhiteSpace(context.CampaignId) || context.CampaignId != campaignId)
            return Refuse("scope_mismatch", "context campaignId does not match trade campaignId (fail closed)");
        if (string.IsNullOrWhiteSpace(context.ChatSessionId))
            return Refuse("scope_mismatch", "context chatSessionId header is required for NPC trade (fail closed)");
        {
            var session = _flow.GetChatSession(context.ChatSessionId!.Trim());
            if (session is null) return Refuse("scope_mismatch", "context chat session not found");
            if (session.CampaignId != campaignId) return Refuse("scope_mismatch", "chat session campaign does not match trade campaign");
            var party = _flow.GetPartyForChat(session.Id);
            var allowed = session.CharacterIds.Contains(characterId)
                || (party is not null && (party.LeaderCharacterId == characterId || party.Members.Any(m => m.CharacterId == characterId)));
            if (!allowed) return Refuse("scope_mismatch", $"character \"{characterId}\" is not in trade chat session scope (fail closed)");
        }
        if (_store.GetUniqueActor(characterId) is null)
            return Refuse("character_not_found", $"Character \"{characterId}\" not found");
        var receiptId = $"{campaignId}:{npcId}:{requestId}";
        var tradeHash = CanonicalJson.ComputeIntentHash(request);
        if (_kernel.GetRecord(ReceiptKind, receiptId)?.Data is JsonObject prior)
        {
            if (prior["requestHash"] is not JsonValue priorHash || !priorHash.TryGetValue<string>(out var storedHash)
                || storedHash != tradeHash)
                return Refuse("idempotency_conflict", "trade requestId was reused with a different payload (fail closed)");
            return new JsonObject
            {
                ["ok"] = true, ["status"] = "replayed",
                ["outcome"] = JsonNode.Parse(prior["outcome"]!.ToJsonString()),
                ["receiptId"] = receiptId,
                ["characterRevision"] = JsonNode.Parse(prior["characterRevision"]!.ToJsonString()),
                ["npcRevision"] = JsonNode.Parse(prior["npcRevision"]!.ToJsonString()),
            };
        }
        var carriedRecord = _kernel.GetRecord(CharacterCarriedInventoryStore.KindName, characterId);
        if (carriedRecord is null) return Refuse("character_not_found", "Character carried inventory state not found");
        var characterRecord = _inventory.ReadStateForTrade(characterId);
        var npcRecord = _kernel.GetRecord(NpcKind, $"{campaignId}:{npcId}");
        var npcData = npcRecord?.Data is JsonObject np ? np["data"] as JsonObject : null;
        JsonObject? npcEnvelope = null;
        if (npcRecord is not null && npcData is not null)
            npcEnvelope = new JsonObject { ["revision"] = npcRecord.Revision, ["data"] = JsonNode.Parse(npcData.ToJsonString()) };
        var tradeInput = (JsonObject)JsonNode.Parse(request.ToJsonString())!;
        var result = kind switch
        {
            "sell" => TradeTransactionCore.Sell(characterRecord, npcEnvelope, tradeInput, CoinFields, lookup),
            "buy" => TradeTransactionCore.Buy(characterRecord, npcEnvelope, tradeInput, CoinFields, lookup),
            _ => TradeTransactionCore.Barter(characterRecord, npcEnvelope, tradeInput, CoinFields, lookup),
        };
        if (result["ok"] is not JsonValue okv || !okv.TryGetValue<bool>(out var ok) || !ok)
            return result;
        var nextCharacter = result["nextCharacter"] as JsonObject;
        var nextNpc = result["nextNpc"] as JsonObject;
        var outcome = result["outcome"] as JsonObject;
        if (nextCharacter is null || nextNpc is null || outcome is null)
            return Refuse("invalid_response", "trade planner produced no state");
        var newCharacterRev = carriedRecord.Revision + 1;
        var characterPayload = CharacterCarriedInventoryStore.TradePayloadFromState(characterId, nextCharacter, (int)newCharacterRev);
        var newNpcRev = (npcRecord?.Revision ?? 0) + 1;
        var npcPayload = new JsonObject
        {
            ["campaignId"] = campaignId, ["npcId"] = npcId,
            ["data"] = JsonNode.Parse(nextNpc.ToJsonString()),
        };
        var receiptPayload = new JsonObject
        {
            ["campaignId"] = campaignId, ["npcId"] = npcId, ["characterId"] = characterId,
            ["requestId"] = requestId, ["kind"] = kind, ["requestHash"] = tradeHash,
            ["outcome"] = JsonNode.Parse(outcome.ToJsonString()),
            ["characterRevision"] = newCharacterRev,
            ["npcRevision"] = newNpcRev,
        };
        var operations = new List<KernelOperation>
        {
            new PutOperation(CharacterCarriedInventoryStore.KindName, characterId, CharacterCarriedInventoryStore.SchemaVersion,
                characterPayload, carriedRecord.Revision),
            new PutOperation(NpcKind, $"{campaignId}:{npcId}", SchemaVersion, npcPayload, npcRecord?.Revision ?? 0),
            new PutOperation(ReceiptKind, receiptId, SchemaVersion, receiptPayload, 0),
        };
        var commit = _kernel.Commit(new CommitRequest(Owner, $"npcTrade:{receiptId}",
            CanonicalJson.ComputeIntentHash(receiptPayload), operations.ToArray()));
        switch (commit)
        {
            case CommitResult.Committed:
                return new JsonObject
                {
                    ["ok"] = true, ["status"] = "committed",
                    ["outcome"] = JsonNode.Parse(outcome.ToJsonString()),
                    ["receiptId"] = receiptId,
                    ["characterRevision"] = newCharacterRev,
                    ["npcRevision"] = newNpcRev,
                };
            case CommitResult.Replayed:
                return new JsonObject
                {
                    ["ok"] = true, ["status"] = "replayed",
                    ["outcome"] = JsonNode.Parse(outcome.ToJsonString()),
                    ["receiptId"] = receiptId,
                    ["characterRevision"] = newCharacterRev,
                    ["npcRevision"] = newNpcRev,
                };
            case CommitResult.Refused refused:
                return Refuse(refused.RefusalDetail?.Code ?? "invalid_request",
                    refused.RefusalDetail?.Message ?? "trade commit refused");
            default:
                return Refuse("invalid_request", "unknown kernel commit result");
        }
    }
}
