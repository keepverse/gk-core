namespace FusionRpg.Core.Cultivation;

/// <summary>
/// Cultivation DTOs (blueprint `cultivation-engine/src/types.ts`): pure data
/// shapes crossing the public door. Definitions are content data; no host
/// types leak in. Ported 1:1 for ADR-0054 (W7).
/// </summary>
public sealed record ChannelDef(string Name, double PowerPoint);

public sealed record GrantBand(double Min, double Max);

public abstract record CultivationGate
{
    public abstract string Kind { get; }
}

public sealed record ChannelGate(string Channel, double Amount) : CultivationGate
{
    public override string Kind => "channel";
}

public sealed record ChannelPowerGate(string Channel, double Amount) : CultivationGate
{
    public override string Kind => "channelPower";
}

public sealed record TrackStepGate(string TrackId, double Amount) : CultivationGate
{
    public override string Kind => "trackStep";
}

public sealed record TagGate(string Tag, double Amount) : CultivationGate
{
    public override string Kind => "tag";
}

public sealed record BreakthroughDef(double Chance, double FailureLabourLossPct);

/// <summary>Realm grouping over ordered stages; carries no mechanics.</summary>
public sealed record RealmDef(
    string Id,
    string LabelKey,
    int Order,
    IReadOnlyList<string> StageIds,
    string? ArtThemeKey = null);

public sealed record StageDef(
    string Id,
    string LabelKey,
    string RealmId,
    double FromStep,
    double ToStep,
    double Labour,
    IReadOnlyDictionary<string, GrantBand> Grant,
    IReadOnlyDictionary<string, double> Perfect,
    IReadOnlyList<CultivationGate> Requires,
    BreakthroughDef Breakthrough);

public sealed record ActivityRisk(double FailChance, double LabourLossPct);

public sealed record ActivityDef(
    string Id,
    string TrackId,
    double YieldLabour,
    double TimeCost,
    IReadOnlyList<CultivationGate> Requires,
    IReadOnlyList<string>? CostItemIds = null,
    ActivityRisk? Risk = null);

public sealed record TrackDef(
    string Id,
    string LabelKey,
    IReadOnlyList<ChannelDef> Channels,
    IReadOnlyDictionary<string, double> Magnitudes,
    IReadOnlyList<RealmDef> Realms,
    IReadOnlyList<StageDef> Stages,
    IReadOnlyList<ActivityDef> Activities);

// -- techniques (T7.3 data shapes carried here so data/fixtures compile) ----

public static class TechniqueValues
{
    public const string CategoryInternal = "internal";
    public const string CategoryArts = "arts";
    public const string CategoryMovement = "movement";
    public const string CategoryUltimate = "ultimate";

    public const string EffectYield = "yield";
    public const string EffectBank = "bank";
    public const string EffectPolish = "polish";
    public const string EffectStock = "stock";
    public const string EffectGate = "gate";
    public const string EffectDamage = "damage";
    public const string EffectWard = "ward";

    public const string GradeHeaven = "heaven";
    public const string GradeEarth = "earth";
    public const string GradeHuman = "human";

    public const string CrossingMinor = "minor";
    public const string CrossingMajor = "major";

    public static readonly IReadOnlyList<string> Elements = new[]
    {
        "metal", "wood", "water", "fire", "earth", "wind", "thunder", "light", "dark",
    };

    public static readonly IReadOnlyList<string> Categories = new[]
    {
        CategoryInternal, CategoryArts, CategoryMovement, CategoryUltimate,
    };

    public static readonly IReadOnlyList<string> EffectKeys = new[]
    {
        EffectYield, EffectBank, EffectPolish, EffectStock, EffectGate, EffectDamage, EffectWard,
    };

    public static readonly IReadOnlyList<string> DiscountKeys = new[]
    {
        EffectStock, EffectGate,
    };

    public static bool IsCategory(string? value) => value is not null && Categories.Contains(value);
    public static bool IsEffectKey(string? value) => value is not null && EffectKeys.Contains(value);
    public static bool IsDiscountEffect(string? key) => key is not null && DiscountKeys.Contains(key);
    public static bool IsElement(string? value) => value is not null && Elements.Contains(value);
}

public sealed record TechniqueEffectDef(string Key, double Min, double Max);

/// <summary>
/// Technique learning requirement (blueprint discriminated union flattened by
/// kind; the kind selects which fields are meaningful).
/// </summary>
public sealed record TechniqueRequirement(
    string Kind,
    string? ChannelId = null,
    double? Min = null,
    string? Tag = null,
    string? Element = null,
    string? ItemId = null,
    string? TerrainTag = null,
    string? Band = null,
    string? SiteTag = null);

public sealed record CultivationStandingHeroTile(
    string? ZoneId = null,
    int X = 0,
    int? Y = null,
    int? Z = null,
    int? Level = null);

public sealed record StandingContext(
    IReadOnlyList<string>? TerrainTags = null,
    string? FieldBand = null,
    IReadOnlyDictionary<string, double>? SiteTags = null,
    CultivationStandingHeroTile? HeroTile = null);

public sealed record TechniqueDef(
    string Id,
    string TrackId,
    string LabelKey,
    string Category,
    int MinRealmOrder,
    IReadOnlyList<TechniqueEffectDef> Effects,
    string? Slot = null,
    IReadOnlyList<TechniqueRequirement>? Requirements = null,
    string? TrendId = null,
    string? TrendChannelId = null,
    string? Family = null,
    double? SwitchCostPct = null,
    double? BankLossPct = null,
    IReadOnlyList<TechniqueEffectDef>? Drawbacks = null,
    double? LearnCostLabour = null,
    string? Element = null,
    string? EnhancesRef = null);

public sealed record TechniqueAffixTier(int MinRealmOrder, TechniqueEffectDef Effect);

public sealed record TechniqueAffixDef(
    string Id,
    string LabelKey,
    string Slot,
    IReadOnlyList<string>? Categories,
    string? Element,
    string? Family,
    int? MinRealmOrder,
    IReadOnlyList<TechniqueAffixTier> Tiers);

public sealed record TechniqueFamilyDef(string Id, string LabelKey, IReadOnlyList<string> BlocksFamilies);

public sealed record BreakthroughHistoryEntry(string StageId, string Grade, string Crossing);

/// <summary>Serializable CultivationProgress snapshot (blueprint `CultivationProgressState`).</summary>
public sealed record CultivationProgressState(
    string TrackId,
    string StageId,
    double Labour,
    double PolishLabour,
    IReadOnlyDictionary<string, double> Banked,
    IReadOnlyList<BreakthroughHistoryEntry>? History = null,
    IReadOnlyList<string>? LearnedTechniques = null,
    IReadOnlyList<string>? DissolvedTechniques = null,
    string? TechniqueId = null,
    IReadOnlyList<string>? EquippedTechniques = null,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>? TechniqueRolls = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? TechniqueAffixes = null,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>>? TechniqueAffixRolls = null,
    IReadOnlyDictionary<string, double>? Affinities = null,
    string? LastFamilyId = null,
    string? ElementAffinity = null);

public sealed record ProfileState(int Version, IReadOnlyDictionary<string, CultivationProgressState> Tracks);
