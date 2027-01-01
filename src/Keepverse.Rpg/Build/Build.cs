namespace Keepverse.Rpg;

/// <summary>One thing that was made once: a base, its affixes, and the level that scales both.</summary>
public sealed record Item(string Id, string Base, Rarity Rarity, int Level, IReadOnlyList<string> Affixes, string? Fabled = null);

/// <summary>Everything an actor is before a battle touches it. Hero, troops and enemies are all one of these;
/// the contributors turn it into numbers.</summary>
/// <param name="Body">A species or a unit.</param>
/// <param name="Captain">Whose troop gifts reach this actor.</param>
public sealed record Build(string Body, string Name, int Level, Side Side, int Bodies, bool Elite, IReadOnlyDictionary<string, int> Scores,
    IReadOnlyList<string> Nodes, IReadOnlyList<Item> Gear, IReadOnlyList<string> Skills, Build? Captain = null)
{
    static readonly IReadOnlyDictionary<string, int> NoScores = new Dictionary<string, int>();

    public static Build Hero(RpgContent content, string name, string species, int level, IReadOnlyDictionary<string, int> scores,
        IReadOnlyList<string> nodes, IReadOnlyList<Item> gear) =>
        new(species, name, level, Side.Warband, 0, false, scores, nodes, gear, content.Tuning.HeroSkills);

    public static Build Troop(RpgContent content, Build captain)
    {
        var unit = content.Units[content.Species[captain.Body].Troop];
        return new(unit.Id, unit.Name, captain.Level, Side.Warband, content.Tuning.TroopBodies, false, NoScores, Array.Empty<string>(), Array.Empty<Item>(), unit.Skills, captain);
    }

    public static Build Foe(RpgContent content, string unit, int level, int bodies) =>
        new(unit, content.Units[unit].Name, level, Side.Enemy, bodies, false, NoScores, Array.Empty<string>(), Array.Empty<Item>(), content.Units[unit].Skills);

    /// <param name="wears">It gets this item's affixes, whatever their needs.</param>
    /// <param name="nodes">Tree nodes it has, whatever their needs.</param>
    public static Build EliteFoe(RpgContent content, string unit, int level, string name, Item? wears, IReadOnlyList<string> nodes) =>
        Foe(content, unit, level, 1) with { Elite = true, Name = name, Gear = wears is null ? Array.Empty<Item>() : new[] { wears }, Nodes = nodes };
}
