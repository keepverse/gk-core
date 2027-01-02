using System.Collections.Concurrent;

namespace Keepverse.Rpg;

/// <summary>How it is decided whether something comes off that does not always.</summary>
public enum Deciding
{
    /// <summary>Rolled, with pity: less likely at first than it says, and likelier each time it fails, until it cannot fail.</summary>
    Pity,
    /// <summary>A measure fills by the same rate, and then it surely happens.</summary>
    Meter,
}

/// <summary>What somebody is owed by chance, in one thing: how often in a row it failed, or how full the measure is.</summary>
internal readonly record struct Owed(string What, decimal Much);

/// <summary>Chance with pity: it comes as often as it says, and never stays away long.</summary>
public static class Chance
{
    static readonly ConcurrentDictionary<int, decimal> Steps = new();

    /// <summary>So much likelier it gets with each failure, when in the long run it is to come as often as it says.</summary>
    public static decimal Step(decimal chance) => Steps.GetOrAdd((int)(chance * 1000), permille =>
    {
        if (permille <= 0) return 0;
        if (permille >= 1000) return 1;
        // It comes once in so many tries; the more it grows, the fewer that are.
        decimal Tries(decimal step)
        {
            decimal all = 0, still = 1;
            for (var n = 1; still > 0; n++)
            {
                all += still;
                still *= 1 - Math.Min(1, step * n);
                if (still < 0.0000001m) break;
            }
            return all;
        }
        decimal low = 0, high = permille / 1000m;
        for (var i = 0; i < 24; i++)
        {
            var middle = (low + high) / 2;
            if (middle > 0 && Tries(middle) > 1000m / permille) low = middle;
            else high = middle;
        }
        return high;
    });

    /// <summary>How likely the next one is.</summary>
    public static decimal Next(decimal chance, decimal failed) => Math.Min(1, Step(chance) * (failed + 1));
}

/// <summary>Decides how many of some tries come off.</summary>
internal interface IFate
{
    /// <returns>The part of them, from nothing to 1. Whoever only thinks about it gets what it comes to on the whole.</returns>
    decimal Of(Fighter whose, string what, decimal chance, int tries, Deciding by);
}

/// <summary>For a blow that is only thought of: what it comes to on the whole. It knows what anybody can count, a measure and how often
/// something failed, and never a roll.</summary>
internal sealed class Guess : IFate
{
    /// <summary>Something was neither sure to come nor sure to fail.</summary>
    public bool Open { get; private set; }

    public decimal Of(Fighter whose, string what, decimal chance, int tries, Deciding by)
    {
        if (chance <= 0) return 0;
        var owed = whose.Owes(what);
        decimal part;
        if (by == Deciding.Meter)
        {
            var full = owed + chance * tries;
            part = Math.Floor(full) / tries;
            whose.Owe(what, full - Math.Floor(full));
        }
        else part = tries == 1 ? Chance.Next(chance, owed) : chance;
        Open |= part is > 0 and < 1 && by == Deciding.Pity;
        return part;
    }
}

/// <summary>For a blow that is struck. Every roll has its place in the story of the fight, so the same orders always give the same fight.</summary>
internal sealed class Rolls : IFate
{
    readonly BattleState _s;
    public Rolls(BattleState s) => _s = s;

    public decimal Of(Fighter whose, string what, decimal chance, int tries, Deciding by)
    {
        if (chance <= 0) return 0;
        var (owed, came) = (whose.Owes(what), 0);
        if (by == Deciding.Meter)
        {
            owed += chance * tries;
            came = (int)Math.Floor(owed);
            owed -= came;
        }
        else
        {
            const int Fine = 1_000_000;
            var draw = RandomStream.Of(_s.Seed, FormattableString.Invariant($"chance/{_s.Rolled++}"));
            for (var i = 0; i < tries; i++)
            {
                var comes = draw.Below(Fine) < (int)(Chance.Next(chance, owed) * Fine);
                owed = comes ? 0 : owed + 1;
                if (comes) came++;
            }
        }
        whose.Owe(what, owed);
        return (decimal)came / tries;
    }
}
