using FusionRpg.Contracts;

namespace FusionRpg.Core.StudioWorld;

public sealed class StudioWorldState
{
    public string SessionId { get; init; } = "";
    public string WorldMapId { get; init; } = "";
    public string Name { get; init; } = "";
    public string StartingNodeId { get; init; } = "";
    public string Source { get; init; } = StudioWorldBagContract.SourceMarinara;
    public int SourceRevision { get; init; }
    public string SeedRef { get; init; } = "";
    public int Revision { get; init; }
    public string AuthoredDigest { get; init; } = "";
    public IReadOnlyList<StudioWorldNodeDto> Nodes { get; init; } = Array.Empty<StudioWorldNodeDto>();
}
