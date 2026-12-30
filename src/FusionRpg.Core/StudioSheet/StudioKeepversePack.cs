namespace FusionRpg.Core.StudioSheet;

public sealed class StudioKeepversePackMissingException : InvalidOperationException
{
    public StudioKeepversePackMissingException(string message) : base(message) { }
}

public sealed record StudioKeepverseBiomeDef(string Id, string DefaultDangerTier, string MapRef);

public sealed record StudioKeepverseWorldFill(
    string DefaultWorldName,
    string DefaultDangerTier,
    string FallbackMapRef,
    IReadOnlyList<StudioKeepverseBiomeDef> Biomes,
    IReadOnlyList<string> MapRefs);

public sealed record StudioKeepverseItemDef(string Id, string NameKey, string Category);

public sealed record StudioKeepverseLoot(
    IReadOnlyList<StudioKeepverseItemDef> Items,
    IReadOnlyDictionary<int, string> ArtifactItemByArtId,
    string DefaultMarkedItemId)
{
    public StudioKeepverseItemDef? Find(string itemId) =>
        Items.FirstOrDefault(item => string.Equals(item.Id, itemId, StringComparison.Ordinal));

    public string ItemIdForMarkedArtifact(int artId) =>
        ArtifactItemByArtId.TryGetValue(artId, out var itemId) ? itemId : DefaultMarkedItemId;
}

/// <summary>Split world+loot pack (AE-5.1): carries ONLY world-fill and loot content. Character
/// numbers, attributes, XP curve and preset rules live in canonical Keepverse tuning/character code;
/// this pack no longer reads any `content/sheet/*` file or carries a second rule authority.</summary>
public sealed record StudioKeepversePack(
    string ProfileId,
    StudioKeepverseWorldFill World,
    StudioKeepverseLoot Loot);

public static class StudioKeepversePackHub
{
    static StudioKeepversePack? _pack;
    static string? _missingReason;

    public static bool IsLoaded => _pack is not null;

    public static StudioKeepversePack Pack =>
        _pack ?? throw new StudioKeepversePackMissingException(
            _missingReason ?? "keepverse pack is not loaded");

    public static void Configure(StudioKeepversePack pack) =>
        _pack = pack ?? throw new ArgumentNullException(nameof(pack));

    public static void RefuseMissing(string reason)
    {
        _pack = null;
        _missingReason = reason;
    }
}
