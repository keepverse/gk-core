using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.MapBridge;
using FusionRpg.Data.Kernel;

namespace FusionRpg.Server;

/// <summary>
/// W9 host adapter over the canonical GameFlow map FSM (ADR-0072): validates
/// campaign/chat/map scope, applies lawful bridge outcome transitions/D4
/// regeneration, closes sessions for end-session defeat outcomes, and delegates
/// respawn/world-patch application to optional bridge ports.
/// </summary>
public sealed class MapGatewayService : MapOutcomeApplyPort, MapDefeatOutcomePort
{
    readonly GameFlowStore _flow;
    readonly HeroRespawnPort? _heroRespawn;

    public MapGatewayService(GameFlowStore flow, HeroRespawnPort? heroRespawn = null)
    {
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _heroRespawn = heroRespawn;
    }

    static Refusal Refuse(string code, string message) => new(code, message);

    static ReceiptRef ToRef(Receipt receipt) =>
        new(receipt.ReceiptId, receipt.RequestId, receipt.IntentHash, receipt.Profile);

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string Str0(JsonNode? node) => Str(node) ?? "";

    public Task<MutationResult<MapOutcomeResult>> ApplyMapOutcomeAsync(MapOutcomeRequest request, OperationContext context)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.CampaignId) || string.IsNullOrWhiteSpace(request.MapInstanceId))
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                Refuse("invalid_request", "map outcome requires campaignId and mapInstanceId")));
        if (!string.IsNullOrWhiteSpace(context.CampaignId) && context.CampaignId != request.CampaignId)
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                Refuse("scope_mismatch", $"payload campaignId \"{request.CampaignId}\" does not match context campaignId \"{context.CampaignId}\" (fail closed)")));
        if (!string.IsNullOrWhiteSpace(context.MapInstanceId) && context.MapInstanceId != request.MapInstanceId)
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                Refuse("scope_mismatch", $"payload mapInstanceId \"{request.MapInstanceId}\" does not match context mapInstanceId \"{context.MapInstanceId}\" (fail closed)")));
        if (!string.IsNullOrWhiteSpace(context.ChatSessionId) && !string.IsNullOrWhiteSpace(request.ChatSessionId)
            && context.ChatSessionId != request.ChatSessionId)
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                Refuse("scope_mismatch", $"payload chatSessionId \"{request.ChatSessionId}\" does not match context chatSessionId \"{context.ChatSessionId}\" (fail closed)")));

        var state = _flow.GetState();
        if (!state.MapInstances.TryGetValue(request.MapInstanceId, out var map))
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                Refuse("map_not_found", $"Map instance \"{request.MapInstanceId}\" not found")));
        if (map.CampaignId != request.CampaignId)
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                Refuse("campaign_mismatch", $"Map instance \"{request.MapInstanceId}\" belongs to campaign \"{map.CampaignId}\", not \"{request.CampaignId}\"")));
        var chatSessionId = !string.IsNullOrWhiteSpace(request.ChatSessionId) ? request.ChatSessionId : context.ChatSessionId;
        ChatSessionNode? session = null;
        if (!string.IsNullOrWhiteSpace(chatSessionId))
        {
            if (!state.ChatSessions.TryGetValue(chatSessionId!, out session))
                return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                    Refuse("chat_session_not_found", $"Chat session \"{chatSessionId}\" not found")));
            if (session.CampaignId != request.CampaignId)
                return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                    Refuse("scope_mismatch", $"chat session \"{chatSessionId}\" belongs to campaign \"{session.CampaignId}\", not \"{request.CampaignId}\" (fail closed)")));
        }
        var sessionActive = session is not null && session.ActiveMapInstanceId == request.MapInstanceId;
        var liveLease = map.Runtime is not null;
        var decision = MapLifecycleCore.ApplyOutcome(map.State, request.Outcome, sessionActive, liveLease);
        if (!(decision["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var accepted) && accepted))
        {
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                Refuse(Str0(decision["code"]), Str0(decision["message"]))));
        }
        var target = MapLifecycleCore.ParseState(Str0(decision["to"]));
        if (target is null)
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                Refuse("invalid_outcome", "map outcome did not resolve to a target state")));
        var regenerate = decision["regenerate"] is JsonValue rv && rv.TryGetValue<bool>(out var regen) && regen;
        var command = new GameFlowCommand.ApplyMapBridgeOutcome(
            request.MapInstanceId, target.Value, regenerate, request.SaveRef);
        var commit = _flow.ApplyCommand(command, new GameFlowCommitOptions { RequestId = context.RequestId });
        if (commit is GameFlowCommitResult.Refused refused)
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                new Refusal(refused.Refusal.Code, refused.Refusal.Message, refused.Refusal.Details),
                refused.Receipt is null ? null : ToRef(refused.Receipt)));
        if (commit is not GameFlowCommitResult.Committed committed)
            return Task.FromResult(MutationResult<MapOutcomeResult>.Refused(
                Refuse("invalid_request", "unknown commit result")));
        var current = committed.State.MapInstances[request.MapInstanceId];
        var tickable = decision["tickable"] is JsonValue tv && tv.TryGetValue<bool>(out var tick) && tick;
        var view = new MapOutcomeResult(
            request.MapInstanceId, Str0(decision["from"]), MapLifecycleCore.Wire(current.State),
            regenerate, tickable, current.SaveRef);
        var receipt = ToRef(committed.Receipt);
        return Task.FromResult(committed.Status == "replayed"
            ? MutationResult<MapOutcomeResult>.Replayed(view, receipt)
            : MutationResult<MapOutcomeResult>.Committed(view, receipt));
    }

    public async Task<MutationResult<ProposeDefeatOutcomeResult>> ApplyDefeatOutcomeAsync(
        ProposeDefeatOutcomeRequest request, OperationContext context)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.CampaignId) || string.IsNullOrWhiteSpace(request.DefeatEventId))
            return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                Refuse("invalid_request", "defeat outcome requires campaignId and defeatEventId"));
        if (!string.IsNullOrWhiteSpace(context.CampaignId) && context.CampaignId != request.CampaignId)
            return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                Refuse("scope_mismatch", $"payload campaignId \"{request.CampaignId}\" does not match context campaignId \"{context.CampaignId}\" (fail closed)"));
        if (!string.IsNullOrWhiteSpace(context.MapInstanceId) && !string.IsNullOrWhiteSpace(request.MapInstanceId)
            && context.MapInstanceId != request.MapInstanceId)
            return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                Refuse("scope_mismatch", $"payload mapInstanceId \"{request.MapInstanceId}\" does not match context mapInstanceId \"{context.MapInstanceId}\" (fail closed)"));
        if (!string.IsNullOrWhiteSpace(context.ChatSessionId) && !string.IsNullOrWhiteSpace(request.ChatSessionId)
            && context.ChatSessionId != request.ChatSessionId)
            return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                Refuse("scope_mismatch", $"payload chatSessionId \"{request.ChatSessionId}\" does not match context chatSessionId \"{context.ChatSessionId}\" (fail closed)"));
        var chatId = !string.IsNullOrWhiteSpace(request.ChatSessionId) ? request.ChatSessionId : context.ChatSessionId;
        var mapId = !string.IsNullOrWhiteSpace(request.MapInstanceId) ? request.MapInstanceId : context.MapInstanceId;
        if (request.Outcome == DefeatOutcome.SuspendMap)
        {
            if (string.IsNullOrWhiteSpace(mapId))
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                    Refuse("invalid_request", "suspend_map defeat outcome requires mapInstanceId"));
            var suspended = await ApplyMapOutcomeAsync(
                new MapOutcomeRequest(request.CampaignId, mapId!, "suspended", chatId), context);
            if (!suspended.Ok)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(suspended.Refusal!, suspended.Receipt);
            var view = new ProposeDefeatOutcomeResult(
                "suspend_map", suspended.Value!.State, Regenerate: true, ChatSessionId: chatId, DefeatEventId: request.DefeatEventId);
            return suspended.Status == MutationStatus.Replayed
                ? MutationResult<ProposeDefeatOutcomeResult>.Replayed(view, suspended.Receipt!)
                : MutationResult<ProposeDefeatOutcomeResult>.Committed(view, suspended.Receipt!);
        }
        if (request.Outcome == DefeatOutcome.EndSession)
        {
            if (string.IsNullOrWhiteSpace(chatId))
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                    Refuse("invalid_request", "end_session defeat outcome requires chatSessionId"));
            var state = _flow.GetState();
            if (!state.ChatSessions.TryGetValue(chatId!, out var session))
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                    Refuse("chat_session_not_found", $"Chat session \"{chatId}\" not found"));
            if (session.CampaignId != request.CampaignId)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                    Refuse("scope_mismatch", $"chat session \"{chatId}\" belongs to campaign \"{session.CampaignId}\", not \"{request.CampaignId}\" (fail closed)"));
            var commit = _flow.ApplyCommand(
                new GameFlowCommand.CloseSession(chatId!),
                new GameFlowCommitOptions { RequestId = $"{context.RequestId}:defeat-end-session" });
            if (commit is GameFlowCommitResult.Refused refused)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                    new Refusal(refused.Refusal.Code, refused.Refusal.Message, refused.Refusal.Details),
                    refused.Receipt is null ? null : ToRef(refused.Receipt));
            if (commit is not GameFlowCommitResult.Committed committed)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                    Refuse("invalid_request", "unknown commit result"));
            string? mapState = mapId is not null && committed.State.MapInstances.TryGetValue(mapId, out var map)
                ? MapLifecycleCore.Wire(map.State) : null;
            var view = new ProposeDefeatOutcomeResult(
                "end_session", mapState, Regenerate: false, ChatSessionId: chatId, DefeatEventId: request.DefeatEventId);
            var receipt = ToRef(committed.Receipt);
            return committed.Status == "replayed"
                ? MutationResult<ProposeDefeatOutcomeResult>.Replayed(view, receipt)
                : MutationResult<ProposeDefeatOutcomeResult>.Committed(view, receipt);
        }
        if (request.Outcome == DefeatOutcome.RespawnHero)
        {
            if (_heroRespawn is null)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                    Refuse("domain_port_unavailable", "respawn_hero defeat outcome requires HeroRespawnPort (optional bridge not loaded)"));
            var respawn = await _heroRespawn.RespawnHeroAsync(
                request.CampaignId, chatId, mapId, request.DefeatEventId, context);
            if (!respawn.Ok)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(respawn.Refusal!, respawn.Receipt);
            var mapState = mapId is not null && _flow.GetState().MapInstances.TryGetValue(mapId, out var map)
                ? MapLifecycleCore.Wire(map.State) : null;
            var view = new ProposeDefeatOutcomeResult(
                "respawn_hero", mapState, Regenerate: false, ChatSessionId: chatId,
                DefeatEventId: request.DefeatEventId, ApplyRef: respawn.Value);
            return respawn.Status == MutationStatus.Replayed
                ? MutationResult<ProposeDefeatOutcomeResult>.Replayed(view, respawn.Receipt!)
                : MutationResult<ProposeDefeatOutcomeResult>.Committed(view, respawn.Receipt!);
        }
        return MutationResult<ProposeDefeatOutcomeResult>.Refused(
            Refuse("invalid_outcome", "defeat outcome must be respawn_hero|suspend_map|end_session"));
    }
}
