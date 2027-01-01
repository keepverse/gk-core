using Keepverse.Kernel;

namespace FusionRpg.Core.Battle;

/// <summary>The old engine's name for <see cref="RandomStream"/>: the same numbers, one generator for both games.
/// New code uses the stream itself.</summary>
public sealed class SeededRng
{
    public const int RngAlgoVersion = 1;

    readonly RandomStream _stream;

    public SeededRng(ulong seed) => _stream = new RandomStream(seed);

    SeededRng(RandomStream stream) => _stream = stream;

    /// <summary>Derive an independent stream from a run seed and a stable stream name.</summary>
    public static SeededRng DeriveStream(ulong runSeed, string streamName) => new(RandomStream.Of(runSeed, streamName));

    public ulong NextULong() => _stream.Next();

    public uint NextUInt(uint maxExclusive) => _stream.Below(maxExclusive);

    public int NextInt(int maxExclusive) => _stream.Below(maxExclusive);

    /// <summary>Integer per-mille roll — combat math stays integer-only; compare against ‰ thresholds.</summary>
    public int NextPerMille() => NextInt(1000);
}
