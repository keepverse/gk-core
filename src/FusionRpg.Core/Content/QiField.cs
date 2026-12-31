namespace FusionRpg.Core.Content;

/// <summary>One qi field cell (blueprint `QiFieldCell`).</summary>
public sealed record QiFieldCell(double Value, double Strength, string Band, double YieldMultiplier);

/// <summary>Qi field cell input (blueprint `QiFieldCellInput`).</summary>
public sealed record QiFieldCellInput(
    uint Seed,
    int X,
    int Y,
    int Width,
    int Height,
    double? Density = null,
    IReadOnlyList<string>? TerrainTags = null,
    double? VeinBonus = null);

/// <summary>
/// Deterministic qi field (blueprint `qi-field.ts`): pure function of
/// (seed, density law, w/h) — coarse+fine value noise 0.72/0.28 at 7x/23x,
/// smoothstep interpolation, 32-bit hash. No per-tile state is stored.
/// Temporal availability (zone stock) is NOT here — world-sim owns stock.
/// </summary>
public static class QiField
{
    public const double MinDensity = 0.05;
    public const double MaxDensity = 4;

    public static readonly IReadOnlyList<(string Band, double MinStrength)> Bands = new[]
    {
        ("blessed", 0.8),
        ("rich", 0.66),
        ("ordinary", 0.52),
        ("thin", 0.4),
        ("barren", 0.28),
        ("absent", 0.0),
    };

    public static readonly IReadOnlyDictionary<string, double> BandYield =
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["absent"] = 0,
            ["barren"] = 0.2,
            ["thin"] = 0.5,
            ["ordinary"] = 1,
            ["rich"] = 1.8,
            ["blessed"] = 3,
        };

    static double Hash01Value(uint seed, int x, int y)
    {
        unchecked
        {
            var v = seed;
            v = v * 374761393u + (uint)x * 668265263u;
            v = v * 69069u + (uint)y * 2246822519u;
            v ^= v >> 13;
            v *= 1274126177u;
            return (v & 0xffffff) / 16777215.0;
        }
    }

    static double Noise01(uint seed, double x, double y)
    {
        var ix = (int)Math.Floor(x);
        var iy = (int)Math.Floor(y);
        var tx = x - ix;
        var ty = y - iy;
        var sx = tx * tx * (3 - 2 * tx);
        var sy = ty * ty * (3 - 2 * ty);
        var c00 = Hash01Value(seed, ix, iy);
        var c10 = Hash01Value(seed, ix + 1, iy);
        var c01 = Hash01Value(seed, ix, iy + 1);
        var c11 = Hash01Value(seed, ix + 1, iy + 1);
        var top = c00 + (c10 - c00) * sx;
        var bottom = c01 + (c11 - c01) * sy;
        return top + (bottom - top) * sy;
    }

    /// <summary>Stable uint32 seed from a string id (FNV-1a over UTF-16 code units).</summary>
    public static uint QiSeedFromString(string text)
    {
        unchecked
        {
            uint h = 0x811c9dc5u;
            foreach (var ch in text)
            {
                h ^= ch;
                h *= 0x01000193u;
            }
            return h;
        }
    }

    public static string BandForStrength(double strength)
    {
        foreach (var (band, minStrength) in Bands)
        {
            if (strength >= minStrength) return band;
        }
        return "absent";
    }

    public static QiFieldCell CellAt(QiFieldCellInput input)
    {
        var density = Math.Min(MaxDensity, Math.Max(MinDensity, input.Density ?? 1));
        var nx = (double)input.X / input.Width;
        var ny = (double)input.Y / input.Height;
        var coarse = Noise01(input.Seed, nx * 7, ny * 7);
        var fine = Noise01(unchecked(input.Seed + 977u), nx * 23, ny * 23);
        var value = Math.Min(1, Math.Max(0, (coarse * 0.72 + fine * 0.28) * density));
        var terrain = 1.0;
        if (input.TerrainTags is not null)
        {
            foreach (var tag in input.TerrainTags)
                terrain *= QiDensity.TerrainModifiers.GetValueOrDefault(tag.Trim().ToLowerInvariant(), 1);
        }
        var vein = 1 + Math.Max(0, input.VeinBonus ?? 0);
        var strength = value * terrain * vein;
        var band = BandForStrength(strength);
        return new QiFieldCell(value, strength, band, BandYield[band]);
    }

    public static IReadOnlyList<string> Grid(
        uint seed, int width, int height, double? density = null,
        Func<int, int, IReadOnlyList<string>?>? terrainAt = null,
        Func<int, int, double?>? veinBonusAt = null)
    {
        var result = new string[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                result[y * width + x] = CellAt(new QiFieldCellInput(
                    seed, x, y, width, height, density, terrainAt?.Invoke(x, y), veinBonusAt?.Invoke(x, y))).Band;
            }
        }
        return result;
    }
}
