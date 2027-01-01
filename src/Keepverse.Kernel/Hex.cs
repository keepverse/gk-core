namespace Keepverse.Kernel;

/// <summary>Axial coordinates.</summary>
public readonly record struct Hex(int Q, int R)
{
    public static readonly IReadOnlyList<Hex> Directions = new Hex[] { new(1, 0), new(0, 1), new(-1, 1), new(-1, 0), new(0, -1), new(1, -1) };

    public static Hex operator +(Hex a, Hex b) => new(a.Q + b.Q, a.R + b.R);
    public static Hex operator -(Hex a, Hex b) => new(a.Q - b.Q, a.R - b.R);
    public static Hex operator -(Hex a) => new(-a.Q, -a.R);
    public static Hex operator *(Hex a, int k) => new(a.Q * k, a.R * k);

    public int DistanceTo(Hex o) => (Math.Abs(Q - o.Q) + Math.Abs(R - o.R) + Math.Abs(Q + R - o.Q - o.R)) / 2;

    /// <summary>The direction nearest the line to <paramref name="to"/>; a tie goes to the lowest.</summary>
    public int DirectionTo(Hex to)
    {
        var v = to - this;
        int best = 0, bestDot = int.MinValue;
        for (var d = 0; d < 6; d++)
        {
            var u = Directions[d];
            var dot = 2 * (v.Q * u.Q + v.R * u.R) + v.Q * u.R + v.R * u.Q; // twice the plane dot product, kept whole
            if (dot > bestDot) (best, bestDot) = (d, dot);
        }
        return best;
    }

    /// <summary>The direction when <paramref name="to"/> lies on a straight row of hexes from here, else -1.</summary>
    public int StraightTo(Hex to)
    {
        var v = to - this;
        if (v == default || (v.Q != 0 && v.R != 0 && v.Q + v.R != 0)) return -1;
        return DirectionTo(to);
    }

    public override string ToString() => $"({Q},{R})";
}
