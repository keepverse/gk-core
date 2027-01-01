using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Trade;

public sealed class TradeStorageGrant
{
    public double? Slots { get; init; }
    public double? Weight { get; init; }
}

public sealed class TradeItemProfile
{
    public string Name { get; init; } = "";
    public string? NameKey { get; init; }
    public string Category { get; init; } = "other";
    public double Weight { get; init; }
    public double BaseValueCp { get; init; }
    public TradeStorageGrant? Storage { get; init; }
    public string? Slot { get; init; }
    public string? TechniqueId { get; init; }
}

public sealed record TradeManualInfo(string? Name, string? NameKey, double? MinRealmOrder, double? LearnCostLabour);

public sealed class TradeItemLookup
{
    public Func<string, TradeManualInfo?>? Manual { get; init; }
    public Func<JsonObject, TradeItemProfile?>? Profile { get; init; }
}

public sealed class TradeUnitQuote
{
    public bool Accepted { get; init; }
    public double UnitBidCp { get; init; }
    public double TotalBidCp { get; init; }
    public double UnitAskCp { get; init; }
    public double TotalAskCp { get; init; }
    public string? Reason { get; init; }
}

public sealed class TradeQuoteView
{
    public string EntryId { get; init; } = "";
    public bool Accepted { get; init; }
    public double UnitBidCp { get; init; }
    public double TotalBidCp { get; init; }
    public string? Reason { get; init; }
}

/// <summary>
/// NPC market valuation pure core from <c>rpg-engine/src/trade/economy.ts</c> and
/// inventory catalog/rules quantity helpers (W10 T10.5d): item profile resolution
/// (catalog/manual/injected/default), trade rule matching, stock saturation,
/// buy/sell unit quotes with JS rounding, refusal reasons and accepted categories.
/// </summary>
public static class TradeEconomyCore
{
    static readonly Dictionary<string, TradeItemProfile> CatalogProfiles = new(StringComparer.Ordinal)
    {
        ["storage-ring:small"] = new() { Name = "Trữ Vật Giới Chỉ · Sơ Cấp", NameKey = "inventory.item.storage_ring_small", Category = "equipment", Weight = 0.5, BaseValueCp = 300, Storage = new() { Slots = 50, Weight = 25 }, Slot = "ring" },
        ["storage-ring:jade"] = new() { Name = "Trữ Vật Giới Chỉ · Thanh Ngọc", NameKey = "inventory.item.storage_ring_jade", Category = "equipment", Weight = 0.2, BaseValueCp = 12000, Storage = new() { Slots = 150, Weight = 75 }, Slot = "ring" },
        ["storage-ring:void"] = new() { Name = "Hư Không Trữ Vật Giới Chỉ", NameKey = "inventory.item.storage_ring_void", Category = "equipment", Weight = 0, BaseValueCp = 500000, Storage = new() { Slots = double.PositiveInfinity, Weight = double.PositiveInfinity }, Slot = "ring" },
        ["consumables.healing-potion-minor"] = new() { Name = "Hồi thương đan", NameKey = "cultivation.item.healing-potion-minor", Category = "consumable", Weight = 0.5, BaseValueCp = 50 },
        ["consumables.bottled-catharsis-minor"] = new() { Name = "Thanh tâm đan", NameKey = "cultivation.item.bottled-catharsis-minor", Category = "consumable", Weight = 0.5, BaseValueCp = 60 },
        ["junk:empty-vial"] = new() { Name = "Lọ rỗng", NameKey = "inventory.item.empty_vial", Category = "other", Weight = 0.1, BaseValueCp = 0 },
    };
    const double ManualBaseValueCp = 100;
    const double ManualRealmValueCp = 100;
    const double ManualLearnCostValueCp = 10;

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }

    static TradeItemProfile CloneProfile(TradeItemProfile p) => new()
    {
        Name = p.Name,
        NameKey = p.NameKey,
        Category = p.Category,
        Weight = p.Weight,
        BaseValueCp = p.BaseValueCp,
        Storage = p.Storage is null ? null : new TradeStorageGrant { Slots = p.Storage.Slots, Weight = p.Storage.Weight },
        Slot = p.Slot,
        TechniqueId = p.TechniqueId,
    };

    public static double EntryQuantity(JsonObject entry) => EntryQuantityNode(entry.ContainsKey("quantity") ? entry["quantity"] : null);

    static double EntryQuantityNode(JsonNode? value)
    {
        if (value is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) && d > 0)
            return Math.Floor(d);
        return 1;
    }

    public static double ManualValueCp(double minRealmOrder, double learnCostLabour)
    {
        var realm = double.IsFinite(minRealmOrder) ? Math.Max(0, Math.Floor(minRealmOrder)) : 0;
        var cost = double.IsFinite(learnCostLabour) ? Math.Max(0, Math.Ceiling(learnCostLabour)) : 0;
        return ManualBaseValueCp + realm * ManualRealmValueCp + cost * ManualLearnCostValueCp;
    }

    static JsonObject? ItemOf(JsonObject entry) => entry["item"] as JsonObject;

    public static string? TechniqueIdOfManual(JsonObject entry)
    {
        var item = ItemOf(entry);
        if (item is null || Str(item["kind"]) != "technique-manual") return null;
        var id = Str(item["id"]);
        if (id is null || !id.StartsWith("manual:", StringComparison.Ordinal)) return null;
        var techniqueId = id["manual:".Length..];
        return techniqueId.Length > 0 ? techniqueId : null;
    }

    static string CategoryOfEntry(JsonObject entry)
    {
        if (TechniqueIdOfManual(entry) is not null) return "manual";
        var item = ItemOf(entry);
        var id = Str(item?["id"]) ?? "";
        if (CatalogProfiles.TryGetValue(id, out var catalog)) return catalog.Category;
        var kind = (Str(item?["kind"]) ?? "").ToLowerInvariant();
        if (kind == "consumable") return "consumable";
        if (kind is "weapon" or "armor" or "equipment" or "shield") return "equipment";
        if (kind == "vcmi-artifact") return "artifact";
        return "other";
    }

    static TradeItemProfile DefaultProfile(JsonObject entry)
    {
        var category = CategoryOfEntry(entry);
        var item = ItemOf(entry);
        var itemId = Str(item?["id"]) ?? "";
        var kind = (Str(item?["kind"]) ?? "").ToLowerInvariant();
        return category switch
        {
            "equipment" => new() { Name = itemId, Category = category, Weight = 2, BaseValueCp = 200, Slot = kind },
            "consumable" => new() { Name = itemId, Category = category, Weight = 0.5, BaseValueCp = 50 },
            "artifact" => new() { Name = itemId, Category = category, Weight = 1, BaseValueCp = 100 },
            _ => new() { Name = itemId, Category = "other", Weight = 1, BaseValueCp = 10 },
        };
    }

    public static TradeItemProfile ResolveItemProfile(JsonObject entry, TradeItemLookup? lookup = null)
    {
        var techniqueId = TechniqueIdOfManual(entry);
        if (techniqueId is not null)
        {
            var info = lookup?.Manual?.Invoke(techniqueId);
            var name = info is not null && !string.IsNullOrEmpty(info.Name) ? info.Name! : techniqueId;
            return new TradeItemProfile
            {
                Name = name,
                NameKey = info is not null && !string.IsNullOrEmpty(info.NameKey) ? info.NameKey : null,
                Category = "manual",
                Weight = 1,
                BaseValueCp = ManualValueCp(info?.MinRealmOrder ?? 0, info?.LearnCostLabour ?? 0),
                TechniqueId = techniqueId,
            };
        }
        var injected = lookup?.Profile?.Invoke(entry);
        if (injected is not null) return CloneProfile(injected);
        var item = ItemOf(entry);
        var catalogId = Str(item?["id"]) ?? "";
        if (CatalogProfiles.TryGetValue(catalogId, out var catalog)) return CloneProfile(catalog);
        return DefaultProfile(entry);
    }

    static bool MatchesRule(JsonObject entry, JsonObject rule, TradeItemLookup? lookup)
    {
        var profile = ResolveItemProfile(entry, lookup);
        if (rule.ContainsKey("category") && profile.Category != Str(rule["category"])) return false;
        var item = ItemOf(entry);
        if (rule.ContainsKey("itemKind") && Str(item?["kind"]) != Str(rule["itemKind"])) return false;
        if (rule.ContainsKey("itemIdPrefix"))
        {
            var prefix = Str(rule["itemIdPrefix"]) ?? "";
            if (!(Str(item?["id"]) ?? "").StartsWith(prefix, StringComparison.Ordinal)) return false;
        }
        return rule.ContainsKey("category") || rule.ContainsKey("itemKind") || rule.ContainsKey("itemIdPrefix");
    }

    public static JsonObject? MatchTradeRule(JsonObject entry, JsonObject npc, TradeItemLookup? lookup = null)
    {
        if (npc["trade"] is not JsonObject trade) return null;
        if (trade["accepts"] is not JsonArray accepts) return null;
        foreach (var node in accepts)
            if (node is JsonObject rule && MatchesRule(entry, rule, lookup)) return (JsonObject)JsonNode.Parse(rule.ToJsonString())!;
        return null;
    }

    public static double StockUnitsForRule(JsonArray inventory, JsonObject rule, TradeItemLookup? lookup = null)
    {
        double units = 0;
        foreach (var node in inventory)
            if (node is JsonObject entry && MatchesRule(entry, rule, lookup))
                units += EntryQuantity(entry);
        return units;
    }

    static double Clamp01(double value) => value < 0 ? 0 : value > 1 ? 1 : value;

    static double BuyerDemandFactor(double stock, JsonObject rule)
    {
        var maxStock = Math.Max(1, Math.Floor(Num(rule["maxStock"]) ?? 0));
        if (stock >= maxStock) return 0;
        var remaining = (maxStock - stock) / maxStock;
        return 0.25 + Clamp01(remaining);
    }

    static double SellerScarcityFactor(double stock, JsonObject? rule)
    {
        if (rule is null) return 1;
        var target = Math.Max(1, Math.Floor(Num(rule["targetStock"]) ?? 0));
        return 1 + 0.35 * Clamp01((target - stock) / target);
    }

    static double JsRound(double value) => Math.Floor(value + 0.5);

    public static string? QuoteRefusalReason(JsonObject entry, JsonObject npc, double quantity, TradeItemLookup? lookup = null)
    {
        if (npc["trade"] is not JsonObject trade) return "counterparty_does_not_trade";
        var profile = ResolveItemProfile(entry, lookup);
        if (!double.IsFinite(profile.BaseValueCp) || profile.BaseValueCp <= 0) return "item_worthless";
        var rule = MatchTradeRule(entry, npc, lookup);
        if (rule is null) return "item_not_accepted_by_counterparty";
        if (!((Num(rule["interest"]) ?? 0) > 0)) return "item_not_accepted_by_counterparty";
        var stock = npc["inventory"] is JsonArray inv ? StockUnitsForRule(inv, rule, lookup) : 0;
        if (stock + quantity > (Num(rule["maxStock"]) ?? double.NaN)) return "counterparty_not_buying_more";
        return null;
    }

    static TradeUnitQuote EmptyReason(string? reason) =>
        new() { Accepted = false, Reason = reason };

    public static TradeUnitQuote QuoteBuyFromPlayer(
        JsonObject entry, double quantity, JsonObject npc, TradeItemLookup? lookup = null)
    {
        var empty = EmptyReason(null);
        if (!(double.IsFinite(quantity) && Math.Floor(quantity) == quantity) || quantity < 1)
            return EmptyReason("invalid_quantity");
        if (npc["trade"] is not JsonObject trade) return EmptyReason("counterparty_does_not_trade");
        var profile = ResolveItemProfile(entry, lookup);
        if (!(profile.BaseValueCp > 0)) return EmptyReason("item_worthless");
        var rule = MatchTradeRule(entry, npc, lookup);
        if (rule is null || !((Num(rule["interest"]) ?? 0) > 0)) return EmptyReason("item_not_accepted_by_counterparty");
        var inventory = npc["inventory"] as JsonArray ?? new JsonArray();
        double stock = StockUnitsForRule(inventory, rule, lookup);
        if (stock + quantity > (Num(rule["maxStock"]) ?? double.NaN)) return EmptyReason("counterparty_not_buying_more");
        double total = 0, unitBid = 0;
        for (var unit = 0; unit < quantity; unit++)
        {
            var factor = BuyerDemandFactor(stock, rule);
            var bid = JsRound(profile.BaseValueCp * (Num(rule["interest"]) ?? 0) * (Num(trade["buyMargin"]) ?? 0) * factor);
            if (bid < 1) return EmptyReason("item_worthless");
            if (unit == 0) unitBid = bid;
            total += bid;
            stock += 1;
        }
        return new TradeUnitQuote { Accepted = true, UnitBidCp = unitBid, TotalBidCp = total, UnitAskCp = 0, TotalAskCp = 0 };
    }

    public static TradeUnitQuote QuoteNpcSale(
        JsonObject entry, double quantity, JsonObject npc, TradeItemLookup? lookup = null)
    {
        if (!(double.IsFinite(quantity) && Math.Floor(quantity) == quantity) || quantity < 1)
            return EmptyReason("invalid_quantity");
        if (npc["trade"] is not JsonObject trade) return EmptyReason("counterparty_does_not_trade");
        var owned = EntryQuantity(entry);
        if (quantity > owned) return EmptyReason("counterparty_item_not_found");
        var profile = ResolveItemProfile(entry, lookup);
        if (!(profile.BaseValueCp > 0)) return EmptyReason("item_worthless");
        var rule = MatchTradeRule(entry, npc, lookup);
        var fallback = rule ?? new JsonObject
        {
            ["category"] = profile.Category, ["interest"] = 1, ["targetStock"] = owned, ["maxStock"] = owned,
        };
        var inventory = npc["inventory"] as JsonArray ?? new JsonArray();
        double stock = StockUnitsForRule(inventory, fallback, lookup);
        double total = 0, unitAsk = 0;
        for (var unit = 0; unit < quantity; unit++)
        {
            var ask = Math.Max(1, JsRound(profile.BaseValueCp * (Num(trade["sellMarkup"]) ?? 0) * SellerScarcityFactor(stock, rule)));
            if (unit == 0) unitAsk = ask;
            total += ask;
            stock = Math.Max(0, stock - 1);
        }
        return new TradeUnitQuote { Accepted = true, UnitBidCp = 0, TotalBidCp = 0, UnitAskCp = unitAsk, TotalAskCp = total };
    }

    public static TradeQuoteView QuoteViewForEntry(JsonObject entry, JsonObject npc, TradeItemLookup? lookup = null)
    {
        var single = QuoteBuyFromPlayer(entry, 1, npc, lookup);
        var reason = single.Accepted ? null : (single.Reason ?? QuoteRefusalReason(entry, npc, 1, lookup) ?? "item_not_accepted_by_counterparty");
        return new TradeQuoteView
        {
            EntryId = Str(entry["id"]) ?? "",
            Accepted = single.Accepted,
            UnitBidCp = single.UnitBidCp,
            TotalBidCp = single.TotalBidCp,
            Reason = reason,
        };
    }

    public static List<string> AcceptedCategories(JsonObject npc)
    {
        if (npc["trade"] is not JsonObject trade || trade["accepts"] is not JsonArray rules) return new List<string>();
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in rules)
            if (node is JsonObject rule && rule.ContainsKey("category") && Str(rule["category"]) is string category && category.Length > 0)
                set.Add(category);
        return set.OrderBy(x => x, StringComparer.Ordinal).ToList();
    }
}
