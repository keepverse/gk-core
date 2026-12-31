namespace FusionRpg.Core.Cultivation;

/// <summary>Shared deterministic math matching blueprint JS semantics.</summary>
internal static class CultivationMath
{
    public static double Clamp01(double x) => x < 0 ? 0 : x > 1 ? 1 : x;

    /// <summary>JS `Math.round` semantics (ties round toward +∞).</summary>
    public static double JsRound(double value) => Math.Floor(value + 0.5);

    /// <summary>FNV-1a 32-bit hash over UTF-16 code units, matching the TS implementations.</summary>
    public static uint Fnv1a(string text)
    {
        unchecked
        {
            var h = 0x811c9dc5u;
            foreach (var ch in text)
            {
                h ^= ch;
                h *= 0x01000193u;
            }
            return h;
        }
    }

    public static double StableHash01(string text) => Fnv1a(text) / (double)0xffffffffu;
}
