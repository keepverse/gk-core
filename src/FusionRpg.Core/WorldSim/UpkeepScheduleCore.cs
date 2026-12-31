using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record DueWindowResult(double First, double Period, double Count);

public sealed record PaidPeriodAccount(JsonObject Account, double Paid, double FromParty);

/// <summary>
/// A3 upkeep due windows and folded paid periods from snapshot
/// <c>shared/features/ext/upkeep-schedule.ts</c> (W8 T8.4-2). Pure over account/
/// inventory JSON; cycle memoization keeps folded spans bounded and preserves
/// "later income never retroactively pays a missed bill". Golden from snapshot TS.
/// </summary>
public static class UpkeepScheduleCore
{
    static double JsRound(double value) => Math.Floor(value + 0.5);

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out var d)) { value = d; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    static double NumberOr(JsonNode? node, double fallback) => TryNumber(node, out var v) ? v : fallback;

    static double FalsyFallback(JsonNode? node, double fallback)
    {
        if (node is null) return fallback;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d == 0 || double.IsNaN(d) ? fallback : d;
            if (v.TryGetValue<long>(out var l)) return l == 0 ? fallback : l;
            if (v.TryGetValue<int>(out var i)) return i == 0 ? fallback : i;
            if (v.TryGetValue<bool>(out var b)) return b ? 1 : fallback;
            if (v.TryGetValue<string>(out var s)) return s.Length == 0 ? fallback : (double.TryParse(s, out var p) ? p : double.NaN);
            return fallback;
        }
        return double.NaN;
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

    static bool NumberTruthy(double value) => value != 0 && !double.IsNaN(value);

    static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && Math.Truncate(value) == value && Math.Abs(value) <= 9007199254740991.0;

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string NumText(double value) => JsJson.NumberToString(value);

    public static DueWindowResult DueWindow(JsonObject account, double from, double to)
    {
        var period = Math.Max(1, JsRound(FalsyFallback(account["periodMinutes"], 1440)));
        var anchor = JsRound(FalsyFallback(account["anchorMinute"], 0));
        var lastSettled = account.ContainsKey("lastSettledMinute") && account["lastSettledMinute"] is not null
            ? NumberOr(account["lastSettledMinute"], double.NaN)
            : anchor;
        var start = Math.Max(Math.Max(anchor, from), lastSettled);
        var first = anchor + (Math.Floor((start - anchor) / period) + 1) * period;
        var count = Math.Max(0, Math.Floor((to - first) / period) + 1);
        return new DueWindowResult(first, period, count);
    }

    sealed class Bill
    {
        public JsonObject Account = null!;
        public bool Income;
        public string Bag = "";
        public double Amount;
        public double Next;
        public double Period;
        public double Count;
        public double Paid;
        public double FromParty;
    }

    sealed class Cycle
    {
        public List<double> Cash = new();
        public List<double> Counts = new();
        public List<double> Paid = new();
        public List<double> FromParty = new();
    }

    static string FamilyKey(JsonArray family)
    {
        var pairs = new List<(string SortText, JsonArray Pair)>();
        foreach (var node in family)
        {
            if (node is not JsonObject coin) continue;
            var item = Str(coin["item"]);
            var valueNode = coin["value"];
            var valueText = TryNumber(valueNode, out var value) ? NumText(value) : "null";
            var sortText = $"{item ?? "undefined"},{valueText}";
            var pair = new JsonArray { item is null ? null : JsonValue.Create(item), valueNode is null ? null : JsonNode.Parse(valueNode.ToJsonString()) };
            pairs.Add((sortText, pair));
        }
        // JS default Array.sort compares String(pair) = "item,value" lexicographically (stable).
        var sorted = pairs.Select((p, index) => (p, index)).OrderBy(e => e.p.SortText, StringComparer.Ordinal).ThenBy(e => e.index).Select(e => e.p.Pair).ToArray();
        var array = new JsonArray();
        foreach (var pair in sorted) array.Add(pair);
        return JsJson.Stringify(array);
    }

    static string? FlowHolder(JsonObject flow)
    {
        if (!flow.ContainsKey("holder") || flow["holder"] is null) return null;
        return Str(flow["holder"]);
    }

    public static IReadOnlyList<PaidPeriodAccount> FoldedPaidPeriods(
        JsonArray flows, JsonArray inventory, double from, double to)
    {
        var familyGroups = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        var familyOrder = new List<string>();
        foreach (var node in flows)
        {
            if (node is not JsonObject flow) continue;
            if (flow["account"] is not JsonObject account) continue;
            if (flow["family"] is not JsonArray family) continue;
            if (!Truthy(account["autoPay"]) || family.Count == 0 || !Truthy(account["amountMinor"])) continue;
            var key = FamilyKey(family);
            if (!familyGroups.TryGetValue(key, out var group))
            {
                group = new List<JsonObject>();
                familyGroups[key] = group;
                familyOrder.Add(key);
            }
            group.Add(flow);
        }

        var paid = new List<PaidPeriodAccount>();
        foreach (var key in familyOrder)
        {
            var group = familyGroups[key];
            var balance = new Dictionary<string, double>(StringComparer.Ordinal);
            var balanceOrder = new List<string>();
            string Wallet(string? holder)
            {
                var id = InventoryCore.GameInventoryBagKey(holder);
                if (!balance.ContainsKey(id))
                {
                    balance[id] = InventoryCore.GameInventoryCoinWorth(inventory, holder, group[0]["family"] as JsonArray ?? new JsonArray());
                    balanceOrder.Add(id);
                }
                return id;
            }
            var party = Wallet(null);
            var bills = new List<Bill>();
            foreach (var flow in group)
            {
                var account = (JsonObject)flow["account"]!;
                var due = DueWindow(account, from, to);
                var amount = Math.Max(0, JsRound(NumberOr(account["amountMinor"], double.NaN)));
                if (!IsSafeInteger(amount * due.Count))
                    throw new GameRouteException(409, "unsafe_combined_account_balance", "Unsafe combined account balance");
                bills.Add(new Bill
                {
                    Account = account,
                    Income = Truthy(flow["income"]),
                    Bag = Wallet(FlowHolder(flow)),
                    Amount = amount,
                    Next = due.First,
                    Period = due.Period,
                    Count = due.Count,
                });
            }
            bills = bills.Where(b => NumberTruthy(b.Count) && NumberTruthy(b.Amount)).ToList();
            var cycles = new Dictionary<string, Cycle>(StringComparer.Ordinal);
            while (true)
            {
                var active = bills.Where(b => b.Count > 0).OrderBy(b => b.Next).ToList();
                if (active.Count == 0) break;
                var current = active[0];
                var second = active.Count > 1 ? active[1] : null;
                if (second is not null)
                {
                    var phase = string.Join(",", bills.Select(b => NumberTruthy(b.Count) ? NumText(b.Next - current.Next) : "-"));
                    var cash = balanceOrder.Select(id => balance[id]).ToList();
                    var exact = phase + "|" + string.Join(",", cash.Select(NumText));
                    if (!cycles.TryGetValue(exact, out var prev)) cycles.TryGetValue(phase, out prev);
                    if (prev is not null)
                    {
                        var used = new List<double>();
                        for (var i = 0; i < bills.Count; i++) used.Add(prev.Counts[i] - bills[i].Count);
                        var cleared = true;
                        for (var i = 0; i < bills.Count; i++)
                            if (bills[i].Paid - prev.Paid[i] != used[i]) { cleared = false; break; }
                        var delta = new List<double>();
                        for (var i = 0; i < cash.Count; i++) delta.Add(cash[i] - prev.Cash[i]);
                        var repeats = double.PositiveInfinity;
                        for (var i = 0; i < bills.Count; i++)
                        {
                            var candidate = NumberTruthy(used[i]) ? Math.Floor(bills[i].Count / used[i]) : double.PositiveInfinity;
                            repeats = Math.Min(repeats, candidate);
                        }
                        if (cleared && cash.Count == 1 && delta[0] < 0)
                        {
                            double reserve = 0;
                            for (var i = 0; i < bills.Count; i++)
                                reserve += bills[i].Income ? 0 : bills[i].Amount * used[i];
                            repeats = Math.Min(repeats, 1 + Math.Floor((cash[0] - reserve) / -delta[0]));
                        }
                        var split = false;
                        for (var i = 0; i < bills.Count; i++)
                            if (bills[i].FromParty != prev.FromParty[i]) { split = true; break; }
                        var stable = true;
                        for (var i = 0; i < delta.Count; i++)
                        {
                            var d = delta[i];
                            if (!(d == 0 || (cleared && (d > 0 || cash.Count == 1) && (!split || i == 0)))) { stable = false; break; }
                        }
                        if (repeats > 0 && double.IsFinite(repeats) && stable)
                        {
                            for (var i = 0; i < bills.Count; i++)
                            {
                                var b = bills[i];
                                b.Count -= repeats * used[i];
                                b.Next += repeats * used[i] * b.Period;
                                b.Paid += repeats * (b.Paid - prev.Paid[i]);
                                b.FromParty += repeats * (b.FromParty - prev.FromParty[i]);
                            }
                            for (var i = 0; i < balanceOrder.Count; i++)
                                balance[balanceOrder[i]] = cash[i] + repeats * delta[i];
                            continue;
                        }
                    }
                    if (cycles.Count >= 256) cycles.Clear();
                    var snapshot = new Cycle
                    {
                        Cash = new List<double>(cash),
                        Counts = bills.Select(b => b.Count).ToList(),
                        Paid = bills.Select(b => b.Paid).ToList(),
                        FromParty = bills.Select(b => b.FromParty).ToList(),
                    };
                    cycles[exact] = snapshot;
                    cycles[phase] = snapshot;
                }
                var run = second is not null
                    ? Math.Min(current.Count, Math.Max(1, Math.Ceiling((second.Next - current.Next) / current.Period)))
                    : current.Count;
                var own = balance.TryGetValue(current.Bag, out var ownValue) ? ownValue : double.NaN;
                if (current.Income)
                {
                    current.Paid += run;
                    balance[current.Bag] = own + run * current.Amount;
                }
                else
                {
                    var available = own + (current.Bag == party ? 0 : (balance.TryGetValue(party, out var pv) ? pv : double.NaN));
                    var count = Math.Min(run, Math.Floor(available / current.Amount));
                    var cost = current.Amount * count;
                    current.Paid += count;
                    balance[current.Bag] = Math.Max(0, own - cost);
                    if (cost > own)
                    {
                        current.FromParty += cost - own;
                        balance[party] = balance[party] - (cost - own);
                    }
                }
                current.Count -= run;
                current.Next += run * current.Period;
            }
            foreach (var bill in bills)
                paid.Add(new PaidPeriodAccount((JsonObject)JsonNode.Parse(bill.Account.ToJsonString())!, bill.Paid, bill.FromParty));
        }
        return paid;
    }
}
