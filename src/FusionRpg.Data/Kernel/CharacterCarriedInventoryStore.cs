using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// W11 T11.5d canonical carried-inventory host persistence over the existing
/// DataKernel (kind characterCarriedInventory, owner rpg, keyed by actor id):
/// normalized game-inventory stacks with deterministic stack ids and CAS kernel
/// revisions. No second bag item store for reward/experience grants.
/// </summary>
public sealed class CharacterCarriedInventoryStore
{
    public const string Owner = "rpg";
    public const string KindName = "characterCarriedInventory";
    public const string GrantKindName = "characterInventoryGrant";
    public const int SchemaVersion = 1;

    readonly DataKernel _kernel;

    public CharacterCarriedInventoryStore(DataKernel kernel)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        if (_kernel.ListKinds().All(k => k.Kind != KindName))
            _kernel.RegisterKind(new KindDefinition(KindName, Owner, SchemaVersion, (data, _) => ValidatePayload(data)));
        if (_kernel.ListKinds().All(k => k.Kind != GrantKindName))
            _kernel.RegisterKind(new KindDefinition(GrantKindName, Owner, SchemaVersion, (data, _) =>
                data is JsonObject o && o["actorId"] is JsonValue av && av.TryGetValue<string>(out var aid) && !string.IsNullOrWhiteSpace(aid)
                    && o["operationKey"] is JsonValue kv && kv.TryGetValue<string>(out var key) && !string.IsNullOrWhiteSpace(key)
                    ? null : new[] { "inventory grant marker requires actorId and operationKey" }));
    }

    static IReadOnlyList<string>? ValidatePayload(JsonNode? node)
    {
        if (node is not JsonObject o) return new[] { "carried inventory must be an object" };
        var issues = new List<string>();
        if (o["actorId"] is not JsonValue av || !av.TryGetValue<string>(out var id) || string.IsNullOrWhiteSpace(id))
            issues.Add("actorId is required");
        if (o["stacks"] is not JsonArray) issues.Add("stacks must be an array");
        if (o["itemRefs"] is not null && o["itemRefs"] is not JsonObject) issues.Add("itemRefs must be an object");
        if (o["coins"] is not null && o["coins"] is not JsonObject) issues.Add("coins must be an object");
        return issues.Count == 0 ? null : issues;
    }

    static int IntOf(JsonNode? node)
    {
        if (node is not JsonValue v) return 0;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return (int)l;
        if (v.TryGetValue<double>(out var d)) return (int)d;
        return 0;
    }

    public JsonArray? ReadStacks(string actorId)
    {
        if (string.IsNullOrWhiteSpace(actorId)) return null;
        var record = _kernel.GetRecord(KindName, actorId.Trim());
        if (record?.Data is not JsonObject data) return new JsonArray();
        return data["stacks"] is JsonArray stacks ? (JsonArray)JsonNode.Parse(stacks.ToJsonString())! : new JsonArray();
    }

    public JsonObject ReadStateForTrade(string actorId)
    {
        var id = actorId?.Trim() ?? "";
        var record = _kernel.GetRecord(KindName, id);
        var data = record?.Data as JsonObject;
        var coins = FusionRpg.Core.Trade.TradeInventoryCore.NormalizeCoins(data?["coins"]);
        var inventory = new JsonArray();
        if (data?["stacks"] is JsonArray stacks)
            foreach (var node in stacks.OfType<JsonObject>())
            {
                var name = node["name"] is JsonValue nv && nv.TryGetValue<string>(out var ns) ? ns : "";
                var refs = data?["itemRefs"] as JsonObject;
                var refObj = refs is not null && refs[name] is JsonObject ro ? ro : null;
                var item = new JsonObject
                {
                    ["kind"] = refObj?["kind"] is JsonValue kv && kv.TryGetValue<string>(out var ks) ? ks : "other",
                    ["id"] = refObj?["id"] is JsonValue iv && iv.TryGetValue<string>(out var ids) ? ids : name,
                    ["version"] = refObj?["version"] is JsonValue vv && vv.TryGetValue<string>(out var vs) ? vs : "1",
                };
                if (refObj is not null && refObj["digest"] is JsonValue dv && dv.TryGetValue<string>(out var dig)) item["digest"] = dig;
                inventory.Add(new JsonObject
                {
                    ["id"] = node["id"] is JsonValue idv && idv.TryGetValue<string>(out var sid) ? sid : name,
                    ["item"] = item,
                    ["quantity"] = node["quantity"] is JsonValue qv && qv.TryGetValue<double>(out var qd) ? qd : 1,
                });
            }
        return new JsonObject
        {
            ["revision"] = record?.Revision ?? 1,
            ["state"] = new JsonObject
            {
                ["id"] = id,
                ["values"] = new JsonObject
                {
                    ["coinCp"] = JsonNode.Parse(coins["cp"]!.ToJsonString()),
                    ["coinSp"] = JsonNode.Parse(coins["sp"]!.ToJsonString()),
                    ["coinGp"] = JsonNode.Parse(coins["gp"]!.ToJsonString()),
                    ["coinPp"] = JsonNode.Parse(coins["pp"]!.ToJsonString()),
                },
                ["inventory"] = inventory,
            },
        };
    }

    public MutationResult<JsonObject> CreditCoins(string actorId, JsonObject coinsDelta, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(actorId))
            return MutationResult<JsonObject>.Refused(new Refusal("invalid_request", "actorId is required"));
        var id = actorId.Trim();
        var existing = _kernel.GetRecord(KindName, id);
        var payloadData = existing?.Data as JsonObject;
        var currentCoins = FusionRpg.Core.Trade.TradeInventoryCore.NormalizeCoins(payloadData?["coins"]);
        var deltaCp = FusionRpg.Core.Trade.TradeInventoryCore.CoinsToCp(coinsDelta);
        var nextCoins = FusionRpg.Core.Trade.TradeInventoryCore.AddCopper(currentCoins, deltaCp);
        var payload = payloadData is null ? new JsonObject() : (JsonObject)JsonNode.Parse(payloadData.ToJsonString())!;
        payload["actorId"] = id;
        payload["stacks"] = payload["stacks"] is JsonArray st ? st : new JsonArray();
        payload["revision"] = (existing?.Revision ?? 0) + 1;
        payload["coins"] = nextCoins;
        var commit = _kernel.Commit(new CommitRequest(Owner, context.RequestId,
            CanonicalJson.ComputeIntentHash(payload),
            new KernelOperation[] { new PutOperation(KindName, id, SchemaVersion, payload, existing?.Revision ?? 0) }));
        return commit switch
        {
            CommitResult.Committed committed => MutationResult<JsonObject>.Committed(payload,
                new ReceiptRef(committed.Receipt.ReceiptId, committed.Receipt.RequestId, committed.Receipt.IntentHash, committed.Receipt.Profile)),
            CommitResult.Replayed replayed => MutationResult<JsonObject>.Replayed(payload,
                new ReceiptRef(replayed.Receipt.ReceiptId, replayed.Receipt.RequestId, replayed.Receipt.IntentHash, replayed.Receipt.Profile)),
            CommitResult.Refused refused => MutationResult<JsonObject>.Refused(
                refused.RefusalDetail ?? new Refusal("invalid_request", "coin credit refused")),
            _ => MutationResult<JsonObject>.Refused(new Refusal("invalid_request", "unknown kernel commit result")),
        };
    }

    public static JsonObject TradePayloadFromState(string actorId, JsonObject characterState, int revision)
    {
        var values = characterState["values"] as JsonObject ?? new JsonObject();
        static double N(JsonNode? node) => node is JsonValue v
            ? (v.TryGetValue<double>(out var d) ? d : (v.TryGetValue<int>(out var i) ? i : (v.TryGetValue<long>(out var l) ? l : 0)))
            : 0;
        var coins = new JsonObject
        {
            ["cp"] = N(values["coinCp"]), ["sp"] = N(values["coinSp"]),
            ["gp"] = N(values["coinGp"]), ["pp"] = N(values["coinPp"]),
        };
        var stacks = new JsonArray();
        var refs = new JsonObject();
        if (characterState["inventory"] is JsonArray inventory)
            foreach (var entry in inventory.OfType<JsonObject>())
            {
                var item = entry["item"] as JsonObject ?? new JsonObject();
                var itemId = item["id"] is JsonValue iv && iv.TryGetValue<string>(out var ids) ? ids : "";
                var quantity = entry["quantity"] is JsonValue qv && qv.TryGetValue<double>(out var qd) ? qd : (entry["quantity"] is JsonValue ql && ql.TryGetValue<long>(out var qlg) ? qlg : 1);
                stacks.Add(new JsonObject
                {
                    ["id"] = entry["id"] is JsonValue idv && idv.TryGetValue<string>(out var sid) ? sid : itemId,
                    ["name"] = itemId,
                    ["quantity"] = quantity,
                });
                var refObj = new JsonObject
                {
                    ["kind"] = item["kind"] is JsonValue kv && kv.TryGetValue<string>(out var ks) ? ks : "other",
                    ["id"] = itemId,
                    ["version"] = item["version"] is JsonValue vv && vv.TryGetValue<string>(out var vs) ? vs : "1",
                };
                if (item["digest"] is JsonValue dv && dv.TryGetValue<string>(out var dig)) refObj["digest"] = dig;
                refs[itemId] = refObj;
            }
        return new JsonObject
        {
            ["actorId"] = actorId,
            ["stacks"] = stacks,
            ["itemRefs"] = refs,
            ["coins"] = coins,
            ["revision"] = revision,
        };
    }

    public JsonObject ReadProjection(string actorId)
    {
        var record = string.IsNullOrWhiteSpace(actorId) ? null : _kernel.GetRecord(KindName, actorId.Trim());
        var data = record?.Data as JsonObject;
        var stacks = (data?["stacks"] as JsonArray ?? new JsonArray());
        var refs = data?["itemRefs"] as JsonObject;
        var outStacks = new JsonArray();
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack) continue;
            var copy = (JsonObject)JsonNode.Parse(stack.ToJsonString())!;
            var name = copy["name"] is JsonValue nv && nv.TryGetValue<string>(out var ns) ? ns : "";
            if (refs is not null && refs[name] is JsonObject r)
            {
                var refCopy = new JsonObject { ["kind"] = r["kind"]?.GetValue<string>() ?? "", ["id"] = r["id"]?.GetValue<string>() ?? "", ["version"] = r["version"]?.GetValue<string>() ?? "" };
                if (r["digest"] is JsonValue dv && dv.TryGetValue<string>(out var d)) refCopy["digest"] = d;
                copy["itemRef"] = refCopy;
            }
            outStacks.Add(copy);
        }
        var projection = new JsonObject
        {
            ["actorId"] = actorId?.Trim() ?? "",
            ["revision"] = (int)(record?.Revision ?? IntOf(data?["revision"])),
            ["stacks"] = outStacks,
        };
        if (data?["coins"] is JsonObject c) projection["coins"] = FusionRpg.Core.Trade.TradeInventoryCore.NormalizeCoins(c);
        return projection;
    }

    /// <summary>
    /// Builds the next carried-inventory payload for one actor with all item/currency
    /// adds merged deterministically (name-key normalization, refs preserved, coins kept).
    /// Used by canonical multi-effect transactions (reward pending commit) so inventory
    /// changes commit atomically with marker/flags instead of per-grant commits.
    /// </summary>
    public (JsonObject Payload, int ExpectedRevision) BuildAddItemsPayload(
        string actorId, IReadOnlyList<(string ItemId, int Quantity, ContentRef? ItemRef)> adds)
    {
        var id = actorId.Trim();
        var existing = _kernel.GetRecord(KindName, id);
        var payloadData = existing?.Data as JsonObject;
        var stacks = payloadData?["stacks"] is JsonArray sa
            ? InventoryCore.NormalizeGameInventoryStacks(sa)
            : new JsonArray();
        var refs = payloadData?["itemRefs"] is JsonObject existingRefs
            ? (JsonObject)JsonNode.Parse(existingRefs.ToJsonString())!
            : new JsonObject();
        foreach (var (itemId, quantity, itemRef) in adds)
        {
            if (quantity <= 0 || string.IsNullOrWhiteSpace(itemId)) continue;
            if (itemRef is not null)
            {
                var refObj = new JsonObject { ["kind"] = itemRef.Kind, ["id"] = itemRef.Id, ["version"] = itemRef.Version };
                if (itemRef.Digest is not null) refObj["digest"] = itemRef.Digest;
                refs[itemId] = refObj;
            }
            var key = InventoryCore.GameInventoryNameKey(itemId);
            JsonObject? match = null;
            foreach (var node in stacks)
                if (node is JsonObject stack && InventoryCore.GameInventoryNameKey(
                        stack["name"] is JsonValue nv && nv.TryGetValue<string>(out var ns) ? ns : "") == key)
                { match = stack; break; }
            if (match is not null)
            {
                var q = match["quantity"] is JsonValue qv && qv.TryGetValue<double>(out var qd) ? qd : 1;
                match["quantity"] = Math.Min(InventoryCore.GameInventoryMaxQuantity, q + quantity);
            }
            else
            {
                var display = itemId.Trim();
                if (display.Length > InventoryCore.GameInventoryNameMaxLength)
                    display = display[..InventoryCore.GameInventoryNameMaxLength];
                var nextStacks = new JsonArray();
                foreach (var node in stacks) nextStacks.Add(node is null ? null : JsonNode.Parse(node.ToJsonString()));
                nextStacks.Add(new JsonObject
                {
                    ["name"] = display,
                    ["quantity"] = Math.Min(InventoryCore.GameInventoryMaxQuantity, quantity),
                });
                stacks = InventoryCore.NormalizeGameInventoryStacks(nextStacks);
            }
        }
        var existingRevision = existing?.Revision ?? 0;
        var expectedRevision = (int)existingRevision;
        var payload = new JsonObject
        {
            ["actorId"] = id,
            ["stacks"] = (JsonArray)JsonNode.Parse(stacks.ToJsonString())!,
            ["revision"] = existingRevision + 1,
            ["itemRefs"] = refs,
        };
        if (payloadData?["coins"] is JsonObject existingCoins) payload["coins"] = JsonNode.Parse(existingCoins.ToJsonString());
        return (payload, expectedRevision);
    }


    /// <summary>
    /// Idempotent canonical item grant keyed by (actorId, operationKey): commits
    /// the merged inventory payload and a durable grant marker in one DataKernel
    /// transaction. Replay returns Replayed without touching inventory; a
    /// mid-list failure cannot leave partial grants because all adds merge into
    /// one normalized payload before commit. Used by create_character starting
    /// gear so replaying the create action never grants twice.
    /// </summary>
    public MutationResult<JsonObject> GrantItemsOnce(
        string actorId, string operationKey,
        IReadOnlyList<(string ItemId, int Quantity, ContentRef? ItemRef)> adds,
        string? reason = null)
    {
        if (string.IsNullOrWhiteSpace(actorId))
            return MutationResult<JsonObject>.Refused(new Refusal("invalid_request", "actorId is required"));
        if (string.IsNullOrWhiteSpace(operationKey))
            return MutationResult<JsonObject>.Refused(new Refusal("invalid_request", "operationKey is required"));
        var id = actorId.Trim();
        var markerId = $"{id}:{operationKey.Trim()}";
        var existingMarker = _kernel.GetRecord(GrantKindName, markerId);
        if (existingMarker?.Data is JsonObject priorMarker)
            return MutationResult<JsonObject>.Replayed(
                (JsonObject)JsonNode.Parse(priorMarker.ToJsonString())!,
                new ReceiptRef($"rc:inventory_grant:{markerId}", "replayed", CanonicalJson.ComputeIntentHash(priorMarker), null));
        var cleanAdds = adds.Where(a => !string.IsNullOrWhiteSpace(a.ItemId) && a.Quantity > 0).ToList();
        if (cleanAdds.Count == 0)
            return MutationResult<JsonObject>.Refused(new Refusal("invalid_payload", "inventory grant requires at least one item"));
        var existing = _kernel.GetRecord(KindName, id);
        var expectedRevision = existing?.Revision ?? 0;
        var (payload, _) = BuildAddItemsPayload(id, cleanAdds);
        var markerPayload = new JsonObject
        {
            ["actorId"] = id,
            ["operationKey"] = operationKey.Trim(),
            ["requestedByName"] = reason,
            ["itemCount"] = cleanAdds.Count,
            ["quantityTotal"] = cleanAdds.Sum(a => a.Quantity),
            ["inventoryRevision"] = expectedRevision + 1,
        };
        var operations = new KernelOperation[]
        {
            new PutOperation(KindName, id, SchemaVersion, payload, expectedRevision),
            new PutOperation(GrantKindName, markerId, SchemaVersion, markerPayload, 0),
        };
        var commit = _kernel.Commit(new CommitRequest(Owner, $"inventoryGrant:{markerId}",
            CanonicalJson.ComputeIntentHash(markerPayload), operations));
        switch (commit)
        {
            case CommitResult.Committed committed:
                return MutationResult<JsonObject>.Committed(markerPayload,
                    new ReceiptRef(committed.Receipt.ReceiptId, committed.Receipt.RequestId, committed.Receipt.IntentHash, committed.Receipt.Profile));
            case CommitResult.Replayed replayed:
                return MutationResult<JsonObject>.Replayed(markerPayload,
                    new ReceiptRef(replayed.Receipt.ReceiptId, replayed.Receipt.RequestId, replayed.Receipt.IntentHash, replayed.Receipt.Profile));
            case CommitResult.Refused refused:
                var raced = _kernel.GetRecord(GrantKindName, markerId);
                if (raced?.Data is JsonObject racedMarker)
                    return MutationResult<JsonObject>.Replayed(racedMarker,
                        new ReceiptRef($"rc:inventory_grant:{markerId}", "replayed", CanonicalJson.ComputeIntentHash(racedMarker), null));
                return MutationResult<JsonObject>.Refused(
                    refused.RefusalDetail ?? new Refusal("invalid_request", "inventory grant commit refused"));
            default:
                return MutationResult<JsonObject>.Refused(new Refusal("invalid_request", "unknown kernel commit result"));
        }
    }

    public MutationResult<int> AddItem(string actorId, string itemId, int quantity, ContentRef? itemRef = null)
    {
        if (string.IsNullOrWhiteSpace(actorId))
            return MutationResult<int>.Refused(new Refusal("invalid_request", "actorId is required"));
        if (string.IsNullOrWhiteSpace(itemId))
            return MutationResult<int>.Refused(new Refusal("invalid_payload", "itemId is required"));
        if (quantity <= 0)
            return MutationResult<int>.Refused(new Refusal("invalid_quantity", "quantity must be positive"));
        var id = actorId.Trim();
        var existing = _kernel.GetRecord(KindName, id);
        var payloadData = existing?.Data as JsonObject;
        var stacks = payloadData?["stacks"] is JsonArray sa
            ? InventoryCore.NormalizeGameInventoryStacks(sa)
            : new JsonArray();
        var key = InventoryCore.GameInventoryNameKey(itemId);
        var refs = payloadData?["itemRefs"] is JsonObject existingRefs
            ? (JsonObject)JsonNode.Parse(existingRefs.ToJsonString())!
            : new JsonObject();
        if (itemRef is not null)
        {
            var refObj = new JsonObject { ["kind"] = itemRef.Kind, ["id"] = itemRef.Id, ["version"] = itemRef.Version };
            if (itemRef.Digest is not null) refObj["digest"] = itemRef.Digest;
            refs[itemId] = refObj;
        }
        JsonObject? match = null;
        foreach (var node in stacks)
            if (node is JsonObject stack && InventoryCore.GameInventoryNameKey(
                    stack["name"] is JsonValue nv && nv.TryGetValue<string>(out var ns) ? ns : "") == key)
            { match = stack; break; }
        if (match is not null)
        {
            var q = match["quantity"] is JsonValue qv && qv.TryGetValue<double>(out var qd) ? qd : 1;
            match["quantity"] = Math.Min(InventoryCore.GameInventoryMaxQuantity, q + quantity);
        }
        else
        {
            var display = itemId.Trim();
            if (display.Length > InventoryCore.GameInventoryNameMaxLength)
                display = display[..InventoryCore.GameInventoryNameMaxLength];
            var nextStacks = new JsonArray();
            foreach (var node in stacks) nextStacks.Add(node is null ? null : JsonNode.Parse(node.ToJsonString()));
            nextStacks.Add(new JsonObject
            {
                ["name"] = display,
                ["quantity"] = Math.Min(InventoryCore.GameInventoryMaxQuantity, quantity),
            });
            stacks = InventoryCore.NormalizeGameInventoryStacks(nextStacks);
        }
        var payload = new JsonObject
        {
            ["actorId"] = id,
            ["stacks"] = (JsonArray)JsonNode.Parse(stacks.ToJsonString())!,
            ["revision"] = (existing?.Revision ?? 0) + 1,
            ["itemRefs"] = refs,
        };
        if (payloadData?["coins"] is JsonObject existingCoins) payload["coins"] = JsonNode.Parse(existingCoins.ToJsonString());
        var expectedRevision = existing?.Revision ?? 0;
        var commit = _kernel.Commit(new CommitRequest(
            Owner,
            $"characterCarriedInventory:{id}:{(existing?.Revision ?? 0) + 1}",
            CanonicalJson.ComputeIntentHash(payload),
            new KernelOperation[] { new PutOperation(KindName, id, SchemaVersion, payload, expectedRevision) }));
        switch (commit)
        {
            case CommitResult.Committed committed:
                return MutationResult<int>.Committed(IntOf(payload["revision"]),
                    new ReceiptRef(committed.Receipt.ReceiptId, committed.Receipt.RequestId,
                        committed.Receipt.IntentHash, committed.Receipt.Profile));
            case CommitResult.Replayed replayed:
                return MutationResult<int>.Replayed(IntOf(payload["revision"]),
                    new ReceiptRef(replayed.Receipt.ReceiptId, replayed.Receipt.RequestId,
                        replayed.Receipt.IntentHash, replayed.Receipt.Profile));
            case CommitResult.Refused refused:
                return MutationResult<int>.Refused(
                    refused.RefusalDetail ?? new Refusal("invalid_request", "carried inventory commit refused"));
            default:
                return MutationResult<int>.Refused(new Refusal("invalid_request", "unknown kernel commit result"));
        }
    }
}
