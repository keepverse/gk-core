namespace FusionRpg.Contracts;

/// <summary>Static map-profile resolution (blueprint `MapProfileResolution`).</summary>
public sealed record MapProfileResolution(
    string MapRef,
    ContentRef ProfileRef,
    string ContentDigest,
    IReadOnlyList<AutoFilledField> AutoFilled);

/// <summary>Map profile resolver port (blueprint `MapProfileResolverPort`).</summary>
public interface MapProfileResolverPort
{
    Task<ReadResult<MapProfileResolution>> ResolveMapProfileAsync(string mapRef, ContentResolutionContext context);
}
