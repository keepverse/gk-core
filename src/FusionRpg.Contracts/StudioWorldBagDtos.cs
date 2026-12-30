namespace FusionRpg.Contracts;

/// <summary>
/// Studio world-fill and bag contract. Session-scoped. Not the Garden Keeper sector map or rpg_item scopes.
/// </summary>
public sealed class StudioWorldBagRefusalDto
{
    public string Code { get; init; } = "";
    public string Message { get; init; } = "";
}

public static class StudioWorldBagContract
{
    public const string ProfileId = "keepverse";
    public const string SourceMarinara = "marinara";
}

public sealed class StudioWorldAutoFilledDto
{
    public string Path { get; init; } = "";
    public string Strategy { get; init; } = "";
}

public sealed class StudioWorldNodeDto
{
    public string Id { get; init; } = "";
    public string? Name { get; init; }
    public string? Kind { get; init; }
    public string? ParentId { get; init; }
    public IReadOnlyList<string>? Links { get; init; }
    public string? Biome { get; init; }
    public string? DangerTier { get; init; }
    public string? MapRef { get; init; }
    public IReadOnlyList<StudioWorldAutoFilledDto> AutoFilled { get; init; } = Array.Empty<StudioWorldAutoFilledDto>();
}

public sealed class StudioWorldStateDto
{
    public string ProfileId { get; init; } = StudioWorldBagContract.ProfileId;
    public string SessionId { get; init; } = "";
    public string WorldMapId { get; init; } = "";
    public string Name { get; init; } = "";
    public string StartingNodeId { get; init; } = "";
    public string Source { get; init; } = StudioWorldBagContract.SourceMarinara;
    public int SourceRevision { get; init; }
    public string SeedRef { get; init; } = "";
    public int Revision { get; init; }
    public IReadOnlyList<StudioWorldNodeDto> Nodes { get; init; } = Array.Empty<StudioWorldNodeDto>();
}

public sealed class StudioWorldRegisterRequestDto
{
    public string? WorldMapId { get; init; }
    public string? Name { get; init; }
    public string StartingNodeId { get; init; } = "";
    public string Source { get; init; } = StudioWorldBagContract.SourceMarinara;
    public int SourceRevision { get; init; }
    public string? SeedRef { get; init; }
    public IReadOnlyList<StudioWorldNodeDto> Nodes { get; init; } = Array.Empty<StudioWorldNodeDto>();
}

public sealed class StudioWorldReceiptDto
{
    public bool Accepted { get; init; }
    public int Revision { get; init; }
    public StudioWorldStateDto? World { get; init; }
    public StudioWorldBagRefusalDto? Refusal { get; init; }
}

public sealed class StudioBagItemDto
{
    public string ItemId { get; init; } = "";
    public int Quantity { get; init; }
    public string NameKey { get; init; } = "";
}

public sealed class StudioBagStateDto
{
    public string ProfileId { get; init; } = StudioWorldBagContract.ProfileId;
    public string SessionId { get; init; } = "";
    public string ActorId { get; init; } = "";
    public int Revision { get; init; }
    public IReadOnlyList<StudioBagItemDto> Items { get; init; } = Array.Empty<StudioBagItemDto>();
}

public sealed class StudioBagMutateRequestDto
{
    public string ItemId { get; init; } = "";
    public int Quantity { get; init; } = 1;
    public int? ExpectedRevision { get; init; }
}

public sealed class StudioBagReceiptDto
{
    public bool Accepted { get; init; }
    public int Revision { get; init; }
    public StudioBagStateDto? Bag { get; init; }
    public StudioWorldBagRefusalDto? Refusal { get; init; }
}
