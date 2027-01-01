namespace Keepverse.Rpg;

/// <summary>Where a fighter can walk or fly with its Move.</summary>
internal sealed class Paths
{
    readonly int[] _from = new int[Field.Count];
    readonly int[] _cost = new int[Field.Count];
    readonly int _start;

    Paths(int start) => _start = start;

    public static Paths Of(BattleState s, Fighter f)
    {
        // A way around harmful ground wins whenever it is within reach; otherwise the cheapest way.
        var safe = Search(s, f, avoidHarm: true);
        var any = Search(s, f, avoidHarm: false);
        for (var i = 0; i < Field.Count; i++)
            if (safe._cost[i] < 0 && any._cost[i] >= 0) safe.Adopt(any, i);
        return safe;
    }

    readonly Dictionary<int, IReadOnlyList<int>> _adopted = new();
    void Adopt(Paths other, int hex) => _adopted[hex] = other.To(hex);

    /// <summary>Hexes it can stop on, in tie order.</summary>
    public IEnumerable<int> Reachable => Enumerable.Range(0, Field.Count).Where(i => i != _start && (_cost[i] >= 0 || _adopted.ContainsKey(i)) && !_blocked[i]);

    bool[] _blocked = new bool[Field.Count];

    public bool Reaches(int hex) => hex != _start && !_blocked[hex] && (_cost[hex] >= 0 || _adopted.ContainsKey(hex));

    /// <summary>The hexes entered on the way, the last included.</summary>
    public IReadOnlyList<int> To(int hex)
    {
        if (_adopted.TryGetValue(hex, out var path)) return path;
        var steps = new List<int>();
        for (var h = hex; h != _start; h = _from[h]) steps.Add(h);
        steps.Reverse();
        return steps;
    }

    static Paths Search(BattleState s, Fighter f, bool avoidHarm)
    {
        var p = new Paths(f.At);
        Array.Fill(p._cost, -1);
        p._cost[f.At] = 0;
        var flies = f.Stats.Is("Flying");
        var move = f.Stats.Move;
        var occupied = new bool[Field.Count];
        foreach (var o in s.All)
            if (o.Alive) occupied[o.At] = true;
        for (var i = 0; i < Field.Count; i++) p._blocked[i] = occupied[i] || s.Grounds[i].BlocksMove;

        var frontier = new List<int> { f.At };
        for (var spent = 0; spent <= move; spent++)
            for (var n = 0; n < frontier.Count; n++)
            {
                var h = frontier[n];
                if (p._cost[h] != spent) continue;
                if (avoidHarm && !flies && h != f.At && s.Grounds[h].Grants is not null) continue;
                for (var d = 0; d < 6; d++)
                {
                    var next = Field.Neighbour(h, d);
                    if (next < 0 || (!flies && p._blocked[next])) continue;
                    var cost = spent + (flies ? 1 : f.Stats.CostOf(s.Grounds[next]));
                    if (cost > move || (p._cost[next] >= 0 && p._cost[next] <= cost)) continue;
                    if (p._cost[next] < 0) frontier.Add(next);
                    (p._cost[next], p._from[next]) = (cost, h);
                }
            }
        return p;
    }

    /// <summary>Walking steps from a hex to everywhere, past actors but not through what blocks movement.</summary>
    public static int[] Steps(BattleState s, int from, bool flies)
    {
        var steps = new int[Field.Count];
        Array.Fill(steps, -1);
        steps[from] = 0;
        var queue = new Queue<int>();
        queue.Enqueue(from);
        while (queue.TryDequeue(out var h))
            for (var d = 0; d < 6; d++)
            {
                var next = Field.Neighbour(h, d);
                if (next < 0 || steps[next] >= 0 || (!flies && s.Grounds[next].BlocksMove)) continue;
                steps[next] = steps[h] + 1;
                queue.Enqueue(next);
            }
        return steps;
    }
}
