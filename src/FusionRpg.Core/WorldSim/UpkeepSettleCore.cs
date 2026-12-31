using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record SettleUpkeepResult(
    JsonObject Economy,
    JsonObject Contracts,
    JsonArray Inventory,
    JsonArray Events,
    JsonArray Paid,
    JsonArray Income,
    JsonArray Debts);

/// <summary>
/// A3 recurring upkeep settlement and branch economy remap from snapshot
/// <c>shared/features/ext/economy.ts</c> lines 1067–1328 (W8 T8.4-3c). Pure JSON
/// over accounts/contracts/inventory; stack ids use deterministic first-unused ids
/// unless the host injects a generator (no Math.random in core). Golden from snapshot
/// TS under Node 25 with the same id stub.
/// </summary>
public static class UpkeepSettleCore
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

    static double ToNumber(JsonNode? node)
    {
        if (node is null) return double.NaN;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
            if (v.TryGetValue<string>(out var s))
            {
                if (s.Trim().Length == 0) return 0;
                return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN;
            }
        }
        if (node is JsonArray arr && arr.Count == 0) return 0;
        return double.NaN;
    }

    static double JsRound(double value) => Math.Floor(value + 0.5);
    static bool IsSafeInteger(double value) => double.IsFinite(value) && Math.Truncate(value) == value && Math.Abs(value) <= 9007199254740991.0;
    static string NumText(double value) => JsJson.NumberToString(value);

    static double NumberOrZero(JsonNode? node)
    {
        if (node is null) return 0;
        return Truthy(node) ? ToNumber(node) : 0;
    }

    static bool IsPartyAccountId(string? id)
    {
        var key = (id ?? "").Trim().ToLowerInvariant();
        return key is "party" or "pc" or "player";
    }

    static string? AccountBagHolder(string? id)
    {
        if (string.IsNullOrEmpty(id) || IsPartyAccountId(id)) return null;
        var cleaned = InventoryCore.CleanGameInventoryHolder(id);
        return string.IsNullOrEmpty(cleaned) ? null : cleaned;
    }

    static bool JsonValueEquals(JsonNode? left, JsonNode? right) =>
        (left is null && right is null) || (left is not null && right is not null && left.ToJsonString() == right.ToJsonString());

    public static JsonArray? AddGameInventoryCoins(JsonArray stacks, string? holder, JsonArray family, double amountMinor,
        Func<JsonArray, string>? newId = null)
    {
        var amount = JsRound(amountMinor);
        if (amount <= 0) return CloneArr(stacks);
        var sorted = family.OfType<JsonObject>().OrderByDescending(coin => TryNumber(coin["value"], out var v) ? v : double.NaN).ToList();
        var left = amount;
        var given = new List<(JsonObject Coin, double Count)>();
        foreach (var coin in sorted)
        {
            if (!TryNumber(coin["value"], out var value) || value <= 0) continue;
            var count = Math.Floor(left / value);
            if (count > 0)
            {
                given.Add((coin, count));
                left -= count * value;
            }
        }
        if (left != 0) return null;
        var next = CloneArr(stacks);
        var bag = InventoryCore.GameInventoryBagKey(holder);
        foreach (var (coin, count) in given)
        {
            JsonObject? existing = null;
            foreach (var item in next)
            {
                if (item is not JsonObject stack) continue;
                if (Str(stack["item"]) == Str(coin["item"]) && InventoryCore.GameInventoryBagKey(Str(stack["holder"])) == bag)
                {
                    existing = stack;
                    break;
                }
            }
            if (existing is not null)
            {
                var existingId = existing["id"];
                var rebuilt = new JsonArray();
                foreach (var item in next)
                {
                    if (item is JsonObject stack)
                    {
                        var updated = CloneObj(stack);
                        if (JsonValueEquals(stack["id"], existingId))
                        {
                            var qty = TryNumber(stack["quantity"], out var qv) ? qv : double.NaN;
                            updated["quantity"] = qty + count;
                        }
                        rebuilt.Add(updated);
                    }
                    else if (item is not null) rebuilt.Add(Clone(item));
                }
                next = rebuilt;
            }
            else
            {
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
        }
        return next;
    }

    sealed class Flow
    {
        public JsonObject Account = null!;
        public JsonArray Family = null!;
        public bool Income;
        public string? Holder;
    }

    public static SettleUpkeepResult SettleUpkeep(JsonObject input, Func<JsonArray, string>? newStackId = null)
    {
        var economy = ContractCore.NormalizeEconomyState(input["economy"]);
        var contracts = ContractCore.NormalizeContractsState(input["contracts"]);
        var inventory = input["inventory"] is JsonArray inv ? CloneArr(inv) : new JsonArray();
        var events = new JsonArray();
        var paid = new JsonArray();
        var incomeList = new JsonArray();
        var debts = new JsonArray();
        var fromMinute = Math.Max(0, JsRound(NumberOrZero(input.ContainsKey("fromMinute") ? input["fromMinute"] : null)));
        var toNumber = NumberOrZero(input.ContainsKey("toMinute") ? input["toMinute"] : null);
        var toMinute = Math.Max(fromMinute, JsRound(toNumber));
        var accountSource = economy["accounts"] as JsonArray ?? new JsonArray();
        if (toMinute < fromMinute || accountSource.Count == 0)
            return new SettleUpkeepResult(economy, contracts, inventory, events, paid, incomeList, debts);

        var accounts = new List<JsonObject>();
        foreach (var item in accountSource)
            if (item is JsonObject account) accounts.Add(CloneObj(account));
        accounts.Sort((left, right) => string.CompareOrdinal(Str(left["id"]) ?? "", Str(right["id"]) ?? ""));
        var flows = new List<Flow>();
        foreach (var account in accounts)
        {
            JsonArray family;
            if (account["family"] is JsonArray explicitFamily && explicitFamily.Count > 0)
                family = CloneArr(explicitFamily);
            else
            {
                var currency = Str(account["currency"]);
                if (!string.IsNullOrEmpty(currency) && currency!.StartsWith("coin:", StringComparison.Ordinal))
                {
                    double coinValue = account.ContainsKey("coinValue") && account["coinValue"] is not null && TryNumber(account["coinValue"], out var cv) ? cv : 1;
                    family = new JsonArray
                    {
                        new JsonObject
                        {
                            ["item"] = currency,
                            ["name"] = currency.Substring(5),
                            ["value"] = coinValue,
                        },
                    };
                }
                else family = new JsonArray();
            }
            bool flowIncome;
            if (account.ContainsKey("direction"))
            {
                flowIncome = Str(account["direction"]) == "income";
            }
            else
            {
                var kind = Str(account["kind"]);
                flowIncome = (kind is "wage" or "stipend")
                    && IsPartyAccountId(Str(account["payeeId"]))
                    && !IsPartyAccountId(Str(account["ownerId"]));
            }
            var holder = AccountBagHolder(Str(flowIncome ? account["payeeId"] : account["ownerId"]));
            flows.Add(new Flow { Account = account, Family = family, Income = flowIncome, Holder = holder });
        }
        var flowsJson = new JsonArray();
        foreach (var flow in flows)
        {
            var flowObj = new JsonObject
            {
                ["account"] = CloneObj(flow.Account),
                ["family"] = CloneArr(flow.Family),
                ["income"] = flow.Income,
            };
            if (flow.Holder is not null) flowObj["holder"] = flow.Holder;
            flowsJson.Add(flowObj);
        }
        IReadOnlyList<PaidPeriodAccount>? paidPeriods = null;
        var folded = input.ContainsKey("folded") && Truthy(input["folded"]);
        if (folded)
            paidPeriods = UpkeepScheduleCore.FoldedPaidPeriods(flowsJson, inventory, fromMinute, toMinute);
        if (paidPeriods is not null)
            flows = flows.OrderByDescending(flow => flow.Income).ToList();
        PaidPeriodAccount? FindSchedule(JsonObject account)
        {
            if (paidPeriods is null) return null;
            var id = Str(account["id"]);
            foreach (var entry in paidPeriods)
                if (Str(entry.Account["id"]) == id) return entry;
            return null;
        }
        var hasNowDay = input.ContainsKey("nowDay") && input["nowDay"] is not null;
        foreach (var flow in flows)
        {
            var account = flow.Account;
            var family = flow.Family;
            var due = UpkeepScheduleCore.DueWindow(account, fromMinute, toMinute);
            var schedule = FindSchedule(account);
            var settled = schedule?.Paid ?? due.Count;
            var accountId = Str(account["id"]) ?? "undefined";
            var k = 0.0;
            while (k < due.Count)
            {
                var missed = k >= settled;
                var periods = folded ? (missed ? due.Count : settled) - k : 1;
                k += periods;
                var boundary = due.First + ((folded ? due.Count : k) - 1) * due.Period;
                if (boundary > toMinute) break;
                var amount = Math.Max(0, JsRound(NumberOrZero(account.ContainsKey("amountMinor") ? account["amountMinor"] : null))) * periods;
                if (folded && !IsSafeInteger(amount))
                    throw new GameRouteException(409, "unsafe_combined_account_balance", "Unsafe combined account balance");
                if (amount == 0 || !(account.ContainsKey("autoPay") && Truthy(account["autoPay"])))
                {
                    account["lastSettledMinute"] = boundary;
                    continue;
                }
                if (family.Count == 0)
                {
                    account["lastSettledMinute"] = boundary;
                    account["nextDueMinute"] = boundary + due.Period;
                    continue;
                }
                if (flow.Income)
                {
                    var added = AddGameInventoryCoins(inventory, flow.Holder, family, amount, newStackId);
                    account["lastSettledMinute"] = boundary;
                    account["nextDueMinute"] = boundary + due.Period;
                    if (added is null) continue;
                    inventory = added;
                    incomeList.Add(new JsonObject
                    {
                        ["accountId"] = account["id"] is null ? null : Clone(account["id"]),
                        ["boundaryMinute"] = boundary,
                        ["amountMinor"] = amount,
                    });
                    events.Add(new JsonObject
                    {
                        ["kind"] = "econ.upkeep_settled",
                        ["owner"] = "A3",
                        ["atMinute"] = boundary,
                        ["data"] = new JsonObject
                        {
                            ["accountId"] = account["id"] is null ? null : Clone(account["id"]),
                            ["boundaryMinute"] = boundary,
                            ["amountMinor"] = amount,
                            ["currency"] = account["currency"] is null ? null : Clone(account["currency"]),
                            ["payeeId"] = account["payeeId"] is null ? null : Clone(account["payeeId"]),
                            ["ownerId"] = account["ownerId"] is null ? null : Clone(account["ownerId"]),
                            ["kind"] = account["kind"] is null ? null : Clone(account["kind"]),
                            ["direction"] = "income",
                        },
                    });
                    continue;
                }
                var holders = flow.Holder is not null ? new List<string?> { flow.Holder, null } : new List<string?> { null };
                CoinPaymentResult? pay = null;
                if (!missed)
                {
                    if (schedule is null || schedule.FromParty == 0)
                    {
                        pay = CoinPaymentCore.PayGameInventoryCoinsTogether(inventory, holders, family, amount, null, newStackId);
                    }
                    else
                    {
                        var share = CoinPaymentCore.PayGameInventoryCoinsTogether(inventory, new List<string?> { null }, family, schedule.FromParty, null, newStackId);
                        if (!share.Ok || amount == schedule.FromParty) pay = share;
                        else pay = CoinPaymentCore.PayGameInventoryCoinsTogether(share.Stacks!, new List<string?> { flow.Holder }, family, amount - schedule.FromParty, null, newStackId);
                    }
                }
                if (pay is not null && pay.Ok)
                {
                    inventory = pay.Stacks!;
                    account["lastSettledMinute"] = boundary;
                    account["nextDueMinute"] = boundary + due.Period;
                    paid.Add(new JsonObject
                    {
                        ["accountId"] = account["id"] is null ? null : Clone(account["id"]),
                        ["boundaryMinute"] = boundary,
                        ["amountMinor"] = amount,
                    });
                    events.Add(new JsonObject
                    {
                        ["kind"] = "econ.upkeep_settled",
                        ["owner"] = "A3",
                        ["atMinute"] = boundary,
                        ["data"] = new JsonObject
                        {
                            ["accountId"] = account["id"] is null ? null : Clone(account["id"]),
                            ["boundaryMinute"] = boundary,
                            ["amountMinor"] = amount,
                            ["currency"] = account["currency"] is null ? null : Clone(account["currency"]),
                            ["payeeId"] = account["payeeId"] is null ? null : Clone(account["payeeId"]),
                            ["ownerId"] = account["ownerId"] is null ? null : Clone(account["ownerId"]),
                            ["kind"] = account["kind"] is null ? null : Clone(account["kind"]),
                            ["direction"] = "expense",
                        },
                    });
                }
                else
                {
                    account["lastSettledMinute"] = boundary;
                    account["nextDueMinute"] = boundary + due.Period;
                    var contractId = $"debt-{accountId}-{NumText(boundary)}";
                    var contractArray = contracts["contracts"] as JsonArray ?? new JsonArray();
                    if (!contractArray.Any(entry => entry is JsonObject obj && Str(obj["id"]) == contractId))
                    {
                        JsonNode? dueDayNode;
                        if (hasNowDay) dueDayNode = input["nowDay"] is null ? null : Clone(input["nowDay"]);
                        else dueDayNode = Math.Max(1, Math.Floor(boundary / 1440) + 1);
                        var debt = new JsonObject
                        {
                            ["id"] = contractId,
                            ["title"] = $"Debt {accountId}",
                            ["giverId"] = account["payeeId"] is null ? null : Clone(account["payeeId"]),
                            ["takerId"] = account["ownerId"] is null ? null : Clone(account["ownerId"]),
                            ["kind"] = "debt",
                            ["rewardMinor"] = amount,
                            ["currency"] = account["currency"] is null ? null : Clone(account["currency"]),
                            ["dueDay"] = dueDayNode is null ? null : Clone(dueDayNode),
                            ["status"] = "active",
                            ["evidence"] = new JsonArray(),
                            ["createdAtMinute"] = boundary,
                        };
                        var nextContracts = CloneArr(contractArray);
                        nextContracts.Add(debt);
                        contracts = new JsonObject { ["version"] = 1, ["contracts"] = nextContracts };
                    }
                    debts.Add(new JsonObject
                    {
                        ["accountId"] = account["id"] is null ? null : Clone(account["id"]),
                        ["contractId"] = contractId,
                        ["amountMinor"] = amount,
                    });
                    events.Add(new JsonObject
                    {
                        ["kind"] = "econ.debt_defaulted",
                        ["owner"] = "A3",
                        ["atMinute"] = boundary,
                        ["data"] = new JsonObject
                        {
                            ["accountId"] = account["id"] is null ? null : Clone(account["id"]),
                            ["contractId"] = contractId,
                            ["amountMinor"] = amount,
                            ["currency"] = account["currency"] is null ? null : Clone(account["currency"]),
                            ["payeeId"] = account["payeeId"] is null ? null : Clone(account["payeeId"]),
                        },
                    });
                }
            }
        }
        var finalEconomy = CloneObj(economy);
        var outputAccounts = new JsonArray();
        foreach (var account in accounts) outputAccounts.Add(CloneObj(account));
        finalEconomy["accounts"] = outputAccounts;
        finalEconomy["lastTickMinute"] = toMinute;
        return new SettleUpkeepResult(finalEconomy, contracts, inventory, events, paid, incomeList, debts);
    }

    public static JsonObject RemapEconomyForBranch(JsonNode? raw)
    {
        var economy = ContractCore.NormalizeEconomyState(raw);
        var output = new JsonObject
        {
            ["version"] = 1,
            ["accounts"] = economy["accounts"] is JsonArray accounts ? CloneArr(accounts) : new JsonArray(),
            ["haggles"] = new JsonObject(),
        };
        if (economy["transfers"] is JsonArray transfers) output["transfers"] = CloneArr(transfers);
        if (economy["cargoDeclines"] is JsonArray declines) output["cargoDeclines"] = CloneArr(declines);
        if (economy.ContainsKey("lastTickMinute")) output["lastTickMinute"] = economy["lastTickMinute"] is null ? null : Clone(economy["lastTickMinute"]);
        return output;
    }
}
