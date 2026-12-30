using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Data;
using FusionRpg.Core.Effects.Atoms;

namespace FusionRpg.Server;

public sealed class EnsureStudioActorRequestDto
{
    public string? DisplayName { get; set; }
    public string? PresetId { get; set; }
    public string? Kind { get; set; }
    public long? PlayerId { get; set; }
    public string? IdempotencyKey { get; set; }
    public string? RequestId { get; set; }
}

/// <summary>AE-4.3 — Studio session→actor binding ensure-create (Q3). One actor per session,
/// persisted in <c>rpg_studio_session_actor</c>; world/bag/sheet all share the unified actor id.</summary>
public static class StudioSessionActorEndpoints
{
    public static void MapStudioSessionActor(this WebApplication app)
    {
        app.MapGet("/api/studio/sessions/{sessionId}/actor", (
            string sessionId, RpgStore store, IActorLiveStateStore liveState) =>
        {
            if (string.IsNullOrWhiteSpace(sessionId))
                return Results.BadRequest(new { error = "invalid_session", detail = "sessionId is required" });
            var bound = store.GetStudioSessionActor(sessionId);
            if (string.IsNullOrWhiteSpace(bound))
                return Results.NotFound(new { error = "studio_session_not_bound", detail = "session has no actor yet" });
            var actor = store.GetUniqueActor(bound);
            if (actor is null)
                return Results.Json(new { error = "studio_session_actor_missing", detail = "bound actor no longer exists" }, statusCode: 409);
            return Results.Ok(new
            {
                accepted = true,
                actorId = actor.InstanceId,
                actor,
                sheet = ActorSheetProjection.ProjectSheet(store, actor, liveState)
            });
        });

        app.MapPost("/api/studio/sessions/{sessionId}/actor", (
            string sessionId,
            EnsureStudioActorRequestDto? body,
            RpgStore store,
            IActorLiveStateStore liveState,
            IConfiguration config) =>
        {
            if (string.IsNullOrWhiteSpace(sessionId))
                return Results.BadRequest(new { error = "invalid_session", detail = "sessionId is required" });
            var existingId = store.GetStudioSessionActor(sessionId);
            if (!string.IsNullOrWhiteSpace(existingId))
            {
                var existing = store.GetUniqueActor(existingId);
                if (existing is not null)
                {
                    var explicitPreset = string.IsNullOrWhiteSpace(body?.PresetId) ? null : body!.PresetId!.Trim();
                    if (explicitPreset is not null)
                    {
                        if (!CharacterPresetHub.IsConfigured)
                            return Results.Json(new { error = "presets_unavailable", detail = "character preset catalog is not configured" }, statusCode: 409);
                        var presetsForReplace = CharacterPresetHub.Catalog;
                        var defaultPresetId = presetsForReplace.DefaultPreset.PresetId;
                        if (string.Equals(explicitPreset, defaultPresetId, StringComparison.Ordinal))
                        {
                            // Explicit default preset on a session actor is a rename/no-op only while the
                            // actor is still fresh; a progressed actor refuses a changed name by name instead
                            // of returning accepted:true/no-op (CP4F-P1-2).
                            if (!string.IsNullOrWhiteSpace(body?.DisplayName)
                                && !string.Equals(body!.DisplayName!.Trim(), existing.DisplayName, StringComparison.Ordinal))
                            {
                                if (!store.TryNameFreshStudioActor(existing.InstanceId, body.DisplayName))
                                    return Results.BadRequest(new
                                    {
                                        error = "actor_not_fresh",
                                        detail = "session actor already has progression or creation state; name/preset was not applied"
                                    });
                                existing = store.GetUniqueActor(existing.InstanceId)!;
                            }
                            store.EnsureStudioBag(sessionId, existing.InstanceId);
                            return Results.Ok(new
                            {
                                accepted = true,
                                created = false,
                                actorId = existing.InstanceId,
                                actor = existing,
                                sheet = ActorSheetProjection.ProjectSheet(store, existing, liveState)
                            });
                        }
                        var playerIdForReplace = body?.PlayerId ?? config.GetValue<long?>("Keepverse:DefaultPlayerId") ?? 1;
                        var replayKey = string.IsNullOrWhiteSpace(body?.IdempotencyKey ?? body?.RequestId)
                            ? null
                            : (body!.IdempotencyKey ?? body.RequestId)!.Trim();
                        if (replayKey is not null)
                        {
                            var priorActor = store.GetCharacterCreateRequestActor(playerIdForReplace, replayKey);
                            if (priorActor is not null)
                            {
                                if (!string.Equals(priorActor, existing.InstanceId, StringComparison.Ordinal))
                                    return Results.BadRequest(new { error = "request_id_conflict", detail = "idempotency key belongs to another actor" });
                                return Results.Ok(new
                                {
                                    accepted = true,
                                    created = false,
                                    replayed = true,
                                    appliedPreset = explicitPreset,
                                    actorId = existing.InstanceId,
                                    actor = existing,
                                    sheet = ActorSheetProjection.ProjectSheet(store, existing, liveState)
                                });
                            }
                        }
                        var presetName = !string.IsNullOrWhiteSpace(body?.DisplayName)
                            ? body!.DisplayName!.Trim()
                            : existing.DisplayName ?? presetsForReplace.Get(explicitPreset)?.DisplayName ?? "Adventurer";
                        var specForReplace = new CharacterCreationSpec(
                            explicitPreset, presetName, null, null, "plant", 0,
                            $"studio-apply:{sessionId}:{existing.InstanceId}:{explicitPreset}");
                        var resolvedForReplace = CharacterCreationEngine.Resolve(specForReplace, CharacterAttributeRulesHub.Rules, presetsForReplace);
                        if (!resolvedForReplace.Accepted || resolvedForReplace.Plan is null)
                            return Results.BadRequest(new { error = resolvedForReplace.Code ?? "invalid_request", detail = resolvedForReplace.Message ?? "invalid request" });
                        var applied = store.ApplyCreationPlanToFreshStudioActor(
                            existing.InstanceId, resolvedForReplace.Plan, playerIdForReplace,
                            replayKey);
                        if (!applied.Ok || applied.Actor is null)
                        {
                            var status = applied.RefusalCode == "not_found" ? 404 : 400;
                            return Results.Json(new
                            {
                                error = applied.RefusalCode ?? "preset_apply_failed",
                                detail = applied.RefusalMessage ?? "preset apply failed"
                            }, statusCode: status);
                        }
                        store.EnsureStudioBag(sessionId, existing.InstanceId);
                        return Results.Ok(new
                        {
                            accepted = true,
                            created = false,
                            replayed = applied.Replayed,
                            appliedPreset = explicitPreset,
                            actorId = applied.Actor.InstanceId,
                            actor = applied.Actor,
                            sheet = ActorSheetProjection.ProjectSheet(store, applied.Actor, liveState)
                        });
                    }
                    if (!string.IsNullOrWhiteSpace(body?.DisplayName)
                        && !string.Equals(body!.DisplayName!.Trim(), existing.DisplayName, StringComparison.Ordinal))
                    {
                        if (!store.TryNameFreshStudioActor(existing.InstanceId, body.DisplayName))
                            return Results.BadRequest(new
                            {
                                error = "actor_not_fresh",
                                detail = "session actor already has progression or creation state; name was not applied"
                            });
                        existing = store.GetUniqueActor(existing.InstanceId)!;
                    }
                    store.EnsureStudioBag(sessionId, existing.InstanceId);
                    return Results.Ok(new
                    {
                        accepted = true,
                        created = false,
                        actorId = existing.InstanceId,
                        actor = existing,
                        sheet = ActorSheetProjection.ProjectSheet(store, existing, liveState)
                    });
                }
                return Results.Json(new { error = "studio_session_actor_missing", detail = "bound actor no longer exists" }, statusCode: 409);
            }

            if (!CharacterPresetHub.IsConfigured)
                return Results.Json(new { error = "presets_unavailable", detail = "character preset catalog is not configured" }, statusCode: 409);
            var playerId = body?.PlayerId ?? config.GetValue<long?>("Keepverse:DefaultPlayerId") ?? 1;
            var presets = CharacterPresetHub.Catalog;
            var presetId = string.IsNullOrWhiteSpace(body?.PresetId) ? null : body!.PresetId;
            var defaultName = string.IsNullOrWhiteSpace(body?.DisplayName)
                ? (presetId is not null ? presets.Get(presetId)?.DisplayName : null) ?? presets.DefaultPreset.DisplayName ?? "Adventurer"
                : body!.DisplayName;
            var callerRequestKey = string.IsNullOrWhiteSpace(body?.IdempotencyKey ?? body?.RequestId)
                ? null
                : (body!.IdempotencyKey ?? body.RequestId)!.Trim();
            var spec = new CharacterCreationSpec(
                presetId, defaultName, body?.Kind, null, "plant", 0,
                callerRequestKey ?? $"studio-session:{sessionId}");
            var resolved = CharacterCreationEngine.Resolve(spec, CharacterAttributeRulesHub.Rules, presets);
            if (!resolved.Accepted || resolved.Plan is null)
                return Results.BadRequest(new { error = resolved.Code ?? "invalid_request", detail = resolved.Message ?? "invalid request" });

            var outcome = store.CreateUnifiedCharacter(playerId, resolved.Plan, spec.RequestId);
            if (!outcome.Ok || outcome.Actor is null)
                return Results.BadRequest(new { error = outcome.RefusalCode ?? "create_failed", detail = outcome.RefusalMessage ?? "create failed" });
            if (!store.BindStudioSessionActor(sessionId, outcome.Actor.InstanceId))
                return Results.Json(new { error = "studio_session_bind_failed", detail = "could not bind session actor" }, statusCode: 409);
            store.EnsureStudioBag(sessionId, outcome.Actor.InstanceId);
            return Results.Ok(new
            {
                accepted = true,
                created = !outcome.Replayed,
                actorId = outcome.Actor.InstanceId,
                actor = outcome.Actor,
                sheet = ActorSheetProjection.ProjectSheet(store, outcome.Actor, liveState)
            });
        });

    }
}
