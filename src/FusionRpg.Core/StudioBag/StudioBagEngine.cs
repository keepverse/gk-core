using FusionRpg.Contracts;
using FusionRpg.Core.StudioSheet;

namespace FusionRpg.Core.StudioBag;

public static class StudioBagEngine
{
    public static StudioBagState Empty(string sessionId, string actorId) =>
        new()
        {
            SessionId = sessionId,
            ActorId = actorId,
            Revision = 1,
            Items = Array.Empty<StudioBagItem>(),
        };

    public static StudioBagReceiptDto Add(StudioBagState bag, StudioBagMutateRequestDto request, StudioKeepversePack pack)
    {
        var check = Check(bag, request, pack);
        if (check is not null) return check;
        var items = bag.Items.Select(Clone).ToList();
        var existing = items.FindIndex(item => string.Equals(item.ItemId, request.ItemId.Trim(), StringComparison.Ordinal));
        if (existing >= 0)
        {
            items[existing] = new StudioBagItem
            {
                ItemId = items[existing].ItemId,
                Quantity = items[existing].Quantity + request.Quantity,
            };
        }
        else
        {
            items.Add(new StudioBagItem { ItemId = request.ItemId.Trim(), Quantity = request.Quantity });
        }
        return Accept(Next(bag, items));
    }

    public static StudioBagReceiptDto Remove(StudioBagState bag, StudioBagMutateRequestDto request, StudioKeepversePack pack)
    {
        var check = Check(bag, request, pack);
        if (check is not null) return check;
        var itemId = request.ItemId.Trim();
        var held = bag.Items.FirstOrDefault(item => string.Equals(item.ItemId, itemId, StringComparison.Ordinal));
        if (held is null || held.Quantity < request.Quantity)
            return Refuse("insufficient_quantity", "bag does not hold that quantity");
        var items = bag.Items
            .Select(item => string.Equals(item.ItemId, itemId, StringComparison.Ordinal)
                ? new StudioBagItem { ItemId = item.ItemId, Quantity = item.Quantity - request.Quantity }
                : Clone(item))
            .Where(item => item.Quantity > 0)
            .ToList();
        return Accept(Next(bag, items));
    }

    public static StudioBagStateDto Project(StudioBagState bag, StudioKeepversePack pack) =>
        new()
        {
            ProfileId = StudioWorldBagContract.ProfileId,
            SessionId = bag.SessionId,
            ActorId = bag.ActorId,
            Revision = bag.Revision,
            Items = bag.Items.Select(item => new StudioBagItemDto
            {
                ItemId = item.ItemId,
                Quantity = item.Quantity,
                NameKey = pack.Loot.Find(item.ItemId)?.NameKey ?? item.ItemId,
            }).ToList(),
        };

    static StudioBagReceiptDto? Check(StudioBagState bag, StudioBagMutateRequestDto request, StudioKeepversePack pack)
    {
        if (request is null) return Refuse("invalid_request", "bag body is required");
        if (string.IsNullOrWhiteSpace(request.ItemId)) return Refuse("invalid_item", "itemId is required");
        if (request.Quantity < 1) return Refuse("invalid_quantity", "quantity must be a positive integer");
        if (pack.Loot.Find(request.ItemId.Trim()) is null)
            return Refuse("unknown_item", $"unknown item '{request.ItemId.Trim()}'");
        if (request.ExpectedRevision is int expected && expected != bag.Revision)
            return Refuse("stale_revision", "bag revision is stale");
        return null;
    }

    static StudioBagState Next(StudioBagState bag, IReadOnlyList<StudioBagItem> items) =>
        new()
        {
            SessionId = bag.SessionId,
            ActorId = bag.ActorId,
            Revision = bag.Revision + 1,
            Items = items,
        };

    static StudioBagItem Clone(StudioBagItem item) =>
        new() { ItemId = item.ItemId, Quantity = item.Quantity };

    static StudioBagReceiptDto Accept(StudioBagState bag) =>
        new()
        {
            Accepted = true,
            Revision = bag.Revision,
            Bag = new StudioBagStateDto
            {
                SessionId = bag.SessionId,
                ActorId = bag.ActorId,
                Revision = bag.Revision,
                Items = bag.Items.Select(item => new StudioBagItemDto
                {
                    ItemId = item.ItemId,
                    Quantity = item.Quantity,
                }).ToList(),
            },
        };

    public static StudioBagReceiptDto AcceptProjected(StudioBagState bag, StudioKeepversePack pack) =>
        new()
        {
            Accepted = true,
            Revision = bag.Revision,
            Bag = Project(bag, pack),
        };

    static StudioBagReceiptDto Refuse(string code, string message) =>
        new()
        {
            Accepted = false,
            Refusal = new StudioWorldBagRefusalDto { Code = code, Message = message },
        };
}
