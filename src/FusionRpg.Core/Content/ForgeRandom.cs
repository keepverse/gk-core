using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Hash-based deterministic RNG (blueprint `world-forge-engine/src/random.ts`):
/// `roll01(namespace, key)` = first 48 bits of SHA-256(`seed\0ns\0key`) / 2^48.
/// Distinct seam from the world-sim RNG (different separators) — ported verbatim.
/// </summary>
public sealed class HashDeterministicRandom
{
    readonly string _seedRef;

    public HashDeterministicRandom(string seedRef) => _seedRef = seedRef ?? throw new ArgumentNullException(nameof(seedRef));

    public double Roll01(string ns, string key)
    {
        var hex = ContentDigest.Sha256Hex($"{_seedRef}\0{ns}\0{key}");
        var value = Convert.ToInt64(hex[..12], 16);
        return value / 281474976710656.0; // 2^48
    }
}

/// <summary>Forge seed derivation + weighted pick (blueprint `random.ts`).</summary>
public static class ForgeRandom
{
    /// <summary>`seed:&lt;first 24 hex of SHA-256(join("|"))&gt;` (blueprint `deriveSeedRef`).</summary>
    public static string DeriveSeedRef(IReadOnlyList<string?> parts)
    {
        var payload = string.Join("|", parts.Select(p => p ?? ""));
        using var sha = SHA256.Create();
        var hex = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        return "seed:" + hex[..24];
    }

    public static bool IsNonEmptyString(string? value) => !string.IsNullOrWhiteSpace(value);

    /// <summary>
    /// Weighted pick over a non-empty list using a pre-drawn roll in [0, 1)
    /// (blueprint `weightedPick`): non-finite/negative weights count as 0; an
    /// all-zero selection falls back to the pre-drawn proportion of the count.
    /// </summary>
    public static (T Item, int Index)? WeightedPick<T>(
        IReadOnlyList<T> items, Func<T, double> weightOf, double roll)
    {
        if (items.Count == 0) return null;
        var total = 0.0;
        for (var i = 0; i < items.Count; i++)
        {
            var weight = weightOf(items[i]);
            if (double.IsFinite(weight) && weight > 0) total += weight;
        }
        if (total <= 0) return null;
        var threshold = roll * total;
        var cumulative = 0.0;
        var lastValid = -1;
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (item is null) continue;
            var weight = weightOf(item);
            if (!double.IsFinite(weight) || weight <= 0) continue;
            lastValid = index;
            cumulative += weight;
            if (threshold < cumulative) return (item, index);
        }
        return lastValid >= 0 ? (items[lastValid], lastValid) : null;
    }

    /// <summary>Uniform integer in inclusive [min, max] from a roll in [0, 1) (blueprint `rollInt`).</summary>
    public static int RollInt(int min, int max, double roll)
    {
        var lo = min;
        var hi = max;
        if (hi <= lo) return lo;
        return lo + (int)Math.Floor(roll * (hi - lo + 1));
    }
}
