namespace Keepverse.Kernel;

/// <summary>Some hexes and how they lie to each other. They are numbered in a fixed order, so walking the numbers is
/// the tie order of every rule that uses them.</summary>
public sealed class Grid
{
    static readonly Dictionary<int, Grid> Known = new();

    readonly int _q, _r, _wide, _high;
    readonly int[] _numbers;
    readonly int[] _next;
    readonly int[][]?[]?[] _lines;

    Grid(IReadOnlyList<Hex> hexes)
    {
        Hexes = hexes;
        (_q, _r) = (hexes.Min(h => h.Q), hexes.Min(h => h.R));
        (_wide, _high) = (hexes.Max(h => h.Q) - _q + 1, hexes.Max(h => h.R) - _r + 1);
        _numbers = new int[_wide * _high];
        Array.Fill(_numbers, -1);
        for (var i = 0; i < hexes.Count; i++) _numbers[(hexes[i].Q - _q) * _high + hexes[i].R - _r] = i;
        _next = new int[hexes.Count * 6];
        for (var i = 0; i < hexes.Count; i++)
            for (var d = 0; d < 6; d++)
                _next[i * 6 + d] = IndexOf(hexes[i] + Hex.Directions[d]);
        _lines = new int[][]?[]?[hexes.Count];
    }

    /// <summary>A hexagon around the centre, numbered by q, then r. One of each size is made and shared.</summary>
    public static Grid Hexagon(int radius)
    {
        lock (Known)
            return Known.TryGetValue(radius, out var known) ? known : Known[radius] = new Grid((
                from q in Enumerable.Range(-radius, 2 * radius + 1)
                from r in Enumerable.Range(-radius, 2 * radius + 1)
                where Math.Abs(q + r) <= radius
                select new Hex(q, r)).ToArray());
    }

    /// <summary>A page of rows, every second one half a hex to the right: number = row * wide + column, so it maps one
    /// to one onto a square grid. The first hex is (0,0).</summary>
    public static Grid Page(int wide, int high) => new((
        from row in Enumerable.Range(0, high)
        from column in Enumerable.Range(0, wide)
        select new Hex(column - row / 2, row)).ToArray());

    public IReadOnlyList<Hex> Hexes { get; }
    public int Count => Hexes.Count;

    /// <summary>-1 off the grid.</summary>
    public int IndexOf(Hex h) => h.Q < _q || h.R < _r || h.Q >= _q + _wide || h.R >= _r + _high ? -1 : _numbers[(h.Q - _q) * _high + h.R - _r];

    public bool Has(Hex h) => IndexOf(h) >= 0;

    /// <summary>-1 where the grid ends.</summary>
    public int Neighbour(int hex, int direction) => _next[hex * 6 + direction];

    public int Distance(int a, int b) => Hexes[a].DistanceTo(Hexes[b]);

    /// <summary>A line of sight passes when one of the two lines beside the centre line crosses nothing that blocks.</summary>
    public bool Clear(int from, int to, Func<int, bool> blocks)
    {
        // Two threads may work out the same line; both find the same, and either may be kept.
        var all = _lines[from] ??= new int[][]?[Count];
        var two = all[to] ??= new[] { Between(Hexes[from], Hexes[to], 1e-6), Between(Hexes[from], Hexes[to], -1e-6) };
        return two.Any(line => !line.Any(blocks));
    }

    /// <summary>Single steps from a hex to everywhere, through what is open; -1 where none lead.</summary>
    public int[] Steps(int from, Func<int, bool> open)
    {
        var steps = new int[Count];
        Array.Fill(steps, -1);
        steps[from] = 0;
        var queue = new Queue<int>();
        queue.Enqueue(from);
        while (queue.TryDequeue(out var h))
            for (var d = 0; d < 6; d++)
            {
                var next = Neighbour(h, d);
                if (next < 0 || steps[next] >= 0 || !open(next)) continue;
                steps[next] = steps[h] + 1;
                queue.Enqueue(next);
            }
        return steps;
    }

    // The lean is parallel to no line between two hexes, so it always picks a side.
    int[] Between(Hex a, Hex b, double lean)
    {
        var n = a.DistanceTo(b);
        var found = new List<int>();
        for (var i = 1; i < n; i++)
        {
            double q = a.Q + (double)(b.Q - a.Q) * i / n + lean, r = a.R + (double)(b.R - a.R) * i / n + 0.37 * lean;
            found.Add(IndexOf(Round(q, r)));
        }
        return found.Where(i => i >= 0).ToArray();
    }

    static Hex Round(double q, double r)
    {
        double s = -q - r, rq = Math.Round(q), rr = Math.Round(r), rs = Math.Round(s);
        double dq = Math.Abs(rq - q), dr = Math.Abs(rr - r), ds = Math.Abs(rs - s);
        if (dq > dr && dq > ds) rq = -rr - rs;
        else if (dr > ds) rr = -rq - rs;
        return new Hex((int)rq, (int)rr);
    }
}
