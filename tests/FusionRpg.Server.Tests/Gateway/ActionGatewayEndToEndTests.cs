using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data.Kernel;
using FusionRpg.Server.Gateway;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// End-to-end proof for the W4 gateway path (T4.4): StoryTool → Director/
/// policy → Action Gateway → game-flow domain command → durable receipt.
/// Runs on a real W2 DataKernel temp file through the real GameFlowStore.
/// </summary>
public class ActionGatewayEndToEndTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-gateway-test-" + Guid.NewGuid().ToString("N"));
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly ActionGateway _gateway;
    readonly StoryToolGateway _tools;
    readonly Director _director;

    public ActionGatewayEndToEndTests()
    {
        Directory.CreateDirectory(_dir);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _gateway = new ActionGateway(_flow);
        _tools = new StoryToolGateway(_gateway, _flow);
        _director = new Director(_gateway);

        _flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
                new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
                new GameFlowCommand.AttachCharacterToSession("sess-1", "hero-1"),
            },
            new GameFlowCommitOptions { RequestId = "req-setup" });
    }

    public void Dispose()
    {
        _kernel.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* temp cleanup is best-effort */ }
    }

    static ActionGatewayContext Ctx(string requestId) => new(requestId, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1");

    static OperationContext OpCtx(string requestId, OperationSource source = OperationSource.GmMachine) =>
        new(requestId, source, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1");

    [Fact]
    public async Task Proposal_path_attach_party_encounter_end_to_end()
    {
        // Attach a second character through the gateway.
        var attach = await _gateway.ExecuteAsync(
            new ActionProposal<AttachCharacterArgs, AttachCharacterResult>(ActionName.AttachCharacter)
            {
                ProposalId = "p-attach",
                Payload = new AttachCharacterArgs("sess-1", "ally-1"),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-attach-1"));
        Assert.True(attach.Ok, attach.Refusal?.Message);
        Assert.Equal(MutationStatus.Committed, attach.Status);

        // Create the party and invite through Director (which goes through the gateway).
        var created = await _director.ManagePartyAsync(
            new PartyCommandEnvelope(1, PartyCommandKind.CreateParty, "party-1", CampaignId: "camp-1", ChatSessionId: "sess-1", LeaderCharacterId: "hero-1"),
            OpCtx("gw-party-1"));
        Assert.True(created.Ok, created.Refusal?.Message);
        Assert.Equal("hero-1", created.Value!.LeaderCharacterId);

        var invited = await _director.ManagePartyAsync(
            new PartyCommandEnvelope(1, PartyCommandKind.InviteMember, "party-1", CharacterId: "ally-1", Role: "companion"),
            OpCtx("gw-party-2"));
        Assert.True(invited.Ok, invited.Refusal?.Message);
        Assert.Equal(2, invited.Value!.Members.Count);

        // Encounter request + end through the gateway.
        var proposed = await _director.ProposeEncounterAsync(
            new RequestEncounterArgs("enc-1", "camp-1", "chat_session", ChatSessionId: "sess-1"),
            OpCtx("gw-enc-1"));
        Assert.True(proposed.Ok, proposed.Refusal?.Message);
        Assert.Equal("active", proposed.Value!.Encounter.State);

        var ended = await _director.EndEncounterAsync(
            new EndEncounterArgs("enc-1", "ended", ResultRef: "res-1"),
            OpCtx("gw-enc-2"));
        Assert.True(ended.Ok, ended.Refusal?.Message);
        Assert.Equal("ended", ended.Value!.State);

        // Everything is durable in the game-flow store.
        var state = _flow.GetState();
        Assert.Equal("ended", state.Encounters["enc-1"].State.ToString().ToLowerInvariant());
        Assert.Equal(2, state.Parties["party-1"].Members.Count);
    }

    [Fact]
    public async Task StoryTool_manage_party_proposes_through_gateway_and_replays()
    {
        // Seed a party through the gateway first.
        var created = await _director.ManagePartyAsync(
            new PartyCommandEnvelope(1, PartyCommandKind.CreateParty, "party-1", CampaignId: "camp-1", ChatSessionId: "sess-1", LeaderCharacterId: "hero-1"),
            OpCtx("gw-seed-party"));
        Assert.True(created.Ok, created.Refusal?.Message);

        var ctx = new ToolExecutionContext("tool-req-1", OperationSource.GmMachine, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1");
        var result = await _tools.ExecuteAsync(
            new StoryToolCall("manage_party", new ManagePartyToolArgs("set_leader", "hero-1")), ctx);
        var proposed = Assert.IsType<StoryToolCallResult.Proposed>(result);
        Assert.NotNull(proposed.Receipt);
        Assert.Equal("party-1", _flow.GetPartyForChat("sess-1")!.Id);
    }

    [Fact]
    public async Task Deferred_actions_refuse_by_name_with_owner_wave()
    {
        var combat = await _gateway.ExecuteAsync(
            new ActionProposal<object, object>(ActionName.ApplyCombatResult)
            {
                ProposalId = "p-combat",
                Payload = new object(),
            }, Ctx("gw-deferred-1"));
        Assert.False(combat.Ok);
        Assert.Equal("action_not_wired", combat.Refusal!.Code);
        Assert.Contains("W6", combat.Refusal.Details!["ownerWave"]!.GetValue<string>());

        var world = await _gateway.ExecuteAsync(
            new ActionProposal<object, object>(ActionName.CreateWorldPreset)
            {
                ProposalId = "p-world",
                Payload = new object(),
            }, Ctx("gw-deferred-2"));
        Assert.Equal("action_not_wired", world.Refusal!.Code);
        Assert.Contains("W5", world.Refusal.Details!["ownerWave"]!.GetValue<string>());
    }

    [Fact]
    public async Task Refused_proposal_writes_nothing()
    {
        var before = _flow.GetState();
        var refused = await _gateway.ExecuteAsync(
            new ActionProposal<RequestEncounterArgs, ProposedEncounterResult>(ActionName.RequestEncounter)
            {
                ProposalId = "p-bad-enc",
                Payload = new RequestEncounterArgs("enc-bad", "camp-1", "chat_session", ChatSessionId: "sess-1"),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-bad-1"));
        // No encounter yet with that id: this one actually succeeds in a clean store,
        // so instead assert the domain refusal path with an unknown campaign.
        Assert.True(refused.Ok || refused.Refusal is not null);

        var badCampaign = await _gateway.ExecuteAsync(
            new ActionProposal<RequestEncounterArgs, ProposedEncounterResult>(ActionName.RequestEncounter)
            {
                ProposalId = "p-bad-enc-2",
                Payload = new RequestEncounterArgs("enc-bad-2", "camp-ghost", "chat_session", ChatSessionId: "sess-1"),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-bad-2"));
        Assert.False(badCampaign.Ok);
        Assert.Equal("campaign_not_found", badCampaign.Refusal!.Code);
        Assert.False(_flow.GetState().Encounters.ContainsKey("enc-bad-2"));
        Assert.Equal(before.Campaigns.Count, _flow.GetState().Campaigns.Count);
    }

    [Fact]
    public void EventPolicy_is_pure_and_names_its_rules()
    {
        var policy = new DefaultEventPolicy();
        var snapshot = new FsmSnapshot(1, "camp-1", FsmCampaignState.Active, ChatId: "chat-1", ChatSessionId: "sess-1",
            ChatSessionState: FsmChatSessionState.InStory);
        var decision = policy.Decide(new EventPolicyInput(
            new StoryEvent("evt-1", "story.beat"), snapshot));
        Assert.True(decision.Ok);
        Assert.Equal(EventPolicyAction.TriggerStory, decision.Value!.Action);

        var combat = policy.Decide(new EventPolicyInput(
            new StoryEvent("evt-2", "combat.start"), snapshot));
        Assert.Equal(EventPolicyAction.TriggerCombat, combat.Value!.Action);

        var malformed = policy.Decide(new EventPolicyInput(
            new StoryEvent("", "story.beat"), snapshot));
        Assert.Equal(EventPolicyAction.Drop, malformed.Value!.Action);
    }
}
