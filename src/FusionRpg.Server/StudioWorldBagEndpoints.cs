using FusionRpg.Contracts;
using FusionRpg.Core.StudioBag;
using FusionRpg.Core.StudioSheet;
using FusionRpg.Core.StudioWorld;
using FusionRpg.Data;

namespace FusionRpg.Server;

public static class StudioWorldBagEndpoints
{
    public static void MapStudioWorldBag(this WebApplication app)
    {
        app.MapPost("/api/studio/sessions/{sessionId}/world", (string sessionId, StudioWorldRegisterRequestDto body, RpgStore store) =>
        {
            var packReady = TryPack(out var pack, out var refuse);
            if (!packReady) return refuse!;
            var filled = StudioWorldEngine.Fill(sessionId, body, pack!, store.GetStudioWorld(sessionId));
            if (!filled.Receipt.Accepted) return Results.BadRequest(filled.Receipt);
            store.SaveStudioWorld(filled.State!);
            var saved = store.GetStudioWorld(sessionId)!;
            return Results.Ok(new StudioWorldReceiptDto
            {
                Accepted = true,
                Revision = saved.Revision,
                World = StudioWorldEngine.Project(saved),
            });
        });

        app.MapGet("/api/studio/sessions/{sessionId}/world", (string sessionId, RpgStore store) =>
        {
            var packReady = TryPack(out _, out var refuse);
            if (!packReady) return refuse!;
            var world = store.GetStudioWorld(sessionId);
            if (world is null) return Results.NotFound(WorldRefuse("world_not_found", "world not found"));
            return Results.Ok(StudioWorldEngine.Project(world));
        });

        app.MapGet("/api/studio/sessions/{sessionId}/bags/{actorId}", (string sessionId, string actorId, RpgStore store) =>
        {
            var packReady = TryPack(out var pack, out var refuse);
            if (!packReady) return refuse!;
            var resolved = ActorRefs.RequireNormalized(store, actorId);
            if (!resolved.Ok) return ActorRefError(resolved);
            actorId = resolved.InstanceId!;
            var bag = store.GetStudioBag(sessionId, actorId);
            if (bag is null) return Results.NotFound(BagRefuse("bag_not_found", "bag not found"));
            return Results.Ok(StudioBagEngine.Project(bag, pack!));
        });

        app.MapPost("/api/studio/sessions/{sessionId}/bags/{actorId}/add", (string sessionId, string actorId, StudioBagMutateRequestDto body, RpgStore store) =>
            MutateBag(sessionId, actorId, body, store, add: true));

        app.MapPost("/api/studio/sessions/{sessionId}/bags/{actorId}/remove", (string sessionId, string actorId, StudioBagMutateRequestDto body, RpgStore store) =>
            MutateBag(sessionId, actorId, body, store, add: false));

        app.MapGet("/api/studio/loot/marked/{artId:int}", (int artId) =>
        {
            var packReady = TryPack(out var pack, out var refuse);
            if (!packReady) return refuse!;
            var itemId = pack!.Loot.ItemIdForMarkedArtifact(artId);
            var item = pack.Loot.Find(itemId)!;
            return Results.Ok(new { itemId = item.Id, nameKey = item.NameKey, category = item.Category });
        });
    }

    static IResult MutateBag(string sessionId, string actorId, StudioBagMutateRequestDto body, RpgStore store, bool add)
    {
        var packReady = TryPack(out var pack, out var refuse);
        if (!packReady) return refuse!;
        var resolved = ActorRefs.RequireNormalized(store, actorId);
        if (!resolved.Ok) return ActorRefError(resolved);
        actorId = resolved.InstanceId!;
        var bag = store.GetStudioBag(sessionId, actorId);
        if (bag is null) return Results.NotFound(BagRefuse("bag_not_found", "bag not found"));
        var receipt = add
            ? StudioBagEngine.Add(bag, body, pack!)
            : StudioBagEngine.Remove(bag, body, pack!);
        if (!receipt.Accepted) return Results.BadRequest(receipt);
        var next = new StudioBagState
        {
            SessionId = sessionId,
            ActorId = actorId,
            Revision = receipt.Revision,
            Items = receipt.Bag!.Items.Select(item => new StudioBagItem { ItemId = item.ItemId, Quantity = item.Quantity }).ToList(),
        };
        store.SaveStudioBag(next);
        var saved = store.GetStudioBag(sessionId, actorId)!;
        return Results.Ok(StudioBagEngine.AcceptProjected(saved, pack!));
    }

    static bool TryPack(out StudioKeepversePack? pack, out IResult? refuse)
    {
        try
        {
            pack = StudioKeepversePackHub.Pack;
            refuse = null;
            return true;
        }
        catch (StudioKeepversePackMissingException ex)
        {
            pack = null;
            refuse = Results.Json(WorldRefuse("pack_missing", ex.Message), statusCode: StatusCodes.Status409Conflict);
            return false;
        }
    }

    static IResult ActorRefError(ActorRefResolution resolved) =>
        resolved.ErrorCode == ActorRefs.ErrActorNotFound
            ? Results.NotFound(new { error = resolved.ErrorCode, detail = resolved.Message })
            : Results.BadRequest(new { error = resolved.ErrorCode, detail = resolved.Message });

    static StudioWorldReceiptDto WorldRefuse(string code, string message) =>
        new()
        {
            Accepted = false,
            Refusal = new StudioWorldBagRefusalDto { Code = code, Message = message },
        };

    static StudioBagReceiptDto BagRefuse(string code, string message) =>
        new()
        {
            Accepted = false,
            Refusal = new StudioWorldBagRefusalDto { Code = code, Message = message },
        };
}
