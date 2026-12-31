using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-2a parity with snapshot <c>shared/features/ext/needs.ts</c> (W2 needs pure
/// deterministic core). Golden vectors executed from snapshot TS under Node 25 (U3).
/// </summary>
public class NeedsCoreTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    static NeedTierEffect Eff(string op, string? id = null, double? minutes = null, string? actionId = null,
        string? label = null, string? reasonKey = null, double? decayPerHour = null) => new()
    {
        Op = op, Id = id, Minutes = minutes, ActionId = actionId, Label = label, ReasonKey = reasonKey, DecayPerHour = decayPerHour,
    };

    static ExtendedNeed[] NeedsFixture() => new[]
    {
        new ExtendedNeed
        {
            Id = "hunger", Label = "Hunger", Start = 50, Max = 100, DecayPerHour = 6, Warn = 20,
            Reason = "eat", Response = "go eat", Recover = new[] { "ration", "soup" },
            Tiers = new[]
            {
                new NeedTier { At = 40, Id = "t40", Effects = new[] { Eff("set_rate", decayPerHour: 10) } },
                new NeedTier
                {
                    At = 20, Id = "t20", RearmAt = 35,
                    Effects = new[]
                    {
                        Eff("condition", id: "Weak", minutes: 15),
                        Eff("block_action", actionId: "run", label: "Run", reasonKey: "need.weak"),
                    },
                },
            },
            RestRestores = new[] { new RestRestore("long", 40), new RestRestore("short", 10), new RestRestore("long", 5) },
            ItemRestores = new[] { new ItemRestore("ration", null, 25), new ItemRestore(null, "food", 5), new ItemRestore("soup", null, 15) },
        },
        new ExtendedNeed
        {
            Id = "warmth", Label = "Warmth", Start = 80, Max = 100, DecayPerHour = 2, Warn = 30,
            Temperature = new NeedTemperature { MinC = 10, MaxC = 25, ColdRatePerHour = 8, HeatRatePerHour = 4, ShelterNeutral = true },
            RestRestores = new[] { new RestRestore("long", 10) },
            ItemRestores = new[] { new ItemRestore(null, "warm", 20), new ItemRestore("ration", null, 1) },
        },
        new ExtendedNeed { Id = "sleep", Label = "Sleep", Start = 60, Paused = true, DecayPerHour = 5 },
    };

    static NeedsState FullState() => new()
    {
        NeedsList = NeedsFixture(),
        Values = new List<NeedValue>
        {
            new() { Id = "hunger", Value = 50 }, new() { Id = "warmth", Value = 80 }, new() { Id = "sleep", Value = 60 },
        },
        Gates = new[]
        {
            new SurvivalGate
            {
                When = new Dictionary<string, IReadOnlyList<string>> { ["weather"] = new[] { "rain" }, ["site"] = new[] { "gate" } },
                Rates = new[] { new SurvivalGateRate("hunger", 20), new SurvivalGateRate("hunger", 9) },
            },
            new SurvivalGate
            {
                When = new Dictionary<string, IReadOnlyList<string>> { ["weather"] = new[] { "snow" } },
                Off = new[] { "warmth" },
            },
        },
        Tags = new Dictionary<string, List<string>> { ["extra"] = new List<string> { "x" } },
        Structures = new[]
        {
            new SurvivalStructure { Id = "b1", Site = "gate", Label = "Hut", Owner = "pc", Stages = 2, Progress = 2, Durability = 50, Max = 100, Shelter = true, Status = "ok" },
            new SurvivalStructure { Id = "b2", Site = "gate", Label = "Ruin", Owner = "bo", Stages = 2, Progress = 2, Durability = 30, Max = 100, Shelter = true, Status = "ruined" },
            new SurvivalStructure { Id = "b3", Site = "gate", Label = "Shed", Owner = "bo", Stages = 2, Progress = 1, Durability = 30, Max = 100, Shelter = true },
        },
        FiredTiers = new Dictionary<string, FiredTierRecord?>(),
    };

    static NeedsState MinState()
    {
        var state = FullState();
        state.Structures = null;
        state.FiredTiers = null;
        return state;
    }

    static JsonObject Meta() => Obj("""
    {
      "gameWeather": {"type":"rain","temperature":4},
      "gameClimate": {"places":[{"placeId":"gate","climateOffsetC":-2}]},
      "gameInventory": {"stacks":[{"name":"ration","quantity":2},{"name":"luck","quantity":0},{"name":"held","quantity":1,"holder":"npc:x"},{"name":"pack","count":1,"holder":""}]},
      "gameMap": {"partyPosition":"gate"}
    }
    """);

    static ActiveNeedsContext Ctx(JsonObject? meta = null) => new() { Meta = meta ?? Meta() };

    [Fact]
    public void Stack_items_and_active_needs_apply_gates_temperature_shelter_and_climate()
    {
        Assert.Equal(new[] { "ration", "pack" }, NeedsCore.StackItemNames(Obj("{\"stacks\":[{\"name\":\"ration\",\"quantity\":2},{\"name\":\"luck\",\"quantity\":0},{\"name\":\"held\",\"quantity\":1,\"holder\":\"npc:x\"},{\"name\":\"pack\",\"count\":1,\"holder\":\"\"}]}")));

        var state = FullState();
        var active = NeedsCore.ActiveNeedsFor(state, Ctx());
        Assert.Equal(new[] { "hunger", "warmth" }, active.Select(n => n.Id).ToArray());
        var hunger = active[0];
        Assert.Equal((9.0, 9.0, 9.0, 0.0, true, 50.0, 100.0, 20.0),
            (hunger.DecayRate, hunger.EffectiveRatePerHour, hunger.GateDecayPerHour!.Value, hunger.TemperatureExtraPerHour, hunger.Sheltered, hunger.Value, hunger.MaxValue, hunger.WarnValue));
        Assert.Equal(new[] { "ration", "soup" }, hunger.RecoverList.ToArray());
        var warmth = active[1];
        Assert.Equal((2.0, 2.0, 0.0, true, 10.0), (warmth.DecayRate, warmth.EffectiveRatePerHour, warmth.TemperatureExtraPerHour, warmth.Sheltered, warmth.TemperatureC!.Value));

        var unsheltered = NeedsCore.ActiveNeedsFor(state, new ActiveNeedsContext { Meta = Meta(), ShelterFlag = false });
        var warmCold = unsheltered[1];
        Assert.Equal((8.0, 10.0, 2.0, false), (warmCold.TemperatureExtraPerHour, warmCold.EffectiveRatePerHour, warmCold.TemperatureC!.Value, warmCold.Sheltered));
        Assert.Equal(9, unsheltered[0].DecayRate);

        var direct = NeedsCore.ActiveNeedsFor(state, new ActiveNeedsContext
        {
            Meta = Meta(),
            Weather = new WeatherSnapshot("rain", 26),
            BiomeOffsetC = 1,
            ShelterList = new[] { "tent" },
            InventoryItems = new[] { "soup" },
        });
        Assert.Equal((25.0, 0.0, 2.0, true), (direct[1].TemperatureC!.Value, direct[1].TemperatureExtraPerHour, direct[1].EffectiveRatePerHour, direct[1].Sheltered));

        var siteMeta = Obj("""
        {"gameWeather":{"type":"rain","temperature":4},"gameClimate":{"places":[{"placeId":"roof","climateOffsetC":5}]}}
        """);
        var siteOverride = NeedsCore.ActiveNeedsFor(state, new ActiveNeedsContext
        {
            Meta = siteMeta, Site = "roof", Weather = new WeatherSnapshot(null, 30), ShelterFlag = true,
        });
        Assert.Equal((6.0, (double?)null), (siteOverride[0].DecayRate, siteOverride[0].GateDecayPerHour));
        Assert.Equal(25.0, siteOverride[1].TemperatureC);

        var snowMeta = Obj("{\"gameWeather\":{\"type\":\"snow\",\"temperature\":4},\"gameClimate\":{\"places\":[{\"placeId\":\"gate\",\"climateOffsetC\":-2}]},\"gameMap\":{\"partyPosition\":\"gate\"}}");
        var snow = NeedsCore.ActiveNeedsFor(state, new ActiveNeedsContext { Meta = snowMeta });
        Assert.Equal(new[] { "hunger" }, snow.Select(n => n.Id).ToArray());
        Assert.Equal((6.0, (double?)null), (snow[0].DecayRate, snow[0].GateDecayPerHour));

        Assert.Empty(NeedsCore.ActiveNeedsFor(new NeedsState { Paused = true, NeedsList = NeedsFixture() }));
        Assert.Empty(NeedsCore.ActiveNeedsFor(new NeedsState { NeedsList = Array.Empty<ExtendedNeed>() }));
        Assert.Empty(NeedsCore.ActiveNeedsFor(new NeedsState()));

        var noWeather = NeedsCore.ActiveNeedsFor(state, new ActiveNeedsContext { Meta = Obj("{\"gameMap\":{\"partyPosition\":\"gate\"}}") });
        Assert.Equal((6.0, (double?)null, (double?)null), (noWeather[0].DecayRate, noWeather[0].GateDecayPerHour, noWeather[0].TemperatureC));
        Assert.Null(noWeather[1].TemperatureC);
    }

    [Fact]
    public void Advance_short_mid_long_item_rest_and_rearm_match_golden()
    {
        var meta = Meta();
        var shortRun = NeedsCore.AdvanceNeeds(MinState(), new AdvanceNeedsInput
        {
            Meta = meta, FromMinute = 0, ToMinute = 60, SourceRef = Obj("{\"owner\":\"W2\",\"revision\":3}"),
        });
        Assert.Null(shortRun.Depletion);
        Assert.Equal(new[] { 41.0, 70.0, 60.0 }, shortRun.State.Values!.Select(v => v.Value).ToArray());
        Assert.Null(shortRun.State.FiredTiers);
        Assert.Empty(shortRun.Events);
        Assert.Empty(shortRun.Rolls);

        var mid = NeedsCore.AdvanceNeeds(MinState(), new AdvanceNeedsInput { Meta = meta, FromMinute = 0, ToMinute = 180, ShelterFlag = false });
        Assert.Null(mid.Depletion);
        Assert.Equal(21.111111, mid.State.Values![0].Value, 9);
        Assert.Equal(50, mid.State.Values[1].Value, 9);
        var fireRecord = Assert.Single(mid.State.FiredTiers!);
        Assert.Equal("hunger", fireRecord.Key);
        Assert.Equal((0.0, "t40", 67.0), (fireRecord.Value!.Tier, fireRecord.Value.TierId, fireRecord.Value.FiredAtMinute));
        var midEvent = Assert.Single(mid.Events);
        Assert.Equal(("ev:W2:67:need.tier_crossed:hunger:0", "need.tier_crossed", 67.0), (midEvent.EventId, midEvent.Kind, midEvent.AtMinute));
        Assert.Equal(("hunger", 0.0, "t40", 40.0, "decay"), (midEvent.Data["needId"]!.GetValue<string>(), midEvent.Data["tier"]!.GetValue<double>(), midEvent.Data["tierId"]!.GetValue<string>(), midEvent.Data["value"]!.GetValue<double>(), midEvent.Data["source"]!.GetValue<string>()));
        Assert.Single(midEvent.Data["effects"]!.AsArray());
        Assert.Equal(("W2", 1.0), (midEvent.SourceRef["owner"]!.GetValue<string>(), midEvent.SourceRef["revision"]!.GetValue<double>()));

        var longRun = NeedsCore.AdvanceNeeds(MinState(), new AdvanceNeedsInput
        {
            Meta = meta, FromMinute = 0, ToMinute = 600, ShelterFlag = false,
            Rest = new RestUse("nap", "long", 60, "pc"),
            ItemUse = new ItemUseInput("ration", null, "food", "pc", 1),
        });
        Assert.Equal(new NeedsDepletion("hunger", "Hunger", 320), longRun.Depletion);
        Assert.Equal(new[] { 75.0, 11.0, 60.0 }, longRun.State.Values!.Select(v => v.Value).ToArray());
        Assert.Empty(longRun.State.FiredTiers!);
        Assert.Equal(new[]
        {
            ("ev:W2:67:need.tier_crossed:hunger:0", 67.0),
            ("ev:W2:187:need.tier_crossed:hunger:1", 187.0),
            ("ev:W2:600:need.restored:hunger:item", 600.0),
            ("ev:W2:600:need.restored:hunger:rest", 600.0),
            ("ev:W2:600:need.restored:warmth:item", 600.0),
            ("ev:W2:600:need.restored:warmth:rest", 600.0),
        }, longRun.Events.Select(e => (e.EventId, e.AtMinute)).ToArray());
        Assert.Equal(2, longRun.Events[1].Data["effects"]!.AsArray().Count);
        var hungerItem = longRun.Events[2];
        Assert.Equal(("need.restored", 30.0, "item", "ration", "food", "pc"), (hungerItem.Kind, hungerItem.Data["add"]!.GetValue<double>(), hungerItem.Data["source"]!.GetValue<string>(), hungerItem.Data["item"]!.GetValue<string>(), hungerItem.Data["itemTag"]!.GetValue<string>(), hungerItem.ActorId));
        var hungerRest = longRun.Events[3];
        Assert.Equal((45.0, "rest", "long", "pc"), (hungerRest.Data["add"]!.GetValue<double>(), hungerRest.Data["source"]!.GetValue<string>(), hungerRest.Data["restId"]!.GetValue<string>(), hungerRest.ActorId));
        var warmthItem = longRun.Events[4];
        Assert.Equal((1.0, "ration", "food"), (warmthItem.Data["add"]!.GetValue<double>(), warmthItem.Data["item"]!.GetValue<string>(), warmthItem.Data["itemTag"]!.GetValue<string>()));
        var warmthRest = longRun.Events[5];
        Assert.Equal((10.0, "long"), (warmthRest.Data["add"]!.GetValue<double>(), warmthRest.Data["restId"]!.GetValue<string>()));

        var itemZero = NeedsCore.AdvanceNeeds(MinState(), new AdvanceNeedsInput
        {
            Meta = meta, FromMinute = 0, ToMinute = 10, ItemUse = new ItemUseInput("ration", null, null, null, 0),
        });
        Assert.Equal(48.5, itemZero.State.Values![0].Value, 9);
        Assert.Equal(78.333333, itemZero.State.Values[1].Value, 9);
        Assert.Empty(itemZero.Events);

        var soup = NeedsCore.AdvanceNeeds(MinState(), new AdvanceNeedsInput
        {
            Meta = meta, FromMinute = 0, ToMinute = 10, ItemUse = new ItemUseInput(null, "soup", null, "bo"),
        });
        Assert.Equal(63.5, soup.State.Values![0].Value, 9);
        Assert.Equal(78.333333, soup.State.Values[1].Value, 9);
        var soupEvent = Assert.Single(soup.Events);
        Assert.Equal(("ev:W2:10:need.restored:hunger:item", 15.0, "soup", "bo"), (soupEvent.EventId, soupEvent.Data["add"]!.GetValue<double>(), soupEvent.Data["item"]!.GetValue<string>(), soupEvent.ActorId));
    }

    [Fact]
    public void Advance_rearm_tier_id_lookup_empty_run_match_golden()
    {
        var meta = Meta();
        var rearmStartState = MinState();
        rearmStartState.Values = new List<NeedValue> { new() { Id = "hunger", Value = 40 }, new() { Id = "warmth", Value = 80 } };
        rearmStartState.FiredTiers = new Dictionary<string, FiredTierRecord?>
        {
            ["hunger"] = new FiredTierRecord { Tier = 1, TierId = "t20", FiredAtMinute = 5 },
        };
        var rearmStart = NeedsCore.AdvanceNeeds(rearmStartState, new AdvanceNeedsInput { Meta = meta, FromMinute = 0, ToMinute = 10 });
        Assert.Equal(38.333333, rearmStart.State.Values![0].Value, 9);
        Assert.Equal(78.333333, rearmStart.State.Values[1].Value, 9);
        var rsRecord = rearmStart.State.FiredTiers!["hunger"]!;
        Assert.Equal((0.0, "t40", 0.0), (rsRecord.Tier, rsRecord.TierId, rsRecord.FiredAtMinute));
        var rsEvent = Assert.Single(rearmStart.Events);
        Assert.Equal(("ev:W2:0:need.tier_crossed:hunger:0", 40.0), (rsEvent.EventId, rsEvent.Data["value"]!.GetValue<double>()));

        var rearmRestState = MinState();
        rearmRestState.Values = new List<NeedValue> { new() { Id = "hunger", Value = 25 }, new() { Id = "warmth", Value = 80 } };
        rearmRestState.FiredTiers = new Dictionary<string, FiredTierRecord?>
        {
            ["hunger"] = new FiredTierRecord { Tier = 1, TierId = "t20", FiredAtMinute = 5 },
        };
        var rearmRest = NeedsCore.AdvanceNeeds(rearmRestState, new AdvanceNeedsInput
        {
            Meta = meta, FromMinute = 0, ToMinute = 10, ShelterFlag = false, Rest = new RestUse("long", null, 60, null),
        });
        Assert.Equal(68.5, rearmRest.State.Values![0].Value, 9);
        Assert.Equal(88.333333, rearmRest.State.Values[1].Value, 9);
        Assert.Empty(rearmRest.State.FiredTiers!);
        Assert.Equal(new[] { "ev:W2:10:need.restored:hunger:rest", "ev:W2:10:need.restored:warmth:rest" },
            rearmRest.Events.Select(e => e.EventId).ToArray());
        Assert.Equal(new[] { 45.0, 10.0 }, rearmRest.Events.Select(e => e.Data["add"]!.GetValue<double>()).ToArray());

        var tierIdState = MinState();
        tierIdState.Values = new List<NeedValue> { new() { Id = "hunger", Value = 39 }, new() { Id = "warmth", Value = 80 } };
        tierIdState.FiredTiers = new Dictionary<string, FiredTierRecord?>
        {
            ["hunger"] = new FiredTierRecord { Tier = 99, TierId = "t20", FiredAtMinute = 0 },
        };
        var tierId = NeedsCore.AdvanceNeeds(tierIdState, new AdvanceNeedsInput { Meta = meta, FromMinute = 0, ToMinute = 5 });
        Assert.Equal(38.166667, tierId.State.Values![0].Value, 9);
        Assert.Equal(79.166667, tierId.State.Values[1].Value, 9);
        var tdRecord = tierId.State.FiredTiers!["hunger"]!;
        Assert.Equal((0.0, "t40", 0.0), (tdRecord.Tier, tdRecord.TierId, tdRecord.FiredAtMinute));
        var tdEvent = Assert.Single(tierId.Events);
        Assert.Equal(("ev:W2:0:need.tier_crossed:hunger:0", 39.0, 0.0), (tdEvent.EventId, tdEvent.Data["value"]!.GetValue<double>(), tdEvent.Data["tier"]!.GetValue<double>()));

        var emptyRun = NeedsCore.AdvanceNeeds(MinState(), new AdvanceNeedsInput { Meta = meta, FromMinute = 0, ToMinute = 30 });
        Assert.Equal(45.5, emptyRun.State.Values![0].Value, 9);
        Assert.Equal(75, emptyRun.State.Values[1].Value, 9);
        Assert.Null(emptyRun.State.FiredTiers);
    }

    [Fact]
    public void Blocked_actions_and_conditions_derive_from_fired_tier()
    {
        var state = MinState();
        state.Values = new List<NeedValue> { new() { Id = "hunger", Value = 30 }, new() { Id = "warmth", Value = 80 } };
        state.FiredTiers = new Dictionary<string, FiredTierRecord?>
        {
            ["hunger"] = new FiredTierRecord { Tier = 1, TierId = "t20", FiredAtMinute = 5 },
        };
        var blocked = NeedsCore.BlockedActions(state, Ctx());
        var only = Assert.Single(blocked);
        Assert.Equal(("hunger", "Hunger", 1, "t20", "run", "Run", "need.weak", 30.0),
            (only.NeedId, only.NeedLabel, only.Tier, only.TierId, only.ActionId, only.Label, only.ReasonKey, only.Value));
        Assert.Equal("block_action", Assert.Single(only.Effects).Op);
        Assert.Equal("run", NeedsCore.IsActionBlocked(state, "run", Ctx())!.ActionId);
        Assert.Equal("Run", NeedsCore.IsActionBlocked(state, "Run", Ctx())!.Label);
        Assert.Equal("Run", NeedsCore.IsActionBlocked(state, " run ", Ctx())!.Label);
        Assert.Null(NeedsCore.IsActionBlocked(state, "walk", Ctx()));
        Assert.Null(NeedsCore.IsActionBlocked(state, "", Ctx()));

        var condition = Assert.Single(NeedsCore.ActiveNeedConditions(state));
        Assert.Equal(("hunger", "Weak", 1, "t20"), (condition.NeedId, condition.ConditionId, condition.Tier, condition.TierId));
        state.Values[0].Value = 35;
        Assert.Empty(NeedsCore.ActiveNeedConditions(state));
    }

    [Fact]
    public void Rest_turn_item_and_notes_helpers_match_golden()
    {
        Assert.Equal(1440, NeedsCore.MaxRestMinutes);
        Assert.Equal(new double[] { 0, 0, 5, 1440, 0, 0, 0 },
            new double?[] { 0, -2, 5.9, 2000, null, null, double.NaN }.Select(NeedsCore.NormalizeRestMinutes).ToArray());
        var restList = new[] { new RulesetRestLike { Id = "long", Minutes = 480 }, new RulesetRestLike { Id = "bad", Minutes = -3 } };
        Assert.Equal(480, NeedsCore.RestMinutesForId(restList, "long"));
        Assert.Equal(0, NeedsCore.RestMinutesForId(restList, "long "));
        Assert.Equal(0, NeedsCore.RestMinutesForId(restList, ""));
        Assert.Equal(0, NeedsCore.RestMinutesForId(null, "long"));

        var turn = NeedsCore.CombineTurnRestMinutes(new TurnRestEntry?[]
        {
            new("long", null, 60, "pc", "t1"),
            new(null, "long", 90, "pc", "t1"),
            new("short", null, 15, "bo", "t1"),
            new("long", null, 30, "pc", "t2"),
            new("bad", null, -5, "pc", "t1"),
            null,
        });
        Assert.Equal(90, turn.Minutes);
        Assert.Equal(new[] { ("t1:long", 90.0), ("t1:short", 15.0), ("t2:long", 30.0), ("t1:bad", 0.0) },
            turn.ByRest.Select(p => (p.Key, p.Value)).ToArray());
        Assert.Equal(new[] { ("pc", 90.0), ("bo", 15.0) }, turn.ByActor.Select(p => (p.Key, p.Value)).ToArray());

        var restoreNeed = new ExtendedNeed
        {
            ItemRestores = new[]
            {
                new ItemRestore("ration", null, 25), new ItemRestore(null, "food", 5), new ItemRestore("soup", null, 15),
                new ItemRestore("zero", null, 0), new ItemRestore(null, "food", 2),
            },
        };
        Assert.Equal(32, NeedsCore.ItemRestoreAmount(restoreNeed, new ItemRestoreInput("ration", null, "food", 1)));
        Assert.Equal(0, NeedsCore.ItemRestoreAmount(restoreNeed, new ItemRestoreInput("ration", null, null, 0)));
        Assert.Equal(0, NeedsCore.ItemRestoreAmount(restoreNeed, new ItemRestoreInput(null, null, null, 1)));
        Assert.Equal(3, NeedsCore.ItemRestoreAmount(new ExtendedNeed { ItemRestores = new[] { new ItemRestore("x", null, 3) } },
            new ItemRestoreInput("y", "x")));

        Assert.Equal(700, NeedsCore.SurvivalNotesMax);
        Assert.Equal(250, NeedsCore.FieldLineMax);
        var noteState = new NeedsState
        {
            NeedsList = new[]
            {
                new ExtendedNeed
                {
                    Id = "hunger", Label = "Hunger", Start = 50, Max = 100, DecayPerHour = 6, Warn = 20,
                    Reason = "eat", Response = "go eat", Recover = new[] { "ration" },
                    Tiers = new[]
                    {
                        new NeedTier
                        {
                            At = 30, Id = "weak", RearmAt = 45,
                            Effects = new[]
                            {
                                Eff("condition", id: "Weak", minutes: 15),
                                Eff("block_action", label: "Run", reasonKey: "need.weak"),
                                Eff("set_rate", decayPerHour: 12),
                            },
                        },
                    },
                },
            },
            Values = new List<NeedValue> { new() { Id = "hunger", Value = 22 } },
            FiredTiers = new Dictionary<string, FiredTierRecord?>
            {
                ["hunger"] = new FiredTierRecord { Tier = 0, TierId = "weak", FiredAtMinute = 10 },
            },
            Structures = FullState().Structures,
        };
        var meta = Meta();
        var notes = NeedsCore.FormatSurvivalNotes(noteState, new SurvivalNotesOptions { Meta = meta });
        Assert.Equal(new[]
        {
            "At this location: [\"Hut · pc · 2/2 · durability 50/100 · ok\",\"Shed · bo · 1/2 · durability 30/100\"]",
            "Current pressures and known remedies, not decisions: [\"Hunger · 22 · eat · go eat · ration · effect: condition Weak 15m, block Run (need.weak), decay 12/h\"]",
        }, notes.ToArray());

        Assert.Equal(new[] { "At this location: [\"Hut · pc · 2/2 · durability 50/100 · ok\",\"Shed · bo · 1/2 ·…" },
            NeedsCore.FormatSurvivalNotes(noteState, new SurvivalNotesOptions { Meta = meta, MaxChars = 80 }).ToArray());
        Assert.Equal(new[]
        {
            "At this location: [\"Hut · pc · 2/2 · durability 50/100 · ok\",\"Shed · bo · 1/2 · durability 30/100\"]",
            "Current pressures a…",
        }, NeedsCore.FormatSurvivalNotes(noteState, new SurvivalNotesOptions { Meta = meta, FieldLine = "  FIELD: rain on the roof  ", MaxChars = 120 }).ToArray());
        Assert.Equal(new[] { "At this location: [\"Hut · pc · 2/2 · du…" },
            NeedsCore.FormatSurvivalNotes(noteState, new SurvivalNotesOptions { Meta = meta, MaxChars = 40, FieldLine = "line" }).ToArray());

        var highValue = noteState.Clone();
        highValue.Values![0].Value = 80;
        Assert.Equal(new[] { "At this location: [\"Hut · pc · 2/2 · durability 50/100 · ok\",\"Shed · bo · 1/2 · durability 30/100\"]" },
            NeedsCore.FormatSurvivalNotes(highValue, new SurvivalNotesOptions { Meta = meta }).ToArray());
        var rearmed = noteState.Clone();
        rearmed.Values![0].Value = 50;
        Assert.Single(NeedsCore.FormatSurvivalNotes(rearmed, new SurvivalNotesOptions { Meta = meta }));
        Assert.Empty(NeedsCore.FormatSurvivalNotes(new NeedsState
        {
            NeedsList = new[] { new ExtendedNeed { Id = "h", Label = "H", Start = 5, Max = 100, DecayPerHour = 1, Warn = 90 } },
            Values = new List<NeedValue> { new() { Id = "h", Value = 95 } },
        }, new SurvivalNotesOptions { Meta = meta }));
    }

    [Fact]
    public void Configure_survival_and_set_need_value_validate_and_rearm()
    {
        var state = FullState();
        var configured = NeedsCore.ConfigureSurvivalState(state, new ConfigureSurvivalPatch
        {
            Needs = new[]
            {
                new ExtendedNeed
                {
                    Id = "a", Label = "A", Start = 10, Max = 20, Warn = 5,
                    Tiers = new[] { new NeedTier { At = 5, Effects = Array.Empty<NeedTierEffect?>() } },
                },
            },
            Paused = true,
            Tags = new Dictionary<string, List<string>> { ["t"] = new List<string> { "v" } },
            Gates = Array.Empty<SurvivalGate?>(),
            FiredTiers = new Dictionary<string, FiredTierRecord?> { ["a"] = new FiredTierRecord { Tier = 0, FiredAtMinute = 1 } },
        });
        Assert.True(configured.Ok);
        Assert.True(configured.State!.Paused);
        Assert.Equal("a", Assert.Single(configured.State.NeedsList!).Id);
        Assert.Equal(3, configured.State.Values!.Count); // original values kept
        Assert.Equal("v", configured.State.Tags!["t"][0]);
        Assert.Empty(configured.State.Gates!);
        Assert.Equal(1, configured.State.FiredTiers!["a"]!.FiredAtMinute);

        Assert.Equal("duplicate_need", NeedsCore.ConfigureSurvivalState(state, new ConfigureSurvivalPatch
        {
            Needs = new[] { new ExtendedNeed { Id = "a", Label = "A" }, new ExtendedNeed { Id = "a", Label = "B" } },
        }).Code);
        Assert.Equal("invalid_need", NeedsCore.ConfigureSurvivalState(state, new ConfigureSurvivalPatch { Needs = new[] { new ExtendedNeed { Id = "", Label = "A" } } }).Code);
        Assert.Equal("invalid_need", NeedsCore.ConfigureSurvivalState(state, new ConfigureSurvivalPatch { Needs = new[] { new ExtendedNeed { Id = "a", Label = "A", Max = 10, Start = 11 } } }).Code);
        Assert.Equal("invalid_need", NeedsCore.ConfigureSurvivalState(state, new ConfigureSurvivalPatch { Needs = new[] { new ExtendedNeed { Id = "a", Label = "A", Max = 10, Warn = 11 } } }).Code);
        Assert.Equal("invalid_need", NeedsCore.ConfigureSurvivalState(state, new ConfigureSurvivalPatch
        {
            Needs = new[] { new ExtendedNeed { Id = "a", Label = "A", Tiers = new[] { new NeedTier { At = double.NaN, Effects = Array.Empty<NeedTierEffect?>() } } } },
        }).Code);
        Assert.Equal("invalid_patch", NeedsCore.ConfigureSurvivalState(state, null).Code);

        var keep = NeedsCore.ConfigureSurvivalState(state, new ConfigureSurvivalPatch
        {
            Paused = false,
            Tags = new Dictionary<string, List<string>> { ["z"] = new List<string> { "1" } },
        });
        Assert.True(keep.Ok);
        Assert.Equal(3, keep.State!.NeedsList!.Count);
        Assert.False(keep.State.Paused);
        Assert.Equal(new[] { "z" }, keep.State.Tags!.Keys.ToArray());

        var setHigh = NeedsCore.SetNeedValue(state, "hunger", 120);
        Assert.True(setHigh.Ok);
        Assert.Equal(100, setHigh.State!.Values!.First(v => v.Id == "hunger").Value);
        Assert.Equal("unknown_need", NeedsCore.SetNeedValue(state, "nope", 5).Code);
        Assert.Equal("invalid_value", NeedsCore.SetNeedValue(state, "hunger", double.NaN).Code);
        var setLow = NeedsCore.SetNeedValue(state, "hunger", -3);
        Assert.Equal(0, setLow.State!.Values!.First(v => v.Id == "hunger").Value);

        var firedState = MinState();
        firedState.Values = new List<NeedValue> { new() { Id = "hunger", Value = 25 }, new() { Id = "warmth", Value = 80 } };
        firedState.FiredTiers = new Dictionary<string, FiredTierRecord?> { ["hunger"] = new FiredTierRecord { Tier = 0, TierId = "t20", FiredAtMinute = 0 } };
        // tier index 0 resolves to t40 (rearmAt 45): 35 stays fired, 50 rearms.
        var stillFired = NeedsCore.SetNeedValue(firedState, "hunger", 35);
        Assert.True(stillFired.Ok);
        Assert.Single(stillFired.State!.FiredTiers!);
        Assert.Equal(35, stillFired.State.Values!.First(v => v.Id == "hunger").Value);

        var rearmed = NeedsCore.SetNeedValue(firedState, "hunger", 50);
        Assert.True(rearmed.Ok);
        Assert.Empty(rearmed.State!.FiredTiers!);
        Assert.Equal(50, rearmed.State.Values!.First(v => v.Id == "hunger").Value);

        var kept = NeedsCore.SetNeedValue(firedState, "hunger", 20);
        Assert.Single(kept.State!.FiredTiers!);
        Assert.Equal(20, kept.State.Values!.First(v => v.Id == "hunger").Value);
    }
}
