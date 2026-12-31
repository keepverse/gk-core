using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using Xunit;

namespace FusionRpg.Core.Tests.GameFlow;

/// <summary>
/// Behaviour parity with blueprint `game-flow-engine` suites (reducer,
/// transitions, encounter, party) under the D1(a) whole-turn clock.
/// Pure in-memory reducer cases; persistence round-trips live in
/// `GameFlowPersistenceTests`.
/// </summary>
public class GameFlowReducerTests
{
    static GameFlowState Empty() => GameFlowState.Empty();

    static GameFlowState Accepted(CommandResult result)
    {
        var accepted = Assert.IsType<CommandResult.Accepted>(result);
        return accepted.NextState;
    }

    static GameFlowRefusal Refused(CommandResult result) =>
        Assert.IsType<CommandResult.Refused>(result).Refusal;

    static GameFlowState ActiveCampaignWithSession(out string sessionId)
    {
        sessionId = "sess-1";
        var s0 = Accepted(GameFlowReducer.ApplyCommand(Empty(), new GameFlowCommand.CreateCampaign("camp-1", "T")));
        var s1 = Accepted(GameFlowReducer.ApplyCommand(s0, new GameFlowCommand.ActivateCampaign("camp-1")));
        return Accepted(GameFlowReducer.ApplyCommand(s1,
            new GameFlowCommand.CreateChatSession(sessionId, "camp-1", new ChatRef("chat-1"))));
    }

    [Fact]
    public void Campaign_lifecycle_transitions_and_refusals()
    {
        var created = Accepted(GameFlowReducer.ApplyCommand(Empty(), new GameFlowCommand.CreateCampaign("c1")));
        Assert.Equal(FsmCampaignState.Created, created.Campaigns["c1"].State);

        Assert.Equal("campaign_already_exists",
            Refused(GameFlowReducer.ApplyCommand(created, new GameFlowCommand.CreateCampaign("c1"))).Code);
        Assert.Equal("invalid_transition",
            Refused(GameFlowReducer.ApplyCommand(created, new GameFlowCommand.SuspendCampaign("c1"))).Code);
        Assert.Equal("campaign_not_found",
            Refused(GameFlowReducer.ApplyCommand(created, new GameFlowCommand.ActivateCampaign("nope"))).Code);

        var active = Accepted(GameFlowReducer.ApplyCommand(created, new GameFlowCommand.ActivateCampaign("c1")));
        var suspended = Accepted(GameFlowReducer.ApplyCommand(active, new GameFlowCommand.SuspendCampaign("c1")));
        Assert.Equal(FsmCampaignState.Suspended, suspended.Campaigns["c1"].State);
        var resumed = Accepted(GameFlowReducer.ApplyCommand(suspended, new GameFlowCommand.ResumeCampaign("c1")));
        Assert.Equal(FsmCampaignState.Active, resumed.Campaigns["c1"].State);
        var ended = Accepted(GameFlowReducer.ApplyCommand(resumed, new GameFlowCommand.EndCampaign("c1")));
        Assert.Equal(FsmCampaignState.Ended, ended.Campaigns["c1"].State);
        Assert.Equal("invalid_transition",
            Refused(GameFlowReducer.ApplyCommand(ended, new GameFlowCommand.ActivateCampaign("c1"))).Code);
    }

    [Fact]
    public void Transition_tables_match_blueprint_verbatim()
    {
        Assert.True(GameFlowTransitions.CanCampaignTransition(FsmCampaignState.Created, FsmCampaignState.Active));
        Assert.False(GameFlowTransitions.CanCampaignTransition(FsmCampaignState.Created, FsmCampaignState.Ended));
        Assert.True(GameFlowTransitions.CanChatSessionTransition(FsmChatSessionState.InStory, FsmChatSessionState.Closed));
        Assert.False(GameFlowTransitions.CanChatSessionTransition(FsmChatSessionState.Closed, FsmChatSessionState.InStory));
        Assert.True(GameFlowTransitions.CanMapInstanceTransition(FsmMapInstanceState.Suspended, FsmMapInstanceState.RunningVcmi));
        Assert.False(GameFlowTransitions.CanMapInstanceTransition(FsmMapInstanceState.Completed, FsmMapInstanceState.Suspended));
        Assert.True(GameFlowTransitions.CanAuthorityTransition(FsmAuthorityKind.Marinara, FsmAuthorityKind.MapInstance));
        Assert.False(GameFlowTransitions.CanAuthorityTransition(FsmAuthorityKind.None, FsmAuthorityKind.Marinara));
        Assert.Throws<InvalidTransitionException>(() =>
            GameFlowTransitions.TransitionCampaign(FsmCampaignState.Ended, FsmCampaignState.Active));
    }

    [Fact]
    public void ChatSession_create_attach_close_flow()
    {
        var state = ActiveCampaignWithSession(out var sessionId);
        Assert.Equal(FsmChatSessionState.InStory, state.ChatSessions[sessionId].State);
        Assert.Equal(FsmAuthorityKind.Marinara, state.Authorities[sessionId].Holder.Kind);

        // chatRef busy guard
        var dup = Refused(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.CreateChatSession("sess-2", "camp-1", new ChatRef("chat-1"))));
        Assert.Equal("chat_ref_busy", dup.Code);

        var attached = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.AttachCharacterToSession(sessionId, "hero-1")));
        Assert.Contains("hero-1", attached.ChatSessions[sessionId].CharacterIds);

        var dupAttach = Refused(GameFlowReducer.ApplyCommand(attached,
            new GameFlowCommand.AttachCharacterToSession(sessionId, "hero-1")));
        Assert.Equal("character_already_attached", dupAttach.Code);

        var closed = Accepted(GameFlowReducer.ApplyCommand(attached, new GameFlowCommand.CloseSession(sessionId)));
        Assert.Equal(FsmChatSessionState.Closed, closed.ChatSessions[sessionId].State);
        Assert.Equal(FsmAuthorityKind.None, closed.Authorities[sessionId].Holder.Kind);
        Assert.Equal("session_closed",
            Refused(GameFlowReducer.ApplyCommand(closed, new GameFlowCommand.CloseSession(sessionId))).Code);
    }

    [Fact]
    public void Campaign_clock_advances_in_whole_turns()
    {
        var state = ActiveCampaignWithSession(out _);
        var advanced = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.AdvanceCampaignTime("camp-1", 5)));
        Assert.Equal(5, advanced.Campaigns["camp-1"].ClockTurn);

        var again = Accepted(GameFlowReducer.ApplyCommand(advanced,
            new GameFlowCommand.AdvanceCampaignTime("camp-1", 2)));
        Assert.Equal(7, again.Campaigns["camp-1"].ClockTurn);

        Assert.Equal("invalid_command",
            Refused(GameFlowReducer.ApplyCommand(again, new GameFlowCommand.AdvanceCampaignTime("camp-1", 0))).Code);
        Assert.Equal("invalid_command",
            Refused(GameFlowReducer.ApplyCommand(again, new GameFlowCommand.AdvanceCampaignTime("camp-1", 32))).Code);
        Assert.Equal("campaign_not_found",
            Refused(GameFlowReducer.ApplyCommand(again, new GameFlowCommand.AdvanceCampaignTime("nope", 1))).Code);
    }

    [Fact]
    public void Map_handoff_full_cycle()
    {
        var state = ActiveCampaignWithSession(out var sessionId);
        var withMap = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.CreateMapInstance("map-1", "camp-1", "map.ref")));
        Assert.Equal(FsmMapInstanceState.Defined, withMap.MapInstances["map-1"].State);

        var handed = Accepted(GameFlowReducer.ApplyCommand(withMap,
            new GameFlowCommand.RequestMapHandoff(sessionId, "map-1")));
        Assert.Equal(FsmChatSessionState.HandoffPending, handed.ChatSessions[sessionId].State);
        Assert.Equal(FsmMapInstanceState.Preparing, handed.MapInstances["map-1"].State);
        Assert.Equal(FsmAuthorityKind.MapInstance, handed.Authorities[sessionId].Holder.Kind);

        var running = Accepted(GameFlowReducer.ApplyCommand(handed,
            new GameFlowCommand.StartMapRuntime("map-1")));
        Assert.Equal(FsmMapInstanceState.RunningVcmi, running.MapInstances["map-1"].State);
        Assert.Equal(FsmChatSessionState.SuspendedWhileMapActive, running.ChatSessions[sessionId].State);

        var leased = Accepted(GameFlowReducer.ApplyCommand(running,
            new GameFlowCommand.RecordMapRuntimeLease("map-1", "proc-1", "2026-01-01T00:00:00Z", 42)));
        Assert.Equal("proc-1", leased.MapInstances["map-1"].Runtime!.SessionId);

        var heartbeated = Accepted(GameFlowReducer.ApplyCommand(leased,
            new GameFlowCommand.HeartbeatMapRuntime("map-1", "proc-1", "2026-01-01T00:01:00Z")));
        Assert.Equal("2026-01-01T00:01:00Z", heartbeated.MapInstances["map-1"].Runtime!.HeartbeatAt);

        var suspended = Accepted(GameFlowReducer.ApplyCommand(heartbeated,
            new GameFlowCommand.SuspendMap("map-1", "save-ref-1")));
        Assert.Equal(FsmMapInstanceState.Suspended, suspended.MapInstances["map-1"].State);
        Assert.Equal(FsmAuthorityKind.Suspended, suspended.Authorities[sessionId].Holder.Kind);
        Assert.Null(suspended.MapInstances["map-1"].Runtime);

        var back = Accepted(GameFlowReducer.ApplyCommand(suspended,
            new GameFlowCommand.ReturnToStory(sessionId)));
        Assert.Equal(FsmChatSessionState.InStory, back.ChatSessions[sessionId].State);
        Assert.Null(back.ChatSessions[sessionId].ActiveMapInstanceId);
        Assert.Equal(FsmAuthorityKind.Marinara, back.Authorities[sessionId].Holder.Kind);
    }

    [Fact]
    public void Map_cancel_handoff_abandons_preparing_map()
    {
        var state = ActiveCampaignWithSession(out var sessionId);
        var withMap = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.CreateMapInstance("map-1", "camp-1", "map.ref")));
        var handed = Accepted(GameFlowReducer.ApplyCommand(withMap,
            new GameFlowCommand.RequestMapHandoff(sessionId, "map-1")));

        var cancelled = Accepted(GameFlowReducer.ApplyCommand(handed,
            new GameFlowCommand.CancelMapHandoff(sessionId)));
        Assert.Equal(FsmChatSessionState.InStory, cancelled.ChatSessions[sessionId].State);
        Assert.Equal(FsmMapInstanceState.Abandoned, cancelled.MapInstances["map-1"].State);
        Assert.Equal(FsmAuthorityKind.Marinara, cancelled.Authorities[sessionId].Holder.Kind);
    }

    [Fact]
    public void Encounter_request_and_finish_restores_authority()
    {
        var state = ActiveCampaignWithSession(out var sessionId);
        var started = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.RequestEncounter("enc-1", "camp-1", EncounterSourceKind.ChatSession, sessionId)));
        Assert.Equal(EncounterState.Active, started.Encounters["enc-1"].State);
        Assert.Equal(FsmAuthorityKind.Encounter, started.Authorities[sessionId].Holder.Kind);

        // Second active encounter in the same campaign is busy-refused.
        Assert.Equal("campaign_busy",
            Refused(GameFlowReducer.ApplyCommand(started,
                new GameFlowCommand.RequestEncounter("enc-2", "camp-1", EncounterSourceKind.ChatSession, sessionId))).Code);

        var ended = Accepted(GameFlowReducer.ApplyCommand(started,
            new GameFlowCommand.EndEncounter("enc-1", "result-1")));
        Assert.Equal(EncounterState.Ended, ended.Encounters["enc-1"].State);
        Assert.Equal("result-1", ended.Encounters["enc-1"].ResultRef);
        Assert.Equal(FsmAuthorityKind.Marinara, ended.Authorities[sessionId].Holder.Kind);

        Assert.Equal("encounter_not_active",
            Refused(GameFlowReducer.ApplyCommand(ended, new GameFlowCommand.AbandonEncounter("enc-1"))).Code);
    }

    [Fact]
    public void Party_create_invite_leader_formation_flow()
    {
        var state = ActiveCampaignWithSession(out var sessionId);
        state = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.AttachCharacterToSession(sessionId, "hero-1")));
        state = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.AttachCharacterToSession(sessionId, "ally-1")));

        var party = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.CreateParty("party-1", "camp-1", sessionId, "hero-1")));
        Assert.Equal(1, party.Parties["party-1"].Members.Count);
        Assert.Equal("hero-1", party.Parties["party-1"].LeaderCharacterId);

        var invited = Accepted(GameFlowReducer.ApplyCommand(party,
            new GameFlowCommand.InviteMember("party-1", "ally-1", PartyMemberRole.Companion)));
        Assert.Equal(2, invited.Parties["party-1"].Members.Count);
        Assert.Equal(2, invited.Parties["party-1"].Revision);

        var leader = Accepted(GameFlowReducer.ApplyCommand(invited,
            new GameFlowCommand.SetLeader("party-1", "ally-1")));
        Assert.Equal("ally-1", leader.Parties["party-1"].LeaderCharacterId);

        var formed = Accepted(GameFlowReducer.ApplyCommand(leader,
            new GameFlowCommand.SetFormation("party-1", new string?[] { "ally-1", "hero-1", null })));
        Assert.Equal(3, formed.Parties["party-1"].FormationSlots!.Count);

        var dismissed = Accepted(GameFlowReducer.ApplyCommand(formed,
            new GameFlowCommand.DismissMember("party-1", "ally-1")));
        Assert.Null(dismissed.Parties["party-1"].FormationSlots![0]);
        Assert.Equal("hero-1", dismissed.Parties["party-1"].LeaderCharacterId);
    }

    [Fact]
    public void WorldMap_register_and_select_node()
    {
        var state = ActiveCampaignWithSession(out var sessionId);
        var nodes = new[]
        {
            new WorldMapLocationNode("n1"),
            new WorldMapLocationNode("n2", Links: new[] { "n1" }),
        };
        var registered = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.RegisterWorldMap("wm-1", "camp-1", sessionId, nodes, "n1")));
        Assert.Equal("n1", registered.WorldMaps["wm-1"].CurrentNodeId);

        var selected = Accepted(GameFlowReducer.ApplyCommand(registered,
            new GameFlowCommand.SelectWorldNode("wm-1", "n2")));
        Assert.Equal("n2", selected.WorldMaps["wm-1"].CurrentNodeId);

        Assert.Equal("world_node_not_found",
            Refused(GameFlowReducer.ApplyCommand(selected,
                new GameFlowCommand.SelectWorldNode("wm-1", "nope"))).Code);
        Assert.Equal("invalid_command",
            Refused(GameFlowReducer.ApplyCommand(selected,
                new GameFlowCommand.SelectWorldNode("wm-1", "n2"))).Code);
    }

    [Fact]
    public void Suspend_campaign_refused_while_map_preparing()
    {
        var state = ActiveCampaignWithSession(out var sessionId);
        var withMap = Accepted(GameFlowReducer.ApplyCommand(state,
            new GameFlowCommand.CreateMapInstance("map-1", "camp-1", "map.ref")));
        var handed = Accepted(GameFlowReducer.ApplyCommand(withMap,
            new GameFlowCommand.RequestMapHandoff(sessionId, "map-1")));

        var refusal = Refused(GameFlowReducer.ApplyCommand(handed, new GameFlowCommand.SuspendCampaign("camp-1")));
        Assert.Equal("campaign_busy", refusal.Code);
    }
}
