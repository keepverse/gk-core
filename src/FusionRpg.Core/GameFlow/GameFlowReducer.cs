using FusionRpg.Core.GameFlow.Handlers;
using static FusionRpg.Core.GameFlow.GameFlowHelpers;

namespace FusionRpg.Core.GameFlow;

/// <summary>
/// Pure FSM reducer dispatch, ported from blueprint `reducer.ts`. One handler
/// per command type — adding a command means adding a handler + a case here,
/// never a branch inside an existing handler.
/// </summary>
public static class GameFlowReducer
{
    public static CommandResult ApplyCommand(GameFlowState state, GameFlowCommand? command)
    {
        if (state is null
            || state.Campaigns is null || state.ChatSessions is null || state.MapInstances is null
            || state.WorldMaps is null || state.Parties is null || state.Encounters is null
            || state.Authorities is null)
        {
            return Refuse(GameFlowRefusalCodes.InvalidState,
                "GameFlowState must contain campaigns, chatSessions, mapInstances, worldMaps, parties, encounters, and authorities maps");
        }
        if (command is null)
            return InvalidCommand("Command must be an object with a string type");

        return command switch
        {
            GameFlowCommand.CreateCampaign c => CampaignHandlers.CreateCampaign(state, c),
            GameFlowCommand.ActivateCampaign c => CampaignHandlers.ActivateCampaign(state, c),
            GameFlowCommand.SuspendCampaign c => CampaignHandlers.SuspendCampaign(state, c),
            GameFlowCommand.ResumeCampaign c => CampaignHandlers.ResumeCampaign(state, c),
            GameFlowCommand.EndCampaign c => CampaignHandlers.EndCampaign(state, c),
            GameFlowCommand.CreateChatSession c => ChatHandlers.CreateChatSession(state, c),
            GameFlowCommand.AttachCharacterToSession c => ChatHandlers.AttachCharacterToSession(state, c),
            GameFlowCommand.CloseSession c => ChatHandlers.CloseSession(state, c),
            GameFlowCommand.ReturnToStory c => ChatHandlers.ReturnToStory(state, c),
            GameFlowCommand.CreateParty c => PartyHandlers.CreateParty(state, c),
            GameFlowCommand.InviteMember c => PartyHandlers.InviteMember(state, c),
            GameFlowCommand.DismissMember c => PartyHandlers.DismissMember(state, c),
            GameFlowCommand.SetMemberActive c => PartyHandlers.SetMemberActive(state, c),
            GameFlowCommand.SetLeader c => PartyHandlers.SetLeader(state, c),
            GameFlowCommand.SetFormation c => PartyHandlers.SetFormation(state, c),
            GameFlowCommand.SetControlMode c => PartyHandlers.SetControlMode(state, c),
            GameFlowCommand.CreateMapInstance c => MapHandlers.CreateMapInstance(state, c),
            GameFlowCommand.RequestMapHandoff c => MapHandlers.RequestMapHandoff(state, c),
            GameFlowCommand.CancelMapHandoff c => MapHandlers.CancelMapHandoff(state, c),
            GameFlowCommand.StartMapRuntime c => MapHandlers.StartMapRuntime(state, c),
            GameFlowCommand.SuspendMap c => MapHandlers.SuspendMap(state, c),
            GameFlowCommand.RecordMapResult c => MapHandlers.RecordMapResult(state, c),
            GameFlowCommand.ApplyMapBridgeOutcome c => MapHandlers.ApplyMapBridgeOutcome(state, c),
            GameFlowCommand.RegisterWorldMap c => WorldHandlers.RegisterWorldMap(state, c),
            GameFlowCommand.SelectWorldNode c => WorldHandlers.SelectWorldNode(state, c),
            GameFlowCommand.AdvanceCampaignTime c => WorldHandlers.AdvanceCampaignTime(state, c),
            GameFlowCommand.RecordMapRuntimeLease c => WorldHandlers.RecordMapRuntimeLease(state, c),
            GameFlowCommand.HeartbeatMapRuntime c => WorldHandlers.HeartbeatMapRuntime(state, c),
            GameFlowCommand.RequestEncounter c => EncounterHandlers.RequestEncounter(state, c),
            GameFlowCommand.EndEncounter c => EncounterHandlers.EndEncounter(state, c),
            GameFlowCommand.AbandonEncounter c => EncounterHandlers.AbandonEncounter(state, c),
            _ => InvalidCommand($"Unknown command type \"{command.Type}\""),
        };
    }
}
