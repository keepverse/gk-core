namespace Keepverse.Roster;

/// <summary>How much somebody trusts whom they serve. What a rank gives is the pack's.</summary>
/// <param name="From">The loyalty it begins at.</param>
public sealed record PactRank(string Id, string Name, int From);

/// <summary>The temper somebody is born with. Each number is a percent of what anybody else would feel.</summary>
/// <param name="Gain">Of what wins and rituals bring.</param>
/// <param name="Decay">Of what a hungry day takes.</param>
/// <param name="Upkeep">Of what they eat.</param>
public sealed record Temper(string Id, string Name, string Text, int Gain, int Decay, int Upkeep);

/// <param name="Most">The end of the scale, which begins at nothing.</param>
/// <param name="Begins">The loyalty of a pact just made.</param>
/// <param name="Refuses">With less, they will not march.</param>
/// <param name="Hungry">What a day without food takes. It never takes the last of it: only defeat makes anyone refuse.</param>
/// <param name="Places">How many pacts can be kept from the start.</param>
/// <param name="PlacePrice">The price of the first place more; the next costs twice that, and so on.</param>
public sealed record PactRules(int Most, int Begins, int Refuses, int Won, int Lost, int Ritual, int Hungry, int Places, int PlacePrice, IReadOnlyList<PactRank> Ranks, IReadOnlyList<Temper> Tempers);

/// <param name="Bound">They serve. Whoever does not waits in camp, asks for nothing and forgets nothing.</param>
public sealed record Pact(int Loyalty, bool Bound);

/// <summary>Loyalty from the old contracts, as they were: won by marching and winning, lost by defeat, never rolled, and never
/// lost for not playing.</summary>
public static class Pacts
{
    public static Pact Fought(PactRules r, Pact was, Temper temper, bool won) => was with { Loyalty = Math.Clamp(was.Loyalty + (won ? r.Won * temper.Gain / 100 : -r.Lost), 0, r.Most) };

    /// <summary>A ritual mends what defeats took. More than they came with is only won by serving.</summary>
    public static Pact Honoured(PactRules r, Pact was, Temper temper) => was with { Loyalty = Math.Max(was.Loyalty, Math.Min(r.Begins, was.Loyalty + r.Ritual * temper.Gain / 100)) };

    public static Pact Starved(PactRules r, Pact was, Temper temper) => was with { Loyalty = Math.Max(Math.Min(was.Loyalty, r.Refuses), was.Loyalty - r.Hungry * temper.Decay / 100) };

    /// <summary>None below the first.</summary>
    public static PactRank? RankOf(PactRules r, Pact p) => r.Ranks.LastOrDefault(x => p.Loyalty >= x.From);

    public static PactRank? Next(PactRules r, Pact p) => r.Ranks.FirstOrDefault(x => p.Loyalty < x.From);

    public static bool Refuses(PactRules r, Pact p) => p.Loyalty < r.Refuses;

    public static int PriceOfPlace(PactRules r, int bought) => r.PlacePrice * (bought + 1);
}
