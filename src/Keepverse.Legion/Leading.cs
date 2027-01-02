namespace Keepverse.Legion;

/// <summary>A stack, as far as leading it goes.</summary>
/// <param name="Free">Its kind may stand among the bodies nobody needs to lead.</param>
/// <param name="Each">What one body asks of every attribute's leadership. It is fixed by the species and never grows.</param>
public sealed record Led(string Id, int Bodies, bool Free, IReadOnlyDictionary<string, decimal> Each);

/// <summary>Someone who leads.</summary>
/// <param name="Has">Their leadership, by attribute.</param>
/// <param name="Own">The stacks they manage, in their order.</param>
/// <param name="Helps">What they have left goes to the others.</param>
public sealed record Leader(string Id, IReadOnlyDictionary<string, decimal> Has, IReadOnlyList<string> Own, bool Helps);

/// <param name="Covered">Bodies that ask nothing, because a legion has some for free.</param>
/// <param name="Paid">Bodies somebody leads.</param>
/// <param name="Unrest">Percent that everyone in the legion obeys less because of all who have nobody to lead them.</param>
public sealed record Share(int Bodies, int Covered, int Paid, decimal Unrest)
{
    public int Short => Bodies - Covered - Paid;
    /// <summary>Percent of the stack itself that is led, in tenths, never told too low.</summary>
    public decimal Led => Bodies == 0 ? 100 : Math.Ceiling(1000m * (Covered + Paid) / Bodies) / 10;
    /// <summary>Percent it obeys.</summary>
    public decimal Control => Led * (100 - Unrest) / 100;
}

/// <param name="Stacks">How each is led.</param>
/// <param name="Left">What every leader has left, by attribute.</param>
public sealed record Standing(IReadOnlyDictionary<string, Share> Stacks, IReadOnlyDictionary<string, IReadOnlyDictionary<string, decimal>> Left);

/// <summary>Who of a legion obeys. A whole body is led or it is not; on one that stays unled nothing is spent.</summary>
public static class Leading
{
    /// <param name="stacks">In the player's order: the first are covered and paid for first.</param>
    /// <param name="free">How many bodies of a legion ask nothing.</param>
    /// <param name="spreads">How much of what is missing everybody feels, in percent. It is weighed by what the unled ask: one
    /// dragon nobody can lead troubles a legion more than one spearman.</param>
    public static Standing Of(IReadOnlyList<Led> stacks, IReadOnlyList<Leader> leaders, int free, int spreads = 0)
    {
        var covered = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in stacks)
        {
            covered[s.Id] = s.Free ? Math.Min(free, s.Bodies) : 0;
            free -= covered[s.Id];
        }
        var paid = stacks.ToDictionary(s => s.Id, _ => 0, StringComparer.Ordinal);
        var left = leaders.ToDictionary(l => l.Id, l => l.Has.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var l in leaders)
            foreach (var s in l.Own.Select(id => stacks.First(s => s.Id == id))) Pay(s, left[l.Id]);
        foreach (var l in leaders.Where(l => l.Helps))
            foreach (var s in stacks) Pay(s, left[l.Id]);
        var (all, missing) = (stacks.Sum(s => s.Bodies * s.Each.Values.Sum()), stacks.Sum(s => (s.Bodies - covered[s.Id] - paid[s.Id]) * s.Each.Values.Sum()));
        var unrest = all == 0 ? 0 : Math.Round(spreads * missing / all, 1);
        return new(stacks.ToDictionary(s => s.Id, s => new Share(s.Bodies, covered[s.Id], paid[s.Id], unrest), StringComparer.Ordinal),
            left.ToDictionary(l => l.Key, l => (IReadOnlyDictionary<string, decimal>)l.Value, StringComparer.Ordinal));

        void Pay(Led s, Dictionary<string, decimal> has)
        {
            var bodies = s.Each.Where(e => e.Value > 0).Aggregate(s.Bodies - covered[s.Id] - paid[s.Id], (n, e) => (int)Math.Min(n, Math.Floor(has.GetValueOrDefault(e.Key) / e.Value)));
            if (bodies <= 0) return;
            paid[s.Id] += bodies;
            foreach (var (attribute, each) in s.Each) has[attribute] = has.GetValueOrDefault(attribute) - each * bodies;
        }
    }

    /// <summary>What one body asks: its price, parted among the attributes the way its kind is.</summary>
    /// <param name="least">A part smaller than this asks nothing.</param>
    public static IReadOnlyDictionary<string, decimal> Asks(decimal price, IReadOnlyDictionary<string, int> share, int whole, int least) =>
        share.Where(x => x.Value >= least).ToDictionary(x => x.Key, x => price * x.Value / whole, StringComparer.Ordinal);
}
