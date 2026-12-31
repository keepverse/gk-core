using System.Text.Json.Nodes;
using FusionRpg.Core.Time;
using Xunit;

namespace FusionRpg.Core.Tests.Time;

/// <summary>
/// W8 T8.2e-1 parity with snapshot <c>services/game/time.service.ts</c> and the pure
/// event fold of <c>ext/clock-ledger.service.ts</c>. Golden vectors executed from the
/// snapshot TypeScript under Node 25 (U3; snapshot has no tests).
/// </summary>
public class GameClockTests
{
    static readonly GameTime Initial = new(1, 8, 0);

    [Fact]
    public void Initial_minutes_and_action_advancement_match_golden()
    {
        Assert.Equal(new GameTime(1, 8, 0), GameClock.CreateInitialTime());
        Assert.Equal(1920, GameClock.GameTimeMinutes(new GameTime(1, 8, 0)));
        Assert.Equal(5759, GameClock.GameTimeMinutes(new GameTime(3, 23, 59)));

        var expected = new Dictionary<string, GameTime>
        {
            ["dialogue"] = new(1, 8, 15), ["explore"] = new(1, 8, 30), ["combat_round"] = new(1, 8, 5),
            ["rest_short"] = new(1, 9, 0), ["rest_long"] = new(1, 16, 0), ["travel"] = new(1, 10, 0),
            ["craft"] = new(1, 8, 45), ["shop"] = new(1, 8, 20), ["investigate"] = new(1, 8, 25),
            ["unknown"] = new(1, 8, 15),
        };
        foreach (var pair in expected)
            Assert.Equal(pair.Value, GameClock.AdvanceTime(Initial, pair.Key));

        Assert.Equal(new GameTime(3, 0, 5), GameClock.AdvanceTime(new GameTime(2, 23, 50), "dialogue"));
    }

    [Fact]
    public void Add_minutes_wraps_days_clamps_floor_and_keeps_fractional_minutes()
    {
        Assert.Equal(new GameTime(1, 8, 0), GameClock.AddMinutes(Initial, 0));
        Assert.Equal(new GameTime(1, 8, 15), GameClock.AddMinutes(Initial, 15));
        Assert.Equal(new GameTime(2, 0, 10), GameClock.AddMinutes(new GameTime(1, 23, 50), 20));
        Assert.Equal(new GameTime(1, 23, 55), GameClock.AddMinutes(new GameTime(1, 0, 5), -10));
        Assert.Equal(new GameTime(3, 5, 30), GameClock.AddMinutes(new GameTime(2, 5, 30), 1440));
        Assert.Equal(new GameTime(1, 1, 15.5), GameClock.AddMinutes(new GameTime(1, 1, 0), 15.5));
    }

    [Fact]
    public void Time_of_day_set_label_and_format_match_golden()
    {
        var hours = new[] { 0, 4, 5, 6, 7, 11, 12, 16, 17, 19, 20, 23 };
        Assert.Equal(new[]
        {
            "midnight", "midnight", "dawn", "dawn", "morning", "morning",
            "afternoon", "afternoon", "evening", "evening", "night", "night",
        }, hours.Select(h => GameClock.GetTimeOfDay(h)).ToArray());

        Assert.Equal(new GameTime(1, 8, 0), GameClock.SetTimeOfDay(new GameTime(1, 8, 0), "morning"));
        Assert.Equal(new GameTime(1, 18, 0), GameClock.SetTimeOfDay(new GameTime(1, 8, 35), "evening"));
        Assert.Equal(new GameTime(2, 18, 0), GameClock.SetTimeOfDay(new GameTime(1, 21, 10), "evening"));
        Assert.Equal(new GameTime(2, 0, 0), GameClock.SetTimeOfDay(new GameTime(1, 21, 10), "midnight"));
        Assert.Equal(new GameTime(1, 6, 0), GameClock.SetTimeOfDay(new GameTime(1, 0, 5), "dawn"));
        Assert.Equal(new GameTime(2, 12, 0), GameClock.SetTimeOfDay(new GameTime(2, 12, 0), "afternoon"));

        Assert.Equal("Day 1, 08:00 (morning)", GameClock.FormatGameTime(new GameTime(1, 8, 0)));
        Assert.Equal("Day 12, 23:05 (night)", GameClock.FormatGameTime(new GameTime(12, 23, 5)));
        Assert.True(GameClock.IsTimeOfDayLabel("night"));
        Assert.False(GameClock.IsTimeOfDayLabel("noon"));
    }

    [Fact]
    public void Clock_minutes_handles_partial_and_invalid_clock_objects_like_blueprint()
    {
        Assert.Equal(3064, GameClock.GameClockMinutes(JsonNode.Parse("{\"day\":2,\"hour\":3,\"minute\":4}")));
        Assert.Equal(2880, GameClock.GameClockMinutes(JsonNode.Parse("{\"day\":2}")));
        Assert.Equal(2885, GameClock.GameClockMinutes(JsonNode.Parse("{\"day\":2,\"hour\":\"x\",\"minute\":5}")));
        Assert.Null(GameClock.GameClockMinutes(new JsonObject()));
        Assert.Null(GameClock.GameClockMinutes(null));
        Assert.Equal(0, GameClock.GameClockMinutes(JsonNode.Parse("{\"day\":-1}")));
        Assert.Equal(2252, GameClock.GameClockMinutes(JsonNode.Parse("{\"day\":1.5,\"hour\":1.5,\"minute\":1.5}")));
        Assert.Null(GameClock.GameClockMinutes(JsonValue.Create("x")));
    }

    [Fact]
    public void World_minute_prefers_applied_minute_and_falls_back_to_game_time()
    {
        Assert.Equal(2500, GameClock.WorldMinute(JsonNode.Parse("{\"gameSim\":{\"appliedMinute\":2500}}")!.AsObject()));
        Assert.Equal(1920, GameClock.WorldMinute(new JsonObject()));
        Assert.Equal(3065, GameClock.WorldMinute(JsonNode.Parse("{\"gameTime\":{\"day\":2,\"hour\":3,\"minute\":5}}")!.AsObject()));
        Assert.True(double.IsNaN(GameClock.WorldMinute(JsonNode.Parse("{\"gameTime\":{\"day\":2,\"hour\":3}}")!.AsObject())));
        Assert.True(double.IsNaN(GameClock.WorldMinute(JsonNode.Parse("{\"gameTime\":{\"day\":\"x\",\"hour\":1,\"minute\":0}}")!.AsObject())));
        Assert.True(double.IsNaN(GameClock.WorldMinute(JsonNode.Parse("{\"gameTime\":\"bad\"}")!.AsObject())));
        // Infinite appliedMinute is ignored (not finite), falls to gameTime.
        Assert.Equal(1920, GameClock.WorldMinute(new JsonObject { ["gameSim"] = new JsonObject(), ["gameTime"] = null }));
    }

    static string StateJson(params string[] eventsJson) =>
        $"{{\"schemaVersion\":1,\"events\":[{string.Join(",", eventsJson)}]}}";

    [Fact]
    public void Clock_events_read_top_level_or_receipt_lists_and_filter_by_event_id()
    {
        var top = StateJson(
            "{\"eventId\":\"e1\",\"ordinal\":2}", "{\"eventId\":1}", "null", "{\"x\":1}", "\"raw\"");
        Assert.Equal(new[] { "e1" }, ClockLedger.EventsFromState(top).Select(e => e.EventId).ToArray());
        Assert.Equal(2, ClockLedger.EventsFromState(top)[0].Ordinal);

        var receipt = JsonNode.Parse("{\"receipt\":{\"events\":[{\"eventId\":\"r1\"}]},\"recentReceipts\":[{\"events\":[{\"eventId\":\"s1\"},{\"eventId\":\"r1\"}]},null]}")!;
        Assert.Equal(new[] { "r1", "s1", "r1" }, ClockLedger.EventsFromState(receipt.ToJsonString()).Select(e => e.EventId).ToArray());
        Assert.Empty(ClockLedger.EventsFromState("{\"recentReceipts\":[]}"));
        Assert.Empty(ClockLedger.EventsFromState("{\"events\":{\"not\":\"array\"},\"receipt\":{\"events\":[{\"eventId\":\"x\"}]}}"));
    }

    [Fact]
    public void Select_active_events_filters_committed_active_swipes_dedupes_and_sorts_stable()
    {
        var rows = new[]
        {
            new ClockLedgerRow("", 0, true, StateJson("{\"eventId\":\"g1\",\"ordinal\":5}")),
            new ClockLedgerRow("", 0, false, StateJson("{\"eventId\":\"uncommitted\",\"ordinal\":0}")),
            new ClockLedgerRow(null, 0, true, StateJson("{\"eventId\":\"nullmsg\",\"ordinal\":1}")),
            new ClockLedgerRow("m1", 0, true, StateJson("{\"eventId\":\"staleSwipe\",\"ordinal\":0}")),
            new ClockLedgerRow("m1", 1, true, StateJson("{\"eventId\":\"g1\",\"ordinal\":9}", "{\"eventId\":\"a2\",\"ordinal\":2}", "{\"eventId\":\"a0\"}")),
            new ClockLedgerRow("m2", 0, true, StateJson("{\"eventId\":\"a3\",\"ordinal\":2}", "{\"eventId\":\"a1\",\"ordinal\":2}")),
        };
        var active = new Dictionary<string, long> { ["m1"] = 1, ["m2"] = 0 };
        var selected = ClockLedger.SelectActiveEvents(rows, active);
        Assert.Equal(new[] { "a0", "nullmsg", "a2", "a3", "a1", "g1" }, selected.Select(e => e.EventId).ToArray());
        Assert.Equal(new double?[] { null, 1, 2, 2, 2, 5 }, selected.Select(e => e.Ordinal).ToArray());
    }

    [Fact]
    public void Append_pending_continues_ordinals_skips_dups_and_returns_null_when_unchanged()
    {
        var existing = new[]
        {
            new ClockEvent("a0", null, new JsonObject { ["eventId"] = "a0" }),
            new ClockEvent("nullmsg", 1, new JsonObject { ["eventId"] = "nullmsg", ["ordinal"] = 1 }),
            new ClockEvent("a2", 2, new JsonObject { ["eventId"] = "a2", ["ordinal"] = 2 }),
            new ClockEvent("a3", 2, new JsonObject { ["eventId"] = "a3", ["ordinal"] = 2 }),
            new ClockEvent("a1", 2, new JsonObject { ["eventId"] = "a1", ["ordinal"] = 2 }),
            new ClockEvent("g1", 5, new JsonObject { ["eventId"] = "g1", ["ordinal"] = 5 }),
        };
        var rowState = StateJson("{\"eventId\":\"a1\",\"ordinal\":2}");

        Assert.Null(ClockLedger.AppendPending(existing, rowState, new[]
        {
            new JsonObject { ["eventId"] = "a1", ["kind"] = "k" },
            new JsonObject { ["eventId"] = "", ["kind"] = "k" },
        }));

        var updated = ClockLedger.AppendPending(existing, StateJson("{\"eventId\":\"a1\",\"ordinal\":2}", "{\"eventId\":\"a2\",\"ordinal\":99}"), new[]
        {
            new JsonObject { ["eventId"] = "a2", ["kind"] = "dup" },
            new JsonObject { ["eventId"] = "n1", ["kind"] = "k1", ["data"] = new JsonObject { ["x"] = 1 } },
            new JsonObject { ["eventId"] = "n2", ["kind"] = "k2", ["ordinal"] = 3 },
        });
        Assert.Equal("{\"schemaVersion\":1,\"events\":[{\"eventId\":\"a1\",\"ordinal\":2},{\"eventId\":\"a2\",\"ordinal\":99},{\"eventId\":\"n1\",\"kind\":\"k1\",\"data\":{\"x\":1},\"ordinal\":6},{\"eventId\":\"n2\",\"kind\":\"k2\",\"ordinal\":7}]}", updated);

        Assert.Equal("{\"schemaVersion\":1,\"events\":[{\"eventId\":\"n1\",\"kind\":\"k1\",\"ordinal\":0}]}",
            ClockLedger.AppendPending(Array.Empty<ClockEvent>(), null, new[]
            {
                new JsonObject { ["eventId"] = "n1", ["kind"] = "k1" },
            }));
        Assert.Equal("{\"schemaVersion\":1,\"events\":[{\"eventId\":\"n9\",\"kind\":\"k\",\"ordinal\":6}]}",
            ClockLedger.AppendPending(existing, null, new[]
            {
                new JsonObject { ["eventId"] = "n9", ["kind"] = "k" },
                new JsonObject { ["eventId"] = "n9", ["kind"] = "k" },
            }));
    }
}
