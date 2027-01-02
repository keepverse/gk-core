using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>What one back carries, and how full that makes it.</summary>
/// <param name="Level">The id of a level of burden.</param>
/// <param name="Share">Percent of its load or of its slots, whichever is more.</param>
public sealed record Burden(string Level, int Share, Pack Pack);

/// <summary>Something that lies somewhere.</summary>
/// <param name="From">Where it came from, for what lies on the ground.</param>
/// <param name="Item">The piece itself, when it is gear.</param>
/// <param name="ByHand">The player put it on the ground, so it stays there; anything else is picked up as soon as there is room.</param>
public sealed record Heap(string Id, int N, string? From = null, Item? Item = null, bool ByHand = false)
{
    public const string Spoils = "spoils";
    public const string Yours = "yours";
}

/// <summary>What the last fight brought, and what it cost.</summary>
/// <param name="Taken">From the backs of the beaten.</param>
/// <param name="Parts">From their bodies.</param>
/// <param name="Lost">Left behind on a field that was lost.</param>
/// <param name="Gone">With those who left.</param>
/// <param name="Stolen">Carried off by an enemy, whoever won.</param>
public sealed record Brought(bool Won, Pack Taken, Pack Parts, IReadOnlyList<Heap> Lost, IReadOnlyList<Heap> Gone, IReadOnlyList<Heap>? Stolen = null)
{
    public static readonly Brought Nothing = new(false, Packs.Empty, Packs.Empty, Array.Empty<Heap>(), Array.Empty<Heap>());
}

/// <summary>Bodies who would march along, for goods.</summary>
public sealed record Hire(string Species, int Bodies);

/// <summary>Somebody who comes with a cart. Their wants are known long before they come, their cart only once they are there.</summary>
/// <param name="Number">Which of them it is, from 1.</param>
/// <param name="Step">After so many units of one good, they want the next less.</param>
/// <param name="Given">What they have taken already.</param>
/// <param name="Food">What they sell of what everybody needs.</param>
public sealed record Peddler(int Number, string Name, IReadOnlyList<string> Craves, IReadOnlyList<string> Enough, int Step, Pack Given, IReadOnlyList<Item>? Gear = null, IReadOnlyList<Hire>? People = null, Pack? Food = null);

/// <summary>What the band keeps in a save. How much of everything there is stays the run's own: a pack only says who has it.</summary>
/// <param name="Backs">As last packed, by the id of the stack.</param>
/// <param name="ByHand">What the player put on a back, by the same ids.</param>
/// <param name="Ground">What does not fit, or was put down. Of no use to anyone until it is picked up, and gone when the next fight begins.</param>
/// <param name="Fights">How many have ended since the last peddler went.</param>
/// <param name="Fresh">Ids of gear won in the last fight or bought since. Until the next one it is not taken for old gear.</param>
/// <param name="Larder">None before a band has been given its first food.</param>
public sealed record BandState(IReadOnlyDictionary<string, Burden> Backs, IReadOnlyDictionary<string, Pack> ByHand, IReadOnlyList<Heap> Ground, Brought? Last, int Fights, Peddler? Peddler, IReadOnlyList<string>? Fresh = null, Larder? Larder = null)
{
    public static readonly BandState New = new(new Dictionary<string, Burden>(), new Dictionary<string, Pack>(), Array.Empty<Heap>(), null, 0, null);
    public static BandState? Of(RunState run) => run.Kept.Of<BandState>(BandPart.Name);
    public RunState In(RunState run) => run with { Kept = run.Kept.With(BandPart.Name, this) };
}

/// <summary>Sums of packs. They are always in the order of their ids and never hold nothing of something.</summary>
internal static class Packs
{
    public static readonly Pack Empty = new SortedDictionary<string, int>(StringComparer.Ordinal);

    public static Pack Of(IEnumerable<(string Id, int N)> all) =>
        new SortedDictionary<string, int>(all.GroupBy(x => x.Id).Select(g => (g.Key, N: g.Sum(x => x.N))).Where(x => x.N > 0).ToDictionary(x => x.Key, x => x.N), StringComparer.Ordinal);

    static IEnumerable<(string Id, int N)> Each(this Pack pack) => pack.Select(x => (x.Key, x.Value));

    public static Pack Plus(this Pack a, Pack b) => b.Count == 0 ? a : Of(a.Each().Concat(b.Each()));
    public static Pack Minus(this Pack a, Pack b) => b.Count == 0 ? a : Of(a.Each().Concat(b.Each().Select(x => (x.Id, -x.N))));
    /// <summary>So much of it as goes with <paramref name="part"/> of <paramref name="whole"/> bodies.</summary>
    public static Pack Part(this Pack a, int part, int whole) => Of(a.Each().Select(x => (x.Id, (int)((long)x.N * part / whole))));
    public static bool Same(this Pack a, Pack b) => a.Count == b.Count && a.All(x => b.TryGetValue(x.Key, out var n) && n == x.Value);
}
