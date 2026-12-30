using FusionRpg.Contracts;
using FusionRpg.Core.Actions.Aura;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Data;

namespace FusionRpg.Server;

/// <summary>
/// Q2 / AE-2B.2: actor-owned aura state + toggle gate. Active state is durable per UniqueActor
/// instanceId (no player-scope RAM cache), the aura must be equipped in that actor's 5-slot loadout,
/// FIFO eviction follows persisted activation order, and every write returns a named refusal or the
/// new revision. The legacy player-scoped <c>/api/aura-runtime/{playerId}</c> route is gone.
/// </summary>
public static class AuraRuntimeEndpoints
{
    /// <summary>Compatibility no-op: there is no process-local player aura cache anymore (state is
    /// durable per actor); kept so old test fixtures compile until W2B.5 removes the legacy surface.</summary>
    public static void ResetForTests() { }

    static IReadOnlyList<string> EquippedAuraIds(RpgStore store, string instanceId) =>
        (store.GetLoadout(new OwnerScope(OwnerKind.Entity, instanceId)) ?? Array.Empty<string>())
            .Where(AuraContentCatalog.IsKnown)
            .ToList();

    static AuraRuntime BuildRuntime(RpgStore store, string instanceId, IReadOnlyList<string> active)
    {
        var equipped = EquippedAuraIds(store, instanceId);
        return new AuraRuntime(
            AuraTuningHub.Tuning.MaxActiveAuras,
            auraId => equipped.Contains(auraId, StringComparer.Ordinal),
            active);
    }

    static IResult Refusal(ActorRefResolution r) =>
        r.ErrorCode == ActorRefs.ErrActorNotFound
            ? Results.NotFound(new { error = r.ErrorCode, detail = r.Message })
            : Results.BadRequest(new { error = r.ErrorCode, detail = r.Message });

    public static void MapAuraRuntime(this WebApplication app)
    {
        var g = app.MapGroup("/api/actors/{instanceId}/auras");

        g.MapGet("", (string instanceId, RpgStore store) =>
        {
            var resolved = ActorRefs.RequireNormalized(store, instanceId);
            if (!resolved.Ok) return Refusal(resolved);
            var id = resolved.InstanceId!;
            var state = store.GetUniqueActorAuraState(id);
            if (state is null) return Results.NotFound();
            return Results.Ok(new
            {
                instanceId = id,
                activeAuraIds = state.ActiveAuraIds,
                equippedAuraIds = EquippedAuraIds(store, id),
                maxActiveAuras = AuraTuningHub.Tuning.MaxActiveAuras,
                revision = state.Revision,
                upkeepByAura = AuraContentCatalog.All.ToDictionary(
                    a => a.AuraId,
                    a => a.Upkeep.Select(u => new
                    {
                        resourceId = u.ResourceId,
                        amountMin = u.AmountMin,
                        amountMax = u.AmountMax,
                        when = u.When
                    }).ToList()),
            });
        });

        g.MapPost("/enable", async (
            string instanceId, EnableAuraRequest body, RpgStore store, UniqueActorService uniqueActors) =>
        {
            var resolved = ActorRefs.RequireNormalized(store, instanceId);
            if (!resolved.Ok) return Refusal(resolved);
            var id = resolved.InstanceId!;
            if (string.IsNullOrWhiteSpace(body.AuraId) || !AuraContentCatalog.IsKnown(body.AuraId))
                return Results.BadRequest(new { reason = "auraId.unknown" });

            var state = store.GetUniqueActorAuraState(id);
            if (state is null) return Results.NotFound();
            var runtime = BuildRuntime(store, id, state.ActiveAuraIds);
            var result = runtime.Enable(body.AuraId);
            if (!result.Enabled)
                return Results.Conflict(new
                {
                    reason = result.Refusal!.Value.ToString(),
                    auraId = body.AuraId,
                    activeAuraIds = runtime.ActiveAuraIds,
                    revision = state.Revision
                });

            var saved = store.SaveUniqueActorAuraState(
                id, runtime.ActiveAuraIds, body.ExpectedRevision ?? state.Revision);
            if (!saved.Ok)
                return Results.Conflict(new { reason = saved.Reason, instanceId = id });

            foreach (var refusal in await new AuraBindingProducer(store, uniqueActors)
                .SyncAsync(id, runtime.ActiveAuraIds))
                Console.Error.WriteLine($"[aura-bind] refused for actor {id}: {refusal.Reason} — {refusal.Detail}");

            return Results.Ok(new
            {
                instanceId = id,
                enabledAuraId = body.AuraId,
                evictedAuraId = result.EvictedAuraId,
                activeAuraIds = saved.State!.ActiveAuraIds,
                revision = saved.State.Revision
            });
        });

        g.MapPost("/disable", async (
            string instanceId, EnableAuraRequest body, RpgStore store, UniqueActorService uniqueActors) =>
        {
            var resolved = ActorRefs.RequireNormalized(store, instanceId);
            if (!resolved.Ok) return Refusal(resolved);
            var id = resolved.InstanceId!;
            if (string.IsNullOrWhiteSpace(body.AuraId))
                return Results.BadRequest(new { reason = "auraId.missing" });

            var state = store.GetUniqueActorAuraState(id);
            if (state is null) return Results.NotFound();
            var runtime = BuildRuntime(store, id, state.ActiveAuraIds);
            var wasActive = runtime.Disable(body.AuraId);
            var saved = wasActive
                ? store.SaveUniqueActorAuraState(id, runtime.ActiveAuraIds, body.ExpectedRevision ?? state.Revision)
                : null;
            if (saved is { Ok: false })
                return Results.Conflict(new { reason = saved.Reason, instanceId = id });

            if (wasActive)
                foreach (var refusal in await new AuraBindingProducer(store, uniqueActors)
                    .SyncAsync(id, runtime.ActiveAuraIds))
                    Console.Error.WriteLine($"[aura-bind] refused for actor {id}: {refusal.Reason} — {refusal.Detail}");

            var revision = saved?.State?.Revision ?? state.Revision;
            return Results.Ok(new
            {
                instanceId = id,
                disabledAuraId = body.AuraId,
                wasActive,
                activeAuraIds = runtime.ActiveAuraIds,
                revision
            });
        });
    }

    public sealed class EnableAuraRequest
    {
        public string? AuraId { get; set; }
        public long? ExpectedRevision { get; set; }
    }
}
