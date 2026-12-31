using FusionRpg.Contracts;
using static FusionRpg.Core.GameFlow.GameFlowHelpers;

namespace FusionRpg.Core.GameFlow.Handlers;

/// <summary>Campaign lifecycle commands, ported 1:1 from blueprint `handlers/campaign.ts`.</summary>
public static class CampaignHandlers
{
    public static CommandResult CreateCampaign(GameFlowState state, GameFlowCommand.CreateCampaign command)
    {
        if (!IsNonEmptyString(command.CampaignId))
            return InvalidCommand("createCampaign requires a non-empty campaignId");
        if (!IsOptionalString(command.Title))
            return InvalidCommand("createCampaign title must be a string when provided");
        if (state.Campaigns.ContainsKey(command.CampaignId))
            return Refuse(GameFlowRefusalCodes.CampaignAlreadyExists, $"Campaign \"{command.CampaignId}\" already exists",
                Details(("campaignId", command.CampaignId)));

        var next = CloneState(state);
        var campaigns = Mutable(next.Campaigns);
        campaigns[command.CampaignId] = new CampaignNode(command.CampaignId, FsmCampaignState.Created, command.Title);
        return new CommandResult.Accepted(WithCampaigns(next, campaigns),
            new GameFlowEvent[] { new GameFlowEvent.CampaignCreated(command.CampaignId) });
    }

    public static CommandResult ActivateCampaign(GameFlowState state, GameFlowCommand.ActivateCampaign command)
    {
        if (!IsNonEmptyString(command.CampaignId))
            return InvalidCommand("activateCampaign requires a non-empty campaignId");
        if (!state.Campaigns.TryGetValue(command.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{command.CampaignId}\" not found",
                Details(("campaignId", command.CampaignId)));
        if (campaign.State != FsmCampaignState.Created)
            return InvalidTransition("campaign", command.CampaignId, CampaignStateName(campaign.State), "active");

        var next = CloneState(state);
        var campaigns = Mutable(next.Campaigns);
        campaigns[command.CampaignId] = campaign with { State = GameFlowTransitions.TransitionCampaign(campaign.State, FsmCampaignState.Active) };
        return new CommandResult.Accepted(WithCampaigns(next, campaigns),
            new GameFlowEvent[] { new GameFlowEvent.CampaignActivated(command.CampaignId) });
    }

    public static CommandResult SuspendCampaign(GameFlowState state, GameFlowCommand.SuspendCampaign command)
    {
        if (!IsNonEmptyString(command.CampaignId))
            return InvalidCommand("suspendCampaign requires a non-empty campaignId");
        if (!state.Campaigns.TryGetValue(command.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{command.CampaignId}\" not found",
                Details(("campaignId", command.CampaignId)));
        if (!GameFlowTransitions.CanCampaignTransition(campaign.State, FsmCampaignState.Suspended))
            return InvalidTransition("campaign", command.CampaignId, CampaignStateName(campaign.State), "suspended");
        var busy = CampaignBusyDetails(state, command.CampaignId);
        if (busy is not null)
            return Refuse(GameFlowRefusalCodes.CampaignBusy,
                $"Campaign \"{command.CampaignId}\" still has an active map runtime or pending handoff", busy);

        var next = CloneState(state);
        var campaigns = Mutable(next.Campaigns);
        campaigns[command.CampaignId] = campaign with { State = GameFlowTransitions.TransitionCampaign(campaign.State, FsmCampaignState.Suspended) };
        return new CommandResult.Accepted(WithCampaigns(next, campaigns),
            new GameFlowEvent[] { new GameFlowEvent.CampaignSuspended(command.CampaignId) });
    }

    public static CommandResult ResumeCampaign(GameFlowState state, GameFlowCommand.ResumeCampaign command)
    {
        if (!IsNonEmptyString(command.CampaignId))
            return InvalidCommand("resumeCampaign requires a non-empty campaignId");
        if (!state.Campaigns.TryGetValue(command.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{command.CampaignId}\" not found",
                Details(("campaignId", command.CampaignId)));
        if (campaign.State != FsmCampaignState.Suspended)
            return InvalidTransition("campaign", command.CampaignId, CampaignStateName(campaign.State), "active");

        var next = CloneState(state);
        var campaigns = Mutable(next.Campaigns);
        campaigns[command.CampaignId] = campaign with { State = GameFlowTransitions.TransitionCampaign(campaign.State, FsmCampaignState.Active) };
        return new CommandResult.Accepted(WithCampaigns(next, campaigns),
            new GameFlowEvent[] { new GameFlowEvent.CampaignResumed(command.CampaignId) });
    }

    public static CommandResult EndCampaign(GameFlowState state, GameFlowCommand.EndCampaign command)
    {
        if (!IsNonEmptyString(command.CampaignId))
            return InvalidCommand("endCampaign requires a non-empty campaignId");
        if (!state.Campaigns.TryGetValue(command.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{command.CampaignId}\" not found",
                Details(("campaignId", command.CampaignId)));
        if (!GameFlowTransitions.CanCampaignTransition(campaign.State, FsmCampaignState.Ended))
            return InvalidTransition("campaign", command.CampaignId, CampaignStateName(campaign.State), "ended");
        var busy = CampaignBusyDetails(state, command.CampaignId);
        if (busy is not null)
            return Refuse(GameFlowRefusalCodes.CampaignBusy,
                $"Campaign \"{command.CampaignId}\" still has an active map runtime or pending handoff", busy);

        var next = CloneState(state);
        var campaigns = Mutable(next.Campaigns);
        campaigns[command.CampaignId] = campaign with { State = GameFlowTransitions.TransitionCampaign(campaign.State, FsmCampaignState.Ended) };
        return new CommandResult.Accepted(WithCampaigns(next, campaigns),
            new GameFlowEvent[] { new GameFlowEvent.CampaignEnded(command.CampaignId) });
    }

    internal static Dictionary<string, T> Mutable<T>(IReadOnlyDictionary<string, T> source) => new(source);

    internal static GameFlowState WithCampaigns(GameFlowState state, Dictionary<string, CampaignNode> campaigns) =>
        state with { Campaigns = campaigns };
}
