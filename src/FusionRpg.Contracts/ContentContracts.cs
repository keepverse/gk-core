namespace FusionRpg.Contracts;

/// <summary>Danger tiers (blueprint `DangerTier`); wire names preserved for pack data.</summary>
public enum DangerTier { Trivial, Low, Moderate, High, Severe, Extreme }

public static class DangerTiers
{
    public static string? NameOf(DangerTier tier) => tier switch
    {
        DangerTier.Trivial => "trivial",
        DangerTier.Low => "low",
        DangerTier.Moderate => "moderate",
        DangerTier.High => "high",
        DangerTier.Severe => "severe",
        DangerTier.Extreme => "extreme",
        _ => null,
    };

    public static bool TryParse(string? raw, out DangerTier tier)
    {
        tier = raw switch
        {
            "trivial" => DangerTier.Trivial,
            "low" => DangerTier.Low,
            "moderate" => DangerTier.Moderate,
            "high" => DangerTier.High,
            "severe" => DangerTier.Severe,
            "extreme" => DangerTier.Extreme,
            _ => default,
        };
        return raw is not null && NameOf(tier) == raw;
    }

    /// <summary>Rank order for highest-tier selection (blueprint `DANGER_TIER_RANK`).</summary>
    public static int Rank(DangerTier tier) => (int)tier;
}

/// <summary>World scales (blueprint `WorldScale`).</summary>
public enum WorldScale { Small, Medium, Large }

public static class WorldScales
{
    public static string? NameOf(WorldScale scale) => scale switch
    {
        WorldScale.Small => "small",
        WorldScale.Medium => "medium",
        WorldScale.Large => "large",
        _ => null,
    };

    public static bool TryParse(string? raw, out WorldScale scale)
    {
        scale = raw switch
        {
            "small" => WorldScale.Small,
            "medium" => WorldScale.Medium,
            "large" => WorldScale.Large,
            _ => default,
        };
        return raw is not null && NameOf(scale) == raw;
    }

    /// <summary>Biomes selected per scale when hints are absent (blueprint `SCALE_BIOME_COUNT`).</summary>
    public static int BiomeCount(WorldScale scale) => scale switch
    {
        WorldScale.Small => 1,
        WorldScale.Large => 3,
        _ => 2,
    };
}

/// <summary>Content pack manifest (blueprint `ContentPackManifest`).</summary>
public sealed record ContentPackManifest(
    int SchemaVersion,
    string Id,
    string Version,
    string Digest,
    string? Integrity = null,
    string? License = null,
    string? Provenance = null,
    IReadOnlyList<ContentPackPin>? Dependencies = null);

/// <summary>Document header (blueprint `ContentDocumentInfo`).</summary>
public sealed record ContentDocumentInfo(
    ContentRef Ref,
    int SchemaVersion,
    string Digest,
    string? Title = null);

/// <summary>Document body (blueprint `ContentDocument`); data validated by the consuming resolver's schema kind.</summary>
public sealed record ContentDocument(
    ContentDocumentInfo Info,
    System.Text.Json.Nodes.JsonNode? Data);

/// <summary>Bounded listing query (blueprint `ContentListQuery`); empty filters mean bounded default list.</summary>
public sealed record ContentListQuery(string? PackId = null, string? Kind = null, int? Limit = null);

/// <summary>
/// Read-only catalog boundary (blueprint `ContentCatalogPort`): resolvers and
/// the Director depend on this lookup port instead of reaching into pack files.
/// </summary>
public interface ContentCatalogPort
{
    Task<ReadResult<ContentPackManifest>> ResolvePackAsync(ContentPackPin pin);
    Task<ReadResult<ContentDocumentInfo>> ResolveDocumentAsync(ContentRef contentRef);
    Task<ReadResult<ContentDocument>> ReadDocumentAsync(ContentRef contentRef);
    Task<ReadResult<IReadOnlyList<ContentDocumentInfo>>> ListDocumentsAsync(ContentListQuery query);
}

/// <summary>Resolver context derived from OperationContext (blueprint `ContentResolutionContext` Pick).</summary>
public sealed record ContentResolutionContext(
    string RequestId,
    string? CampaignId = null,
    string? ChatSessionId = null,
    string? MapInstanceId = null,
    string? SeedRef = null,
    IReadOnlyList<ContentPackPin>? PackPins = null);

/// <summary>World preset input (blueprint `WorldPreset`).</summary>
public sealed record WorldPreset(
    string Name,
    string? Theme = null,
    IReadOnlyList<string>? BiomeHints = null,
    DangerTier? DangerTierHint = null,
    WorldScale? Scale = null);

/// <summary>Compiled world (blueprint `WorldResolution`).</summary>
public sealed record WorldResolution(
    string WorldId,
    ContentRef ContentRef,
    IReadOnlyList<ContentRef> MapProfileRefs,
    IReadOnlyList<ContentPackPin> ContentPackPins,
    string ContentDigest,
    IReadOnlyList<AutoFilledField> AutoFilled);

/// <summary>
/// World content resolution port (blueprint `WorldForgeResolutionPort`):
/// deterministic, validated against pinned content; missing optional fields
/// are auto-filled with an audit trail instead of failing for incompleteness.
/// </summary>
public interface WorldForgeResolutionPort
{
    Task<ReadResult<WorldResolution>> ResolveWorldAsync(WorldPreset preset, ContentResolutionContext context);
}

/// <summary>Persist a compiled world preset (blueprint `WorldPresetAuthoringPort`).</summary>
public interface WorldPresetAuthoringPort
{
    Task<MutationResult<WorldResolution>> CreateWorldPresetAsync(WorldPreset preset, OperationContext context);
}

/// <summary>Character creation preset input (blueprint `CharacterCreationPreset`).</summary>
public sealed record CharacterCreationPreset(
    string Name,
    string? Concept = null,
    string? AncestryHint = null,
    string? ClassHint = null,
    string? Tone = null);

/// <summary>Resolved character preset (blueprint `ResolvedCharacterPreset`).</summary>
public sealed record ResolvedCharacterPreset(
    string DisplayName,
    int Level,
    IReadOnlyList<ContentRef> SelectedContentRefs,
    string ContentDigest,
    IReadOnlyList<AutoFilledField> AutoFilled,
    ContentRef? PresetRef = null,
    string? AncestryId = null,
    string? ClassId = null,
    string? BackgroundId = null);

/// <summary>Content-side character preset resolver (blueprint `CharacterCreationContentResolverPort`).</summary>
public interface CharacterCreationContentResolverPort
{
    Task<ReadResult<ResolvedCharacterPreset>> ResolveCharacterPresetAsync(
        CharacterCreationPreset preset, ContentResolutionContext context);
}

/// <summary>One content edit (blueprint `ContentEdit`).</summary>
public sealed record ContentEdit(string Op, string Path, System.Text.Json.Nodes.JsonNode? Value = null);

/// <summary>Edit plan against a pinned pack (blueprint `ContentEditPlan`).</summary>
public sealed record ContentEditPlan(
    ContentPackPin PackPin,
    string BaseDigest,
    IReadOnlyList<ContentEdit> Edits);

/// <summary>Edit preview with digest (blueprint `ContentEditPreview`).</summary>
public sealed record ContentEditPreview(
    string BaseDigest,
    string PreviewDigest,
    IReadOnlyList<string> ChangedPaths,
    IReadOnlyList<string>? Diagnostics = null);

/// <summary>World-editor authoring seam (blueprint `ContentAuthoringPort`); the runtime Director never authors content directly.</summary>
public interface ContentAuthoringPort
{
    Task<ReadResult<ContentEditPreview>> PreviewEditAsync(ContentEditPlan plan, OperationContext context);
    Task<MutationResult<ContentPackPin>> ApplyEditAsync(ContentEditPlan plan, string previewDigest, OperationContext context);
}
