using FusionRpg.Contracts;
using static FusionRpg.Core.GameFlow.GameFlowHelpers;
using static FusionRpg.Core.GameFlow.Handlers.CampaignHandlers;

namespace FusionRpg.Core.GameFlow.Handlers;

/// <summary>Map-instance lifecycle + handoff commands, ported 1:1 from blueprint `handlers/map.ts`.</summary>
public static class MapHandlers
{
    public static CommandResult CreateMapInstance(GameFlowState state, GameFlowCommand.CreateMapInstance command)
    {
        if (!IsNonEmptyString(command.MapInstanceId) || !IsNonEmptyString(command.CampaignId) || !IsNonEmptyString(command.MapRef))
            return InvalidCommand("createMapInstance requires non-empty mapInstanceId, campaignId, and mapRef");
        if (!IsOptionalString(command.WorldRef) || !IsOptionalString(command.SaveRef) || !IsOptionalString(command.HeroTemplateRef))
            return InvalidCommand("createMapInstance optional refs must be strings");
        if (!state.Campaigns.TryGetValue(command.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{command.CampaignId}\" not found",
                Details(("campaignId", command.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{command.CampaignId}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", command.CampaignId), ("state", CampaignStateName(campaign.State))));
        if (state.MapInstances.ContainsKey(command.MapInstanceId))
            return Refuse(GameFlowRefusalCodes.MapAlreadyExists, $"Map instance \"{command.MapInstanceId}\" already exists",
                Details(("mapInstanceId", command.MapInstanceId)));

        var hasWorldMaps = state.WorldMaps.Values.Any(entry => entry.CampaignId == command.CampaignId);
        if (command.WorldRef is not null && hasWorldMaps && !WorldMapHasNode(state, command.CampaignId, command.WorldRef))
            return Refuse(GameFlowRefusalCodes.WorldNodeNotFound,
                $"World node \"{command.WorldRef}\" is not registered for campaign \"{command.CampaignId}\"",
                Details(("campaignId", command.CampaignId), ("worldRef", command.WorldRef)));
        if (command.WorldRef is null && hasWorldMaps)
            return Refuse(GameFlowRefusalCodes.WorldNodeNotFound,
                $"createMapInstance requires worldRef when campaign \"{command.CampaignId}\" has a registered world map",
                Details(("campaignId", command.CampaignId)));

        var next = CloneState(state);
        var maps = Mutable(next.MapInstances);
        maps[command.MapInstanceId] = new MapInstanceNode(
            command.MapInstanceId, command.CampaignId, FsmMapInstanceState.Defined, command.MapRef,
            command.WorldRef, command.SaveRef, command.HeroTemplateRef);
        return new CommandResult.Accepted(next with { MapInstances = maps },
            new GameFlowEvent[] { new GameFlowEvent.MapCreated(command.MapInstanceId, command.CampaignId, command.MapRef) });
    }

    public static CommandResult RequestMapHandoff(GameFlowState state, GameFlowCommand.RequestMapHandoff command)
    {
        if (!IsNonEmptyString(command.ChatSessionId) || !IsNonEmptyString(command.MapInstanceId))
            return InvalidCommand("requestMapHandoff requires non-empty chatSessionId and mapInstanceId");
        if (!state.ChatSessions.TryGetValue(command.ChatSessionId, out var session))
            return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session \"{command.ChatSessionId}\" not found",
                Details(("chatSessionId", command.ChatSessionId)));
        if (session.State == FsmChatSessionState.Closed)
            return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{command.ChatSessionId}\" is closed",
                Details(("chatSessionId", command.ChatSessionId)));
        if (!state.MapInstances.TryGetValue(command.MapInstanceId, out var map))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{command.MapInstanceId}\" not found",
                Details(("mapInstanceId", command.MapInstanceId)));
        if (session.CampaignId != map.CampaignId)
            return Refuse(GameFlowRefusalCodes.CampaignMismatch,
                $"Chat session \"{command.ChatSessionId}\" and map \"{command.MapInstanceId}\" belong to different campaigns",
                Details(("chatSessionId", command.ChatSessionId), ("mapInstanceId", command.MapInstanceId),
                    ("sessionCampaignId", session.CampaignId), ("mapCampaignId", map.CampaignId)));
        if (!state.Campaigns.TryGetValue(session.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{session.CampaignId}\" not found",
                Details(("campaignId", session.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{campaign.Id}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", campaign.Id), ("state", CampaignStateName(campaign.State))));

        var sessionWorldMap = WorldMapForChat(state, session.CampaignId, command.ChatSessionId);
        if (sessionWorldMap is not null)
        {
            if (map.WorldRef is null)
                return Refuse(GameFlowRefusalCodes.WorldNodeNotFound,
                    $"Map \"{command.MapInstanceId}\" has no worldRef for chat session \"{command.ChatSessionId}\"",
                    Details(("mapInstanceId", command.MapInstanceId), ("chatSessionId", command.ChatSessionId)));
            var nodeMap = WorldMapForNode(state, session.CampaignId, command.ChatSessionId, map.WorldRef);
            if (nodeMap is null)
                return Refuse(GameFlowRefusalCodes.WorldNodeNotFound,
                    $"World node \"{map.WorldRef}\" is not in the world map of \"{command.ChatSessionId}\"",
                    Details(("mapInstanceId", command.MapInstanceId), ("worldRef", map.WorldRef), ("chatSessionId", command.ChatSessionId)));
            if (nodeMap.CurrentNodeId != map.WorldRef)
                return Refuse(GameFlowRefusalCodes.WorldNodeNotFound,
                    $"World node \"{map.WorldRef}\" is not the selected node (current \"{nodeMap.CurrentNodeId}\")",
                    Details(("mapInstanceId", command.MapInstanceId), ("worldRef", map.WorldRef),
                        ("currentNodeId", nodeMap.CurrentNodeId), ("chatSessionId", command.ChatSessionId)));
        }

        if (!GameFlowTransitions.CanChatSessionTransition(session.State, FsmChatSessionState.HandoffPending))
            return InvalidTransition("chatSession", command.ChatSessionId, ChatStateName(session.State), "handoff_pending");
        state.Authorities.TryGetValue(command.ChatSessionId, out var binding);
        if (binding is null || binding.Holder.Kind != FsmAuthorityKind.Marinara)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{command.ChatSessionId}\" must hold Marinara authority to request a map",
                Details(("chatSessionId", command.ChatSessionId), ("holder", binding?.Holder.Kind is FsmAuthorityKind k ? AuthorityKindName(k) : null)));
        if (session.ActiveMapInstanceId is not null)
            return Refuse(GameFlowRefusalCodes.MapBusy,
                $"Chat session \"{command.ChatSessionId}\" already references map \"{session.ActiveMapInstanceId}\"",
                Details(("chatSessionId", command.ChatSessionId), ("mapInstanceId", session.ActiveMapInstanceId)));
        if (map.State is not (FsmMapInstanceState.Defined or FsmMapInstanceState.Suspended))
            return Refuse(GameFlowRefusalCodes.MapNotReady,
                $"Map instance \"{command.MapInstanceId}\" is {MapStateName(map.State)}; only defined or suspended maps can be requested",
                Details(("mapInstanceId", command.MapInstanceId), ("state", MapStateName(map.State))));
        var busySession = state.ChatSessions.Values.FirstOrDefault(other =>
            other.Id != command.ChatSessionId && other.State != FsmChatSessionState.Closed &&
            other.ActiveMapInstanceId == command.MapInstanceId);
        if (busySession is not null)
            return Refuse(GameFlowRefusalCodes.MapBusy,
                $"Map instance \"{command.MapInstanceId}\" is already held by chat session \"{busySession.Id}\"",
                Details(("mapInstanceId", command.MapInstanceId), ("chatSessionId", busySession.Id)));
        if (!GameFlowTransitions.CanAuthorityTransition(FsmAuthorityKind.Marinara, FsmAuthorityKind.MapInstance))
            return Refuse(GameFlowRefusalCodes.AuthorityConflict, "Authority cannot move to mapInstance",
                Details(("chatSessionId", command.ChatSessionId)));

        var next = CloneState(state);
        var sessions = Mutable(next.ChatSessions);
        var authorities = Mutable(next.Authorities);
        var maps = Mutable(next.MapInstances);
        sessions[command.ChatSessionId] = session with
        {
            State = GameFlowTransitions.TransitionChatSession(session.State, FsmChatSessionState.HandoffPending),
            ActiveMapInstanceId = command.MapInstanceId,
        };
        var holder = HolderForMap(command.MapInstanceId);
        authorities[command.ChatSessionId] = new AuthorityBinding(command.ChatSessionId, holder);
        if (map.State == FsmMapInstanceState.Defined)
            maps[command.MapInstanceId] = map with { State = GameFlowTransitions.TransitionMapInstance(map.State, FsmMapInstanceState.Preparing) };
        return new CommandResult.Accepted(next with { ChatSessions = sessions, Authorities = authorities, MapInstances = maps },
            new GameFlowEvent[]
            {
                new GameFlowEvent.SessionAuthorityChanged(command.ChatSessionId, CopyHolder(holder)),
                new GameFlowEvent.MapHandoffRequested(command.ChatSessionId, command.MapInstanceId, map.MapRef),
            });
    }

    public static CommandResult CancelMapHandoff(GameFlowState state, GameFlowCommand.CancelMapHandoff command)
    {
        if (!IsNonEmptyString(command.ChatSessionId))
            return InvalidCommand("cancelMapHandoff requires a non-empty chatSessionId");
        if (!state.ChatSessions.TryGetValue(command.ChatSessionId, out var session))
            return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session \"{command.ChatSessionId}\" not found",
                Details(("chatSessionId", command.ChatSessionId)));
        if (session.State == FsmChatSessionState.Closed)
            return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{command.ChatSessionId}\" is closed",
                Details(("chatSessionId", command.ChatSessionId)));
        if (session.State != FsmChatSessionState.HandoffPending)
            return InvalidTransition("chatSession", command.ChatSessionId, ChatStateName(session.State), "in_story");
        var mapInstanceId = session.ActiveMapInstanceId;
        if (mapInstanceId is null)
            return Refuse(GameFlowRefusalCodes.HandoffNotFound, $"Chat session \"{command.ChatSessionId}\" has no pending map handoff",
                Details(("chatSessionId", command.ChatSessionId)));
        if (!state.MapInstances.TryGetValue(mapInstanceId, out var map))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{mapInstanceId}\" not found",
                Details(("mapInstanceId", mapInstanceId)));
        if (!state.Campaigns.ContainsKey(session.CampaignId))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{session.CampaignId}\" not found",
                Details(("campaignId", session.CampaignId)));
        state.Authorities.TryGetValue(command.ChatSessionId, out var binding);
        if (binding is null || binding.Holder is not AuthorityHolder.MapInstance held || held.MapInstanceId != mapInstanceId)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{command.ChatSessionId}\" does not hold authority for map \"{mapInstanceId}\"",
                Details(("chatSessionId", command.ChatSessionId), ("mapInstanceId", mapInstanceId)));
        if (map.State is not (FsmMapInstanceState.Preparing or FsmMapInstanceState.Suspended))
            return Refuse(GameFlowRefusalCodes.MapNotReady,
                $"Map instance \"{mapInstanceId}\" is {MapStateName(map.State)}; only preparing or suspended handoff can be cancelled",
                Details(("mapInstanceId", mapInstanceId), ("state", MapStateName(map.State))));
        if (!GameFlowTransitions.CanChatSessionTransition(FsmChatSessionState.HandoffPending, FsmChatSessionState.InStory))
            return Refuse(GameFlowRefusalCodes.InvalidTransition, "Session cannot leave handoff_pending",
                Details(("chatSessionId", command.ChatSessionId)));
        if (!GameFlowTransitions.CanAuthorityTransition(FsmAuthorityKind.MapInstance, FsmAuthorityKind.Marinara))
            return Refuse(GameFlowRefusalCodes.AuthorityConflict, "Authority cannot move to marinara",
                Details(("chatSessionId", command.ChatSessionId)));

        var next = CloneState(state);
        var sessions = Mutable(next.ChatSessions);
        var authorities = Mutable(next.Authorities);
        var maps = Mutable(next.MapInstances);
        sessions[command.ChatSessionId] = session with
        {
            State = GameFlowTransitions.TransitionChatSession(FsmChatSessionState.HandoffPending, FsmChatSessionState.InStory),
            ActiveMapInstanceId = null,
        };
        AuthorityHolder holder = new AuthorityHolder.Marinara();
        authorities[command.ChatSessionId] = new AuthorityBinding(command.ChatSessionId, holder);
        var nextMap = map;
        if (map.State == FsmMapInstanceState.Preparing)
            nextMap = nextMap with { State = GameFlowTransitions.TransitionMapInstance(FsmMapInstanceState.Preparing, FsmMapInstanceState.Abandoned) };
        if (nextMap.Runtime is not null) nextMap = nextMap with { Runtime = null };
        maps[mapInstanceId] = nextMap;
        return new CommandResult.Accepted(next with { ChatSessions = sessions, Authorities = authorities, MapInstances = maps },
            new GameFlowEvent[]
            {
                new GameFlowEvent.MapHandoffCancelled(command.ChatSessionId, mapInstanceId, nextMap.State),
                new GameFlowEvent.SessionAuthorityChanged(command.ChatSessionId, CopyHolder(holder)),
            });
    }

    public static CommandResult StartMapRuntime(GameFlowState state, GameFlowCommand.StartMapRuntime command)
    {
        if (!IsNonEmptyString(command.MapInstanceId))
            return InvalidCommand("startMapRuntime requires a non-empty mapInstanceId");
        if (!state.MapInstances.TryGetValue(command.MapInstanceId, out var map))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{command.MapInstanceId}\" not found",
                Details(("mapInstanceId", command.MapInstanceId)));
        if (!state.Campaigns.TryGetValue(map.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{map.CampaignId}\" not found",
                Details(("campaignId", map.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{campaign.Id}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", campaign.Id), ("state", CampaignStateName(campaign.State))));
        if (!GameFlowTransitions.CanMapInstanceTransition(map.State, FsmMapInstanceState.RunningVcmi))
            return InvalidTransition("mapInstance", command.MapInstanceId, MapStateName(map.State), "running_vcmi");
        var session = FindSessionForMap(state, command.MapInstanceId, FsmChatSessionState.HandoffPending);
        if (session is null)
            return Refuse(GameFlowRefusalCodes.HandoffNotFound, $"No pending handoff session for map \"{command.MapInstanceId}\"",
                Details(("mapInstanceId", command.MapInstanceId)));
        state.Authorities.TryGetValue(session.Id, out var binding);
        if (binding is null || binding.Holder is not AuthorityHolder.MapInstance held || held.MapInstanceId != command.MapInstanceId)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{session.Id}\" does not hold authority for map \"{command.MapInstanceId}\"",
                Details(("chatSessionId", session.Id), ("mapInstanceId", command.MapInstanceId)));
        if (!GameFlowTransitions.CanChatSessionTransition(session.State, FsmChatSessionState.SuspendedWhileMapActive))
            return InvalidTransition("chatSession", session.Id, ChatStateName(session.State), "suspended_while_map_active");

        var next = CloneState(state);
        var maps = Mutable(next.MapInstances);
        var sessions = Mutable(next.ChatSessions);
        maps[command.MapInstanceId] = map with { State = GameFlowTransitions.TransitionMapInstance(map.State, FsmMapInstanceState.RunningVcmi) };
        sessions[session.Id] = session with { State = GameFlowTransitions.TransitionChatSession(session.State, FsmChatSessionState.SuspendedWhileMapActive) };
        return new CommandResult.Accepted(next with { MapInstances = maps, ChatSessions = sessions },
            new GameFlowEvent[]
            {
                new GameFlowEvent.MapRuntimeStarted(command.MapInstanceId, session.Id),
                new GameFlowEvent.SessionSuspended(session.Id, command.MapInstanceId),
            });
    }

    public static CommandResult SuspendMap(GameFlowState state, GameFlowCommand.SuspendMap command)
    {
        if (!IsNonEmptyString(command.MapInstanceId))
            return InvalidCommand("suspendMap requires a non-empty mapInstanceId");
        if (!IsOptionalString(command.SaveRef))
            return InvalidCommand("suspendMap saveRef must be a string when provided");
        if (!state.MapInstances.TryGetValue(command.MapInstanceId, out var map))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{command.MapInstanceId}\" not found",
                Details(("mapInstanceId", command.MapInstanceId)));
        if (!state.Campaigns.TryGetValue(map.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{map.CampaignId}\" not found",
                Details(("campaignId", map.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{campaign.Id}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", campaign.Id), ("state", CampaignStateName(campaign.State))));
        if (!GameFlowTransitions.CanMapInstanceTransition(map.State, FsmMapInstanceState.Suspended))
            return InvalidTransition("mapInstance", command.MapInstanceId, MapStateName(map.State), "suspended");
        var session = FindSessionForMap(state, command.MapInstanceId, FsmChatSessionState.SuspendedWhileMapActive);
        if (session is null)
            return Refuse(GameFlowRefusalCodes.HandoffNotFound, $"No suspended chat session for map \"{command.MapInstanceId}\"",
                Details(("mapInstanceId", command.MapInstanceId)));
        state.Authorities.TryGetValue(session.Id, out var binding);
        if (binding is null || binding.Holder is not AuthorityHolder.MapInstance held || held.MapInstanceId != command.MapInstanceId)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{session.Id}\" does not hold authority for map \"{command.MapInstanceId}\"",
                Details(("chatSessionId", session.Id), ("mapInstanceId", command.MapInstanceId)));
        if (!GameFlowTransitions.CanAuthorityTransition(FsmAuthorityKind.MapInstance, FsmAuthorityKind.Suspended))
            return Refuse(GameFlowRefusalCodes.AuthorityConflict, "Authority cannot move to suspended",
                Details(("chatSessionId", session.Id)));

        var next = CloneState(state);
        var maps = Mutable(next.MapInstances);
        var authorities = Mutable(next.Authorities);
        maps[command.MapInstanceId] = map with
        {
            State = GameFlowTransitions.TransitionMapInstance(map.State, FsmMapInstanceState.Suspended),
            SaveRef = command.SaveRef ?? map.SaveRef,
            Runtime = null,
        };
        AuthorityHolder holder = new AuthorityHolder.Suspended();
        authorities[session.Id] = new AuthorityBinding(session.Id, holder);
        return new CommandResult.Accepted(next with { MapInstances = maps, Authorities = authorities },
            new GameFlowEvent[]
            {
                new GameFlowEvent.MapSuspended(command.MapInstanceId, command.SaveRef),
                new GameFlowEvent.SessionAuthorityChanged(session.Id, CopyHolder(holder)),
            });
    }

    public static CommandResult RecordMapResult(GameFlowState state, GameFlowCommand.RecordMapResult command)
    {
        if (!IsNonEmptyString(command.MapInstanceId))
            return InvalidCommand("recordMapResult requires a non-empty mapInstanceId");
        if (command.Result is not (FsmMapInstanceState.Completed or FsmMapInstanceState.Abandoned))
            return InvalidCommand("recordMapResult result must be \"completed\" or \"abandoned\"");
        if (!IsOptionalString(command.SaveRef))
            return InvalidCommand("recordMapResult saveRef must be a string when provided");
        if (!state.MapInstances.TryGetValue(command.MapInstanceId, out var map))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{command.MapInstanceId}\" not found",
                Details(("mapInstanceId", command.MapInstanceId)));
        if (!state.Campaigns.TryGetValue(map.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{map.CampaignId}\" not found",
                Details(("campaignId", map.CampaignId)));
        if (campaign.State is not (FsmCampaignState.Active or FsmCampaignState.Suspended))
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{campaign.Id}\" is {CampaignStateName(campaign.State)}; cannot record map result",
                Details(("campaignId", campaign.Id), ("state", CampaignStateName(campaign.State))));
        if (!GameFlowTransitions.CanMapInstanceTransition(map.State, command.Result))
            return InvalidTransition("mapInstance", command.MapInstanceId, MapStateName(map.State), MapStateName(command.Result));
        var session = FindSessionForMap(state, command.MapInstanceId, FsmChatSessionState.SuspendedWhileMapActive);
        if (session is null)
            return Refuse(GameFlowRefusalCodes.HandoffNotFound, $"No suspended chat session for map \"{command.MapInstanceId}\"",
                Details(("mapInstanceId", command.MapInstanceId)));

        state.Authorities.TryGetValue(session.Id, out var binding);
        var holderValid = map.State switch
        {
            FsmMapInstanceState.RunningVcmi =>
                binding?.Holder is AuthorityHolder.MapInstance held && held.MapInstanceId == command.MapInstanceId,
            FsmMapInstanceState.Suspended => binding?.Holder.Kind == FsmAuthorityKind.Suspended,
            _ => false,
        };
        if (!holderValid)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{session.Id}\" has unexpected authority for map \"{command.MapInstanceId}\" in state {MapStateName(map.State)}",
                Details(("chatSessionId", session.Id), ("mapInstanceId", command.MapInstanceId),
                    ("holder", binding?.Holder.Kind is FsmAuthorityKind k ? AuthorityKindName(k) : null)));
        if (binding!.Holder.Kind == FsmAuthorityKind.MapInstance
            && !GameFlowTransitions.CanAuthorityTransition(FsmAuthorityKind.MapInstance, FsmAuthorityKind.Suspended))
        {
            return Refuse(GameFlowRefusalCodes.AuthorityConflict, "Authority cannot move to suspended",
                Details(("chatSessionId", session.Id)));
        }

        var next = CloneState(state);
        var maps = Mutable(next.MapInstances);
        var authorities = Mutable(next.Authorities);
        maps[command.MapInstanceId] = map with
        {
            State = GameFlowTransitions.TransitionMapInstance(map.State, command.Result),
            SaveRef = command.SaveRef ?? map.SaveRef,
            Runtime = null,
        };
        var events = new List<GameFlowEvent>
        {
            new GameFlowEvent.MapResultRecorded(command.MapInstanceId, command.Result, command.SaveRef),
        };
        if (binding.Holder.Kind == FsmAuthorityKind.MapInstance)
        {
            AuthorityHolder holder = new AuthorityHolder.Suspended();
            authorities[session.Id] = new AuthorityBinding(session.Id, holder);
            events.Add(new GameFlowEvent.SessionAuthorityChanged(session.Id, CopyHolder(holder)));
        }
        return new CommandResult.Accepted(next with { MapInstances = maps, Authorities = authorities }, events);
    }

    /// <summary>W9 bridge outcome: legal FSM transition over map state; D4 regeneration clears old SaveRef/runtime.</summary>
    public static CommandResult ApplyMapBridgeOutcome(GameFlowState state, GameFlowCommand.ApplyMapBridgeOutcome command)
    {
        if (!IsNonEmptyString(command.MapInstanceId))
            return InvalidCommand("applyMapBridgeOutcome requires a non-empty mapInstanceId");
        if (!IsOptionalString(command.SaveRef))
            return InvalidCommand("applyMapBridgeOutcome saveRef must be a string when provided");
        if (command.Result is not (FsmMapInstanceState.Preparing or FsmMapInstanceState.RunningVcmi
            or FsmMapInstanceState.Suspended or FsmMapInstanceState.Completed or FsmMapInstanceState.Abandoned))
            return InvalidCommand("applyMapBridgeOutcome result is not a legal bridge target state");
        if (!state.MapInstances.TryGetValue(command.MapInstanceId, out var map))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{command.MapInstanceId}\" not found",
                Details(("mapInstanceId", command.MapInstanceId)));
        if (!state.Campaigns.TryGetValue(map.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{map.CampaignId}\" not found",
                Details(("campaignId", map.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{campaign.Id}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", campaign.Id), ("state", CampaignStateName(campaign.State))));
        if (!GameFlowTransitions.CanMapInstanceTransition(map.State, command.Result))
            return InvalidTransition("mapInstance", command.MapInstanceId, MapStateName(map.State), MapStateName(command.Result));
        var regenerate = command.Regenerate || (map.State == FsmMapInstanceState.Suspended && command.Result == FsmMapInstanceState.RunningVcmi);
        var next = CloneState(state);
        var maps = Mutable(next.MapInstances);
        var updated = map with
        {
            State = GameFlowTransitions.TransitionMapInstance(map.State, command.Result),
            SaveRef = command.Result == FsmMapInstanceState.RunningVcmi && regenerate
                ? null
                : (command.SaveRef ?? map.SaveRef),
            Runtime = command.Result == FsmMapInstanceState.RunningVcmi ? map.Runtime : null,
        };
        maps[command.MapInstanceId] = updated;
        next = next with { MapInstances = maps };
        var events = new List<GameFlowEvent>();
        if (command.Result == FsmMapInstanceState.RunningVcmi)
        {
            var session = state.ChatSessions.Values.FirstOrDefault(s => s.ActiveMapInstanceId == command.MapInstanceId);
            events.Add(new GameFlowEvent.MapRuntimeStarted(command.MapInstanceId, session?.Id ?? ""));
        }
        else if (command.Result == FsmMapInstanceState.Suspended)
            events.Add(new GameFlowEvent.MapSuspended(command.MapInstanceId, command.SaveRef));
        else if (command.Result is FsmMapInstanceState.Completed or FsmMapInstanceState.Abandoned)
            events.Add(new GameFlowEvent.MapResultRecorded(command.MapInstanceId, command.Result, command.SaveRef));
        return new CommandResult.Accepted(next, events);
    }
}
