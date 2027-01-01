using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data.Kernel;
using FusionRpg.Server.Gateway;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// W9 T9.3 — adventure-map bridge gateway actions/tools/ports over the canonical
/// GameFlow map FSM: map outcomes + D4 regeneration, scoped refusals, structured
/// world-patch validation/delegation, defeat outcomes, optional observation port.
/// </summary>
public class MapBridgeGatewayTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-map-bridge-" + Guid.NewGuid().ToString("N"));
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly FakeWorldPatchPort _worldPatch = new();
    readonly FakeHeroRespawnPort _heroRespawn = new();
    readonly FakeObservationPort _observation = new();
    readonly MapGatewayService _map;
    readonly ActionGateway _gateway;
    readonly StoryToolGateway _tools;

    sealed class FakeWorldPatchPort : WorldPatchApplyPort
    {
        public int Calls;
        public JsonObject? LastPatch;
        public string? LastDigest;
        public Task<MutationResult<WorldPatchApplyResult>> ApplyWorldPatchAsync(JsonObject normalizedPatch, string digest, OperationContext context)
        {
            Calls++;
            LastPatch = normalizedPatch;
            LastDigest = digest;
            return Task.FromResult(MutationResult<WorldPatchApplyResult>.Committed(
                new WorldPatchApplyResult("patch-1", "map-1", digest, "vcmi:patch:1"),
                new ReceiptRef("rc:world-patch:1", context.RequestId, digest, null)));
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

    sealed class FakeObservationPort : MapObservationPort
    {
        public Task<ReadResult<MapObservationView>> ObserveAsync(MapObservationQuery query, OperationContext context) =>
            Task.FromResult(ReadResult<MapObservationView>.Success(new MapObservationView(
                query.MapInstanceId ?? "map-1", "gk-vcmi",
                new JsonObject { ["tiles"] = 42 },
                "sha256:obs")));
    }

    public MapBridgeGatewayTests()
    {
        Directory.CreateDirectory(_dir);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _map = new MapGatewayService(_flow, _heroRespawn);
        _gateway = new ActionGateway(
            _flow, mapOutcome: _map, worldPatch: _worldPatch, mapDefeat: _map);
        _tools = new StoryToolGateway(_gateway, _flow, mapObservation: _observation);
        _flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
                new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
                new GameFlowCommand.CreateMapInstance("map-1", "camp-1", "mapref:test"),
                new GameFlowCommand.CreateMapInstance("map-2", "camp-1", "mapref:other"),
            },
            new GameFlowCommitOptions { RequestId = "map-setup" });
    }

    public void Dispose()
    {
        _kernel.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static ActionGatewayContext Ctx(string requestId) =>
        new(requestId, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1", MapInstanceId: "map-1");

    static ToolExecutionContext ToolCtx(string requestId) =>
        new(requestId, OperationSource.Tool, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1", MapInstanceId: "map-1");

    async Task<MutationResult<MapOutcomeResult>> Outcome(string requestId, string outcome, string map = "map-1", string campaign = "camp-1", string? saveRef = null)
    {
        return await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcomeRequest, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = $"p-outcome-{requestId}",
                Payload = new MapOutcomeRequest(campaign, map, outcome, "sess-1", saveRef),
                Source = OperationSource.Tool,
            }, Ctx(requestId));
    }

    [Fact]
    public async Task Apply_map_outcome_walks_lifecycle_and_d4_resume_regenerates()
    {
        var preparing = await Outcome("mo-1", "preparing");
        Assert.True(preparing.Ok, preparing.Refusal?.Message);
        Assert.Equal("defined", preparing.Value!.FromState);
        Assert.Equal("preparing", preparing.Value.State);
        Assert.False(preparing.Value.Regenerate);
        Assert.Equal("preparing", MapLifecycleWire(_flow.GetState().MapInstances["map-1"].State));

        var started = await Outcome("mo-2", "started");
        Assert.True(started.Ok, started.Refusal?.Message);
        Assert.Equal("running_vcmi", started.Value!.State);

        var invalid = await Outcome("mo-2b", "preparing");
        Assert.False(invalid.Ok);
        Assert.Equal("invalid_transition", invalid.Refusal!.Code);

        var suspended = await Outcome("mo-3", "suspended", saveRef: "save:1");
        Assert.True(suspended.Ok, suspended.Refusal?.Message);
        Assert.Equal("suspended", suspended.Value!.State);
        Assert.Equal("save:1", _flow.GetState().MapInstances["map-1"].SaveRef);

        var suspendedComplete = await Outcome("mo-3b", "completed");
        Assert.False(suspendedComplete.Ok);
        Assert.Equal("invalid_transition", suspendedComplete.Refusal!.Code);

        // D4: resume from suspended regenerates and drops the stale save ref.
        var resumed = await Outcome("mo-4", "started");
        Assert.True(resumed.Ok, resumed.Refusal?.Message);
        Assert.Equal("suspended", resumed.Value!.FromState);
        Assert.Equal("running_vcmi", resumed.Value.State);
        Assert.True(resumed.Value.Regenerate);
        Assert.Null(_flow.GetState().MapInstances["map-1"].SaveRef);

        var completed = await Outcome("mo-6", "completed");
        Assert.True(completed.Ok, completed.Refusal?.Message);
        Assert.Equal("completed", completed.Value!.State);
        var terminal = await Outcome("mo-7", "started");
        Assert.Equal("invalid_transition", terminal.Refusal!.Code);
    }

    [Fact]
    public async Task Map_outcomes_enforce_scope_and_outcome_validation()
    {
        var wrongCampaign = await Outcome("scope-1", "preparing", campaign: "camp-2");
        Assert.Equal("scope_mismatch", wrongCampaign.Refusal!.Code);

        var wrongMap = await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcomeRequest, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-scope-map",
                Payload = new MapOutcomeRequest("camp-1", "map-2", "preparing", "sess-1"),
                Source = OperationSource.Tool,
            }, Ctx("scope-2"));
        Assert.Equal("scope_mismatch", wrongMap.Refusal!.Code);

        var missing = await _gateway.ExecuteAsync(
            new ActionProposal<MapOutcomeRequest, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-scope-missing",
                Payload = new MapOutcomeRequest("camp-1", "missing", "preparing"),
                Source = OperationSource.Tool,
            }, new ActionGatewayContext("scope-3", ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1"));
        Assert.Equal("map_not_found", missing.Refusal!.Code);

        var badOutcome = await Outcome("scope-4", "dance");
        Assert.Equal("invalid_outcome", badOutcome.Refusal!.Code);

        var noPortGateway = new ActionGateway(_flow);
        var unavailable = await noPortGateway.ExecuteAsync(
            new ActionProposal<MapOutcomeRequest, MapOutcomeResult>(ActionName.ApplyMapOutcome)
            {
                ProposalId = "p-no-port",
                Payload = new MapOutcomeRequest("camp-1", "map-1", "preparing"),
                Source = OperationSource.Tool,
            }, Ctx("scope-5"));
        Assert.Equal("domain_port_unavailable", unavailable.Refusal!.Code);
    }

    [Fact]
    public async Task World_patch_is_validated_by_core_then_delegates_to_bridge_port()
    {
        var ops = JsonNode.Parse("""[{"op":"setTile","x":1,"y":2,"terrain":"grass"},{"op":"setProperty","key":"name","value":"Patched"}]""");
        var applied = await _gateway.ExecuteAsync(
            new ActionProposal<WorldPatchActionRequest, WorldPatchActionView>(ActionName.ProposeWorldPatch)
            {
                ProposalId = "p-patch-1",
                Payload = new WorldPatchActionRequest("camp-1", "map-1", "patch-1", ops, "sha256:base"),
                Source = OperationSource.Tool,
            }, Ctx("patch-req-1"));
        Assert.True(applied.Ok, applied.Refusal?.Message);
        Assert.Equal(1, _worldPatch.Calls);
        Assert.Equal("vcmi:patch:1", applied.Value!.ApplyRef);
        Assert.StartsWith("sha256:", applied.Value.Digest);
        Assert.Equal(_worldPatch.LastDigest, applied.Value.Digest);
        Assert.Equal("grass", _worldPatch.LastPatch!["operations"]![0]!["terrain"]!.GetValue<string>());

        // Invalid patch refuses in core before the bridge port is called.
        var invalid = await _gateway.ExecuteAsync(
            new ActionProposal<WorldPatchActionRequest, WorldPatchActionView>(ActionName.ProposeWorldPatch)
            {
                ProposalId = "p-patch-2",
                Payload = new WorldPatchActionRequest("camp-1", "map-1", "patch-2",
                    JsonNode.Parse("""[{"op":"setTile","x":-1,"y":0,"terrain":"w"}]""")),
                Source = OperationSource.Tool,
            }, Ctx("patch-req-2"));
        Assert.Equal("invalid_coordinate", invalid.Refusal!.Code);
        Assert.Equal(1, _worldPatch.Calls);

        // Valid patch without a bridge port refuses domain_port_unavailable.
        var noPort = new ActionGateway(_flow, mapOutcome: _map, mapDefeat: _map);
        var unavailable = await noPort.ExecuteAsync(
            new ActionProposal<WorldPatchActionRequest, WorldPatchActionView>(ActionName.ProposeWorldPatch)
            {
                ProposalId = "p-patch-3",
                Payload = new WorldPatchActionRequest("camp-1", "map-1", "patch-3", ops),
                Source = OperationSource.Tool,
            }, Ctx("patch-req-3"));
        Assert.Equal("domain_port_unavailable", unavailable.Refusal!.Code);
    }

    [Fact]
    public async Task Defeat_outcomes_suspend_end_session_and_respawn_stay_scoped()
    {
        Assert.True((await Outcome("def-1", "preparing")).Ok);
        Assert.True((await Outcome("def-2", "started")).Ok);

        var suspend = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-suspend",
                Payload = new ProposeDefeatOutcomeRequest("camp-1", "map-1", "defeat-1", DefeatOutcome.SuspendMap),
                Source = OperationSource.Tool,
            }, Ctx("defeat-req-1"));
        Assert.True(suspend.Ok, suspend.Refusal?.Message);
        Assert.Equal("suspend_map", suspend.Value!.Action);
        Assert.Equal("suspended", suspend.Value.MapState);
        Assert.True(suspend.Value.Regenerate);
        Assert.Equal(FsmMapInstanceState.Suspended, _flow.GetState().MapInstances["map-1"].State);

        var respawn = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-respawn",
                Payload = new ProposeDefeatOutcomeRequest("camp-1", "map-1", "defeat-2", DefeatOutcome.RespawnHero),
                Source = OperationSource.Tool,
            }, Ctx("defeat-req-2"));
        Assert.True(respawn.Ok, respawn.Refusal?.Message);
        Assert.Equal("respawn_hero", respawn.Value!.Action);
        Assert.Equal("hero:respawn:1", respawn.Value.ApplyRef);
        Assert.Equal(1, _heroRespawn.Calls);

        var noRespawn = new ActionGateway(_flow, mapOutcome: _map, mapDefeat: new MapGatewayService(_flow));
        var refusedRespawn = await noRespawn.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-respawn-2",
                Payload = new ProposeDefeatOutcomeRequest("camp-1", "map-1", "defeat-2", DefeatOutcome.RespawnHero),
                Source = OperationSource.Tool,
            }, Ctx("defeat-req-3"));
        Assert.Equal("domain_port_unavailable", refusedRespawn.Refusal!.Code);

        var endSession = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-end",
                Payload = new ProposeDefeatOutcomeRequest("camp-1", "map-1", "defeat-3", DefeatOutcome.EndSession, "story-loss"),
                Source = OperationSource.Tool,
            }, Ctx("defeat-req-4"));
        Assert.True(endSession.Ok, endSession.Refusal?.Message);
        Assert.Equal("end_session", endSession.Value!.Action);
        Assert.Equal(FsmChatSessionState.Closed, _flow.GetState().ChatSessions["sess-1"].State);

        var wrongCampaign = await _gateway.ExecuteAsync(
            new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
            {
                ProposalId = "p-defeat-scope",
                Payload = new ProposeDefeatOutcomeRequest("camp-2", "map-1", "defeat-4", DefeatOutcome.SuspendMap),
                Source = OperationSource.Tool,
            }, Ctx("defeat-req-5"));
        Assert.Equal("scope_mismatch", wrongCampaign.Refusal!.Code);
    }

    [Fact]
    public async Task Map_tools_route_through_gateway_and_observation_port()
    {
        var knowledge = await _tools.ExecuteAsync(
            new StoryToolCall("get_map_knowledge", new GetMapKnowledgeToolArgs()), ToolCtx("map-tool-1"));
        var node = Assert.IsType<JsonObject>(Assert.IsType<StoryToolCallResult.Value>(knowledge).Payload);
        Assert.True(node["known"]!.GetValue<bool>());
        Assert.Equal("gk-vcmi", node["provider"]!.GetValue<string>());
        Assert.Equal(42, node["snapshot"]!["tiles"]!.GetValue<int>());

        var noObservation = new StoryToolGateway(_gateway, _flow);
        var unavailable = await noObservation.ExecuteAsync(
            new StoryToolCall("get_map_knowledge", new GetMapKnowledgeToolArgs()), ToolCtx("map-tool-2"));
        Assert.Equal("domain_port_unavailable", Assert.IsType<StoryToolCallResult.Refused>(unavailable).Refusal.Code);

        var outcomeTool = await _tools.ExecuteAsync(
            new StoryToolCall("apply_map_outcome", new ApplyMapOutcomeToolArgs("preparing")), ToolCtx("map-tool-3"));
        Assert.IsType<StoryToolCallResult.Proposed>(outcomeTool);

        var patchTool = await _tools.ExecuteAsync(
            new StoryToolCall("propose_world_patch", new ProposeWorldPatchToolArgs(
                "patch-tool-1", null,
                JsonNode.Parse("""[{"op":"setTile","x":0,"y":0,"terrain":"sand"}]"""))), ToolCtx("map-tool-4"));
        Assert.IsType<StoryToolCallResult.Proposed>(patchTool);

        var defeatTool = await _tools.ExecuteAsync(
            new StoryToolCall("propose_defeat_outcome",
                new ProposeDefeatOutcomeArgs("defeat-tool-1", DefeatOutcome.RespawnHero)), ToolCtx("map-tool-5"));
        Assert.IsType<StoryToolCallResult.Proposed>(defeatTool);

        var badScope = await _tools.ExecuteAsync(
            new StoryToolCall("apply_map_outcome", new ApplyMapOutcomeToolArgs("started")),
            new ToolExecutionContext("map-tool-6", OperationSource.Tool, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1"));
        Assert.Equal("invalid_args", Assert.IsType<StoryToolCallResult.Refused>(badScope).Refusal.Code);

        var parseArgs = typeof(GatewayEndpoints).GetMethod("ParseArgs",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var parsedPatch = Assert.IsType<ProposeWorldPatchToolArgs>(parseArgs.Invoke(null, new object?[]
        {
            "propose_world_patch",
            System.Text.Json.JsonDocument.Parse("""{"patchId":"patch-x","mapInstanceId":"map-1","operations":[{"op":"setTile","x":0,"y":0,"terrain":"grass"}]}""").RootElement,
        }));
        Assert.Equal("patch-x", parsedPatch.PatchId);
        Assert.Equal("map-1", parsedPatch.MapInstanceId);
        var parsedOutcome = Assert.IsType<ApplyMapOutcomeToolArgs>(parseArgs.Invoke(null, new object?[]
        {
            "apply_map_outcome",
            System.Text.Json.JsonDocument.Parse("""{"outcome":"started","saveRef":"save-x"}""").RootElement,
        }));
        Assert.Equal("started", parsedOutcome.Outcome);
        Assert.Equal("save-x", parsedOutcome.SaveRef);
    }

    static string MapLifecycleWire(FsmMapInstanceState state) => state switch
    {
        FsmMapInstanceState.Defined => "defined",
        FsmMapInstanceState.Preparing => "preparing",
        FsmMapInstanceState.RunningVcmi => "running_vcmi",
        FsmMapInstanceState.Suspended => "suspended",
        FsmMapInstanceState.Completed => "completed",
        _ => "abandoned",
    };
}
