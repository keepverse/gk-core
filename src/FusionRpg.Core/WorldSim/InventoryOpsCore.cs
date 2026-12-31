using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed class InventoryOpsOutcome
{
    public JsonArray Stacks { get; init; } = new();
    public JsonArray Results { get; init; } = new();
    public JsonArray Journal { get; init; } = new();
}

public sealed class WarehouseMoveInput
{
    public string PlaceId { get; init; } = "";
    public string StackId { get; init; } = "";
    public string Direction { get; init; } = "";
    public double? Count { get; init; }
    public string? To { get; init; }
    public InventoryItemRules? Rules { get; init; }
}

public sealed class WarehouseMoveOutcome
{
    public bool Ok { get; init; }
    public JsonArray? Stacks { get; init; }
    public double Moved { get; init; }
    public JsonArray? Journal { get; init; }
    public string? StackId { get; init; }
    public string? Reason { get; init; }
}

/// <summary>
/// Inventory operation fold and warehouseMove from snapshot <c>game-inventory-ops.ts</c>
/// and <c>economy.ts</c> (W8 T8.4-6d-1): op switch across add/take/charge/set/
/// split/merge/rename/swap/give/wear/switch/form with journal, acquisitions,
/// deterministic id callback, charge roll/break/regain/becomes, followed by
/// detailed-inventory sync and warehouse deposit/withdraw over give ops.
/// Prose tag parsing stays host (D11).
/// </summary>
public static class InventoryOpsCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static bool TryNum(JsonNode? node, out double value)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out value)) return true;
            if (v.TryGetValue<int>(out var i)) { value = i; return true; }
            if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        }
        value = 0;
        return false;
    }

    static bool Truthy(JsonNode? node)
    {
        if (node is null) return false;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s)) return s.Length > 0;
            if (v.TryGetValue<double>(out var d)) return d != 0 && !double.IsNaN(d);
            if (v.TryGetValue<int>(out var i)) return i != 0;
            if (v.TryGetValue<long>(out var l)) return l != 0;
        }
        return true;
    }

    static string HolderOf(JsonObject stack) =>
        stack.ContainsKey("holder") && Truthy(stack["holder"]) ? Str(stack["holder"]) ?? "" : "";
    static string? NullableHolder(JsonObject stack) =>
        stack.ContainsKey("holder") && Truthy(stack["holder"]) ? Str(stack["holder"]) : null;
    static string? CleanHolder(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? InventoryCore.CleanGameInventoryHolder(s) : null;

    static string? LabelOf(JsonObject stack) => InventoryCore.GameInventoryStackLabel(stack);

    public static JsonNode? GameInventoryChargeStack(
        JsonArray stacks, IEnumerable<string> items, InventoryItemRules? rules,
        string? fromHolder = null, bool hasFrom = false)
    {
        var reference = GameInventoryChargeStackReference(stacks, new HashSet<string>(items, StringComparer.Ordinal), rules, hasFrom, fromHolder);
        return reference is null ? null : CloneObj(reference);
    }

    static JsonObject? GameInventoryChargeStackReference(
        JsonArray stacks, HashSet<string> items, InventoryItemRules? rules, bool hasFrom, string? fromHolder)
    {
        JsonObject? first = null;
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack) continue;
            if (!items.Contains(InventoryCore.GameInventoryItemId(stack))) continue;
            if (hasFrom && InventoryCore.GameInventoryBagKey(NullableHolder(stack)) != InventoryCore.GameInventoryBagKey(fromHolder))
                continue;
            var held = InventoryRulesCore.GameInventoryUsableStack(stack, rules) && !string.IsNullOrEmpty(Str(stack["item"]))
                ? rules?.ItemOf(Str(stack["item"])!)?.Charges : null;
            double chargesNow = held is not null
                ? (TryNum(stack["charges"], out var c) ? c : held.Max)
                : 0;
            if (held is null || Math.Min(held.Max, chargesNow) < held.Cost) continue;
            if (NullableHolder(stack) is null) return stack;
            first ??= stack;
        }
        return first;
    }

    public static void RecordInventoryAcquisitions(HashSet<string> ids, JsonArray before, JsonArray after)
    {
        var prior = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var node in before)
            if (node is JsonObject stack && Str(stack["id"]) is string id)
                prior[id] = stack;
        static string KeyOf(JsonObject stack, out string bag)
        {
            bag = InventoryCore.GameInventoryBagKey(NullableHolder(stack));
            var truly = Truthy(stack["truly"]) ? Str(stack["truly"]) : null;
            var key = JsJson.Stringify(new JsonArray(JsonValue.Create(bag), JsonValue.Create(truly ?? InventoryCore.GameInventoryItemId(stack))));
            return key;
        }
        var gained = new Dictionary<string, double>(StringComparer.Ordinal);
        void Adjust(JsonObject stack, double amount)
        {
            var key = KeyOf(stack, out _);
            gained[key] = (gained.TryGetValue(key, out var current) ? current : 0) + amount;
        }
        foreach (var n in before) if (n is JsonObject s) Adjust(s, -(TryNum(s["quantity"], out var q) ? q : 1));
        foreach (var n in after) if (n is JsonObject s) Adjust(s, TryNum(s["quantity"], out var q) ? q : 1);
        foreach (var n in after)
        {
            if (n is not JsonObject stack || Str(stack["id"]) is not string id) continue;
            var key = KeyOf(stack, out _);
            if ((gained.TryGetValue(key, out var gain) ? gain : 0) <= 0) continue;
            if (!prior.TryGetValue(id, out var old)
                || (TryNum(stack["quantity"], out var qNow) ? qNow : 1) > (TryNum(old["quantity"], out var qOld) ? qOld : 1)
                || InventoryCore.GameInventoryBagKey(NullableHolder(old)) != InventoryCore.GameInventoryBagKey(NullableHolder(stack)))
                ids.Add(id);
        }
    }

    public static InventoryOpsOutcome ApplyGameInventoryOps(
        JsonArray stacks, JsonArray ops, Func<string>? newId = null, InventoryItemRules? rules = null,
        Func<double, double>? roll = null, HashSet<string>? acquired = null)
    {
        var current = stacks;
        var results = new JsonArray();
        var journal = new JsonArray();
        Func<string> makeId = () => newId is not null ? newId() : InventoryCore.NextGameInventoryStackId(current);
        void AddJournal(string item, string action, double quantity) =>
            journal.Add(new JsonObject { ["item"] = item, ["action"] = action, ["quantity"] = quantity });
        void Refuse(string reason) => results.Add(new JsonObject { ["ok"] = false, ["reason"] = reason });
        JsonObject? StackOf(string id) => current.OfType<JsonObject>().FirstOrDefault(s => Str(s["id"]) == id);

        foreach (var opNode in ops)
        {
            if (opNode is not JsonObject op) continue;
            var opName = Str(op["op"]);
            switch (opName)
            {
                case "add":
                {
                    var bagHolder = CleanHolder(op.ContainsKey("holder") ? op["holder"] : null);
                    var opItem = Str(op["item"]);
                    var known = !string.IsNullOrEmpty(opItem) && rules?.Offers(opItem!) == true ? rules.ItemOf(opItem!) : null;
                    var rawTruly = Str(op["truly"]);
                    var truly = Truthy(op.ContainsKey("truly") ? op["truly"] : null) && rawTruly != opItem
                        && !string.IsNullOrEmpty(rawTruly) && rules?.ItemOf(rawTruly!) is not null ? rawTruly : null;
                    JsonObject? like;
                    if (!string.IsNullOrEmpty(opItem))
                    {
                        if (known is null) like = null;
                        else
                        {
                            like = new JsonObject { ["name"] = known.Name, ["item"] = known.Item };
                            if (truly is not null) like["truly"] = truly;
                        }
                    }
                    else like = InventoryRulesCore.GameInventoryAddedItem(current, Str(op["name"]) ?? "", bagHolder, bagHolder is not null, rules);
                    if (like is null) { Refuse("not-ruleset-item"); break; }
                    var likeItem = Str(like["item"]);
                    if (!string.IsNullOrEmpty(likeItem) && rules?.ItemOf(likeItem!)?.Service == true) { Refuse("service"); break; }
                    PlaceDestination destination;
                    var among = op.ContainsKey("among") ? op["among"] : null;
                    if (among is JsonArray amongArr)
                    {
                        destination = PlaceDestination.AmongHolders(amongArr.Select(n => Str(n)).ToArray());
                    }
                    else destination = PlaceDestination.Single(bagHolder);
                    var placedLike = CloneObj(like);
                    if (Truthy(op.ContainsKey("lasts") ? op["lasts"] : null))
                        placedLike["vanishesIn"] = Clone(op["lasts"]);
                    double count = TryNum(op["count"], out var cnt) ? cnt : 0;
                    var pastLimit = op.ContainsKey("pastLimit") && Truthy(op["pastLimit"]);
                    var added = InventoryRulesCore.AddGameInventoryPlaced(
                        current, placedLike, count, destination, makeId, rules,
                        pastLimit ? new PlaceOptions { PastLimit = true } : null);
                    if (added is null || added.Shares.Count == 0)
                    {
                        Refuse(added is null ? "refused" : "too-heavy");
                        break;
                    }
                    if (acquired is not null) RecordInventoryAcquisitions(acquired, current, added.Stacks);
                    current = added.Stacks;
                    var item = InventoryCore.GameInventoryItemId(like);
                    double Holds(string? holder)
                    {
                        double total = 0;
                        foreach (var node in current)
                            if (node is JsonObject stack && InventoryCore.GameInventoryItemId(stack) == item
                                && InventoryCore.GameInventoryBagKey(NullableHolder(stack)) == InventoryCore.GameInventoryBagKey(holder))
                                total += TryNum(stack["quantity"], out var q) ? q : 1;
                        return total;
                    }
                    var placed = new JsonArray();
                    double totalCount = 0;
                    double firstNow = 0;
                    for (var i = 0; i < added.Shares.Count; i++)
                    {
                        var share = added.Shares[i];
                        var now = Holds(share.Holder);
                        if (i == 0) firstNow = now;
                        var entry = new JsonObject();
                        if (!string.IsNullOrEmpty(share.Holder)) entry["holder"] = share.Holder;
                        entry["count"] = share.Count;
                        entry["now"] = now;
                        placed.Add(entry);
                        totalCount += share.Count;
                    }
                    var result = new JsonObject
                    {
                        ["ok"] = true,
                        ["id"] = added.Shares[0].Id,
                        ["count"] = totalCount,
                        ["now"] = firstNow,
                    };
                    if (among is JsonArray) result["placed"] = placed;
                    if (added.Left > 0) result["left"] = added.Left;
                    results.Add(result);
                    if (Truthy(op.ContainsKey("log") ? op["log"] : null))
                        AddJournal((Str(op["name"]) ?? "").Trim(), "acquired", totalCount);
                    break;
                }
                case "take":
                {
                    var fromObj = op.ContainsKey("from") && op["from"] is JsonObject fo ? fo : null;
                    var hasFrom = fromObj is not null;
                    var fromHolder = CleanHolder(fromObj is not null && fromObj.ContainsKey("holder") ? fromObj["holder"] : null);
                    var name = Str(op["name"]) ?? "";
                    var itemIds = InventoryRulesCore.GameInventoryItemsNamed(current, name, fromHolder, hasFrom)
                        .Select(n => Str(n) ?? "").ToHashSet(StringComparer.Ordinal);
                    var kind = op.ContainsKey("kind") ? Str(op["kind"]) : null;
                    double count = TryNum(op["count"], out var cnt) ? cnt : 0;
                    var taken = InventoryRulesCore.TakeFromGameInventory(
                        current, name, count, fromHolder, hasFrom, rules,
                        op.ContainsKey("worn") && Truthy(op["worn"]), kind);
                    if (taken.Taken == 0)
                    {
                        var cursed = current.OfType<JsonObject>().Any(stack =>
                            itemIds.Contains(InventoryCore.GameInventoryItemId(stack))
                            && (!hasFrom || InventoryCore.GameInventoryBagKey(NullableHolder(stack)) == InventoryCore.GameInventoryBagKey(fromHolder))
                            && InventoryRulesCore.GameInventoryKeptByCurse(stack, rules));
                        Refuse(cursed ? "cursed" : "none-held");
                        break;
                    }
                    current = taken.Stacks;
                    var asAction = Str(op["as"]);
                    var used = asAction == "used" && taken.Fakes is not null ? taken.Fakes : null;
                    List<string>? revealed = null;
                    if (used is not null)
                    {
                        revealed = used.Select(pair => rules?.ItemOf(pair.Key)?.Name ?? pair.Key).ToList();
                    }
                    var result = new JsonObject
                    {
                        ["ok"] = true,
                        ["count"] = taken.Taken,
                        ["now"] = InventoryRulesCore.GameInventoryCountItems(current, itemIds, fromHolder, hasFrom),
                    };
                    if (revealed is not null && revealed.Count > 0)
                        result["revealed"] = new JsonArray(revealed.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                    results.Add(result);
                    if (!string.IsNullOrEmpty(asAction))
                    {
                        double fakeCount = 0;
                        if (used is not null)
                            foreach (var pair in used)
                                fakeCount += pair.Value is null ? 0 : TryNum(pair.Value, out var v) ? v : 0;
                        if (taken.Taken > fakeCount)
                            AddJournal(name.Trim(), asAction!, taken.Taken - fakeCount);
                        if (used is not null)
                            foreach (var pair in used)
                            {
                                var qty = TryNum(pair.Value, out var v) ? v : 0;
                                AddJournal(rules?.ItemOf(pair.Key)?.Name ?? pair.Key, asAction!, qty);
                            }
                    }
                    break;
                }
                case "charge":
                {
                    var fromObj = op.ContainsKey("from") && op["from"] is JsonObject fo ? fo : null;
                    var hasFrom = fromObj is not null;
                    var fromHolder = CleanHolder(fromObj is not null && fromObj.ContainsKey("holder") ? fromObj["holder"] : null);
                    var name = Str(op["name"]) ?? "";
                    var itemIds = InventoryRulesCore.GameInventoryItemsNamed(current, name, fromHolder, hasFrom)
                        .Select(n => Str(n) ?? "").ToHashSet(StringComparer.Ordinal);
                    InventoryChargesRule? ChargesOf(JsonObject stack)
                    {
                        if (!InventoryRulesCore.GameInventoryUsableStack(stack, rules)) return null;
                        var itemRef = Str(stack["item"]);
                        return !string.IsNullOrEmpty(itemRef) ? rules?.ItemOf(itemRef!)?.Charges : null;
                    }
                    double Left(JsonObject stack)
                    {
                        var held = ChargesOf(stack);
                        if (held is null) return 0;
                        return Math.Min(held.Max, TryNum(stack["charges"], out var c) ? c : held.Max);
                    }
                    double spent = 0; double broke = 0;
                    var fakes = new Dictionary<string, double>(StringComparer.Ordinal);
                    var fakesOrder = new List<string>();
                    double opCount = TryNum(op["count"], out var cnt) ? cnt : 0;
                    for (; spent < opCount; spent++)
                    {
                        var stack = GameInventoryChargeStackReference(current, itemIds, rules, hasFrom, fromHolder);
                        if (stack is null) break;
                        if (Truthy(stack["truly"]))
                        {
                            var truly = Str(stack["truly"])!;
                            if (!fakes.ContainsKey(truly)) fakesOrder.Add(truly);
                            fakes[truly] = (fakes.TryGetValue(truly, out var fc) ? fc : 0) + 1;
                        }
                        var held = ChargesOf(stack)!;
                        var spentTo = Left(stack) - held.Cost;
                        double? face = spentTo == 0 && held.BreaksOn is not null && roll is not null
                            ? roll(held.BreaksOn.Die) : null;
                        var regains = held.BreaksOn is not null && held.BreaksOn.RegainsAtLeast is double atLeast
                            ? held.BreaksOn : null;
                        double now;
                        if (face is not null && held.BreaksOn is not null
                            && held.BreaksOn.RegainsAtLeast is double regAtLeast && roll is not null
                            && face.Value >= regAtLeast)
                        {
                            double sum = 0;
                            var countRolls = (int)(held.BreaksOn.RegainsCount ?? 0);
                            for (var i = 0; i < countRolls; i++) sum += roll(held.BreaksOn.RegainsSides ?? 0);
                            now = Math.Max(0, Math.Min(held.Max, sum + (held.BreaksOn.RegainsFlat ?? 0)));
                        }
                        else now = spentTo;
                        var cracks = face is not null && now == 0 && held.BreaksOn is not null
                            && held.BreaksOn.AtMost is double atMost && face.Value <= atMost;
                        var into = cracks && held.BreaksOn?.Becomes is string becomes ? rules?.ItemOf(becomes) : null;
                        if (into is not null)
                        {
                            var plain = CloneObj(stack);
                            plain.Remove("charges");
                            plain["item"] = into.Item;
                            plain["name"] = into.Name;
                            var mapped = new JsonArray();
                            foreach (var node in current)
                                if (node is JsonObject each && ReferenceEquals(each, stack)) mapped.Add(CloneObj(plain));
                                else mapped.Add(Clone(node));
                            current = mapped;
                            AddJournal(Str(stack["name"]) ?? "", "lost", 1);
                            AddJournal(into.Name, "acquired", 1);
                            continue;
                        }
                        var breaks = cracks;
                        if (breaks) broke++;
                        if (breaks)
                        {
                            var filtered = new JsonArray();
                            foreach (var node in current)
                                if (node is JsonObject each && ReferenceEquals(each, stack)) continue;
                                else filtered.Add(Clone(node));
                            current = filtered;
                        }
                        else
                        {
                            var mapped = new JsonArray();
                            foreach (var node in current)
                            {
                                if (node is JsonObject each && ReferenceEquals(each, stack))
                                {
                                    var copy = CloneObj(stack);
                                    copy["charges"] = now;
                                    mapped.Add(copy);
                                }
                                else mapped.Add(Clone(node));
                            }
                            current = mapped;
                        }
                    }
                    if (spent == 0) { Refuse("none-held"); break; }
                    var revealed = fakes.Count > 0
                        ? fakesOrder.Select(truly => rules?.ItemOf(truly)?.Name ?? truly).ToList()
                        : null;
                    var result = new JsonObject { ["ok"] = true, ["count"] = spent };
                    if (broke > 0) result["broke"] = broke;
                    if (revealed is not null) result["revealed"] = new JsonArray(revealed.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                    results.Add(result);
                    double fakeUses = fakes.Values.Sum();
                    if (spent > fakeUses) AddJournal(name.Trim(), "used", spent - fakeUses);
                    foreach (var truly in fakesOrder)
                        AddJournal(rules?.ItemOf(truly)?.Name ?? truly, "used", fakes[truly]);
                    if (broke > 0) AddJournal(name.Trim(), "lost", broke);
                    break;
                }
                case "set":
                {
                    var id = Str(op["id"]) ?? "";
                    var stack = StackOf(id);
                    if (stack is null) { Refuse("missing-stack"); break; }
                    double quantity = TryNum(op["quantity"], out var q) ? q : 0;
                    double oldQty = TryNum(stack["quantity"], out var oq) ? oq : 1;
                    if (quantity > oldQty && InventoryRulesCore.GameInventoryOverloads(current, stack, quantity - oldQty, rules))
                    { Refuse("too-heavy"); break; }
                    var next = InventoryRulesCore.SetGameInventoryStackQuantity(current, id, quantity, makeId, rules);
                    if (ReferenceEquals(next, current) && quantity != oldQty)
                    {
                        Refuse(quantity < oldQty && InventoryRulesCore.GameInventoryKeptByCurse(stack, rules) ? "cursed" : "refused");
                        break;
                    }
                    if (acquired is not null && quantity > oldQty) RecordInventoryAcquisitions(acquired, current, next);
                    current = next;
                    double after = StackOf(id) is JsonObject afterStack && TryNum(afterStack["quantity"], out var aq) ? aq : 0;
                    var result = new JsonObject { ["ok"] = true };
                    if (after > 0) result["id"] = id;
                    result["count"] = Math.Abs(quantity - oldQty);
                    result["now"] = after;
                    results.Add(result);
                    if (quantity < oldQty)
                        AddJournal(LabelOf(stack) ?? "", "removed", oldQty - quantity);
                    break;
                }
                case "split":
                {
                    var id = Str(op["id"]) ?? "";
                    var index = -1;
                    for (var i = 0; i < current.Count; i++)
                        if (current[i] is JsonObject s && Str(s["id"]) == id) { index = i; break; }
                    double size = TryNum(op["size"], out var sz) ? sz : 0;
                    var next = InventoryRulesCore.SplitGameInventoryStack(current, id, size, makeId);
                    if (index < 0 || ReferenceEquals(next, current))
                    {
                        Refuse(index < 0 ? "missing-stack" : "refused");
                        break;
                    }
                    current = next;
                    results.Add(new JsonObject
                    {
                        ["ok"] = true,
                        ["id"] = current[index + 1]?["id"]?.GetValue<string>() ?? "",
                        ["count"] = size,
                    });
                    break;
                }
                case "merge":
                {
                    var fromId = Str(op["from"]) ?? "";
                    var intoId = Str(op["into"]) ?? "";
                    var next = InventoryRulesCore.MergeGameInventoryStacks(current, fromId, intoId, rules);
                    if (ReferenceEquals(next, current))
                    {
                        var fromStack = StackOf(fromId);
                        var intoStack = StackOf(intoId);
                        Refuse(fromStack is null || intoStack is null ? "missing-stack"
                            : InventoryRulesCore.GameInventoryMergeOverloads(current, fromStack, intoStack, rules) ? "too-heavy" : "refused");
                        break;
                    }
                    if (acquired is not null)
                    {
                        var fromOld = StackOf(fromId);
                        var intoOld = StackOf(intoId);
                        var handedOver = InventoryCore.GameInventoryBagKey(NullableHolder(fromOld!)) != InventoryCore.GameInventoryBagKey(NullableHolder(intoOld!));
                        var absorbed = !next.OfType<JsonObject>().Any(s => Str(s["id"]) == fromId) && acquired.Remove(fromId);
                        if (handedOver || absorbed) acquired.Add(intoId);
                    }
                    current = next;
                    results.Add(new JsonObject { ["ok"] = true, ["id"] = intoId });
                    break;
                }
                case "rename":
                {
                    var id = Str(op["id"]) ?? "";
                    var stack = StackOf(id);
                    var renamed = stack is not null ? InventoryRulesCore.RenameGameInventoryStack(current, id, Str(op["name"]) ?? "") : null;
                    if (stack is null || renamed is null)
                    {
                        Refuse(stack is not null ? "refused" : "missing-stack");
                        break;
                    }
                    current = renamed.Stacks;
                    results.Add(new JsonObject { ["ok"] = true, ["id"] = renamed.Id });
                    break;
                }
                case "swap":
                {
                    var first = Str(op["first"]) ?? "";
                    var second = Str(op["second"]) ?? "";
                    if (StackOf(first) is null || StackOf(second) is null) { Refuse("missing-stack"); break; }
                    current = InventoryRulesCore.SwapGameInventoryStacks(current, first, second);
                    results.Add(new JsonObject { ["ok"] = true });
                    break;
                }
                case "give":
                {
                    var id = Str(op["id"]) ?? "";
                    var stack = StackOf(id);
                    double? countOpt = op.ContainsKey("count") && TryNum(op["count"], out var oc) ? oc : null;
                    var toHolder = CleanHolder(op.ContainsKey("to") ? op["to"] : null);
                    var kept = stack is not null ? InventoryRulesCore.GameInventoryGiveRefusal(
                        current, stack, NullableHolderString(op, "to"), countOpt ?? (TryNum(stack["quantity"], out var sq0) ? sq0 : 1), rules) : null;
                    if (!string.IsNullOrEmpty(kept)) { Refuse(kept!); break; }
                    var given = stack is not null
                        ? InventoryRulesCore.GiveGameInventoryStack(current, id, NullableHolderString(op, "to"), countOpt, makeId, rules) : null;
                    if (stack is null || given is null) { Refuse(stack is not null ? "refused" : "missing-stack"); break; }
                    if (acquired is not null) RecordInventoryAcquisitions(acquired, current, given.Stacks);
                    current = given.Stacks;
                    var itemId = InventoryCore.GameInventoryItemId(stack);
                    var now = InventoryRulesCore.GameInventoryCountItems(current, new[] { itemId }, toHolder, true);
                    double moved = countOpt ?? (TryNum(stack["quantity"], out var sq1) ? sq1 : 1);
                    results.Add(new JsonObject
                    {
                        ["ok"] = true,
                        ["id"] = given.Id,
                        ["count"] = moved,
                        ["now"] = now,
                    });
                    break;
                }
                case "equip":
                case "unequip":
                case "bind":
                case "unbind":
                {
                    var id = Str(op["id"]) ?? "";
                    var worn = InventoryRulesCore.WearGameInventoryStack(current, id, opName!, makeId, rules);
                    if (worn.IsNull || worn.Refused is not null)
                    {
                        Refuse(worn.IsNull ? "missing-stack" : worn.Refused!);
                        break;
                    }
                    current = worn.Stacks!;
                    results.Add(new JsonObject { ["ok"] = true, ["id"] = worn.Id ?? "" });
                    break;
                }
                case "switch":
                {
                    var id = Str(op["id"]) ?? "";
                    var at = -1;
                    for (var i = 0; i < current.Count; i++)
                        if (current[i] is JsonObject s && Str(s["id"]) == id) { at = i; break; }
                    if (at < 0) { Refuse("missing-stack"); break; }
                    var stack = (JsonObject)current[at]!;
                    var itemRef = Str(stack["item"]);
                    var known = !string.IsNullOrEmpty(itemRef) ? rules?.ItemOf(itemRef!) : null;
                    double qty = TryNum(stack["quantity"], out var q) ? q : 1;
                    if (string.IsNullOrEmpty(itemRef) || known?.Toggle is null || qty != 1) { Refuse("refused"); break; }
                    var mapped = new JsonArray();
                    for (var i = 0; i < current.Count; i++)
                    {
                        if (i == at && current[i] is JsonObject s)
                        {
                            var rest = CloneObj(s);
                            rest.Remove("on");
                            if (Truthy(op["on"])) rest["on"] = true;
                            mapped.Add(rest);
                        }
                        else mapped.Add(Clone(current[i]));
                    }
                    current = mapped;
                    results.Add(new JsonObject { ["ok"] = true, ["id"] = id });
                    break;
                }
                case "form":
                {
                    var id = Str(op["id"]) ?? "";
                    var at = -1;
                    for (var i = 0; i < current.Count; i++)
                        if (current[i] is JsonObject s && Str(s["id"]) == id) { at = i; break; }
                    if (at < 0) { Refuse("missing-stack"); break; }
                    var stack = (JsonObject)current[at]!;
                    var itemRef = Str(stack["item"]);
                    var forms = !string.IsNullOrEmpty(itemRef) ? rules?.ItemOf(itemRef!)?.Forms : null;
                    double formValue = TryNum(op["form"], out var fv) ? fv : 0;
                    double qty = TryNum(stack["quantity"], out var q) ? q : 1;
                    if (forms is null || formValue >= forms.Count || qty != 1) { Refuse("refused"); break; }
                    var mapped = new JsonArray();
                    for (var i = 0; i < current.Count; i++)
                    {
                        if (i == at && current[i] is JsonObject s)
                        {
                            var rest = CloneObj(s);
                            rest.Remove("form");
                            if (formValue != 0) rest["form"] = formValue;
                            mapped.Add(rest);
                        }
                        else mapped.Add(Clone(current[i]));
                    }
                    current = mapped;
                    results.Add(new JsonObject { ["ok"] = true, ["id"] = id });
                    break;
                }
            }
        }
        return new InventoryOpsOutcome
        {
            Stacks = InventoryRulesCore.ReleaseGameInventoryUnmetBindings(current, rules),
            Results = results,
            Journal = journal,
        };
    }

    static string? NullableHolderString(JsonObject op, string key) =>
        Str(op[key]);

    public static JsonArray FollowGameInventoryDetails(JsonNode? detailed, JsonArray before, JsonArray after)
    {
        var source = detailed as JsonArray ?? new JsonArray();
        var items = source.Select(n => (JsonNode?)Clone(n)).ToList();
        static Dictionary<string, (double Quantity, string Label, string Own)> OwnItems(JsonArray stacks)
        {
            var lines = new Dictionary<string, (double Quantity, string Label, string Own)>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var node in stacks)
            {
                if (node is not JsonObject stack) continue;
                if (InventoryCore.GameInventoryBagKey(NullableHolder(stack)) != "") continue;
                var item = InventoryCore.GameInventoryItemId(stack);
                double qty = TryNum(stack["quantity"], out var q) ? q : 1;
                if (lines.TryGetValue(item, out var line))
                    lines[item] = (line.Quantity + qty, line.Label, line.Own);
                else
                {
                    lines[item] = (qty, InventoryCore.GameInventoryStackLabel(stack) ?? "", Str(stack["name"]) ?? "");
                    order.Add(item);
                }
            }
            var ordered = new Dictionary<string, (double Quantity, string Label, string Own)>(StringComparer.Ordinal);
            foreach (var key in order) ordered[key] = lines[key];
            return ordered;
        }
        var was = OwnItems(before);
        var now = OwnItems(after);
        var ownedBy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in was) ownedBy[InventoryCore.GameInventoryNameKey(pair.Value.Own)] = pair.Key;
        foreach (var pair in now) ownedBy[InventoryCore.GameInventoryNameKey(pair.Value.Own)] = pair.Key;
        var union = new List<string>();
        var seenItems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in was.Keys.Concat(now.Keys))
            if (seenItems.Add(key)) union.Add(key);
        foreach (var item in union)
        {
            was.TryGetValue(item, out var then);
            now.TryGetValue(item, out var current);
            var hasThen = was.ContainsKey(item);
            var hasNow = now.ContainsKey(item);
            double diff = (hasNow ? current.Quantity : 0) - (hasThen ? then.Quantity : 0);
            var thenLabel = hasThen ? then.Label : null;
            var nowLabel = hasNow ? current.Label : null;
            if (diff == 0 && thenLabel == nowLabel) continue;
            var names = new List<string>();
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in new[] { thenLabel, hasThen ? then.Own : null, nowLabel, hasNow ? current.Own : null })
            {
                var key = name is not null ? InventoryCore.GameInventoryNameKey(name) : "";
                if (key.Length == 0) continue;
                var owner = ownedBy.TryGetValue(key, out var o) ? o : item;
                if (owner == item && seenNames.Add(key)) names.Add(key);
            }
            var finds = new List<Func<JsonObject, bool>>
            {
                entry => Truthy(entry["item"]) != false && Str(entry["item"]) == item,
            };
            foreach (var key in names)
                finds.Add(entry => !entry.ContainsKey("item") || entry["item"] is null
                    ? InventoryCore.GameInventoryNameKey(Str(entry["name"]) ?? "") == key : false);
            var shown = hasNow ? nowLabel : null;
            if (diff >= 0)
            {
                var index = -1;
                foreach (var find in finds)
                {
                    for (var i = 0; i < items.Count; i++)
                        if (items[i] is JsonObject entry && find(entry)) { index = i; break; }
                    if (index >= 0) break;
                }
                if (index >= 0)
                {
                    var entry = (JsonObject)items[index]!;
                    var updated = CloneObj(entry);
                    updated["item"] = Clone(JsonValue.Create(item));
                    updated["name"] = Clone(JsonValue.Create(shown ?? Str(entry["name"]) ?? ""));
                    double entryQty = TryNum(entry["quantity"], out var eq) ? eq : 0;
                    updated["quantity"] = entryQty + diff;
                    items[index] = updated;
                }
                else if (diff > 0)
                {
                    items.Add(new JsonObject
                    {
                        ["item"] = item,
                        ["name"] = shown ?? "",
                        ["description"] = "",
                        ["quantity"] = diff,
                        ["location"] = "on_person",
                    });
                }
                continue;
            }
            double left = -diff;
            var takeAt = new Dictionary<int, double>();
            foreach (var drains in finds)
            {
                for (var index = 0; index < items.Count; index++)
                {
                    if (left < 1 || takeAt.ContainsKey(index) || items[index] is not JsonObject entry || !drains(entry)) continue;
                    double qty = TryNum(entry["quantity"], out var eq) ? eq : 0;
                    var take = Math.Min(left, qty);
                    left -= take;
                    takeAt[index] = take;
                }
            }
            var nextItems = new List<JsonNode?>();
            for (var index = 0; index < items.Count; index++)
            {
                if (!takeAt.TryGetValue(index, out var take) || items[index] is not JsonObject entry)
                {
                    nextItems.Add(items[index]);
                    continue;
                }
                double qty = TryNum(entry["quantity"], out var eq) ? eq : 0;
                var rest = qty - take;
                if (rest > 0)
                {
                    var updated = CloneObj(entry);
                    updated["item"] = Clone(JsonValue.Create(item));
                    updated["name"] = Clone(JsonValue.Create(shown ?? Str(entry["name"]) ?? ""));
                    updated["quantity"] = rest;
                    nextItems.Add(updated);
                }
            }
            items = nextItems;
        }
        var unchanged = items.Count == source.Count;
        if (unchanged)
            for (var i = 0; i < items.Count; i++)
                if (JsJson.Stringify(items[i]) != JsJson.Stringify(source[i])) { unchanged = false; break; }
        if (unchanged) return source;
        return new JsonArray(items.Select(n => n is null ? null : Clone(n)).ToArray());
    }

    public static WarehouseMoveOutcome WarehouseMove(JsonArray stacks, WarehouseMoveInput input, InventoryItemRules? rules = null)
    {
        var holder = EconomyMarketCore.WarehouseHolderFor(input.PlaceId);
        if (holder is null) return new WarehouseMoveOutcome { Ok = false, Reason = "unknown_place" };
        var stack = stacks.OfType<JsonObject>().FirstOrDefault(s => Str(s["id"]) == input.StackId);
        if (stack is null) return new WarehouseMoveOutcome { Ok = false, Reason = "unknown_stack" };
        var warehouseKey = InventoryCore.GameInventoryBagKey(holder);
        var sourceHolder = NullableHolder(stack);
        var sourceKey = InventoryCore.GameInventoryBagKey(sourceHolder);
        var sourceInWarehouse = EconomyMarketCore.IsWarehouseHolder(sourceHolder)
            && (sourceHolder!.Trim().ToLowerInvariant() == holder.Trim().ToLowerInvariant() || sourceKey == warehouseKey);
        double stackQty = TryNum(stack["quantity"], out var sq) ? sq : 1;
        double count = input.Count is null ? stackQty : double.IsFinite(input.Count.Value) ? Math.Floor(input.Count.Value) : double.NaN;
        if (!double.IsFinite(count) || count < 1 || count > stackQty)
            return new WarehouseMoveOutcome { Ok = false, Reason = "invalid_count" };
        if (input.Direction == "deposit")
        {
            if (EconomyMarketCore.IsWarehouseHolder(sourceHolder))
                return new WarehouseMoveOutcome { Ok = false, Reason = "already_stored" };
            if (sourceHolder is not null && sourceHolder.StartsWith("transfer:", StringComparison.Ordinal))
                return new WarehouseMoveOutcome { Ok = false, Reason = "refused" };
        }
        else
        {
            if (!sourceInWarehouse) return new WarehouseMoveOutcome { Ok = false, Reason = "not_stored" };
            if (EconomyMarketCore.IsWarehouseHolder(input.To)) return new WarehouseMoveOutcome { Ok = false, Reason = "refused" };
        }
        var to = input.Direction == "deposit"
            ? holder
            : !string.IsNullOrEmpty(input.To) ? InventoryCore.CleanGameInventoryHolder(input.To) : null;
        var giveOp = new JsonObject { ["op"] = "give", ["id"] = input.StackId };
        if (!string.IsNullOrEmpty(to)) giveOp["to"] = to;
        giveOp["count"] = count;
        var outcome = ApplyGameInventoryOps(stacks, new JsonArray(giveOp), null, input.Rules ?? rules);
        var result = outcome.Results.Count > 0 ? outcome.Results[0] as JsonObject : null;
        if (result is null || !Truthy(result["ok"]))
            return new WarehouseMoveOutcome { Ok = false, Reason = result is not null && result["reason"] is JsonValue rv ? Str(result["reason"]) ?? "refused" : "refused" };
        var moved = TryNum(result["count"], out var movedValue) ? movedValue : count;
        return new WarehouseMoveOutcome
        {
            Ok = true,
            Stacks = outcome.Stacks,
            Moved = moved,
            Journal = outcome.Journal,
            StackId = result["id"] is JsonValue iv && Truthy(result["id"]) ? Str(result["id"]) : null,
        };
    }
}
