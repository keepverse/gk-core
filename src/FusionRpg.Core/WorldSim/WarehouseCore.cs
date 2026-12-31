using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record TransferStackResult(
    bool Ok,
    JsonArray? Stacks = null,
    JsonObject? Record = null,
    bool AlreadyApplied = false,
    string? Code = null);

public sealed record SettleTransferResult(
    bool Ok,
    JsonArray? Records = null,
    JsonObject? Record = null,
    string? Code = null);

/// <summary>
/// A3 warehouse/transfer ownership from snapshot <c>shared/features/ext/warehouse.ts</c>
/// (W8 T8.4-2): one item has one owner, transferId idempotent, cargo reservation until
/// settlement. Golden vectors from snapshot TS under Node 25.
/// </summary>
public static class WarehouseCore
{
    public const string WarehousePrefix = "warehouse:";
    public const string TransferHolderPrefix = "transfer:";

    public static string WarehouseHolder(string placeId) => WarehousePrefix + placeId;
    public static string TransferHolder(string transferId) => TransferHolderPrefix + transferId;

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out var d)) { value = d; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        JsonValue v when v.TryGetValue<long>(out var l) => l != 0,
        JsonValue v when v.TryGetValue<int>(out var i) => i != 0,
        _ => true,
    };

    static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && Math.Truncate(value) == value && Math.Abs(value) <= 9007199254740991.0;

    static string JsText(JsonNode? node, string fallback = "undefined")
    {
        if (node is null) return fallback;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<double>(out var d)) return JsJson.NumberToString(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
        }
        return node.ToJsonString();
    }

    static bool StrictOptionalEqual(JsonObject left, JsonObject right, string key)
    {
        var leftHas = left.ContainsKey(key);
        var rightHas = right.ContainsKey(key);
        if (leftHas != rightHas) return false;
        if (!leftHas) return true;
        var a = left[key];
        var b = right[key];
        if (a is null || b is null) return a is null && b is null;
        if (a is JsonValue av && b is JsonValue bv)
        {
            if (av.TryGetValue<string>(out var astr) && bv.TryGetValue<string>(out var bstr)) return astr == bstr;
            if (TryNumber(a, out var an) && TryNumber(b, out var bn)) return an == bn;
            if (av.TryGetValue<bool>(out var ab) && bv.TryGetValue<bool>(out var bb)) return ab == bb;
        }
        return false;
    }

    public static JsonObject? FindTransfer(JsonArray records, string transferId)
    {
        foreach (var item in records)
            if (item is JsonObject record && Str(record["transferId"]) == transferId) return record;
        return null;
    }

    public static TransferStackResult TransferStack(JsonArray stacks, JsonObject input)
    {
        var quantityNode = input["quantity"];
        if (!TryNumber(quantityNode, out var quantity) || !IsSafeInteger(quantity) || quantity <= 0)
            return new TransferStackResult(false, Code: "bad_quantity");
        var records = input["records"] as JsonArray ?? new JsonArray();
        var transferId = Str(input["transferId"]) ?? "undefined";
        var existing = FindTransfer(records, transferId);
        var status = input.ContainsKey("status") && input["status"] is not null ? Str(input["status"]) : "in_transit";
        status ??= input.ContainsKey("status") && input["status"] is not null ? input["status"]!.ToJsonString() : "in_transit";
        if (status != "delivered" && status != "in_transit")
            return new TransferStackResult(false, Code: "duplicate_transfer");
        var toHolder = Str(input["toHolder"]);
        if (existing is not null)
        {
            var causeMismatch = input.ContainsKey("causeRef") && !StrictOptionalEqual(existing, input, "causeRef");
            var routeTruthy = existing.ContainsKey("routeId") && Truthy(existing["routeId"]);
            var targetMismatch = !StrictOptionalEqual(existing, input, "toHolder");
            var existingQty = TryNumber(existing["quantity"], out var eq) ? eq : double.NaN;
            var quantityMismatch = existingQty != quantity;
            var existingSource = existing.ContainsKey("sourceStackId") && existing["sourceStackId"] is not null
                ? Str(existing["sourceStackId"])
                : Str(existing["itemId"]);
            var sourceMismatch = existingSource != Str(input["stackId"]);
            var initial = existing.ContainsKey("initialStatus") && existing["initialStatus"] is not null
                ? Str(existing["initialStatus"])
                : null;
            var initialMismatch = !string.IsNullOrEmpty(initial) && initial != status;
            if (routeTruthy || causeMismatch || targetMismatch || quantityMismatch || sourceMismatch || initialMismatch)
                return new TransferStackResult(false, Code: "duplicate_transfer");
            var clonedStacks = new JsonArray();
            foreach (var item in stacks)
                clonedStacks.Add(item is null ? null : Clone(item));
            return new TransferStackResult(true, clonedStacks, CloneObj(existing), true);
        }
        var stackId = Str(input["stackId"]);
        JsonObject? source = null;
        var sourceMatches = 0;
        foreach (var item in stacks)
        {
            if (item is not JsonObject stack || Str(stack["id"]) != stackId) continue;
            if (TryNumber(stack["quantity"], out var sq) && sq > 0) { source = stack; sourceMatches++; }
        }
        if (sourceMatches != 1 || source is null) return new TransferStackResult(false, Code: "unknown_stack");
        var holder = Str(source["holder"]);
        if (holder is not null && holder.StartsWith(TransferHolderPrefix, StringComparison.Ordinal))
            return new TransferStackResult(false, Code: "unknown_stack");
        if (!TryNumber(source["quantity"], out var sourceQty) || sourceQty < quantity)
            return new TransferStackResult(false, Code: "insufficient_quantity");
        var whole = sourceQty == quantity;
        var sourceId = Str(source["id"]) ?? "undefined";
        var cargoStackId = whole ? sourceId : $"{sourceId}:t:{transferId}";
        if (!whole && stacks.Any(item => item is JsonObject stack && Str(stack["id"]) == cargoStackId))
            return new TransferStackResult(false, Code: "duplicate_transfer");
        var next = new JsonArray();
        foreach (var item in stacks)
        {
            if (ReferenceEquals(item, source)) continue;
            if (item is JsonObject stack) next.Add(CloneObj(stack));
        }
        if (!whole)
        {
            var remainder = CloneObj(source);
            remainder["quantity"] = sourceQty - quantity;
            next.Add(remainder);
        }
        var cargo = CloneObj(source);
        cargo["id"] = cargoStackId;
        cargo["quantity"] = quantity;
        cargo["holder"] = status == "delivered" ? toHolder : TransferHolder(transferId);
        next.Add(cargo);
        var filtered = new JsonArray();
        foreach (var item in next)
            if (item is JsonObject stack && TryNumber(stack["quantity"], out var q) && q > 0) filtered.Add(CloneObj(stack));
        var record = new JsonObject
        {
            ["transferId"] = transferId,
        };
        if (holder is not null) record["fromHolder"] = holder;
        record["toHolder"] = toHolder;
        record["itemId"] = source.ContainsKey("item") && source["item"] is not null ? Str(source["item"]) : sourceId;
        record["sourceStackId"] = sourceId;
        record["cargoStackId"] = cargoStackId;
        record["initialStatus"] = status;
        record["quantity"] = quantity;
        record["atMinute"] = input["atMinute"] is null ? null : Clone(input["atMinute"]);
        record["status"] = status;
        if (input.ContainsKey("causeRef") && Truthy(input["causeRef"])) record["causeRef"] = Clone(input["causeRef"]);
        return new TransferStackResult(true, filtered, record, false);
    }

    public static SettleTransferResult SettleTransfer(JsonArray records, string transferId, string status)
    {
        var index = -1;
        for (var i = 0; i < records.Count; i++)
            if (records[i] is JsonObject row && Str(row["transferId"]) == transferId) { index = i; break; }
        if (index < 0) return new SettleTransferResult(false, Code: "unknown_transfer");
        var current = (JsonObject)records[index]!;
        var currentStatus = Str(current["status"]);
        if (currentStatus != "in_transit" && currentStatus != status)
            return new SettleTransferResult(false, Code: "already_settled");
        var record = CloneObj(current);
        record["status"] = status;
        var next = new JsonArray();
        for (var i = 0; i < records.Count; i++)
        {
            var item = records[i];
            if (i == index) next.Add(CloneObj(record));
            else if (item is null) next.Add(null);
            else next.Add(Clone(item));
        }
        return new SettleTransferResult(true, next, CloneObj(record));
    }

    public static JsonObject OwnershipSummary(JsonArray stacks, string itemName, JsonArray holders)
    {
        var output = new JsonObject();
        foreach (var holderNode in holders)
        {
            var holder = Str(holderNode);
            if (holder is null) continue;
            output[holder] = 0;
        }
        foreach (var item in stacks)
        {
            if (item is not JsonObject stack) continue;
            if (Str(stack["name"]) != itemName) continue;
            if (!TryNumber(stack["quantity"], out var quantity) || !(quantity > 0)) continue;
            var holderNode = stack["holder"];
            var key = holderNode is not null
                ? Str(holderNode) ?? JsText(holderNode, "")
                : (output.ContainsKey("bag") ? "bag" : "");
            if (!output.ContainsKey(key)) continue;
            var current = TryNumber(output[key], out var cv) ? cv : 0;
            output[key] = current + quantity;
        }
        return output;
    }
}
