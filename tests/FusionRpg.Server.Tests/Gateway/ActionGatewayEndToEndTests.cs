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
        catch (IOException ex)
        {
            Console.Error.WriteLine($"kernel temp cleanup (io) failed for {_dir}: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.Error.WriteLine($"kernel temp cleanup (access) failed for {_dir}: {ex.Message}");
        }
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
        // apply_combat_result and apply_rewards left the deferred table in W6
        // (wired through the application ports); the remaining W9+ entries refuse
        // by name with their owner wave.
        var map = await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcomeRequest, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-map",
                Payload = new MapOutcomeRequest("camp-1", "map-1", "started"),
            }, Ctx("gw-deferred-1"));
        Assert.False(map.Ok);
        // W9 wired apply_map_outcome; a gateway without a composed map port refuses by port name.
        Assert.Equal("domain_port_unavailable", map.Refusal!.Code);
        Assert.Contains("mapOutcome", map.Refusal.Message);

        // create_world_preset left the deferred table in W5 (wired through the
        // forge engine); its live path is covered by
        // CreateWorldPreset_through_gateway_commits_replays_and_lists.
    }

    [Fact]
    public async Task Refused_proposal_writes_nothing()
    {
        var before = _flow.GetState();
        var badCampaign = await _gateway.ExecuteAsync(
            new ActionProposal<RequestEncounterArgs, ProposedEncounterResult>(ActionName.RequestEncounter)
            {
                ProposalId = "p-bad-enc-2",
                Payload = new RequestEncounterArgs("enc-bad-2", "camp-ghost", "chat_session", ChatSessionId: "sess-1"),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-bad-2"));
        Assert.False(badCampaign.Ok);
        // Ghost campaign with a camp-1 context refuses as scope mismatch first
        // (fail-closed ordering); the refusal must still write nothing.
        Assert.Equal("scope_mismatch", badCampaign.Refusal!.Code);
        Assert.False(_flow.GetState().Encounters.ContainsKey("enc-bad-2"));
        Assert.Equal(before.Campaigns.Count, _flow.GetState().Campaigns.Count);
        Assert.Equal(before.Encounters.Count, _flow.GetState().Encounters.Count);
    }

    [Fact]
    public async Task Scope_mismatch_refuses_closed_and_writes_nothing()
    {
        // Context scope camp-1/sess-1 vs payload camp-2: must refuse by name, write nothing.
        var mismatch = await _gateway.ExecuteAsync(
            new ActionProposal<RequestEncounterArgs, ProposedEncounterResult>(ActionName.RequestEncounter)
            {
                ProposalId = "p-scope",
                Payload = new RequestEncounterArgs("enc-scope", "camp-2", "chat_session", ChatSessionId: "sess-1"),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-scope-1"));
        Assert.False(mismatch.Ok);
        Assert.Equal("scope_mismatch", mismatch.Refusal!.Code);
        Assert.False(_flow.GetState().Encounters.ContainsKey("enc-scope"));

        var attachMismatch = await _gateway.ExecuteAsync(
            new ActionProposal<AttachCharacterArgs, AttachCharacterResult>(ActionName.AttachCharacter)
            {
                ProposalId = "p-scope-attach",
                Payload = new AttachCharacterArgs("sess-other", "hero-x"),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-scope-2"));
        Assert.False(attachMismatch.Ok);
        Assert.Equal("scope_mismatch", attachMismatch.Refusal!.Code);
        Assert.DoesNotContain("hero-x", _flow.GetState().ChatSessions["sess-1"].CharacterIds);
    }

    [Fact]
    public async Task Party_scope_checks_cover_non_create_and_cross_scope_targets()
    {
        // Seed party-1 in camp-1 and party-2 in camp-2 directly through the store.
        Assert.IsType<GameFlowCommitResult.Committed>(_flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.AttachCharacterToSession("sess-1", "ally-1"),
                new GameFlowCommand.CreateParty("party-1", "camp-1", "sess-1", "hero-1"),
                new GameFlowCommand.CreateCampaign("camp-2"),
                new GameFlowCommand.ActivateCampaign("camp-2"),
                new GameFlowCommand.CreateChatSession("sess-2", "camp-2", new ChatRef("chat-2")),
                new GameFlowCommand.AttachCharacterToSession("sess-2", "hero-2"),
                new GameFlowCommand.CreateParty("party-2", "camp-2", "sess-2", "hero-2"),
            },
            new GameFlowCommitOptions { RequestId = "req-scope-seed" }));

        // (a) Non-create envelope carrying camp-2 scope under a camp-1 context.
        var envelopeMismatch = await _gateway.ExecuteAsync(
            new ActionProposal<PartyCommandEnvelope, PartyView>(ActionName.ManageParty)
            {
                ProposalId = "p-party-scope-env",
                Payload = new PartyCommandEnvelope(null, PartyCommandKind.InviteMember, "party-1",
                    CampaignId: "camp-2", ChatSessionId: "sess-2", CharacterId: "ally-1"),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-party-scope-1"));
        Assert.False(envelopeMismatch.Ok);
        Assert.Equal("scope_mismatch", envelopeMismatch.Refusal!.Code);
        Assert.Single(_flow.GetParty("party-1")!.Members);

        // (b) Clean envelope but target party-2 belongs to camp-2/sess-2.
        var targetMismatch = await _gateway.ExecuteAsync(
            new ActionProposal<PartyCommandEnvelope, PartyView>(ActionName.ManageParty)
            {
                ProposalId = "p-party-scope-target",
                Payload = new PartyCommandEnvelope(null, PartyCommandKind.InviteMember, "party-2", CharacterId: "hero-1"),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-party-scope-2"));
        Assert.False(targetMismatch.Ok);
        Assert.Equal("scope_mismatch", targetMismatch.Refusal!.Code);
        Assert.Single(_flow.GetParty("party-2")!.Members);
    }

    [Fact]
    public async Task Stale_expected_revision_refuses_with_persisted_receipt()
    {
        var created = await _director.ManagePartyAsync(
            new PartyCommandEnvelope(1, PartyCommandKind.CreateParty, "party-1", CampaignId: "camp-1", ChatSessionId: "sess-1", LeaderCharacterId: "hero-1"),
            OpCtx("gw-stale-seed"));
        Assert.True(created.Ok, created.Refusal?.Message);

        // Party kernel revision is now 1; a writer expecting 999 must lose the CAS.
        var stale = await _gateway.ExecuteAsync(
            new ActionProposal<PartyCommandEnvelope, PartyView>(ActionName.ManageParty)
            {
                ProposalId = "p-stale",
                Payload = new PartyCommandEnvelope(999, PartyCommandKind.SetLeader, "party-1", CharacterId: "hero-1"),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-stale-1"));
        Assert.False(stale.Ok);
        Assert.Equal("stale_revision", stale.Refusal!.Code);
        Assert.NotNull(stale.Receipt);

        var stored = _flow.GetReceipt("gw-stale-1");
        Assert.NotNull(stored);
        Assert.False(stored!.Accepted);
    }

    [Fact]
    public async Task Replay_keeps_status_and_receipt_identity()
    {
        var proposal = new ActionProposal<AttachCharacterArgs, AttachCharacterResult>(ActionName.AttachCharacter)
        {
            ProposalId = "p-replay",
            Payload = new AttachCharacterArgs("sess-1", "ally-replay"),
            Source = OperationSource.GmMachine,
        };
        var first = await _gateway.ExecuteAsync(proposal, Ctx("gw-replay-1"));
        Assert.Equal(MutationStatus.Committed, first.Status);

        var second = await _gateway.ExecuteAsync(proposal, Ctx("gw-replay-1"));
        Assert.Equal(MutationStatus.Replayed, second.Status);
        Assert.Equal(first.Receipt, second.Receipt);
        Assert.Single(_flow.GetState().ChatSessions["sess-1"].CharacterIds.Where(id => id == "ally-replay"));
    }

    [Fact]
    public async Task CreateWorldPreset_through_gateway_commits_replays_and_lists()
    {
        var forge = FusionRpg.Core.Content.WorldForgeContentEngine.Create();
        var gateway = new ActionGateway(_flow, forge);
        var tools = new StoryToolGateway(gateway, _flow, forge: forge);
        var preset = new WorldPreset("Gateway March", "temperate forest",
            BiomeHints: new[] { "temperate forest" }, DangerTierHint: DangerTier.Moderate, Scale: WorldScale.Small);

        var proposal = new ActionProposal<WorldPreset, WorldResolution>(ActionName.CreateWorldPreset)
        {
            ProposalId = "p-world-gw",
            Payload = preset,
            Source = OperationSource.Tool,
        };
        var committed = await gateway.ExecuteAsync(proposal, Ctx("gw-world-1"));
        Assert.True(committed.Ok, committed.Refusal?.Message);
        Assert.Equal(MutationStatus.Committed, committed.Status);
        Assert.Matches(@"^world:gateway-march-[0-9a-f]{8}$", committed.Value!.WorldId);

        // Replay keeps status + receipt identity (ledger semantics surface through gateway).
        var replayed = await gateway.ExecuteAsync(proposal, Ctx("gw-world-1"));
        Assert.Equal(MutationStatus.Replayed, replayed.Status);
        Assert.Equal(committed.Receipt, replayed.Receipt);

        // Compiled world document is readable back through the forge catalog.
        var read = await forge.ReadDocumentAsync(committed.Value.ContentRef);
        Assert.True(read.Ok);

        // Tool surface: list_content_options reads the catalog; create via tool replays too.
        var ctx = new ToolExecutionContext("tool-world-1", OperationSource.Tool, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1");
        var viaTool = await tools.ExecuteAsync(
            new StoryToolCall("create_world_preset", new CreateWorldPresetToolArgs(preset)), ctx);
        Assert.IsType<StoryToolCallResult.Proposed>(viaTool);

        var listed = await tools.ExecuteAsync(
            new StoryToolCall("list_content_options", new ListContentOptionsToolArgs(new ContentListQuery(Kind: "biome", Limit: 10))), ctx);
        var value = Assert.IsType<StoryToolCallResult.Value>(listed);
        Assert.NotNull(value.Payload);

        // Invalid preset refuses by name and writes no overlay document.
        var invalid = await gateway.ExecuteAsync(
            new ActionProposal<WorldPreset, WorldResolution>(ActionName.CreateWorldPreset)
            {
                ProposalId = "p-world-bad",
                Payload = new WorldPreset(""),
                Source = OperationSource.Tool,
            }, Ctx("gw-world-bad"));
        Assert.False(invalid.Ok);
        Assert.Equal("world_name_required", invalid.Refusal!.Code);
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
