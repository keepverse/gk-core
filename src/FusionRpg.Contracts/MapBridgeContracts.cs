using System.Text.Json.Nodes;

namespace FusionRpg.Contracts;

/// <summary>W9 map outcome apply request/result (ADR-0072). Scope fields must match context.</summary>
public sealed record MapOutcomeRequest(
    string CampaignId,
    string MapInstanceId,
    string Outcome,
    string? ChatSessionId = null,
    string? SaveRef = null);

public sealed record MapOutcomeResult(
    string MapInstanceId,
    string FromState,
    string State,
    bool Regenerate,
    bool Tickable,
    string? SaveRef = null);

/// <summary>Host/GameFlow port applying a validated map outcome (W4 gateway single boundary).</summary>
public interface MapOutcomeApplyPort
{
    Task<MutationResult<MapOutcomeResult>> ApplyMapOutcomeAsync(MapOutcomeRequest request, OperationContext context);
}

/// <summary>Structured direct map-data edit proposal (validated by MapBridge.WorldPatchCore).</summary>
public sealed record WorldPatchActionRequest(
    string CampaignId,
    string MapInstanceId,
    string PatchId,
    JsonNode? Operations,
    string? BaseDigest = null);

/// <summary>Optional gk-vcmi bridge port applying a validated patch; absent bridge refuses domain_port_unavailable.</summary>
public interface WorldPatchApplyPort
{
    Task<MutationResult<WorldPatchApplyResult>> ApplyWorldPatchAsync(
        JsonObject normalizedPatch, string digest, OperationContext context);
}

public sealed record WorldPatchApplyResult(string PatchId, string MapInstanceId, string Digest, string ApplyRef);

public sealed record WorldPatchActionView(
    string CampaignId,
    string MapInstanceId,
    string PatchId,
    string Digest,
    JsonObject Patch,
    string? ApplyRef = null);

public sealed record ProposeDefeatOutcomeRequest(
    string CampaignId,
    string? MapInstanceId,
    string DefeatEventId,
    DefeatOutcome Outcome,
    string? Reason = null,
    string? ChatSessionId = null);

public sealed record ProposeDefeatOutcomeResult(
    string Action,
    string? MapState,
    bool Regenerate,
    string? ChatSessionId = null,
    string? DefeatEventId = null,
    string? ApplyRef = null);

/// <summary>Host/GameFlow port for defeat outcome actions (suspend/end-session/respawn via optional bridge).</summary>
public interface MapDefeatOutcomePort
{
    Task<MutationResult<ProposeDefeatOutcomeResult>> ApplyDefeatOutcomeAsync(
        ProposeDefeatOutcomeRequest request, OperationContext context);
}

/// <summary>Optional hero-respawn bridge port for DefeatOutcome.RespawnHero; absent port refuses.</summary>
public interface HeroRespawnPort
{
    Task<MutationResult<string>> RespawnHeroAsync(
        string campaignId, string? chatSessionId, string? mapInstanceId, string defeatEventId, OperationContext context);
}

/// <summary>Read-only map observation query/view over the optional gk-vcmi HostingStartup bridge.</summary>
public sealed record MapObservationQuery(string CampaignId, string? MapInstanceId = null);

public sealed record MapObservationView(
    string MapInstanceId,
    string Provider,
    JsonNode? Snapshot = null,
    string? Digest = null);

public interface MapObservationPort
{
    Task<ReadResult<MapObservationView>> ObserveAsync(MapObservationQuery query, OperationContext context);
}
