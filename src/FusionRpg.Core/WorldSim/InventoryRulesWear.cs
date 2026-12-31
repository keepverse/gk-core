using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.WorldSim;

public sealed class WearOutcome
{
    public JsonArray? Stacks { get; init; }
    public string? Id { get; init; }
    public string? Refused { get; init; }
    public bool IsNull { get; init; }
    public static WearOutcome Ok(JsonArray stacks, string id) => new() { Stacks = stacks, Id = id };
    public static WearOutcome Refusal(string refused) => new() { Refused = refused };
    public static WearOutcome Null => new() { IsNull = true };
}

public sealed record RenameResult(JsonArray Stacks, string Id);
public sealed record DrawPlanResult(bool IsStow, List<int> Stow, List<int> BlockedBy);
public sealed record DrawRefusalResult(string Refused, List<string>? By);
public sealed class DrawStackOutcome
{
    public JsonArray? Stacks { get; init; }
    public string? Id { get; init; }
    public List<string>? Stowed { get; init; }
    public DrawRefusalResult? Refusal { get; init; }
    public static DrawStackOutcome Ok(JsonArray stacks, string id, List<string> stowed) => new() { Stacks = stacks, Id = id, Stowed = stowed };
    public static DrawStackOutcome Refuse(DrawRefusalResult refusal) => new() { Refusal = refusal };
}
public sealed class DrawFightOutcome
{
    public JsonArray Stacks { get; init; } = new();
    public List<string> Stowed { get; init; } = new();
    public DrawRefusalResult? Refusal { get; init; }
}

/// <summary>
/// Wear/draw/quantity/split/merge/rename/carry inventory mutators from snapshot
/// <c>game-inventory-stacks.ts</c> lines 1614–2244 (W8 T8.4-6c-3).
/// </summary>
public static partial class InventoryRulesCore
{
    static JsonArray CloneArr(JsonArray arr) => (JsonArray)JsonNode.Parse(arr.ToJsonString())!;

    sealed class DrawHeld
    {
        public Dictionary<string, double> Slots = new(StringComparer.Ordinal);
        public double Quantity;
        public bool Worn;
        public bool DrawOnUse;
        public bool Kept;
    }

    static (bool Equipped, bool Bound) WearNeedsNoDraw(InventoryItemRule item)
    {
        var takes = item.Slots.Values.Any(count => count > 0);
        return (takes, item.Binds is not null);
    }

    static bool BindingNeedsMet(JsonArray stacks, JsonObject stack, InventoryItemRules? rules)
    {
        var itemRef = Str(stack["item"]);
        var needs = !string.IsNullOrEmpty(itemRef) ? rules?.ItemOf(itemRef!)?.Binds?.NeedsWorn : null;
        if (needs is null || needs.Count == 0) return true;
        var bag = InventoryCore.GameInventoryBagKey(Holder(stack));
        foreach (var group in needs)
        {
            var met = false;
            foreach (var node in stacks)
            {
                if (node is not JsonObject other || ReferenceEquals(other, stack)) continue;
                var otherItem = Str(other["item"]);
                if (string.IsNullOrEmpty(otherItem) || !group.AnyOf.Contains(otherItem!)) continue;
                if (InventoryCore.GameInventoryBagKey(Holder(other)) != bag) continue;
                var known = rules?.ItemOf(otherItem!);
                var wears = known is not null ? WearNeedsNoDraw(known) : (Equipped: false, Bound: false);
                if ((wears.Equipped || wears.Bound) && GameInventoryWearMet(other, wears)) { met = true; break; }
            }
            if (!met) return false;
        }
        return true;
    }

    public static JsonArray ReleaseGameInventoryUnmetBindings(JsonArray stacks, InventoryItemRules? rules)
    {
        var current = new JsonArray(stacks.Select(n => (JsonNode?)Clone(n)).ToArray());
        while (true)
        {
            var at = -1;
            for (var i = 0; i < current.Count; i++)
            {
                if (current[i] is JsonObject stack && Truthy(stack["bound"])
                    && !KeptByCurse(stack, rules) && !BindingNeedsMet(current, stack, rules))
                { at = i; break; }
            }
            if (at < 0) return current;
            var next = new JsonArray();
            for (var i = 0; i < current.Count; i++)
            {
                if (i == at && current[i] is JsonObject stack)
                {
                    var copy = CloneObj(stack);
                    copy.Remove("bound");
                    next.Add(copy);
                }
                else next.Add(Clone(current[i]));
            }
            current = next;
        }
    }

    public static string? GameInventoryGiveRefusal(
        JsonArray stacks, JsonObject stack, string? to, double amount, InventoryItemRules? rules)
    {
        if (KeptByCurse(stack, rules)) return "cursed";
        if (PastLimit(stacks, InventoryCore.CleanGameInventoryHolder(to), WeightOf(stack, rules) * amount, rules))
            return "too-heavy";
        return null;
    }

    public static bool GameInventoryOverloads(JsonArray stacks, JsonObject stack, double amount, InventoryItemRules? rules) =>
        PastLimit(stacks, Holder(stack), WeightOf(stack, rules) * amount, rules);

    public static WearOutcome WearGameInventoryStack(
        JsonArray stacks, string id, string wear, Func<string>? newId = null, InventoryItemRules? rules = null)
    {
        var index = -1;
        for (var i = 0; i < stacks.Count; i++)
            if (stacks[i] is JsonObject s && Str(s["id"]) == id) { index = i; break; }
        if (index < 0) return WearOutcome.Null;
        var current = stacks;
        if (wear == "bind" && current[index] is JsonObject pre && Truthy(pre["truly"]))
            current = RevealGameInventoryFake(current, id, rules);
        var stack = (JsonObject)current[index]!;
        var flag = wear == "equip" || wear == "unequip" ? "equipped" : "bound";
        if (wear == "unequip" || wear == "unbind")
        {
            if (!Truthy(stack[flag])) return WearOutcome.Ok(CloneArr(current), id);
            if (KeptByCurse(stack, rules)) return WearOutcome.Refusal("cursed");
            var mapped = new JsonArray();
            for (var i = 0; i < current.Count; i++)
            {
                if (i == index && current[i] is JsonObject s)
                {
                    var rest = CloneObj(s);
                    rest.Remove(flag);
                    mapped.Add(rest);
                }
                else mapped.Add(Clone(current[i]));
            }
            return WearOutcome.Ok(ReleaseGameInventoryUnmetBindings(mapped, rules), id);
        }
        if (Truthy(stack[flag])) return WearOutcome.Ok(CloneArr(current), id);
        var itemRef = Str(stack["item"]);
        var known = !string.IsNullOrEmpty(itemRef) ? rules?.ItemOf(itemRef!) : null;
        if (flag == "equipped")
        {
            var takes = known?.Slots.Where(pair => pair.Value > 0).ToList() ?? new List<KeyValuePair<string, double>>();
            if (takes.Count == 0) return WearOutcome.Refusal("not-wearable");
            var used = GameInventorySlotsUsed(current, Holder(stack), rules);
            foreach (var (slot, count) in takes)
            {
                var has = rules?.Slots?.FirstOrDefault(def => def.Id == slot)?.Count ?? 0;
                double currentUsed = used[slot] is JsonValue uv && uv.TryGetValue<double>(out var d) ? d : 0;
                if (currentUsed + count > has) return WearOutcome.Refusal("no-slot");
            }
        }
        else
        {
            if (known?.Binds is null) return WearOutcome.Refusal("not-bindable");
            if (!BindingNeedsMet(current, stack, rules)) return WearOutcome.Refusal("needs-worn");
            var max = rules?.BearerFor(Holder(stack)).BindingMax;
            if (max is double maxValue && GameInventoryBoundCount(current, Holder(stack)) + 1 > maxValue)
                return WearOutcome.Refusal("binding-full");
        }
        var makeId = newId ?? (() => InventoryCore.NextGameInventoryStackId(current));
        double quantity = TryNum(stack["quantity"], out var q) ? q : 1;
        if (quantity == 1)
        {
            var output = new JsonArray();
            for (var i = 0; i < current.Count; i++)
            {
                if (i == index && current[i] is JsonObject s)
                {
                    var copy = CloneObj(s);
                    copy[flag] = true;
                    output.Add(copy);
                }
                else output.Add(Clone(current[i]));
            }
            return WearOutcome.Ok(output, id);
        }
        var plainStack = CloneObj(stack);
        plainStack.Remove("condition");
        plainStack.Remove("conditionMax");
        plainStack.Remove("broken");
        var one = CloneObj(plainStack);
        var newStackId = makeId();
        one["id"] = newStackId;
        one["quantity"] = 1;
        one[flag] = true;
        var remainder = CloneObj(plainStack);
        remainder["quantity"] = quantity - 1;
        var result = new JsonArray();
        for (var i = 0; i < current.Count; i++)
        {
            if (i == index)
            {
                result.Add(remainder);
                result.Add(one);
            }
            else result.Add(Clone(current[i]));
        }
        return WearOutcome.Ok(result, newStackId);
    }

    static (List<JsonObject> Mine, List<DrawHeld> Held) DrawHeldFor(
        JsonArray stacks, string? holder, InventoryItemRules rules)
    {
        var mine = new List<JsonObject>();
        var held = new List<DrawHeld>();
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack || !InBag(stack, holder)) continue;
            var itemRef = Str(stack["item"]);
            if (string.IsNullOrEmpty(itemRef)) continue;
            var known = rules.ItemOf(itemRef!);
            mine.Add(stack);
            var slots = Truthy(stack["on"]) && known?.Toggle?.FreesSlots == true
                ? new Dictionary<string, double>(StringComparer.Ordinal)
                : new Dictionary<string, double>(known?.Slots ?? new Dictionary<string, double>(), StringComparer.Ordinal);
            held.Add(new DrawHeld
            {
                Slots = slots,
                Quantity = TryNum(stack["quantity"], out var q) ? q : 1,
                Worn = Truthy(stack["equipped"]),
                DrawOnUse = known?.DrawOnUse == true,
                Kept = Truthy(stack["bound"]) && known?.Binds?.Cursed == true,
            });
        }
        return (mine, held);
    }

    static IEnumerable<List<int>> SubsetsOf(List<int> from, int size)
    {
        if (size == 0) { yield return new List<int>(); yield break; }
        if (from.Count < size) yield break;
        var first = from[0];
        var rest = from.Skip(1).ToList();
        foreach (var tail in SubsetsOf(rest, size - 1))
        {
            var item = new List<int> { first };
            item.AddRange(tail);
            yield return item;
        }
        foreach (var tail in SubsetsOf(rest, size)) yield return tail;
    }

    public static DrawPlanResult GameInventoryDrawPlan(
        IReadOnlyList<JsonObject> heldJson, int index, IReadOnlyDictionary<string, double> slotCounts)
    {
        var held = heldJson.Select(ParseHeld).ToList();
        return DrawPlan(held, index, new Dictionary<string, double>(slotCounts, StringComparer.Ordinal));
    }

    static DrawHeld ParseHeld(JsonObject one)
    {
        var slots = new Dictionary<string, double>(StringComparer.Ordinal);
        if (one["slots"] is JsonObject slotsObj)
            foreach (var pair in slotsObj)
                if (TryNum(pair.Value, out var n)) slots[pair.Key] = n;
        return new DrawHeld
        {
            Slots = slots,
            Quantity = TryNum(one["quantity"], out var q) ? q : 1,
            Worn = Truthy(one["worn"]),
            DrawOnUse = Truthy(one["drawOnUse"]),
            Kept = Truthy(one["kept"]),
        };
    }

    static DrawPlanResult DrawPlan(List<DrawHeld> held, int index, Dictionary<string, double> slotCounts)
    {
        if (index < 0 || index >= held.Count || held[index].Worn) return new DrawPlanResult(true, new List<int>(), new List<int>());
        var own = held[index];
        var needs = own.Slots.Where(pair => pair.Value > 0).ToList();
        var used = new Dictionary<string, double>(StringComparer.Ordinal);
        for (var at = 0; at < held.Count; at++)
        {
            if (!held[at].Worn || at == index) continue;
            foreach (var (slot, count) in held[at].Slots)
                used[slot] = (used.TryGetValue(slot, out var cur) ? cur : 0d) + count * held[at].Quantity;
        }
        bool AnyShort(HashSet<int> freed)
        {
            foreach (var (slot, count) in needs)
            {
                double taken = used.TryGetValue(slot, out var current) ? current : 0d;
                foreach (var at in freed)
                    taken -= held[at].Slots.TryGetValue(slot, out var slotsCount) ? slotsCount * held[at].Quantity : 0;
                if (taken + count > (slotCounts.TryGetValue(slot, out var cap) ? cap : 0d)) return true;
            }
            return false;
        }
        if (!AnyShort(new HashSet<int>())) return new DrawPlanResult(true, new List<int>(), new List<int>());
        bool InTheWay(int at) =>
            at != index && held[at].Worn && needs.Any(pair => held[at].Slots.TryGetValue(pair.Key, out var c) && c > 0);
        var may = new List<int>();
        for (var at = 0; at < held.Count; at++)
            if (InTheWay(at) && held[at].DrawOnUse && !held[at].Kept) may.Add(at);
        var pick = may.Take(12).ToList();
        for (var size = 1; size <= pick.Count; size++)
            foreach (var subset in SubsetsOf(pick, size))
                if (!AnyShort(new HashSet<int>(subset)))
                    return new DrawPlanResult(true, subset, new List<int>());
        var blocked = new List<int>();
        for (var at = 0; at < held.Count; at++)
            if (InTheWay(at) && (!held[at].DrawOnUse || held[at].Kept)) blocked.Add(at);
        return new DrawPlanResult(false, new List<int>(), blocked);
    }

    static Dictionary<string, double> SlotCounts(InventoryItemRules rules)
    {
        var counts = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var slot in rules.Slots ?? new List<InventorySlotDef>()) counts[slot.Id] = slot.Count;
        return counts;
    }

    public static DrawRefusalResult? GameInventoryDrawRefusal(
        JsonArray stacks, JsonObject stack, InventoryItemRules? rules)
    {
        var itemRef = Str(stack["item"]);
        var known = !string.IsNullOrEmpty(itemRef) ? rules?.ItemOf(itemRef!) : null;
        if (rules is null || known?.DrawOnUse != true || Truthy(stack["equipped"])) return null;
        var (mine, held) = DrawHeldFor(stacks, Holder(stack), rules);
        var at = mine.FindIndex(each => Str(each["id"]) == Str(stack["id"]));
        if (at < 0) return null;
        var heldCopy = held.Select((one, i) => i == at ? new DrawHeld { Slots = one.Slots, Quantity = 1, Worn = one.Worn, DrawOnUse = one.DrawOnUse, Kept = one.Kept } : one).ToList();
        var plan = DrawPlan(heldCopy, at, SlotCounts(rules));
        if (plan.IsStow) return null;
        if (plan.BlockedBy.Count > 0)
        {
            var by = plan.BlockedBy.Select(i => InventoryCore.GameInventoryStackLabel(mine[i]) ?? "").ToList();
            return new DrawRefusalResult("hands-full", by);
        }
        return new DrawRefusalResult("no-slot", null);
    }

    public static DrawStackOutcome DrawGameInventoryStack(
        JsonArray stacks, string id, InventoryItemRules? rules, Func<string>? newId = null)
    {
        var stack = stacks.OfType<JsonObject>().FirstOrDefault(each => Str(each["id"]) == id);
        if (stack is null) return new DrawStackOutcome { Refusal = null, Stacks = null };
        var itemRef = Str(stack["item"]);
        var known = !string.IsNullOrEmpty(itemRef) ? rules?.ItemOf(itemRef!) : null;
        if (rules is null || known?.DrawOnUse != true || Truthy(stack["equipped"]))
            return DrawStackOutcome.Ok(CloneArr(stacks), id, new List<string>());
        var refusal = GameInventoryDrawRefusal(stacks, stack, rules);
        if (refusal is not null) return DrawStackOutcome.Refuse(refusal);
        var (mine, held) = DrawHeldFor(stacks, Holder(stack), rules);
        var at = mine.FindIndex(each => Str(each["id"]) == id);
        var heldCopy = held.Select((one, i) => i == at ? new DrawHeld { Slots = one.Slots, Quantity = 1, Worn = one.Worn, DrawOnUse = one.DrawOnUse, Kept = one.Kept } : one).ToList();
        var plan = DrawPlan(heldCopy, at, SlotCounts(rules));
        var stow = new HashSet<string>(plan.IsStow ? plan.Stow.Select(i => Str(mine[i]["id"]) ?? "") : Enumerable.Empty<string>());
        var stowed = mine.Where(each => stow.Contains(Str(each["id"]) ?? ""))
            .Select(each => InventoryCore.GameInventoryStackLabel(each) ?? "").ToList();
        var away = new JsonArray();
        foreach (var node in stacks)
        {
            if (node is JsonObject s && stow.Contains(Str(s["id"]) ?? ""))
            {
                var rest = CloneObj(s);
                rest.Remove("equipped");
                away.Add(rest);
            }
            else away.Add(Clone(node));
        }
        away = ReleaseGameInventoryUnmetBindings(away, rules);
        var worn = WearGameInventoryStack(away, id, "equip", newId, rules);
        if (worn.IsNull || worn.Refused is not null) return DrawStackOutcome.Refuse(new DrawRefusalResult("no-slot", null));
        return DrawStackOutcome.Ok(worn.Stacks!, worn.Id!, stowed);
    }

    public static DrawFightOutcome DrawGameInventoryFightItem(JsonArray stacks, string name, InventoryItemRules? rules)
    {
        var found = StacksNamedWithIndex(stacks, name).Select(x => x.Stack)
            .Where(stack => !KeptByCurse(stack, rules) && GameInventoryUsableStack(stack, rules)).ToList();
        var draws = found.Where(stack =>
        {
            var itemRef = Str(stack["item"]);
            return !string.IsNullOrEmpty(itemRef) && rules?.ItemOf(itemRef!)?.DrawOnUse == true;
        }).ToList();
        if (draws.Count == 0 || draws.Any(stack => Truthy(stack["equipped"])))
            return new DrawFightOutcome { Stacks = CloneArr(stacks), Stowed = new List<string>() };
        DrawRefusalResult? firstRefusal = null;
        foreach (var stack in draws)
        {
            var drawn = DrawGameInventoryStack(stacks, Str(stack["id"]) ?? "", rules);
            if (drawn.Stacks is null && drawn.Refusal is null) continue;
            if (drawn.Refusal is null && drawn.Stacks is not null)
                return new DrawFightOutcome { Stacks = drawn.Stacks, Stowed = drawn.Stowed ?? new List<string>() };
            firstRefusal ??= drawn.Refusal;
        }
        return new DrawFightOutcome { Stacks = CloneArr(stacks), Refusal = firstRefusal ?? new DrawRefusalResult("no-slot", null) };
    }

    public static JsonArray SwapGameInventoryStacks(JsonArray stacks, string firstId, string secondId)
    {
        var first = -1; var second = -1;
        for (var i = 0; i < stacks.Count; i++)
        {
            if (stacks[i] is not JsonObject s) continue;
            if (Str(s["id"]) == firstId) first = i;
            if (Str(s["id"]) == secondId) second = i;
        }
        if (first < 0 || second < 0 || first == second) return CloneArr(stacks);
        var next = CloneArr(stacks);
        var firstNode = Clone(next[first]);
        var secondNode = Clone(next[second]);
        next[first] = secondNode;
        next[second] = firstNode;
        return next;
    }

    static double ClampQuantity(double quantity) =>
        Math.Max(0, Math.Min(InventoryCore.GameInventoryMaxQuantity, Math.Floor(quantity)));

    public static JsonArray SetGameInventoryStackQuantity(
        JsonArray stacks, string id, double quantity, Func<string>? newId = null, InventoryItemRules? rules = null)
    {
        var index = -1;
        for (var i = 0; i < stacks.Count; i++)
            if (stacks[i] is JsonObject s && Str(s["id"]) == id) { index = i; break; }
        if (index < 0 || !double.IsFinite(quantity)) return CloneArr(stacks);
        var stack = (JsonObject)stacks[index]!;
        var next = ClampQuantity(quantity);
        double stackQty = TryNum(stack["quantity"], out var q) ? q : 1;
        if (next == stackQty) return CloneArr(stacks);
        if (next < stackQty && KeptByCurse(stack, rules)) return CloneArr(stacks);
        if (next == 0)
        {
            var filtered = new JsonArray();
            for (var i = 0; i < stacks.Count; i++)
                if (i != index) filtered.Add(Clone(stacks[i]));
            return filtered;
        }
        var single = IsWorn(stack) || Truthy(stack["on"]);
        if (next > 1 && HasItemConditionFields(stack)) return CloneArr(stacks);
        var itemId = InventoryCore.GameInventoryItemId(stack);
        var limit = single ? 1 : StackLimit(itemId, rules);
        if (next <= limit)
        {
            var mapped = new JsonArray();
            for (var i = 0; i < stacks.Count; i++)
            {
                if (i == index) { var copy = CloneObj(stack); copy["quantity"] = next; mapped.Add(copy); }
                else mapped.Add(Clone(stacks[i]));
            }
            return mapped;
        }
        var beside = single ? StackLimit(itemId, rules) : limit;
        if (Math.Ceiling((next - limit) / beside) > InventoryCore.GameInventoryMaxNewStacks) return CloneArr(stacks);
        var off = Unworn(stack);
        foreach (var field in new[] { "on", "loaded", "charges", "corroded", "absorbedEver", "callRoll", "form", "usesLeft", "waits", "storedEntries", "condition", "conditionMax", "broken" })
            off.Remove(field);
        var rest = new List<JsonObject>();
        var makeId = newId ?? (() => InventoryCore.NextGameInventoryStackId(stacks));
        for (double left = next - limit; left > 0; left -= beside)
        {
            var fresh = CloneObj(off);
            fresh["id"] = makeId();
            fresh["quantity"] = Math.Min(left, beside);
            rest.Add(fresh);
        }
        var output = new JsonArray();
        for (var i = 0; i < stacks.Count; i++)
        {
            if (i != index) { output.Add(Clone(stacks[i])); continue; }
            var first = CloneObj(stack);
            first["quantity"] = limit;
            output.Add(first);
            foreach (var item in rest) output.Add(item);
        }
        return output;
    }

    public static JsonArray SplitGameInventoryStack(JsonArray stacks, string id, double size, Func<string>? newId = null)
    {
        var index = -1;
        for (var i = 0; i < stacks.Count; i++)
            if (stacks[i] is JsonObject s && Str(s["id"]) == id) { index = i; break; }
        if (index < 0 || !double.IsFinite(size) || size != Math.Floor(size)) return CloneArr(stacks);
        var stack = (JsonObject)stacks[index]!;
        double qty = TryNum(stack["quantity"], out var q) ? q : 1;
        if (HasItemConditionFields(stack) || size < 1 || size >= qty) return CloneArr(stacks);
        var makeId = newId ?? (() => InventoryCore.NextGameInventoryStackId(stacks));
        var output = new JsonArray();
        for (var i = 0; i < stacks.Count; i++)
        {
            if (i != index) { output.Add(Clone(stacks[i])); continue; }
            var first = CloneObj(stack);
            first["quantity"] = qty - size;
            output.Add(first);
            var second = CloneObj(stack);
            second["id"] = makeId();
            second["quantity"] = size;
            output.Add(second);
        }
        return output;
    }

    static double MergeAmount(JsonObject from, JsonObject into, InventoryItemRules? rules)
    {
        if (Str(from["id"]) == Str(into["id"]) || InventoryCore.GameInventoryStackKind(from) != InventoryCore.GameInventoryStackKind(into))
            return 0;
        if (IsWorn(from) || IsWorn(into)) return 0;
        if (IsMustVanish(from) || IsMustVanish(into)) return 0;
        if (HasItemConditionFields(from) || HasItemConditionFields(into)) return 0;
        double fromQty = TryNum(from["quantity"], out var fq) ? fq : 1;
        double intoQty = TryNum(into["quantity"], out var iq) ? iq : 1;
        return Math.Max(0, Math.Min(fromQty, StackLimit(InventoryCore.GameInventoryItemId(into), rules) - intoQty));
    }

    public static bool GameInventoryMergeOverloads(
        JsonArray stacks, JsonObject from, JsonObject into, InventoryItemRules? rules) =>
        !InBag(from, Holder(into))
        && PastLimit(stacks, Holder(into), WeightOf(from, rules) * MergeAmount(from, into, rules), rules);

    public static JsonArray MergeGameInventoryStacks(
        JsonArray stacks, string fromId, string intoId, InventoryItemRules? rules = null)
    {
        var from = stacks.OfType<JsonObject>().FirstOrDefault(s => Str(s["id"]) == fromId);
        var into = stacks.OfType<JsonObject>().FirstOrDefault(s => Str(s["id"]) == intoId);
        if (from is null || into is null) return CloneArr(stacks);
        var moved = MergeAmount(from, into, rules);
        if (moved < 1 || GameInventoryMergeOverloads(stacks, from, into, rules)) return CloneArr(stacks);
        var output = new JsonArray();
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack) { output.Add(Clone(node)); continue; }
            if (Str(stack["id"]) == intoId)
            {
                var rest = CloneObj(stack);
                foreach (var field in new[] { "loaded", "charges", "corroded", "absorbedEver", "callRoll", "form", "usesLeft", "waits", "storedEntries", "on", "condition", "conditionMax", "broken" })
                    rest.Remove(field);
                double qty = TryNum(stack["quantity"], out var q) ? q : 1;
                rest["quantity"] = qty + moved;
                output.Add(rest);
            }
            else if (Str(stack["id"]) == fromId)
            {
                double qty = TryNum(stack["quantity"], out var q) ? q : 1;
                if (moved < qty)
                {
                    var copy = CloneObj(stack);
                    copy["quantity"] = qty - moved;
                    output.Add(copy);
                }
            }
            else output.Add(CloneObj(stack));
        }
        return output;
    }

    public static RenameResult? RenameGameInventoryStack(JsonArray stacks, string id, string nextName)
    {
        var cleaned = CleanName(nextName);
        if (cleaned.Length > InventoryCore.GameInventoryNameMaxLength) cleaned = cleaned[..InventoryCore.GameInventoryNameMaxLength];
        var source = stacks.OfType<JsonObject>().FirstOrDefault(stack => Str(stack["id"]) == id);
        if (source is null || cleaned.Length == 0) return null;
        var raw = CloneObj(source);
        raw["nickname"] = cleaned;
        var renamed = NormalizeStack(raw) ?? raw;
        if ((InventoryCore.GameInventoryStackLabel(renamed) ?? "") == (InventoryCore.GameInventoryStackLabel(source) ?? ""))
            return new RenameResult(stacks, id);
        var output = new JsonArray();
        foreach (var node in stacks)
        {
            if (node is JsonObject stack && Str(stack["id"]) == id) output.Add(renamed);
            else output.Add(Clone(node));
        }
        return new RenameResult(output, id);
    }

    public static JsonArray CarryGameInventory(JsonNode? gameInventory, JsonNode? detailedInventory, InventoryItemRules? rules = null)
    {
        var stacks = InventoryCore.NormalizeGameInventoryStacks(gameInventory);
        var saved = InventoryCore.NormalizeGameInventoryStacks(gameInventory);
        var held = new HashSet<string>(saved.OfType<JsonObject>().Select(InventoryCore.GameInventoryItemId), StringComparer.Ordinal);
        if (detailedInventory is not JsonArray detailed) return stacks;
        foreach (var raw in detailed)
        {
            var single = new JsonArray(raw is null ? null : Clone(raw));
            var normalized = InventoryCore.NormalizeGameInventoryStacks(single);
            if (normalized.Count == 0 || normalized[0] is not JsonObject entry) continue;
            var rawObj = raw as JsonObject;
            var itemNode = rawObj is not null && rawObj.ContainsKey("item") ? rawObj["item"] : null;
            var item = Str(itemNode);
            if (item is not null ? held.Contains(item) : GameInventoryCount(saved, Str(entry["name"]) ?? "") > 0)
                continue;
            double qty = TryNum(entry["quantity"], out var q) ? q : 1;
            var name = Str(entry["name"]) ?? "";
            var refItem = ReadItemRef(itemNode);
            var typed = refItem is not null && (rules is null || rules.ItemOf(refItem) is not null) ? refItem : null;
            if (typed is not null)
            {
                var like = new JsonObject { ["name"] = name, ["item"] = typed };
                var added = AddLike(stacks, like, qty, null, () => InventoryCore.NextGameInventoryStackId(stacks), StackLimit(typed, rules));
                if (added is not null) stacks = added.Stacks;
                continue;
            }
            var own = item is not null && item.StartsWith("plain:", StringComparison.Ordinal)
                ? item[6..].Replace("-", " ")
                : "";
            if (own.Length > 0 && InventoryCore.GameInventoryPlainItemId(own) == item
                && InventoryCore.GameInventoryPlainItemId(name) != item)
            {
                var like = new JsonObject { ["name"] = own, ["nickname"] = name };
                var added = AddLike(stacks, like, qty, null, () => InventoryCore.NextGameInventoryStackId(stacks), InventoryCore.GameInventoryMaxQuantity);
                if (added is not null) stacks = added.Stacks;
                continue;
            }
            stacks = AddToGameInventory(stacks, name, qty, null, null, rules);
        }
        return stacks;
    }

    const string ItemRefPattern = @"^(?:(?:[a-z][a-z0-9_]{0,39}\/|invented:)[a-z0-9]+(?:-[a-z0-9]+)*|coin:[a-z][a-z0-9_]{0,39})$";

    static string? ReadItemRef(JsonNode? raw)
    {
        var text = Str(raw);
        return text is not null && text.Length <= 121 && Regex.IsMatch(text, ItemRefPattern) ? text : null;
    }
}
