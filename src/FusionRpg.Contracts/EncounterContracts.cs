namespace FusionRpg.Contracts;

/// <summary>Inclusive level range (blueprint `LevelRange`).</summary>
public sealed record LevelRange(int Min, int Max);

/// <summary>Source-object observation (blueprint `MapObjectObservation`).</summary>
public sealed record MapObjectObservation(
    string ObjectRef,
    string Kind,
    GridPosition? Position = null,
    string? MonsterId = null,
    int? Count = null,
    string? BiomeHint = null,
    string? ZoneHint = null);

/// <summary>Terrain observation (blueprint `MapTerrainObservation`).</summary>
public sealed record MapTerrainObservation(string? BiomeHint = null, IReadOnlyList<string>? Tags = null);

/// <summary>Hero observation (blueprint `MapHeroObservation`).</summary>
public sealed record MapHeroObservation(string HeroId, GridPosition? Position = null);

/// <summary>Partial map observation; no authority/encounter/GM-owned state (blueprint `MapObservation`).</summary>
public sealed record MapObservation(
    int? SchemaVersion,
    string? MapRef,
    string? Source,
    string? MapInstanceId = null,
    MapHeroObservation? Hero = null,
    MapObjectObservation? SourceObject = null,
    MapTerrainObservation? Terrain = null);

/// <summary>Encounter hints (blueprint `EncounterHints` + forge `engineHint`).</summary>
public sealed record EncounterHints(
    string? Intent = null,
    string? BiomeHint = null,
    string? ZoneHint = null,
    DangerTier? DangerTierHint = null,
    string? EngineHint = null);

/// <summary>
/// Encounter resolution request (blueprint `EncounterResolutionRequest`):
/// resolver fills missing technical fields from pinned content and seed; it
/// never accepts rule parameters from client/LLM payloads.
/// </summary>
public sealed record EncounterResolutionRequest(
    string RequestId,
    string SourceKind,
    FsmSnapshot FsmSnapshot,
    PartyView Party,
    string? SourceRef = null,
    string? SourceObjectRef = null,
    MapObservation? MapObservation = null,
    EncounterHints? Hints = null,
    string? SeedRef = null,
    IReadOnlyList<ContentPackPin>? ContentPackPins = null);

/// <summary>Forge-extended encounter request (blueprint `WorldForgeEncounterResolutionRequest`).</summary>
public sealed record ForgeEncounterResolutionRequest(
    string RequestId,
    string SourceKind,
    FsmSnapshot FsmSnapshot,
    PartyView Party,
    string? SourceRef = null,
    string? SourceObjectRef = null,
    MapObservation? MapObservation = null,
    EncounterHints? Hints = null,
    string? SeedRef = null,
    IReadOnlyList<ContentPackPin>? ContentPackPins = null,
    ContentRef? DefinitionRef = null,
    string? DefinitionHint = null,
    string? EngineHint = null,
    int? PartyLevel = null,
    string? Hint = null)
{
    public EncounterResolutionRequest ToContractRequest() => new(
        RequestId, SourceKind, FsmSnapshot, Party, SourceRef, SourceObjectRef,
        MapObservation, Hints, SeedRef, ContentPackPins);
}

/// <summary>Encounter participant (blueprint `EncounterParticipantRef`).</summary>
public sealed record EncounterParticipantRef(
    string ParticipantId,
    string Side,
    string SourceKind,
    string SourceId,
    ContentRef? ContentRef = null,
    int? Count = null);

/// <summary>Resolved encounter spec (blueprint `ResolvedEncounterSpec`).</summary>
public sealed record ResolvedEncounterSpec(
    string Engine,
    IReadOnlyList<EncounterParticipantRef> Participants,
    string SeedRef,
    string SpecDigest,
    IReadOnlyList<AutoFilledField> AutoFilled,
    IReadOnlyList<ContentPackPin> ContentPackPins,
    ContentRef? DefinitionRef = null,
    ContentRef? BattlefieldRef = null,
    ContentRef? ResultPolicyRef = null,
    IReadOnlyList<ContentRef>? LootTableRefs = null);

/// <summary>Forge-resolved spec with zone/biome/threat facts (blueprint `WorldForgeResolvedEncounterSpec`).</summary>
public sealed record ForgeResolvedEncounterSpec(
    string Engine,
    IReadOnlyList<EncounterParticipantRef> Participants,
    string SeedRef,
    string SpecDigest,
    IReadOnlyList<AutoFilledField> AutoFilled,
    IReadOnlyList<ContentPackPin> ContentPackPins,
    ContentRef ZoneRef,
    ContentRef BiomeRef,
    DangerTier DangerTier,
    LevelRange LevelRange,
    double ThreatBudget,
    double ThreatSpent,
    ContentRef? DefinitionRef = null,
    ContentRef? BattlefieldRef = null,
    ContentRef? ResultPolicyRef = null,
    IReadOnlyList<ContentRef>? LootTableRefs = null,
    string? Intent = null)
{
    public ResolvedEncounterSpec ToContractSpec() => new(
        Engine, Participants, SeedRef, SpecDigest, AutoFilled, ContentPackPins,
        DefinitionRef, BattlefieldRef, ResultPolicyRef, LootTableRefs);
}

/// <summary>
/// Encounter resolution port (blueprint `EncounterResolutionPort`): the forge
/// implementation returns the extended spec (typed superset of the contract).
/// </summary>
public interface EncounterResolutionPort
{
    Task<ReadResult<ForgeResolvedEncounterSpec>> ResolveAsync(ForgeEncounterResolutionRequest request);
}
