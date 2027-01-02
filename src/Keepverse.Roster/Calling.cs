namespace Keepverse.Roster;

/// <summary>The ten rungs of how rare something is, the commonest first. It says how hard someone is to call, never how strong
/// they are.</summary>
public enum Rung { Chaff, Sprout, Grafted, Cultivated, Fused, Chimeric, Heirloom, Firstseed, Sunwoven, Almanac }

/// <summary>How many calls went by since one of these rungs or a rarer one came. The player sees them.</summary>
public sealed record Waited(int SinceHeirloom, int SinceSunwoven)
{
    public static readonly Waited None = new(0, 0);
}

/// <param name="PerMille">The chance of each rung in a thousandth; what is left over is the commonest.</param>
/// <param name="SureHeirloom">Within so many calls one of that rung or a rarer one comes for sure.</param>
/// <param name="SureSunwoven">The same.</param>
/// <param name="RampFrom">From this call on a Sunwoven grows likelier with each.</param>
/// <param name="Ramp">By so many thousandths.</param>
/// <param name="FloorOfTen">The least of the best of ten called at once.</param>
public sealed record CallingRates(IReadOnlyDictionary<Rung, int> PerMille, int SureHeirloom, int SureSunwoven, int RampFrom, int Ramp, Rung FloorOfTen)
{
    public int Of(Rung rung) => rung == Rung.Chaff ? 1000 - PerMille.Where(x => x.Key != Rung.Chaff).Sum(x => x.Value) : PerMille.GetValueOrDefault(rung);
}

/// <summary>The altar's dice, from the old summoning as it was: ten rungs, two sure calls with their counters, a ramp, and a
/// floor for ten at once. All of it comes from a seed.</summary>
public static class Calling
{
    /// <summary>Calls so many. A rung nobody stands on gives the next commoner one, and the counters follow what was really
    /// given.</summary>
    /// <param name="stands">Whether anyone can be called on this rung.</param>
    /// <param name="least">The first of them is of this rung at least.</param>
    public static (IReadOnlyList<Rung> Came, Waited Waited) Roll(CallingRates rates, int count, Waited waited, Func<Rung, bool> stands, RandomStream draw, Rung least = Rung.Chaff)
    {
        var came = new List<Rung>(count);
        for (var i = 0; i < count; i++)
        {
            var rung = One(rates, waited, draw);
            if (count >= 10 && i == count - 1 && rung < rates.FloorOfTen && came.All(r => r < rates.FloorOfTen)) rung = rates.FloorOfTen;
            if (i == 0 && rung < least) rung = least;
            rung = Given(rung, stands);
            waited = After(waited, rung);
            came.Add(rung);
        }
        return (came, waited);
    }

    static Rung One(CallingRates rates, Waited waited, RandomStream draw)
    {
        var roll = draw.Below(1000);
        foreach (var (rung, perMille) in Chances(rates, waited))
            if ((roll -= perMille) < 0) return rung;
        return Rung.Chaff;
    }

    /// <summary>What the next call can give, the rarest first, in thousandths.</summary>
    static IReadOnlyList<(Rung Rung, int PerMille)> Chances(CallingRates rates, Waited waited)
    {
        var call = waited.SinceSunwoven + 1;
        if (call >= rates.SureSunwoven) return new[] { (Rung.Sunwoven, 1000) };
        var chances = new List<(Rung, int)>();
        // The ramp takes from the commonest: everything rarer keeps its place.
        var (left, more) = (1000, Math.Max(0, call - rates.RampFrom + 1) * rates.Ramp);
        for (var rung = Rung.Almanac; rung >= Rung.Chaff; rung--)
        {
            var sure = rung == Rung.Heirloom && waited.SinceHeirloom + 1 >= rates.SureHeirloom || rung == Rung.Chaff;
            var perMille = sure ? left : Math.Min(left, rates.Of(rung) + (rung == Rung.Sunwoven ? more : 0));
            chances.Add((rung, perMille));
            left -= perMille;
            // With a sure Heirloom nothing commoner is left, and what is rarer than it has had its turn.
            if (sure) break;
        }
        return chances;
    }

    /// <summary>What a long row of calls gives for each, in thousandths: the bare chances, the ramp and the sure calls together.</summary>
    public static IReadOnlyDictionary<Rung, decimal> InTheLongRun(CallingRates rates, Func<Rung, bool> stands)
    {
        var at = new Dictionary<Waited, double> { [Waited.None] = 1 };
        var given = Enum.GetValues<Rung>().ToDictionary(r => r, _ => 0.0);
        const int Settling = 400, Counting = 600;
        for (var n = 0; n < Settling + Counting; n++)
        {
            var next = new Dictionary<Waited, double>();
            foreach (var (waited, weight) in at)
                foreach (var (rung, perMille) in Chances(rates, waited).Where(c => c.PerMille > 0))
                {
                    var (came, part) = (Given(rung, stands), weight * perMille / 1000);
                    if (n >= Settling) given[came] += part;
                    var then = After(waited, came);
                    next[then] = next.GetValueOrDefault(then) + part;
                }
            at = next;
        }
        return given.Where(g => g.Value > 0).ToDictionary(g => g.Key, g => Math.Round((decimal)(g.Value * 1000 / Counting), 1));
    }

    static Waited After(Waited waited, Rung came) => new(came >= Rung.Heirloom ? 0 : waited.SinceHeirloom + 1, came >= Rung.Sunwoven ? 0 : waited.SinceSunwoven + 1);

    static Rung Given(Rung rung, Func<Rung, bool> stands)
    {
        for (; rung > Rung.Chaff; rung--)
            if (stands(rung)) return rung;
        return Rung.Chaff;
    }
}
