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
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// W10 T10.5e — canonical absolute-attribute sheet CAS through the gateway:
/// allocate_attribute action/tool/HTTP route over RpgStore.AllocateUniqueActorAttribute,
/// revision CAS refusals, party fallback, and projection sheet summary.
/// </summary>
public class CharacterSheetGatewayTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-sheet-gateway-" + Guid.NewGuid().ToString("N"));
    readonly DataTestStore _testStore;
    readonly RpgStore _store;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly WorldForgeContentEngine _forge;
    readonly CharacterGatewayService _characterService;
    readonly ActionGateway _gateway;
    readonly StoryToolGateway _tools;
    readonly CharacterAttributeRules _rules;
    readonly long _playerId;

    static string TuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");

    public CharacterSheetGatewayTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        _playerId = _store.GetCurrentPlayerId();
        _rules = CharacterAttributeRulesLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-attributes.v1.json")));
        CharacterAttributeRulesHub.Configure(_rules);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _forge = WorldForgeContentEngine.Create();
        _characterService = new CharacterGatewayService(_store, _flow, _playerId);
        _gateway = new ActionGateway(_flow, _forge, characterCreation: _characterService, characterSheet: _characterService);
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
        CharacterAttributeRulesHub.ResetForTests();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
        catch (UnauthorizedAccessException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
    }

    ToolExecutionContext Ctx(string requestId) =>
        new(requestId, OperationSource.Tool, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1");

    async Task<string> CreateActorAsync()
    {
        var created = await _tools.ExecuteAsync(
            new StoryToolCall("create_character", new CreateCharacterToolArgs(Name: "Aria", Concept: "ranger")),
            Ctx("sheet-create-1"));
        Assert.IsType<StoryToolCallResult.Proposed>(created);
        return _store.ListUniqueActors(_playerId).Items[0].InstanceId;
    }

    async Task<JsonObject> ProjectionAsync(string requestId)
    {
        var result = await _tools.ExecuteAsync(
            new StoryToolCall("get_character_projection", new GetCharacterProjectionToolArgs()),
            Ctx(requestId));
        return Assert.IsType<JsonObject>(Assert.IsType<StoryToolCallResult.Value>(result).Payload);
    }

    [Fact]
    public async Task Allocate_attribute_updates_canonical_sheet_with_revision_cas_and_projection()
    {
        var actorId = await CreateActorAsync();
        var initial = (JsonObject)(await ProjectionAsync("sheet-proj-1"))["sheet"]!;
        var initialRevision = initial["revision"]!.GetValue<int>();
        var initialUnspent = initial["unspentPoints"]!.GetValue<int>();
        Assert.Equal(_rules.BaseScore, initial["scores"]!["Might"]!.GetValue<int>());
        Assert.Equal(_rules.CreationPoints, initialUnspent);
        var initialHp = initial["hpCurrent"]!.GetValue<int>();

        var allocated = await _tools.ExecuteAsync(
            new StoryToolCall("allocate_attribute", new AllocateAttributeToolArgs(null, "Might", 2, initialRevision)),
            Ctx("sheet-alloc-1"));
        var receipt = Assert.IsType<StoryToolCallResult.Proposed>(allocated).Receipt!;
        Assert.Contains("allocate_attribute", receipt.ReceiptId);
        var stored = _store.GetUniqueActorAttributes(actorId)!;
        Assert.Equal(initialRevision + 1, stored.Revision);
        Assert.Equal(_rules.BaseScore + 2, stored.Score("Might"));
        Assert.Equal(initialUnspent - 2, stored.UnspentPoints);
        Assert.Equal(initialHp, stored.HpCurrent);

        var after = (JsonObject)(await ProjectionAsync("sheet-proj-2"))["sheet"]!;
        Assert.Equal(initialRevision + 1, after["revision"]!.GetValue<int>());
        Assert.Equal(_rules.BaseScore + 2, after["scores"]!["Might"]!.GetValue<int>());
        Assert.Equal(initialUnspent - 2, after["unspentPoints"]!.GetValue<int>());

        // Vigor raises both max and current HP by the canonical formula delta.
        var vigor = await _tools.ExecuteAsync(
            new StoryToolCall("allocate_attribute", new AllocateAttributeToolArgs(actorId, "Vigor", 1, initialRevision + 1)),
            Ctx("sheet-alloc-2"));
        Assert.IsType<StoryToolCallResult.Proposed>(vigor);
        var vigorState = _store.GetUniqueActorAttributes(actorId)!;
        Assert.Equal(initialRevision + 2, vigorState.Revision);
        Assert.Equal(_rules.MaxHp(_rules.BaseScore + 1), vigorState.HpMax);
        Assert.Equal(initialHp + _rules.HpPerVigor, vigorState.HpCurrent);

        // Same expectedRevision again is a stale CAS refusal and mutates nothing.
        var stale = await _tools.ExecuteAsync(
            new StoryToolCall("allocate_attribute", new AllocateAttributeToolArgs(actorId, "Might", 1, initialRevision + 1)),
            Ctx("sheet-alloc-3"));
        var staleRefusal = Assert.IsType<StoryToolCallResult.Refused>(stale).Refusal;
        Assert.Equal("stale_revision", staleRefusal.Code);
        Assert.Equal(_rules.BaseScore + 2, _store.GetUniqueActorAttributes(actorId)!.Score("Might"));
    }

    [Fact]
    public async Task Sheet_refusals_and_absent_port_fail_closed()
    {
        var actorId = await CreateActorAsync();
        var initialRevision = _store.GetUniqueActorAttributes(actorId)!.Revision;

        var unknown = await _tools.ExecuteAsync(
            new StoryToolCall("allocate_attribute", new AllocateAttributeToolArgs(null, "Luck", 1, initialRevision)),
            Ctx("sheet-bad-1"));
        Assert.Equal("unknown_attribute", Assert.IsType<StoryToolCallResult.Refused>(unknown).Refusal.Code);

        var tooMany = await _tools.ExecuteAsync(
            new StoryToolCall("allocate_attribute", new AllocateAttributeToolArgs(null, "Might", 999999, initialRevision)),
            Ctx("sheet-bad-2"));
        Assert.Equal("insufficient_points", Assert.IsType<StoryToolCallResult.Refused>(tooMany).Refusal.Code);

        var badPoints = await _tools.ExecuteAsync(
            new StoryToolCall("allocate_attribute", new AllocateAttributeToolArgs(null, "Might", 0, initialRevision)),
            Ctx("sheet-bad-3"));
        Assert.Equal("invalid_args", Assert.IsType<StoryToolCallResult.Refused>(badPoints).Refusal.Code);

        var missing = await _gateway.ExecuteAsync(
            new ActionProposal<AllocateCharacterAttributeArgs, CharacterSheetView>(ActionName.AllocateCharacterAttribute)
            {
                ProposalId = "p-sheet-missing",
                Payload = new AllocateCharacterAttributeArgs("char-missing", "Might", 1, null),
                Source = OperationSource.Tool,
            }, new ActionGatewayContext("sheet-missing-req", ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1"));
        Assert.Equal("not_found", missing.Refusal!.Code);

        var bare = new ActionGateway(_flow, _forge);
        var direct = await bare.ExecuteAsync(
            new ActionProposal<AllocateCharacterAttributeArgs, CharacterSheetView>(ActionName.AllocateCharacterAttribute)
            {
                ProposalId = "p-sheet-bare",
                Payload = new AllocateCharacterAttributeArgs(actorId, "Might", 1, initialRevision),
                Source = OperationSource.Tool,
            }, new ActionGatewayContext("sheet-bare-req", ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1"));
        Assert.Equal("domain_port_unavailable", direct.Refusal!.Code);

        // Tool args parser recognizes allocate_attribute shape.
        var parsed = Assert.IsType<AllocateAttributeToolArgs>(
            typeof(GatewayEndpoints).GetMethod("ParseArgs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, new object?[]
                {
                    "allocate_attribute",
                    System.Text.Json.JsonDocument.Parse("""{"attributeId":"Might","points":1,"expectedRevision":2}""").RootElement,
                }));
        Assert.Equal("Might", parsed.AttributeId);
        Assert.Equal(1, parsed.Points);
        Assert.Equal(2, parsed.ExpectedRevision);
    }

    [Fact]
    public async Task Explicit_actor_and_chat_scope_fail_closed_and_chat_query_resolves_session()
    {
        var actorId = await CreateActorAsync();
        _flow.ApplyCommands(
            new GameFlowCommand[] { new GameFlowCommand.CreateChatSession("sess-2", "camp-1", new ChatRef("chat-2")) },
            new GameFlowCommitOptions { RequestId = "setup-2" });

        var wrongSession = await _tools.ExecuteAsync(
            new StoryToolCall("allocate_attribute", new AllocateAttributeToolArgs(actorId, "Might", 1, null)),
            new ToolExecutionContext("scope-1", OperationSource.Tool, "chat-2", "sess-2", "camp-1"));
        Assert.Equal("scope_mismatch", Assert.IsType<StoryToolCallResult.Refused>(wrongSession).Refusal.Code);

        var wrongCampaign = await _tools.ExecuteAsync(
            new StoryToolCall("get_character_projection", new GetCharacterProjectionToolArgs(actorId)),
            new ToolExecutionContext("scope-2", OperationSource.Tool, "chat-1", "sess-1", "camp-2"));
        Assert.Equal("scope_mismatch", Assert.IsType<StoryToolCallResult.Refused>(wrongCampaign).Refusal.Code);

        var byChatId = await _tools.ExecuteAsync(
            new StoryToolCall("get_character_projection", new GetCharacterProjectionToolArgs()),
            new ToolExecutionContext("scope-3", OperationSource.Tool, "chat-1", null, "camp-1"));
        Assert.Equal(actorId, Assert.IsType<JsonObject>(Assert.IsType<StoryToolCallResult.Value>(byChatId).Payload)["characterId"]!.GetValue<string>());

        var queryMismatch = await _characterService.ReadCharacterProjectionAsync(
            new CharacterProjectionQuery(null, "chat-other"),
            new OperationContext("scope-4", OperationSource.Tool, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1"));
        Assert.False(queryMismatch.Ok);
        Assert.Equal("scope_mismatch", queryMismatch.Refusal!.Code);

        var actsBefore = _store.ListUniqueActors(_playerId).Items.Count;
        var wrongChatCreate = await _tools.ExecuteAsync(
            new StoryToolCall("create_character", new CreateCharacterToolArgs(Name: "BadChat")),
            new ToolExecutionContext("scope-5a", OperationSource.Tool, "chat-2", "sess-1", "camp-1"));
        Assert.Equal("scope_mismatch", Assert.IsType<StoryToolCallResult.Refused>(wrongChatCreate).Refusal.Code);
        Assert.Equal(actsBefore, _store.ListUniqueActors(_playerId).Items.Count);
        var wrongCampaignCreate = await _tools.ExecuteAsync(
            new StoryToolCall("create_character", new CreateCharacterToolArgs(Name: "BadCamp")),
            new ToolExecutionContext("scope-5b", OperationSource.Tool, "chat-1", "sess-1", "camp-2"));
        Assert.Equal("scope_mismatch", Assert.IsType<StoryToolCallResult.Refused>(wrongCampaignCreate).Refusal.Code);
        Assert.Equal(actsBefore, _store.ListUniqueActors(_playerId).Items.Count);
        var noSession = await _tools.ExecuteAsync(
            new StoryToolCall("create_character", new CreateCharacterToolArgs(Name: "NoSess")),
            new ToolExecutionContext("scope-5", OperationSource.Tool, ChatId: null, ChatSessionId: null, CampaignId: "camp-1"));
        Assert.Equal("chat_session_required", Assert.IsType<StoryToolCallResult.Refused>(noSession).Refusal.Code);
        Assert.Equal(actsBefore, _store.ListUniqueActors(_playerId).Items.Count);

        var byChatCreate = await _tools.ExecuteAsync(
            new StoryToolCall("create_character", new CreateCharacterToolArgs(Name: "ByChat", Concept: "ranger")),
            new ToolExecutionContext("scope-6", OperationSource.Tool, "chat-1", null, "camp-1"));
        Assert.IsType<StoryToolCallResult.Proposed>(byChatCreate);
        Assert.Equal(actsBefore + 1, _store.ListUniqueActors(_playerId).Items.Count);
        var createdActor = _store.ListUniqueActors(_playerId).Items.First(a => a.DisplayName == "ByChat");
        Assert.Contains(createdActor.InstanceId, _flow.GetChatSession("sess-1")!.CharacterIds);
        Assert.Contains(_flow.GetPartyForChat("sess-1")!.Members, m => m.CharacterId == createdActor.InstanceId);
    }
}
