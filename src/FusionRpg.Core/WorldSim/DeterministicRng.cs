using System.Security.Cryptography;
using System.Text;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Deterministic RNG: SHA-256 over `seedRef|namespace|key`, first 6 bytes
/// big-endian mapped to [0, 1). Ported 1:1 from blueprint
/// `world-sim-engine/src/rng.ts` (the D7 stateless keyed family). No wall
/// clock, no process-global random source.
/// </summary>
public sealed class DeterministicRng : DeterministicRandomPort
{
    const double SixByteRange = 281474976710656.0; // 2^48

    readonly string _seedRef;

    public DeterministicRng(string seedRef)
    {
        if (string.IsNullOrWhiteSpace(seedRef))
            throw new ArgumentException("DeterministicRng requires a non-empty seedRef");
        _seedRef = seedRef;
    }

    public double Roll01(string @namespace, string key)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{_seedRef}|{@namespace}|{key}"));
        long value = 0;
        for (var i = 0; i < 6; i++)
            value = (value << 8) | digest[i];
        return value / SixByteRange;
    }

    /// <summary>
    /// Provider-scoped view: the campaign id seeds the RNG and the provider id
    /// prefixes every namespace, so providers cannot collide with each other
    /// or across campaigns even when they pass the same namespace/key.
    /// </summary>
    public static DeterministicRandomPort CreateProviderRng(string campaignId, string providerId)
    {
        var rng = new DeterministicRng(campaignId);
        var prefix = providerId + ":";
        return new ProviderRngView(rng, prefix);
    }

    sealed class ProviderRngView : DeterministicRandomPort
    {
        readonly DeterministicRng _rng;
        readonly string _prefix;

        public ProviderRngView(DeterministicRng rng, string prefix)
        {
            _rng = rng;
            _prefix = prefix;
        }

        public double Roll01(string @namespace, string key) => _rng.Roll01(_prefix + @namespace, key);
    }
}
