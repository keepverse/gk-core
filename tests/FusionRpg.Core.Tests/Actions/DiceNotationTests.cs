using FusionRpg.Core.Actions;
using Xunit;

namespace FusionRpg.Core.Tests.Actions;

/// <summary>
/// T8.2a parity with snapshot <c>packages/shared/src/utils/dice-notation.ts</c>
/// + <c>services/game/dice-rng.ts</c> and <c>chance-stream-filter.ts</c>
/// (observed behaviour — the snapshot ships no tests, U3). Seeded roller
/// expected values were computed from the blueprint TS implementation.
/// </summary>
public class DiceNotationTests
{
    [Fact]
    public void Parse_ndm_handles_bare_and_explicit_dice_with_modifier()
    {
        var explicitParse = DiceNotation.ParseDiceNotation("2d6+3")!;
        Assert.Equal("2d6+3", explicitParse.Notation);
        Assert.Equal("2d6", explicitParse.Dice);
        Assert.Equal(2, explicitParse.Count);
        Assert.Equal(6, explicitParse.Sides);
        Assert.Equal(3, explicitParse.Modifier);
        Assert.Null(explicitParse.Keep);

        var bare = DiceNotation.ParseDiceNotation("d20")!;
        Assert.Equal(1, bare.Count);
        Assert.Equal(20, bare.Sides);
        Assert.Equal("d20", bare.Dice);
        Assert.Equal(0, bare.Modifier);

        var mixedCase = DiceNotation.ParseDiceNotation("  D8-1 ")!;
        Assert.Equal("D8-1", mixedCase.Notation);
        Assert.Equal("d8", mixedCase.Dice);
        Assert.Equal(-1, mixedCase.Modifier);
        Assert.Equal("1d020", DiceNotation.ParseDiceNotation("1d020")!.Notation);
        Assert.Equal("1d020", DiceNotation.ParseDiceNotation("1d020")!.Dice);
    }

    [Fact]
    public void Parse_ndm_refuses_bad_grammar_and_unsafe_integer_ranges()
    {
        Assert.Null(DiceNotation.ParseDiceNotation("abc"));
        Assert.Null(DiceNotation.ParseDiceNotation("1d0"));
        Assert.Null(DiceNotation.ParseDiceNotation("0d6"));
        Assert.Null(DiceNotation.ParseDiceNotation("2d6+"));
        Assert.Null(DiceNotation.ParseDiceNotation("1d6+9007199254740992"));
        Assert.Null(DiceNotation.ParseDiceNotation("3d3002399751580331-1"));
        // Its negative twin stays legal: dice only add, so the low end moves toward zero.
        var negativeLarge = DiceNotation.ParseDiceNotation("1d6-9007199254740991");
        Assert.NotNull(negativeLarge);
        Assert.Equal(-9007199254740991, negativeLarge!.Modifier);
    }

    [Fact]
    public void Parse_pool_reads_keep_and_drop_rules_with_modifier()
    {
        var keepHigh = DiceNotation.ParseDicePool("4d6kh3")!;
        Assert.Equal(4, keepHigh.Count);
        Assert.Equal(6, keepHigh.Sides);
        Assert.NotNull(keepHigh.Keep);
        Assert.True(keepHigh.Keep!.Highest);
        Assert.Equal(3, keepHigh.Keep.Count);
        Assert.Equal("4d6kh3", keepHigh.Dice);
        Assert.Equal("4d6kh3", keepHigh.Notation);

        var dropLow = DiceNotation.ParseDicePool("4d6dl1+2")!;
        Assert.True(dropLow.Keep!.Highest);
        Assert.Equal(3, dropLow.Keep.Count);
        Assert.Equal(2, dropLow.Modifier);
        Assert.Equal("4d6dl1", dropLow.Dice);
        Assert.Equal("4d6dl1+2", dropLow.Notation);

        var keepLow = DiceNotation.ParseDicePool("2D20kl1")!;
        Assert.False(keepLow.Keep!.Highest);
        Assert.Equal(1, keepLow.Keep.Count);
        Assert.Equal("2d20kl1", keepLow.Dice);

        var kShort = DiceNotation.ParseDicePool("2d20k1")!;
        Assert.True(kShort.Keep!.Highest);
        Assert.Equal(1, kShort.Keep.Count);

        // Plain NdM falls through parseDiceNotation with no keep.
        var plain = DiceNotation.ParseDicePool("2d6+1")!;
        Assert.Null(plain.Keep);
        Assert.Equal(2, plain.Count);

        Assert.Null(DiceNotation.ParseDicePool("2d20kh3"));
        Assert.Null(DiceNotation.ParseDicePool("4d6dl4"));
        Assert.Null(DiceNotation.ParseDicePool("2d20kh0"));
    }

    [Fact]
    public void Limits_clamp_oversized_notations_and_keep_in_limit_text_unchanged()
    {
        Assert.True(DiceNotation.IsWithinDiceLimits(DiceNotation.ParseDiceNotation("100d1000")!));
        Assert.False(DiceNotation.IsWithinDiceLimits(DiceNotation.ParseDiceNotation("101d6")!));
        Assert.False(DiceNotation.IsWithinDiceLimits(DiceNotation.ParseDiceNotation("1d1001")!));

        var clamped = DiceNotation.ClampParsedDiceToLimits(DiceNotation.ParseDicePool("500d6+2")!);
        Assert.Equal(100, clamped.Count);
        Assert.Equal(6, clamped.Sides);
        Assert.Equal("100d6+2", clamped.Notation);
        Assert.Equal("100d6", clamped.Dice);
        Assert.Equal(2, clamped.Modifier);

        var bareClamped = DiceNotation.ClampParsedDiceToLimits(DiceNotation.ParseDiceNotation("d5000")!);
        Assert.Equal(1, bareClamped.Count);
        Assert.Equal(1000, bareClamped.Sides);
        Assert.Equal("d1000", bareClamped.Notation);
        Assert.Equal("d1000", bareClamped.Dice);

        // Already inside the ceilings: unchanged down to the characters.
        var untouched = DiceNotation.ClampParsedDiceToLimits(DiceNotation.ParseDiceNotation("1d020")!);
        Assert.Equal("1d020", untouched.Notation);
        Assert.Equal("1d020", untouched.Dice);

        var poolClamped = DiceNotation.ClampParsedDiceToLimits(DiceNotation.ParseDicePool("200d6000kh150+1")!);
        Assert.Equal(100, poolClamped.Count);
        Assert.Equal(1000, poolClamped.Sides);
        Assert.Equal(100, poolClamped.Keep!.Count);
        Assert.True(poolClamped.Keep.Highest);
        Assert.Equal("100d1000kh100+1", poolClamped.Notation);
    }

    [Fact]
    public void Roll_parsed_dice_reports_rolls_kept_places_and_total()
    {
        var plain = DiceNotation.RollParsedDice(DiceNotation.ParseDiceNotation("3d6+2")!,
            sides => { Assert.Equal(6, sides); return _plainRolls[_plainIndex++]; });
        Assert.Equal(new long[] { 1, 2, 3 }, plain.Rolls.ToArray());
        Assert.Equal(2, plain.Modifier);
        Assert.Equal(8, plain.Total);
        Assert.Null(plain.Kept);

        var values = new long[] { 1, 6, 4, 2 };
        var i = 0;
        var keepHigh = DiceNotation.RollParsedDice(DiceNotation.ParseDicePool("4d6kh3")!, _ => values[i++]);
        Assert.Equal(new long[] { 1, 6, 4, 2 }, keepHigh.Rolls.ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, keepHigh.Kept!.ToArray());
        Assert.Equal(12, keepHigh.Total);
        Assert.Equal("~~1~~, 6, 4, 2", DiceNotation.FormatKeptRolls(keepHigh.Rolls, keepHigh.Kept));

        var lowValues = new long[] { 20, 3 };
        var j = 0;
        var keepLow = DiceNotation.RollParsedDice(DiceNotation.ParseDicePool("2d20kl1")!, _ => lowValues[j++]);
        Assert.Equal(new[] { 1 }, keepLow.Kept!.ToArray());
        Assert.Equal(3, keepLow.Total);

        // Drop-lowest is keep-highest of the rest; ties go to the die thrown first.
        var tieRolls = new long[] { 3, 3, 1 };
        var tie = DiceNotation.KeptDice(tieRolls, new DiceKeep(true, 2));
        Assert.Equal(new[] { 0, 1 }, tie.ToArray());
    }

    static readonly long[] _plainRolls = { 1, 2, 3 };
    int _plainIndex;

    [Fact]
    public void Kept_dice_validation_requires_ascending_in_range_places()
    {
        Assert.True(DiceNotation.IsKeptDice(new long[] { 0, 2 }, 3));
        Assert.True(DiceNotation.IsKeptDice(new long[] { }, 3));
        Assert.False(DiceNotation.IsKeptDice(new long[] { 0, 0 }, 3));
        Assert.False(DiceNotation.IsKeptDice(new long[] { 2, 1 }, 3));
        Assert.False(DiceNotation.IsKeptDice(new long[] { 3 }, 3));
        Assert.False(DiceNotation.IsKeptDice(new long[] { -1 }, 3));
        Assert.False(DiceNotation.IsKeptDice(null, 3));
    }

    [Fact]
    public void Seeded_die_roller_matches_the_blueprint_sequence_and_varies_by_seed()
    {
        var seqA = DiceNotation.SeededDieRoller(42, 0);
        var rollsA = Enumerable.Range(0, 8).Select(_ => seqA(20)).ToArray();
        Assert.Equal(new long[] { 10, 1, 18, 4, 17, 1, 2, 17 }, rollsA);

        var seqB = DiceNotation.SeededDieRoller(123456789, 7);
        var rollsB = Enumerable.Range(0, 8).Select(_ => seqB(6)).ToArray();
        Assert.Equal(new long[] { 5, 1, 2, 6, 2, 3, 5, 1 }, rollsB);

        var seqC = DiceNotation.SeededDieRoller(-5, 0);
        var rollsC = Enumerable.Range(0, 3).Select(_ => seqC(1000)).ToArray();
        Assert.Equal(new long[] { 750, 513, 989 }, rollsC);

        // Fresh roller with the same inputs reproduces the same faces.
        var again = DiceNotation.SeededDieRoller(42, 0);
        Assert.Equal(new long[] { 10, 1, 18, 4, 17, 1, 2, 17 }, Enumerable.Range(0, 8).Select(_ => again(20)).ToArray());
        Assert.All(rollsA, face => Assert.InRange(face, 1, 20));
    }

    [Fact]
    public void Secure_die_roller_returns_faces_in_range_and_refuses_bad_sides()
    {
        var roll = DiceNotation.RollDieSecurely;
        for (var i = 0; i < 200; i++)
        {
            var face = roll(6);
            Assert.InRange(face, 1, 6);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => roll(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => roll(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => roll(0x1_0000_0001L));
    }

    [Fact]
    public void Die_roller_from_stream_uses_floor_and_one_based()
    {
        var stream = new Queue<double>(new[] { 0.0, 0.25, 0.999999 });
        var roller = DiceNotation.DieRollerFrom(() => stream.Dequeue());
        Assert.Equal(1, roller(6));
        Assert.Equal(2, roller(6));
        Assert.Equal(6, roller(6));
    }

    [Fact]
    public void Chance_stream_filter_passes_plain_text_through_immediately()
    {
        var filter = new ChanceStreamFilter();
        Assert.Equal("hello ", filter.Push("hello "));
        Assert.Equal("world", filter.Push("world"));
        Assert.Equal("", filter.Flush());
    }

    [Fact]
    public void Chance_stream_filter_holds_roll_placeholder_across_chunks_and_drops_closed_span()
    {
        var filter = new ChanceStreamFilter();
        var visible = "";
        foreach (var chunk in new[] { "for [[ro", "ll: 2d", "6+3]] dam", "age" })
            visible += filter.Push(chunk);
        // Nothing of the placeholder is emitted; the text after its closing is.
        Assert.Equal("for  damage", visible);
        Assert.Equal("", filter.Flush());
    }

    [Fact]
    public void Chance_stream_filter_holds_partial_opener_until_proven_or_flushed()
    {
        var filter = new ChanceStreamFilter();
        Assert.Equal("", filter.Push("["));      // could be [[roll:
        Assert.Equal("", filter.Push("["));      // still growing
        Assert.Equal("", filter.Push("r"));      // [[r
        // Addition of "x" proves the head is not claimed: the held brackets release with it.
        Assert.Equal("[[rx", filter.Push("x"));
        Assert.Equal("", filter.Flush());

        var single = new ChanceStreamFilter();
        Assert.Equal("left ", single.Push("left ["));
        Assert.Equal("[", single.Flush());
    }

    [Fact]
    public void Chance_stream_filter_releases_malformed_roll_verbatim_and_rescans_remainder()
    {
        var filter = new ChanceStreamFilter();
        // Line break bounds a malformed candidate; the well-formed placeholder behind it is still dropped.
        var first = filter.Push("[[roll: 2d6\n[[roll: 1d6]] ok");
        Assert.Equal("[[roll: 2d6\n ok", first);
        Assert.Equal("", filter.Flush());

        var broken = new ChanceStreamFilter();
        var released = broken.Push("[[roll: 2d6") + broken.Flush();
        Assert.Equal("[[roll: 2d6", released);

        // Over-long candidate followed by a well-formed placeholder: the malformed
        // prefix releases (bounded cut), the remainder is rescanned and the valid span dropped.
        var overlong = new ChanceStreamFilter();
        var filler = new string('a', 100);
        var overReleased = overlong.Push("[[roll: " + filler + "[[roll: 1d6]]z");
        Assert.Equal("[[roll: " + filler + "z", overReleased);
        Assert.Equal("", overlong.Flush());
    }

    [Fact]
    public void Chance_stream_filter_handles_closer_runs_and_case_insensitive_openers()
    {
        var run = new ChanceStreamFilter();
        Assert.Equal(" ok", run.Push("[[roll: 2d6 [x]]] ok"));
        Assert.Equal("", run.Flush());

        var upper = new ChanceStreamFilter();
        Assert.Equal("x", upper.Push("[[ROLL: 2d6]]x"));
        Assert.Equal("", upper.Flush());
    }

    [Fact]
    public void Chance_stream_filter_holds_and_drops_branch_blocks_across_chunks()
    {
        var filter = new ChanceStreamFilter();
        var visible = filter.Push("before [branch: test]") + filter.Push("[on success]win[/branch] after");
        Assert.Equal("before  after", visible);
        Assert.Equal("", filter.Flush());

        var partial = new ChanceStreamFilter();
        var combined = partial.Push("head [branch: a]half") + partial.Push("") + partial.Flush();
        Assert.Equal("head [branch: a]half", combined);

        var upperCloser = new ChanceStreamFilter();
        Assert.Equal("tail", upperCloser.Push("[branch: a]x[/BRANCH]tail"));
    }
}
