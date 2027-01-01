namespace Keepverse.Rpg;

/// <summary>Someone of the player's people who has a name: the hero, or anyone else who grows, wears and learns. There is one
/// kind of person; where they stand is the legion's business.</summary>
/// <param name="Id"><see cref="RunState.HeroId"/> for the hero; never given twice.</param>
public sealed record Person(string Id, string Name, string Species)
{
    public int Xp { get; init; }
    public IReadOnlyDictionary<string, int> Scores { get; init; } = new Dictionary<string, int>();
    public IReadOnlyList<string> Nodes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<Item> Worn { get; init; } = Array.Empty<Item>();
    public IReadOnlyList<string> Traits { get; init; } = Array.Empty<string>();

    /// <summary>Where they are: none with the hero, or <see cref="Resting"/>.</summary>
    public string? Legion { get; init; }
    public const string Resting = "camp";

    /// <summary>What parts of the game keep about them, each under its own id.</summary>
    public Kept Kept { get; init; } = Kept.Nothing;

    public int Level(RpgContent c) => Levels.Of(c, Xp);

    public int PointsLeft(RpgContent c) => c.Attributes.All.Count + c.Tuning.PointsAt(Level(c)) - Scores.Values.Sum();

    public int NodesLeft(RpgContent c) => c.Tuning.NodesPerLevel * (Level(c) - 1) - Nodes.Count;

    /// <summary>What would be worn with this item in the place of its slot.</summary>
    internal IReadOnlyList<Item> WornWith(RpgContent c, Item item) => Worn.Where(i => c.Bases[i.Base].Slot != c.Bases[item.Base].Slot).Append(item).OrderBy(i => c.Bases[i.Base].Slot).ToArray();

    internal Build Build(RpgContent c) => Rpg.Build.Of(c, Name, Species, Level(c), Scores, Nodes, Worn) with { Id = Id, Traits = Traits };
}
