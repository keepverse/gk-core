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
    readonly ProgressionHostService _progression;

    public NpcTradeAndPartyExperienceHostTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "host.db") });
        _flow = new GameFlowStore(_kernel);
        _inventory = new CharacterCarriedInventoryStore(_kernel);
        _trade = new NpcTradeHostService(_kernel, _inventory, _testStore.Store, _flow);
        _experience = new PartyExperienceStore(_kernel, _flow);
        _progression = new ProgressionHostService(_kernel, _flow);
    }
    public void Dispose()
    {
        _kernel.Dispose();
        _testStore.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    static OperationContext Ctx(string requestId, string sessionId = "sess-1", string campaignId = "camp-1") =>
        new(requestId, OperationSource.Tool, ChatId: "chat-1", ChatSessionId: sessionId, CampaignId: campaignId);

    string SetupSession(string actorName = "Trade Hero")
    {
        var actor = _testStore.Store.CreateUniqueActor(_testStore.Store.GetCurrentPlayerId(), "plant", 1);
        _flow.ApplyCommands(new GameFlowCommand[]
        {
            new GameFlowCommand.CreateCampaign("camp-1"),
            new GameFlowCommand.ActivateCampaign("camp-1"),
            new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
            new GameFlowCommand.AttachCharacterToSession("sess-1", actor.InstanceId),
        }, new GameFlowCommitOptions { RequestId = "setup" });
        _ = actorName;
        return actor.InstanceId;
    }

    [Fact]
    public void Npc_trade_commits_player_and_npc_state_atomically_and_replays_idempotently()
    {
        var actorId = SetupSession();
        var add = _inventory.AddItem(actorId, "sword", 1, new ContentRef("weapon", "sword", "1", "sha256:s"));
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
        Assert.True(_trade.PutNpc("camp-1", "npc:bach", npcData, null, Ctx("npc-put-1")).Ok);
        var state = _inventory.ReadStateForTrade(actorId);
        var entryId = state["state"]!["inventory"]![0]!["id"]!.GetValue<string>();
        var expectedRev = state["revision"]!.GetValue<long>();
        var request = new JsonObject
        {
            ["kind"] = "sell", ["campaignId"] = "camp-1", ["characterId"] = actorId,
            ["npcId"] = "npc:bach", ["requestId"] = "trade-req-1", ["expectedRevision"] = expectedRev,
            ["entryId"] = entryId, ["quantity"] = 1,
        };
        var tradeCtx = Ctx("trade-op-1");
        var result = _trade.ExecuteTrade(request, tradeCtx);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        Assert.Equal("committed", result["status"]!.GetValue<string>());
        var outcome = (JsonObject)result["outcome"]!;
        Assert.Equal("sell", outcome["kind"]!.GetValue<string>());
        var after = _inventory.ReadStateForTrade(actorId);
        Assert.Equal(expectedRev + 1, after["revision"]!.GetValue<long>());
        Assert.True(after["state"]!["values"]!["coinGp"]!.GetValue<double>() > 0);
        Assert.Empty(after["state"]!["inventory"]!.AsArray());
        var npcRead = _trade.ReadNpc("camp-1", "npc:bach", tradeCtx);
        Assert.True(npcRead.Ok, npcRead.Refusal?.Message);
        var npc = npcRead.Value!;
        Assert.True(npc["data"]!["coins"]!["cp"]!.GetValue<double>() < 300);
        Assert.Single(npc["data"]!["inventory"]!.AsArray());
        var replay = _trade.ExecuteTrade(request, tradeCtx);
        Assert.True(replay["ok"]!.GetValue<bool>());
        Assert.Equal("replayed", replay["status"]!.GetValue<string>());
        Assert.Equal(expectedRev + 1, _inventory.ReadStateForTrade(actorId)["revision"]!.GetValue<long>());

        // Request id reuse with a different payload conflicts instead of replaying.
        var changed = (JsonObject)request.DeepClone();
        changed["quantity"] = 2;
        var conflict = _trade.ExecuteTrade(changed, Ctx("trade-op-2"));
        Assert.False(conflict["ok"]!.GetValue<bool>());
        Assert.Equal("idempotency_conflict", conflict["refusal"]!["code"]!.GetValue<string>());

        // Missing chat session header fails closed even with matching campaign; outsider actor fails membership.
        var badScope = _trade.ExecuteTrade(request, new OperationContext("trade-bad", OperationSource.Tool, CampaignId: "camp-2"));
        Assert.False(badScope["ok"]!.GetValue<bool>());
        Assert.Equal("scope_mismatch", badScope["refusal"]!["code"]!.GetValue<string>());
        var missingSession = _trade.ExecuteTrade(request, new OperationContext("trade-no-session", OperationSource.Tool, CampaignId: "camp-1"));
        Assert.False(missingSession["ok"]!.GetValue<bool>());
        Assert.Equal("scope_mismatch", missingSession["refusal"]!["code"]!.GetValue<string>());
        var outsider = _testStore.Store.CreateUniqueActor(_testStore.Store.GetCurrentPlayerId(), "plant", 1);
        _inventory.AddItem(outsider.InstanceId, "sword", 1, new ContentRef("weapon", "sword", "1", "sha256:s"));
        var outsiderReq = (JsonObject)request.DeepClone();
        outsiderReq["characterId"] = outsider.InstanceId;
        outsiderReq["requestId"] = "trade-outsider";
        var outsiderRes = _trade.ExecuteTrade(outsiderReq, Ctx("trade-op-outsider"));
        Assert.False(outsiderRes["ok"]!.GetValue<bool>());
        Assert.Equal("scope_mismatch", outsiderRes["refusal"]!["code"]!.GetValue<string>());
        var badRead = _trade.ReadNpc("camp-1", "npc:bach", Ctx("read-bad", "sess-1", "camp-2"));
        Assert.False(badRead.Ok);
        Assert.Equal("scope_mismatch", badRead.Refusal!.Code);
    }

    [Fact]
    public void Party_experience_state_persists_with_cas_scope_and_class_tree_overlay()
    {
        var actor = SetupSession();
        var ctx = Ctx("exp-save-1");
        var state = new JsonObject
        {
            ["sessionId"] = "sess-1", ["chatId"] = "chat-1",
            ["partyCharacterIds"] = new JsonArray(actor),
            ["gameNpcs"] = new JsonArray(new JsonObject { ["name"] = "Bach" }),
            ["classTreeOverlay"] = new JsonObject(),
            ["noncombatants"] = new JsonArray(),
        };
        // Missing scope headers / mismatch fail closed.
        var noScope = _experience.Save(state, null, new OperationContext("exp-bad-1", OperationSource.Tool));
        Assert.False(noScope.Ok);
        Assert.Equal("scope_mismatch", noScope.Refusal!.Code);
        var wrongScope = _experience.Save(state, null, Ctx("exp-bad-2", "sess-other", "camp-1"));
        Assert.False(wrongScope.Ok);
        Assert.Equal("scope_mismatch", wrongScope.Refusal!.Code);
        var wrongCampaign = _experience.Save(state, null, Ctx("exp-bad-3", "sess-1", "camp-2"));
        Assert.False(wrongCampaign.Ok);
        Assert.Equal("scope_mismatch", wrongCampaign.Refusal!.Code);

        var saved = _experience.Save(state, null, ctx);
        Assert.True(saved.Ok, saved.Refusal?.Message);
        var loaded = _experience.Read("sess-1", ctx);
        Assert.True(loaded.Ok, loaded.Refusal?.Message);
        Assert.Equal(1, loaded.Value!["revision"]!.GetValue<long>());
        Assert.Equal("sess-1", loaded.Value!["state"]!["sessionId"]!.GetValue<string>());
        var stale = _experience.Save(state, 0, Ctx("exp-save-2"));
        Assert.False(stale.Ok);
        Assert.Equal("stale_revision", stale.Refusal!.Code);

        var catalog = (JsonObject)JsonNode.Parse("""
        {"classes":{"warrior":{"label":"Warrior","skills":[{"id":"slash","label":"Slash"}]},"mage":{"label":"Mage","skills":[{"id":"fire","label":"Fire"}]}}}
        """)!;
        var changed = _experience.ApplyClassTreeChange("sess-1", actor,
            (JsonObject)JsonNode.Parse("""{"primary":"warrior","chatId":"chat-1"}""")!,
            catalog, 1, Ctx("exp-class-1"));
        Assert.True(changed.Ok, changed.Refusal?.Message);
        Assert.Equal("warrior", changed.Value!["progression"]!["activeClass"]!.GetValue<string>());
        Assert.Equal(2, changed.Value!["partyRevision"]!.GetValue<int>());
        var reloaded = _experience.Read("sess-1", Ctx("exp-read-2"));
        Assert.True(reloaded.Ok, reloaded.Refusal?.Message);
        Assert.Equal("warrior", reloaded.Value!["state"]!["classTreeOverlay"]![actor]!["activeClass"]!.GetValue<string>());
        var outScope = _experience.ApplyClassTreeChange("sess-1", "outsider",
            (JsonObject)JsonNode.Parse("""{"primary":"warrior"}""")!, catalog, 2, Ctx("exp-class-2"));
        Assert.False(outScope.Ok);
        Assert.Equal("scope_mismatch", outScope.Refusal!.Code);
    }

    [Fact]
    public void Progression_host_folds_structured_events_and_persists_state_with_scope()
    {
        var actor = SetupSession();
        var input = (JsonObject)JsonNode.Parse("""
        {
          "config":{"practice":[{"trackId":"job1","source":"check","amount":2}],
            "thresholds":[{"trackId":"job1","at":4,"careerId":"c1"}],
            "careers":[{"id":"c1","jobId":"job1","skillId":"job1","requires":{"minProgress":4,"trackId":"job1"}}],
            "achievements":[{"id":"a1","when":{"kind":"event","ref":"e1"},"requires":{"items":[{"ref":"item:x","count":1}]}}]},
          "events":[{"eventId":"e1","trackId":"job1","source":"check","amount":3,"atMinute":10,"turnRef":"t1","outcome":"success"}],
          "confirmedEvents":["e1"],
          "context":{"items":[{"item":"item:x","quantity":1}]}
        }
        """)!;
        var folded = _progression.Fold("sess-1", actor, input, null, Ctx("prog-1"));
        Assert.True(folded.Ok, folded.Refusal?.Message);
        Assert.Equal(3, folded.Value!["live"]!["progress"]!["job1"]!.GetValue<double>());
        Assert.Contains("a1", folded.Value!["unlocked"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.DoesNotContain("c1", folded.Value!["careerUnlocks"]!.AsArray().Select(n => n!.GetValue<string>()));
        var stored = _progression.Read("sess-1", actor, Ctx("prog-read-1"));
        Assert.True(stored.Ok, stored.Refusal?.Message);
        Assert.Equal(1, stored.Value!["revision"]!.GetValue<long>());
        Assert.Equal(3, stored.Value!["state"]!["meta"]!["progress"]!["job1"]!.GetValue<double>());
        var bad = _progression.Fold("sess-1", actor, input, null, Ctx("prog-2", "sess-1", "camp-2"));
        Assert.False(bad.Ok);
        Assert.Equal("scope_mismatch", bad.Refusal!.Code);
    }

    [Fact]
    public void Credit_coins_updates_projection_revision_consistently()
    {
        var actor = SetupSession();
        var first = _inventory.CreditCoins(actor, new JsonObject { ["cp"] = 0, ["sp"] = 0, ["gp"] = 2, ["pp"] = 0 }, Ctx("credit-1"));
        Assert.True(first.Ok, first.Refusal?.Message);
        Assert.Equal(1, _inventory.ReadProjection(actor)["revision"]!.GetValue<int>());
        Assert.Equal(1, _inventory.ReadStateForTrade(actor)["revision"]!.GetValue<long>());
        var second = _inventory.CreditCoins(actor, new JsonObject { ["cp"] = 5, ["sp"] = 0, ["gp"] = 0, ["pp"] = 0 }, Ctx("credit-2"));
        Assert.True(second.Ok, second.Refusal?.Message);
        Assert.Equal(2, _inventory.ReadProjection(actor)["revision"]!.GetValue<int>());
        Assert.Equal(2, _inventory.ReadStateForTrade(actor)["revision"]!.GetValue<long>());
        Assert.Equal(2, _inventory.ReadProjection(actor)["coins"]!["gp"]!.GetValue<double>());
    }
}
