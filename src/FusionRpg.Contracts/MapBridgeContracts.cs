using System.Text.Json.Nodes;

namespace FusionRpg.Contracts;

/// <summary>Blueprint MapObservationQuery union: by chat or by mapInstance.</summary>
public sealed record MapObservationQuery(
    string By,
    string? MapInstanceId = null,
    string? ChatId = null,
    string? SourceObjectRef = null)
{
    public static MapObservationQuery ForChat(string chatId, string? sourceObjectRef = null) =>
        new("chat", ChatId: chatId, SourceObjectRef: sourceObjectRef);
    public static MapObservationQuery ForMapInstance(string mapInstanceId, string? sourceObjectRef = null) =>
        new("mapInstance", MapInstanceId: mapInstanceId, SourceObjectRef: sourceObjectRef);
}

/// <summary>Blueprint MapObservationPort (read-only live observation over optional bridge).</summary>
public interface MapObservationPort
{
    Task<ReadResult<MapObservation>> ObserveAsync(MapObservationQuery query);
}

public sealed record EncounterZoneView(
    string ZoneId,
    ContentRef? ZoneRef = null,
    ContentRef? BiomeRef = null,
    LevelRange? LevelRange = null,
    DangerTier? DangerTier = null,
    IReadOnlyList<string>? Tags = null);

/// <summary>Blueprint MapKnowledgeView: static map profile/zone bindings from World-Forge content.</summary>
public sealed record MapKnowledgeView(
    string MapRef,
    IReadOnlyList<EncounterZoneView> Zones,
    IReadOnlyList<AutoFilledField> AutoFilled,
    string? MapInstanceId = null,
    ContentRef? ProfileRef = null,
    string? ContentDigest = null);

public sealed record MapKnowledgeQuery(string By, string? ChatId = null, string? MapInstanceId = null)
{
    public static MapKnowledgeQuery ForChat(string chatId) => new("chat", ChatId: chatId);
    public static MapKnowledgeQuery ForMapInstance(string mapInstanceId) => new("mapInstance", MapInstanceId: mapInstanceId);
}

public interface MapKnowledgePort
{
    Task<ReadResult<MapKnowledgeView>> ReadMapKnowledgeAsync(MapKnowledgeQuery query);
}

/// <summary>
/// Blueprint MapOutcome: map-writeback vocabulary after an RPG encounter ends
/// (cleared/defeated remove source object; fled/abandoned keep it; unchanged no mutation).
/// </summary>
public sealed record MapOutcome(
    string MapInstanceId,
    string Outcome,
    string? SourceObjectRef = null,
    string? ZoneId = null,
    string? EncounterId = null);

public sealed record MapOutcomeResult(bool Applied);

/// <summary>Blueprint thin adapter seam for VCMI map writeback (optional bridge implements).</summary>
public interface MapOutcomePort
{
    Task<MutationResult<MapOutcomeResult>> ApplyOutcomeAsync(MapOutcome outcome, OperationContext context);
}

/// <summary>W9 tool/world-patch action payload: closed blueprint ProposeWorldPatchArgs { ops } (scope host-derived).</summary>
public sealed record WorldPatchActionRequest(JsonNode? Ops);

/// <summary>Canonical validated world-patch bridge request (blueprint action apply_world_patch fields).</summary>
public sealed record WorldPatchValidatedRequest(
    string RequestId,
    string Action,
    string Source,
    string ChatId,
    string MapInstanceId,
    IReadOnlyList<JsonObject> Ops,
    string IntentHash,
    long? ExpectedRevision = null);

public sealed record WorldPatchApplyResult(
    string ReceiptId,
    long? Revision,
    JsonNode? Value = null,
    IReadOnlyList<string>? Events = null);

/// <summary>Optional gk-vcmi bridge port applying a validated world-patch proposal.</summary>
public interface WorldPatchApplyPort
{
    Task<MutationResult<WorldPatchApplyResult>> ApplyWorldPatchAsync(
        WorldPatchValidatedRequest request, OperationContext context);
}

/// <summary>W9 defeat outcome action payload (blueprint ProposeDefeatOutcomeArgs; scope host-derived).</summary>
public sealed record ProposeDefeatOutcomeRequest(
    string DefeatEventId,
    DefeatOutcome Outcome,
    string? Reason = null);

public sealed record ProposeDefeatOutcomeResult(
    string Action,
    string? MapState,
    bool Regenerate,
    string? ChatSessionId = null,
    string? DefeatEventId = null,
    string? ApplyRef = null);

/// <summary>Host/GameFlow port for defeat outcomes (suspend map/end session/respawn via optional bridge).</summary>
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

/// <summary>Template-pick intervention contract (bridge provisioner/map template choice; W12 bridge owns application).</summary>
public sealed record MapTemplatePickRequest(
    string ChatId,
    string CampaignId,
    string MapRef,
    string? TemplateRef = null);

public sealed record MapTemplatePickResult(string TemplateRef, string MapRef);

public interface MapTemplatePickPort
{
    Task<MutationResult<MapTemplatePickResult>> PickTemplateAsync(
        MapTemplatePickRequest request, OperationContext context);
}
