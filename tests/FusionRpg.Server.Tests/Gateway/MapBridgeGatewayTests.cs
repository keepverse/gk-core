using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.MapBridge;
using FusionRpg.Data.Kernel;
using FusionRpg.Server.Gateway;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// W9 T9.3/T9.4 — adventure-map bridge over canonical GameFlow commands and
/// blueprint contracts: lifecycle enter/exit/D4 regeneration, exact MapOutcome
/// action scope, closed blueprint world-patch tool delegation, defeat outcomes
/// and MapKnowledge/observation ports.
/// </summary>
public class MapBridgeGatewayTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-map-bridge-" + Guid.NewGuid().ToString("N"));
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly MapLifecycleService _lifecycle;
    readonly FakeMapOutcomePort _outcomePort = new();
    readonly FakeWorldPatchPort _worldPatch = new();
    readonly FakeHeroRespawnPort _heroRespawn = new();
    readonly FakeMapKnowledgePort _knowledge = new();
    readonly FakeMapObservationPort _observation = new();
    readonly MapGatewayService _mapDefeat;
    readonly ActionGateway _gateway;
    readonly StoryToolGateway _tools;

    sealed class FakeMapOutcomePort : MapOutcomePort
    {
        public int Calls;
        public MapOutcome? Last;
        public Task<MutationResult<MapOutcomeResult>> ApplyOutcomeAsync(MapOutcome outcome, OperationContext context)
        {
            Calls++;
            Last = outcome;
            return Task.FromResult(MutationResult<MapOutcomeResult>.Committed(
                new MapOutcomeResult(outcome.Outcome != "unchanged"),
                new ReceiptRef("rc:map-outcome:1", context.RequestId, outcome.Outcome, null)));
        }
    }

    sealed class FakeWorldPatchPort : WorldPatchApplyPort
    {
        public int Calls;
        public WorldPatchValidatedRequest? Last;
        public Task<MutationResult<WorldPatchApplyResult>> ApplyWorldPatchAsync(WorldPatchValidatedRequest request, OperationContext context)
        {
            Calls++;
            Last = request;
            return Task.FromResult(MutationResult<WorldPatchApplyResult>.Committed(
                new WorldPatchApplyResult("world-receipt-1", 7, new JsonObject { ["applied"] = true }, new[] { "tile.changed" }),
                new ReceiptRef("rc:world-patch:1", context.RequestId, request.IntentHash, null)));
        }
    }

    sealed class FakeHeroRespawnPort : HeroRespawnPort
    {
        public int Calls;
        public Task<MutationResult<string>> RespawnHeroAsync(string campaignId, string? chatSessionId, string? mapInstanceId, string defeatEventId, OperationContext context)
        {
            Calls++;
            return Task.FromResult(MutationResult<string>.Committed("hero:respawn:1",
                new ReceiptRef("rc:respawn:1", context.RequestId, defeatEventId, null)));
        }
    }

    sealed class FakeMapKnowledgePort : MapKnowledgePort
    {
        public MapKnowledgeQuery? LastQuery;
        public Task<ReadResult<MapKnowledgeView>> ReadMapKnowledgeAsync(MapKnowledgeQuery query)
        {
            LastQuery = query;
            var view = new MapKnowledgeView(
                "mapref:test",
                new[]
                {
                    new EncounterZoneView("zone-1",
                        new ContentRef("encounterZone", "zone:1", "1", "sha256:z"),
                        new ContentRef("biome", "biome:grass", "1"),
                        new LevelRange(1, 3), DangerTier.Low, new[] { "starter" }),
                },
                new[] { new AutoFilledField("zones", AutoFillStrategy.RulesDefault, null, "sha256:auto") },
                "map-1", new ContentRef("mapProfile", "profile:1", "1"),
                "sha256:content");
            return Task.FromResult(ReadResult<MapKnowledgeView>.Success(view));
        }
    }

    sealed class FakeMapObservationPort : MapObservationPort
    {
        public MapObservationQuery? LastQuery;
        public Task<ReadResult<MapObservation>> ObserveAsync(MapObservationQuery query)
        {
            LastQuery = query;
            return Task.FromResult(ReadResult<MapObservation>.Success(new MapObservation(
                1, "mapref:test", "vcmi", query.MapInstanceId ?? "map-1",
                new MapHeroObservation("hero-1", new GridPosition(1, 2, 0)),
                new MapObjectObservation("vcmi:object:7", "monster", new GridPosition(3, 4, 0), "monster:goblin", 2),
                new MapTerrainObservation("grass", new[] { "road" }))));
        }
    }

    public MapBridgeGatewayTests()
    {
        Directory.CreateDirectory(_dir);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _lifecycle = new MapLifecycleService(_flow);
        _mapDefeat = new MapGatewayService(_lifecycle, _heroRespawn);
        _gateway = new ActionGateway(
            _flow, mapOutcome: _outcomePort, worldPatch: _worldPatch, mapDefeat: _mapDefeat);
        _tools = new StoryToolGateway(_gateway, _flow, mapKnowledge: _knowledge);
        _flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
                new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
                new GameFlowCommand.CreateChatSession("sess-2", "camp-1", new ChatRef("chat-2")),
                new GameFlowCommand.CreateMapInstance("map-1", "camp-1", "mapref:test"),
                new GameFlowCommand.CreateMapInstance("map-2", "camp-1", "mapref:second"),
            },
            new GameFlowCommitOptions { RequestId = "map-setup" });
    }

    public void Dispose()
    {
        _kernel.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
        catch (UnauthorizedAccessException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
    }

    static OperationContext OpCtx(string requestId, string? campaign = "camp-1", string? chatSession = "sess-1",
        string? chatId = "chat-1", string? map = "map-1", string? encounter = null) =>
        new(requestId, OperationSource.Tool, ChatId: chatId, ChatSessionId: chatSession, CampaignId: campaign,
            MapInstanceId: map, EncounterId: encounter);

    static ToolExecutionContext ToolCtx(string requestId, string? campaign = "camp-1",
        string? chatSession = "sess-1", string? chatId = "chat-1", string? map = "map-1") =>
        new(requestId, OperationSource.Tool, chatId, chatSession, campaign, map);

    static ActionGatewayContext GwCtx(string requestId, string? campaign = "camp-1",
        string? chatSession = "sess-1", string? chatId = "chat-1", string? map = "map-1", string? encounter = null) =>
        new(requestId, chatId, chatSession, campaign, map, encounter);

    [Fact]
    public async Task Map_lifecycle_enter_exit_and_d4_regeneration_use_canonical_gameflow_commands()
    {
        var entered = await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("life-enter-1"));
        Assert.True(entered.Ok, entered.Refusal?.Message);
        Assert.Equal("running_vcmi", entered.Value!.State);
        Assert.False(entered.Value.Regenerate);
        var state = _flow.GetState();
        Assert.Equal(FsmMapInstanceState.RunningVcmi, state.MapInstances["map-1"].State);
        Assert.Equal(FsmChatSessionState.SuspendedWhileMapActive, state.ChatSessions["sess-1"].State);
        Assert.Equal("map-1", state.ChatSessions["sess-1"].ActiveMapInstanceId);
        Assert.IsType<AuthorityHolder.MapInstance>(state.Authorities["sess-1"].Holder);
        Assert.False(_lifecycle.IsTickable("map-1"));

        // Stale running map without lease (canonical suspended-while-map-active still set):
        // lifecycle must suspend/return-to-story/re-enter and regenerate successfully.
        var staleReenter = await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("life-stale-enter"));
        Assert.True(staleReenter.Ok, staleReenter.Refusal?.Message);
        Assert.True(staleReenter.Value!.Regenerate);
        Assert.Equal(FsmMapInstanceState.RunningVcmi, _flow.GetState().MapInstances["map-1"].State);
        Assert.Equal(FsmChatSessionState.SuspendedWhileMapActive, _flow.GetState().ChatSessions["sess-1"].State);
        Assert.IsType<AuthorityHolder.MapInstance>(_flow.GetState().Authorities["sess-1"].Holder);

        // Live lease while running + active suspended session -> ticking allowed.
        var lease = _flow.ApplyCommand(
            new GameFlowCommand.RecordMapRuntimeLease("map-1", "sess-1", "2026-01-01T00:00:00Z"),
            new GameFlowCommitOptions { RequestId = "lease-1" });
        Assert.IsType<GameFlowCommitResult.Committed>(lease);
        Assert.True(_lifecycle.IsTickable("map-1"));

        // Same request id replay returns the original stored GameFlow receipt without repeating commands.
        var replay = await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("life-enter-1"));
        Assert.True(replay.Ok, replay.Refusal?.Message);
        Assert.Equal(MutationStatus.Replayed, replay.Status);
        Assert.Equal(entered.Receipt!.ReceiptId, replay.Receipt!.ReceiptId);
        Assert.Equal(FsmMapInstanceState.RunningVcmi, _flow.GetState().MapInstances["map-1"].State);

        var exited = await _lifecycle.ExitAsync("sess-1", "map-1", "suspended", "save:1", OpCtx("life-exit-1"));
        Assert.True(exited.Ok, exited.Refusal?.Message);
        state = _flow.GetState();
        Assert.Equal(FsmMapInstanceState.Suspended, state.MapInstances["map-1"].State);
        Assert.Equal("save:1", state.MapInstances["map-1"].SaveRef);
        Assert.Null(state.MapInstances["map-1"].Runtime);
        Assert.Equal(FsmChatSessionState.InStory, state.ChatSessions["sess-1"].State);
        Assert.Null(state.ChatSessions["sess-1"].ActiveMapInstanceId);
        Assert.IsType<AuthorityHolder.Marinara>(state.Authorities["sess-1"].Holder);
        Assert.False(_lifecycle.IsTickable("map-1"));

        var exitReplay = await _lifecycle.ExitAsync("sess-1", "map-1", "suspended", "save:1", OpCtx("life-exit-1"));
        Assert.True(exitReplay.Ok, exitReplay.Refusal?.Message);
        Assert.Equal(MutationStatus.Replayed, exitReplay.Status);
        Assert.Equal(exited.Receipt!.ReceiptId, exitReplay.Receipt!.ReceiptId);
        Assert.Equal(FsmMapInstanceState.Suspended, _flow.GetState().MapInstances["map-1"].State);

        // D4: re-entry from suspended regenerates through canonical handoff/start and clears stale SaveRef.
        var reentered = await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("life-enter-2"));
        Assert.True(reentered.Ok, reentered.Refusal?.Message);
        Assert.True(reentered.Value!.Regenerate);
        Assert.Equal("running_vcmi", reentered.Value.State);
        state = _flow.GetState();
        Assert.Equal(FsmMapInstanceState.RunningVcmi, state.MapInstances["map-1"].State);
        Assert.Null(state.MapInstances["map-1"].SaveRef);
        Assert.Equal(FsmChatSessionState.SuspendedWhileMapActive, state.ChatSessions["sess-1"].State);
        Assert.IsType<AuthorityHolder.MapInstance>(state.Authorities["sess-1"].Holder);

        // Canonical SuspendMap leaves session SuspendedWhileMapActive; re-entry still
        // leaves via ReturnToStory/RequestMapHandoff/StartMapRuntime and regenerates.
        var canonicalSuspend = _flow.ApplyCommand(
            new GameFlowCommand.SuspendMap("map-1"),
            new GameFlowCommitOptions { RequestId = "canonical-suspend" });
        Assert.IsType<GameFlowCommitResult.Committed>(canonicalSuspend);
        Assert.Equal(FsmChatSessionState.SuspendedWhileMapActive, _flow.GetState().ChatSessions["sess-1"].State);
        var reenteredFromSuspendedState = await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("life-enter-suspended"));
        Assert.True(reenteredFromSuspendedState.Ok, reenteredFromSuspendedState.Refusal?.Message);
        Assert.True(reenteredFromSuspendedState.Value!.Regenerate);
        Assert.Equal(FsmMapInstanceState.RunningVcmi, _flow.GetState().MapInstances["map-1"].State);

        var completed = await _lifecycle.ExitAsync("sess-1", "map-1", "completed", null, OpCtx("life-exit-2"));
        Assert.True(completed.Ok, completed.Refusal?.Message);
        state = _flow.GetState();
        Assert.Equal(FsmMapInstanceState.Completed, state.MapInstances["map-1"].State);
        Assert.Equal(FsmChatSessionState.InStory, state.ChatSessions["sess-1"].State);
        Assert.IsType<AuthorityHolder.Marinara>(state.Authorities["sess-1"].Holder);
        var terminal = await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("life-enter-3"));
        Assert.Equal("map_terminal", terminal.Refusal!.Code);

        // Scope/idempotency safety: wrong campaign and missing context refuse.
        var wrongCampaign = await _lifecycle.EnterAsync("sess-1", "map-2", OpCtx("life-wrong", campaign: "camp-2"));
        Assert.Equal("scope_mismatch", wrongCampaign.Refusal!.Code);
    }

    [Fact]
    public async Task End_session_orders_canonical_commands_for_active_and_handoff_sessions()
    {
        Assert.True((await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("end-enter-1"))).Ok);
        var ended = await _lifecycle.EndSessionAsync("sess-1", "map-1", OpCtx("end-1"));
        Assert.True(ended.Ok, ended.Refusal?.Message);
        var state = _flow.GetState();
        Assert.Equal(FsmChatSessionState.Closed, state.ChatSessions["sess-1"].State);
        Assert.Equal(FsmMapInstanceState.Suspended, state.MapInstances["map-1"].State);
        Assert.IsType<AuthorityHolder.None>(state.Authorities["sess-1"].Holder);

        var endReplay = await _lifecycle.EndSessionAsync("sess-1", "map-1", OpCtx("end-1"));
        Assert.True(endReplay.Ok, endReplay.Refusal?.Message);
        Assert.Equal(MutationStatus.Replayed, endReplay.Status);
        Assert.Equal(ended.Receipt!.ReceiptId, endReplay.Receipt!.ReceiptId);
        Assert.Equal(FsmChatSessionState.Closed, _flow.GetState().ChatSessions["sess-1"].State);

        // Pending handoff on sess-2: cancel handoff abandons preparing map, then closes session.
        var handoff = _flow.ApplyCommand(
            new GameFlowCommand.RequestMapHandoff("sess-2", "map-2"),
            new GameFlowCommitOptions { RequestId = "handoff-2" });
        Assert.IsType<GameFlowCommitResult.Committed>(handoff);
        Assert.Equal(FsmMapInstanceState.Preparing, _flow.GetState().MapInstances["map-2"].State);
        var ended2 = await _lifecycle.EndSessionAsync("sess-2", "map-2",
            OpCtx("end-2", chatSession: "sess-2", chatId: "chat-2", map: "map-2"));
        Assert.True(ended2.Ok, ended2.Refusal?.Message);
        state = _flow.GetState();
        Assert.Equal(FsmChatSessionState.Closed, state.ChatSessions["sess-2"].State);
        Assert.Equal(FsmMapInstanceState.Abandoned, state.MapInstances["map-2"].State);
        Assert.IsType<AuthorityHolder.None>(state.Authorities["sess-2"].Holder);
    }

    [Fact]
    public async Task Apply_map_outcome_uses_blueprint_map_outcome_contract_and_fail_closed_scope()
    {
        var outcome = new MapOutcome("map-1", "cleared", "vcmi:object:7", "zone-1", "enc-1");
        var applied = await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcome, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-map-outcome-1",
                Payload = outcome,
                Source = OperationSource.Tool,
            }, GwCtx("mo-1", map: "map-1", encounter: "enc-1"));
        Assert.True(applied.Ok, applied.Refusal?.Message);
        Assert.True(applied.Value!.Applied);
        Assert.Equal(1, _outcomePort.Calls);
        Assert.Same(outcome, _outcomePort.Last);

        var unchanged = await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcome, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-map-outcome-2",
                Payload = new MapOutcome("map-1", "unchanged"),
                Source = OperationSource.Tool,
            }, GwCtx("mo-2", map: "map-1"));
        Assert.True(unchanged.Ok);
        Assert.False(unchanged.Value!.Applied);

        var missingCampaign = await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcome, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-map-outcome-3", Payload = outcome, Source = OperationSource.Tool,
            }, GwCtx("mo-3", campaign: null, encounter: "enc-1"));
        Assert.Equal("scope_mismatch", missingCampaign.Refusal!.Code);

        var missingMap = await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcome, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-map-outcome-4", Payload = outcome, Source = OperationSource.Tool,
            }, GwCtx("mo-4", map: null, encounter: "enc-1"));
        Assert.Equal("scope_mismatch", missingMap.Refusal!.Code);

        var missingEncounter = await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcome, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-map-outcome-5", Payload = outcome, Source = OperationSource.Tool,
            }, GwCtx("mo-5", map: "map-1", encounter: null));
        Assert.Equal("scope_mismatch", missingEncounter.Refusal!.Code);

        var badOutcome = await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcome, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-map-outcome-6",
                Payload = new MapOutcome("map-1", "dance"), Source = OperationSource.Tool,
            }, GwCtx("mo-6", map: "map-1"));
        Assert.Equal("invalid_payload", badOutcome.Refusal!.Code);

        var noPort = new ActionGateway(_flow);
        var absent = await noPort.ExecuteAsync(
            new ActionProposal<MapOutcome, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-map-outcome-7", Payload = new MapOutcome("map-1", "cleared"), Source = OperationSource.Tool,
            }, GwCtx("mo-7", map: "map-1"));
        Assert.Equal("domain_port_unavailable", absent.Refusal!.Code);
    }

    [Fact]
    public async Task World_patch_tool_validates_blueprint_ops_and_delegates_canonical_request()
    {
        var ops = JsonNode.Parse("""[{"op":"set_tile_terrain","tiles":[{"x":1,"y":2,"z":0}],"terrain":"grass"}]""");
        var notReady = await _tools.ExecuteAsync(
            new StoryToolCall("propose_world_patch", new ProposeWorldPatchToolArgs(ops)), ToolCtx("patch-tool-0"));
        Assert.Equal("map_not_ready", Assert.IsType<StoryToolCallResult.Refused>(notReady).Refusal.Code);
        Assert.Equal(0, _worldPatch.Calls);
        Assert.True((await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("patch-enter"))).Ok);

        var proposed = await _tools.ExecuteAsync(
            new StoryToolCall("propose_world_patch", new ProposeWorldPatchToolArgs(ops)), ToolCtx("patch-tool-1"));
        Assert.IsType<StoryToolCallResult.Proposed>(proposed);
        Assert.Equal(1, _worldPatch.Calls);
        var request = _worldPatch.Last!;
        Assert.Equal("apply_world_patch", request.Action);
        Assert.Equal("world_sim", request.Source);
        Assert.Equal("chat-1", request.ChatId);
        Assert.Equal("map-1", request.MapInstanceId);
        Assert.Single(request.Ops);
        Assert.Equal("set_tile_terrain", request.Ops[0]["op"]!.GetValue<string>());
        Assert.StartsWith("sha256:", request.IntentHash);

        // Unknown/not-authoring/unsupported fields refuse in core before the bridge port runs.
        var notAuthoring = await _tools.ExecuteAsync(
            new StoryToolCall("propose_world_patch", new ProposeWorldPatchToolArgs(
                JsonNode.Parse("""[{"op":"grant_resources","player":0,"resources":{"gold":1}}]"""))), ToolCtx("patch-tool-2"));
        Assert.Equal("unsupported_operation", Assert.IsType<StoryToolCallResult.Refused>(notAuthoring).Refusal.Code);
        var extraField = await _tools.ExecuteAsync(
            new StoryToolCall("propose_world_patch", new ProposeWorldPatchToolArgs(
                JsonNode.Parse("""[{"op":"set_tile_terrain","tiles":[{"x":1,"y":2,"z":0}],"terrain":"grass","extra":1}]"""))), ToolCtx("patch-tool-3"));
        Assert.Equal("invalid_field", Assert.IsType<StoryToolCallResult.Refused>(extraField).Refusal.Code);
        Assert.Equal(1, _worldPatch.Calls);

        var missingScope = await _tools.ExecuteAsync(
            new StoryToolCall("propose_world_patch", new ProposeWorldPatchToolArgs(ops)),
            ToolCtx("patch-tool-4", map: null));
        Assert.Equal("scope_mismatch", Assert.IsType<StoryToolCallResult.Refused>(missingScope).Refusal.Code);

        var noPort = new ActionGateway(_flow, mapOutcome: _outcomePort, mapDefeat: _mapDefeat);
        var absent = await noPort.ExecuteAsync(
            new ActionProposal<WorldPatchActionRequest, WorldPatchApplyResult>(ActionName.ProposeWorldPatch)
            {
                ProposalId = "p-patch-absent", Payload = new WorldPatchActionRequest(ops), Source = OperationSource.Tool,
            }, GwCtx("patch-absent"));
        Assert.Equal("domain_port_unavailable", absent.Refusal!.Code);
    }

    [Fact]
    public async Task Defeat_outcomes_use_canonical_lifecycle_and_respawn_port_is_optional()
    {
        Assert.True((await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("def-enter-1"))).Ok);

        var suspend = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-suspend",
                Payload = new ProposeDefeatOutcomeRequest("defeat-1", DefeatOutcome.SuspendMap),
                Source = OperationSource.Tool,
            }, GwCtx("def-suspend-1"));
        Assert.True(suspend.Ok, suspend.Refusal?.Message);
        Assert.Equal("suspend_map", suspend.Value!.Action);
        Assert.Equal("suspended", suspend.Value.MapState);
        Assert.True(suspend.Value.Regenerate);
        var state = _flow.GetState();
        Assert.Equal(FsmMapInstanceState.Suspended, state.MapInstances["map-1"].State);
        Assert.Equal(FsmChatSessionState.InStory, state.ChatSessions["sess-1"].State);
        Assert.IsType<AuthorityHolder.Marinara>(state.Authorities["sess-1"].Holder);

        var suspendReplay = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-suspend-replay",
                Payload = new ProposeDefeatOutcomeRequest("defeat-1", DefeatOutcome.SuspendMap),
                Source = OperationSource.Tool,
            }, GwCtx("def-suspend-1"));
        Assert.True(suspendReplay.Ok, suspendReplay.Refusal?.Message);
        Assert.Equal(MutationStatus.Replayed, suspendReplay.Status);
        Assert.Equal(suspend.Receipt!.ReceiptId, suspendReplay.Receipt!.ReceiptId);

        var respawn = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-respawn",
                Payload = new ProposeDefeatOutcomeRequest("defeat-2", DefeatOutcome.RespawnHero),
                Source = OperationSource.Tool,
            }, GwCtx("def-respawn-1"));
        Assert.True(respawn.Ok, respawn.Refusal?.Message);
        Assert.Equal("respawn_hero", respawn.Value!.Action);
        Assert.Equal("hero:respawn:1", respawn.Value.ApplyRef);
        Assert.Equal("suspended", respawn.Value.MapState);
        Assert.Equal(1, _heroRespawn.Calls);

        var noRespawn = new ActionGateway(_flow, mapOutcome: _outcomePort, mapDefeat: new MapGatewayService(_lifecycle));
        var missingPort = await noRespawn.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-respawn-2",
                Payload = new ProposeDefeatOutcomeRequest("defeat-2", DefeatOutcome.RespawnHero),
                Source = OperationSource.Tool,
            }, GwCtx("def-respawn-2"));
        Assert.Equal("domain_port_unavailable", missingPort.Refusal!.Code);

        // Re-enter from suspended (D4 regeneration), then end session from active map.
        Assert.True((await _lifecycle.EnterAsync("sess-1", "map-1", OpCtx("def-enter-2"))).Ok);
        var endSession = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-end",
                Payload = new ProposeDefeatOutcomeRequest("defeat-3", DefeatOutcome.EndSession, "story-loss"),
                Source = OperationSource.Tool,
            }, GwCtx("def-end-1"));
        Assert.True(endSession.Ok, endSession.Refusal?.Message);
        Assert.Equal("end_session", endSession.Value!.Action);
        state = _flow.GetState();
        Assert.Equal(FsmChatSessionState.Closed, state.ChatSessions["sess-1"].State);
        Assert.Equal(FsmMapInstanceState.Suspended, state.MapInstances["map-1"].State);
        Assert.IsType<AuthorityHolder.None>(state.Authorities["sess-1"].Holder);

        var endReplay = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-end-replay",
                Payload = new ProposeDefeatOutcomeRequest("defeat-3", DefeatOutcome.EndSession, "story-loss"),
                Source = OperationSource.Tool,
            }, GwCtx("def-end-1"));
        Assert.True(endReplay.Ok, endReplay.Refusal?.Message);
        Assert.Equal(MutationStatus.Replayed, endReplay.Status);
        Assert.Equal(endSession.Receipt!.ReceiptId, endReplay.Receipt!.ReceiptId);
        Assert.Equal(FsmChatSessionState.Closed, _flow.GetState().ChatSessions["sess-1"].State);

        var missingCampaign = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-scope",
                Payload = new ProposeDefeatOutcomeRequest("defeat-4", DefeatOutcome.SuspendMap),
                Source = OperationSource.Tool,
            }, GwCtx("def-scope-1", campaign: null));
        Assert.Equal("scope_mismatch", missingCampaign.Refusal!.Code);
    }

    [Fact]
    public async Task Map_knowledge_tool_and_observation_port_use_blueprint_contracts()
    {
        var knowledge = await _tools.ExecuteAsync(
            new StoryToolCall("get_map_knowledge", new GetMapKnowledgeToolArgs()), ToolCtx("knowledge-1"));
        var node = Assert.IsType<JsonObject>(Assert.IsType<StoryToolCallResult.Value>(knowledge).Payload);
        Assert.Equal("map-1", node["mapInstanceId"]!.GetValue<string>());
        Assert.Equal("mapref:test", node["mapRef"]!.GetValue<string>());
        Assert.Equal("profile:1", node["profileRef"]!["id"]!.GetValue<string>());
        Assert.Equal("sha256:content", node["contentDigest"]!.GetValue<string>());
        Assert.Single(node["zones"]!.AsArray());
        Assert.Equal("zone-1", node["zones"]![0]!["zoneId"]!.GetValue<string>());
        Assert.Equal("low", node["zones"]![0]!["dangerTier"]!.GetValue<string>());
        Assert.Equal(1, node["zones"]![0]!["levelRange"]!["min"]!.GetValue<int>());
        Assert.Single(node["autoFilled"]!.AsArray());
        Assert.Equal("chat", _knowledge.LastQuery!.By);
        Assert.Equal("chat-1", _knowledge.LastQuery.ChatId);

        var noKnowledge = new StoryToolGateway(_gateway, _flow);
        var unavailable = await noKnowledge.ExecuteAsync(
            new StoryToolCall("get_map_knowledge", new GetMapKnowledgeToolArgs()), ToolCtx("knowledge-2"));
        Assert.Equal("domain_port_unavailable", Assert.IsType<StoryToolCallResult.Refused>(unavailable).Refusal.Code);

        // Explicit expectedRevision null is present under blueprint check and refused.
        var nullRev = WorldPatchCore.ValidateProposal(JsonNode.Parse("""{"requestId":"r","action":"apply_world_patch","source":"world_sim","expectedRevision":null,"payload":{"chatId":"c","ops":[{"op":"remove_object","objectKey":"k"}]}}"""), false);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"ok":false,"status":"refused","refusal":{"code":"invalid_field","message":"expectedRevision must be a non-negative integer","details":{"field":"expectedRevision"}},"receipt":null}"""), nullRev), nullRev.ToJsonString());

        // Blueprint ProposeDefeatOutcomeArgs JSON snake_case strings deserialize for tool/HTTP wire.
        var parseArgs = typeof(GatewayEndpoints).GetMethod("ParseArgs",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var parsedDefeat = Assert.IsType<ProposeDefeatOutcomeArgs>(parseArgs.Invoke(null, new object?[]
        {
            "propose_defeat_outcome",
            System.Text.Json.JsonDocument.Parse("""{"defeatEventId":"defeat-json","outcome":"suspend_map","reason":"bad luck"}""").RootElement,
        }));
        Assert.Equal(DefeatOutcome.SuspendMap, parsedDefeat.Outcome);
        Assert.Equal("defeat-json", parsedDefeat.DefeatEventId);
        var defeatRequest = System.Text.Json.JsonSerializer.Deserialize<ProposeDefeatOutcomeRequest>(
            """{"defeatEventId":"defeat-json","outcome":"respawn_hero"}""",
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Equal(DefeatOutcome.RespawnHero, defeatRequest.Outcome);
        Assert.Contains("respawn_hero", System.Text.Json.JsonSerializer.Serialize(defeatRequest));

        // Blueprint MapObservationPort contract shape (W12 map-adapters implements it over VCMI).
        var observed = await _observation.ObserveAsync(MapObservationQuery.ForChat("chat-1", "vcmi:object:7"));
        Assert.True(observed.Ok);
        Assert.Equal("vcmi", observed.Value!.Source);
        Assert.Equal("mapref:test", observed.Value.MapRef);
        Assert.Equal("vcmi:object:7", observed.Value.SourceObject!.ObjectRef);
        Assert.Equal(2, observed.Value.SourceObject.Count);
        Assert.Equal("hero-1", observed.Value.Hero!.HeroId);
    }
}
