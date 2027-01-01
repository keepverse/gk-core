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
    public const int SchemaVersion = 1;

    readonly DataKernel _kernel;

    public CharacterCarriedInventoryStore(DataKernel kernel)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        if (_kernel.ListKinds().All(k => k.Kind != KindName))
            _kernel.RegisterKind(new KindDefinition(KindName, Owner, SchemaVersion, (data, _) => ValidatePayload(data)));
    }

    static IReadOnlyList<string>? ValidatePayload(JsonNode? node)
    {
        if (node is not JsonObject o) return new[] { "carried inventory must be an object" };
        var issues = new List<string>();
        if (o["actorId"] is not JsonValue av || !av.TryGetValue<string>(out var id) || string.IsNullOrWhiteSpace(id))
            issues.Add("actorId is required");
        if (o["stacks"] is not JsonArray) issues.Add("stacks must be an array");
        if (o["itemRefs"] is not null && o["itemRefs"] is not JsonObject) issues.Add("itemRefs must be an object");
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
        return new JsonObject
        {
            ["actorId"] = actorId?.Trim() ?? "",
            ["revision"] = IntOf(data?["revision"]),
            ["stacks"] = outStacks,
        };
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
