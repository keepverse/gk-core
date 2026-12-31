using System.Text.Json.Nodes;
using FusionRpg.Core.Actions;
using Xunit;

namespace FusionRpg.Core.Tests.Actions;

/// <summary>
/// T8.2b parity with snapshot <c>packages/shared/src/utils/dice-pool.ts</c>,
/// <c>services/game/dice-pool.service.ts</c> (pure session half) and the
/// structured helpers of <c>services/game/dice.service.ts</c> —
/// observed behaviour, U3 (the snapshot ships no tests). Prose tag parsing is
/// NOT ported (D11).
/// </summary>
public class GameDicePoolTests
{
    static DieRoller Cycle(params long[] values)
    {
        var index = 0;
        return _ => values[index++ % values.Length];
    }

    static GameDicePool DeterministicPool(long turn = 0) => GameDicePools.Create(
        Cycle(1, 2, 3, 4, 5, 6), turn);

    [Fact]
    public void Create_throws_the_allotment_and_clamps_out_of_range_faces()
    {
        var seenSides = new List<long>();
        long Face(long sides)
        {
            seenSides.Add(sides);
            return sides == 20 ? 999 : sides == 12 ? 0 : sides == 10 ? 13 : 7;
        }
        var pool = GameDicePools.Create(Face);
        Assert.Equal(1, pool.V);
        Assert.Equal(0, pool.Turn);
        Assert.Equal(6, pool.Values["d20"].Count);
        Assert.All(pool.Values["d20"], v => Assert.Equal(20, v));   // clamped high
        Assert.All(pool.Values["d12"], v => Assert.Equal(1, v));    // clamped low (0 -> 1)
        Assert.All(pool.Values["d10"], v => Assert.Equal(10, v));   // clamped high
        Assert.Equal(6, pool.Values["d8"].Count);
        Assert.Equal(6, pool.Values["d6"].Count);
        Assert.Equal(6, pool.Values["d4"].Count);
        Assert.Equal(2, pool.Values["d100"].Count);
        Assert.Equal(new long[] { 20, 12, 10, 8, 6, 4, 100 }, seenSides.Distinct().ToArray());
        Assert.All(GameDicePools.Sizes, size => Assert.Equal(0, pool.Idle[size]));
        // Exact sequence for a cyclic roller: each size draws in Sizes order; d20 is first.
        var cyclic = GameDicePools.Create(Cycle(1, 2, 3, 4, 5, 6));
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, cyclic.Values["d20"].ToArray());
    }

    [Fact]
    public void Serialize_and_parse_round_trip_strictly()
    {
        var pool = DeterministicPool(turn: 4) with
        {
            Idle = new Dictionary<string, long>(StringComparer.Ordinal)
            {
                ["d20"] = 2, ["d12"] = 0, ["d10"] = 1, ["d8"] = 0, ["d6"] = 0, ["d4"] = 0, ["d100"] = 3,
            },
        };
        var json = GameDicePools.Serialize(pool);
        Assert.StartsWith("{\"v\":1,\"turn\":4,\"values\":{\"d20\":[1,2,3,4,5,6]", json);
        var parsed = GameDicePools.Parse(json)!;
        Assert.Equal(1, parsed.V);
        Assert.Equal(4, parsed.Turn);
        Assert.Equal(pool.Values["d20"].ToArray(), parsed.Values["d20"].ToArray());
        Assert.Equal(2, parsed.Idle["d20"]);
        Assert.Equal(3, parsed.Idle["d100"]);

        // Short queues are legitimate (a previous turn overspent).
        var shortJson = json.Replace("[1,2,3,4,5,6]", "[4,5]");
        Assert.Equal(new long[] { 4, 5 }, GameDicePools.Parse(shortJson)!.Values["d20"].ToArray());
    }

    [Fact]
    public void Parse_refuses_bad_shapes_and_sanitizes_unknown_idle_or_turn()
    {
        Assert.Null(GameDicePools.Parse(null));
        Assert.Null(GameDicePools.Parse(""));
        Assert.Null(GameDicePools.Parse("{not json"));
        Assert.Null(GameDicePools.Parse("[]"));
        Assert.Null(GameDicePools.Parse("{\"v\":2,\"turn\":0,\"values\":{}}"));
        Assert.Null(GameDicePools.Parse("{\"v\":1,\"turn\":0,\"values\":{\"d20\":[1,2,3,4,5,6]}}"));
        // Queue past allotment was never written by this code.
        var over = GameDicePools.Serialize(DeterministicPool()).Replace("[1,2,3,4,5,6]", "[1,2,3,4,5,6,7]");
        Assert.Null(GameDicePools.Parse(over));
        // Entries: integer within 1..faces.
        foreach (var bad in new[] { "[0,2,3,4,5,6]", "[21,2,3,4,5,6]", "[1.5,2,3,4,5,6]", "[\"1\",2,3,4,5,6]" })
        {
            var raw = GameDicePools.Serialize(DeterministicPool()).Replace("[1,2,3,4,5,6]", bad);
            Assert.Null(GameDicePools.Parse(raw));
        }
        // Values key missing or not an array -> null; bad idle/turn sanitize to 0.
        var good = GameDicePools.Serialize(DeterministicPool());
        var withGarbageIdle = JsonNode.Parse(good)!.AsObject();
        withGarbageIdle["idle"] = new JsonObject { ["d20"] = -1 };
        withGarbageIdle["turn"] = -3;
        var sanitized = GameDicePools.Parse(withGarbageIdle.ToJsonString())!;
        Assert.Equal(0, sanitized.Idle["d20"]);
        Assert.Equal(0, sanitized.Turn);
    }

    [Fact]
    public void Render_view_shows_window_head_values_and_omits_empty_sizes()
    {
        var pool = DeterministicPool();
        var one = GameDicePools.RenderView(pool, 1);
        Assert.Equal(7, one.Count);
        Assert.Equal("d20", one[0].Size);
        Assert.Equal(new long[] { 1 }, one[0].Values.ToArray());
        Assert.Equal("d100", one[^1].Size);
        Assert.Equal(new long[] { 1 }, one[^1].Values.ToArray());

        var zeroWindow = GameDicePools.RenderView(pool, 0);
        Assert.Single(zeroWindow[0].Values); // floor(0)||1 => 1
        var nanWindow = GameDicePools.RenderView(pool, double.NaN);
        Assert.Single(nanWindow[0].Values);

        var wide = GameDicePools.RenderView(pool, 99);
        Assert.Equal(6, wide[0].Values.Count);      // clamped to MAX_WINDOW
        Assert.Equal(2, wide[^1].Values.Count);     // d100 only has 2 values
        var two = GameDicePools.RenderView(pool, 2.9);
        Assert.Equal(2, two[0].Values.Count);       // floor(2.9) = 2

        var cleared = pool with
        {
            Values = pool.Values.ToDictionary(kv => kv.Key,
                kv => kv.Key == "d20" ? (IReadOnlyList<long>)Array.Empty<long>() : kv.Value, StringComparer.Ordinal),
        };
        var noD20 = GameDicePools.RenderView(cleared, 1);
        Assert.Equal("d12", noD20[0].Size);
        Assert.Equal(6, noD20.Count);
    }

    [Fact]
    public void Consume_from_pool_takes_next_unspent_slot_or_null()
    {
        var pool = DeterministicPool();
        Assert.Equal((1L, 0), GameDicePools.ConsumeFromPool(pool, "d20", 0));
        Assert.Equal((3L, 2), GameDicePools.ConsumeFromPool(pool, "d20", 2));
        Assert.Null(GameDicePools.ConsumeFromPool(pool, "d20", 6));
        Assert.Null(GameDicePools.ConsumeFromPool(pool, "d20", -1));
        Assert.Null(GameDicePools.ConsumeFromPool(pool, "d7", 0));
        Assert.Null(GameDicePools.ConsumeFromPool(pool, null, 0));
    }

    [Fact]
    public void Refill_shifts_spent_slots_pushes_fresh_values_and_ages_untouched_sizes()
    {
        var pool = DeterministicPool(turn: 2);
        var spent = new Dictionary<string, long> { ["d20"] = 2, ["d6"] = 1 };
        var refill = GameDicePools.Refill(pool, spent, Cycle(5, 4, 3, 2), ageTurns: 3);
        Assert.Equal(3, refill.Pool.Turn);

        // d20: [3,4,5,6] kept after shifting 2, fresh [5,4] at tail (allotment 6).
        Assert.Equal(new long[] { 3, 4, 5, 6, 5, 4 }, refill.Pool.Values["d20"].ToArray());
        Assert.Equal(0, refill.Pool.Idle["d20"]);
        // d6 spent 1: [2,3,4,5,6] kept + one fresh value from the shared cycle (d20 took 5,4; next is 3).
        Assert.Equal(new long[] { 2, 3, 4, 5, 6, 3 }, refill.Pool.Values["d6"].ToArray());
        Assert.Equal(0, refill.Pool.Idle["d6"]);
        // Untouched: idle increments, queue positions unchanged.
        Assert.Equal(1, refill.Pool.Idle["d12"]);
        Assert.Equal(1, refill.Pool.Idle["d4"]);
        Assert.Empty(refill.Aged);
        Assert.Equal(pool.Values["d12"].ToArray(), refill.Pool.Values["d12"].ToArray());

        // Age clock: a size idle for 2 already reaches ageTurns 3 on this refill and is rethrown.
        var agedPool = pool with
        {
            Idle = pool.Idle.ToDictionary(kv => kv.Key, kv => kv.Key == "d12" ? 2L : kv.Value, StringComparer.Ordinal),
        };
        var aged = GameDicePools.Refill(agedPool, new Dictionary<string, long>(), Cycle(5, 4, 3, 2), ageTurns: 3);
        Assert.Contains("d12", aged.Aged);
        Assert.Equal(0, aged.Pool.Idle["d12"]);
        Assert.Equal(new long[] { 5, 4, 3, 2, 5, 4 }, aged.Pool.Values["d12"].ToArray());

        // ageTurns 0 disables aging (idle still grows, no rethrow).
        var off = GameDicePools.Refill(agedPool, new Dictionary<string, long>(), Cycle(5), ageTurns: 0);
        Assert.Empty(off.Aged);
        Assert.Equal(3, off.Pool.Idle["d12"]);

        // A short queue stays short when untouched (no top-up without spend/aging).
        var shortPool = pool with
        {
            Values = pool.Values.ToDictionary(kv => kv.Key,
                kv => kv.Key == "d8" ? (IReadOnlyList<long>)new long[] { 2, 4 } : kv.Value, StringComparer.Ordinal),
        };
        var shortRefill = GameDicePools.Refill(shortPool, new Dictionary<string, long>(), Cycle(5), ageTurns: 20);
        Assert.Equal(new long[] { 2, 4 }, shortRefill.Pool.Values["d8"].ToArray());
        Assert.Equal(1, shortRefill.Pool.Idle["d8"]);
    }

    [Fact]
    public void Slot_names_format_and_parse_as_one_based_checksums()
    {
        Assert.Equal("d20:1", GameDicePools.FormatPoolSlotName("d20", new[] { 0 }));
        Assert.Equal("d6:1|2|3", GameDicePools.FormatPoolSlotName("d6", new[] { 0, 1, 2 }));

        var single = GameDicePools.ParsePoolSlotName("d20:1")!;
        Assert.Equal("d20", single.Size);
        Assert.Equal(new[] { 0 }, single.Slots.ToArray());
        var multi = GameDicePools.ParsePoolSlotName(" \"D6:1|2,3\" ")!;
        Assert.Equal("d6", multi.Size);
        Assert.Equal(new[] { 0, 1, 2 }, multi.Slots.ToArray());

        Assert.Null(GameDicePools.ParsePoolSlotName(null));
        Assert.Null(GameDicePools.ParsePoolSlotName(""));
        Assert.Null(GameDicePools.ParsePoolSlotName(":1"));
        Assert.Null(GameDicePools.ParsePoolSlotName("d7:1"));
        Assert.Null(GameDicePools.ParsePoolSlotName("d20:0"));
        Assert.Null(GameDicePools.ParsePoolSlotName("d20:7"));
        Assert.Null(GameDicePools.ParsePoolSlotName("d20:1|x"));
        Assert.Null(GameDicePools.ParsePoolSlotName("d20:"));
    }

    [Fact]
    public void Settings_read_from_chat_meta_are_bounded_and_enabled_is_strict_true()
    {
        var defaults = GameDicePools.ReadSettings(null);
        Assert.Equal(1, defaults.Window);
        Assert.Equal(3, defaults.AgeTurns);
        Assert.Equal(new GameDicePoolSettings(1, 3), GameDicePools.ReadSettings(new JsonObject()));

        var custom = GameDicePools.ReadSettings(new JsonObject
        {
            ["gameDicePoolWindow"] = 99,
            ["gameDicePoolAgeTurns"] = 99,
        });
        Assert.Equal(6, custom.Window);
        Assert.Equal(20, custom.AgeTurns);

        var zeros = GameDicePools.ReadSettings(new JsonObject
        {
            ["gameDicePoolWindow"] = 0,
            ["gameDicePoolAgeTurns"] = 0,
        });
        Assert.Equal(1, zeros.Window);
        Assert.Equal(0, zeros.AgeTurns);
        var strings = GameDicePools.ReadSettings(new JsonObject
        {
            ["gameDicePoolWindow"] = "3",
            ["gameDicePoolAgeTurns"] = "2.9",
        });
        Assert.Equal(3, strings.Window);
        Assert.Equal(2, strings.AgeTurns);

        Assert.False(GameDicePools.IsEnabled(null));
        Assert.False(GameDicePools.IsEnabled(new JsonObject { ["gameDicePoolMode"] = 1 }));
        Assert.False(GameDicePools.IsEnabled(new JsonObject { ["gameDicePoolMode"] = "true" }));
        Assert.True(GameDicePools.IsEnabled(new JsonObject { ["gameDicePoolMode"] = true }));
    }

    [Fact]
    public void Consumption_ledger_round_trips_and_skips_invalid_entries()
    {
        var entries = new[]
        {
            new GameDicePoolConsumption("d20", 0, 14, 0),
            new GameDicePoolConsumption("d6", 2, 5, 1),
        };
        var json = GameDicePools.SerializeConsumption(entries);
        Assert.Equal("[{\"size\":\"d20\",\"slot\":0,\"value\":14,\"tagIndex\":0},{\"size\":\"d6\",\"slot\":2,\"value\":5,\"tagIndex\":1}]", json);
        var parsed = GameDicePools.ParseConsumption(json);
        Assert.Equal(2, parsed.Count);
        Assert.Equal("d20", parsed[0].Size);
        Assert.Equal(5, parsed[1].Value);

        var mixed = GameDicePools.ParseConsumption(
            "[{\"size\":\"d7\",\"slot\":0,\"value\":4,\"tagIndex\":0},{\"size\":\"d20\",\"slot\":9,\"value\":4},{\"size\":\"d20\",\"slot\":1,\"value\":0},{\"size\":\"d20\",\"slot\":1,\"value\":4}]");
        var entry = Assert.Single(mixed);
        Assert.Equal(1, entry.Slot);
        Assert.Equal(4, entry.Value);
        Assert.Equal(0, entry.TagIndex);
        Assert.Empty(GameDicePools.ParseConsumption("not json"));
        Assert.Empty(GameDicePools.ParseConsumption("{}"));
    }

    [Fact]
    public void Session_spends_atomically_and_reports_overflow_without_partial_spend()
    {
        var pool = DeterministicPool();
        var session = new GameDicePoolSession("chat-1", pool, new GameDicePoolSettings(1, 3));
        var first = session.Spend("d20", 2, tagIndex: 0)!;
        Assert.Equal(2, first.Count);
        Assert.Equal(new[] { 0, 1 }, first.Select(e => e.Slot).ToArray());
        Assert.Equal(new long[] { 1, 2 }, first.Select(e => e.Value).ToArray());

        var next = session.Spend("d20", 1, tagIndex: 1)!;
        Assert.Equal(2, next[0].Slot);
        Assert.Equal(3, next[0].Value);

        // All or nothing: asking for more than remains spends nothing.
        var overflow = session.Spend("d20", 5, tagIndex: 2);
        Assert.Null(overflow);
        Assert.Equal(3, session.Consumed.Count);

        // count < 1 returns an empty list (not an overflow).
        Assert.Empty(session.Spend("d6", 0, 3)!);
        Assert.Equal(3, session.Consumed.Count);

        session.RecordOverflow();
        Assert.Equal(1, session.Overflow);

        // A carried ledger occupies consumed slots and shifts the next spend.
        var carried = new[] { new GameDicePoolConsumption("d20", 0, 1, 0) };
        var resumed = new GameDicePoolSession("chat-1", pool, new GameDicePoolSettings(1, 3), carried);
        Assert.Single(resumed.Carried);
        var afterCarry = resumed.Spend("d20", 1, tagIndex: 1)!;
        Assert.Equal(1, afterCarry[0].Slot);
        Assert.Equal(2, afterCarry[0].Value);

        var (serializedPool, serializedConsumed) = session.SerializeTurn();
        // Refill is NOT applied here: the row keeps the queue the turn was prompted with.
        Assert.Equal(GameDicePools.Serialize(pool), serializedPool);
        Assert.Contains("\"slot\":2", serializedConsumed);
        Assert.Equal(3, session.Consumed.Count);
    }

    [Fact]
    public void Session_audit_records_slot_reuse_value_and_unreadable_claims_without_changing_spend()
    {
        var pool = DeterministicPool();
        var session = new GameDicePoolSession("chat-1", pool, new GameDicePoolSettings(1, 3));
        var spent = session.Spend("d20", 1, 0)!; // slot 0, value 1

        // Matching claim: no mismatch.
        session.Audit(spent, new GameDicePoolClaim(Slots: new[] { 0 }, RawPool: "d20:1", Values: new long[] { 1 }));
        Assert.Empty(session.Mismatches);

        // Wrong slot name.
        session.Audit(spent, new GameDicePoolClaim(Slots: new[] { 2 }, RawPool: "d20:3"));
        Assert.Equal("slot", session.Mismatches[^1].Kind);
        Assert.Equal("d20:3", session.Mismatches[^1].Wrote);

        // Unreadable pool name (slots absent, raw present).
        session.Audit(spent, new GameDicePoolClaim(RawPool: "nonsense"));
        Assert.Equal("slot", session.Mismatches[^1].Kind);
        Assert.Equal("nonsense", session.Mismatches[^1].Wrote);
        // pool="" is a declared spend with no name: recorded as (empty).
        session.Audit(spent, new GameDicePoolClaim(RawPool: ""));
        Assert.Equal("(empty)", session.Mismatches[^1].Wrote);

        // Wrong value.
        session.Audit(spent, new GameDicePoolClaim(Values: new long[] { 20 }));
        Assert.Equal("value", session.Mismatches[^1].Kind);
        Assert.Equal("20", session.Mismatches[^1].Wrote);

        // Reuse: claiming a slot already spent before this tag.
        var second = session.Spend("d20", 1, 1)!; // slot 1
        session.Audit(second, new GameDicePoolClaim(Slots: new[] { 0 }, RawPool: "d20:1"));
        Assert.Equal("reuse", session.Mismatches[^1].Kind);
        Assert.Equal(1, session.Mismatches[^1].Slot); // the slot this tag spent (slot 1), not the claimed slot

        // Nothing spent: audit is a no-op.
        var before = session.Mismatches.Count;
        session.Audit(Array.Empty<GameDicePoolConsumption>(), new GameDicePoolClaim(Slots: new[] { 5 }));
        Assert.Equal(before, session.Mismatches.Count);

        // Engine's own values are untouched by every claim.
        Assert.Equal(1, session.Consumed[0].Value);
        Assert.Equal(2, session.Consumed[1].Value);

        // Claim text truncates at 60 chars.
        var longClaim = new string('x', 100);
        session.Audit(second, new GameDicePoolClaim(RawPool: longClaim));
        Assert.Equal(60, session.Mismatches[^1].Wrote!.Length);
    }

    [Fact]
    public void Pooled_size_helpers_map_faces_to_size()
    {
        Assert.Equal("d20", GameDicePools.PooledSizeForFaces(20));
        Assert.Equal("d100", GameDicePools.PooledSizeForFaces(100));
        Assert.Null(GameDicePools.PooledSizeForFaces(7));
        Assert.Null(GameDicePools.PooledSizeForFaces(0));
        Assert.Equal(20, GameDicePools.SizeFaces("d20"));
        Assert.Equal(100, GameDicePools.SizeFaces("d100"));
    }

    [Fact]
    public void Dice_service_rollable_policy_rolls_and_throws_like_blueprint()
    {
        Assert.True(DiceService.IsRollableDiceNotation("2d6"));
        Assert.True(DiceService.IsRollableDiceNotation("4d6kh3"));
        Assert.True(DiceService.IsRollableDiceNotation("500d6"));        // plain NdM clamps
        Assert.False(DiceService.IsRollableDiceNotation("500d6kh3"));     // pool is refused, not trimmed
        Assert.False(DiceService.IsRollableDiceNotation("not dice"));

        var invalid = Assert.Throws<ArgumentException>(() => DiceService.RollDice("x"));
        Assert.StartsWith("Invalid dice notation: \"x\". Use NdM format", invalid.Message);

        var over = Assert.Throws<ArgumentException>(() => DiceService.RollDice("500d6kh3"));
        Assert.StartsWith("Dice values out of range for \"500d6kh3\" (1-100 dice, 1-1000 sides).", over.Message);

        var rolled = DiceService.RollDice("500d6", _ => 3);
        Assert.Equal("100d6", rolled.Notation);
        Assert.Equal(100, rolled.Rolls.Count);
        Assert.Equal(300, rolled.Total);

        var pool = DiceService.RollDice("4d6kh3", Cycle(1, 6, 4, 2));
        Assert.Equal(new long[] { 1, 6, 4, 2 }, pool.Rolls.ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, pool.Kept!.ToArray());
        Assert.Equal(12, pool.Total);
    }

    [Fact]
    public void Parse_roll_dice_tool_result_reads_valid_payloads_and_refuses_malformed_ones()
    {
        var minimal = DiceService.ParseRollDiceToolResult("{\"notation\":\"2d6+3\",\"rolls\":[1,2],\"modifier\":3,\"total\":6}")!;
        Assert.Equal("2d6+3", minimal.Notation);
        Assert.Equal(new double[] { 1, 2 }, minimal.Rolls.ToArray());
        Assert.Equal(3, minimal.Modifier);
        Assert.Equal(6, minimal.Total);
        Assert.Null(minimal.Label);
        Assert.Null(minimal.Dc);
        Assert.Null(minimal.Kept);
        Assert.Null(minimal.Thrown);

        var labeled = DiceService.ParseRollDiceToolResult(
            "{\"notation\":\"2d6\",\"rolls\":[6,6],\"modifier\":0,\"total\":12,\"reason\":\"  Stealth [roll]\\ncheck  \"}")!;
        Assert.Equal("Stealth roll check", labeled.Label);
        // label wins over reason; a non-string label falls back to reason.
        var both = DiceService.ParseRollDiceToolResult(
            "{\"notation\":\"d20\",\"rolls\":[10],\"modifier\":0,\"total\":10,\"label\":\"Attack\",\"reason\":\"Other\"}")!;
        Assert.Equal("Attack", both.Label);
        var nonStringLabel = DiceService.ParseRollDiceToolResult(
            "{\"notation\":\"d20\",\"rolls\":[10],\"modifier\":0,\"total\":10,\"label\":5,\"reason\":\"Reason\"}")!;
        Assert.Equal("Reason", nonStringLabel.Label);
        Assert.Equal(100, DiceService.ParseRollDiceToolResult(
            "{\"notation\":\"d20\",\"rolls\":[10],\"modifier\":0,\"total\":10,\"reason\":\"" + new string('a', 120) + "\"}")!.Label!.Length);

        // modifier non-number falls back to 0 (not a refusal).
        var stringModifier = DiceService.ParseRollDiceToolResult(
            "{\"notation\":\"d20\",\"rolls\":[10],\"modifier\":\"x\",\"total\":10}")!;
        Assert.Equal(0, stringModifier.Modifier);

        var kept = DiceService.ParseRollDiceToolResult(
            "{\"notation\":\"4d6kh3\",\"rolls\":[1,6,4,2],\"modifier\":0,\"total\":12,\"kept\":[1,2,3],\"dc\":15,\"success\":true}")!;
        Assert.Equal(new[] { 1, 2, 3 }, kept.Kept!.ToArray());
        Assert.Equal(15, kept.Dc);
        // success is carried only alongside symbol-roll fields (blueprint shape).
        Assert.Null(kept.Success);

        // Refusals.
        Assert.Null(DiceService.ParseRollDiceToolResult(null));
        Assert.Null(DiceService.ParseRollDiceToolResult("not json"));
        Assert.Null(DiceService.ParseRollDiceToolResult("[]"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"\",\"rolls\":[1],\"total\":1}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"d6\",\"rolls\":[],\"total\":1}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"d6\",\"rolls\":[\"1\"],\"total\":1}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"d6\",\"rolls\":[1]}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"d6\",\"rolls\":[1],\"total\":\"1\"}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"d6\",\"rolls\":[1],\"total\":1,\"dc\":null}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"d6\",\"rolls\":[1],\"total\":1,\"dc\":1.5}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"d6\",\"rolls\":[1],\"total\":1,\"kept\":null}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"d6\",\"rolls\":[1],\"total\":1,\"kept\":[1]}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{\"notation\":\"d6\",\"rolls\":[1],\"total\":1,\"kept\":[0,0]}"));
    }

    [Fact]
    public void Parse_roll_dice_tool_result_validates_symbol_fields_all_four_or_none()
    {
        const string Base = "\"notation\":\"2s\",\"rolls\":[1,2],\"modifier\":0,\"total\":1";
        var valid = DiceService.ParseRollDiceToolResult(
            "{" + Base + ",\"thrown\":[\"ability\",\"difficulty\"],\"symbolFaces\":[[\"s1\"],[\"f1\"]],\"symbols\":{\"s1\":1},\"symbolLabels\":{\"s1\":\"Success\"},\"success\":true}")!;
        Assert.Equal(new[] { "ability", "difficulty" }, valid.Thrown!.ToArray());
        Assert.Equal(new double[] { 1, 2 }, valid.Rolls.ToArray());
        Assert.Equal(1, valid.Symbols!["s1"]);
        Assert.Equal("Success", valid.SymbolLabels!["s1"]);
        Assert.True(valid.Success);

        // All four absent -> valid, no symbol fields; success alone is ignored.
        var none = DiceService.ParseRollDiceToolResult("{" + Base + ",\"success\":true}")!;
        Assert.Null(none.Thrown);
        Assert.Null(none.Success);

        // Non-boolean success is omitted, not refused.
        var nonBool = DiceService.ParseRollDiceToolResult(
            "{" + Base + ",\"thrown\":[\"a\",\"b\"],\"symbolFaces\":[[],[]],\"symbols\":{}, \"symbolLabels\":{},\"success\":\"yes\"}")!;
        Assert.Null(nonBool.Success);

        // Partial sets and invalid shapes are refused.
        Assert.Null(DiceService.ParseRollDiceToolResult("{" + Base + ",\"thrown\":[\"a\",\"b\"]}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{" + Base + ",\"thrown\":[\"a\"],\"symbolFaces\":[[],[]],\"symbols\":{},\"symbolLabels\":{}}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{" + Base + ",\"thrown\":[\"a\",\"b\"],\"symbolFaces\":[[\"a\"],[\"b\"]],\"symbols\":{\"s\":0},\"symbolLabels\":{}}"));
        Assert.Null(DiceService.ParseRollDiceToolResult("{" + Base + ",\"thrown\":[\"a\",\"b\"],\"symbolFaces\":[[\"a\"],[\"b\"]],\"symbols\":{\"s\":1},\"symbolLabels\":{\"s\":5}}"));
    }
}
