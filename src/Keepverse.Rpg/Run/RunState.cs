using System.Text.Json.Serialization;

namespace Keepverse.Rpg;

/// <summary>A battle as a save keeps it: how it started, and what the player ordered.</summary>
public sealed record BattleLog(Fight Fight, IReadOnlyList<BattleCommand> Commands);

/// <summary>Drops waiting for a choice.</summary>
/// <param name="Forgone">Prizes that are not there because the hero fell.</param>
public sealed record Spoils(IReadOnlyList<Item> Items, int Forgone = 0);

/// <summary>How the last contract ended.</summary>
public sealed record News(bool Won, int Xp, bool Levelled);

/// <summary>A captain the last board showed, and how it would have met the hero.</summary>
public sealed record Captain(string Species, string Opening);

/// <summary>Nameless bodies of one species that belong to the player.</summary>
/// <param name="Id">Its own for as long as it lasts, and never given again.</param>
/// <param name="Legion">Where it stands: none with the hero, or the id of a legion that was split off.</param>
public sealed record Stack(string Id, string Species, int Bodies, string? Legion = null);

/// <summary>One player's whole game. Commands turn it into a new one; it is never changed.</summary>
public sealed record RunState
{
    public const int CurrentVersion = 4;

    public int Version { get; init; } = CurrentVersion;
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public ulong Seed { get; init; }

    /// <summary>The stream for one thing drawn in the time of one contract.</summary>
    public RandomStream Draw(string what, string forWhom = "") => RandomStream.Of(Seed, FormattableString.Invariant($"{what}/{Contract}/{forWhom}"));
    public string Name { get; init; } = "";
    public string Species { get; init; } = "";
    public IReadOnlyDictionary<string, int> Scores { get; init; } = new Dictionary<string, int>();
    public IReadOnlyList<string> Nodes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<Item> Worn { get; init; } = Array.Empty<Item>();
    public IReadOnlyList<Item> Bag { get; init; } = Array.Empty<Item>();
    /// <summary>Everyone without a name, wherever they stand, in the order of their places.</summary>
    public IReadOnlyList<Stack> Stacks { get; init; } = Array.Empty<Stack>();
    /// <summary>How many stacks there ever were, for the id of the next.</summary>
    public int Born { get; init; }

    public const string HeroId = "hero";
    public static string StackId(int born) => FormattableString.Invariant($"stack-{born}");

    /// <summary>With one more stack beside those there are.</summary>
    public RunState WithStack(string species, int bodies, string? legion = null) =>
        this with { Born = Born + 1, Stacks = Stacks.Append(new Stack(StackId(Born + 1), species, bodies, legion)).ToArray() };
    /// <summary>Parts of creatures and whatever else can be carried, by id.</summary>
    public IReadOnlyDictionary<string, int> Goods { get; init; } = new Dictionary<string, int>();
    public int Xp { get; init; }
    public int Won { get; init; }
    /// <summary>The highest contract won.</summary>
    public int Best { get; init; }
    /// <summary>Counts boards of offers; every random stream is numbered by it.</summary>
    public int Contract { get; init; } = 1;
    public IReadOnlyList<Offer> Offers { get; init; } = Array.Empty<Offer>();
    /// <summary>Of the last board drawn, so that the next one is different.</summary>
    public IReadOnlyList<Captain> Captains { get; init; } = Array.Empty<Captain>();
    /// <summary>Names of captains who fell, and do not come back while there are others.</summary>
    public IReadOnlyList<string> Fallen { get; init; } = Array.Empty<string>();
    /// <summary>Fabled items shown to this hero, by id, since all that could be were last seen.</summary>
    public IReadOnlyList<string> Seen { get; init; } = Array.Empty<string>();
    /// <summary>The contract being carried out.</summary>
    public Offer? Taken { get; init; }
    public BattleLog? Battle { get; init; }
    public Spoils? Spoils { get; init; }
    public News? News { get; init; }

    /// <summary>What parts of the game keep in a save, each under its own id.</summary>
    public Kept Kept { get; init; } = Kept.Nothing;

    /// <summary>The battle now, so that a command need not replay it. Never saved: the log is the truth.</summary>
    [JsonIgnore]
    public BattleState? Live { get; init; }

    /// <summary>What the host keeps this run under, for pages to pass on.</summary>
    [JsonIgnore]
    public string? Save { get; init; }

    public string Place => Battle is not null ? "battle" : Spoils is not null ? "drop" : Out ?? "camp";

    /// <summary>Where the player is when not at camp: the page of the part that led them out.</summary>
    public string? Out { get; init; }

    /// <summary>This run with more to carry.</summary>
    internal RunState Carrying(IEnumerable<KeyValuePair<string, int>> goods) => this with
    {
        Goods = new SortedDictionary<string, int>(Goods.Concat(goods).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value)), StringComparer.Ordinal),
    };

    public int Level(RpgContent c) => Levels.Of(c, Xp);

    public int PointsLeft(RpgContent c) => c.Attributes.All.Count + c.Tuning.PointsAt(Level(c)) - Scores.Values.Sum();

    public int NodesLeft(RpgContent c) => c.Tuning.NodesPerLevel * (Level(c) - 1) - Nodes.Count;

    /// <summary>Nodes a hero owns at the last level, and never more.</summary>
    public static int MostNodes(RpgContent c) => c.Tuning.NodesPerLevel * (c.Tuning.LevelCap - 1);

    /// <summary>What would be worn with this item in the place of its slot.</summary>
    internal IReadOnlyList<Item> WornWith(RpgContent c, Item item) => Worn.Where(i => c.Bases[i.Base].Slot != c.Bases[item.Base].Slot).Append(item).OrderBy(i => c.Bases[i.Base].Slot).ToArray();

    public Build Hero(RpgRules rules) => Build.Of(rules.Content, Name, Species, Level(rules.Content), Scores, Nodes, Worn) with { Id = HeroId, Known = Known(rules, HeroId) };

    /// <summary>What the stacks that march are worth, in the prices of their species.</summary>
    public decimal Worth(RpgContent c) => Stacks.Where(s => s.Legion is null).Sum(s => s.Bodies * c.Species[s.Species].Cost);

    /// <summary>The stacks that march with <paramref name="hero"/>.</summary>
    public IReadOnlyList<Build> March(RpgRules rules, Build hero) => Stacks.Where(s => s.Legion is null)
        .Select(s => Build.Stack(rules.Content, s.Species, hero.Level, s.Bodies, Side.Warband, hero) with { Id = s.Id, Known = Known(rules, s.Id) }).ToArray();

    Kept Known(RpgRules rules, string who) => rules.Content.Parts.Aggregate(Kept.Nothing, (known, part) => part.Knows(rules, this, who) is { } what ? known.With(part.Id, what) : known);

    /// <summary>This warband in that fight.</summary>
    public BattleSetup Meet(RpgRules rules, Fight fight)
    {
        var hero = Hero(rules);
        return fight.Setup(rules.Content, hero, March(rules, hero));
    }
}

internal static class Levels
{
    public static int ToNext(RpgContent c, int level) => level >= c.Tuning.LevelCap ? 0 : c.Tuning.LevelXp + c.Tuning.LevelXpStep * (level - 1);

    public static int Of(RpgContent c, int xp)
    {
        var level = 1;
        while (ToNext(c, level) is var next and > 0 && xp >= next) (xp, level) = (xp - next, level + 1);
        return level;
    }

    /// <summary>Experience gathered since the last level.</summary>
    public static int Within(RpgContent c, int xp)
    {
        for (var level = 1; ToNext(c, level) is var next and > 0 && xp >= next; level++) xp -= next;
        return ToNext(c, Of(c, xp)) == 0 ? 0 : xp;
    }
}
