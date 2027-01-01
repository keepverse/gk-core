namespace Keepverse.Rpg;

/// <param name="Title">An elite's own name; none for a plain stack.</param>
public sealed record Foe(string Species, int Bodies, bool Elite, string? Title, Hex At);

public sealed record LateFoe(int Round, Foe Foe);

public sealed record GroundAt(Hex At, string Ground);

/// <summary>One contract, complete: taking it needs nothing more from the seed.</summary>
public sealed record Offer(string Id, string Kind, int Level, string Title, IReadOnlyList<Foe> Foes, LateFoe? Late, IReadOnlyList<string> Twists,
    IReadOnlyList<GroundAt> Ground, Item Promised, int Xp, string Opening)
{
    public Foe? Captain => Foes.FirstOrDefault(f => f.Elite);

    /// <param name="stacks">Those who march with the hero, in the order of their places.</param>
    public BattleSetup Setup(RpgContent content, Build hero, IReadOnlyList<Build> stacks)
    {
        var starts = content.Tuning.Starts;
        var mirrored = Twists.Any(t => content.Twists[t].Mirror) ? hero.Nodes : Array.Empty<string>();
        Build Of(Foe f) => f.Elite ? Build.EliteFoe(content, f.Species, Level, f.Title ?? content.Species[f.Species].One, Promised, mirrored) : Build.Stack(content, f.Species, Level, f.Bodies, Side.Enemy);
        static string Name(string first, int n) => n == 0 ? first : FormattableString.Invariant($"{first}-{n + 1}");
        static string FoeName(int n) => FormattableString.Invariant($"foe-{n + 1}");
        return new BattleSetup(content.Tuning.Board.Radius,
            stacks.Zip(starts.Stacks, (b, at) => (b, at)).Select((x, i) => new Placed(Name("troops", i), x.b, x.at)).Prepend(new Placed("hero", hero, starts.Hero)).ToArray(),
            Foes.Select((f, i) => new Placed(FoeName(i), Of(f), f.At)).ToArray(), Ground.ToDictionary(g => g.At, g => g.Ground), Twists,
            Late is { } l ? new[] { new Arrival(l.Round, FoeName(Foes.Count), Of(l.Foe), l.Foe.At) } : Array.Empty<Arrival>(), Opening);
    }
}
