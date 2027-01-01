namespace Keepverse.Rpg;

/// <summary>The shape of the board: a hexagon of radius 4. Hexes are numbered by q, then r, so walking the
/// numbers is the tie order of the rules.</summary>
public static class Field
{
    public const int Radius = 4;
    public const int Count = 61;

    public static readonly IReadOnlyList<Hex> Hexes =
        (from q in Enumerable.Range(-Radius, 2 * Radius + 1)
         from r in Enumerable.Range(-Radius, 2 * Radius + 1)
         where Math.Abs(q + r) <= Radius
         select new Hex(q, r)).ToArray();

    static readonly int[,] Numbers = Number();
    static readonly int[,] Next = Neighbours();
    static readonly int[,][][] Lines = new int[Count, Count][][];

    static Field()
    {
        for (var a = 0; a < Count; a++)
            for (var b = 0; b < Count; b++)
                Lines[a, b] = new[] { Between(Hexes[a], Hexes[b], 1e-6), Between(Hexes[a], Hexes[b], -1e-6) };
    }

    /// <summary>-1 off the board.</summary>
    public static int IndexOf(Hex h) => Math.Abs(h.Q) > Radius || Math.Abs(h.R) > Radius || Math.Abs(h.Q + h.R) > Radius
        ? -1 : Numbers[h.Q + Radius, h.R + Radius];

    public static bool Has(Hex h) => IndexOf(h) >= 0;

    public static int Neighbour(int hex, int direction) => Next[hex, direction];

    public static int RingOf(Hex h) => h.DistanceTo(default);

    /// <summary>A line of sight passes when one of the two lines beside the centre line crosses nothing that blocks.</summary>
    public static bool Clear(int from, int to, Func<int, bool> blocks) => Lines[from, to].Any(line => !line.Any(blocks));

    static int[,] Number()
    {
        var n = new int[2 * Radius + 1, 2 * Radius + 1];
        for (var i = 0; i < Hexes.Count; i++) n[Hexes[i].Q + Radius, Hexes[i].R + Radius] = i;
        return n;
    }

    static int[,] Neighbours()
    {
        var n = new int[Count, 6];
        for (var i = 0; i < Count; i++)
            for (var d = 0; d < 6; d++)
                n[i, d] = IndexOf(Hexes[i] + Hex.Directions[d]);
        return n;
    }

    // The lean is parallel to no line between two hexes, so it always picks a side.
    static int[] Between(Hex a, Hex b, double lean)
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
