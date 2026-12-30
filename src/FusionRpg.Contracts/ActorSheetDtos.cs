namespace FusionRpg.Contracts;

/// <summary>One GG-49 contribution on a derived (or primary) channel — wire shape for sheet/derived.</summary>
public sealed class ActorContributionDto
{
    public string SourceId { get; init; } = "";
    public string Label { get; init; } = "";
    public string Op { get; init; } = "";
    public double Value { get; init; }
}

/// <summary>One derived channel on the actor sheet projection.</summary>
public sealed class ActorSheetChannelDto
{
    public string ChannelId { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Reading { get; init; } = "";
    public string ComposeKind { get; init; } = "";
    /// <summary>
    /// D6 exempt: sheet channel <see cref="Value"/> stays <c>double</c> for now (overflow widen is a
    /// separate Core ticket). Shield HP magnitudes elsewhere stay <c>long</c> — not this DTO.
    /// </summary>
    public double Value { get; init; }
    public IReadOnlyList<ActorContributionDto> Contributions { get; init; } = Array.Empty<ActorContributionDto>();
    /// <summary>UnitClass ledger id from registry/surface (magnitude SSOT).</summary>
    public string UnitClass { get; init; } = "";
    public double DefaultValue { get; init; }
    /// <summary>Null when uncapped (e.g. <c>status.resist.omni</c>).</summary>
    public double? Cap { get; init; }
    /// <summary>D2 authoritative six-state: active|default|capped|stub|no-producer|unregistered.</summary>
    public string RenderState { get; init; } = "";
}

public sealed class ActorElementTypingDto
{
    public string Primary { get; init; } = "";
    public string? Secondary { get; init; }
}

public sealed class ActorStatusGlyphDto
{
    public string StatusId { get; init; } = "";
    public int? RemainingPermille { get; init; }
}

public sealed class ActorResourcePoolDto
{
    public string ResourceId { get; init; } = "";
    public long? Current { get; init; }
    public long? Max { get; init; }
}

public sealed class ActorShieldSummaryDto
{
    public string? ElementId { get; init; }
    public long? Current { get; init; }
    public long? Max { get; init; }
    /// <summary>Layer count when Hot layers are projected (S2); omit/null when no summary.</summary>
    public int? Stacks { get; init; }
}

/// <summary>
/// One drain-order shield layer on the Hot sheet (S1). Order = priority DESC, CreatedSeq ASC.
/// </summary>
public sealed class ActorShieldLayerDto
{
    public string ShieldId { get; init; } = "";
    public string? ElementId { get; init; }
    public long Current { get; init; }
    public long Max { get; init; }
    public int Priority { get; init; }
    public string SourceId { get; init; } = "";
    public bool IsInnate { get; init; }
    public long? RegenPerSecond { get; init; }
    public bool Broken { get; init; }
}

/// <summary>
/// Standing five-axis vector (<c>PowerVector</c> / definitions.md §7) — offense · survivability ·
/// control · utility · economy. Projected on cold UniqueActor sheet via <c>ActorPowerCache.Compose</c>.
/// </summary>
public sealed class ActorStandingDto
{
    public int Offense { get; init; }
    public int Survivability { get; init; }
    public int Control { get; init; }
    public int Utility { get; init; }
    public int Economy { get; init; }
}

/// <summary>One trait row on the character sheet (Q4 read-time traits, AE-2.2): identity from
/// <c>CreatureTraitCatalog</c>, contributions from the sole trait source (<c>TraitAtomSource</c>).</summary>
public sealed class ActorTraitDto
{
    public string TraitId { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Reading { get; init; } = "";
    public IReadOnlyList<ActorContributionDto> Contributions { get; init; } = Array.Empty<ActorContributionDto>();
}

public sealed class ActorIdentitySectionDto
{
    public string InstanceId { get; init; } = "";
    public string? DisplayName { get; init; }
    public string? SpeciesId { get; init; }
    public string? SpeciesName { get; init; }
    public string? Rarity { get; init; }
    public string? Rank { get; init; }
    public string? RankDisplayName { get; init; }
    public string? Variant { get; init; }
    public string? Origin { get; init; }
    public int Star { get; init; }
    public bool Promoted { get; init; }
    public string? ElementPrimary { get; init; }
    public string? ElementSecondary { get; init; }
    public IReadOnlyList<ActorTraitDto> Traits { get; init; } = Array.Empty<ActorTraitDto>();
}

public sealed class ActorProgressionSectionDto
{
    public long Level { get; init; }
    public long Xp { get; init; }
    public long? XpToNext { get; init; }
    public int HpCurrent { get; init; }
    public int HpMax { get; init; }
    public int UnspentAttributePoints { get; init; }
}

public sealed class ActorAttributesSectionDto
{
    public int BaseScore { get; init; }
    public int CreationPoints { get; init; }
    public int PointsPerLevel { get; init; }
    /// <summary>Total points granted by level before any spend: creation + per-level grants.</summary>
    public int TotalPoints { get; init; }
    public int UnspentPoints { get; init; }
    public IReadOnlyDictionary<string, int> Scores { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);
}

public sealed class ActorEquipmentSlotDto
{
    public string Slot { get; init; } = "";
    public string RefKind { get; init; } = "";
    public string RefId { get; init; } = "";
    public string? ItemInstanceId { get; init; }
    public string? ContainerId { get; init; }
}

public sealed class ActorEquipmentModDto
{
    public string ChannelId { get; init; } = "";
    public string SourceId { get; init; } = "";
    public string Label { get; init; } = "";
    public string Op { get; init; } = "";
    public double Value { get; init; }
}

public sealed class ActorEquipmentSectionDto
{
    public IReadOnlyList<ActorEquipmentSlotDto> Slots { get; init; } = Array.Empty<ActorEquipmentSlotDto>();
    /// <summary>Legacy compiled mods JSON from the aggregate row (never re-derived in the projection).</summary>
    public string ModsJson { get; init; } = "{}";
    /// <summary>Equip/insert/combo contributions read off the one Hub bag for this actor's equipment.</summary>
    public IReadOnlyList<ActorEquipmentModDto> Mods { get; init; } = Array.Empty<ActorEquipmentModDto>();
    public IReadOnlyList<string> Loadout { get; init; } = Array.Empty<string>();
}

public sealed class ActorActionsSectionDto
{
    public IReadOnlyList<string> ActionLoadout { get; init; } = Array.Empty<string>();
    /// <summary>All skills currently held by this actor (grant scopes); UI needs held-vs-equipped.</summary>
    public IReadOnlyList<string> HeldActionIds { get; init; } = Array.Empty<string>();
}

public sealed class ActorPathTreeDto
{
    public string TreeId { get; init; } = "";
    public string? Name { get; init; }
    public string Category { get; init; } = "";
    public int OwnedNodeCount { get; init; }
    public long SoulLevels { get; init; }
}

public sealed class ActorPathsSectionDto
{
    public string? SpeciesId { get; init; }
    public string? SpeciesName { get; init; }
    public string? Rank { get; init; }
    public string? RankDisplayName { get; init; }
    public IReadOnlyList<ActorPathTreeDto> Trees { get; init; } = Array.Empty<ActorPathTreeDto>();
}

public sealed class ActorAuraUpkeepDto
{
    public string ResourceId { get; init; } = "";
    public int AmountMin { get; init; }
    public int AmountMax { get; init; }
    public string When { get; init; } = "";
}

public sealed class ActorAuraRowDto
{
    public string AuraId { get; init; } = "";
    public string AptitudeId { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Icon { get; init; } = "";
    public string Reading { get; init; } = "";
    public string AttributeId { get; init; } = "";
    public string Slot { get; init; } = "";
    public int MaxActive { get; init; }
    public string? ExclusiveGroup { get; init; }
    public string ScopeWhere { get; init; } = "";
    public string ScopeRelation { get; init; } = "";
    public IReadOnlyList<string> GrantChannels { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ContestChannels { get; init; } = Array.Empty<string>();
    public bool IsReversed { get; init; }
    public IReadOnlyList<ActorAuraUpkeepDto> Upkeep { get; init; } = Array.Empty<ActorAuraUpkeepDto>();
    public int PerScoreMilli { get; init; }
    public bool Equipped { get; init; }
    public bool Active { get; init; }
    public string State { get; init; } = "locked";
    /// <summary>The owning gate for the enable/disable toggle (B5): actor aura endpoint.</summary>
    public string OwningGateId { get; init; } = "";
}

public sealed class ActorRolesSectionDto
{
    public string RoleLabel { get; init; } = "";
    public bool IsCommander { get; init; }
    public string? CommanderEmpireId { get; init; }
    public IReadOnlyList<string> ContextLabels { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Cold UniqueActor identity + Hot Hub resolve with FULL contribution tracing (GG-49).
/// Hub compose only — never a second private fold.
/// </summary>
public sealed class ActorSheetDto
{
    public string InstanceId { get; init; } = "";
    public long PlayerId { get; init; }
    public string Side { get; init; } = "";
    public int TypeId { get; init; }
    public string? DisplayName { get; init; }
    public string? SpeciesId { get; init; }
    public string? SpeciesName { get; init; }
    public string Phase { get; init; } = "";
    public string? RoleLabel { get; init; }
    public long Level { get; init; }
    public long Xp { get; init; }
    public long? XpToNext { get; init; }
    public ActorElementTypingDto? ElementTyping { get; init; }
    public ActorStandingDto? Standing { get; init; }
    public IReadOnlyList<ActorStatusGlyphDto> LiveStatuses { get; init; } = Array.Empty<ActorStatusGlyphDto>();
    public IReadOnlyList<ActorResourcePoolDto> ResourcePools { get; init; } = Array.Empty<ActorResourcePoolDto>();
    public ActorShieldSummaryDto? ShieldSummary { get; init; }
    /// <summary>Hot drain-order layers (S1); cold empty. Filled with <see cref="ShieldSummary"/> in one ProjectSheet call.</summary>
    public IReadOnlyList<ActorShieldLayerDto> ShieldLayers { get; init; } = Array.Empty<ActorShieldLayerDto>();
    public IReadOnlyList<ActorSheetChannelDto> Derived { get; init; } = Array.Empty<ActorSheetChannelDto>();
    public IReadOnlyList<ActorContributionDto> Primary { get; init; } = Array.Empty<ActorContributionDto>();
    /// <summary>Q2 / AE-2.8: actor's aura rows (authored data + equipped/active/upkeep + owning gate).</summary>
    public IReadOnlyList<ActorAuraRowDto> Auras { get; init; } = Array.Empty<ActorAuraRowDto>();
    /// <summary>Read-time traits (Q4 / AE-2.2): present from creation/mint, never deploy-gated.</summary>
    public IReadOnlyList<ActorTraitDto> Traits { get; init; } = Array.Empty<ActorTraitDto>();
    // Flat additions for existing readers; the section objects carry the same values from one projection.
    public string? Rarity { get; init; }
    public string? Rank { get; init; }
    public string? RankDisplayName { get; init; }
    public string? Variant { get; init; }
    public string? Origin { get; init; }
    public int Star { get; init; }
    public bool Promoted { get; init; }
    public int HpCurrent { get; init; }
    public int HpMax { get; init; }
    public int UnspentAttributePoints { get; init; }
    /// <summary>Attribute-state revision; written only by owning gates (allocate/XP).</summary>
    public int Revision { get; init; }
    // Section read model (AE-2.4): every section is projected from the same aggregate/Hub reads.
    public ActorIdentitySectionDto Identity { get; init; } = new();
    public ActorProgressionSectionDto Progression { get; init; } = new();
    public ActorAttributesSectionDto Attributes { get; init; } = new();
    public ActorEquipmentSectionDto Equipment { get; init; } = new();
    public ActorActionsSectionDto Actions { get; init; } = new();
    public ActorPathsSectionDto Paths { get; init; } = new();
    public ActorRolesSectionDto Roles { get; init; } = new();
}
