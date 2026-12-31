using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Actions;

/// <summary>Which dice of a pool count toward the total (`4d6kh3`, `2d20kl1`, `4d6dl1`).</summary>
public sealed record DiceKeep(bool Highest, long Count);

/// <summary>NdM (or pool) parse result (blueprint `ParsedDiceNotation`).</summary>
public sealed record ParsedDiceNotation(
    string Notation,
    string Dice,
    long Count,
    long Sides,
    long Modifier,
    DiceKeep? Keep = null);

/// <summary>Roll outcome (blueprint `DiceRollResult`); <see cref="Kept"/> holds kept places in throw order.</summary>
public sealed record DiceRollResult(
    string Notation,
    IReadOnlyList<long> Rolls,
    long Modifier,
    long Total,
    IReadOnlyList<int>? Kept = null);

/// <summary>One die of <c>sides</c> faces, 1..sides inclusive (blueprint `DieRoller`).</summary>
public delegate long DieRoller(long sides);

/// <summary>
/// The one NdM dice grammar + roller, ported 1:1 from snapshot
/// <c>packages/shared/src/utils/dice-notation.ts</c> (T8.2a W8; observed
/// behaviour, no blueprint test existed — U3). Player-facing rolls use
/// <see cref="RollDieSecurely"/>; seeded fights pass
/// <see cref="SeededDieRoller"/> (mulberry32 + splitmix32 sub-seed, exact JS
/// semantics) so the same seed and cursor always throw the same faces.
/// </summary>
public static class DiceNotation
{
    public const long SafeIntegerMax = 9007199254740991;
    public const long MaxDiceCount = 100;
    public const long MaxDiceSides = 1000;
    const long SecureDieRange = 0x1_0000_0000L;

    static readonly Regex NotationRegex = new(@"^(?<count>[0-9]+)?d(?<sides>[0-9]+)(?<modifier>[+-][0-9]+)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    static readonly Regex PoolRegex = new(@"^(?<dice>[0-9]*d[0-9]+)(?<rule>kh|kl|dh|dl|k)(?<named>[0-9]+)(?<modifier>[+-][0-9]+)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && value == Math.Truncate(value) && Math.Abs(value) <= SafeIntegerMax;

    static bool TryParseSafeLong(string text, out long value)
    {
        if (long.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out value))
            return Math.Abs(value) <= SafeIntegerMax;
        value = 0;
        return false;
    }

    /// <summary>Parse plain NdM notation; null when not NdM or any piece leaves JS safe-integer arithmetic.</summary>
    public static ParsedDiceNotation? ParseDiceNotation(string value)
    {
        if (value is null) return null;
        var notation = value.Trim();
        var match = NotationRegex.Match(notation);
        if (!match.Success) return null;

        var countText = match.Groups["count"].Success ? match.Groups["count"].Value : null;
        var sidesText = match.Groups["sides"].Value;
        if (!TryParseSafeLong(countText ?? "1", out var count)) return null;
        if (!TryParseSafeLong(sidesText, out var sides)) return null;
        if (!TryParseSafeLong(match.Groups["modifier"].Success ? match.Groups["modifier"].Value : "0", out var modifier))
            return null;
        if (count < 1 || sides < 1) return null;

        // Both ends of the possible total range must stay exact JS safe integers.
        var maxRollSum = (double)count * sides;
        if (!IsSafeInteger(maxRollSum)) return null;
        if (!IsSafeInteger(modifier + maxRollSum)) return null;
        if ((double)count * sides > long.MaxValue) return null;

        return new ParsedDiceNotation(
            notation,
            $"{(countText ?? "")}d{sidesText}".ToLowerInvariant(),
            count,
            sides,
            modifier);
    }

    /// <summary>Parse NdM or a keep/drop pool (`4d6kh3`, `2d20kl1`, `4d6dl1+2`).</summary>
    public static ParsedDiceNotation? ParseDicePool(string value)
    {
        if (value is null) return null;
        var notation = value.Trim();
        var match = PoolRegex.Match(notation);
        if (!match.Success) return ParseDiceNotation(notation);
        var modifierText = match.Groups["modifier"].Success ? match.Groups["modifier"].Value : "";
        var baseParse = ParseDiceNotation($"{match.Groups["dice"].Value}{modifierText}");
        if (baseParse is null) return null;
        if (!TryParseSafeLong(match.Groups["named"].Value, out var named)) return null;
        var rule = match.Groups["rule"].Value.ToLowerInvariant();
        var count = rule.StartsWith("d", StringComparison.Ordinal) ? baseParse.Count - named : named;
        if (count < 1 || count > baseParse.Count) return null;
        return baseParse with
        {
            Notation = notation,
            Dice = $"{baseParse.Dice}{rule}{match.Groups["named"].Value}".ToLowerInvariant(),
            Keep = new DiceKeep(
                rule is "k" or "kh" or "dl",
                count),
        };
    }

    public static bool IsDiceNotation(string value) => ParseDiceNotation(value) is not null;

    public static bool IsDicePoolNotation(string value) => ParseDicePool(value) is not null;

    public static bool IsWithinDiceLimits(ParsedDiceNotation parsed) =>
        parsed.Count <= MaxDiceCount && parsed.Sides <= MaxDiceSides;

    /// <summary>
    /// Trim an oversized notation to the ceilings rather than refusing it; the clamped result
    /// carries the notation of the dice actually thrown (e.g. `500d6` → `100d6`). An in-limit
    /// notation comes back unchanged down to the characters (`1d020` stays `1d020`).
    /// </summary>
    public static ParsedDiceNotation ClampParsedDiceToLimits(ParsedDiceNotation parsed)
    {
        var count = Math.Min(parsed.Count, MaxDiceCount);
        var sides = Math.Min(parsed.Sides, MaxDiceSides);
        if (count == parsed.Count && sides == parsed.Sides) return parsed with { };
        var keep = parsed.Keep is null
            ? null
            : new DiceKeep(parsed.Keep.Highest, Math.Min(parsed.Keep.Count, count));
        var dice = $"{(parsed.Dice.StartsWith("d", StringComparison.Ordinal) ? "" : count.ToString(System.Globalization.CultureInfo.InvariantCulture))}d{sides.ToString(System.Globalization.CultureInfo.InvariantCulture)}{(keep is null ? "" : $"{(keep.Highest ? "kh" : "kl")}{keep.Count}")}";
        var modifierText = parsed.Modifier == 0
            ? ""
            : $"{(parsed.Modifier > 0 ? "+" : "")}{parsed.Modifier}";
        return new ParsedDiceNotation(
            $"{dice}{modifierText}",
            dice,
            count,
            sides,
            parsed.Modifier,
            keep);
    }

    /// <summary>
    /// Throw one fair die from the platform cryptographic RNG (rejection sampling; no face is
    /// favoured). Blueprint `rollDieSecurely`.
    /// </summary>
    public static DieRoller RollDieSecurely => sides =>
    {
        if (sides < 1 || sides > SecureDieRange)
            throw new ArgumentOutOfRangeException(nameof(sides), $"A die needs at least one whole face, received {sides}");
        var limit = SecureDieRange - (SecureDieRange % sides);
        var bytes = new byte[4];
        while (true)
        {
            RandomNumberGenerator.Fill(bytes);
            var draw = (long)BitConverter.ToUInt32(bytes, 0);
            if (draw < limit) return (draw % sides) + 1;
        }
    };

    /// <summary>JS `Math.imul(a, b)`: 32-bit wrapping multiplication (uint bit pattern identical).</summary>
    static uint Imul(uint a, uint b) => unchecked(a * b);

    /// <summary>Blueprint `mulberry32(seed)`: 32-bit PRNG stream of doubles in [0, 1).</summary>
    static Func<double> Mulberry32(uint seed)
    {
        var a = seed;
        return () =>
        {
            a = unchecked(a + 0x6d2b79f5u);
            var t = Imul(a ^ (a >> 15), a | 1u);
            t = unchecked(t + Imul(t ^ (t >> 7), t | 61u)) ^ t;
            return (t ^ (t >> 14)) / 4294967296.0;
        };
    }

    /// <summary>Blueprint `deriveSubSeed(seed, cursor)`: splitmix32 finalization.</summary>
    static uint DeriveSubSeed(long seed, long cursor)
    {
        var seedBits = unchecked((uint)seed);
        var z = unchecked(seedBits + Imul(unchecked((uint)(cursor + 1)), 0x9e3779b9u));
        z = Imul(z ^ (z >> 16), 0x21f0aaadu);
        z = Imul(z ^ (z >> 15), 0x735a2d97u);
        return z ^ (z >> 15);
    }

    /// <summary>
    /// A replayable roller: each die is drawn from its own tick of `seed`, starting at `cursor`,
    /// so the same seed and cursor always throw the same faces.
    /// </summary>
    public static DieRoller SeededDieRoller(long seed, long cursor)
    {
        var tick = cursor;
        return sides => (long)Math.Floor(Mulberry32(DeriveSubSeed(seed, tick++))() * sides) + 1;
    }

    /// <summary>A roller over a [0,1) stream the caller already holds, one draw per die.</summary>
    public static DieRoller DieRollerFrom(Func<double> rng) =>
        sides => (long)Math.Floor(rng() * sides) + 1;

    /// <summary>Throw the dice a parsed notation asks for; a kept pool reports every face and the kept places.</summary>
    public static DiceRollResult RollParsedDice(ParsedDiceNotation parsed, DieRoller? roll = null)
    {
        roll ??= RollDieSecurely;
        var rolls = new List<long>((int)Math.Min(parsed.Count, int.MaxValue));
        for (long index = 0; index < parsed.Count; index++) rolls.Add(roll(parsed.Sides));
        var kept = parsed.Keep is not null ? KeptDice(rolls, parsed.Keep) : null;
        var counted = kept is not null ? kept.Select(i => rolls[i]).ToList() : rolls;
        return new DiceRollResult(
            parsed.Notation,
            rolls,
            parsed.Modifier,
            counted.Sum() + parsed.Modifier,
            kept);
    }

    /// <summary>A rolled pool as text, each die that did not count struck through: `6, 5, ~~1~~, 4`.</summary>
    public static string FormatKeptRolls(IReadOnlyList<long> rolls, IReadOnlyList<int>? kept = null) =>
        string.Join(", ", rolls.Select((face, index) =>
            kept is null || kept.Contains(index) ? face.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"~~{face}~~"));

    /// <summary>Whether a stored kept list reads as places in a roll of `length` dice (in range, ascending, none twice).</summary>
    public static bool IsKeptDice(IReadOnlyList<long>? kept, long length)
    {
        if (kept is null) return false;
        for (var place = 0; place < kept.Count; place++)
        {
            var index = kept[place];
            if (index < 0 || index >= length) return false;
            if (place > 0 && index <= kept[place - 1]) return false;
        }
        return true;
    }

    /// <summary>The places, in throw order, of the dice a keep counts; a tie goes to the die thrown first.</summary>
    public static IReadOnlyList<int> KeptDice(IReadOnlyList<long> rolls, DiceKeep keep)
    {
        var take = (int)Math.Min(keep.Count, rolls.Count);
        return Enumerable.Range(0, rolls.Count)
            .Select(index => (Face: rolls[index], Index: index))
            .OrderBy(entry => keep.Highest ? -entry.Face : entry.Face)
            .ThenBy(entry => entry.Index)
            .Take(take)
            .Select(entry => entry.Index)
            .OrderBy(index => index)
            .ToArray();
    }
}
