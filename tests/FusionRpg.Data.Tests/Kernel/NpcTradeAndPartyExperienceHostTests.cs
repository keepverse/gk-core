using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data.Kernel;
using FusionRpg.Data.Tests;
using Xunit;

namespace FusionRpg.Data.Tests.Kernel;

public class NpcTradeAndPartyExperienceHostTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-trade-host-" + Guid.NewGuid().ToString("N"));
    readonly DataTestStore _testStore;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly CharacterCarriedInventoryStore _inventory;
    readonly NpcTradeHostService _trade;
    readonly PartyExperienceStore _experience;

    public NpcTradeAndPartyExperienceHostTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "host.db") });
        _flow = new GameFlowStore(_kernel);
        _inventory = new CharacterCarriedInventoryStore(_kernel);
        _trade = new NpcTradeHostService(_kernel, _inventory, _testStore.Store, _flow);
        _experience = new PartyExperienceStore(_kernel);
    }
    public void Dispose()
    {
        _kernel.Dispose();
        _testStore.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void Npc_trade_commits_player_and_npc_state_atomically_and_replays_idempotently()
    {
        var playerId = _testStore.Store.GetCurrentPlayerId();
        var actor = _testStore.Store.CreateUniqueActor(playerId, "plant", 1);
        _flow.ApplyCommands(new GameFlowCommand[]
        {
            new GameFlowCommand.CreateCampaign("camp-1"),
            new GameFlowCommand.ActivateCampaign("camp-1"),
            new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
            new GameFlowCommand.AttachCharacterToSession("sess-1", actor.InstanceId),
        }, new GameFlowCommitOptions { RequestId = "setup" });
        var add = _inventory.AddItem(actor.InstanceId, "sword", 1, new ContentRef("weapon", "sword", "1", "sha256:s"));
        Assert.True(add.Ok);
        var npcData = new JsonObject
        {
            ["id"] = "npc:bach", ["campaignId"] = "camp-1", ["name"] = "Bach",
            ["coins"] = new JsonObject { ["cp"] = 300, ["sp"] = 0, ["gp"] = 0, ["pp"] = 0 },
            ["inventory"] = new JsonArray(),
            ["baseSlots"] = 10, ["baseWeight"] = 20,
            ["trade"] = new JsonObject
            {
                ["accepts"] = new JsonArray(new JsonObject { ["itemIdPrefix"] = "sword", ["interest"] = 1, ["targetStock"] = 1, ["maxStock"] = 5 }),
                ["buyMargin"] = 0.8, ["sellMarkup"] = 1.5,
            },
        };
        var ctx = new OperationContext("npc-put-1", OperationSource.Tool, CampaignId: "camp-1");
        Assert.True(_trade.PutNpc("camp-1", "npc:bach", npcData, null, ctx).Ok);
        var state = _inventory.ReadStateForTrade(actor.InstanceId);
        var entryId = state["state"]!["inventory"]![0]!["id"]!.GetValue<string>();
        var expectedRev = state["revision"]!.GetValue<long>();
        var request = new JsonObject
        {
            ["kind"] = "sell", ["campaignId"] = "camp-1", ["characterId"] = actor.InstanceId,
            ["npcId"] = "npc:bach", ["requestId"] = "trade-req-1", ["expectedRevision"] = expectedRev,
            ["entryId"] = entryId, ["quantity"] = 1,
        };
        var tradeCtx = new OperationContext("trade-op-1", OperationSource.Tool,
            ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1");
        var result = _trade.ExecuteTrade(request, tradeCtx);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        Assert.Equal("committed", result["status"]!.GetValue<string>());
        var outcome = (JsonObject)result["outcome"]!;
        Assert.Equal("sell", outcome["kind"]!.GetValue<string>());
        var after = _inventory.ReadStateForTrade(actor.InstanceId);
        Assert.Equal(expectedRev + 1, after["revision"]!.GetValue<long>());
        Assert.True(after["state"]!["values"]!["coinGp"]!.GetValue<double>() > 0);
        Assert.Empty(after["state"]!["inventory"]!.AsArray());
        var npc = _trade.ReadNpc("camp-1", "npc:bach")!;
        Assert.True(npc["data"]!["coins"]!["cp"]!.GetValue<double>() < 300);
        Assert.Single(npc["data"]!["inventory"]!.AsArray());
        var replay = _trade.ExecuteTrade(request, tradeCtx);
        Assert.True(replay["ok"]!.GetValue<bool>());
        Assert.Equal("replayed", replay["status"]!.GetValue<string>());
        Assert.Equal(expectedRev + 1, _inventory.ReadStateForTrade(actor.InstanceId)["revision"]!.GetValue<long>());

        var badScope = _trade.ExecuteTrade(request, new OperationContext("trade-bad", OperationSource.Tool, CampaignId: "camp-2"));
        Assert.False(badScope["ok"]!.GetValue<bool>());
        Assert.Equal("scope_mismatch", badScope["refusal"]!["code"]!.GetValue<string>());
    }

    [Fact]
    public void Party_experience_state_persists_with_cas()
    {
        var ctx = new OperationContext("exp-save-1", OperationSource.Tool);
        var state = new JsonObject
        {
            ["sessionId"] = "sess-1", ["chatId"] = "chat-1",
            ["partyCharacterIds"] = new JsonArray("char-1"),
            ["gameNpcs"] = new JsonArray(new JsonObject { ["name"] = "Bach" }),
            ["classTreeOverlay"] = new JsonObject { ["char-1"] = new JsonObject { ["primary"] = "warrior" } },
            ["noncombatants"] = new JsonArray(),
        };
        var saved = _experience.Save(state, null, ctx);
        Assert.True(saved.Ok, saved.Refusal?.Message);
        var loaded = _experience.Read("sess-1")!;
        Assert.Equal(1, loaded["revision"]!.GetValue<long>());
        Assert.Equal("sess-1", loaded["state"]!["sessionId"]!.GetValue<string>());
        var stale = _experience.Save(state, 0, new OperationContext("exp-save-2", OperationSource.Tool));
        Assert.False(stale.Ok);
        Assert.Equal("stale_revision", stale.Refusal!.Code);
        var next = (JsonObject)state.DeepClone();
        next["alternateTemperament"] = new JsonObject { ["temper"] = "calm" };
        var saved2 = _experience.Save(next, 1, new OperationContext("exp-save-3", OperationSource.Tool));
        Assert.True(saved2.Ok, saved2.Refusal?.Message);
        Assert.Equal(2, _experience.Read("sess-1")!["revision"]!.GetValue<long>());
    }
}
