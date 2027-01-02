namespace Keepverse.Rpg;

/// <summary>One stack, or one body with a name, that the player's side will meet.</summary>
/// <param name="Elite">One of its kind with a growth and gear of its own.</param>
/// <param name="Title">An elite's own name; none for a plain stack.</param>
/// <param name="Wears">What an elite wears in the fight.</param>
/// <param name="Trait">What an elite has and its kind has not.</param>
/// <param name="Kept">What other parts of the game say about this foe, each under its own id.</param>
public sealed record Foe(string Species, int Bodies, bool Elite, string? Title, Hex At, Item? Wears = null, string? Trait = null, Kept? Kept = null);

public sealed record LateFoe(int Round, Foe Foe);

public sealed record GroundAt(Hex At, string Ground);

/// <summary>A fight that can start: who waits where, on what ground, under which twists. It is complete, so starting it
/// needs nothing more from any seed. There is one kind of fight, whoever makes it.</summary>
/// <param name="From">The system that made it, and settles what comes of it.</param>
/// <param name="Radius">Of the hexagon it is fought on.</param>
/// <param name="Opening">How the enemy meets you.</param>
/// <param name="About">What its maker knows it by.</param>
public sealed record Fight(string From, string Title, int Level, int Radius, IReadOnlyList<Foe> Foes, LateFoe? Late, IReadOnlyList<string> Twists,
    IReadOnlyList<GroundAt> Ground, string Opening, string? About = null)
{
    /// <summary>The day and the place it is fought, where there are days and places.</summary>
    public int? Day { get; init; }
    public string? Where { get; init; }

    public Foe? Captain => Foes.FirstOrDefault(f => f.Elite);

    /// <summary>Everyone who will stand against you, sooner or later.</summary>
    internal IEnumerable<Foe> All => Late is { } l ? Foes.Append(l.Foe) : Foes;

    /// <param name="stacks">Those who march with the hero, in the order of their places.</param>
    public BattleSetup Setup(RpgContent content, Build hero, IReadOnlyList<Build> stacks)
    {
        var starts = content.Tuning.Starts;
        if (stacks.Count > starts.Stacks.Count) throw new ContentException($"{stacks.Count} stacks march, but tuning.json has places for {starts.Stacks.Count}");
        // One rule for both sides: whoever leads manages the others.
        var leader = Captain is { } captain ? Elite(content, captain, hero) with { Known = captain.Kept ?? Kept.Nothing } : null;
        Build Of(Foe f) => ReferenceEquals(f, Captain) ? leader! : (f.Elite ? Elite(content, f, hero) : Build.Stack(content, f.Species, Level, f.Bodies, Side.Enemy, leader)) with { Known = f.Kept ?? Kept.Nothing };
        static string Name(string first, int n) => n == 0 ? first : FormattableString.Invariant($"{first}-{n + 1}");
        static string FoeName(int n) => FormattableString.Invariant($"foe-{n + 1}");
        // A fight drawn on a smaller field, before someone stood further out, still has room for everyone.
        var places = stacks.Zip(starts.Stacks, (_, at) => at).Append(starts.Hero).Concat(All.Select(f => f.At));
        return new BattleSetup(Math.Max(Radius, places.Max(at => at.DistanceTo(default))),
            stacks.Zip(starts.Stacks, (b, at) => (b, at)).Select((x, i) => new Placed(Name("troops", i), x.b, x.at)).Prepend(new Placed("hero", hero, starts.Hero)).ToArray(),
            Foes.Select((f, i) => new Placed(FoeName(i), Of(f), f.At)).ToArray(), Ground.ToDictionary(g => g.At, g => g.Ground), Twists,
            Late is { } l ? new[] { new Arrival(l.Round, FoeName(Foes.Count), Of(l.Foe), l.Foe.At) } : Array.Empty<Arrival>(), Opening);
    }

    /// <summary>An elite as it stands in the fight: as strong as its level, its points, its nodes and its gear make anyone. It has
    /// seen more than those it leads, so its level is higher.</summary>
    /// <param name="hero">Whose scores and nodes it has, when a twist mirrors.</param>
    public Build Elite(RpgContent content, Foe f, Build hero) => Elite(content, f, Level, Twists.Any(t => content.Twists[t].Mirror), hero);

    internal static Build Elite(RpgContent content, Foe f, int among, bool mirrors, Build hero)
    {
        var level = among + content.Tuning.EliteLevels;
        var scores = mirrors ? hero.Scores : Build.ScoresOf(content, f.Species, level);
        return Build.Of(content, f.Title ?? content.Species[f.Species].One, f.Species, level, scores,
            mirrors ? hero.Nodes : Tree.Grown(content, scores, content.Tuning.NodesPerLevel * (level - 1)), f.Wears is { } item ? new[] { item } : Array.Empty<Item>()) with
        { Side = Side.Enemy, Traits = f.Trait is { } trait ? new[] { trait } : Array.Empty<string>() };
    }
}
