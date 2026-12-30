using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Data;

namespace FusionRpg.Server;

public sealed class CreateCharacterRequestDto
{
    public string? PresetId { get; set; }
    public string? DisplayName { get; set; }
    public string? Kind { get; set; }
    public string? SpeciesId { get; set; }
    public string? Side { get; set; }
    public int? TypeId { get; set; }
    public long? PlayerId { get; set; }
    public string? IdempotencyKey { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("requestId")]
    public string? RequestId { get; set; }
}

/// <summary>AE-4.1 — the one HTTP entry for creating a unified character (blank/preset).</summary>
public static class CharacterCreationEndpoints
{
    public static void MapCharacterCreation(this WebApplication app)
    {
        app.MapPost("/api/characters", (
            CreateCharacterRequestDto body,
            RpgStore store,
            IActorLiveStateStore liveState,
            IConfiguration config) =>
        {
            if (body is null)
                return Results.BadRequest(new { error = "invalid_request", detail = "create body is required" });
            if (!CharacterPresetHub.IsConfigured)
                return Results.Json(new { error = "presets_unavailable", detail = "character preset catalog is not configured" }, statusCode: 409);

            var playerId = body.PlayerId ?? config.GetValue<long?>("Keepverse:DefaultPlayerId") ?? 1;
            var spec = new CharacterCreationSpec(
                body.PresetId, body.DisplayName, body.Kind, body.SpeciesId, body.Side, body.TypeId,
                body.IdempotencyKey ?? body.RequestId);
            var resolved = CharacterCreationEngine.Resolve(
                spec, CharacterAttributeRulesHub.Rules, CharacterPresetHub.Catalog);
            if (!resolved.Accepted || resolved.Plan is null)
                return Results.BadRequest(new { error = resolved.Code ?? "invalid_request", detail = resolved.Message ?? "invalid request" });

            var outcome = store.CreateUnifiedCharacter(playerId, resolved.Plan, spec.RequestId);
            if (!outcome.Ok || outcome.Actor is null)
                return Results.BadRequest(new { error = outcome.RefusalCode ?? "create_failed", detail = outcome.RefusalMessage ?? "create failed" });
            var sheet = ActorSheetProjection.ProjectSheet(store, outcome.Actor, liveState);
            return Results.Ok(new
            {
                accepted = true,
                replayed = outcome.Replayed,
                actor = outcome.Actor,
                presetId = resolved.Plan.PresetId,
                revision = sheet.Revision,
                sheet
            });
        });

        app.MapPost("/api/actors/{instanceId}/attributes/allocate", (
            string instanceId,
            AllocateActorAttributeRequestDto body,
            RpgStore store,
            IActorLiveStateStore liveState) =>
        {
            if (body is null)
                return Results.BadRequest(new { error = "invalid_request", detail = "allocate body is required" });
            var resolved = ActorRefs.RequireNormalized(store, instanceId);
            if (!resolved.Ok)
                return resolved.ErrorCode == ActorRefs.ErrActorNotFound
                    ? Results.NotFound(new { error = resolved.ErrorCode, detail = resolved.Message })
                    : Results.BadRequest(new { error = resolved.ErrorCode, detail = resolved.Message });
            var rules = CharacterAttributeRulesHub.Rules;
            store.EnsureUniqueActorAttributes(resolved.InstanceId!, rules);
            var result = store.AllocateUniqueActorAttribute(
                resolved.InstanceId!, body.AttributeId ?? "", body.Points, body.ExpectedRevision, rules);
            if (!result.Accepted || result.State is null)
            {
                var status = result.Code == "not_found" ? 404 : 400;
                return Results.Json(new
                {
                    accepted = false,
                    error = result.Code,
                    detail = result.Message,
                    revision = result.State?.Revision ?? 0,
                    revisionLabel = "attributes"
                }, statusCode: status);
            }
            var actor = store.GetUniqueActor(resolved.InstanceId!)!;
            var sheet = ActorSheetProjection.ProjectSheet(store, actor, liveState);
            return Results.Ok(new
            {
                accepted = true,
                error = (string?)null,
                revision = result.State.Revision,
                sheet
            });
        });
    }
}

public sealed class AllocateActorAttributeRequestDto
{
    public string? AttributeId { get; set; }
    public int Points { get; set; } = 1;
    public int? ExpectedRevision { get; set; }
}
