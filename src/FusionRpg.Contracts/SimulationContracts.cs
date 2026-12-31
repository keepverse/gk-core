using System.Text.Json.Nodes;

namespace FusionRpg.Contracts;

/// <summary>
/// Lean world-simulation contracts, ported from blueprint
/// `rpg-contracts/src/simulation.ts` under ADR-0065 wave 1 with the D1(a)
/// clock decision applied: tick windows are **whole turns**
/// (`FromTurn`/`ToTurn`), not minutes. The campaign clock view therefore
/// reports the current turn; minute-of-day survives only as chat flavour.
/// </summary>
public sealed record SimulationClockView(string CampaignId, int Turn);

/// <summary>Read-only view of the campaign session's canonical day-turn clock.</summary>
public interface SimulationClockPort
{
    Task<ReadResult<SimulationClockView>> ReadClockAsync(string campaignId);
}

/// <summary>
/// Persisted simulation snapshot. `Revision` is the persisted resulting
/// revision; `ExpectedRevision` on commit is only the CAS precondition.
/// </summary>
public sealed record SimulationSnapshot(
    int SchemaVersion,
    string CampaignId,
    int LastTurn,
    long Revision,
    IReadOnlyDictionary<string, string> ProviderVersions,
    IReadOnlyDictionary<string, JsonNode?> ProviderStates,
    string? ContentDigest = null);

/// <summary>Content seam for providers (weather/ecology tables); pinned before providers run.</summary>
public interface SimulationContentPort
{
    Task<ReadResult<JsonNode?>> ReadContentAsync(ContentRef contentRef);
    Task<ReadResult<IReadOnlyList<ContentPackPin>>> PackPinsAsync();
}

public sealed record SimulationTickContext(
    string ProviderId,
    string CampaignId,
    int FromTurn,
    int ToTurn,
    string ContentDigest,
    SimulationSnapshot Snapshot,
    DeterministicRandomPort Rng,
    IReadOnlyDictionary<string, JsonNode?>? Content = null);

public sealed record SimulationEvent(string Type, JsonObject? Payload = null);

public sealed record SimulationProviderTickResult(
    JsonNode? State = null,
    IReadOnlyList<SimulationEvent>? Events = null);

/// <summary>
/// Pure, synchronous, deterministic provider boundary. Providers do not
/// write other domains or databases; emitted events/effects are applied by
/// the simulation owner after the tick transaction commits.
/// </summary>
public interface SimulationProvider
{
    string Id { get; }
    string Version { get; }
    int Order { get; }
    IReadOnlyList<string>? DependsOn { get; }
    ReadResult<SimulationProviderTickResult> Tick(SimulationTickContext context);
}

public sealed record SimulationAdvanceRequest(
    string RequestId,
    string CampaignId,
    int FromTurn,
    int ToTurn,
    string ContentDigest);

public sealed record SimulationAdvanceResult(
    SimulationSnapshot Snapshot,
    IReadOnlyList<SimulationEvent> Events);

/// <summary>Coordinator/engine boundary; implementation lives in the world-sim core.</summary>
public interface SimulationEnginePort
{
    Task<MutationResult<SimulationAdvanceResult>> AdvanceAsync(SimulationAdvanceRequest request);
}

public sealed record SimulationCommitRequest(
    string RequestId,
    SimulationSnapshot Snapshot,
    IReadOnlyList<SimulationEvent> Events,
    long? ExpectedRevision = null)
{
    /// <summary>
    /// Optional caller intent hash (blueprint `SimulationCommitIntentRequest.intentHash`):
    /// when set the store uses it for idempotency instead of deriving one from the payload.
    /// </summary>
    public string? IntentHashOverride { get; init; }
}

/// <summary>Persistence boundary for simulation-owned state; single writer in the store.</summary>
public interface SimulationStorePort
{
    Task<ReadResult<SimulationSnapshot?>> LoadAsync(string campaignId);
    Task<MutationResult<SimulationSnapshot>> CommitAsync(SimulationCommitRequest request);
}

/// <summary>Read boundary: consumers never branch on null (empty snapshot when uninitialized).</summary>
public interface SimulationReadPort
{
    Task<ReadResult<SimulationSnapshot>> GetSnapshotAsync(string campaignId);
}
