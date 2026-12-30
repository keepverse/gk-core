namespace FusionRpg.Core.StudioBag;

public sealed class StudioBagItem
{
    public string ItemId { get; init; } = "";
    public int Quantity { get; init; }
}

public sealed class StudioBagState
{
    public string SessionId { get; init; } = "";
    public string ActorId { get; init; } = "";
    public int Revision { get; init; }
    public IReadOnlyList<StudioBagItem> Items { get; init; } = Array.Empty<StudioBagItem>();
}
