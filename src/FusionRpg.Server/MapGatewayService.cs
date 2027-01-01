using FusionRpg.Contracts;
using FusionRpg.Core.MapBridge;
using FusionRpg.Data.Kernel;

namespace FusionRpg.Server;

/// <summary>
/// W9 defeat-outcome host adapter over MapLifecycleService canonical GameFlow
/// commands + optional hero-respawn bridge port (ADR-0072). All scope derives
/// from host OperationContext (campaign/chatSession/map required fail-closed).
/// </summary>
public sealed class MapGatewayService : MapDefeatOutcomePort
{
    readonly MapLifecycleService _lifecycle;
    readonly HeroRespawnPort? _heroRespawn;

    public MapGatewayService(MapLifecycleService lifecycle, HeroRespawnPort? heroRespawn = null)
    {
        _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
        _heroRespawn = heroRespawn;
    }

    public MapGatewayService(GameFlowStore flow, HeroRespawnPort? heroRespawn = null)
        : this(new MapLifecycleService(flow), heroRespawn)
    { }

    static Refusal Refuse(string code, string message) => new(code, message);

    static OperationContext Derive(OperationContext context, string suffix) => context with
    {
        RequestId = $"{context.RequestId}:{suffix}",
    };

    public async Task<MutationResult<ProposeDefeatOutcomeResult>> ApplyDefeatOutcomeAsync(
        ProposeDefeatOutcomeRequest request, OperationContext context)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.DefeatEventId))
            return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                Refuse("invalid_request", "defeat outcome requires defeatEventId"));
        if (string.IsNullOrWhiteSpace(context.CampaignId))
            return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                Refuse("scope_mismatch", "context campaignId is required (fail closed)"));
        if (string.IsNullOrWhiteSpace(context.ChatSessionId))
            return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                Refuse("scope_mismatch", "context chatSessionId is required for defeat outcomes (fail closed)"));
        var chatId = context.ChatSessionId!;
        var mapId = context.MapInstanceId;
        if (request.Outcome == DefeatOutcome.SuspendMap)
        {
            if (string.IsNullOrWhiteSpace(mapId))
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                    Refuse("scope_mismatch", "context mapInstanceId is required for suspend_map defeat outcome (fail closed)"));
            var exited = await _lifecycle.ExitAsync(chatId, mapId!, "suspended", null, Derive(context, "defeat-suspend"));
            if (!exited.Ok)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(exited.Refusal!, exited.Receipt);
            var view = new ProposeDefeatOutcomeResult(
                "suspend_map", exited.Value!.State, Regenerate: true, ChatSessionId: chatId,
                DefeatEventId: request.DefeatEventId);
            return exited.Status == MutationStatus.Replayed
                ? MutationResult<ProposeDefeatOutcomeResult>.Replayed(view, exited.Receipt!)
                : MutationResult<ProposeDefeatOutcomeResult>.Committed(view, exited.Receipt!);
        }
        if (request.Outcome == DefeatOutcome.EndSession)
        {
            var ended = await _lifecycle.EndSessionAsync(chatId, mapId, Derive(context, "defeat-end-session"));
            if (!ended.Ok)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(ended.Refusal!, ended.Receipt);
            var view = new ProposeDefeatOutcomeResult(
                "end_session", ended.Value!.State == "none" ? null : ended.Value.State, Regenerate: false,
                ChatSessionId: chatId, DefeatEventId: request.DefeatEventId);
            return ended.Status == MutationStatus.Replayed
                ? MutationResult<ProposeDefeatOutcomeResult>.Replayed(view, ended.Receipt!)
                : MutationResult<ProposeDefeatOutcomeResult>.Committed(view, ended.Receipt!);
        }
        if (request.Outcome == DefeatOutcome.RespawnHero)
        {
            if (_heroRespawn is null)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(
                    Refuse("domain_port_unavailable", "respawn_hero defeat outcome requires HeroRespawnPort (optional bridge not loaded)"));
            var respawn = await _heroRespawn.RespawnHeroAsync(
                context.CampaignId!, chatId, mapId, request.DefeatEventId, Derive(context, "defeat-respawn"));
            if (!respawn.Ok)
                return MutationResult<ProposeDefeatOutcomeResult>.Refused(respawn.Refusal!, respawn.Receipt);
            var currentMap = _lifecycle.CurrentView(mapId);
            var view = new ProposeDefeatOutcomeResult(
                "respawn_hero", currentMap?.State, Regenerate: false,
                ChatSessionId: chatId, DefeatEventId: request.DefeatEventId, ApplyRef: respawn.Value);
            return respawn.Status == MutationStatus.Replayed
                ? MutationResult<ProposeDefeatOutcomeResult>.Replayed(view, respawn.Receipt!)
                : MutationResult<ProposeDefeatOutcomeResult>.Committed(view, respawn.Receipt!);
        }
        return MutationResult<ProposeDefeatOutcomeResult>.Refused(
            Refuse("invalid_outcome", "defeat outcome must be respawn_hero|suspend_map|end_session"));
    }
}
