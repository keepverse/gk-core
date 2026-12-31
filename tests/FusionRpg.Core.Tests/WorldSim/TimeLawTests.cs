using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-2b parity with snapshot <c>shared/features/ext/time-law.ts</c> (jump caps,
/// advance window, tick cost, absence quote). Golden vectors executed from snapshot TS
/// under Node 25 (U3).
/// </summary>
public class TimeLawTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    static JsonObject Meta() => Obj("{\"gameMap\":{\"partyPosition\":\"gate\"},\"gameWeather\":{\"type\":\"rain\",\"temperature\":4}}");

    static NeedsState Water(double value, bool paused = false) => new()
    {
        NeedsList = new[] { new ExtendedNeed { Id = "water", Label = "Water", Start = 100, Max = 100, DecayPerHour = 2 } },
        Values = new List<NeedValue> { new() { Id = "water", Value = value } },
        Paused = paused,
    };

    static JumpContext BaseCtx() => new() { Needs = Water(100), Meta = Meta(), HolderAlive = true, HolderFresh = false };

    static TickCost Cost() => TimeLaw.CreateTickCost(3.9, new[]
    {
        new KeyValuePair<string, TickPeriod>("sim", new TickPeriod(2, 60)),
        new KeyValuePair<string, TickPeriod>("check", new TickPeriod(1, 30)),
        new KeyValuePair<string, TickPeriod>("weird", new TickPeriod(3, 0)),
        new KeyValuePair<string, TickPeriod>("fast", new TickPeriod(4, 7)),
    });

    [Fact]
    public void Survival_limit_and_days_use_need_depletion_over_world_gap_cap()
    {
        Assert.Equal(new NeedsDepletion("water", "Water", 3000), TimeLaw.SurvivalLimit(Water(100), Meta()));
        Assert.Equal(new NeedsDepletion("water", "Water", 0), TimeLaw.SurvivalLimit(Water(0), Meta()));
        Assert.Null(TimeLaw.SurvivalLimit(Water(100, paused: true), Meta()));
        Assert.Null(TimeLaw.SurvivalLimit(new NeedsState { NeedsList = Array.Empty<ExtendedNeed>() }, Meta()));
        Assert.Null(TimeLaw.SurvivalLimit(null, Meta()));

        var noMax = new NeedsState
        {
            NeedsList = new[] { new ExtendedNeed { Id = "water", Label = "W", Start = 100, DecayPerHour = 4 } },
            Values = new List<NeedValue> { new() { Id = "water", Value = 100 } },
        };
        Assert.Equal(new NeedsDepletion("water", "W", 1500), TimeLaw.SurvivalLimit(noMax, Meta()));

        var two = new NeedsState
        {
            NeedsList = new[]
            {
                new ExtendedNeed { Id = "a", Label = "a", Start = 10, DecayPerHour = 30 },
                new ExtendedNeed { Id = "b", Label = "b", Start = 50, DecayPerHour = 10 },
            },
            Values = new List<NeedValue>(),
            Paused = false,
        };
        Assert.Equal(new NeedsDepletion("a", "a", 20), TimeLaw.SurvivalLimit(two, Meta()));

        var z = new NeedsState
        {
            NeedsList = new[]
            {
                new ExtendedNeed { Id = "", Start = 1, DecayPerHour = 5 }, null,
                new ExtendedNeed { Id = "z", Label = "Z", Start = 30, DecayPerHour = 30 },
            },
            Values = new List<NeedValue> { new() { Id = "z", Value = 30 }, new() { Id = "z", Value = 99 } },
        };
        Assert.Equal(new NeedsDepletion("z", "Z", 60), TimeLaw.SurvivalLimit(z, Meta()));

        Assert.Equal(2, TimeLaw.SurvivableDays(Water(100), Meta()));
        var noMaxState = new NeedsState
        {
            NeedsList = new[] { new ExtendedNeed { Id = "w", Start = 100, DecayPerHour = 4 } },
            Values = new List<NeedValue> { new() { Id = "w", Value = 100 } },
        };
        Assert.Equal(1, TimeLaw.SurvivableDays(noMaxState, Meta()));
        Assert.Equal(3650, TimeLaw.SurvivableDays(new NeedsState { NeedsList = Array.Empty<ExtendedNeed>() }, Meta()));
        Assert.Equal(3650, TimeLaw.SurvivableDays(null, Meta()));
    }

    [Fact]
    public void Max_jump_accepted_days_and_jump_minutes_match_golden()
    {
        var ctx = BaseCtx();
        Assert.Equal(2, TimeLaw.MaxJumpDays(ctx));
        Assert.Equal(3650, TimeLaw.MaxJumpDays(ctx with { HolderFresh = true }));
        Assert.Equal(3650, TimeLaw.MaxJumpDays(ctx with { HolderAlive = false }));
        Assert.Equal(3, TimeLaw.MaxJumpDays(ctx with { HolderFresh = true, WorldGapCap = 3.9 }));
        Assert.Equal(3650, TimeLaw.MaxJumpDays(ctx with { HolderFresh = true, WorldGapCap = -5 }));
        Assert.Equal(2, TimeLaw.MaxJumpDays(ctx with { WorldGapCap = double.NaN }));
        var huge = new NeedsState
        {
            NeedsList = new[] { new ExtendedNeed { Id = "w", Start = 1e9, DecayPerHour = 1 } },
            Values = new List<NeedValue> { new() { Id = "w", Value = 1e9 } },
        };
        Assert.Equal(7, TimeLaw.MaxJumpDays(ctx with { Needs = huge }));
        Assert.Equal(0, TimeLaw.MaxJumpDays(ctx with { Needs = Water(0), WorldGapCap = 20 }));
        Assert.Equal(7, TimeLaw.MaxJumpDays(ctx with { Needs = null, WorldGapCap = 20 }));

        Assert.Equal(2, TimeLaw.AcceptedDays(ctx, 2.5));
        Assert.Equal(2, TimeLaw.AcceptedDays(ctx, 9));
        Assert.Equal(0, TimeLaw.AcceptedDays(ctx, -1));
        Assert.Equal(0, TimeLaw.AcceptedDays(ctx, double.NaN));
        Assert.Equal(10, TimeLaw.AcceptedDays(ctx with { HolderFresh = true, WorldGapCap = 10 }, 10.4));

        var win5 = new AdvanceWindowResult("ticked", 5, "survivable", 0, 0);
        var win3 = win5 with { Days = 3 };
        Assert.Equal(4320, TimeLaw.JumpMinutes(win5, 3));
        Assert.Equal(4320, TimeLaw.JumpMinutes(win3, 7.4));
        Assert.Equal(0, TimeLaw.JumpMinutes(win5, -2));
        Assert.Equal(0, TimeLaw.JumpMinutes(win5, double.NaN));
    }

    [Fact]
    public void Tick_cost_window_caps_and_format_match_golden()
    {
        var cost = Cost();
        Assert.Equal(3, cost.StepsBudget);
        Assert.Equal(365, cost.MaxAdvanceDays);
        Assert.Equal(new double[] { 277, 48, 253 }, new IReadOnlyList<string>[]
        {
            Array.Empty<string>(), new[] { "check" }, new[] { "check", "fast" },
        }.Select(cost.TicksPerDay).ToArray());
        var offsetsAll = cost.TickOffsets(Array.Empty<string>());
        Assert.Equal(new double[] { 0, 0, 0, 7, 14 }, offsetsAll.Take(5).ToArray());
        Assert.Equal(new double[] { 0, 0, 30, 60, 60 }, cost.TickOffsets(new[] { "check", "sim" }).Take(5).ToArray());
        Assert.Equal(206, cost.TickOffsets(new[] { "fast" }).Count);
        Assert.Equal(48, cost.TicksIn(1.5, new[] { "check" }));
        Assert.Equal(0, cost.TicksIn(-1, Array.Empty<string>()));
        Assert.Equal(48, cost.TicksIn(2.9, new[] { "weird", "sim" }));

        var ctx = BaseCtx();
        (string, double, string, double, double) Row(AdvanceWindowResult w) => (w.Kind, w.Days, w.Cap, w.FromMinute, w.Ticks);
        Assert.Equal(("ticked", 2.0, "survivable", 100.0, 554.0), Row(TimeLaw.AdvanceWindow(ctx, 100.4, cost)));
        Assert.Equal(("folded", 10.0, "world-gap", 0.0, 0.0), Row(TimeLaw.AdvanceWindow(ctx with { HolderFresh = true, WorldGapCap = 10 }, -3, cost)));
        var huge = new NeedsState
        {
            NeedsList = new[] { new ExtendedNeed { Id = "w", Start = 1e9, DecayPerHour = 1 } },
            Values = new List<NeedValue> { new() { Id = "w", Value = 1e9 } },
        };
        Assert.Equal(("ticked", 7.0, "narrative", 0.0, 1939.0), Row(TimeLaw.AdvanceWindow(ctx with { Needs = huge, WorldGapCap = 100 }, 0, cost)));
        Assert.Equal(("ticked", 2.0, "survivable", 0.0, 554.0), Row(TimeLaw.AdvanceWindow(ctx with { WorldGapCap = 999 }, 0, cost)));
        Assert.Equal(("ticked", 7.0, "narrative", 5.0, 336.0), Row(TimeLaw.AdvanceWindow(ctx with { Needs = null, WorldGapCap = 100 }, 5, cost, new[] { "check" })));
        Assert.Equal(("ticked", 0.0, "survivable", 5.0, 0.0), Row(TimeLaw.AdvanceWindow(ctx with { Needs = Water(20), WorldGapCap = 100 }, 5, cost, new[] { "sim" })));

        Assert.Equal("[time: at most 2 days]", TimeLaw.FormatTimeWindow(TimeLaw.AdvanceWindow(ctx, 0, cost)));
        Assert.Equal("[time: at most 3 days]", TimeLaw.FormatTimeWindow(TimeLaw.AdvanceWindow(ctx with { HolderFresh = true, WorldGapCap = 3.6 }, 0, cost)));

        Assert.Equal("time capped at 2 days (asked 10, accepted 2)", TimeLaw.FormatTimeRefusal(TimeLaw.AdvanceWindow(ctx, 0, cost), 9.6));
        Assert.Equal("time capped at 3650 days (asked 100, accepted 100)", TimeLaw.FormatTimeRefusal(new AdvanceWindowResult("ticked", 3650, "survivable", 0, 0), 100));
        Assert.Equal("time capped at 3 days (asked 0, accepted 0)", TimeLaw.FormatTimeRefusal(new AdvanceWindowResult("ticked", 3, "survivable", 0, 0), double.NaN));

        Assert.Equal(("ticked", 2.0, "survivable", 2500.0, 554.0),
            Row(TimeLaw.TimeWindowFromState(Water(100), 2500, new JumpContext(HolderAlive: true, HolderFresh: false), cost)));
        Assert.Equal(("ticked", 7.0, "narrative", 2500.0, 336.0),
            Row(TimeLaw.TimeWindowFromState(Water(100), 2500,
                new JumpContext(Needs: huge, HolderAlive: true, HolderFresh: false, WorldGapCap: 100), cost, new[] { "check" })));
    }

    [Fact]
    public void Quote_absence_and_quotes_match_golden()
    {
        var items = JsonNode.Parse("""
        ["ration",{"name":"ration","count":"2"},{"name":"ration","quantity":3.9},{"name":"soup","count":2},null,5]
        """);
        var baseInput = new AbsenceQuoteInput(
            5, 100, items, "keeper-1",
            new[] { new AbsenceTask("t1", "one"), new AbsenceTask("t2", "two", "pc"), new AbsenceTask("t3", "three") },
            20, 5.5,
            new[] { new ItemPerDayRate("ration", 2), new ItemPerDayRate("soup", 1), new ItemPerDayRate("none", 0) });

        var offer = TimeLaw.QuoteAbsence(baseInput);
        Assert.Equal(5, offer.Days);
        Assert.Equal(11, offer.Provisions.Coin);
        Assert.Equal(new[] { "ration x4", "soup x2" }, offer.Provisions.Items.ToArray());
        Assert.Equal("keeper-1", offer.Keeper);
        Assert.Equal(new[] { "t1", "t2" }, offer.Tasks.Select(t => t.Id).ToArray());
        Assert.Equal("pc", offer.Tasks[1].AssigneeId);
        Assert.False(offer.Affordable);
        Assert.Equal(2, offer.MaxAffordableDays);
        Assert.Equal("only 2 days affordable", offer.Reason);

        var thirty = TimeLaw.QuoteAbsence(baseInput with { Days = 30 });
        Assert.Equal(30, thirty.Days);
        Assert.Equal(11, thirty.Provisions.Coin);
        Assert.Equal(new[] { "ration x4", "soup x2" }, thirty.Provisions.Items.ToArray());
        Assert.Equal(2, thirty.MaxAffordableDays);
        Assert.Equal("only 2 days affordable", thirty.Reason);

        var zeroCoin = TimeLaw.QuoteAbsence(baseInput with { Coin = 0 });
        Assert.Equal(0, zeroCoin.Provisions.Coin);
        Assert.Equal(new[] { "ration x0", "soup x0" }, zeroCoin.Provisions.Items.ToArray());
        Assert.Equal(0, zeroCoin.MaxAffordableDays);
        Assert.Equal("only 0 days affordable", zeroCoin.Reason);

        var noItems = TimeLaw.QuoteAbsence(baseInput with { Items = new JsonArray() });
        Assert.Equal(new[] { "ration x0", "soup x0" }, noItems.Provisions.Items.ToArray());
        Assert.Equal(0, noItems.MaxAffordableDays);

        var negativeDays = TimeLaw.QuoteAbsence(new AbsenceQuoteInput(
            -3, 10, JsonNode.Parse("[{\"name\":\"x\",\"count\":4}]"), null, null, null, 2, new[] { new ItemPerDayRate("x", 1) }));
        Assert.Equal(0, negativeDays.Days);
        Assert.Equal(new[] { "x x0" }, negativeDays.Provisions.Items.ToArray());
        Assert.Empty(negativeDays.Tasks);
        Assert.True(negativeDays.Affordable);
        Assert.Equal(4, negativeDays.MaxAffordableDays);
        Assert.Null(negativeDays.Reason);

        var fractional = TimeLaw.QuoteAbsence(new AbsenceQuoteInput(2.9, 10, null, null, null, null, 2));
        Assert.Equal(2, fractional.Days);
        Assert.Equal(4, fractional.Provisions.Coin);
        Assert.True(fractional.Affordable);
        Assert.Equal(5, fractional.MaxAffordableDays);

        var poor = TimeLaw.QuoteAbsence(new AbsenceQuoteInput(2, 1, null, "", null, null, 2));
        Assert.Null(poor.Keeper);
        Assert.Equal(0, poor.Provisions.Coin);
        Assert.False(poor.Affordable);
        Assert.Equal("only 0 days affordable", poor.Reason);

        var water = TimeLaw.QuoteAbsence(new AbsenceQuoteInput(
            2, 10, JsonNode.Parse("[{\"name\":\"water\",\"count\":-5},{\"name\":\"water\",\"count\":2}]"),
            null, null, null, null, new[] { new ItemPerDayRate("water", 2) }));
        Assert.Equal(new[] { "water x2" }, water.Provisions.Items.ToArray());
        Assert.False(water.Affordable);
        Assert.Equal(1, water.MaxAffordableDays);
        Assert.Equal("only 1 days affordable", water.Reason);
    }
}
