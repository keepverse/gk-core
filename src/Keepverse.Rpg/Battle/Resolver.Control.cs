namespace Keepverse.Rpg;

/// <summary>Stacks that are not fully led, on either side and whoever plays them.</summary>
internal sealed partial class Resolver
{
    /// <summary>This turn is the first of its round, not one it held back.</summary>
    bool _fresh;

    /// <summary>Counts the turn towards one of its own. True when this is it.</summary>
    bool Pulls(Fighter f)
    {
        if (!_fresh || f.Stats.Slack <= 0) return false;
        f.Tug += f.Stats.Slack;
        if (f.Tug < 100) return false;
        f.Tug -= 100;
        return true;
    }

    /// <summary>It walks up to the nearest enemy and strikes, and does nothing cleverer. One that is hardly led at all takes the
    /// nearest body for an enemy.</summary>
    void Stray(Fighter f)
    {
        Beat();
        Emit(RuleSource.Astray, new Triggered(f.Name, C.NameOf(RuleSource.Astray)));
        if (f.Stats.Strike is not { } id) return;
        var wild = f.Stats.Control < T.Control.Wild;
        var steps = Paths.Steps(S, f.At, f.Flies);
        if (S.Living.Where(o => o != f && S.Sees(f.Side, o) && (wild || Hostile(f, o)) && steps[o.At] >= 0).OrderBy(o => steps[o.At]).ThenBy(o => o.Id).FirstOrDefault() is not { } prey) return;

        var (strike, paths, away) = (f.Stats.Ability(id), Paths.Of(S.SeenBy(f.Side), f), Paths.Steps(S, prey.At, f.Flies));
        int Short(int hex) => Aim.Reaches(S, hex, prey.At, strike) ? 0 : away[hex] < 0 ? int.MaxValue : away[hex];
        var spot = paths.Reachable.Prepend(f.At).OrderBy(Short).ThenBy(paths.CostOf).ThenBy(i => i).First();
        if (spot != f.At) Move(f, paths.To(spot));
        if (!f.Alive || !prey.Alive || !Aim.Reaches(S, f.At, prey.At, strike)) return;
        _wild = wild ? f : null;
        Use(f, strike, prey.At);
        _wild = null;
    }

    /// <summary>Those it managed lose heart.</summary>
    void LeaveLeaderless(Fighter fallen)
    {
        foreach (var f in S.Living.Where(o => o.Side == fallen.Side && o.IsManagedBy(fallen)).ToArray())
            Gain(f, C.Statuses[T.Control.Leaderless], 1, 0, fallen.Id, RuleSource.Leaderless);
    }
}
