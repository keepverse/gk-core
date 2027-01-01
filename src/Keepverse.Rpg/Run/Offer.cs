namespace Keepverse.Rpg;

/// <param name="Title">An elite's own name; none for a plain stack.</param>
public sealed record Foe(string Unit, int Bodies, bool Elite, string? Title, Hex At);

public sealed record LateFoe(int Round, Foe Foe);

public sealed record GroundAt(Hex At, string Ground);

/// <summary>One contract, complete: taking it needs nothing more from the seed.</summary>
public sealed record Offer(string Id, string Kind, int Level, string Title, IReadOnlyList<Foe> Foes, LateFoe? Late, IReadOnlyList<string> Twists,
    IReadOnlyList<GroundAt> Ground, Item Promised, int Xp, string Opening)
{
    public Foe? Captain => Foes.FirstOrDefault(f => f.Elite);

    public BattleSetup Setup(RpgContent content, Build hero)
    {
        var starts = content.Tuning.Starts;
        var mirrored = Twists.Any(t => content.Twists[t].Mirror) ? hero.Nodes : Array.Empty<string>();
        Build Of(Foe f) => f.Elite ? Build.EliteFoe(content, f.Unit, Level, f.Title ?? content.Units[f.Unit].Name, Promised, mirrored) : Build.Foe(content, f.Unit, Level, f.Bodies);
        var troop = Build.Troop(content, hero);
        return new BattleSetup(new Placed[] { new(hero, starts.Hero), new(troop, starts.Troop) }, Foes.Select(f => new Placed(Of(f), f.At)).ToArray(), Ground.ToDictionary(g => g.At, g => g.Ground), Twists,
            Late is { } l ? new[] { new Arrival(l.Round, Of(l.Foe), l.Foe.At) } : Array.Empty<Arrival>(), Opening);
    }
}
