using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Content;
using FusionRpg.Core.Workspace;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data;
using FusionRpg.Data.Kernel;
using FusionRpg.Data.Tests;
using FusionRpg.Server.Gateway;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// W10 T10.5c — gateway create_character / get_character_projection end to end:
/// StoryTool resolves a pinned content preset, executes the Action Gateway
/// create_character arm through the canonical RpgStore creation owner, attaches
/// the new actor to the chat session/party, and returns a bounded projection.
/// </summary>
public class CharacterGatewayTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-character-gateway-" + Guid.NewGuid().ToString("N"));
    readonly DataTestStore _testStore;
    readonly RpgStore _store;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly WorldForgeContentEngine _forge;
    readonly CharacterGatewayService _characterService;
    readonly ActionGateway _gateway;
    readonly StoryToolGateway _tools;
    readonly long _playerId;

    static string TuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");

    public CharacterGatewayTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        _playerId = _store.GetCurrentPlayerId();
        var rules = CharacterAttributeRulesLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-attributes.v1.json")));
        CharacterAttributeRulesHub.Configure(rules);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _forge = WorldForgeContentEngine.Create();
        _characterService = new CharacterGatewayService(_store, _flow, _playerId);
        _gateway = new ActionGateway(_flow, _forge, characterCreation: _characterService);
        _tools = new StoryToolGateway(_gateway, _flow, forge: _forge, characterProjection: _characterService);

        _flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
                new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
            },
            new GameFlowCommitOptions { RequestId = "setup" });
    }

    public void Dispose()
    {
        _kernel.Dispose();
        _testStore.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
        catch (UnauthorizedAccessException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
    }

    ToolExecutionContext Ctx(string requestId) =>
        new(requestId, OperationSource.Tool, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1");

    [Fact]
    public async Task Create_character_resolves_preset_creates_attaches_and_projects()
    {
        var result = await _tools.ExecuteAsync(
            new StoryToolCall("create_character", new CreateCharacterToolArgs(Name: "Aria", Concept: "ranger")),
            Ctx("char-req-1"));
        var proposed = Assert.IsType<StoryToolCallResult.Proposed>(result);
        Assert.NotNull(proposed.Receipt);
        Assert.Contains("create_character", proposed.Receipt!.ReceiptId + proposed.Receipt.IntentHash);

        var actors = _store.ListUniqueActors(_playerId).Items;
        Assert.Single(actors);
        var actor = actors[0];
        Assert.Equal("Aria", actor.DisplayName);
        Assert.Equal(1, actor.Level);
        Assert.Contains(actor.InstanceId, _flow.GetChatSession("sess-1")!.CharacterIds);
        var party = _flow.GetPartyForChat("sess-1");
        Assert.NotNull(party);
        Assert.Equal(actor.InstanceId, party!.LeaderCharacterId);
        Assert.Contains(party.Members, m => m.CharacterId == actor.InstanceId);

        var projection = await _tools.ExecuteAsync(
            new StoryToolCall("get_character_projection", new GetCharacterProjectionToolArgs()),
            Ctx("char-proj-1"));
        var value = Assert.IsType<StoryToolCallResult.Value>(projection);
        var node = Assert.IsType<JsonObject>(value.Payload);
        Assert.Equal(actor.InstanceId, node["characterId"]!.GetValue<string>());
        Assert.Equal("Aria", node["displayName"]!.GetValue<string>());
        Assert.Equal(1, node["level"]!.GetValue<int>());
        Assert.True(node["revision"]!.GetValue<int>() >= 1);

        var byId = await _tools.ExecuteAsync(
            new StoryToolCall("get_character_projection", new GetCharacterProjectionToolArgs(actor.InstanceId)),
            Ctx("char-proj-2"));
        Assert.Equal(actor.InstanceId, Assert.IsType<StoryToolCallResult.Value>(byId).Payload!["characterId"]!.GetValue<string>());

        // Same requestId replays creation without a second actor or duplicate attachment.
        var replay = await _tools.ExecuteAsync(
            new StoryToolCall("create_character", new CreateCharacterToolArgs(Name: "Aria", Concept: "ranger")),
            Ctx("char-req-1"));
        Assert.IsType<StoryToolCallResult.Proposed>(replay);
        Assert.Single(_store.ListUniqueActors(_playerId).Items);
        Assert.Single(_flow.GetChatSession("sess-1")!.CharacterIds);
    }

    [Fact]
    public async Task Create_and_projection_refuse_bad_hints_or_missing_character()
    {
        var unknown = await _tools.ExecuteAsync(
            new StoryToolCall("create_character", new CreateCharacterToolArgs(Name: "X", Concept: "barbarian")),
            Ctx("char-bad-1"));
        var refused = Assert.IsType<StoryToolCallResult.Refused>(unknown);
        Assert.Equal("unknown_character_preset", refused.Refusal.Code);
        Assert.Empty(_store.ListUniqueActors(_playerId).Items);

        var missing = await _tools.ExecuteAsync(
            new StoryToolCall("get_character_projection", new GetCharacterProjectionToolArgs("char-missing")),
            Ctx("char-bad-2"));
        Assert.Equal("character_not_found", Assert.IsType<StoryToolCallResult.Refused>(missing).Refusal.Code);

        // Action gateway direct call is refused by name when the character port is absent.
        var bare = new ActionGateway(_flow, _forge);
        var direct = await bare.ExecuteAsync(
            new ActionProposal<CreateCharacterArgs, CreatedCharacterView>(ActionName.CreateCharacter)
            {
                ProposalId = "p-create",
                Payload = new CreateCharacterArgs(new ResolvedCharacterPreset(
                    "Aria", 1, Array.Empty<ContentRef>(), "sha256:abc", Array.Empty<AutoFilledField>())),
                Source = OperationSource.Tool,
            },
            new ActionGatewayContext("gw-bare", ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1"));
        Assert.Equal("domain_port_unavailable", direct.Refusal!.Code);
    }
}
