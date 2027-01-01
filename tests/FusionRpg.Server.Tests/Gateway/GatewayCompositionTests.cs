using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Content;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.Workspace;
using FusionRpg.Data;
using FusionRpg.Data.Kernel;
using FusionRpg.Data.Tests;
using FusionRpg.Server.Gateway;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// W10 composition proof: GatewayRegistration consumes the single canonical
/// RpgStore registered by the host instead of creating a second gateway store,
/// and create_character/allocate_attribute reach that canonical store.
/// </summary>
public class GatewayCompositionTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-gateway-composition-" + Guid.NewGuid().ToString("N"));
    readonly DataTestStore _testStore;
    readonly ServiceProvider _provider;

    static string TuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");

    public GatewayCompositionTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        var rules = CharacterAttributeRulesLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-attributes.v1.json")));
        CharacterAttributeRulesHub.Configure(rules);
        var services = new ServiceCollection();
        services.AddSingleton(_testStore.Store);
        services.AddGatewayServices(_dir, inMemory: false);
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _testStore.Dispose();
        CharacterAttributeRulesHub.ResetForTests();
        CharacterPresetHub.ResetForTests();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
        catch (UnauthorizedAccessException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
    }

    [Fact]
    public async Task Gateway_registration_uses_single_canonical_store_and_wires_character_writes()
    {
        // Exactly one RpgStore descriptor and it resolves to the canonical instance registered by the host.
        var descriptors = _provider.GetServices<RpgStore>().ToList();
        Assert.Single(descriptors);
        Assert.Same(_testStore.Store, _provider.GetRequiredService<RpgStore>());

        var flow = _provider.GetRequiredService<GameFlowStore>();
        flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
                new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
            },
            new GameFlowCommitOptions { RequestId = "composition-setup" });

        var tools = _provider.GetRequiredService<StoryToolGateway>();
        var ctx = new ToolExecutionContext("composition-create", OperationSource.Tool, "chat-1", "sess-1", "camp-1");
        var created = await tools.ExecuteAsync(
            new StoryToolCall("create_character", new CreateCharacterToolArgs(Name: "Canon", Concept: "ranger")), ctx);
        Assert.IsType<StoryToolCallResult.Proposed>(created);
        var playerId = _testStore.Store.GetCurrentPlayerId();
        var actor = Assert.Single(_testStore.Store.ListUniqueActors(playerId).Items);
        Assert.Equal("Canon", actor.DisplayName);
        Assert.Contains(actor.InstanceId, flow.GetChatSession("sess-1")!.CharacterIds);

        var allocated = await tools.ExecuteAsync(
            new StoryToolCall("allocate_attribute", new AllocateAttributeToolArgs(null, "Might", 1, null)),
            new ToolExecutionContext("composition-alloc", OperationSource.Tool, "chat-1", "sess-1", "camp-1"));
        Assert.IsType<StoryToolCallResult.Proposed>(allocated);
        var attrs = _testStore.Store.GetUniqueActorAttributes(actor.InstanceId)!;
        Assert.Equal(CharacterAttributeRulesHub.Rules.BaseScore + 1, attrs.Score("Might"));

        // The gateway resolved the same canonical RpgStore used by endpoints.
        Assert.Same(_testStore.Store, _provider.GetRequiredService<RpgStore>());
    }

    [Fact]
    public async Task Gateway_registration_wires_w9_map_actions_and_optional_ports()
    {
        var flow = _provider.GetRequiredService<GameFlowStore>();
        flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
                new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
                new GameFlowCommand.CreateMapInstance("map-1", "camp-1", "mapref:test"),
            },
            new GameFlowCommitOptions { RequestId = "map-composition-setup" });

        var tools = _provider.GetRequiredService<StoryToolGateway>();
        var ctx = new ToolExecutionContext("map-composition-1", OperationSource.Tool, "chat-1", "sess-1", "camp-1", "map-1");

        // W9 lifecycle host is composed and walks the canonical GameFlow command sequence.
        var lifecycle = _provider.GetRequiredService<MapLifecycleService>();
        var entered = await lifecycle.EnterAsync("sess-1", "map-1",
            new OperationContext("map-composition-enter", OperationSource.Tool, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1", MapInstanceId: "map-1"));
        Assert.True(entered.Ok, entered.Refusal?.Message);
        Assert.Equal(FsmMapInstanceState.RunningVcmi, flow.GetState().MapInstances["map-1"].State);
        Assert.Equal(FsmChatSessionState.SuspendedWhileMapActive, flow.GetState().ChatSessions["sess-1"].State);

        // No gk-vcmi bridge registered in this standalone composition: optional ports refuse by name.
        var knowledge = await tools.ExecuteAsync(
            new StoryToolCall("get_map_knowledge", new GetMapKnowledgeToolArgs()), ctx);
        Assert.Equal("domain_port_unavailable", Assert.IsType<StoryToolCallResult.Refused>(knowledge).Refusal.Code);

        var patch = await tools.ExecuteAsync(
            new StoryToolCall("propose_world_patch", new ProposeWorldPatchToolArgs(
                JsonNode.Parse("""[{"op":"set_tile_terrain","tiles":[{"x":0,"y":0,"z":0}],"terrain":"grass"}]"""))), ctx);
        Assert.Equal("domain_port_unavailable", Assert.IsType<StoryToolCallResult.Refused>(patch).Refusal.Code);

        var outcome = await tools.ExecuteAsync(
            new StoryToolCall("propose_defeat_outcome",
                new ProposeDefeatOutcomeArgs("defeat-c1", DefeatOutcome.RespawnHero)), ctx);
        Assert.Equal("domain_port_unavailable", Assert.IsType<StoryToolCallResult.Refused>(outcome).Refusal.Code);
    }
}
