namespace Keepverse.Rpg;

/// <summary>What one body has left of one pool.</summary>
/// <param name="Most">What it could have, when it was last looked at. What a pool that runs low does to it is not in this.</param>
public sealed record Fill(int Left, int Most);

/// <summary>What one body of somebody has left, by pool. Whoever a part of the game or a fight asks about has it in
/// <see cref="Build.Known"/>; an enemy has none of it there, for they come full.</summary>
public sealed record Fills(IReadOnlyDictionary<string, Fill> By)
{
    /// <summary>The same with so much more, or less: never more than the most, never less than nothing.</summary>
    public Fills Moved(string pool, int by) => By.TryGetValue(pool, out var f) ? With(pool, f with { Left = (int)Math.Clamp((long)f.Left + by, 0, f.Most) }) : this;

    Fills With(string pool, Fill fill) => new(new SortedDictionary<string, Fill>(By.ToDictionary(x => x.Key, x => x.Key == pool ? fill : x.Value), StringComparer.Ordinal));

    /// <summary>What each of them has once so many others stand among them: the average, rounded down, so that nobody gains by parting and
    /// coming together again.</summary>
    /// <param name="others">None for those who come full.</param>
    public Fills Among(int bodies, Fills? others, int more) => new(new SortedDictionary<string, Fill>(By.ToDictionary(x => x.Key, x =>
        x.Value with { Left = (int)(((long)x.Value.Left * bodies + (long)(others?.By.GetValueOrDefault(x.Key)?.Left ?? x.Value.Most) * more) / (bodies + more)) }), StringComparer.Ordinal));

    public bool Same(Fills other) => By.Count == other.By.Count && By.All(x => other.By.GetValueOrDefault(x.Key) == x.Value);
}

/// <summary>What everybody who is the player's has left, by the id of a person or a stack. Whoever is not in it has just come, and is full.</summary>
public sealed record PoolState(IReadOnlyDictionary<string, Fills> Who)
{
    public static readonly PoolState New = new(new Dictionary<string, Fills>());
    public static PoolState Of(RunState run) => run.Kept.Of<PoolState>(PoolPart.Name) ?? New;
    public static Fills? Of(RunState run, string who) => Of(run).Who.GetValueOrDefault(who);

    public RunState In(RunState run) => run with { Kept = run.Kept.With(PoolPart.Name, this) };
    public PoolState With(string who, Fills fills) => new(new SortedDictionary<string, Fills>(Who.ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal) { [who] = fills });
}
