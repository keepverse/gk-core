using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-1 parity with snapshot <c>shared/features/ext/grid.ts</c> and
/// <c>shared/features/ext/natural.ts</c>. Golden vectors executed from snapshot TS
/// under Node 25 (U3; snapshot has no tests).
/// </summary>
public class NaturalLawAndGridTests
{
    static GridSlotSpec Spec(string id, string label, IReadOnlyDictionary<string, int>? accepts = null, int max = 1) =>
        new(id, label, accepts, max);

    static Dictionary<string, int> Bag(params (string Key, int Value)[] pairs)
    {
        var bag = new Dictionary<string, int>();
        foreach (var pair in pairs) bag[pair.Key] = pair.Value;
        return bag;
    }

    static GridOutcome Outcome(Dictionary<string, int> when, params JsonObject[] effect) => new(when, effect);

    static GridVerb HookGrid()
    {
        var effects = new[]
        {
            new JsonObject { ["kind"] = "damage", ["amount"] = 5 },
            new JsonObject { ["kind"] = "sunder" },
            new JsonObject { ["kind"] = "flail" },
        };
        return new GridVerb("strike", new[]
        {
            Spec("tool", "Weapon", Bag(("blade", 2)), 2),
            Spec("target", "Target", Bag(("body", 1))),
        }, new[]
        {
            Outcome(Bag(("blade", 2), ("body", 1)), effects[0]),
            Outcome(Bag(("blade", 3)), effects[1]),
            Outcome(Bag(), effects[2]),
        });
    }

    [Fact]
    public void Grid_slot_verdicts_combine_outcome_and_cost_match_golden()
    {
        var verdicts = new[]
        {
            GridVerbs.SlotVerdict(Spec("tool", "Tool"), Array.Empty<IReadOnlyDictionary<string, int>>()),
            GridVerbs.SlotVerdict(Spec("tool", "Tool", Bag(("blade", 1))), new[] { Bag(("blade", 1)) }),
            GridVerbs.SlotVerdict(Spec("tool", "Tool", Bag(("blade", 1), ("fire", 2))), new[] { Bag(("blade", 1)) }),
            GridVerbs.SlotVerdict(Spec("tool", "Tool", Bag(("blade", 1))), new[] { Bag(("fire", 2)) }),
            GridVerbs.SlotVerdict(Spec("company", "Company", Bag(("ally", 1)), 2), new[] { Bag(("ally", 1)), Bag(("ally", 1)), Bag(("ally", 1)) }),
            GridVerbs.SlotVerdict(Spec("cost", "Cost", Bag(("coin", 2)), 1), new[] { Bag(("coin", 1)), Bag(("coin", 1)) }),
            GridVerbs.SlotVerdict(Spec("target", "Target", Bag(("coin", 2)), 2), new[] { Bag(("coin", 1)), Bag(("coin", 1)) }),
            GridVerbs.SlotVerdict(Spec("tool", "Tool", Bag()), Array.Empty<IReadOnlyDictionary<string, int>>()),
        };
        Assert.Equal(new[]
        {
            new SlotVerdict("open"),
            new SlotVerdict("open"),
            new SlotVerdict("closed", "fire", "needs Tool"),
            new SlotVerdict("closed", "blade", "needs Tool"),
            new SlotVerdict("closed", "ally", "too many cards"),
            new SlotVerdict("closed", "coin", "too many cards"),
            new SlotVerdict("open"),
            new SlotVerdict("open"),
        }, verdicts);

        var combined = GridVerbs.CombineAspects(new[]
        {
            Bag(("blade", 1), ("fire", 2)), Bag(("blade", 2), ("light", 1)), new Dictionary<string, int>(),
        });
        Assert.Equal(new[] { ("blade", 3), ("fire", 2), ("light", 1) }, combined.Select(p => (p.Key, p.Value)).ToArray());

        var grid = HookGrid();
        Assert.Equal("damage", GridVerbs.OutcomeForAspect(grid, Bag(("blade", 2), ("body", 1)))!.Effect[0]["kind"]!.GetValue<string>());
        Assert.Equal("sunder", GridVerbs.OutcomeForAspect(grid, Bag(("blade", 3)))!.Effect[0]["kind"]!.GetValue<string>());
        Assert.Equal("flail", GridVerbs.OutcomeForAspect(grid, Bag(("blade", 1)))!.Effect[0]["kind"]!.GetValue<string>());

        Assert.Equal(0, GridVerbs.MaxSlotCost(Array.Empty<GridSlotSpec>()));
        Assert.Equal(3, GridVerbs.MaxSlotCost(grid.Slots));
        Assert.Equal(4, GridVerbs.MaxSlotCost(new[] { Spec("a", "A", null, 2), Spec("b", "B", null, 2) }));
    }

    [Fact]
    public void Grid_issues_client_view_and_coverage_match_golden()
    {
        var grid = HookGrid();
        Assert.Empty(GridVerbs.GridIssues(new[] { grid }));

        var emptyVerbBad = new GridVerb("", new[]
        {
            Spec("tool", "T"), Spec("tool", "T2"), Spec("tool", "T3"), Spec("tool", "T4"),
        }, new[] { Outcome(Bag(("a", 1))) });
        Assert.Equal(new[] { "grid verb requires verb", ": slots > 3", ": max slot cost > 3", ": empty outcome" },
            GridVerbs.GridIssues(new[] { emptyVerbBad }).ToArray());

        var badGrid = new GridVerb("bad", new[] { Spec("nope", "X", Bag(("secret", 1)), 2) }, Array.Empty<GridOutcome>());
        Assert.Equal(new[] { "bad: unknown slot nope" },
            GridVerbs.GridIssues(new[] { badGrid }, new[] { new GridPlaceObject(Bag(("secret", 2))) }).ToArray());
        Assert.Equal(new[] { "bad: unknown slot nope", "bad: slot nope accepts no object in this place" },
            GridVerbs.GridIssues(new[] { badGrid }, new[] { new GridPlaceObject(Bag()) }).ToArray());
        Assert.Empty(GridVerbs.GridIssues(new[] { grid }, new[] { new GridPlaceObject(Bag(("blade", 2), ("body", 1))) }));
        Assert.Empty(GridVerbs.GridIssues(new[] { new GridVerb("dead",
            Array.Empty<GridSlotSpec>(),
            new[] { Outcome(Bag(("a", 1)), new JsonObject { ["kind"] = "x" }) }) }));

        var full = GridVerbs.ViewForClient(grid, new HashSet<string> { "blade", "body" });
        Assert.Equal("strike", full.Verb);
        Assert.Equal(new[] { new GridClientSlot("tool", "Weapon", false), new GridClientSlot("target", "Target", false) }, full.Slots);
        var partial = GridVerbs.ViewForClient(grid, new HashSet<string> { "blade" });
        Assert.Equal(new GridClientSlot("target", "something you cannot quite name", true), partial.Slots[1]);
        var plain = GridVerbs.ViewForClient(new GridVerb("plain", new[] { Spec("cost", "Cost") }, Array.Empty<GridOutcome>()), new HashSet<string>());
        Assert.Equal(new GridClientSlot("cost", "Cost", false), Assert.Single(plain.Slots));

        Assert.Empty(GridVerbs.OutcomeCoverageIssues(new[] { grid },
            new[] { Bag(("blade", 2), ("body", 1)), Bag(("blade", 3)), Bag(("blade", 1)) }));
        Assert.Empty(GridVerbs.OutcomeCoverageIssues(new[] { grid }, new[] { Bag(("blade", 1)) }));
        Assert.Equal(new[] { "none: no outcomes" },
            GridVerbs.OutcomeCoverageIssues(new[] { new GridVerb("none", Array.Empty<GridSlotSpec>(), Array.Empty<GridOutcome>()) }, Array.Empty<IReadOnlyDictionary<string, int>>()).ToArray());
        Assert.Empty(GridVerbs.OutcomeCoverageIssues(new[] { new GridVerb("wild", Array.Empty<GridSlotSpec>(), new[] { Outcome(Bag(), new JsonObject { ["kind"] = "x" }) }) }, Array.Empty<IReadOnlyDictionary<string, int>>()));
        Assert.Empty(GridVerbs.OutcomeCoverageIssues(new[] { new GridVerb("dead", Array.Empty<GridSlotSpec>(), new[] { Outcome(Bag(("a", 1)), new JsonObject { ["kind"] = "x" }) }) }, new[] { Bag(("a", 2)), Bag(("a", 0)) }));
    }

    static NaturalDay Day(string place = "p1", double day = 10, double dry = 0, double cold = 0, double wet = 0,
        double hardship = 0, bool woeful = false) => new(place, day, dry, cold, wet, hardship, woeful);

    static WoeWatch Watch(string id = "w1", string place = "p1", string kind = "drought", double since = 1,
        double charge = 0, double threshold = 60, string? held = null) => new()
    {
        Id = id, PlaceId = place, Kind = kind, SinceDay = since, Charge = charge, Threshold = threshold, Held = held,
    };

    static WoeEntry Entry(string id, string place, string kind, double day, string watchId = "x", string severity = "short", double? until = null) => new()
    {
        Id = id, PlaceId = place, Kind = kind, Day = day, WatchId = watchId, Severity = severity, UntilDay = until,
    };

    [Fact]
    public void Woe_build_up_rates_charge_and_verdicts_match_golden()
    {
        Assert.Equal(21, NaturalLaw.Rule("drought").Typical);
        Assert.Equal(50, NaturalLaw.Rule("quake").Threshold);
        Assert.Equal(60, NaturalLaw.Rule("sickness").Threshold);
        var kinds = new[] { "drought", "flood", "sickness", "wildfire", "blight", "quake" };
        Assert.Equal(new[] { 5.0, 20.0, 3.0, 18.0, 8.0, 50.0 },
            kinds.Select(k => NaturalLaw.WoeRate(k, 14, 2, 50)).ToArray());
        Assert.Equal(28, NaturalLaw.WoeCharge("drought", 3.7, 10.9, 7, 0, 0));
        Assert.Equal(0, NaturalLaw.WoeCharge("quake", 1, 1, 0, 0, 0));

        Assert.Equal(new WoeVerdictResult("keep"), NaturalLaw.WoeVerdict(Watch(held: "no-sense"), Day()));
        Assert.Equal(new WoeVerdictResult("ended", null, "window"), NaturalLaw.WoeVerdict(Watch(), Day(day: 42, dry: 14)));
        Assert.Equal(new WoeVerdictResult("struck", 70), NaturalLaw.WoeVerdict(Watch(), Day(day: 15, dry: 14)));
        Assert.Equal(new WoeVerdictResult("keep"), NaturalLaw.WoeVerdict(Watch(), Day(day: 10, dry: 14)));
        Assert.Equal(new WoeVerdictResult("struck", 100), NaturalLaw.WoeVerdict(Watch(kind: "quake"), Day(day: 4)));
    }

    [Fact]
    public void Hardship_and_closed_form_day_and_floor_match_golden()
    {
        var hardness = new List<double>();
        foreach (var cap in new double[] { 0, 100, 25 })
            foreach (var rem in new double[] { 0, 50, 100 })
                hardness.Add(NaturalLaw.NaturalHardship(rem, cap, 2, 15));
        Assert.Equal(new double[] { 50, 50, 50, 90, 70, 50, 90, 50, 50 }, hardness.ToArray());
        Assert.Equal(new double[] { 40, 100, 55 },
            new[]
            {
                NaturalLaw.NaturalHardship(0, 100, 0, 0),
                NaturalLaw.NaturalHardship(0, 100, 5, 50),
                NaturalLaw.NaturalHardship(-5, 100, 1, -3),
            }.ToArray());

        Func<double, int, NaturalWeather> Seq(Dictionary<int, (string Type, double Temp)[]> rows) => (d, slot) =>
        {
            if (!rows.TryGetValue((int)d, out var row)) return new NaturalWeather("clear", 20);
            var w = row[slot % row.Length];
            return new NaturalWeather(w.Type, w.Temp);
        };

        var noRain = NaturalLaw.ComputeDay(5, "p1", Seq(new Dictionary<int, (string, double)[]>
        {
            [5] = new[] { ("clear", 20.0) }, [4] = new[] { ("clear", 20.0) }, [3] = new[] { ("clear", 20.0) },
            [2] = new[] { ("snow", -4.0) }, [1] = new[] { ("clear", 5.0) },
        }), new[] { Entry("e1", "p1", "flood", 4, until: 5), Entry("e2", "p2", "flood", 4) }, 0, 100);
        Assert.Equal(new NaturalDay("p1", 5, 3, 0, 0, 55, true), noRain);

        var rain = NaturalLaw.ComputeDay(3, "p1", Seq(new Dictionary<int, (string, double)[]>
        {
            [3] = new[] { ("rain", 12.0), ("storm", 15.0), ("clear", 10.0), ("snow", -6.0) },
            [2] = new[] { ("clear", 3.0) }, [1] = new[] { ("clear", 9.0) },
        }), Array.Empty<WoeEntry>(), 80, 100);
        Assert.Equal(new NaturalDay("p1", 3, 0, 3, 3, 8, false), rain);

        var floor = NaturalLaw.ComputeDay(0, "p1", Seq(new Dictionary<int, (string, double)[]>()), Array.Empty<WoeEntry>(), 100, 100);
        Assert.Equal(new NaturalDay("p1", 1, 1, 0, 0, 0, false), floor);
    }

    [Fact]
    public void Advance_woe_travel_forecast_notes_and_ledger_fold_match_golden()
    {
        var days = new[]
        {
            Day("p1", 10, 4, 0, 0, 60),
            Day("p2", 10, 3, 0, 3, 10),
            Day("p3", 10, 0, 0, 2, 49),
            Day("p1", 9, 4),
        };
        var watches = new[]
        {
            Watch(id: "w-strike", kind: "drought", since: 1, threshold: 60),
            Watch(id: "w-hard", kind: "quake", since: 1),
            Watch(id: "w-end", kind: "flood", since: 1),
            Watch(id: "w-missing", place: "p9", kind: "drought", since: 1),
        };
        var woe = new[]
        {
            Entry("old1", "p1", "drought", 1, until: 9),
            Entry("old2", "p1", "wildfire", 4, until: 5),
            Entry("old3", "p2", "flood", 4, "x", "hard", until: 9),
        };
        var advance = NaturalLaw.AdvanceWoe(10, days, watches, woe, "p1");
        Assert.Equal(new[] { "w-strike", "w-missing", "watch:p1:sickness:10" }, advance.Watches.Select(w => w.Id).ToArray());
        Assert.Equal(27, advance.Watches[0].Charge);
        Assert.Equal(("p9", 0.0), (advance.Watches[1].PlaceId, advance.Watches[1].Charge));
        Assert.Empty(advance.Struck);
        Assert.Equal(new[] { "watch:p1:sickness:10" }, advance.Raised.Select(w => w.Id).ToArray());
        Assert.Equal(new[] { "w-hard", "w-end" }, advance.Ended.ToArray());
        Assert.Equal(new[] { "old1", "old3" }, advance.Eased.ToArray());
        Assert.Equal((60.0, 10.0, 0.0), (advance.Raised[0].Threshold, advance.Raised[0].SinceDay, advance.Raised[0].Charge));

        var allPlaces = NaturalLaw.AdvanceWoe(10, new[] { Day("p2", 10, 4, 0, 3, 60) }, Array.Empty<WoeWatch>(), Array.Empty<WoeEntry>());
        Assert.Equal(new[] { "watch:p2:drought:10", "watch:p2:flood:10", "watch:p2:sickness:10" },
            allPlaces.Raised.Select(w => w.Id).ToArray());
        Assert.Equal(new[] { 60.0, 60.0, 60.0 }, allPlaces.Watches.Select(w => w.Threshold).ToArray());
        Assert.Empty(allPlaces.Struck);
        Assert.Empty(allPlaces.Ended);
        Assert.Empty(allPlaces.Eased);

        Assert.Equal(new TravelDaysResult(3, "normal"), NaturalLaw.TravelDaysFor(3, "spring", 0, 0));
        Assert.Equal(new TravelDaysResult(6, "wet roads, cold, winter"), NaturalLaw.TravelDaysFor(3, "winter", 2, 2));
        Assert.Equal(new TravelDaysResult(3, "heavy load"), NaturalLaw.TravelDaysFor(2.2, "spring", 1, 1, "pack"));
        Assert.Equal(new TravelDaysResult(4, "wounded"), NaturalLaw.TravelDaysFor(2.2, "summer", 0, 1, "wounded"));
        Assert.Equal(new TravelDaysResult(1, "normal"), NaturalLaw.TravelDaysFor(-3, "spring", 0, 0));
        Assert.Equal(new TravelDaysResult(1, "normal"), NaturalLaw.TravelDaysFor(0.4, "spring", 0, 0));

        Assert.Equal(new WoeForecastRangeResult(14, 21), NaturalLaw.WoeForecastRange("drought"));
        Assert.Equal(new WoeForecastRangeResult(3, 7), NaturalLaw.WoeForecastRange("flood"));
        Assert.Equal(new WoeForecastRangeResult(10, 13), NaturalLaw.WoeForecastRange("blight"));
        Assert.Equal(new WoeForecastRangeResult(1, 3), NaturalLaw.WoeForecastRange("quake"));

        var active = Day("p1", 10, 4, 0, 0, 60, true);
        Assert.Equal("LAND (engine): p1 — dry 4 days; hardship 60; woe active", NaturalLaw.NaturalNotes(active));
        Assert.Equal("", NaturalLaw.NaturalNotes(active, Day("p1", 9, 4, 0, 0, 60, true)));
        Assert.Equal("LAND (engine): p1 — dry 4 days; hardship 60; woe active",
            NaturalLaw.NaturalNotes(active, Day("p1", 9, 3, 0, 0, 60, true)));
        Assert.Equal("LAND (engine): ", NaturalLaw.NaturalNotes(Day("p1", 10, 0, 0, 0, 10, false)));
        Assert.Equal("LAND (engine): p1 — dry 90 days; hardship 100; woe active",
            NaturalLaw.NaturalNotes(Day("p1", 10, 90, 0, 0, 100, true)));

        WoeLedgerEvent WatchEvent(string id, double ordinal, WoeWatch watch) =>
            new(id, ordinal, "natural.watch", new JsonObject { ["watch"] = WatchJson(watch) });
        var events = new[]
        {
            WatchEvent("ev3", 2, Watch("w2", kind: "flood", threshold: 60)),
            WatchEvent("ev2", 1, Watch("w1")),
            WatchEvent("ev1", 0, Watch("w0", kind: "quake")),
            new WoeLedgerEvent("ev4", 3, "natural.struck", new JsonObject
            {
                ["entry"] = EntryJson(Entry("e1", "p1", "quake", 10, "w0", "hard", 24)),
            }),
            new WoeLedgerEvent("ev4", 4, "natural.watch_ended", new JsonObject { ["watchId"] = "w1" }),
            new WoeLedgerEvent("ev5", 4, "natural.watch_ended", new JsonObject { ["watchId"] = "w1" }),
            new WoeLedgerEvent("ev6", 5, "other", new JsonObject()),
            new WoeLedgerEvent("ev7", 6, "natural.struck", new JsonObject
            {
                ["entry"] = EntryJson(Entry("e2", "p2", "flood", 11, "w2", "short", null)),
            }),
        };
        var folded = NaturalLaw.FoldWoeLedger(events);
        Assert.Empty(folded.Watches);
        Assert.Equal(new[] { ("e1", 10.0, (double?)24), ("e2", 11.0, (double?)null) },
            folded.Woe.Select(e => (e.Id, e.Day, e.UntilDay)).ToArray());

        var sorted = NaturalLaw.FoldWoeLedger(new[]
        {
            WatchEvent("a", 1, Watch("w2", kind: "flood")), WatchEvent("b", 0, Watch("w1")),
        });
        Assert.Equal(new[] { "w1", "w2" }, sorted.Watches.Select(w => w.Id).ToArray());
    }

    static JsonObject WatchJson(WoeWatch watch) => new()
    {
        ["id"] = watch.Id, ["placeId"] = watch.PlaceId, ["kind"] = watch.Kind, ["sinceDay"] = watch.SinceDay,
        ["charge"] = watch.Charge, ["threshold"] = watch.Threshold,
    };

    static JsonObject EntryJson(WoeEntry entry)
    {
        var obj = new JsonObject
        {
            ["id"] = entry.Id, ["placeId"] = entry.PlaceId, ["kind"] = entry.Kind, ["day"] = entry.Day,
            ["watchId"] = entry.WatchId, ["severity"] = entry.Severity,
        };
        if (entry.UntilDay is double until) obj["untilDay"] = until;
        return obj;
    }
}
