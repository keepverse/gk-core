using System.Text.Json.Nodes;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.Knowledge;
using Xunit;

namespace FusionRpg.Core.Tests.Actions;

/// <summary>
/// W8 T8.2f-1 parity with snapshot <c>skill-check.service.ts</c>,
/// <c>ext/action-quote.service.ts</c>, shared <c>epoch.ts computeActionHead</c>,
/// <c>ids.ts herePlaceId</c>, <c>game-survival.ts fieldSite</c>,
/// <c>utils/sha256.ts</c> and <c>ext/action-facts.ts legacyPlayerFacts</c>.
/// Golden vectors executed from snapshot TS under Node 25 (U3; snapshot has no tests).
/// </summary>
public class ActionQuoteAndSkillCheckTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    static JsonObject MetaFixture() => Obj("""
    {
      "gameSim": {"branchLife":2,"revision":7,"appliedMinute":2500,"swipeRevision":1},
      "gameTime": {"day":1,"hour":8,"minute":0},
      "gameExtensions": {"SIM2":true,"S3":false},
      "gameInventory": [{"name":"Kiếm","quantity":2}],
      "gameWorld": {"places":[{"id":"p1","name":"Cổng"}]},
      "gameNpcName": "Nguyễn",
      "gameActiveSwipe": 2
    }
    """);

    [Fact]
    public void Js_json_number_and_hash_primitives_match_node_vectors()
    {
        Assert.Equal(629009917u, SimHash.String("Xin chào thế giới"));
        Assert.Equal("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", Sha256Hex.Of("hello"));
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", Sha256Hex.Of(""));
        Assert.Equal("60", JsJson.NumberToString(60));
        Assert.Equal("0.000001", JsJson.NumberToString(0.000001));
        Assert.Equal("1e-7", JsJson.NumberToString(0.0000001));
        Assert.Equal("1e+21", JsJson.NumberToString(1e21));
        Assert.Equal("null", JsJson.NumberToString(double.NaN));
        Assert.Equal("{\"a\":\"Xin chào\",\"b\":[null,1,true]}", JsJson.Stringify(Obj("{\"a\":\"Xin chào\",\"b\":[null,1,true]}")));
    }

    [Fact]
    public void Field_site_and_here_place_identity_match_golden()
    {
        Assert.Equal("dungeon/d1/3/4", Places.FieldSite(Obj("{\"gameDungeonMap\":{\"id\":\"d1\",\"at\":{\"x\":3,\"y\":4}}}")));
        Assert.Equal("town/s1/1/2", Places.FieldSite(Obj("{\"gameTownSpot\":{\"settlementId\":\"s1\",\"at\":{\"x\":1,\"y\":2}}}")));
        Assert.Equal("gate", Places.FieldSite(Obj("{\"gameMap\":{\"partyPosition\":\"gate\"}}")));
        Assert.Equal("grid/5/6", Places.FieldSite(Obj("{\"gameMap\":{\"partyPosition\":{\"x\":5,\"y\":6}}}")));
        Assert.Null(Places.FieldSite(new JsonObject()));

        Assert.Equal("p1", Places.HerePlaceId(Obj("{\"gameWorldPlaceId\":\"  p1 \"}")));
        Assert.Equal("p2", Places.HerePlaceId(Obj("{\"overworldPlaceId\":\"p2\"}")));
        Assert.Equal("p3", Places.HerePlaceId(Obj("{\"gameWorldHere\":{\"placeId\":\"p3\"}}")));
        Assert.Equal("p4", Places.HerePlaceId(Obj("{\"gameWorldHere\":{\"id\":\"p4\"}}")));
        Assert.Equal("p5", Places.HerePlaceId(Obj("{\"gameWorldWalk\":{\"to\":\"p5\"}}")));
        Assert.Equal("p6", Places.HerePlaceId(Obj("{\"overworldHere\":{\"placeId\":\"p6\"}}")));
        Assert.Equal("p7", Places.HerePlaceId(Obj("{\"gameWorld\":{\"partyPlaceId\":\"p7\"}}")));
        Assert.Equal("grid/1/2", Places.HerePlaceId(Obj("{\"gameMap\":{\"partyPosition\":{\"x\":1,\"y\":2}}}")));
        Assert.Equal("dungeon/d/0/0", Places.HerePlaceId(Obj("{\"gameDungeonMap\":{\"id\":\"d\",\"at\":{\"x\":0,\"y\":0}}}")));
        Assert.Null(Places.HerePlaceId(new JsonObject()));
    }

    [Fact]
    public void Action_head_and_quotes_match_node_golden_vectors()
    {
        var meta = MetaFixture();
        Assert.Equal("h:e86ec4ea:19a15d01", ActionQuoteCore.ActionHeadForMeta("chat-1", meta));
        Assert.Equal("h:b4145651:c570341f", ActionQuoteCore.ActionHeadForMeta("chat-2", new JsonObject()));
        Assert.Equal("h:9450ece6:c570341f", ActionQuoteCore.ComputeActionHead(new ActionHeadInput(
            "c", 3, 1440, Path: JsonNode.Parse("[\"a\"]"), Inventory: new JsonArray(),
            Swipe: JsonNode.Parse("[null,0]"))));

        var intent0 = ActionQuoteCore.ActionIntent("move", Obj("{\"b\":\"2\",\"a\":\"1\"}"),
            Obj("{\"z\":1,\"a\":\"x\"}"), "abc", "p1", true);
        var intent1 = ActionQuoteCore.ActionIntent("look", null, null);
        var intent2 = ActionQuoteCore.ActionIntent("x", Obj("{\"é\":\"1\",\"a\":\"2\"}"), Obj("{\"b\":2,\"a\":null}"));
        Assert.Equal(new[]
        {
            "485acd404bfd85adc7a88f44433495979efa50d77fd28607a0b725273270b75b",
            "e3f66b906812baf5e1cdbc9f436ccc9d7936999714422369abe8d7bf49d7392d",
            "abab5506a144390fd3d341397c9d11c7277ecd521c6528c9ba61d11d74d942cb",
        }, new[] { intent0, intent1, intent2 });

        var quote = ActionQuoteCore.IssueActionQuote("chat-1", meta, intent0, 60, "req-1");
        Assert.Equal(("chat-1", "req-1", "h:e86ec4ea:19a15d01",
            "q:60:173ea9216e1f5aa0acfc43489b032e654d90d5d0ca0c30e69adc48b6c2b2a5e0"),
            (quote.ChatId, quote.RequestId, quote.Head, quote.QuoteId));
    }

    [Fact]
    public void Validate_action_stamp_covers_ok_limit_conflict_stale_and_replay()
    {
        var meta = MetaFixture();
        var intent0 = ActionQuoteCore.ActionIntent("move", Obj("{\"b\":\"2\",\"a\":\"1\"}"),
            Obj("{\"z\":1,\"a\":\"x\"}"), "abc", "p1", true);
        var quote = ActionQuoteCore.IssueActionQuote("chat-1", meta, intent0, 60, "req-1");
        var okBody = new ActionStampBody(quote.QuoteId, quote.RequestId, quote.Head, 7);

        var ok = ActionQuoteCore.ValidateActionStamp("chat-1", meta, okBody, intent0, 30);
        Assert.True(ok.Ok);
        Assert.False(ok.Replayed);
        Assert.Equal(7, ok.ExpectedRevision);

        var limit = ActionQuoteCore.ValidateActionStamp("chat-1", meta, okBody, intent0, 61);
        Assert.Equal(("bad_proposal", "Quote limit exceeded"), (limit.Code, limit.Message));

        var changed = ActionQuoteCore.ValidateActionStamp("chat-1", meta, okBody, "different", 30);
        Assert.Equal(("conflict", "Quote does not match this request"), (changed.Code, changed.Message));

        foreach (var badBody in new[]
        {
            new ActionStampBody(),
            new ActionStampBody(quote.QuoteId, " ", quote.Head, 7),
            new ActionStampBody(quote.QuoteId, quote.RequestId, quote.Head, 7.5),
        })
        {
            var refused = ActionQuoteCore.ValidateActionStamp("chat-1", meta, badBody, intent0, 30);
            Assert.False(refused.Ok);
            Assert.Equal(("stale_revision", "A complete quote is required"), (refused.Code, refused.Message));
        }

        var staleHead = ActionQuoteCore.ValidateActionStamp("chat-1", meta,
            new ActionStampBody("q:60:abc", "r2", "h:old", 7), "intent", 30);
        Assert.Equal(("stale_revision", "Request a new quote"), (staleHead.Code, staleHead.Message));

        var badQuote = ActionQuoteCore.ValidateActionStamp("chat-1", meta,
            new ActionStampBody(quote.QuoteId, "r3", quote.Head, 7), "intent", 30);
        Assert.Equal(("conflict", "Quote does not match this request"), (badQuote.Code, badQuote.Message));

        var revisionMismatch = ActionQuoteCore.ValidateActionStamp("chat-1", meta,
            new ActionStampBody(quote.QuoteId, "r4", quote.Head, 6), intent0, 30);
        Assert.Equal(("conflict", "Quote does not match this request"), (revisionMismatch.Code, revisionMismatch.Message));

        // Replay uses the original paid marker.
        var metaReplay = MetaFixture();
        metaReplay["gameSim"] = Obj("{\"branchLife\":2,\"revision\":7,\"appliedMinute\":2500,\"swipeRevision\":1,\"recentRequests\":[{\"requestId\":\"req-1\",\"intentHash\":\"" + intent0 + "\",\"receiptId\":\"rcpt-1\",\"branchLife\":2,\"expectedRevision\":7}]}");
        var replay = ActionQuoteCore.ValidateActionStamp("chat-1", metaReplay, okBody, intent0, 30);
        Assert.Equal((true, true, 7.0, "rcpt-1"), (replay.Ok, replay.Replayed, replay.ExpectedRevision, replay.ReceiptId));

        var replayChanged = ActionQuoteCore.ValidateActionStamp("chat-1", metaReplay, okBody, "other", 30);
        Assert.Equal(("conflict", "Quote does not match this request"), (replayChanged.Code, replayChanged.Message));

        // Same requestId owned by another actor is not a prior; replay cannot adopt it.
        var metaActor = MetaFixture();
        metaActor["gameSim"] = Obj("{\"branchLife\":2,\"revision\":7,\"appliedMinute\":2500,\"swipeRevision\":1,\"recentRequests\":[{\"requestId\":\"req-1\",\"actorId\":\"npc:x\",\"branchLife\":2,\"expectedRevision\":7}]}");
        var actorOther = ActionQuoteCore.ValidateActionStamp("chat-1", metaActor,
            new ActionStampBody(quote.QuoteId, quote.RequestId, quote.Head, 7), intent0, 30);
        Assert.Equal(("stale_revision", "Request belongs to another actor or branch"), (actorOther.Code, actorOther.Message));
    }

    [Fact]
    public void Validate_action_stamp_rejects_old_branch_life_and_reports_current_revision_for_stale_revision()
    {
        var meta = MetaFixture();
        var intent0 = ActionQuoteCore.ActionIntent("move", Obj("{\"b\":\"2\",\"a\":\"1\"}"),
            Obj("{\"z\":1,\"a\":\"x\"}"), "abc", "p1", true);
        var metaBranch = MetaFixture();
        metaBranch["gameSim"] = Obj("{\"branchLife\":3,\"revision\":7,\"appliedMinute\":2500,\"swipeRevision\":1,\"recentRequests\":[{\"requestId\":\"req-1\",\"intentHash\":\"" + intent0 + "\",\"receiptId\":\"r\",\"branchLife\":2}]}");
        var branchQuote = ActionQuoteCore.IssueActionQuote("chat-1", metaBranch, intent0, 60, "req-1");
        Assert.Equal(("h:c97ddc30:19a15d01", "q:60:bd6ef7c26bd37efab7a573e357be1ced1fbf3bbdce1805018b1bdd4ea279f8e0"),
            (branchQuote.Head, branchQuote.QuoteId));

        var refused = ActionQuoteCore.ValidateActionStamp("chat-1", metaBranch,
            new ActionStampBody(branchQuote.QuoteId, branchQuote.RequestId, branchQuote.Head, 7), intent0, 30);
        Assert.Equal(("stale_revision", "Request belongs to another actor or branch"), (refused.Code, refused.Message));

        // After a revision bump the head changes, so an unspent quote is refused as stale before revision math.
        var quoteAt7 = ActionQuoteCore.IssueActionQuote("chat-1", meta, intent0, 30, "req-r7");
        meta["gameSim"]!["revision"] = 8;
        var staleRevision = ActionQuoteCore.ValidateActionStamp("chat-1", meta,
            new ActionStampBody(quoteAt7.QuoteId, "req-r7", quoteAt7.Head, 7), intent0, 30);
        Assert.False(staleRevision.Ok);
        Assert.Equal("stale_revision", staleRevision.Code);
        Assert.Null(staleRevision.CurrentRevision);
        Assert.Equal("Request a new quote", staleRevision.Message);
    }

    [Fact]
    public void Skill_check_attributes_sheet_mapping_and_context_reader_match_golden()
    {
        Assert.Equal(new[] { 0, -1, -1, 2, -4, 5, -5 },
            new[] { 10, 8, 9, 15, 3, 20, 1 }.Select(v => (int)SkillChecks.AttributeModifier(v)).ToArray());
        Assert.Equal(new[] { "wis", "dex", "wis", "str", "dex", "con", "dex", "int", "int" },
            new[] { "Perception", "Sleight of Hand", "Animal Handling", "STR check", "Dexterity Saving Throw", "Constitution Save", "Stealth  ", "unknown skill", "strength_athletics_check" }
                .Select(SkillChecks.GetGoverningAttribute).ToArray());

        var names = new[] { " str ", "Strength", "DEX", "Constitution", "intelligence", "Wisdom", "CHA", "luck", "" };
        Assert.Equal(new[]
        {
            (" str ", "str"), ("Strength", "str"), ("DEX", "dex"), ("Constitution", "con"),
            ("intelligence", "int"), ("Wisdom", "wis"), ("CHA", "cha"), ("luck", (string?)null), ("", (string?)null),
        }, names.Select(n => (n, SkillChecks.MapSheetAttributeName(n))).ToArray());
        Assert.Equal(new[] { ("str", "STR"), ("dex", "DEX"), ("con", "CON"), ("int", "INT"), ("wis", "WIS"), ("cha", "CHA") },
            SkillChecks.SheetAttributeLabels.ToArray());

        Assert.Equal(14, SkillChecks.ReadContextAttributeScore(Obj("{\"str\":\"14\"}"), new Dictionary<string, double> { ["str"] = 9 }, "str"));
        Assert.Equal(0, SkillChecks.ReadContextAttributeScore(Obj("{\"str\":null}"), new Dictionary<string, double> { ["str"] = 9 }, "str"));
        Assert.Equal(9, SkillChecks.ReadContextAttributeScore(Obj("{\"str\":\"x\"}"), new Dictionary<string, double> { ["str"] = 9 }, "str"));
        Assert.Equal(9, SkillChecks.ReadContextAttributeScore(null, new Dictionary<string, double> { ["str"] = 9 }, "str"));
        Assert.Null(SkillChecks.ReadContextAttributeScore(new JsonObject(), new Dictionary<string, double>(), "str"));
        Assert.Equal(1, SkillChecks.ReadContextAttributeScore(Obj("{\"str\":true}"), new Dictionary<string, double>(), "str"));
        Assert.Equal(0, SkillChecks.ReadContextAttributeScore(Obj("{\"str\":\"\"}"), new Dictionary<string, double>(), "str"));

        var mapped = SkillChecks.MapSheetAttributesToRpg(JsonNode.Parse("""
        [{"name":"STR","value":14},{"name":"dex","value":"12"},{"name":"bad","value":5},{"name":"con","value":"x"},null,{"name":5,"value":2}]
        """)!.AsArray());
        Assert.Equal(2, mapped.Count);
        Assert.Equal(14, mapped["str"]);
        Assert.Equal(12, mapped["dex"]);
        Assert.Empty(SkillChecks.MapSheetAttributesToRpg(null));
        Assert.Empty(SkillChecks.MapSheetAttributesToRpg(new JsonArray()));
    }

    [Fact]
    public void Resolve_skill_check_handles_modes_crits_pre_roll_and_invalid_pre_roll()
    {
        int Next(int[] seq, ref int index) => seq[index++ % seq.Length];

        var normal = SkillChecks.Resolve(new SkillCheckInput("Stealth", 15, 3, 2, RollD20: () => 12));
        Assert.Equal((17.0, 12, "normal", "1d20", true), (normal.Total, normal.UsedRoll, normal.RollMode, normal.Dice, normal.Success));
        Assert.Equal(new[] { 12 }, normal.Rolls.ToArray());
        Assert.False(normal.CriticalSuccess || normal.CriticalFailure);

        var i0 = 0;
        var adv = SkillChecks.Resolve(new SkillCheckInput("Stealth", 15, 3, 2, Advantage: true, RollD20: () => Next(new[] { 4, 17 }, ref i0)));
        Assert.Equal(new[] { 4, 17 }, adv.Rolls.ToArray());
        Assert.Equal((17, 22.0, "advantage", "2d20"), (adv.UsedRoll, adv.Total, adv.RollMode, adv.Dice));

        var i1 = 0;
        var both = SkillChecks.Resolve(new SkillCheckInput("Stealth", 15, 3, 2, Advantage: true, Disadvantage: true, RollD20: () => Next(new[] { 4, 17 }, ref i1)));
        Assert.Equal(new[] { 4 }, both.Rolls.ToArray());
        Assert.Equal((4, 9.0, "normal", "1d20"), (both.UsedRoll, both.Total, both.RollMode, both.Dice));

        var i2 = 0;
        var dis = SkillChecks.Resolve(new SkillCheckInput("Stealth", 15, 3, 2, Disadvantage: true, RollD20: () => Next(new[] { 18, 17 }, ref i2)));
        Assert.Equal(new[] { 18, 17 }, dis.Rolls.ToArray());
        Assert.Equal((17, 22.0, "disadvantage", "2d20"), (dis.UsedRoll, dis.Total, dis.RollMode, dis.Dice));

        var critOk = SkillChecks.Resolve(new SkillCheckInput("Stealth", 15, 3, 2, Advantage: true, PreRolledD20: 20, RollD20: () => 3));
        Assert.Equal(new[] { 20 }, critOk.Rolls.ToArray());
        Assert.Equal((20, 25.0, "normal", "1d20", true, true, false),
            (critOk.UsedRoll, critOk.Total, critOk.RollMode, critOk.Dice, critOk.Success, critOk.CriticalSuccess, critOk.CriticalFailure));

        var critFail = SkillChecks.Resolve(new SkillCheckInput("Stealth", 15, 3, 2, PreRolledD20: 1, RollD20: () => 3));
        Assert.Equal((1, 6.0, false, true), (critFail.UsedRoll, critFail.Total, critFail.Success, critFail.CriticalFailure));

        var outOfRange = SkillChecks.Resolve(new SkillCheckInput("Stealth", 30, 3, 2, PreRolledD20: 21, RollD20: () => 11));
        Assert.Equal(new[] { 11 }, outOfRange.Rolls.ToArray());
        Assert.Equal((11, 16.0, false), (outOfRange.UsedRoll, outOfRange.Total, outOfRange.Success));

        var fractional = SkillChecks.Resolve(new SkillCheckInput("Stealth", 30, 3, 2, PreRolledD20: 2.5, RollD20: () => 13));
        Assert.Equal(new[] { 13 }, fractional.Rolls.ToArray());
        Assert.Equal(13, fractional.UsedRoll);
        Assert.Equal(18, fractional.Total);
        Assert.False(fractional.Success);

        // Crit success always passes even against an impossible DC; crit failure fails an easy one.
        Assert.True(SkillChecks.Resolve(new SkillCheckInput("Stealth", 100, 0, 0, PreRolledD20: 20)).Success);
        Assert.False(SkillChecks.Resolve(new SkillCheckInput("Stealth", 0, 10, 10, PreRolledD20: 1)).Success);
    }

    [Fact]
    public void Mrpg_stat_mapping_and_modifier_match_golden()
    {
        var pairs = new[]
        {
            ("strength", "strength"), ("mag", "magic"), ("dex", "skill"), ("con", "defense"), ("int", "magic"),
            ("wis", "resistance"), ("cha", "luck"), ("athletics", "strength"), ("stealth", "speed"),
            ("perception", "skill"), ("persuasion", "luck"), ("unknown", "skill"),
        };
        Assert.Equal(pairs, pairs.Select(p => (p.Item1, SkillChecks.MrpgStatNameForSkill(p.Item1))).ToArray());
        Assert.Equal(new double[] { -1, -1, -1, 0, 0, 1, 1, 2, 3, 5, 5, 5, 0 },
            new double[] { -5, 0, 2, 3, 7, 8, 12, 13, 18, 28, 30, 100, double.NaN }.Select(SkillChecks.MrpgCheckModifier).ToArray());
        Assert.Equal(5, SkillChecks.MrpgCheckModifierMax);
    }

    [Fact]
    public void Legacy_player_facts_hides_secrets_ignores_other_holders_and_flags_ambiguity()
    {
        var meta = Obj("""
        {
          "gameStudioFacts": [{"id":"a","secret":false},{"id":"b","secret":true},{"id":"c"}],
          "gameStory": {"knowledge":[{"id":"a"},{"id":"d","holderId":"pc"},{"id":"e","holderId":"npc:x"},{"id":"f","stance":"denies"},{"id":"g","visibility":"secret"}]},
          "gameKnownFacts": [{"id":"a","factSource":"story"},{"id":"d","source":"story"},{"id":"h"},{"id":"h","secret":true}],
          "gameKnowledgeEntries": [{"factId":"i","factSource":"story"},{"factId":"j","source":"prose","holderId":"pc","hidden":true},{"factId":"i","secret":true}]
        }
        """);
        var result = LegacyPlayerFacts.FromMeta(meta);
        Assert.Equal(new[] { "c", "d", "i", "story:a", "story:d", "story:i", "studioFacts:a", "studioFacts:c" },
            result.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.Equal(new[] { "a" }, result.Ambiguous.ToArray());
        var empty = LegacyPlayerFacts.FromMeta(new JsonObject());
        Assert.Empty(empty.Keys);
        Assert.Empty(empty.Ambiguous);
    }
}
