using FusionRpg.Contracts;
using static FusionRpg.Core.GameFlow.GameFlowHelpers;
using static FusionRpg.Core.GameFlow.Handlers.CampaignHandlers;

namespace FusionRpg.Core.GameFlow.Handlers;

/// <summary>Encounter commands, ported 1:1 from blueprint `handlers/encounter.ts`.</summary>
public static class EncounterHandlers
{
    public static CommandResult RequestEncounter(GameFlowState state, GameFlowCommand.RequestEncounter command)
    {
        if (!IsNonEmptyString(command.EncounterId) || !IsNonEmptyString(command.CampaignId)
            || !IsOptionalString(command.ChatSessionId) || !IsOptionalString(command.MapInstanceId)
            || !IsOptionalString(command.SourceRef) || !IsOptionalString(command.SpecDigest)
            || command.SourceKind is not (EncounterSourceKind.VisualNovel or EncounterSourceKind.EventTrigger
                or EncounterSourceKind.MapInstance or EncounterSourceKind.ChatSession or EncounterSourceKind.Standalone))
        {
            return InvalidCommand("requestEncounter requires encounterId, campaignId, valid sourceKind and optional string refs");
        }
        if (command.SourceKind == EncounterSourceKind.MapInstance && !IsNonEmptyString(command.MapInstanceId))
            return InvalidCommand("requestEncounter with sourceKind map_instance requires a non-empty mapInstanceId");
        if (command.SourceKind != EncounterSourceKind.MapInstance && command.MapInstanceId is not null)
            return InvalidCommand("requestEncounter mapInstanceId is only allowed when sourceKind is map_instance");

        if (!state.Campaigns.TryGetValue(command.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{command.CampaignId}\" not found",
                Details(("campaignId", command.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{command.CampaignId}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", command.CampaignId), ("state", CampaignStateName(campaign.State))));
        if (state.Encounters.ContainsKey(command.EncounterId))
            return Refuse(GameFlowRefusalCodes.EncounterAlreadyExists, $"Encounter \"{command.EncounterId}\" already exists",
                Details(("encounterId", command.EncounterId)));
        var activeEncounter = state.Encounters.Values.FirstOrDefault(entry =>
            entry.CampaignId == command.CampaignId && entry.State == EncounterState.Active);
        if (activeEncounter is not null)
            return Refuse(GameFlowRefusalCodes.CampaignBusy,
                $"Campaign \"{command.CampaignId}\" already has active encounter \"{activeEncounter.Id}\"",
                Details(("campaignId", command.CampaignId), ("encounterId", activeEncounter.Id)));

        ChatSessionNode session;
        AuthorityHolder returnHolder;
        if (command.MapInstanceId is not null)
        {
            if (!state.MapInstances.TryGetValue(command.MapInstanceId, out var map))
                return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{command.MapInstanceId}\" not found",
                    Details(("mapInstanceId", command.MapInstanceId)));
            if (map.CampaignId != command.CampaignId)
                return Refuse(GameFlowRefusalCodes.CampaignMismatch, $"Map \"{command.MapInstanceId}\" belongs to another campaign",
                    Details(("mapInstanceId", command.MapInstanceId), ("campaignId", command.CampaignId)));
            if (map.State != FsmMapInstanceState.RunningVcmi)
                return Refuse(GameFlowRefusalCodes.MapNotReady,
                    $"Map instance \"{command.MapInstanceId}\" is {MapStateName(map.State)}; must be running_vcmi for RPG encounter",
                    Details(("mapInstanceId", command.MapInstanceId), ("state", MapStateName(map.State))));
            var found = state.ChatSessions.Values.FirstOrDefault(entry =>
                entry.ActiveMapInstanceId == command.MapInstanceId &&
                entry.State == FsmChatSessionState.SuspendedWhileMapActive);
            if (found is null)
                return Refuse(GameFlowRefusalCodes.HandoffNotFound, $"No active map session for map \"{command.MapInstanceId}\"",
                    Details(("mapInstanceId", command.MapInstanceId)));
            session = found;
            if (command.ChatSessionId is not null && command.ChatSessionId != session.Id)
                return Refuse(GameFlowRefusalCodes.CampaignMismatch,
                    $"Chat session \"{command.ChatSessionId}\" does not hold map \"{command.MapInstanceId}\"",
                    Details(("chatSessionId", command.ChatSessionId), ("mapInstanceId", command.MapInstanceId), ("holderSessionId", session.Id)));
            if (session.CampaignId != command.CampaignId)
                return Refuse(GameFlowRefusalCodes.CampaignMismatch, $"Chat session \"{session.Id}\" belongs to another campaign",
                    Details(("chatSessionId", session.Id), ("campaignId", command.CampaignId)));
            state.Authorities.TryGetValue(session.Id, out var binding);
            if (binding is null || binding.Holder is not AuthorityHolder.MapInstance held || held.MapInstanceId != command.MapInstanceId)
                return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                    $"Chat session \"{session.Id}\" does not hold map authority for \"{command.MapInstanceId}\"",
                    Details(("chatSessionId", session.Id), ("mapInstanceId", command.MapInstanceId),
                        ("holder", binding?.Holder.Kind is FsmAuthorityKind k ? AuthorityKindName(k) : null)));
            returnHolder = new AuthorityHolder.MapInstance(command.MapInstanceId);
        }
        else
        {
            if (command.ChatSessionId is null)
                return InvalidCommand("requestEncounter requires chatSessionId (or mapInstanceId with an active map session)");
            if (!state.ChatSessions.TryGetValue(command.ChatSessionId, out var foundSession))
                return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session \"{command.ChatSessionId}\" not found",
                    Details(("chatSessionId", command.ChatSessionId)));
            session = foundSession;
            if (session.CampaignId != command.CampaignId)
                return Refuse(GameFlowRefusalCodes.CampaignMismatch, $"Chat session \"{command.ChatSessionId}\" belongs to another campaign",
                    Details(("chatSessionId", command.ChatSessionId), ("campaignId", command.CampaignId)));
            if (session.State == FsmChatSessionState.Closed)
                return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{command.ChatSessionId}\" is closed",
                    Details(("chatSessionId", command.ChatSessionId)));
            if (session.State != FsmChatSessionState.InStory)
                return Refuse(GameFlowRefusalCodes.InvalidState,
                    $"Chat session \"{command.ChatSessionId}\" is {ChatStateName(session.State)}; only in_story can start a chat encounter",
                    Details(("chatSessionId", command.ChatSessionId), ("state", ChatStateName(session.State))));
            state.Authorities.TryGetValue(command.ChatSessionId, out var binding);
            if (binding is null || binding.Holder.Kind != FsmAuthorityKind.Marinara)
                return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                    $"Chat session \"{command.ChatSessionId}\" must hold Marinara authority to start an encounter",
                    Details(("chatSessionId", command.ChatSessionId), ("holder", binding?.Holder.Kind is FsmAuthorityKind k ? AuthorityKindName(k) : null)));
            returnHolder = new AuthorityHolder.Marinara();
        }

        if (!GameFlowTransitions.CanAuthorityTransition(returnHolder.Kind, FsmAuthorityKind.Encounter))
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Authority cannot move from {AuthorityKindName(returnHolder.Kind)} to encounter",
                Details(("chatSessionId", session.Id)));

        var next = CloneState(state);
        var encounters = Mutable(next.Encounters);
        var authorities = Mutable(next.Authorities);
        encounters[command.EncounterId] = new EncounterNode(
            command.EncounterId,
            command.CampaignId,
            command.SourceKind,
            EncounterState.Active,
            CopyHolder(returnHolder),
            session.Id,
            command.MapInstanceId,
            command.SourceRef,
            command.SpecDigest);
        AuthorityHolder holder = new AuthorityHolder.Encounter(command.EncounterId);
        authorities[session.Id] = new AuthorityBinding(session.Id, holder);
        return new CommandResult.Accepted(next with { Encounters = encounters, Authorities = authorities },
            new GameFlowEvent[]
            {
                new GameFlowEvent.EncounterStarted(command.EncounterId, command.CampaignId, session.Id, command.SourceKind, command.MapInstanceId),
                new GameFlowEvent.SessionAuthorityChanged(session.Id, CopyHolder(holder)),
            });
    }

    static CommandResult FinishEncounter(
        GameFlowState state, string encounterId, EncounterState outcome, string? resultRef, string? reason)
    {
        var verb = outcome == EncounterState.Ended ? "endEncounter" : "abandonEncounter";
        if (!IsNonEmptyString(encounterId))
            return InvalidCommand($"{verb} requires a non-empty encounterId");
        if (!state.Encounters.TryGetValue(encounterId, out var encounter))
            return Refuse(GameFlowRefusalCodes.EncounterNotFound, $"Encounter \"{encounterId}\" not found",
                Details(("encounterId", encounterId)));
        if (encounter.State != EncounterState.Active)
            return Refuse(GameFlowRefusalCodes.EncounterNotActive,
                $"Encounter \"{encounterId}\" is {EncounterStateName(encounter.State)}; cannot finish it",
                Details(("encounterId", encounterId), ("state", EncounterStateName(encounter.State))));

        ChatSessionNode? session = null;
        if (encounter.ChatSessionId is not null)
            state.ChatSessions.TryGetValue(encounter.ChatSessionId, out session);
        if (session is null)
            return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session for encounter \"{encounterId}\" not found",
                Details(("encounterId", encounterId), ("chatSessionId", encounter.ChatSessionId)));

        var holder = encounter.ReturnHolder;
        if (holder.Kind == FsmAuthorityKind.Marinara)
        {
            if (session.State == FsmChatSessionState.Closed)
                return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{session.Id}\" is closed",
                    Details(("chatSessionId", session.Id)));
        }
        else if (holder is AuthorityHolder.MapInstance heldMap)
        {
            if (!state.MapInstances.TryGetValue(heldMap.MapInstanceId, out var map))
                return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{heldMap.MapInstanceId}\" not found",
                    Details(("mapInstanceId", heldMap.MapInstanceId)));
            if (map.State != FsmMapInstanceState.RunningVcmi)
                return Refuse(GameFlowRefusalCodes.MapNotReady,
                    $"Map instance \"{heldMap.MapInstanceId}\" is {MapStateName(map.State)}; cannot restore map authority",
                    Details(("mapInstanceId", heldMap.MapInstanceId), ("state", MapStateName(map.State))));
        }
        else
        {
            return Refuse(GameFlowRefusalCodes.InvalidState,
                $"Encounter \"{encounterId}\" has an unsupported return authority",
                Details(("encounterId", encounterId), ("returnHolder", AuthorityKindName(holder.Kind))));
        }

        if (!GameFlowTransitions.CanAuthorityTransition(FsmAuthorityKind.Encounter, holder.Kind))
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Authority cannot move from encounter to {AuthorityKindName(holder.Kind)}",
                Details(("encounterId", encounterId), ("chatSessionId", session.Id)));

        var next = CloneState(state);
        var encounters = Mutable(next.Encounters);
        var authorities = Mutable(next.Authorities);
        encounters[encounterId] = encounter with
        {
            State = outcome,
            ResultRef = outcome == EncounterState.Ended && resultRef is not null ? resultRef : encounter.ResultRef,
        };
        var restored = CopyHolder(holder);
        authorities[session.Id] = new AuthorityBinding(session.Id, restored);
        var events = new List<GameFlowEvent>();
        if (outcome == EncounterState.Ended)
            events.Add(new GameFlowEvent.EncounterEnded(encounterId, resultRef));
        else
            events.Add(new GameFlowEvent.EncounterAbandoned(encounterId, reason));
        events.Add(new GameFlowEvent.SessionAuthorityChanged(session.Id, CopyHolder(restored)));
        return new CommandResult.Accepted(next with { Encounters = encounters, Authorities = authorities }, events);
    }

    static string EncounterStateName(EncounterState state) => state switch
    {
        EncounterState.Active => "active",
        EncounterState.Ended => "ended",
        _ => "abandoned",
    };

    public static CommandResult EndEncounter(GameFlowState state, GameFlowCommand.EndEncounter command)
    {
        if (!IsOptionalString(command.ResultRef))
            return InvalidCommand("endEncounter resultRef must be a string when provided");
        return FinishEncounter(state, command.EncounterId, EncounterState.Ended, command.ResultRef, null);
    }

    public static CommandResult AbandonEncounter(GameFlowState state, GameFlowCommand.AbandonEncounter command)
    {
        if (!IsOptionalString(command.Reason))
            return InvalidCommand("abandonEncounter reason must be a string when provided");
        return FinishEncounter(state, command.EncounterId, EncounterState.Abandoned, null, command.Reason);
    }
}
