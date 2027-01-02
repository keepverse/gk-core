using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    public void Move(Fighter f, IReadOnlyList<int> path)
    {
        S.Moved = true;
        Walk(f, path, RuleSource.Move);
    }

    void Walk(Fighter f, IReadOnlyList<int> path, string source)
    {
        var near = S.Living.Where(o => Hostile(o, f) && S.Adjacent(o, f)).ToArray();
        var flies = f.Flies;
        for (var i = 0; i < path.Count && f.Alive; i++)
        {
            if (!f.Stats.Is("Evasive")) PartingBlows(f, S.Field.Hexes[path[i]]);
            if (!f.Alive) return;
            Beat();
            if (!Enter(f, path[i], flies ? "fly" : "walk", source, null, lands: !flies || i == path.Count - 1)) break;
            S.Travelled++;
        }
        foreach (var o in S.Living.Where(o => Hostile(o, f)).ToArray())
            if (f.Alive && S.Adjacent(o, f) && !near.Contains(o)) Fire(new(Moment.EnemyAdjacent, o, f, TagSet.Any, f.At, 1, 0, f.Statuses));
    }

    void PartingBlows(Fighter leaver, Hex next)
    {
        // Whoever a blow calls in comes after those who stood here.
        for (var (i, here) = (0, S.All.Count); i < here; i++)
        {
            var o = S.All[i];
            if (!o.Alive || !Hostile(o, leaver) || !S.Adjacent(o, leaver) || o.Hex.DistanceTo(next) <= 1) continue;
            if (!leaver.Alive || !CanStrike(o, leaver, anyRange: false, answers: true) || !FirstUse(o, RuleSource.PartingBlow, Limit.Round)) continue;
            FreeStrike(o, leaver, T.PartingBlow, RuleSource.PartingBlow, noPush: true);
        }
    }

    /// <summary>One hex further, by any means: what it leaves behind, what it costs a bleeder, where it lands.</summary>
    /// <param name="then">Where a push keeps the moments of a fall; a walk answers them at once.</param>
    /// <returns>False when somebody was in the way whom its side did not know of: it goes no further, and now they do.</returns>
    bool Enter(Fighter f, int hex, string how, string source, List<Happened>? then, bool lands = true)
    {
        if (how != "swap" && (lands || !f.Flies) && S.At(hex) is { } hidden && hidden != f && !S.Sees(f.Side, hidden))
        {
            Fire(new(Moment.Found, hidden, f, TagSet.Any, hex, 1, 0, f.Statuses));
            return false;
        }
        var left = f.At;
        f.At = hex;
        Emit(source, new Moved(f.Name, new[] { S.Field.Hexes[hex] }, how));
        Fire(new(Moment.HexLeft, f, null, TagSet.Any, left, 0, 0, Array.Empty<Status>()));
        var mine = then ?? new List<Happened>();
        foreach (var s in f.Statuses.Where(s => C.Statuses[s.Id].HexTick > 0 && !s.Immune).ToArray())
            if (f.Alive) TakeTick(f, s, s.Amount, mine);
        if (f.Alive && lands)
        {
            Wash(f);
            Kindle(f);
        }
        if (then is null)
            foreach (var h in mine) Fire(h);
        return true;
    }

    /// <summary>Two change places, on whatever ground. Nobody gets a parting blow.</summary>
    void Swap(Fighter f, Fighter other, string source)
    {
        var (mine, theirs) = (f.At, other.At);
        Beat();
        Enter(f, theirs, "swap", source, null);
        if (other.Alive) Enter(other, mine, "swap", source, null);
    }

    /// <summary>Goes over the rim if it gets there with a step to spare, and as near to it as it can otherwise.</summary>
    public void Leave(Fighter f)
    {
        var paths = Paths.Of(S, f);
        var way = WayOut(S, f, paths);
        if (way is null)
        {
            if (!S.Moved && NearestToRim(S, f, paths) is var nearest && nearest != f.At) Move(f, paths.To(nearest));
            return;
        }
        if (way != f.At) Move(f, paths.To(way.Value));
        if (!f.Alive) return;
        S.Moved = true;
        f.Left = true;
        EndGiven(f);
        S.Marks = S.Marks.Where(m => m.Owner != f.Id).ToArray();
        Beat();
        foreach (var p in S.BorneBy(f)) Emit(RuleSource.Packs, new CarriedOff(f.Name, S.All[p.Owner].Name));
        Emit(RuleSource.Leaving, new Left(f.Name, f.Bodies));
    }

    /// <summary>Where the shortest way out begins: of all it can reach now, the hex with the least way left.</summary>
    static int NearestToRim(BattleState s, Fighter f, Paths paths)
    {
        var left = Paths.ToRim(s, f);
        return paths.Reachable.Prepend(f.At).OrderBy(left).ThenBy(paths.CostOf).ThenBy(i => i).First();
    }

    /// <summary>In which of its turns from here it is over the rim, if nobody gets in its way or stops it; null when it gets nowhere.</summary>
    public static int? TurnsToLeave(BattleState state, Fighter who)
    {
        var s = state.Copy();
        var f = s.All[who.Id];
        s.Moved = false;
        for (var turn = 1; ; turn++)
        {
            var paths = Paths.Of(s, f);
            if (WayOut(s, f, paths) is not null) return turn;
            if (NearestToRim(s, f, paths) is var next && next == f.At) return null;
            f.At = next;
        }
    }

    /// <summary>The hex of the rim it can go over this turn, itself included, or null.</summary>
    public static int? WayOut(BattleState s, Fighter f, Paths paths)
    {
        if (s.Moved) return null;
        var move = f.Stats.Move;
        var rim = paths.Reachable.Prepend(f.At).Where(i => s.Field.Hexes[i].DistanceTo(default) == s.Radius && paths.CostOf(i) + 1 <= move).OrderBy(paths.CostOf).ThenBy(i => i);
        return rim.Select(i => (int?)i).FirstOrDefault();
    }
}
