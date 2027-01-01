namespace Keepverse.Rpg;

/// <summary>One stack, or one body with a name, that the player's side will meet.</summary>
/// <param name="Elite">One of its kind with a growth and gear of its own.</param>
/// <param name="Title">An elite's own name; none for a plain stack.</param>
/// <param name="Wears">What an elite wears in the fight.</param>
/// <param name="Trait">What an elite has and its kind has not.</param>
public sealed record Foe(string Species, int Bodies, bool Elite, string? Title, Hex At, Item? Wears = null, string? Trait = null);

public sealed record LateFoe(int Round, Foe Foe);

public sealed record GroundAt(Hex At, string Ground);

/// <summary>A fight that can start: who waits where, on what ground, under which twists. It is complete, so starting it
/// needs nothing more from any seed. There is one kind of fight, whoever makes it.</summary>
/// <param name="From">The system that made it, and settles what comes of it.</param>
/// <param name="Radius">Of the hexagon it is fought on.</param>
/// <param name="Opening">How the enemy meets you.</param>
public sealed record Fight(string From, string Title, int Level, int Radius, IReadOnlyList<Foe> Foes, LateFoe? Late, IReadOnlyList<string> Twists,
    IReadOnlyList<GroundAt> Ground, string Opening)
{
    public Foe? Captain => Foes.FirstOrDefault(f => f.Elite);

    /// <summary>Everyone who will stand against you, sooner or later.</summary>
    internal IEnumerable<Foe> All => Late is { } l ? Foes.Append(l.Foe) : Foes;

    /// <param name="stacks">Those who march with the hero, in the order of their places.</param>
    public BattleSetup Setup(RpgContent content, Build hero, IReadOnlyList<Build> stacks)
    {
        var starts = content.Tuning.Starts;
        if (stacks.Count > starts.Stacks.Count) throw new ContentException($"{stacks.Count} stacks march, but tuning.json has places for {starts.Stacks.Count}");
        Build Of(Foe f) => f.Elite ? Elite(content, f, hero) : Build.Stack(content, f.Species, Level, f.Bodies, Side.Enemy);
        static string Name(string first, int n) => n == 0 ? first : FormattableString.Invariant($"{first}-{n + 1}");
        static string FoeName(int n) => FormattableString.Invariant($"foe-{n + 1}");
        return new BattleSetup(Radius,
            stacks.Zip(starts.Stacks, (b, at) => (b, at)).Select((x, i) => new Placed(Name("troops", i), x.b, x.at)).Prepend(new Placed("hero", hero, starts.Hero)).ToArray(),
            Foes.Select((f, i) => new Placed(FoeName(i), Of(f), f.At)).ToArray(), Ground.ToDictionary(g => g.At, g => g.Ground), Twists,
            Late is { } l ? new[] { new Arrival(l.Round, FoeName(Foes.Count), Of(l.Foe), l.Foe.At) } : Array.Empty<Arrival>(), Opening);
    }

    /// <summary>An elite as it stands in the fight: as strong as its level, its points and its gear make anyone.</summary>
    /// <param name="hero">Whose scores and nodes it has, when a twist mirrors.</param>
    public Build Elite(RpgContent content, Foe f, Build hero)
    {
        var mirrors = Twists.Any(t => content.Twists[t].Mirror);
        return Build.Of(content, f.Title ?? content.Species[f.Species].One, f.Species, Level, mirrors ? hero.Scores : Build.ScoresOf(content, f.Species, Level),
            mirrors ? hero.Nodes : Array.Empty<string>(), f.Wears is { } item ? new[] { item } : Array.Empty<Item>()) with
        { Side = Side.Enemy, Learns = Array.Empty<string>(), Traits = f.Trait is { } trait ? new[] { trait } : Array.Empty<string>() };
    }
}
