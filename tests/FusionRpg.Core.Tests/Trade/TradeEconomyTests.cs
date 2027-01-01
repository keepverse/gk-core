using System.Text.Json.Nodes;
using FusionRpg.Core.Trade;
using Xunit;

namespace FusionRpg.Core.Tests.Trade;

public class TradeEconomyTests
{
    static JsonObject J(string s) => (JsonObject)JsonNode.Parse(s)!;
    static JsonArray A(string s) => (JsonArray)JsonNode.Parse(s)!;
    static void Same(string expected, JsonNode actual) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"{expected} != {actual.ToJsonString()}");

    static JsonObject Entry(string id, string kind, string itemId, double? quantity = null, bool includeQty = false)
    {
        var item = new JsonObject { ["kind"] = kind, ["id"] = itemId, ["version"] = "1" };
        var entry = new JsonObject { ["id"] = id, ["item"] = item };
        if (quantity.HasValue) entry["quantity"] = quantity.Value;
        else if (includeQty) entry["quantity"] = null;
        return entry;
    }

    static JsonObject ImgEntry(string id, string kind, string itemId, double? quantity = null) => Entry(id, kind, itemId, quantity);

    static JsonObject Npc() => J("""
    {
      "id":"npc:bach","campaignId":"c1","name":"Bach","role":"Apothecary","description":"d",
      "coins":{"cp":100,"sp":0,"gp":0,"pp":0},
      "inventory":[
        {"id":"s1","item":{"kind":"consumable","id":"consumables.healing-potion-minor","version":"1"},"quantity":2},
        {"id":"s2","item":{"kind":"potion","id":"consumables.healing-potion-minor","version":"1"},"quantity":3},
        {"id":"s3","item":{"kind":"manual","id":"manual:abc","version":"1"},"quantity":1},
        {"id":"s4","item":{"kind":"weapon","id":"sword","version":"1"},"quantity":2}
      ],
      "baseSlots":8,"baseWeight":10,
      "trade":{
        "accepts":[
          {"category":"consumable","interest":1.1,"targetStock":4,"maxStock":5},
          {"itemKind":"potion","interest":0.8,"targetStock":2,"maxStock":3},
          {"itemIdPrefix":"manual:","interest":1,"targetStock":2,"maxStock":4}
        ],
        "buyMargin":0.6,"sellMarkup":1.25
      }
    }
    """);

    static JsonArray Rules() => A("""
    [
      {"category":"consumable","interest":1.1,"targetStock":4,"maxStock":5},
      {"itemKind":"potion","interest":0.8,"targetStock":2,"maxStock":3},
      {"itemIdPrefix":"manual:","interest":1,"targetStock":2,"maxStock":4}
    ]
    """);

    static TradeItemLookup Lookup() => new()
    {
        Manual = id => id == "abc" ? new TradeManualInfo("Manual ABC", "k.abc", 2.9, 3.2) : null,
        Profile = e => e["item"]?["id"]?.GetValue<string>() == "custom"
            ? new TradeItemProfile { Name = "Custom", Category = "equipment", Weight = 3, BaseValueCp = 333, Slot = "hand" }
            : null,
    };

    static JsonNode ProfileJson(TradeItemProfile p)
    {
        var o = new JsonObject { ["name"] = p.Name };
        if (p.NameKey is not null) o["nameKey"] = p.NameKey;
        o["category"] = p.Category;
        o["weight"] = p.Weight;
        o["baseValueCp"] = p.BaseValueCp;
        if (p.Storage is not null)
        {
            var s = new JsonObject();
            if (p.Storage.Slots.HasValue) s["slots"] = double.IsPositiveInfinity(p.Storage.Slots.Value) ? "infinite" : p.Storage.Slots.Value;
            if (p.Storage.Weight.HasValue) s["weight"] = double.IsPositiveInfinity(p.Storage.Weight.Value) ? "infinite" : p.Storage.Weight.Value;
            o["storage"] = s;
        }
        if (p.Slot is not null) o["slot"] = p.Slot;
        if (p.TechniqueId is not null) o["techniqueId"] = p.TechniqueId;
        return o;
    }

    static JsonObject QuoteJson(TradeUnitQuote q)
    {
        var o = new JsonObject
        {
            ["accepted"] = q.Accepted, ["unitBidCp"] = q.UnitBidCp, ["totalBidCp"] = q.TotalBidCp,
            ["unitAskCp"] = q.UnitAskCp, ["totalAskCp"] = q.TotalAskCp,
        };
        if (q.Reason is not null) o["reason"] = q.Reason;
        return o;
    }

    [Fact]
    public void CatalogManualAndLookupProfilesMatchSnapshot()
    {
        var qty = new JsonArray();
        foreach (var q in new double?[] { null, 0, 1.9, -2, 3 })
            qty.Add(TradeEconomyCore.EntryQuantity(q.HasValue ? new JsonObject { ["item"] = new JsonObject(), ["quantity"] = q.Value } : new JsonObject { ["item"] = new JsonObject() }));
        qty.Add(TradeEconomyCore.EntryQuantity(J("""{"item":{},"quantity":"4"}""")));
        qty.Add(TradeEconomyCore.EntryQuantity(J("""{"item":{},"quantity":null}""")));
        Same("[1,1,1,1,3,1,1]", qty);

        var manual = new JsonArray();
        foreach (var (r, c) in new (double, double)[] { (0, 0), (2.9, 3.2), (-1, -2), (double.NaN, double.PositiveInfinity), (1, 0.1), (1, 0.5) })
            manual.Add(TradeEconomyCore.ManualValueCp(r, c));
        Same("[100,340,100,100,210,210]", manual);

        var tech = new JsonArray();
        foreach (var e in new[] { Entry("a", "technique-manual", "manual:abc"), Entry("b", "technique-manual", "manual:"), Entry("c", "technique-manual", "other:x"), Entry("d", "consumable", "manual:abc") })
            tech.Add(TradeEconomyCore.TechniqueIdOfManual(e) is string t ? JsonValue.Create(t) : null);
        Same("[\"abc\",null,null,null]", tech);

        var lookup = Lookup();
        var profiles = new JsonArray();
        profiles.Add(ProfileJson(TradeEconomyCore.ResolveItemProfile(Entry("p", "consumable", "consumables.healing-potion-minor"), lookup)));
        profiles.Add(ProfileJson(TradeEconomyCore.ResolveItemProfile(Entry("p", "weapon", "sword"), lookup)));
        profiles.Add(ProfileJson(TradeEconomyCore.ResolveItemProfile(Entry("p", "w", "storage-ring:jade"), lookup)));
        profiles.Add(ProfileJson(TradeEconomyCore.ResolveItemProfile(Entry("p", "technique-manual", "manual:abc", 2), lookup)));
        profiles.Add(ProfileJson(TradeEconomyCore.ResolveItemProfile(Entry("p", "technique-manual", "manual:unknown"), lookup)));
        profiles.Add(ProfileJson(TradeEconomyCore.ResolveItemProfile(Entry("p", "weapon", "custom"), lookup)));
        profiles.Add(ProfileJson(TradeEconomyCore.ResolveItemProfile(Entry("p", "armor", "x"), new TradeItemLookup())));
        profiles.Add(ProfileJson(TradeEconomyCore.ResolveItemProfile(Entry("p", "vcmi-artifact", "x"), new TradeItemLookup())));
        profiles.Add(ProfileJson(TradeEconomyCore.ResolveItemProfile(Entry("p", "weird", "x"), new TradeItemLookup())));
        Same("""
        [
          {"name":"Hồi thương đan","nameKey":"cultivation.item.healing-potion-minor","category":"consumable","weight":0.5,"baseValueCp":50},
          {"name":"sword","category":"equipment","weight":2,"baseValueCp":200,"slot":"weapon"},
          {"name":"Trữ Vật Giới Chỉ · Thanh Ngọc","nameKey":"inventory.item.storage_ring_jade","category":"equipment","weight":0.2,"baseValueCp":12000,"storage":{"slots":150,"weight":75},"slot":"ring"},
          {"name":"Manual ABC","nameKey":"k.abc","category":"manual","weight":1,"baseValueCp":340,"techniqueId":"abc"},
          {"name":"unknown","category":"manual","weight":1,"baseValueCp":100,"techniqueId":"unknown"},
          {"name":"Custom","category":"equipment","weight":3,"baseValueCp":333,"slot":"hand"},
          {"name":"x","category":"equipment","weight":2,"baseValueCp":200,"slot":"armor"},
          {"name":"x","category":"artifact","weight":1,"baseValueCp":100},
          {"name":"x","category":"other","weight":1,"baseValueCp":10}
        ]
        """, profiles);
    }

    [Fact]
    public void StockRuleMatchingAndRefusalsMatchSnapshot()
    {
        var npc = Npc();
        var lookup = Lookup();
        var buy = Entry("buy", "consumable", "consumables.healing-potion-minor", 2);
        var matches = new JsonArray();
        matches.Add(TradeEconomyCore.MatchTradeRule(buy, npc, lookup));
        matches.Add(TradeEconomyCore.MatchTradeRule(Entry("m", "manual", "manual:abc"), npc, lookup));
        matches.Add(TradeEconomyCore.MatchTradeRule(Entry("w", "weapon", "sword"), npc, lookup));
        var noTrade = Npc(); noTrade["trade"] = null;
        matches.Add(TradeEconomyCore.MatchTradeRule(buy, noTrade, lookup));
        matches.Add(TradeEconomyCore.MatchTradeRule(Entry("x", "weapon", "manual:abc"), J("""{"inventory":[],"trade":{"accepts":[{"itemIdPrefix":"manual:","interest":1,"targetStock":1,"maxStock":2}]}}"""), lookup));
        matches.Add(TradeEconomyCore.MatchTradeRule(Entry("x", "consumable", "x"), J("""{"inventory":[],"trade":{"accepts":[{"interest":1,"targetStock":1,"maxStock":2},{"category":"consumable","interest":2,"targetStock":1,"maxStock":2}]}}"""), lookup));
        Same("""
        [
          {"category":"consumable","interest":1.1,"targetStock":4,"maxStock":5},
          {"itemIdPrefix":"manual:","interest":1,"targetStock":2,"maxStock":4},
          null,null,
          {"itemIdPrefix":"manual:","interest":1,"targetStock":1,"maxStock":2},
          {"category":"consumable","interest":2,"targetStock":1,"maxStock":2}
        ]
        """, matches);

        var stock = new JsonArray();
        var rules = Rules();
        foreach (var n in rules) stock.Add(TradeEconomyCore.StockUnitsForRule((JsonArray)npc["inventory"]!, (JsonObject)n!, lookup));
        Same("[5,3,1]", stock);

        var refusals = new JsonArray();
        void Ref(JsonObject e, double q, JsonObject n) => refusals.Add(TradeEconomyCore.QuoteRefusalReason(e, n, q, lookup));
        Ref(buy, 1, npc); Ref(buy, 4, npc); Ref(buy, 3, npc);
        Ref(Entry("z", "other", "junk:empty-vial"), 1, npc);
        Ref(Entry("w", "weapon", "sword"), 1, npc);
        var noTrade2 = Npc(); noTrade2["trade"] = null; Ref(buy, 1, noTrade2);
        var zeroInterest = Npc(); zeroInterest["trade"]!["accepts"]![0]!["interest"] = 0; Ref(buy, 1, zeroInterest);
        Same("""["counterparty_not_buying_more","counterparty_not_buying_more","counterparty_not_buying_more","item_worthless","item_not_accepted_by_counterparty","counterparty_does_not_trade","item_not_accepted_by_counterparty"]""", refusals);
    }

    [Fact]
    public void BuyAndSellQuotesMatchSnapshot()
    {
        var lookup = Lookup();
        var buyEntry = Entry("buy", "consumable", "consumables.healing-potion-minor", 2);
        JsonObject QuoteBuy(JsonObject e, double q, JsonObject? n = null) => QuoteJson(TradeEconomyCore.QuoteBuyFromPlayer(e, q, n ?? Npc(), lookup));

        var buys = new JsonArray();
        foreach (var q in new[] { 1.0, 2, 3, 0, 1.5 }) buys.Add(QuoteBuy(buyEntry, q));
        buys.Add(QuoteBuy(Entry("m", "manual", "manual:abc"), 2));
        buys.Add(QuoteBuy(Entry("m", "manual", "manual:abc"), 3));
        buys.Add(QuoteBuy(Entry("z", "other", "junk:empty-vial"), 1));
        var noTrade = Npc(); noTrade["trade"] = null; buys.Add(QuoteBuy(buyEntry, 1, noTrade));
        var tinyMargin = Npc(); tinyMargin["trade"]!["buyMargin"] = 0.01; buys.Add(QuoteBuy(buyEntry, 2, tinyMargin));
        var emptyInv = J("""{"inventory":[],"trade":{"accepts":[{"category":"consumable","interest":1.1,"targetStock":4,"maxStock":5}],"buyMargin":1,"sellMarkup":1.25}}""");
        buys.Add(QuoteBuy(Entry("l", "consumable", "consumables.bottled-catharsis-minor", 2), 2, emptyInv));
        buys.Add(QuoteBuy(Entry("l", "consumable", "consumables.bottled-catharsis-minor", 2), 5, emptyInv));
        Same("""
        [
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"counterparty_not_buying_more"},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"counterparty_not_buying_more"},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"counterparty_not_buying_more"},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"invalid_quantity"},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"invalid_quantity"},
          {"accepted":true,"unitBidCp":6,"totalBidCp":11,"unitAskCp":0,"totalAskCp":0},
          {"accepted":true,"unitBidCp":6,"totalBidCp":14,"unitAskCp":0,"totalAskCp":0},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"item_worthless"},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"counterparty_does_not_trade"},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"counterparty_not_buying_more"},
          {"accepted":true,"unitBidCp":83,"totalBidCp":152,"unitAskCp":0,"totalAskCp":0},
          {"accepted":true,"unitBidCp":83,"totalBidCp":281,"unitAskCp":0,"totalAskCp":0}
        ]
        """, buys);

        JsonObject QuoteSell(JsonObject e, double q, JsonObject? n = null) => QuoteJson(TradeEconomyCore.QuoteNpcSale(e, q, n ?? Npc(), lookup));
        var sells = new JsonArray();
        var inv = (JsonArray)Npc()["inventory"]!;
        sells.Add(QuoteSell((JsonObject)inv[0]!, 1));
        sells.Add(QuoteSell((JsonObject)inv[0]!, 2));
        sells.Add(QuoteSell((JsonObject)inv[0]!, 3));
        sells.Add(QuoteSell((JsonObject)inv[0]!, 0));
        sells.Add(QuoteSell((JsonObject)inv[0]!, 1.2));
        sells.Add(QuoteSell((JsonObject)inv[1]!, 1));
        var noAccepts = Npc(); noAccepts["trade"]!["accepts"] = new JsonArray(); sells.Add(QuoteSell((JsonObject)inv[2]!, 1, noAccepts));
        sells.Add(QuoteSell((JsonObject)inv[3]!, 1));
        sells.Add(QuoteSell(Entry("s4", "weapon", "sword", 1), 1));
        var noTradeSell = Npc(); noTradeSell["trade"] = null; sells.Add(QuoteSell((JsonObject)inv[0]!, 1, noTradeSell));
        Same("""
        [
          {"accepted":true,"unitBidCp":0,"totalBidCp":0,"unitAskCp":63,"totalAskCp":63},
          {"accepted":true,"unitBidCp":0,"totalBidCp":0,"unitAskCp":63,"totalAskCp":126},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"counterparty_item_not_found"},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"invalid_quantity"},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"invalid_quantity"},
          {"accepted":true,"unitBidCp":0,"totalBidCp":0,"unitAskCp":63,"totalAskCp":63},
          {"accepted":true,"unitBidCp":0,"totalBidCp":0,"unitAskCp":13,"totalAskCp":13},
          {"accepted":true,"unitBidCp":0,"totalBidCp":0,"unitAskCp":250,"totalAskCp":250},
          {"accepted":true,"unitBidCp":0,"totalBidCp":0,"unitAskCp":250,"totalAskCp":250},
          {"accepted":false,"unitBidCp":0,"totalBidCp":0,"unitAskCp":0,"totalAskCp":0,"reason":"counterparty_does_not_trade"}
        ]
        """, sells);
    }

    [Fact]
    public void QuoteViewAndAcceptedCategoriesMatchSnapshot()
    {
        var npc = Npc(); var lookup = Lookup();
        var buyEntry = Entry("buy", "consumable", "consumables.healing-potion-minor", 2);
        JsonObject ViewJson(TradeQuoteView v)
        {
            var o = new JsonObject { ["entryId"] = v.EntryId, ["accepted"] = v.Accepted, ["unitBidCp"] = v.UnitBidCp, ["totalBidCp"] = v.TotalBidCp };
            if (v.Reason is not null) o["reason"] = v.Reason;
            return o;
        }
        var views = new JsonArray
        {
            ViewJson(TradeEconomyCore.QuoteViewForEntry(buyEntry, npc, lookup)),
            ViewJson(TradeEconomyCore.QuoteViewForEntry(Entry("z", "other", "junk:empty-vial"), npc, lookup)),
            ViewJson(TradeEconomyCore.QuoteViewForEntry(Entry("w", "weapon", "sword"), npc, lookup)),
        };
        var noTrade = Npc(); noTrade["trade"] = null;
        views.Add(ViewJson(TradeEconomyCore.QuoteViewForEntry(buyEntry, noTrade, lookup)));
        Same("""
        [
          {"entryId":"buy","accepted":false,"unitBidCp":0,"totalBidCp":0,"reason":"counterparty_not_buying_more"},
          {"entryId":"z","accepted":false,"unitBidCp":0,"totalBidCp":0,"reason":"item_worthless"},
          {"entryId":"w","accepted":false,"unitBidCp":0,"totalBidCp":0,"reason":"item_not_accepted_by_counterparty"},
          {"entryId":"buy","accepted":false,"unitBidCp":0,"totalBidCp":0,"reason":"counterparty_does_not_trade"}
        ]
        """, views);

        var categories = new JsonArray();
        categories.Add(new JsonArray(TradeEconomyCore.AcceptedCategories(npc).Select(x => (JsonNode?)x).ToArray()));
        var noTradeCat = Npc(); noTradeCat["trade"] = null;
        categories.Add(new JsonArray(TradeEconomyCore.AcceptedCategories(noTradeCat).Select(x => (JsonNode?)x).ToArray()));
        var dup = Npc();
        dup["trade"]!["accepts"] = A("""[{"interest":1,"targetStock":1,"maxStock":2},{"category":"artifact","interest":1,"targetStock":1,"maxStock":2},{"category":"manual","interest":1,"targetStock":1,"maxStock":2},{"category":"artifact","interest":1,"targetStock":1,"maxStock":2}]""");
        categories.Add(new JsonArray(TradeEconomyCore.AcceptedCategories(dup).Select(x => (JsonNode?)x).ToArray()));
        Same("""[["consumable"],[],["artifact","manual"]]""", categories);

        // Accepted single-unit quote omits refusal reason.
        var okNpc = J("""{"inventory":[],"trade":{"accepts":[{"category":"consumable","interest":1,"targetStock":2,"maxStock":4}],"buyMargin":1,"sellMarkup":1}}""");
        var accepted = TradeEconomyCore.QuoteViewForEntry(Entry("l", "consumable", "consumables.bottled-catharsis-minor", 1), okNpc, lookup);
        Assert.True(accepted.Accepted);
        Assert.Equal(75, accepted.UnitBidCp);
        Assert.Null(accepted.Reason);
    }
}
