using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Trade;

/// <summary>
/// Pure NPC trade transaction planner from snapshot
/// <c>rpg-engine/src/trade/trade-service.ts</c> sell/buy/barter decision logic
/// (W10 T10.5f): revision/campaign guards, quantity/request normalization,
/// quote refusals, purse settlement, transfers, demand/capacity checks and
/// outcome views. Persistence/receipt commit stays the host adapter layer.
/// <para>
/// The refusal message strings are preserved snapshot parity fixtures (golden
/// Node-25 vectors); deterministic logic keys off the stable English refusal
/// codes. Hosts/GUI must localize from the code (locale keys) and must not
/// render these parity strings directly. The transient <see cref="TradeInventoryCore"/>
/// arithmetic is a pure adapter for the snapshot trade contract, not a second
/// persistent inventory/coin store; canonical persistence remains the bag/coin/
/// attribute owners (W11 host integration wires the real host adapter).
/// </para>
/// </summary>
public static class TradeTransactionCore
{
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string Str0(JsonNode? node) => Str(node) ?? "";
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static string JsNum(double value) => JsJson.Stringify(JsonValue.Create(value));

    static readonly Dictionary<string, string> ReasonText = new(StringComparer.Ordinal)
    {
        ["counterparty_does_not_trade"] = "Người này không mua bán.",
        ["item_worthless"] = "Món đồ này không có giá trị để mua bán.",
        ["item_not_accepted_by_counterparty"] = "Người này không thu mua loại đồ này.",
        ["counterparty_not_buying_more"] = "Người mua đã tích đủ loại hàng này, không nhận thêm.",
        ["counterparty_item_not_found"] = "Người bán không còn món đó.",
        ["invalid_quantity"] = "Số lượng không hợp lệ.",
    };

    static JsonObject Refuse(string code, string message, JsonObject? details = null)
    {
        var refusal = new JsonObject { ["code"] = code, ["message"] = message };
        if (details is not null) refusal["details"] = details;
        return new JsonObject { ["ok"] = false, ["status"] = "refused", ["refusal"] = refusal, ["receipt"] = null };
    }

    static JsonObject QuoteRefuse(string? reason, JsonObject npc)
    {
        var code = reason ?? "item_not_wanted";
        var message = ReasonText.TryGetValue(code, out var text) ? text : "Không thể giao dịch món này.";
        return Refuse(code, message, new JsonObject { ["npcId"] = Clone(npc["id"]), ["reason"] = code });
    }

    static JsonObject? ToPlayerCapacityRefusal(JsonObject validation)
    {
        if (validation["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var passed) && passed) return null;
        var refusal = validation["refusal"] as JsonObject ?? new JsonObject();
        return Refuse(Str0(refusal["code"]), Str0(refusal["message"]), Clone(refusal["details"]) as JsonObject);
    }

    static JsonObject? ToCounterpartyCapacityRefusal(JsonObject validation)
    {
        if (validation["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var passed) && passed) return null;
        var refusal = validation["refusal"] as JsonObject ?? new JsonObject();
        var original = Str0(refusal["code"]);
        var code = original == "inventory_slots_full" ? "counterparty_slots_full" : "counterparty_weight_full";
        return Refuse(code, $"Người giao dịch không chứa nổi: {Str0(refusal["message"])}", Clone(refusal["details"]) as JsonObject);
    }

    static JsonObject? BuyerDemandLimitRefusal(JsonArray entries, JsonObject npc)
    {
        if (npc["trade"] is not JsonObject trade) return null;
        if (trade["accepts"] is not JsonArray rules) return null;
        foreach (var node in rules)
        {
            if (node is not JsonObject rule) continue;
            var units = TradeEconomyCore.StockUnitsForRule(entries, rule, null);
            var maxStock = Num(rule["maxStock"]);
            if (maxStock is not null && units > maxStock.Value)
            {
                var details = new JsonObject
                {
                    ["npcId"] = Clone(npc["id"]), ["maxStock"] = Clone(rule["maxStock"]), ["stock"] = units,
                };
                return Refuse("counterparty_not_buying_more", ReasonText["counterparty_not_buying_more"], details);
            }
        }
        return null;
    }

    static List<(string EntryId, double Quantity)>? NormalizeRequestList(
        JsonObject input, string field, string label, out JsonObject? refusal)
    {
        refusal = null;
        if (!input.ContainsKey(field)) return new List<(string, double)>();
        if (input[field] is not JsonArray raw)
        {
            refusal = Refuse("invalid_request", $"{label} must be an array");
            return null;
        }
        var order = new List<string>();
        var byId = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var node in raw)
        {
            if (node is not JsonObject item || Str(item["entryId"]) is not string entryId || entryId.Length == 0)
            {
                refusal = Refuse("invalid_request", $"{label} entries require entryId");
                return null;
            }
            double qty;
            if (!item.ContainsKey("quantity")) qty = 1;
            else
            {
                var parsed = Num(item["quantity"]);
                if (parsed is null || !double.IsFinite(parsed.Value) || Math.Floor(parsed.Value) != parsed.Value || parsed.Value < 1)
                {
                    refusal = Refuse("invalid_request", $"{label} quantity must be a positive integer");
                    return null;
                }
                qty = parsed.Value;
            }
            if (!byId.ContainsKey(entryId)) order.Add(entryId);
            byId[entryId] = (byId.TryGetValue(entryId, out var existing) ? existing : 0) + qty;
        }
        return order.Select(id => (id, byId[id])).ToList();
    }

    static JsonObject? BaseCharacter(JsonObject? record, JsonObject input, out JsonObject state)
    {
        state = new JsonObject();
        if (record is null) return Refuse("character_not_found", "Character not found");
        var recordRevision = Num(record["revision"]);
        var expectedRevision = input.ContainsKey("expectedRevision") ? Num(input["expectedRevision"]) : null;
        var mismatch = expectedRevision is null || recordRevision is null || expectedRevision.Value != recordRevision.Value;
        if (mismatch)
        {
            var expectedText = expectedRevision is null && !input.ContainsKey("expectedRevision") ? "undefined" : JsNum(expectedRevision ?? double.NaN);
            return Refuse("revision_mismatch", $"expected revision {expectedText}, current {recordRevision?.ToString() ?? "undefined"}");
        }
        if (record["state"] is not JsonObject stateObj) return Refuse("character_not_found", "Character not found");
        state = stateObj;
        return null;
    }

    static JsonObject? NpcContext(JsonObject? record, JsonObject input, out JsonObject npc)
    {
        npc = new JsonObject();
        var npcId = input["npcId"];
        if (record is null) return Refuse("counterparty_not_found", $"NPC \"{Str0(npcId)}\" not found");
        if (record["data"] is not JsonObject data) return Refuse("counterparty_not_found", $"NPC \"{Str0(npcId)}\" not found");
        if (Str(data["campaignId"]) != Str(input["campaignId"]))
            return Refuse("counterparty_not_found", $"NPC \"{Str0(npcId)}\" does not belong to this campaign");
        if (data["trade"] is not JsonObject)
            return QuoteRefuse("counterparty_does_not_trade", data);
        npc = data;
        return null;
    }

    static JsonObject CoinValuesOf(JsonObject state, JsonObject? coinFields)
    {
        if (coinFields is null) return TradeInventoryCore.NormalizeCoins(null);
        var values = state["values"] as JsonObject ?? new JsonObject();
        var raw = new JsonObject();
        foreach (var key in new[] { "cp", "sp", "gp", "pp" })
        {
            var field = Str(coinFields[key]);
            raw[key] = field is not null && values.ContainsKey(field) ? Clone(values[field]) : null;
        }
        return TradeInventoryCore.NormalizeCoins(raw);
    }

    static JsonObject WithCoins(JsonObject state, JsonObject coins, JsonObject? coinFields)
    {
        var next = CloneObj(state);
        if (coinFields is null) return next;
        var values = next["values"] is JsonObject existing ? existing : new JsonObject();
        foreach (var key in new[] { "cp", "sp", "gp", "pp" })
        {
            var field = Str(coinFields[key]);
            if (field is not null) values[field] = Clone(coins[key]);
        }
        next["values"] = values;
        return next;
    }

    static JsonObject BuildOutcome(string kind, string npcId, JsonArray offer, JsonArray request, double settlement,
        JsonObject playerState, JsonObject nextNpc, JsonObject npc, JsonObject? coinFields)
    {
        var playerInventory = playerState["inventory"] as JsonArray ?? new JsonArray();
        var npcInventory = nextNpc["inventory"] as JsonArray ?? new JsonArray();
        return new JsonObject
        {
            ["kind"] = kind,
            ["npcId"] = npcId,
            ["offer"] = offer,
            ["request"] = request,
            ["settlementCp"] = settlement,
            ["playerCoins"] = TradeInventoryCore.CoinView(CoinValuesOf(playerState, coinFields)),
            ["counterpartyCoins"] = TradeInventoryCore.CoinView(nextNpc["coins"]),
            ["playerCapacity"] = TradeInventoryCore.ComputeInventoryCapacity(playerInventory),
            ["counterpartyCapacity"] = TradeInventoryCore.ComputeInventoryCapacity(
                npcInventory,
                npc.ContainsKey("baseSlots") ? Num(npc["baseSlots"]) : null,
                npc.ContainsKey("baseWeight") ? Num(npc["baseWeight"]) : null),
        };
    }

    static JsonObject Success(JsonObject nextPlayer, JsonObject nextNpc, JsonObject outcome) =>
        new() { ["ok"] = true, ["nextCharacter"] = nextPlayer, ["nextNpc"] = nextNpc, ["outcome"] = outcome };

    static bool TryQuantity(JsonObject input, out double quantity, out JsonObject? refusal)
    {
        refusal = null;
        quantity = 1;
        if (!input.ContainsKey("quantity")) return true;
        var parsed = Num(input["quantity"]);
        if (parsed is null || !double.IsFinite(parsed.Value) || Math.Floor(parsed.Value) != parsed.Value || parsed.Value < 1)
        {
            refusal = Refuse("invalid_request", "quantity must be a positive integer");
            return false;
        }
        quantity = parsed.Value;
        return true;
    }

    public static JsonObject Sell(JsonObject? characterRecord, JsonObject? npcRecord, JsonObject input,
        JsonObject? coinFields = null, TradeItemLookup? lookup = null)
    {
        var baseRefusal = BaseCharacter(characterRecord, input, out var player);
        if (baseRefusal is not null) return baseRefusal;
        var npcRefusal = NpcContext(npcRecord, input, out var npc);
        if (npcRefusal is not null) return npcRefusal;
        if (!TryQuantity(input, out var quantity, out var qtyRefusal)) return qtyRefusal!;
        var entryId = Str0(input["entryId"]);
        var playerInventory = player["inventory"] as JsonArray ?? new JsonArray();
        var npcInventory = npc["inventory"] as JsonArray ?? new JsonArray();
        var removed = TradeInventoryCore.RemoveEntryQuantity(playerInventory, entryId, quantity);
        if (removed is null)
            return Refuse("item_not_found", $"Inventory entry \"{entryId}\" not found or quantity is too high");
        var sold = (JsonObject)removed["removed"]!;
        var quote = TradeEconomyCore.QuoteBuyFromPlayer(sold, quantity, npc, lookup);
        if (!quote.Accepted) return QuoteRefuse(quote.Reason, npc);
        var npcCoins = TradeInventoryCore.NormalizeCoins(npc["coins"]);
        var availableCp = TradeInventoryCore.CoinsToCp(npcCoins);
        if (availableCp < quote.TotalBidCp)
        {
            return Refuse("counterparty_insufficient_funds",
                $"Người mua cần trả {JsNum(quote.TotalBidCp)}cp nhưng chỉ có {JsNum(availableCp)}cp",
                new JsonObject { ["requiredCp"] = quote.TotalBidCp, ["availableCp"] = availableCp, ["npcId"] = Clone(npc["id"]) });
        }
        var nextNpcInventory = TradeInventoryCore.AddTransferredEntries(npcInventory, new JsonArray(Clone(sold)), $"trade:{Str0(npc["id"])}");
        var demandRefusal = BuyerDemandLimitRefusal(nextNpcInventory, npc);
        if (demandRefusal is not null) return demandRefusal;
        var npcBaseSlots = npc.ContainsKey("baseSlots") ? Num(npc["baseSlots"]) : null;
        var npcBaseWeight = npc.ContainsKey("baseWeight") ? Num(npc["baseWeight"]) : null;
        var npcCapacityRefusal = ToCounterpartyCapacityRefusal(
            TradeInventoryCore.ValidateInventoryCapacity(nextNpcInventory, npcBaseSlots, npcBaseWeight));
        if (npcCapacityRefusal is not null) return npcCapacityRefusal;
        var playerCoinsBefore = CoinValuesOf(player, coinFields);
        var nextPlayerBase = CloneObj(player);
        nextPlayerBase["inventory"] = Clone(removed["entries"]);
        var nextPlayer = WithCoins(nextPlayerBase,
            TradeInventoryCore.AddCopper(playerCoinsBefore, quote.TotalBidCp), coinFields);
        var playerCapacityRefusal = ToPlayerCapacityRefusal(
            TradeInventoryCore.ValidateInventoryCapacity((JsonArray)nextPlayer["inventory"]!));
        if (playerCapacityRefusal is not null) return playerCapacityRefusal;
        var nextNpc = CloneObj(npc);
        nextNpc["inventory"] = Clone(nextNpcInventory);
        nextNpc["coins"] = TradeInventoryCore.AddCopper(npcCoins, -quote.TotalBidCp);
        var offer = new JsonArray(new JsonObject
        {
            ["entryId"] = entryId, ["quantity"] = quantity,
            ["unitBidCp"] = quote.UnitBidCp, ["totalBidCp"] = quote.TotalBidCp,
        });
        var outcome = BuildOutcome("sell", Str0(npc["id"]), offer, new JsonArray(), quote.TotalBidCp,
            nextPlayer, nextNpc, npc, coinFields);
        return Success(nextPlayer, nextNpc, outcome);
    }

    public static JsonObject Buy(JsonObject? characterRecord, JsonObject? npcRecord, JsonObject input,
        JsonObject? coinFields = null, TradeItemLookup? lookup = null)
    {
        var baseRefusal = BaseCharacter(characterRecord, input, out var player);
        if (baseRefusal is not null) return baseRefusal;
        var npcRefusal = NpcContext(npcRecord, input, out var npc);
        if (npcRefusal is not null) return npcRefusal;
        if (!TryQuantity(input, out var quantity, out var qtyRefusal)) return qtyRefusal!;
        var entryId = Str0(input["entryId"]);
        var playerInventory = player["inventory"] as JsonArray ?? new JsonArray();
        var npcInventory = npc["inventory"] as JsonArray ?? new JsonArray();
        var stockEntry = npcInventory.OfType<JsonObject>().FirstOrDefault(entry => Str(entry["id"]) == entryId);
        if (stockEntry is null) return Refuse("counterparty_item_not_found", ReasonText["counterparty_item_not_found"]);
        var quote = TradeEconomyCore.QuoteNpcSale(stockEntry, quantity, npc, lookup);
        if (!quote.Accepted) return QuoteRefuse(quote.Reason, npc);
        var playerCoinsBefore = CoinValuesOf(player, coinFields);
        var ownedCp = TradeInventoryCore.CoinsToCp(playerCoinsBefore);
        if (ownedCp < quote.TotalAskCp)
        {
            return Refuse("player_insufficient_funds",
                $"Cần {JsNum(quote.TotalAskCp)}cp để mua nhưng chỉ có {JsNum(ownedCp)}cp",
                new JsonObject { ["requiredCp"] = quote.TotalAskCp, ["availableCp"] = ownedCp });
        }
        var taken = TradeInventoryCore.RemoveEntryQuantity(npcInventory, entryId, quantity);
        if (taken is null) return Refuse("counterparty_item_not_found", ReasonText["counterparty_item_not_found"]);
        var nextPlayerInventory = TradeInventoryCore.AddTransferredEntries(
            playerInventory, new JsonArray(Clone(taken["removed"])), $"trade:{Str0(input["requestId"])}:player");
        var playerCapacityRefusal = ToPlayerCapacityRefusal(TradeInventoryCore.ValidateInventoryCapacity(nextPlayerInventory));
        if (playerCapacityRefusal is not null) return playerCapacityRefusal;
        var nextPlayerBase = CloneObj(player);
        nextPlayerBase["inventory"] = nextPlayerInventory;
        var nextPlayer = WithCoins(nextPlayerBase, TradeInventoryCore.AddCopper(playerCoinsBefore, -quote.TotalAskCp), coinFields);
        var nextNpc = CloneObj(npc);
        nextNpc["inventory"] = Clone(taken["entries"]);
        nextNpc["coins"] = TradeInventoryCore.AddCopper(TradeInventoryCore.NormalizeCoins(npc["coins"]), quote.TotalAskCp);
        var request = new JsonArray(new JsonObject
        {
            ["entryId"] = entryId, ["quantity"] = quantity,
            ["unitAskCp"] = quote.UnitAskCp, ["totalAskCp"] = quote.TotalAskCp,
        });
        var outcome = BuildOutcome("buy", Str0(npc["id"]), new JsonArray(), request, -quote.TotalAskCp,
            nextPlayer, nextNpc, npc, coinFields);
        return Success(nextPlayer, nextNpc, outcome);
    }

    public static JsonObject Barter(JsonObject? characterRecord, JsonObject? npcRecord, JsonObject input,
        JsonObject? coinFields = null, TradeItemLookup? lookup = null)
    {
        var baseRefusal = BaseCharacter(characterRecord, input, out var player);
        if (baseRefusal is not null) return baseRefusal;
        var npcRefusal = NpcContext(npcRecord, input, out var npc);
        if (npcRefusal is not null) return npcRefusal;
        var offer = NormalizeRequestList(input, "offer", "offer", out var offerRefusal);
        if (offerRefusal is not null) return offerRefusal;
        var request = NormalizeRequestList(input, "request", "request", out var requestRefusal);
        if (requestRefusal is not null) return requestRefusal;
        if (offer!.Count == 0 && request!.Count == 0)
            return Refuse("invalid_request", "barter requires offer or request items");
        var playerInventory = player["inventory"] as JsonArray ?? new JsonArray();
        var npcInventory = npc["inventory"] as JsonArray ?? new JsonArray();
        var given = TradeInventoryCore.RemoveMany(playerInventory, offer);
        if (given is null) return Refuse("item_not_found", "Offered inventory entry not found or quantity is too high");
        var taken = TradeInventoryCore.RemoveMany(npcInventory, request);
        if (taken is null) return Refuse("counterparty_item_not_found", ReasonText["counterparty_item_not_found"]);
        var offerLines = new JsonArray();
        double offeredBidCp = 0;
        foreach (var node in (JsonArray)given["removed"]!)
        {
            if (node is not JsonObject item) continue;
            var qty = TradeEconomyCore.EntryQuantity(item);
            var quote = TradeEconomyCore.QuoteBuyFromPlayer(item, qty, npc, lookup);
            if (!quote.Accepted) return QuoteRefuse(quote.Reason, npc);
            offeredBidCp += quote.TotalBidCp;
            offerLines.Add(new JsonObject
            {
                ["entryId"] = Str0(item["id"]), ["quantity"] = qty,
                ["unitBidCp"] = quote.UnitBidCp, ["totalBidCp"] = quote.TotalBidCp,
            });
        }
        var requestLines = new JsonArray();
        double requestedAskCp = 0;
        foreach (var node in (JsonArray)taken["removed"]!)
        {
            if (node is not JsonObject item) continue;
            var qty = TradeEconomyCore.EntryQuantity(item);
            var quote = TradeEconomyCore.QuoteNpcSale(item, qty, npc, lookup);
            if (!quote.Accepted) return QuoteRefuse(quote.Reason, npc);
            requestedAskCp += quote.TotalAskCp;
            requestLines.Add(new JsonObject
            {
                ["entryId"] = Str0(item["id"]), ["quantity"] = qty,
                ["unitAskCp"] = quote.UnitAskCp, ["totalAskCp"] = quote.TotalAskCp,
            });
        }
        var settlementCp = offeredBidCp - requestedAskCp;
        var playerCoinsBefore = CoinValuesOf(player, coinFields);
        var npcCoins = TradeInventoryCore.NormalizeCoins(npc["coins"]);
        if (settlementCp > 0)
        {
            var available = TradeInventoryCore.CoinsToCp(npcCoins);
            if (available < settlementCp)
            {
                return Refuse("counterparty_insufficient_funds",
                    $"Người giao dịch còn thiếu {JsNum(settlementCp - available)}cp để trả phần chênh lệch",
                    new JsonObject { ["requiredCp"] = settlementCp, ["availableCp"] = available, ["npcId"] = Clone(npc["id"]) });
            }
        }
        else if (settlementCp < 0)
        {
            var due = -settlementCp;
            var owned = TradeInventoryCore.CoinsToCp(playerCoinsBefore);
            if (owned < due)
            {
                return Refuse("player_insufficient_funds",
                    $"Bạn cần trả thêm {JsNum(due)}cp nhưng chỉ có {JsNum(owned)}cp",
                    new JsonObject { ["requiredCp"] = due, ["availableCp"] = owned });
            }
        }
        var nextPlayerInventory = TradeInventoryCore.AddTransferredEntries(
            (JsonArray)given["entries"]!, (JsonArray)taken["removed"]!, $"trade:{Str0(input["requestId"])}:player");
        var playerCapacityRefusal = ToPlayerCapacityRefusal(TradeInventoryCore.ValidateInventoryCapacity(nextPlayerInventory));
        if (playerCapacityRefusal is not null) return playerCapacityRefusal;
        var nextNpcInventory = TradeInventoryCore.AddTransferredEntries(
            (JsonArray)taken["entries"]!, (JsonArray)given["removed"]!, $"trade:{Str0(npc["id"])}");
        var demandRefusal = BuyerDemandLimitRefusal(nextNpcInventory, npc);
        if (demandRefusal is not null) return demandRefusal;
        var npcCapacityRefusal = ToCounterpartyCapacityRefusal(TradeInventoryCore.ValidateInventoryCapacity(
            nextNpcInventory,
            npc.ContainsKey("baseSlots") ? Num(npc["baseSlots"]) : null,
            npc.ContainsKey("baseWeight") ? Num(npc["baseWeight"]) : null));
        if (npcCapacityRefusal is not null) return npcCapacityRefusal;
        var nextPlayerBase = CloneObj(player);
        nextPlayerBase["inventory"] = nextPlayerInventory;
        var nextPlayer = WithCoins(nextPlayerBase, TradeInventoryCore.AddCopper(playerCoinsBefore, settlementCp), coinFields);
        var nextNpc = CloneObj(npc);
        nextNpc["inventory"] = nextNpcInventory;
        nextNpc["coins"] = TradeInventoryCore.AddCopper(npcCoins, -settlementCp);
        var outcome = BuildOutcome("barter", Str0(npc["id"]), offerLines, requestLines, settlementCp,
            nextPlayer, nextNpc, npc, coinFields);
        return Success(nextPlayer, nextNpc, outcome);
    }
}
