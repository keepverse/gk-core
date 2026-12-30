namespace FusionRpg.Core.Battle.Legion;

/// <summary>
/// Axial hex coordinate. The board is stored/displayed in offset (col,row) like VCMI's
/// 15×11 battlefield; all math (distance, line, neighbors) is axial/cube — one system,
/// no offset parity tables scattered through pathfinding.
/// </summary>
public readonly record struct HexCoord(int Q, int R)
{
    public int S => -Q - R;
    public int Col => Q + (R - (R & 1)) / 2;
    public int Row => R;

    public static HexCoord FromOffset(int col, int row) => new(col - (row - (row & 1)) / 2, row);

    public static readonly HexCoord[] Directions =
    {
        new(+1, 0), new(+1, -1), new(0, -1), new(-1, 0), new(-1, +1), new(0, +1),
    };

    public HexCoord Neighbor(int dir) => dir is >= 0 and < 6
        ? this + Directions[dir]
        : throw new ArgumentOutOfRangeException(nameof(dir), dir, "hex direction must be 0..5");

    public static HexCoord operator +(HexCoord a, HexCoord b) => new(a.Q + b.Q, a.R + b.R);
    public static HexCoord operator -(HexCoord a, HexCoord b) => new(a.Q - b.Q, a.R - b.R);

    public int DistanceTo(HexCoord other)
    {
        var d = this - other;
        return (Math.Abs(d.Q) + Math.Abs(d.R) + Math.Abs(d.S)) / 2;
    }

    /// <summary>Cube-rounded line from this hex to <paramref name="other"/>, both ends inclusive.</summary>
    public IReadOnlyList<HexCoord> LineTo(HexCoord other)
    {
        var n = DistanceTo(other);
        if (n == 0) return new[] { this };
        var result = new List<HexCoord>(n + 1);
        double q = Q, r = R, s = S;
        double dq = (double)(other.Q - Q) / n, dr = (double)(other.R - R) / n, ds = (double)(other.S - S) / n;
        for (var i = 0; i <= n; i++)
        {
            double cq = q + dq * i, cr = r + dr * i, cs = s + ds * i;
            int rq = (int)Math.Round(cq), rr = (int)Math.Round(cr), rs = (int)Math.Round(cs);
            var dqDiff = Math.Abs(rq - cq); var drDiff = Math.Abs(rr - cr); var dsDiff = Math.Abs(rs - cs);
            if (dqDiff > drDiff && dqDiff > dsDiff) rq = -rr - rs;
            else if (drDiff > dsDiff) rr = -rq - rs;
            else rs = -rq - rr;
            result.Add(new HexCoord(rq, rr));
        }
        return result;
    }

    public override string ToString() => $"({Col},{Row})";
}

/// <summary>Immutable hex battlefield dimensions + obstacle hexes (the spec half of a board).</summary>
public sealed record HexBoardSpec(int Width, int Height, IReadOnlySet<HexCoord> Obstacles)
{
    public static HexBoardSpec Battlefield15x11(IReadOnlySet<HexCoord>? obstacles = null) =>
        new(15, 11, obstacles ?? new HashSet<HexCoord>());

    public bool Contains(HexCoord h) => h.Col >= 0 && h.Col < Width && h.Row >= 0 && h.Row < Height;
    public bool IsObstacle(HexCoord h) => Obstacles.Contains(h);
}

/// <summary>
/// Mutable footprint occupancy over a <see cref="HexBoardSpec"/>: which unit-kind stack
/// stands on which hexes. A single-wide stack owns 1 hex; a double-wide owns head +
/// tail (head plus its facing direction). The same stack re-claiming its own hexes
/// during a move is legal; another stack's hexes never are.
/// </summary>
public sealed class HexOccupancy
{
    readonly Dictionary<HexCoord, string> _ownerByHex = new();
    readonly Dictionary<string, IReadOnlyList<HexCoord>> _footprintByUnit = new();

    public HexBoardSpec Spec { get; }
    public HexOccupancy(HexBoardSpec spec) => Spec = spec;

    public IReadOnlyList<HexCoord> FootprintOf(string unitId) =>
        _footprintByUnit.TryGetValue(unitId, out var fp) ? fp : Array.Empty<HexCoord>();

    public string? OwnerOf(HexCoord h) => _ownerByHex.TryGetValue(h, out var o) ? o : null;

    /// <summary>True when every hex is inside the board, obstacle-free, and free or owned by <paramref name="unitId"/>.</summary>
    public bool CanPlace(string unitId, IEnumerable<HexCoord> hexes)
    {
        foreach (var h in hexes)
        {
            if (!Spec.Contains(h) || Spec.IsObstacle(h)) return false;
            if (_ownerByHex.TryGetValue(h, out var owner) && owner != unitId) return false;
        }
        return true;
    }

    public void Place(string unitId, IEnumerable<HexCoord> hexes)
    {
        var list = hexes.ToArray();
        if (!CanPlace(unitId, list))
            throw new InvalidOperationException($"cannot place '{unitId}' on [{string.Join(", ", list)}]: occupied or illegal hex");
        Remove(unitId);
        foreach (var h in list) _ownerByHex[h] = unitId;
        _footprintByUnit[unitId] = list;
    }

    public void Remove(string unitId)
    {
        if (!_footprintByUnit.TryGetValue(unitId, out var fp)) return;
        foreach (var h in fp) _ownerByHex.Remove(h);
        _footprintByUnit.Remove(unitId);
    }

    /// <summary>Footprint of a unit whose head is at <paramref name="head"/> facing <paramref name="facingDir"/>.</summary>
    public static IReadOnlyList<HexCoord> Footprint(HexCoord head, int facingDir, bool doubleWide) =>
        doubleWide ? new[] { head, head.Neighbor(facingDir) } : new[] { head };
}

/// <summary>
/// Deterministic hex pathfinding for one moving stack. State is the head hex (facing
/// offset stays fixed during a move, footprint translates with the head); cost 1 per
/// hex step; ties break by (cost, col, row) so results are identical on every machine.
/// Flying ignores intervening occupancy/obstacles in transit but the landing footprint
/// must be placeable. Ground units treat obstacles and foreign footprints as blocked.
/// </summary>
public static class HexPathfinder
{
    public sealed record PathResult(IReadOnlyList<HexCoord> Heads, int Cost);

    public static PathResult? FindPath(
        HexOccupancy board, string unitId, HexCoord headStart, int facingDir, bool doubleWide,
        bool flying, HexCoord headGoal, int movementPoints)
    {
        if (movementPoints < 0) return null;
        bool LandingLegal(HexCoord head)
        {
            var fp = HexOccupancy.Footprint(head, facingDir, doubleWide);
            return board.CanPlace(unitId, fp);
        }
        bool TransitLegal(HexCoord head) => flying || LandingLegal(head);

        if (!LandingLegal(headGoal)) return null;

        var dist = new Dictionary<HexCoord, int> { [headStart] = 0 };
        var prev = new Dictionary<HexCoord, HexCoord>();
        var frontier = new PriorityQueue<HexCoord, (int Cost, int Col, int Row)>();
        frontier.Enqueue(headStart, (0, headStart.Col, headStart.Row));
        while (frontier.TryDequeue(out var cur, out var prio))
        {
            if (prio.Cost != dist[cur]) continue;
            if (cur == headGoal) break;
            for (var dir = 0; dir < 6; dir++)
            {
                var next = cur.Neighbor(dir);
                if (!board.Spec.Contains(next)) continue;
                // The tail cell trailing into a hex must also be enterable for ground moves;
                // CanPlace on the landing footprint at `next` covers head+tail together.
                if (!TransitLegal(next)) continue;
                if (doubleWide && !flying && !board.CanPlace(unitId, HexOccupancy.Footprint(next, facingDir, true))) continue;
                var nd = prio.Cost + 1;
                if (nd > movementPoints) continue;
                if (!dist.TryGetValue(next, out var known) || nd < known)
                {
                    dist[next] = nd;
                    prev[next] = cur;
                    frontier.Enqueue(next, (nd, next.Col, next.Row));
                }
            }
        }
        if (!dist.TryGetValue(headGoal, out var total) || total > movementPoints) return null;

        var heads = new List<HexCoord>();
        for (var c = headGoal; ; c = prev[c])
        {
            heads.Add(c);
            if (c == headStart) break;
        }
        heads.Reverse();
        return new PathResult(heads, total);
    }

    /// <summary>True when any hex of <paramref name="a"/> is adjacent to any hex of <paramref name="b"/>.</summary>
    public static bool Adjacent(IReadOnlyList<HexCoord> a, IReadOnlyList<HexCoord> b) =>
        a.Any(x => b.Any(y => x.DistanceTo(y) == 1));
}
