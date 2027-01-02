namespace Keepverse.Rpg;

/// <summary>Where a fighter can walk or fly with its Move.</summary>
internal sealed class Paths
{
    readonly Ways _safe, _any;
    readonly bool[] _blocked;

    Paths(Ways safe, Ways any, bool[] blocked) => (_safe, _any, _blocked) = (safe, any, blocked);

    /// <param name="steps">How far, when it is not its Move.</param>
    public static Paths Of(BattleState s, Fighter f, int? steps = null)
    {
        var most = steps ?? f.Stats.Move;
        var flies = f.Flies;
        var blocked = new bool[s.Field.Count];
        for (var i = 0; i < blocked.Length; i++) blocked[i] = s.Grounds[i].BlocksMove;
        // Its own hex too: staying is no move.
        foreach (var o in s.All)
            if (o.Alive) blocked[o.At] = true;
        int? Cost(int hex) => flies ? 1 : blocked[hex] ? null : f.Stats.CostOf(s.Grounds[hex]);
        // A way around harmful ground wins whenever it is within reach; otherwise the cheapest way.
        var any = Ways.From(s.Field, f.At, most, Cost);
        return new Paths(flies ? any : Ways.From(s.Field, f.At, most, Cost, ends: h => s.Grounds[h].Grants is not null), any, blocked);
    }

    /// <summary>Hexes it can stop on, in tie order.</summary>
    public IEnumerable<int> Reachable => Enumerable.Range(0, _blocked.Length).Where(Reaches);

    public bool Reaches(int hex) => !_blocked[hex] && _any.Reaches(hex);

    /// <summary>0 for where it stands.</summary>
    public int CostOf(int hex) => (_safe.Reaches(hex) ? _safe : _any).CostOf(hex);

    /// <summary>The hexes entered on the way, the last included.</summary>
    public IReadOnlyList<int> To(int hex) => (_safe.Reaches(hex) ? _safe : _any).To(hex);

    /// <summary>What the way from a hex to the rim costs, past actors but through nothing that takes more than a whole turn to enter.</summary>
    public static Func<int, int> ToRim(BattleState s, Fighter f)
    {
        var (flies, move) = (f.Flies, f.Stats.Move);
        int? Cost(int hex) => flies ? 1 : !s.Grounds[hex].BlocksMove && f.Stats.CostOf(s.Grounds[hex]) is var cost && cost <= move ? cost : null;
        var rim = Enumerable.Range(0, s.Field.Count).Where(i => s.Field.Hexes[i].DistanceTo(default) == s.Radius).ToArray();
        return hex => Ways.From(s.Field, hex, s.Field.Count, Cost) is var ways && rim.Where(ways.Reaches).ToArray() is { Length: > 0 } open ? open.Min(ways.CostOf) : int.MaxValue;
    }

    /// <summary>Walking steps from a hex to everywhere, past actors but not through what blocks movement.</summary>
    public static int[] Steps(BattleState s, int from, bool flies) => s.Field.Steps(from, h => flies || !s.Grounds[h].BlocksMove);
}
