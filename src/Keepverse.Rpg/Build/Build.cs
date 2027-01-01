namespace Keepverse.Rpg;

/// <summary>One thing that was made once: a base, its affixes, and the level that scales both.</summary>
public sealed record Item(string Id, string Base, Rarity Rarity, int Level, IReadOnlyList<string> Affixes, string? Fabled = null);

/// <summary>Everything an actor is before a battle touches it, whoever it is and wherever it stands; the contributors
/// turn it into numbers.</summary>
/// <param name="Bodies">How many of the species stand here. One may still be anyone; what makes someone unique is the rest.</param>
/// <param name="Learns">Skills it can earn with its scores, beyond those it was born with.</param>
/// <param name="Manager">Whose gifts for troops reach this actor.</param>
public sealed record Build(string Species, string Name, int Level, Side Side, int Bodies, bool Elite, IReadOnlyDictionary<string, int> Scores,
    IReadOnlyList<string> Nodes, IReadOnlyList<Item> Gear, IReadOnlyList<string> Learns, Build? Manager = null)
{
    static readonly IReadOnlyDictionary<string, int> NoScores = new Dictionary<string, int>();

    /// <summary>It has a name and a growth of its own. Pages ask this to draw it; no rule does.</summary>
    public bool Unique => Learns.Count > 0 || Elite;

    /// <summary>Someone with scores, nodes and gear of their own.</summary>
    public static Build Of(RpgContent content, string name, string species, int level, IReadOnlyDictionary<string, int> scores,
        IReadOnlyList<string> nodes, IReadOnlyList<Item> gear) =>
        new(species, name, level, Side.Warband, 1, false, scores, nodes, gear, content.Tuning.Learn);

    /// <summary>Nameless bodies of one species.</summary>
    public static Build Stack(RpgContent content, string species, int level, int bodies, Side side, Build? manager = null) =>
        new(species, content.Species[species].Name, level, side, bodies, false, NoScores, Array.Empty<string>(), Array.Empty<Item>(), Array.Empty<string>(), manager);

    /// <param name="wears">It gets this item's affixes, whatever their needs.</param>
    /// <param name="nodes">Tree nodes it has, whatever their needs.</param>
    public static Build EliteFoe(RpgContent content, string species, int level, string name, Item? wears, IReadOnlyList<string> nodes) =>
        Stack(content, species, level, 1, Side.Enemy) with { Elite = true, Name = name, Gear = wears is null ? Array.Empty<Item>() : new[] { wears }, Nodes = nodes };
}
