using System.Text.Json.Nodes;

namespace FusionRpg.Core.WorldSim;

public sealed record CoinPaymentResult(
    bool Ok,
    JsonArray? Stacks = null,
    JsonArray? Paid = null,
    JsonArray? Change = null,
    string? Reason = null);

/// <summary>
/// A3 coin-family payment helpers from snapshot <c>utils/game-inventory-coins.ts</c>
/// (W8 T8.4-3c prerequisite for settleUpkeep): pay exact owed in minor units from one
/// bag, breaking one coin and returning change in smaller coins, or across bags in turn.
/// Pure JSON stacks; stack id creation uses deterministic first-unused ids unless host
/// supplies a generator (no Math.random inside the core).
/// </summary>
public static class CoinPaymentCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static JsonArray CloneArr(JsonArray arr) => (JsonArray)JsonNode.Parse(arr.ToJsonString())!;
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

    static double NumOr(JsonNode? node, double fallback) => TryNumber(node, out var value) ? value : fallback;

    static double QuantityOf(JsonNode? node) => TryNumber(node, out var q) ? q : 0;

    static List<JsonObject> LargestFirst(JsonArray family) =>
        family.OfType<JsonObject>().OrderByDescending(coin => NumOr(coin["value"], double.NaN)).ToList();

    static bool Mine(JsonObject stack, JsonObject coin, string bag) =>
        Str(stack["item"]) == Str(coin["item"]) && InventoryCore.GameInventoryBagKey(Str(stack["holder"])) == bag;

    static double SumCount(JsonArray stacks, JsonObject coin, string bag)
    {
        double count = 0;
        foreach (var item in stacks)
            if (item is JsonObject stack && Mine(stack, coin, bag)) count += QuantityOf(stack["quantity"]);
        return count;
    }

    static readonly string[] None = Array.Empty<string>();

    static JsonArray Named(List<JsonObject> largestFirst, Dictionary<string, double> counts)
    {
        var array = new JsonArray();
        foreach (var coin in largestFirst)
        {
            var item = Str(coin["item"]) ?? "";
            if (!counts.TryGetValue(item, out var count) || !(count > 0)) continue;
            array.Add(new JsonObject { ["name"] = coin["name"] is null ? null : Clone(coin["name"]), ["count"] = count });
        }
        return array;
    }

    public static CoinPaymentResult PayGameInventoryCoins(JsonArray stacks, string? holder, JsonArray family, double owed,
        JsonArray? changeIn = null, Func<JsonArray, string>? newId = null)
    {
        var bag = InventoryCore.GameInventoryBagKey(holder);
        var largestFirst = LargestFirst(family);
        var held = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var coin in largestFirst)
        {
            var item = Str(coin["item"]) ?? "";
            held[item] = SumCount(stacks, coin, bag);
        }
        if (InventoryCore.GameInventoryCoinWorth(stacks, holder, family) < owed)
            return new CoinPaymentResult(false, Reason: "cannot-afford");
        var taken = new Dictionary<string, double>(StringComparer.Ordinal);
        var left = owed;
        foreach (var coin in largestFirst)
        {
            var item = Str(coin["item"]) ?? "";
            var value = NumOr(coin["value"], double.NaN);
            if (value == 0) continue;
            var count = Math.Min(held.TryGetValue(item, out var h) ? h : 0, Math.Floor(left / value));
            if (count > 0) taken[item] = count;
            left -= count * value;
        }
        var given = new Dictionary<string, double>(StringComparer.Ordinal);
        if (left > 0)
        {
            JsonObject? broken = null;
            for (var i = largestFirst.Count - 1; i >= 0; i--)
            {
                var coin = largestFirst[i];
                var item = Str(coin["item"]) ?? "";
                var remaining = (held.TryGetValue(item, out var h) ? h : 0) - (taken.TryGetValue(item, out var t) ? t : 0);
                if (remaining > 0) { broken = coin; break; }
            }
            if (broken is null) return new CoinPaymentResult(false, Reason: "cannot-afford");
            var brokenItem = Str(broken["item"]) ?? "";
            taken[brokenItem] = (taken.TryGetValue(brokenItem, out var bt) ? bt : 0) + 1;
            var owedBack = NumOr(broken["value"], double.NaN) - left;
            Dictionary<string, double>? MakeChange(IEnumerable<JsonObject> coins)
            {
                var back = new Dictionary<string, double>(StringComparer.Ordinal);
                var change = owedBack;
                foreach (var coin in coins)
                {
                    var item = Str(coin["item"]) ?? "";
                    var value = NumOr(coin["value"], double.NaN);
                    if (value <= 0) continue;
                    var count = Math.Floor(change / value);
                    if (count > 0) back[item] = count;
                    change -= count * value;
                }
                return change == 0 ? back : null;
            }
            Dictionary<string, double>? changeMap = null;
            if (changeIn is not null)
            {
                var wanted = new HashSet<string>(changeIn.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null!).Where(s => s is not null), StringComparer.Ordinal);
                var usual = largestFirst.Where(coin => wanted.Contains(Str(coin["item"]) ?? "")).ToList();
                changeMap = MakeChange(usual);
            }
            changeMap ??= MakeChange(largestFirst);
            if (changeMap is null) return new CoinPaymentResult(false, Reason: "cannot-afford");
            foreach (var pair in changeMap) given[pair.Key] = pair.Value;
        }
        var owedOf = new Dictionary<string, double>(taken, StringComparer.Ordinal);
        var next = new JsonArray();
        foreach (var item in stacks)
        {
            if (item is not JsonObject stack)
            {
                if (item is not null) next.Add(Clone(item));
                continue;
            }
            var stackItem = Str(stack["item"]);
            var due = stackItem is not null && stackItem.Length > 0 && owedOf.TryGetValue(stackItem, out var d) ? d : 0;
            if (due == 0 || InventoryCore.GameInventoryBagKey(Str(stack["holder"])) != bag)
            {
                next.Add(CloneObj(stack));
                continue;
            }
            var quantity = QuantityOf(stack["quantity"]);
            var off = Math.Min(due, quantity);
            owedOf[stackItem!] = due - off;
            if (quantity - off > 0)
            {
                var remainingStack = CloneObj(stack);
                remainingStack["quantity"] = quantity - off;
                next.Add(remainingStack);
            }
        }
        foreach (var coin in largestFirst)
        {
            var coinItem = Str(coin["item"]) ?? "";
            if (!given.TryGetValue(coinItem, out var count) || count == 0) continue;
            var newStack = new JsonObject
            {
                ["id"] = newId is not null ? newId(next) : InventoryCore.NextGameInventoryStackId(next),
                ["name"] = coin["name"] is null ? null : Clone(coin["name"]),
                ["item"] = coin["item"] is null ? null : Clone(coin["item"]),
                ["quantity"] = count,
            };
            if (!string.IsNullOrEmpty(holder)) newStack["holder"] = holder;
            next.Add(newStack);
        }
        return new CoinPaymentResult(true, next, Named(largestFirst, taken), Named(largestFirst, given));
    }

    public static CoinPaymentResult PayGameInventoryCoinsTogether(JsonArray stacks, IReadOnlyList<string?> holders,
        JsonArray family, double owed, JsonArray? changeIn = null, Func<JsonArray, string>? newId = null)
    {
        var first = holders.Count > 0 ? holders[0] : null;
        var rest = Math.Max(0, holders.Count - 1);
        var alone = PayGameInventoryCoins(stacks, first, family, owed, changeIn, newId);
        if (alone.Ok || rest == 0) return alone;
        double total = 0;
        foreach (var holder in holders) total += InventoryCore.GameInventoryCoinWorth(stacks, holder, family);
        if (total < owed) return new CoinPaymentResult(false, Reason: "cannot-afford");
        var current = CloneArr(stacks);
        var left = owed;
        var paidCounts = new Dictionary<string, double>(StringComparer.Ordinal);
        var paidOrder = new List<string>();
        var changeCounts = new Dictionary<string, double>(StringComparer.Ordinal);
        var changeOrder = new List<string>();
        void Accumulate(Dictionary<string, double> counts, List<string> order, JsonArray? entries)
        {
            if (entries is null) return;
            foreach (var entry in entries)
            {
                if (entry is not JsonObject obj) continue;
                var name = Str(obj["name"]) ?? "";
                var count = NumOr(obj["count"], 0);
                if (!counts.ContainsKey(name)) { counts[name] = count; order.Add(name); }
                else counts[name] += count;
            }
        }
        foreach (var holder in holders)
        {
            if (left <= 0) break;
            var share = Math.Min(left, InventoryCore.GameInventoryCoinWorth(current, holder, family));
            if (share <= 0) continue;
            var part = PayGameInventoryCoins(current, holder, family, share, changeIn, newId);
            if (!part.Ok) return part;
            current = part.Stacks!;
            left -= share;
            Accumulate(paidCounts, paidOrder, part.Paid);
            Accumulate(changeCounts, changeOrder, part.Change);
        }
        JsonArray Listed(Dictionary<string, double> counts, List<string> order)
        {
            var array = new JsonArray();
            foreach (var name in order)
                array.Add(new JsonObject { ["name"] = name, ["count"] = counts[name] });
            return array;
        }
        return new CoinPaymentResult(true, current, Listed(paidCounts, paidOrder), Listed(changeCounts, changeOrder));
    }
}
