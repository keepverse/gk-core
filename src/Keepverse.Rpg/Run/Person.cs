using Keepverse.Roster;

namespace Keepverse.Rpg;

/// <summary>How somebody came to the player. Nobody appears without it, but for the hero.</summary>
/// <param name="Rarity">How hard they were to call.</param>
/// <param name="From">Where they came from.</param>
/// <param name="Locked">The player holds them fast: nothing that takes people takes them.</param>
public sealed record Origin(Rung Rarity, bool Shining, string From, bool Locked = false);

/// <summary>Someone of the player's people who has a name: the hero, or anyone else who grows, wears and learns. There is one
/// kind of person; where they stand is the legion's business.</summary>
/// <param name="Id"><see cref="RunState.HeroId"/> for the hero; never given twice.</param>
public sealed record Person(string Id, string Name, string Species)
{
    public int Xp { get; init; }
    public IReadOnlyDictionary<string, int> Scores { get; init; } = new Dictionary<string, int>();
    public IReadOnlyList<string> Nodes { get; init; } = Array.Empty<string>();
    /// <summary>Every node they ever paid for.</summary>
    public IReadOnlyList<string> Paid { get; init; } = Array.Empty<string>();
    public IReadOnlyList<Item> Worn { get; init; } = Array.Empty<Item>();
    /// <summary>How often they began anew with their points or their nodes.</summary>
    public int Again { get; init; }
    /// <summary>The learned skills they chose to take into a fight; none for who never chose.</summary>
    public IReadOnlyList<string>? Carries { get; init; }
    public IReadOnlyList<string> Traits { get; init; } = Array.Empty<string>();

    /// <summary>Where they are: none with the hero, or <see cref="Resting"/>.</summary>
    public string? Legion { get; init; }
    public const string Resting = "camp";

    /// <summary>None for the hero.</summary>
    public Origin? Origin { get; init; }

    /// <summary>What parts of the game keep about them, each under its own id.</summary>
    public Kept Kept { get; init; } = Kept.Nothing;

    public int Level(RpgContent c) => Levels.Of(c, Xp);

    public int PointsLeft(RpgContent c) => c.Attributes.All.Count + c.Tuning.PointsAt(Xp) - Scores.Values.Sum();

    /// <summary>What a node still asks of them.</summary>
    public IReadOnlyDictionary<string, int> PriceOf(NodeEntry node) => Paid.Contains(node.Id) ? new Dictionary<string, int>() : node.Asks;

    /// <summary>The nodes they could open now with what the band has.</summary>
    public int NodesLeft(RpgContent c, RunState run) => c.Nodes.All.Count(n => !Nodes.Contains(n.Id) && Tree.Linked(c, Nodes, n) && Tree.Earned(Scores, n) && Stock.Short(c, run, PriceOf(n)) is null);

    /// <summary>What would be worn with this item in the place of its slot.</summary>
    internal IReadOnlyList<Item> WornWith(RpgContent c, Item item) => Worn.Where(i => c.Bases[i.Base].Slot != c.Bases[item.Base].Slot).Append(item).OrderBy(i => c.Bases[i.Base].Slot).ToArray();

    internal Build Build(RpgContent c) => Rpg.Build.Of(c, Name, Species, Level(c), Scores, Nodes, Worn, Carries) with { Id = Id, Traits = Traits };
}
