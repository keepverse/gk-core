using FusionRpg.Contracts;
using static FusionRpg.Core.GameFlow.GameFlowHelpers;
using static FusionRpg.Core.GameFlow.Handlers.CampaignHandlers;

namespace FusionRpg.Core.GameFlow.Handlers;

/// <summary>Chat-session commands, ported 1:1 from blueprint `handlers/chat.ts` (FSM binding only, per D4).</summary>
public static class ChatHandlers
{
    public static CommandResult CreateChatSession(GameFlowState state, GameFlowCommand.CreateChatSession command)
    {
        if (!IsNonEmptyString(command.ChatSessionId) || !IsNonEmptyString(command.CampaignId))
            return InvalidCommand("createChatSession requires non-empty chatSessionId and campaignId");
        if (command.ChatRef is null || !IsNonEmptyString(command.ChatRef.ChatId) || !IsOptionalString(command.ChatRef.BranchId))
            return InvalidCommand("createChatSession requires chatRef.chatId");
        if (!state.Campaigns.TryGetValue(command.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{command.CampaignId}\" not found",
                Details(("campaignId", command.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{command.CampaignId}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", command.CampaignId), ("state", CampaignStateName(campaign.State))));
        if (state.ChatSessions.ContainsKey(command.ChatSessionId))
            return Refuse(GameFlowRefusalCodes.SessionAlreadyExists, $"Chat session \"{command.ChatSessionId}\" already exists",
                Details(("chatSessionId", command.ChatSessionId)));
        var busyChatRef = state.ChatSessions.Values.FirstOrDefault(other =>
            other.State != FsmChatSessionState.Closed && other.ChatRef.ChatId == command.ChatRef.ChatId);
        if (busyChatRef is not null)
            return Refuse(GameFlowRefusalCodes.ChatRefBusy,
                $"Chat \"{command.ChatRef.ChatId}\" is already active in chat session \"{busyChatRef.Id}\"",
                Details(("chatId", command.ChatRef.ChatId), ("chatSessionId", busyChatRef.Id)));

        var next = CloneState(state);
        var sessions = Mutable(next.ChatSessions);
        var authorities = Mutable(next.Authorities);
        sessions[command.ChatSessionId] = new ChatSessionNode(
            command.ChatSessionId, command.CampaignId, FsmChatSessionState.InStory,
            command.ChatRef, Array.Empty<string>(), null);
        authorities[command.ChatSessionId] = new AuthorityBinding(command.ChatSessionId, new AuthorityHolder.Marinara());
        return new CommandResult.Accepted(next with { ChatSessions = sessions, Authorities = authorities },
            new GameFlowEvent[] { new GameFlowEvent.SessionCreated(command.ChatSessionId, command.CampaignId) });
    }

    public static CommandResult AttachCharacterToSession(GameFlowState state, GameFlowCommand.AttachCharacterToSession command)
    {
        if (!IsNonEmptyString(command.ChatSessionId) || !IsNonEmptyString(command.CharacterId))
            return InvalidCommand("attachCharacterToSession requires non-empty chatSessionId and characterId");
        if (!state.ChatSessions.TryGetValue(command.ChatSessionId, out var session))
            return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session \"{command.ChatSessionId}\" not found",
                Details(("chatSessionId", command.ChatSessionId)));
        if (session.State == FsmChatSessionState.Closed)
            return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{command.ChatSessionId}\" is closed",
                Details(("chatSessionId", command.ChatSessionId)));
        if (!state.Campaigns.TryGetValue(session.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{session.CampaignId}\" not found",
                Details(("campaignId", session.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{campaign.Id}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", campaign.Id), ("state", CampaignStateName(campaign.State))));
        if (session.CharacterIds.Contains(command.CharacterId))
            return Refuse(GameFlowRefusalCodes.CharacterAlreadyAttached,
                $"Character \"{command.CharacterId}\" is already attached to \"{command.ChatSessionId}\"",
                Details(("chatSessionId", command.ChatSessionId), ("characterId", command.CharacterId)));
        var busySession = state.ChatSessions.Values.FirstOrDefault(other =>
            other.Id != command.ChatSessionId && other.State != FsmChatSessionState.Closed &&
            other.CharacterIds.Contains(command.CharacterId));
        if (busySession is not null)
            return Refuse(GameFlowRefusalCodes.CharacterBusy,
                $"Character \"{command.CharacterId}\" is active in chat session \"{busySession.Id}\"",
                Details(("characterId", command.CharacterId), ("chatSessionId", busySession.Id)));

        var next = CloneState(state);
        var sessions = Mutable(next.ChatSessions);
        sessions[command.ChatSessionId] = session with
        {
            CharacterIds = session.CharacterIds.Concat(new[] { command.CharacterId }).ToArray(),
        };
        return new CommandResult.Accepted(next with { ChatSessions = sessions },
            new GameFlowEvent[] { new GameFlowEvent.SessionCharacterAttached(command.ChatSessionId, command.CharacterId) });
    }

    public static CommandResult CloseSession(GameFlowState state, GameFlowCommand.CloseSession command)
    {
        if (!IsNonEmptyString(command.ChatSessionId))
            return InvalidCommand("closeSession requires a non-empty chatSessionId");
        if (!state.ChatSessions.TryGetValue(command.ChatSessionId, out var session))
            return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session \"{command.ChatSessionId}\" not found",
                Details(("chatSessionId", command.ChatSessionId)));
        if (session.State == FsmChatSessionState.Closed)
            return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{command.ChatSessionId}\" is already closed",
                Details(("chatSessionId", command.ChatSessionId)));
        if (!GameFlowTransitions.CanChatSessionTransition(session.State, FsmChatSessionState.Closed))
            return InvalidTransition("chatSession", command.ChatSessionId, ChatStateName(session.State), "closed");
        if (!state.Campaigns.ContainsKey(session.CampaignId))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{session.CampaignId}\" not found",
                Details(("campaignId", session.CampaignId)));
        state.Authorities.TryGetValue(command.ChatSessionId, out var binding);
        if (binding is null || binding.Holder.Kind != FsmAuthorityKind.Marinara)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{command.ChatSessionId}\" can only close while Marinara holds authority",
                Details(("chatSessionId", command.ChatSessionId), ("holder", binding?.Holder.Kind is FsmAuthorityKind k ? AuthorityKindName(k) : null)));
        if (!GameFlowTransitions.CanAuthorityTransition(FsmAuthorityKind.Marinara, FsmAuthorityKind.None))
            return Refuse(GameFlowRefusalCodes.AuthorityConflict, "Authority cannot transition from marinara to none",
                Details(("chatSessionId", command.ChatSessionId)));

        var next = CloneState(state);
        var sessions = Mutable(next.ChatSessions);
        var authorities = Mutable(next.Authorities);
        sessions[command.ChatSessionId] = session with
        {
            State = GameFlowTransitions.TransitionChatSession(session.State, FsmChatSessionState.Closed),
            ActiveMapInstanceId = null,
        };
        AuthorityHolder holder = new AuthorityHolder.None();
        authorities[command.ChatSessionId] = new AuthorityBinding(command.ChatSessionId, holder);
        return new CommandResult.Accepted(next with { ChatSessions = sessions, Authorities = authorities },
            new GameFlowEvent[]
            {
                new GameFlowEvent.SessionClosed(command.ChatSessionId),
                new GameFlowEvent.SessionAuthorityChanged(command.ChatSessionId, CopyHolder(holder)),
            });
    }

    public static CommandResult ReturnToStory(GameFlowState state, GameFlowCommand.ReturnToStory command)
    {
        if (!IsNonEmptyString(command.ChatSessionId))
            return InvalidCommand("returnToStory requires a non-empty chatSessionId");
        if (!state.ChatSessions.TryGetValue(command.ChatSessionId, out var session))
            return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session \"{command.ChatSessionId}\" not found",
                Details(("chatSessionId", command.ChatSessionId)));
        if (session.State == FsmChatSessionState.Closed)
            return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{command.ChatSessionId}\" is closed",
                Details(("chatSessionId", command.ChatSessionId)));
        if (!GameFlowTransitions.CanChatSessionTransition(session.State, FsmChatSessionState.InStory))
            return InvalidTransition("chatSession", command.ChatSessionId, ChatStateName(session.State), "in_story");
        var mapInstanceId = session.ActiveMapInstanceId;
        if (mapInstanceId is null)
            return Refuse(GameFlowRefusalCodes.HandoffNotFound,
                $"Chat session \"{command.ChatSessionId}\" has no active map to return from",
                Details(("chatSessionId", command.ChatSessionId)));
        if (!state.MapInstances.TryGetValue(mapInstanceId, out var map))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{mapInstanceId}\" not found",
                Details(("mapInstanceId", mapInstanceId)));
        if (map.State is FsmMapInstanceState.RunningVcmi or FsmMapInstanceState.Preparing or FsmMapInstanceState.Defined)
            return Refuse(GameFlowRefusalCodes.MapRunning,
                $"Map instance \"{mapInstanceId}\" is {MapStateName(map.State)}; cannot return to story yet",
                Details(("mapInstanceId", mapInstanceId), ("state", MapStateName(map.State))));
        if (!state.Campaigns.TryGetValue(session.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{session.CampaignId}\" not found",
                Details(("campaignId", session.CampaignId)));
        if (campaign.State is not (FsmCampaignState.Active or FsmCampaignState.Suspended))
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{campaign.Id}\" is {CampaignStateName(campaign.State)}; cannot return to story",
                Details(("campaignId", campaign.Id), ("state", CampaignStateName(campaign.State))));
        state.Authorities.TryGetValue(command.ChatSessionId, out var binding);
        if (binding is null || binding.Holder.Kind != FsmAuthorityKind.Suspended)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{command.ChatSessionId}\" authority is not suspended",
                Details(("chatSessionId", command.ChatSessionId), ("holder", binding?.Holder.Kind is FsmAuthorityKind k ? AuthorityKindName(k) : null)));
        if (!GameFlowTransitions.CanAuthorityTransition(FsmAuthorityKind.Suspended, FsmAuthorityKind.Marinara))
            return Refuse(GameFlowRefusalCodes.AuthorityConflict, "Authority cannot move to marinara",
                Details(("chatSessionId", command.ChatSessionId)));

        var next = CloneState(state);
        var sessions = Mutable(next.ChatSessions);
        var authorities = Mutable(next.Authorities);
        sessions[command.ChatSessionId] = session with
        {
            State = GameFlowTransitions.TransitionChatSession(session.State, FsmChatSessionState.InStory),
            ActiveMapInstanceId = null,
        };
        AuthorityHolder holder = new AuthorityHolder.Marinara();
        authorities[command.ChatSessionId] = new AuthorityBinding(command.ChatSessionId, holder);
        return new CommandResult.Accepted(next with { ChatSessions = sessions, Authorities = authorities },
            new GameFlowEvent[]
            {
                new GameFlowEvent.SessionResumed(command.ChatSessionId, mapInstanceId),
                new GameFlowEvent.SessionAuthorityChanged(command.ChatSessionId, CopyHolder(holder)),
            });
    }
}
