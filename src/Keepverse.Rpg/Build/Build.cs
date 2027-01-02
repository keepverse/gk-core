namespace Keepverse.Rpg;

/// <summary>One thing that was made once: a base, its affixes, and the level that scales both.</summary>
public sealed record Item(string Id, string Base, Rarity Rarity, int Level, IReadOnlyList<string> Affixes, string? Fabled = null)
{
    /// <summary>The name of whoever wore it and is dead.</summary>
    public string? Once { get; init; }
}

/// <summary>Everything an actor is before a battle touches it, whoever it is and wherever it stands; the contributors
/// turn it into numbers.</summary>
/// <param name="Bodies">How many of the species stand here. One may still be anyone; what makes someone unique is the rest.</param>
/// <param name="Learns">Skills it can earn with its scores, beyond those it was born with.</param>
/// <param name="Traits">What it alone has, and its kind has not.</param>
/// <param name="Manager">Whose gifts for troops reach this actor.</param>
/// <param name="Id">Who of the player's people this is; none for anyone else.</param>
public sealed record Build(string Species, string Name, int Level, Side Side, int Bodies, IReadOnlyDictionary<string, int> Scores,
    IReadOnlyList<string> Nodes, IReadOnlyList<Item> Gear, IReadOnlyList<string> Learns, IReadOnlyList<string> Traits, Build? Manager = null, string? Id = null)
{
    /// <summary>What systems know of this actor beyond the build, each under its own id.</summary>
    public Kept Known { get; init; } = Kept.Nothing;

    static readonly IReadOnlyDictionary<string, int> NoScores = new Dictionary<string, int>();

    /// <summary>It has a name and a growth of its own. Pages ask this to draw it; no rule does.</summary>
    public bool Unique => Scores.Count > 0;

    /// <summary>Someone with scores, nodes and gear of their own.</summary>
    /// <param name="carries">The learned skills they take into a fight; without it those that asked most of them.</param>
    public static Build Of(RpgContent content, string name, string species, int level, IReadOnlyDictionary<string, int> scores,
        IReadOnlyList<string> nodes, IReadOnlyList<Item> gear, IReadOnlyList<string>? carries = null) =>
        new(species, name, level, Side.Warband, 1, scores, nodes, gear, Skillset.Carried(content, species, scores, carries), Array.Empty<string>());

    /// <summary>Nameless bodies of one species.</summary>
    public static Build Stack(RpgContent content, string species, int level, int bodies, Side side, Build? manager = null) =>
        new(species, content.Species[species].Name, level, side, bodies, NoScores, Array.Empty<string>(), Array.Empty<Item>(), Array.Empty<string>(), Array.Empty<string>(), manager);

    /// <summary>The scores of someone of this level who spends every point the way its species does: each score by its
    /// share, what is left over to those who were cut shortest.</summary>
    /// <param name="leans">An attribute they love beside what their kind does, so that two of one kind are not the same.</param>
    public static IReadOnlyDictionary<string, int> ScoresOf(RpgContent content, string species, int level, string? leans = null)
    {
        var (share, points) = (content.Species[species].Share, content.Tuning.PointsAt(level));
        if (leans is not null)
            share = content.Attributes.All.ToDictionary(a => a.Id, a => share.GetValueOrDefault(a.Id) * (100 - content.Tuning.Leaning) / 100 + (a.Id == leans ? SpeciesEntry.WholeShare * content.Tuning.Leaning / 100 : 0));
        var scores = new SortedDictionary<string, int>(content.Attributes.All.ToDictionary(a => a.Id, a => 1 + points * share.GetValueOrDefault(a.Id) / SpeciesEntry.WholeShare), StringComparer.Ordinal);
        var left = points + scores.Count - scores.Values.Sum();
        foreach (var id in share.OrderByDescending(x => points * x.Value % SpeciesEntry.WholeShare).ThenBy(x => x.Key, StringComparer.Ordinal).Take(left).Select(x => x.Key)) scores[id]++;
        return scores;
    }
}
