namespace FusionRpg.Contracts;

/// <summary>Battlefield hints (blueprint inline hints on `BattlefieldResolutionRequest`).</summary>
public sealed record BattlefieldHints(
    IReadOnlyList<string>? TerrainTags = null,
    DangerTier? DangerTierHint = null);

/// <summary>Battlefield resolution request (blueprint `BattlefieldResolutionRequest`).</summary>
public sealed record BattlefieldResolutionRequest(
    string RequestId,
    int PartyCount,
    int EnemyCount,
    string? EncounterId = null,
    string? MapInstanceId = null,
    ContentRef? ZoneRef = null,
    ContentRef? BiomeRef = null,
    MapObservation? MapObservation = null,
    string? SeedRef = null,
    BattlefieldHints? Hints = null,
    IReadOnlyList<ContentPackPin>? ContentPackPins = null,
    ContentRef? TemplateRef = null);

/// <summary>One template cell override (blueprint grid cells pass-through).</summary>
public sealed record BattlefieldCell(int X, int Y, string? Terrain = null, string? Cover = null);

/// <summary>Resolved grid (blueprint inline grid on `BattlefieldResolution`, cells included).</summary>
public sealed record BattlefieldGrid(int Width, int Height, double CellSizeFeet, IReadOnlyList<BattlefieldCell>? Cells = null);

/// <summary>Battlefield resolution (blueprint `BattlefieldResolution`).</summary>
public sealed record BattlefieldResolution(
    BattlefieldGrid Grid,
    string Digest,
    IReadOnlyList<AutoFilledField> AutoFilled,
    ContentRef? TemplateRef = null,
    string? SeedRef = null);

/// <summary>Battlefield resolver port (blueprint `BattlefieldResolverPort`).</summary>
public interface BattlefieldResolverPort
{
    Task<ReadResult<BattlefieldResolution>> ResolveBattlefieldAsync(BattlefieldResolutionRequest request);
}
