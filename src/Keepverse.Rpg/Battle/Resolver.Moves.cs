using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    public const string PartingBlow = "parting-blow";

    public void Move(Fighter f, IReadOnlyList<int> path)
    {
        S.Moved = true;
        var near = S.Living.Where(o => Hostile(o, f) && S.Adjacent(o, f)).ToArray();
        var flies = f.Stats.Is("Flying");
        for (var i = 0; i < path.Count && f.Alive; i++)
        {
            if (!f.Stats.Is("Evasive")) PartingBlows(f, Field.Hexes[path[i]]);
            if (!f.Alive) return;
            Beat();
            Enter(f, path[i], flies ? "fly" : "walk", "move", null, lands: !flies || i == path.Count - 1);
            S.Travelled++;
        }
        foreach (var o in S.Living.Where(o => Hostile(o, f)).ToArray())
            if (f.Alive && S.Adjacent(o, f) && !near.Contains(o)) Fire(new(Moment.EnemyAdjacent, o, f, TagSet.Any, f.At, 1, 0, f.Statuses));
    }

    void PartingBlows(Fighter leaver, Hex next)
    {
        foreach (var o in S.Living.Where(o => Hostile(o, leaver) && S.Adjacent(o, leaver) && o.Hex.DistanceTo(next) > 1).ToArray())
        {
            if (!leaver.Alive || !CanStrike(o, leaver, anyRange: false, answers: true) || !FirstUse(o, PartingBlow, Limit.Round)) continue;
            FreeStrike(o, leaver, T.PartingBlow, PartingBlow, noPush: true);
        }
    }

    /// <summary>One hex further, by any means: what it leaves behind, what it costs a bleeder, where it lands.</summary>
    /// <param name="then">Where a push keeps the moments of a fall; a walk answers them at once.</param>
    void Enter(Fighter f, int hex, string how, string source, List<Happened>? then, bool lands = true)
    {
        var left = f.At;
        f.At = hex;
        Emit(source, new Moved(f.Name, new[] { Field.Hexes[hex] }, how));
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
    }
}
