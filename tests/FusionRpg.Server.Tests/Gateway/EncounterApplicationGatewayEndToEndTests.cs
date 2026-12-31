using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data.Kernel;
using FusionRpg.Server.Gateway;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// T6.4 end-to-end proof: StoryTool propose_encounter resolves through the W5
/// world-forge resolver and requests via the gateway; apply_combat_result ends
/// the FSM encounter and records combatant changes durably; apply_rewards
/// records the W5-resolved grant set idempotently by encounter+digest. Refused
/// proposals write nothing.
/// </summary>
public class EncounterApplicationGatewayEndToEndTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-gateway-enc-app-" + Guid.NewGuid().ToString("N"));
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly WorldForgeContentEngine _forge;
    readonly CombatResultApplicationStore _combatApply;
    readonly RewardApplicationStore _rewardApply;
    readonly ActionGateway _gateway;
    readonly StoryToolGateway _tools;

    public EncounterApplicationGatewayEndToEndTests()
    {
        Directory.CreateDirectory(_dir);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _forge = WorldForgeContentEngine.Create();
        _combatApply = new CombatResultApplicationStore(_flow, _kernel);
        _rewardApply = new RewardApplicationStore(_flow, _kernel);
        _gateway = new ActionGateway(_flow, _forge, _combatApply, _rewardApply);
        _tools = new StoryToolGateway(_gateway, _flow, forge: _forge);

        _flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
                new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
                new GameFlowCommand.AttachCharacterToSession("sess-1", "hero-1"),
                new GameFlowCommand.AttachCharacterToSession("sess-1", "ally-1"),
                new GameFlowCommand.CreateParty("party-1", "camp-1", "sess-1", "hero-1"),
                new GameFlowCommand.InviteMember("party-1", "ally-1"),
                new GameFlowCommand.CreateCampaign("camp-2"),
                new GameFlowCommand.ActivateCampaign("camp-2"),
                new GameFlowCommand.CreateChatSession("sess-2", "camp-2", new ChatRef("chat-2")),
                new GameFlowCommand.CreateCampaign("camp-3"),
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

    static ActionGatewayContext Ctx(string requestId, string? encounterId = null) =>
        new(requestId, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1", EncounterId: encounterId);

    static ToolExecutionContext ToolCtx(string requestId) =>
        new(requestId, OperationSource.GmMachine, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1");

    static void SeedEncounter(GameFlowStore flow, string encounterId, string requestId = "seed-enc", string? specDigest = null)
    {
        var result = flow.ApplyCommand(
            new GameFlowCommand.RequestEncounter(
                encounterId, "camp-1", EncounterSourceKind.ChatSession,
                ChatSessionId: "sess-1", SourceRef: "sess-1",
                SpecDigest: specDigest ?? ("sha256:" + new string('1', 64))),
            new GameFlowCommitOptions { RequestId = requestId });
        Assert.IsType<GameFlowCommitResult.Committed>(result);
    }

    static PartyView PartyOf(GameFlowStore flow) => GatewayViews.PartyViewOf(flow.GetParty("party-1")!);

    async Task<RewardResolution> ResolveRewardAsync(string encounterId, string requestId)
    {
        var result = await _forge.ResolveRewardAsync(new ForgeRewardResolutionRequest(
            requestId, encounterId, "victory", "sha256:" + new string('1', 64), PartyOf(_flow),
            ContentPackPins: new[] { ContentStore.FixturePackPin }));
        Assert.True(result.Ok, result.Refusal?.Message);
        return result.Value!;
    }

    [Fact]
    public async Task Propose_encounter_tool_resolves_via_world_forge_and_requests_encounter()
    {
        var call = new StoryToolCall("propose_encounter", new ProposeEncounterToolArgs("hunt", "forest"));
        var result = await _tools.ExecuteAsync(call, ToolCtx("tool-propose-1"));
        var proposed = Assert.IsType<StoryToolCallResult.Proposed>(result);
        Assert.NotNull(proposed.Receipt);

        var state = _flow.GetState();
        var encounter = Assert.Single(state.Encounters.Values);
        Assert.Equal(EncounterState.Active, encounter.State);
        Assert.Equal(EncounterSourceKind.Standalone, encounter.SourceKind);
        Assert.Equal("camp-1", encounter.CampaignId);
        Assert.Equal("sess-1", encounter.ChatSessionId);
        Assert.Equal("sess-1", encounter.SourceRef);
        Assert.Matches(@"^encounter:[0-9a-f]{24}$", encounter.Id);
        Assert.Matches(@"^sha256:[0-9a-f]{64}$", encounter.SpecDigest!);
        Assert.Equal(EncounterProposalFlow.DeriveEncounterId("camp-1", "tool-propose-1", encounter.SpecDigest!),
            encounter.Id);
        Assert.IsType<AuthorityHolder.Encounter>(state.Authorities["sess-1"].Holder);

        // A repeated proposal sees the active encounter and refuses by name
        // before touching the gateway (blueprint prepare-then-propose order);
        // no second encounter is created.
        var replay = await _tools.ExecuteAsync(call, ToolCtx("tool-propose-1"));
        var refusedReplay = Assert.IsType<StoryToolCallResult.Refused>(replay);
        Assert.Equal("encounter_already_active", refusedReplay.Refusal.Code);
        Assert.Single(_flow.GetState().Encounters);
    }

    [Fact]
    public async Task Propose_encounter_refuses_without_scope_or_party_and_writes_nothing()
    {
        var noScope = await _tools.ExecuteAsync(
            new StoryToolCall("propose_encounter", new ProposeEncounterToolArgs("hunt")),
            new ToolExecutionContext("tool-propose-noscope", OperationSource.GmMachine));
        var noScopeRefused = Assert.IsType<StoryToolCallResult.Refused>(noScope);
        Assert.Equal("encounter_scope_missing", noScopeRefused.Refusal.Code);

        var noParty = await _tools.ExecuteAsync(
            new StoryToolCall("propose_encounter", new ProposeEncounterToolArgs("story")),
            new ToolExecutionContext("tool-propose-noparty", OperationSource.GmMachine,
                ChatId: "chat-2", ChatSessionId: "sess-2", CampaignId: "camp-2"));
        var noPartyRefused = Assert.IsType<StoryToolCallResult.Refused>(noParty);
        Assert.Equal("party_missing", noPartyRefused.Refusal.Code);

        var inactiveCampaign = await _tools.ExecuteAsync(
            new StoryToolCall("propose_encounter", new ProposeEncounterToolArgs("story")),
            new ToolExecutionContext("tool-propose-inactive", OperationSource.GmMachine, CampaignId: "camp-3"));
        var inactiveRefused = Assert.IsType<StoryToolCallResult.Refused>(inactiveCampaign);
        Assert.Equal("campaign_not_active", inactiveRefused.Refusal.Code);
        Assert.Empty(_flow.GetState().Encounters);
    }

    [Fact]
    public async Task Apply_combat_result_ends_encounter_records_changes_and_replays()
    {
        SeedEncounter(_flow, "enc-combat-1", "seed-enc-combat-1");
        var request = new CombatResultApplyRequest(
            "enc-combat-1", "camp-1", "ended", "sha256:" + new string('1', 64),
            new[]
            {
                new CombatantResultChange(
                    "hero-1", 2, new JsonObject[]
                    {
                        new() { ["path"] = "/hp/current", ["value"] = 7 },
                    }, "hero-1"),
                new CombatantResultChange(
                    "ally-1", 1, new JsonObject[]
                    {
                        new() { ["path"] = "/conditions", ["value"] = new JsonArray() },
                    }, "ally-1"),
            },
            ResultRef: "result-1");
        var proposal = new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
        {
            ProposalId = "p-combat-1",
            Payload = request,
            Source = OperationSource.GmMachine,
        };
        var ctx = Ctx("gw-combat-1", "enc-combat-1");
        var first = await _gateway.ExecuteAsync(proposal, ctx);
        Assert.True(first.Ok, first.Refusal?.Message);
        Assert.Equal(MutationStatus.Committed, first.Status);
        Assert.Equal(new[] { "hero-1", "ally-1" }, first.Value!.AppliedCharacterIds);
        Assert.NotNull(first.Receipt);

        var state = _flow.GetState();
        Assert.Equal(EncounterState.Ended, state.Encounters["enc-combat-1"].State);
        Assert.Equal("result-1", state.Encounters["enc-combat-1"].ResultRef);
        var record = _kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-combat-1");
        Assert.NotNull(record);
        Assert.Equal(1, record!.Revision);
        Assert.Equal("ended", record.Data!["outcome"]!.GetValue<string>());
        Assert.Equal(2, ((JsonArray)record.Data!["combatants"]!).Count);
        Assert.Equal(2, ((JsonArray)record.Data!["appliedCharacterIds"]!).Count);

        // Replay with the same requestId: status replayed, same receipt, record stays revision 1.
        var replay = await _gateway.ExecuteAsync(proposal, ctx);
        Assert.True(replay.Ok);
        Assert.Equal(MutationStatus.Replayed, replay.Status);
        Assert.Equal(first.Receipt, replay.Receipt);
        Assert.Equal(first.Value!.AppliedCharacterIds, replay.Value!.AppliedCharacterIds);
        Assert.Equal(1, _kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-combat-1")!.Revision);

        // Outcome abandoned maps to the abandonEncounter command.
        SeedEncounter(_flow, "enc-combat-2", "seed-enc-combat-2");
        var abandonedProposal = new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
        {
            ProposalId = "p-combat-2",
            Payload = new CombatResultApplyRequest(
                "enc-combat-2", "camp-1", "abandoned", "sha256:" + new string('1', 64),
                new[] { new CombatantResultChange("hero-1", 1, Array.Empty<JsonObject>()) }),
            Source = OperationSource.GmMachine,
        };
        var abandoned = await _gateway.ExecuteAsync(abandonedProposal, Ctx("gw-combat-2", "enc-combat-2"));
        Assert.True(abandoned.Ok, abandoned.Refusal?.Message);
        Assert.Equal(EncounterState.Abandoned, _flow.GetState().Encounters["enc-combat-2"].State);
    }

    [Fact]
    public async Task Apply_combat_result_refusals_write_nothing()
    {
        SeedEncounter(_flow, "enc-combat-refuse", "seed-enc-combat-refuse");
        var valid = new CombatResultApplyRequest(
            "enc-combat-refuse", "camp-1", "ended", "sha256:" + new string('1', 64),
            new[] { new CombatantResultChange("hero-1", 1, Array.Empty<JsonObject>()) });

        var scopeMismatch = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            {
                ProposalId = "p-combat-scope",
                Payload = valid,
                Source = OperationSource.GmMachine,
            },
            new ActionGatewayContext("gw-combat-scope", ChatId: "chat-1", ChatSessionId: "sess-1",
                CampaignId: "camp-2", EncounterId: "enc-combat-refuse"));
        Assert.False(scopeMismatch.Ok);
        Assert.Equal("scope_mismatch", scopeMismatch.Refusal!.Code);

        var badOutcome = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            {
                ProposalId = "p-combat-bad",
                Payload = valid with { Outcome = "victory" },
                Source = OperationSource.GmMachine,
            }, Ctx("gw-combat-bad", "enc-combat-refuse"));
        Assert.False(badOutcome.Ok);
        Assert.Equal("invalid_payload", badOutcome.Refusal!.Code);

        var missingContext = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            {
                ProposalId = "p-combat-noscope",
                Payload = valid,
                Source = OperationSource.GmMachine,
            },
            new ActionGatewayContext("gw-combat-noscope", ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1"));
        Assert.False(missingContext.Ok);
        Assert.Equal("scope_mismatch", missingContext.Refusal!.Code);

        var specMismatch = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            {
                ProposalId = "p-combat-spec",
                Payload = valid with { SpecDigest = "sha256:" + new string('9', 64) },
                Source = OperationSource.GmMachine,
            }, Ctx("gw-combat-spec", "enc-combat-refuse"));
        Assert.False(specMismatch.Ok);
        Assert.Equal("spec_digest_mismatch", specMismatch.Refusal!.Code);

        var missing = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            {
                ProposalId = "p-combat-missing",
                Payload = valid with { EncounterId = "enc-missing" },
                Source = OperationSource.GmMachine,
            }, Ctx("gw-combat-missing", "enc-missing"));
        Assert.False(missing.Ok);
        Assert.Equal("encounter_not_found", missing.Refusal!.Code);

        Assert.Equal(EncounterState.Active, _flow.GetState().Encounters["enc-combat-refuse"].State);
        Assert.Null(_kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-combat-refuse"));
        Assert.Null(_kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-missing"));
    }

    [Fact]
    public async Task Apply_rewards_records_w5_resolution_idempotently_by_encounter_and_digest()
    {
        SeedEncounter(_flow, "enc-rewards-1", "seed-enc-rewards-1");
        Assert.IsType<GameFlowCommitResult.Committed>(_flow.ApplyCommand(
            new GameFlowCommand.EndEncounter("enc-rewards-1", "result-1"),
            new GameFlowCommitOptions { RequestId = "seed-end-enc-rewards-1" }));
        var resolution = await ResolveRewardAsync("enc-rewards-1", "req-reward-resolve-1");
        Assert.NotEmpty(resolution.Grants);
        Assert.Matches(@"^sha256:[0-9a-f]{64}$", resolution.RewardDigest);

        var request = new RewardApplyRequest("enc-rewards-1", "victory", resolution);
        var proposal = new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
        {
            ProposalId = "p-rewards-1",
            Payload = request,
            Source = OperationSource.GmMachine,
        };
        var first = await _gateway.ExecuteAsync(proposal, Ctx("gw-reward-1", "enc-rewards-1"));
        Assert.True(first.Ok, first.Refusal?.Message);
        Assert.Equal(MutationStatus.Committed, first.Status);
        Assert.True(first.Value!.Applied);
        Assert.Equal(resolution.RewardDigest, first.Value.RewardDigest);
        Assert.NotNull(first.Receipt);

        var recordId = $"enc-rewards-1:{resolution.RewardDigest}";
        var record = _kernel.GetRecord(RewardApplicationStore.KindName, recordId);
        Assert.NotNull(record);
        Assert.Equal(1, record!.Revision);
        Assert.True(record.Data!["applied"]!.GetValue<bool>());
        Assert.Equal(resolution.Grants.Count, ((JsonArray)record.Data!["resolution"]!["grants"]!).Count);

        // Same requestId replay: replayed + same receipt, record unchanged.
        var replay = await _gateway.ExecuteAsync(proposal, Ctx("gw-reward-1", "enc-rewards-1"));
        Assert.True(replay.Ok);
        Assert.Equal(MutationStatus.Replayed, replay.Status);
        Assert.Equal(first.Receipt, replay.Receipt);
        Assert.Equal(first.Value!.RewardDigest, replay.Value!.RewardDigest);
        Assert.Equal(1, _kernel.GetRecord(RewardApplicationStore.KindName, recordId)!.Revision);

        // Different requestId, same encounter+digest: still replay of the stored result.
        var otherRequest = await _gateway.ExecuteAsync(proposal, Ctx("gw-reward-2", "enc-rewards-1"));
        Assert.True(otherRequest.Ok);
        Assert.Equal(MutationStatus.Replayed, otherRequest.Status);
        Assert.Equal(first.Value!.RewardDigest, otherRequest.Value!.RewardDigest);
        Assert.Equal(1, _kernel.GetRecord(RewardApplicationStore.KindName, recordId)!.Revision);

        // A second application for the same encounter with a different digest is refused.
        var otherDigest = "sha256:" + new string('b', 64);
        var secondResolution = resolution with { RewardDigest = otherDigest };
        var second = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "p-rewards-second",
                Payload = new RewardApplyRequest("enc-rewards-1", "victory", secondResolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-reward-3", "enc-rewards-1"));
        Assert.False(second.Ok);
        Assert.Equal("reward_already_applied", second.Refusal!.Code);
        Assert.Null(_kernel.GetRecord(RewardApplicationStore.KindName, $"enc-rewards-1:{otherDigest}"));
    }

    [Fact]
    public async Task Apply_rewards_refusals_write_nothing()
    {
        SeedEncounter(_flow, "enc-rewards-refuse", "seed-enc-rewards-refuse");
        var digest = "sha256:" + new string('a', 64);
        var resolution = new RewardResolution(
            "victory",
            new[] { new RewardGrant("xp", "party", Amount: 10) },
            Array.Empty<RollRecord>(),
            digest,
            Array.Empty<AutoFilledField>());
        var valid = new RewardApplyRequest("enc-rewards-refuse", "victory", resolution);

        var scopeMismatch = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "p-reward-scope",
                Payload = valid,
                Source = OperationSource.GmMachine,
            },
            Ctx("gw-reward-scope", "enc-other"));
        Assert.False(scopeMismatch.Ok);
        Assert.Equal("scope_mismatch", scopeMismatch.Refusal!.Code);

        var outcomeMismatch = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "p-reward-bad",
                Payload = new RewardApplyRequest("enc-rewards-refuse", "defeat", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-reward-bad", "enc-rewards-refuse"));
        Assert.False(outcomeMismatch.Ok);
        Assert.Equal("invalid_payload", outcomeMismatch.Refusal!.Code);

        var missingContext = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "p-reward-noscope",
                Payload = valid,
                Source = OperationSource.GmMachine,
            }, new ActionGatewayContext("gw-reward-noscope", ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1"));
        Assert.False(missingContext.Ok);
        Assert.Equal("scope_mismatch", missingContext.Refusal!.Code);

        // Encounter still active: rewards must apply only after the encounter ends.
        var active = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "p-reward-active",
                Payload = valid,
                Source = OperationSource.GmMachine,
            }, Ctx("gw-reward-active", "enc-rewards-refuse"));
        Assert.False(active.Ok);
        Assert.Equal("encounter_active", active.Refusal!.Code);

        var missing = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "p-reward-missing",
                Payload = new RewardApplyRequest("enc-missing", "victory", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-reward-missing", "enc-missing"));
        Assert.False(missing.Ok);
        Assert.Equal("encounter_not_found", missing.Refusal!.Code);

        Assert.Null(_kernel.GetRecord(RewardApplicationStore.KindName, $"enc-rewards-refuse:{digest}"));
        Assert.Null(_kernel.GetRecord(RewardApplicationStore.KindName, $"enc-missing:{digest}"));
    }
}
