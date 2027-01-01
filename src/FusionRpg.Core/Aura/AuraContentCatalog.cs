namespace FusionRpg.Core.Aura;

/// <summary>Authored scope of one aura (Q2, AE-2B.1): lower-case names parsed by the shipped
/// Scope enums (WhereScopes / ScopeHosts / WhoKinds / RelationKinds).</summary>
public sealed record AuraScope(string Where, string Host, string Who, string Relation)
{
    public bool IsSelf => string.Equals(Relation, "self", StringComparison.Ordinal);
    public bool IsAlly => string.Equals(Relation, "ally", StringComparison.Ordinal);
}

/// <summary>One authored upkeep cost row (PerTick).</summary>
public sealed record AuraUpkeepRow(string ResourceId, int AmountMin, int AmountMax, string When);

/// <summary>Authored scaling row (Q1 absolute-attribute model, W2B.4): which absolute attribute
/// score drives the aura and its per-score coefficient; level/rung comes from AuraTuning.RungMapping.</summary>
public sealed record AuraScaling(string AttributeId, int PerScoreMilli);

/// <summary>One authored aura definition, loaded from gk-core/data/tuning/aura-content.v{n}.json.
/// No aura content lives in C# arrays anymore (Q2, AE-2B.1).</summary>
public sealed record AuraContentRow(
    string AuraId,
    string AptitudeId,
    string DisplayName,
    string Icon,
    string Reading,
    string AttributeId,
    string ContainerId,
    string Slot,
    int MaxActive,
    string? ExclusiveGroup,
    AuraScope Scope,
    IReadOnlyList<string> GrantChannels,
    IReadOnlyList<string> ContestChannels,
    bool IsReversed,
    IReadOnlyList<AuraUpkeepRow> Upkeep,
    AuraScaling Scaling);

public sealed record AuraContentCatalogData(
    int SchemaVersion,
    int Version,
    IReadOnlyDictionary<int, int> RungByLevel,
    IReadOnlyList<AuraContentRow> Auras);

/// <summary>Host-injected authored aura catalog (tunables-ssot §7.2 shape: Core parses a stream,
/// the host reads the tuning file and calls Configure once at startup). Replaces the old hardcoded
/// twelve-row C# array (Q2 / AE-2B.1).</summary>
public static class AuraContentCatalog
{
    static AuraContentCatalogData? _data;

    public static bool IsConfigured => _data is not null;
    public static int Version => Data.Version;

    public static void Configure(AuraContentCatalogData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Auras.Count == 0)
            throw new ArgumentException("aura content catalog must contain at least one aura", nameof(data));
        _data = data;
    }

    public static void ResetForTests() => _data = null;

    static AuraContentCatalogData Data => _data ?? throw new InvalidOperationException(
        "AuraContentCatalog.Configure(...) has not run — the host must load " +
        "data/tuning/aura-content.v{n}.json and configure this hub at boot.");

    public static IReadOnlyList<AuraContentRow> All => Data.Auras;

    public static bool IsKnown(string? auraId) =>
        !string.IsNullOrWhiteSpace(auraId) && Data.Auras.Any(a => string.Equals(a.AuraId, auraId, StringComparison.Ordinal));

    /// <summary>True when the aura's content says it reaches the rest of its side.</summary>
    public static bool ReachesAllies(string auraId) => IsKnown(auraId) && Resolve(auraId).Scope.IsAlly;

    public static AuraContentRow Resolve(string auraId) =>
        Data.Auras.FirstOrDefault(a => string.Equals(a.AuraId, auraId, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException($"No aura content row for '{auraId}'.");

    /// <summary>Authored rung table from hero level (B4): data-driven level/rung axis for aura
    /// magnitude; never a private hardcoded f(level) in code.</summary>
    public static IReadOnlyDictionary<int, int> RungByLevel => Data.RungByLevel;

    public static int RungForLevel(int level)
    {
        var lvl = Math.Max(1, level);
        if (Data.RungByLevel.TryGetValue(lvl, out var rung)) return rung;
        var nearest = Data.RungByLevel.Keys.Where(k => k <= lvl).DefaultIfEmpty(Data.RungByLevel.Keys.Min()).Max();
        return Data.RungByLevel[nearest];
    }

    public static string ContainerId(string auraId) => Resolve(auraId).ContainerId;

    public static string? AuraIdForContainer(string? containerId)
    {
        if (string.IsNullOrWhiteSpace(containerId)) return null;
        return Data.Auras.FirstOrDefault(a => string.Equals(a.ContainerId, containerId, StringComparison.Ordinal))?.AuraId;
    }
}
