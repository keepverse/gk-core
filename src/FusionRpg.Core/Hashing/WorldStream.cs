using System.Globalization;

namespace FusionRpg.Core.Hashing;

/// <summary>
/// World field-path PRNG stream from snapshot <c>world/compile.ts</c>
/// (<c>fnv1a</c> + <c>tactical-combat/rng.ts mulberry32</c>), ported for W8 T8.4-1
/// society formulas. No final avalanche: matches the world generator stream contract.
/// </summary>
public static class WorldStream
{
    public static uint Fnv1a(string text)
    {
        unchecked
        {
            uint hash = 0x811c9dc5;
            foreach (var ch in text)
            {
                hash ^= ch;
                hash *= 0x01000193;
            }
            return hash;
        }
    }

    static double ToUint32(double value)
    {
        if (!double.IsFinite(value)) return 0;
        var truncated = Math.Truncate(value);
        var modulo = truncated % 4294967296.0;
        if (modulo < 0) modulo += 4294967296.0;
        return modulo;
    }

    static string PathText(object? value) => value switch
    {
        null => "",
        string s => s,
        double d => JsJson.NumberToString(d),
        int i => i.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        _ => value.ToString() ?? "",
    };

    public static string StreamKey(double seed, params object?[] path)
    {
        var seedText = ((long)ToUint32(seed)).ToString(CultureInfo.InvariantCulture);
        return $"{seedText}|{string.Join("|", path.Select(PathText))}";
    }

    public static Func<double> Stream(double seed, params object?[] path)
    {
        return Mulberry32(Fnv1a(StreamKey(seed, path)));
    }

    public static Func<double> Mulberry32(uint seed)
    {
        unchecked
        {
            var a = (int)seed;
            return () =>
            {
                a |= 0;
                a = a + 0x6d2b79f5;
                var t = (a ^ (int)((uint)a >> 15)) * (1 | a);
                t = (t + (t ^ (int)((uint)t >> 7)) * (61 | t)) ^ t;
                return (uint)(t ^ (int)((uint)t >> 14)) / 4294967296.0;
            };
        }
    }
}
