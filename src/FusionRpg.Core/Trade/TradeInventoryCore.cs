using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Trade;

/// <summary>
/// Inventory capacity/purse/entry arithmetic from snapshot rpg-engine inventory
/// (`coins.ts`, `rules.ts`, catalog-aware capacity) — W10 T10.5f. Reused by the
/// pure NPC trade transaction planner; canonical gk-core bag remains StudioBagEngine.
/// </summary>
public static class TradeInventoryCore
{
    public const double CopperCp = 1, SilverCp = 10, GoldCp = 100, PlatinumCp = 1000;

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static bool IsTrue(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static JsonArray CloneArr(JsonArray a) => (JsonArray)JsonNode.Parse(a.ToJsonString())!;

    static double CoinNumber(JsonNode? value) =>
        Num(value) is double d && double.IsFinite(d) && d > 0 ? Math.Floor(d) : 0;

    public static JsonObject NormalizeCoins(JsonNode? raw)
    {
        var obj = raw as JsonObject;
        return new JsonObject
        {
            ["cp"] = CoinNumber(obj?["cp"]), ["sp"] = CoinNumber(obj?["sp"]),
            ["gp"] = CoinNumber(obj?["gp"]), ["pp"] = CoinNumber(obj?["pp"]),
        };
    }

    public static double CoinsToCp(JsonNode? coins)
    {
        var c = NormalizeCoins(coins);
        return Num(c["cp"])!.Value + Num(c["sp"])!.Value * SilverCp
            + Num(c["gp"])!.Value * GoldCp + Num(c["pp"])!.Value * PlatinumCp;
    }

    public static JsonObject CpToCoins(double totalCp)
    {
        var safe = double.IsFinite(totalCp) && totalCp > 0 ? Math.Floor(totalCp) : 0;
        var rest = safe;
        var pp = Math.Floor(rest / PlatinumCp); rest -= pp * PlatinumCp;
        var gp = Math.Floor(rest / GoldCp); rest -= gp * GoldCp;
        var sp = Math.Floor(rest / SilverCp); rest -= sp * SilverCp;
        return new JsonObject { ["cp"] = rest, ["sp"] = sp, ["gp"] = gp, ["pp"] = pp };
    }

    public static JsonObject AddCopper(JsonNode? coins, double deltaCp) => CpToCoins(CoinsToCp(coins) + deltaCp);

    public static JsonObject CoinView(JsonNode? coins)
    {
        var normalized = NormalizeCoins(coins);
        var totalCp = CoinsToCp(normalized);
        return new JsonObject
        {
            ["cp"] = Clone(normalized["cp"]), ["sp"] = Clone(normalized["sp"]),
            ["gp"] = Clone(normalized["gp"]), ["pp"] = Clone(normalized["pp"]),
            ["totalCp"] = totalCp, ["totalGp"] = totalCp / GoldCp,
        };
    }

    static double RoundWeight(double value) => Math.Floor(value * 1000 + 0.5) / 1000;
    static bool IsInfinite(double value) => double.IsPositiveInfinity(value);
    static JsonNode CapacityNode(double value) => IsInfinite(value) ? JsonValue.Create("infinite") : JsonValue.Create(value);

    static double AddCapacity(double baseValue, JsonNode? grant, double bonus)
    {
        var grantInfinite = grant is JsonValue gv && gv.TryGetValue<string>(out var gs) && gs == "infinite";
        if (IsInfinite(bonus) || grantInfinite) return double.PositiveInfinity;
        double grantNum = grant is not null ? (Num(grant) ?? double.NaN) : 0;
        var add = double.IsFinite(grantNum) ? grantNum : 0;
        var next = bonus + add;
        return double.IsFinite(next) ? next : baseValue;
    }

    static double TotalCapacity(double baseValue, double bonus)
    {
        if (IsInfinite(bonus)) return double.PositiveInfinity;
        var total = baseValue + bonus;
        return double.IsFinite(total) ? Math.Max(0, total) : baseValue;
    }

    static double RemainingCapacity(double total, double used)
    {
        if (IsInfinite(total)) return double.PositiveInfinity;
        return Math.Max(0, RoundWeight(total - used));
    }

    static JsonNode? StorageNode(double? value)
    {
        if (value is null) return null;
        return CapacityNode(value.Value);
    }

    public static JsonObject ComputeInventoryCapacity(JsonArray entries, double? baseSlots = null, double? baseWeight = null)
    {
        var slotsBase = Math.Max(0, baseSlots ?? 100);
        var weightBase = Math.Max(0, baseWeight ?? 50);
        double bonusSlots = 0, bonusWeight = 0;
        foreach (var node in entries)
        {
            if (node is not JsonObject entry || !IsTrue(entry["equipped"])) continue;
            var storage = TradeEconomyCore.ResolveItemProfile(entry).Storage;
            if (storage is null) continue;
            if (storage.Slots.HasValue)
                bonusSlots = AddCapacity(slotsBase, StorageNode(storage.Slots), bonusSlots);
            if (storage.Weight.HasValue)
                bonusWeight = AddCapacity(weightBase, StorageNode(storage.Weight), bonusWeight);
        }
        var slots = TotalCapacity(slotsBase, bonusSlots);
        var weight = TotalCapacity(weightBase, bonusWeight);
        double usedWeight = 0;
        foreach (var node in entries)
            if (node is JsonObject entry)
                usedWeight += TradeEconomyCore.ResolveItemProfile(entry).Weight * TradeEconomyCore.EntryQuantity(entry);
        usedWeight = RoundWeight(usedWeight);
        var usedSlots = entries.Count;
        return new JsonObject
        {
            ["baseSlots"] = slotsBase, ["baseWeight"] = weightBase,
            ["bonusSlots"] = CapacityNode(bonusSlots), ["bonusWeight"] = CapacityNode(bonusWeight),
            ["slots"] = CapacityNode(slots), ["weight"] = CapacityNode(weight),
            ["usedSlots"] = usedSlots, ["usedWeight"] = usedWeight,
            ["remainingSlots"] = CapacityNode(RemainingCapacity(slots, usedSlots)),
            ["remainingWeight"] = CapacityNode(RemainingCapacity(weight, usedWeight)),
        };
    }

    static string JsNum(double value) => JsJson.Stringify(JsonValue.Create(value));

    public static JsonObject ValidateInventoryCapacity(JsonArray entries, double? baseSlots = null, double? baseWeight = null)
    {
        var capacity = ComputeInventoryCapacity(entries, baseSlots, baseWeight);
        var slotsNode = capacity["slots"]!;
        if (!(slotsNode is JsonValue sv && sv.TryGetValue<string>(out var ss) && ss == "infinite"))
        {
            var slots = Num(slotsNode)!.Value;
            var usedSlots = Num(capacity["usedSlots"])!.Value;
            if (usedSlots > slots)
            {
                return new JsonObject
                {
                    ["ok"] = false,
                    ["refusal"] = new JsonObject
                    {
                        ["code"] = "inventory_slots_full",
                        ["message"] = $"Inventory has {JsNum(usedSlots)}/{JsNum(slots)} slots used",
                        ["details"] = CloneObj(capacity),
                    },
                };
            }
        }
        var weightNode = capacity["weight"]!;
        if (!(weightNode is JsonValue wv && wv.TryGetValue<string>(out var ws) && ws == "infinite"))
        {
            var weight = Num(weightNode)!.Value;
            var usedWeight = Num(capacity["usedWeight"])!.Value;
            if (usedWeight > weight + 1e-9)
            {
                return new JsonObject
                {
                    ["ok"] = false,
                    ["refusal"] = new JsonObject
                    {
                        ["code"] = "inventory_weight_full",
                        ["message"] = $"Inventory weight {JsNum(usedWeight)}/{JsNum(weight)} is over the limit",
                        ["details"] = CloneObj(capacity),
                    },
                };
            }
        }
        return new JsonObject { ["ok"] = true };
    }

    static bool SameItem(JsonObject left, JsonObject right) =>
        Str(left["id"]) == Str(right["id"]) && Str(left["item"]?["kind"]) == Str(right["item"]?["kind"])
        && Str(left["item"]?["id"]) == Str(right["item"]?["id"]);

    public static JsonArray AddEntryToInventory(JsonArray entries, JsonObject entry)
    {
        var existing = entries.OfType<JsonObject>().FirstOrDefault(item => SameItem(item, entry));
        var next = new JsonArray();
        if (existing is null)
        {
            foreach (var item in entries) next.Add(Clone(item));
            next.Add(CloneObj(entry));
            return next;
        }
        foreach (var node in entries)
        {
            if (node is JsonObject item && SameItem(item, entry))
            {
                var merged = CloneObj(item);
                merged["quantity"] = TradeEconomyCore.EntryQuantity(item) + TradeEconomyCore.EntryQuantity(entry);
                next.Add(merged);
            }
            else next.Add(Clone(node));
        }
        return next;
    }

    public static JsonObject? RemoveEntryQuantity(JsonArray entries, string entryId, double quantity)
    {
        if (!(double.IsFinite(quantity) && Math.Floor(quantity) == quantity) || quantity < 1) return null;
        var entry = entries.OfType<JsonObject>().FirstOrDefault(item => Str(item["id"]) == entryId);
        if (entry is null) return null;
        var owned = TradeEconomyCore.EntryQuantity(entry);
        if (quantity > owned) return null;
        var removed = CloneObj(entry);
        removed["quantity"] = quantity;
        var next = new JsonArray();
        var undefinedQuantity = !entry.ContainsKey("quantity");
        if ((undefinedQuantity && quantity == 1) || quantity >= owned)
        {
            foreach (var node in entries)
                if (!(node is JsonObject item && Str(item["id"]) == entryId)) next.Add(Clone(node));
        }
        else
        {
            foreach (var node in entries)
            {
                if (node is JsonObject item && Str(item["id"]) == entryId)
                {
                    var changed = CloneObj(item);
                    changed["quantity"] = owned - quantity;
                    next.Add(changed);
                }
                else next.Add(Clone(node));
            }
        }
        return new JsonObject { ["entries"] = next, ["removed"] = removed };
    }

    public static JsonObject? RemoveMany(JsonArray entries, IReadOnlyList<(string EntryId, double Quantity)> removals)
    {
        var current = CloneArr(entries);
        var removed = new JsonArray();
        foreach (var (entryId, quantity) in removals)
        {
            var result = RemoveEntryQuantity(current, entryId, quantity);
            if (result is null) return null;
            current = CloneArr((JsonArray)result["entries"]!);
            removed.Add(Clone(result["removed"]));
        }
        return new JsonObject { ["entries"] = current, ["removed"] = removed };
    }

    public static string UniqueEntryId(JsonArray entries, string preferred)
    {
        var used = new HashSet<string>(entries.OfType<JsonObject>().Select(e => Str(e["id"]) ?? ""), StringComparer.Ordinal);
        if (!used.Contains(preferred)) return preferred;
        var suffix = 2;
        while (used.Contains($"{preferred}#{suffix}")) suffix++;
        return $"{preferred}#{suffix}";
    }

    public static JsonArray AddTransferredEntries(JsonArray entries, JsonArray removedItems, string idPrefix)
    {
        var current = CloneArr(entries);
        foreach (var node in removedItems)
        {
            if (node is not JsonObject item) continue;
            var id = UniqueEntryId(current, $"{idPrefix}:{Str(item["id"])}");
            var copy = CloneObj(item);
            copy["id"] = id;
            current = AddEntryToInventory(current, copy);
        }
        return current;
    }
}
