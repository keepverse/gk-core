using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed class InventoryConditionRule
{
    public double Max { get; set; }
    public double? Start { get; set; }
    public double? BrokenAt { get; set; }
}

public sealed class InventoryNeedsWornGroup
{
    public List<string> AnyOf { get; set; } = new();
}

public sealed class InventoryBindRule
{
    public bool Cursed { get; set; }
    public List<InventoryNeedsWornGroup> NeedsWorn { get; set; } = new();
}

public sealed class InventoryChargesBreaksOnRule
{
    public double Die { get; set; }
    public double? AtMost { get; set; }
    public double? RegainsAtLeast { get; set; }
    public double? RegainsCount { get; set; }
    public double? RegainsSides { get; set; }
    public double? RegainsFlat { get; set; }
    public string? Becomes { get; set; }
}

public sealed class InventoryChargesRule
{
    public double Cost { get; set; }
    public double Max { get; set; }
    public InventoryChargesBreaksOnRule? BreaksOn { get; set; }
}

public sealed class InventoryToggleRule
{
    public string Label { get; set; } = "";
    public bool FreesSlots { get; set; }
}

public sealed class InventoryItemRule
{
    public string Item { get; set; } = "";
    public string Name { get; set; } = "";
    public double? Stack { get; set; }
    public double? Weight { get; set; }
    public Dictionary<string, double> Slots { get; set; } = new(StringComparer.Ordinal);
    public bool DrawOnUse { get; set; }
    public InventoryBindRule? Binds { get; set; }
    public bool Service { get; set; }
    public InventoryChargesRule? Charges { get; set; }
    public InventoryToggleRule? Toggle { get; set; }
    public List<string>? Forms { get; set; }
    public InventoryConditionRule? Condition { get; set; }
}

public sealed class InventoryBearer
{
    public double? EncumberedAbove { get; set; }
    public double? Limit { get; set; }
    public double? BindingMax { get; set; }
}

public sealed class InventorySlotDef
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public double Count { get; set; }
}

public sealed class InventoryItemRules
{
    public List<InventoryItemRule> Items { get; set; } = new();
    public HashSet<string>? HiddenItems { get; set; }
    public string PlainMode { get; set; } = "allow";
    public bool HasBearer { get; set; } = true;
    public List<InventorySlotDef>? Slots { get; set; }
    public Dictionary<string, InventoryBearer> Bearers { get; set; } = new(StringComparer.Ordinal);
    public string? WeightUnit { get; set; }
    public string Actor { get; set; } = "player";
    public HashSet<string>? SourcedOnly { get; set; }

    static string NameKey(string name) => InventoryCore.GameInventoryNameKey(name);

    public InventoryItemRule? ItemOf(string item) =>
        Items.FirstOrDefault(rule => string.Equals(rule.Item, item, StringComparison.Ordinal));

    public InventoryItemRule? ItemNamed(string name)
    {
        var key = NameKey(name);
        return Items.FirstOrDefault(rule => NameKey(rule.Name) == key);
    }

    public bool Offers(string item) =>
        Items.Any(rule => rule.Item == item) && (HiddenItems is null || !HiddenItems.Contains(item));

    public InventoryBearer BearerFor(string? holder) =>
        Bearers.TryGetValue(holder ?? "", out var bearer) ? bearer : new InventoryBearer();
}

/// <summary>
/// Rules-aware inventory helpers from snapshot <c>game-inventory-stacks.ts</c>
/// (W8 T8.4-6c-1): load/slots/bearer status, item-name resolution, fake reveal,
/// totals/fight lines/effects, bags, counts and inspection marks. Mutation ops stay
/// for T8.4-6c-2/c-3; rules model is plain data (host loads ruleset content).
/// </summary>
public static partial class InventoryRulesCore
{
    const double LoadSlack = 1e-9;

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

    static string CleanName(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name.Trim(), @"\s+", " ");

    public static string CleanNameValue(string name) => CleanName(name);

    static string? Holder(JsonObject stack) =>
        stack.ContainsKey("holder") && stack["holder"] is not null && Truthy(stack["holder"]) ? Str(stack["holder"]) : null;

    static bool InBag(JsonObject stack, string? holder) =>
        InventoryCore.GameInventoryBagKey(Holder(stack)) == InventoryCore.GameInventoryBagKey(holder);

    static double StackLimit(string item, InventoryItemRules? rules) =>
        Math.Min(InventoryCore.GameInventoryMaxQuantity, rules?.ItemOf(item)?.Stack ?? InventoryCore.GameInventoryMaxQuantity);

    public static double StackLimitOf(string item, InventoryItemRules? rules) => StackLimit(item, rules);

    static double WeightOf(JsonObject stack, InventoryItemRules? rules)
    {
        var item = Str(stack["item"]);
        return !string.IsNullOrEmpty(item) ? rules?.ItemOf(item)?.Weight ?? 0 : 0;
    }

    public static double GameInventoryLoad(JsonArray stacks, string? holder, InventoryItemRules? rules)
    {
        double load = 0;
        foreach (var node in stacks)
            if (node is JsonObject stack && InBag(stack, holder))
                load += WeightOf(stack, rules) * (TryNum(stack["quantity"], out var q) ? q : 1);
        return load;
    }

    static bool PastLimit(JsonArray stacks, string? holder, double weight, InventoryItemRules? rules)
    {
        if (weight <= 0) return false;
        var limit = rules?.BearerFor(holder).Limit;
        return limit is double l && GameInventoryLoad(stacks, holder, rules) + weight > l + LoadSlack;
    }

    public static bool GameInventoryOverLimit(double load, double? limit) =>
        limit is double l && load > l + LoadSlack;

    static double JsRound(double value) => Math.Floor(value + 0.5);

    public static string GameInventoryWeightText(double value, string? unit = null)
    {
        var shown = JsJson.NumberToString(JsRound(value * 100) / 100);
        return string.IsNullOrEmpty(unit) ? shown : shown + " " + unit;
    }

    public static JsonObject GameInventorySlotsUsed(JsonArray stacks, string? holder, InventoryItemRules? rules)
    {
        var used = new JsonObject();
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack) continue;
            if (!Truthy(stack["equipped"]) || !InBag(stack, holder)) continue;
            var item = Str(stack["item"]);
            if (string.IsNullOrEmpty(item)) continue;
            var known = rules?.ItemOf(item);
            if (Truthy(stack["on"]) && known?.Toggle?.FreesSlots == true) continue;
            double quantity = TryNum(stack["quantity"], out var q) ? q : 1;
            foreach (var pair in known?.Slots ?? new Dictionary<string, double>())
            {
                double current = used[pair.Key] is JsonValue cv && cv.TryGetValue<double>(out var d) ? d : 0;
                used[pair.Key] = current + pair.Value * quantity;
            }
        }
        return used;
    }

    public static double GameInventoryBoundCount(JsonArray stacks, string? holder)
    {
        double total = 0;
        foreach (var node in stacks)
            if (node is JsonObject stack && Truthy(stack["bound"]) && InBag(stack, holder))
                total += TryNum(stack["quantity"], out var q) ? q : 1;
        return total;
    }

    public static double GameInventoryBoundCountExport(JsonArray stacks, string? holder) => GameInventoryBoundCount(stacks, holder);

    public static JsonObject GameInventoryBearerStatus(JsonArray stacks, string? holder, InventoryItemRules? rules)
    {
        var bearer = rules?.BearerFor(holder) ?? new InventoryBearer();
        var load = GameInventoryLoad(stacks, holder, rules);
        var used = GameInventorySlotsUsed(stacks, holder, rules);
        var output = new JsonObject { ["load"] = load };
        if (bearer.EncumberedAbove is double encumberedAbove) output["encumberedAbove"] = encumberedAbove;
        if (bearer.Limit is double limit) output["limit"] = limit;
        output["encumbered"] = bearer.EncumberedAbove is double above && load > above + LoadSlack;
        output["bound"] = GameInventoryBoundCount(stacks, holder);
        if (bearer.BindingMax is double bindingMax) output["bindingMax"] = bindingMax;
        var slots = new JsonArray();
        foreach (var slot in rules?.Slots ?? new List<InventorySlotDef>())
        {
            double slotUsed = used[slot.Id] is JsonValue uv && uv.TryGetValue<double>(out var d) ? d : 0;
            slots.Add(new JsonObject { ["id"] = slot.Id, ["label"] = slot.Label, ["count"] = slot.Count, ["used"] = slotUsed });
        }
        output["slots"] = slots;
        return output;
    }

    public static JsonObject GameInventoryStackNamed(JsonArray stacks, string name, string? fromHolder = null, bool hasFrom = false, bool fake = false)
    {
        var found = StacksNamed(stacks, name, hasFrom, fromHolder);
        if (fake)
            foreach (var node in found)
                if (node is JsonObject stack && Truthy(stack["truly"])) return CloneObj(stack);
        return found.Count > 0 ? CloneObj((JsonObject)found[0]!) : null!;
    }

    public static JsonArray GameInventoryStackNamedResult(JsonArray stacks, string name, string? fromHolder = null, bool hasFrom = false, bool fake = false)
    {
        var found = StacksNamed(stacks, name, hasFrom, fromHolder);
        if (fake)
            foreach (var node in found)
                if (node is JsonObject stack && Truthy(stack["truly"])) return new JsonArray(CloneObj(stack));
        return found.Count > 0 ? new JsonArray(CloneObj((JsonObject)found[0]!)) : new JsonArray();
    }

    static List<JsonObject> StacksNamed(JsonArray stacks, string name, bool hasFrom, string? fromHolder)
    {
        var scope = hasFrom ? new JsonArray(stacks.OfType<JsonObject>().Where(s => InBag(s, fromHolder)).Select(s => (JsonNode?)CloneObj(s)).ToArray()) : stacks;
        var items = ItemsNamed(scope, name);
        var indexed = new List<(JsonObject Stack, int Index)>();
        for (var i = 0; i < stacks.Count; i++)
            if (stacks[i] is JsonObject stack && items.Contains(InventoryCore.GameInventoryItemId(stack))
                && (!hasFrom || InBag(stack, fromHolder)))
                indexed.Add((stack, i));
        return indexed
            .OrderBy(x => hasFrom ? 0 : (Holder(x.Stack) is not null ? 1 : 0))
            .ThenBy(x => IsWorn(x.Stack) ? 1 : 0)
            .ThenBy(x => x.Index)
            .Select(x => x.Stack)
            .ToList();
    }

    static HashSet<string> ItemsOwnNamed(JsonArray stacks, string name)
    {
        var own = InventoryCore.GameInventoryPlainItemId(name);
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in stacks)
            if (node is JsonObject stack && InventoryCore.GameInventoryPlainItemId(Str(stack["name"]) ?? "") == own)
                result.Add(InventoryCore.GameInventoryItemId(stack));
        return result;
    }

    static HashSet<string> ItemsNamed(JsonArray stacks, string name)
    {
        if (InventoryCore.GameInventoryNameKey(name).Length == 0) return new HashSet<string>(StringComparer.Ordinal);
        var own = InventoryCore.GameInventoryPlainItemId(name);
        var ownNamed = ItemsOwnNamed(stacks, name);
        if (ownNamed.Count > 0) return ownNamed;
        var key = InventoryCore.GameInventoryNameKey(name);
        var nicknamed = stacks.OfType<JsonObject>()
            .Where(stack => Truthy(stack["nickname"]) && InventoryCore.GameInventoryNameKey(Str(stack["nickname"]) ?? "") == key)
            .ToList();
        if (nicknamed.Count > 0) return new HashSet<string>(nicknamed.Select(InventoryCore.GameInventoryItemId), StringComparer.Ordinal);
        return new HashSet<string>(StringComparer.Ordinal) { own };
    }

    public static JsonArray GameInventoryItemsNamed(JsonArray stacks, string name, string? fromHolder = null, bool hasFrom = false)
    {
        var scope = hasFrom ? new JsonArray(stacks.OfType<JsonObject>().Where(s => InBag(s, fromHolder)).Select(s => (JsonNode?)CloneObj(s)).ToArray()) : stacks;
        return new JsonArray(ItemsNamed(scope, name).Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
    }

    public static double GameInventoryCountItems(JsonArray stacks, IEnumerable<string> items, string? fromHolder = null, bool hasFrom = false)
    {
        var set = new HashSet<string>(items, StringComparer.Ordinal);
        double total = 0;
        foreach (var node in stacks)
            if (node is JsonObject stack && set.Contains(InventoryCore.GameInventoryItemId(stack))
                && (!hasFrom || InBag(stack, fromHolder)))
                total += TryNum(stack["quantity"], out var q) ? q : 1;
        return total;
    }

    public static double GameInventoryCount(JsonArray stacks, string name, string? fromHolder = null, bool hasFrom = false)
    {
        var scope = hasFrom ? new JsonArray(stacks.OfType<JsonObject>().Where(s => InBag(s, fromHolder)).Select(s => (JsonNode?)CloneObj(s)).ToArray()) : stacks;
        var items = ItemsNamed(scope, name);
        double total = 0;
        foreach (var node in scope)
            if (node is JsonObject stack && items.Contains(InventoryCore.GameInventoryItemId(stack)))
                total += TryNum(stack["quantity"], out var q) ? q : 1;
        return total;
    }

    static List<string> EnumerableNames(JsonArray array) => array.Select(n => Str(n) ?? "").ToList();

    public static JsonArray GameInventoryItemsOwnNamedJson(JsonArray stacks, string name) =>
        new(ItemsOwnNamed(stacks, name).Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());

    public static JsonArray RevealGameInventoryFake(JsonArray stacks, string id, InventoryItemRules? rules)
    {
        var result = new JsonArray();
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack || Str(stack["id"]) != id || !Truthy(stack["truly"]))
            {
                result.Add(Clone(node));
                continue;
            }
            var truly = Str(stack["truly"])!;
            var rest = CloneObj(stack);
            foreach (var field in new[] { "truly", "loaded", "charges", "corroded", "absorbedEver", "callRoll", "form", "usesLeft", "waits", "storedEntries", "on", "suspect", "condition", "conditionMax", "broken" })
                rest.Remove(field);
            var restItem = rules?.ItemOf(truly);
            var trueRule = restItem?.Condition;
            double quantity = TryNum(stack["quantity"], out var q) ? q : 1;
            double? nextCondition = null;
            if (trueRule is not null && quantity == 1)
            {
                double raw = TryNum(stack["condition"], out var rc) ? rc : trueRule.Start ?? trueRule.Max;
                nextCondition = Math.Max(0, Math.Min(trueRule.Max, raw));
            }
            rest["item"] = truly;
            if (restItem?.Name is string trueName && trueName.Length > 0) rest["name"] = trueName;
            if (nextCondition is double cond && trueRule is not null)
            {
                rest["conditionMax"] = trueRule.Max;
                rest["condition"] = cond;
                if (cond <= (trueRule.BrokenAt ?? 0)) rest["broken"] = true;
            }
            result.Add(NormalizeStack(rest));
        }
        return result;
    }

    public static bool HasItemConditionFields(JsonObject stack) =>
        stack.ContainsKey("condition") && stack["condition"] is not null
        || stack.ContainsKey("conditionMax") && stack["conditionMax"] is not null
        || Truthy(stack["broken"]);

    public static JsonObject? NormalizeStack(JsonObject stack)
    {
        var arr = InventoryCore.NormalizeGameInventoryStacks(new JsonArray(CloneObj(stack)));
        return arr.Count > 0 && arr[0] is JsonObject first ? CloneObj(first) : null;
    }

    static bool IsWorn(JsonObject stack) => Truthy(stack["equipped"]) || Truthy(stack["bound"]);

    public static bool GameInventoryStackWorn(JsonObject stack) => IsWorn(stack);

    public static JsonObject Unworn(JsonObject stack)
    {
        var copy = CloneObj(stack);
        copy.Remove("equipped");
        copy.Remove("bound");
        return copy;
    }

    public static JsonObject WithHolder(JsonObject stack, string? holder)
    {
        var copy = CloneObj(stack);
        copy.Remove("holder");
        if (!string.IsNullOrEmpty(holder)) copy["holder"] = holder;
        return copy;
    }

    public static JsonObject GameInventoryTotalsLine(JsonObject stack, bool asSeen, Func<JsonObject, JsonObject?>? chargesOf)
    {
        var itemId = asSeen ? InventoryCore.GameInventoryItemId(stack) : InventoryCore.GameInventoryStackKind(stack);
        var line = new JsonObject
        {
            ["name"] = InventoryCore.GameInventoryStackLabel(stack) ?? "",
            ["quantity"] = 0,
        };
        return line;
    }

    public static JsonArray GameInventoryTotals(JsonArray stacks, Func<JsonObject, JsonObject?>? chargesOf = null, bool asSeen = false)
    {
        var order = new List<string>();
        var totals = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack) continue;
            var key = asSeen ? InventoryCore.GameInventoryItemId(stack) : InventoryCore.GameInventoryStackKind(stack);
            if (!totals.TryGetValue(key, out var line))
            {
                line = new JsonObject { ["name"] = InventoryCore.GameInventoryStackLabel(stack) ?? "", ["quantity"] = 0 };
                if (Truthy(stack["nickname"])) line["ownName"] = Str(stack["name"]) ?? "";
                var item = Str(stack["item"]);
                if (!string.IsNullOrEmpty(item)) line["item"] = item;
                if (!asSeen && Truthy(stack["truly"])) line["truly"] = Str(stack["truly"])!;
                totals[key] = line;
                order.Add(key);
            }
            if (Truthy(stack["suspect"]) && !line.ContainsKey("suspect"))
                line["suspect"] = Str(stack["suspect"])!;
            double quantity = TryNum(stack["quantity"], out var q) ? q : 1;
            line["quantity"] = (TryNum(line["quantity"], out var lq) ? lq : 0) + quantity;
            if (Truthy(stack["equipped"]))
                line["equipped"] = (TryNum(line["equipped"], out var eq) ? eq : 0) + quantity;
            if (Truthy(stack["bound"]))
                line["bound"] = (TryNum(line["bound"], out var bd) ? bd : 0) + quantity;
            var charges = chargesOf?.Invoke(stack);
            if (charges is not null)
            {
                var list = line["charges"] as JsonArray;
                if (list is null) { list = new JsonArray(); line["charges"] = list; }
                list.Add(Clone(charges));
            }
        }
        var result = new JsonArray();
        foreach (var key in order) result.Add(totals[key]);
        return result;
    }

    public static JsonArray GameInventoryFightLines(JsonArray stacks)
    {
        var totals = GameInventoryTotals(stacks, null, true);
        var uses = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var node in totals.OfType<JsonObject>())
        {
            var key = InventoryCore.GameInventoryNameKey(Str(node["name"]) ?? "");
            uses[key] = (uses.TryGetValue(key, out var count) ? count : 0) + 1;
        }
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var result = new JsonArray();
        foreach (var node in totals.OfType<JsonObject>())
        {
            var line = CloneObj(node);
            var lineName = Str(line["name"]) ?? "";
            var own = Str(line["ownName"]);
            var baseName = own is not null && (uses.TryGetValue(InventoryCore.GameInventoryNameKey(lineName), out var useCount) && useCount > 1)
                ? lineName + " (" + own + ")"
                : lineName;
            var name = baseName;
            for (var n = 2; taken.Contains(InventoryCore.GameInventoryNameKey(name)); n++)
                name = baseName + " " + n;
            taken.Add(InventoryCore.GameInventoryNameKey(name));
            var ownName = own ?? (name != lineName ? lineName : null);
            line["name"] = name;
            if (ownName is not null) line["ownName"] = ownName;
            line["shown"] = lineName;
            result.Add(line);
        }
        return result;
    }

    public static JsonArray GameInventoryFightEffects(JsonArray lines, JsonArray effects)
    {
        int? ByName(string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var key = InventoryCore.GameInventoryNameKey(name!);
            for (var i = 0; i < effects.Count; i++)
                if (effects[i] is JsonObject effect && InventoryCore.GameInventoryNameKey(Str(effect["name"]) ?? "") == key) return i;
            return null;
        }
        var given = new Dictionary<string, int>(StringComparer.Ordinal);
        var lineList = lines.OfType<JsonObject>().ToList();
        foreach (var line in lineList)
        {
            var own = Str(line["ownName"]) ?? Str(line["shown"]);
            var effect = ByName(own);
            if (effect is int idx) given[Str(line["name"]) ?? ""] = idx;
        }
        var claimed = new HashSet<int>(given.Values);
        foreach (var line in lineList)
        {
            var lineName = Str(line["name"]) ?? "";
            if (given.ContainsKey(lineName)) continue;
            int? found = null;
            foreach (var candidate in new[] { lineName, Str(line["shown"]) ?? "" })
            {
                var idx = ByName(candidate);
                if (idx is int i && !claimed.Contains(i)) { found = i; break; }
            }
            if (found is int fi) given[lineName] = fi;
        }
        var used = new HashSet<int>(given.Values);
        var result = new JsonArray();
        foreach (var line in lineList)
        {
            var lineName = Str(line["name"]) ?? "";
            if (!given.TryGetValue(lineName, out var idx)) continue;
            var effect = CloneObj((JsonObject)effects[idx]!);
            if (Str(effect["name"]) != lineName) effect["name"] = lineName;
            result.Add(effect);
        }
        for (var i = 0; i < effects.Count; i++)
            if (!used.Contains(i)) result.Add(Clone(effects[i]));
        return result;
    }

    public static JsonArray GameInventoryFoldStandIn(JsonArray stacks, string? standIn)
    {
        var key = string.IsNullOrEmpty(standIn) ? "" : InventoryCore.GameInventoryBagKey(standIn);
        var hasBag = key.Length > 0 && stacks.OfType<JsonObject>().Any(stack => Holder(stack) is not null && InventoryCore.GameInventoryBagKey(Holder(stack)) == key);
        var result = new JsonArray();
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack) { result.Add(Clone(node)); continue; }
            if (key.Length == 0 || !hasBag || Holder(stack) is null || InventoryCore.GameInventoryBagKey(Holder(stack)) != key)
            {
                result.Add(CloneObj(stack));
                continue;
            }
            var copy = CloneObj(stack);
            copy.Remove("holder");
            result.Add(copy);
        }
        return result;
    }

    public static JsonArray GameInventoryBags(JsonArray stacks, Func<JsonObject, JsonObject?>? chargesOf = null)
    {
        var order = new List<string>();
        var bags = new Dictionary<string, (string? Holder, JsonArray Stacks)>(StringComparer.Ordinal);
        bags[""] = (null, new JsonArray());
        order.Add("");
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack) continue;
            var key = InventoryCore.GameInventoryBagKey(Holder(stack));
            if (!bags.TryGetValue(key, out var bag))
            {
                bag = (Holder(stack), new JsonArray());
                bags[key] = bag;
                order.Add(key);
            }
            bag.Stacks.Add(CloneObj(stack));
            bags[key] = bag;
        }
        var result = new JsonArray();
        foreach (var key in order)
        {
            var bag = bags[key];
            if (bag.Stacks.Count == 0) continue;
            var obj = new JsonObject();
            if (bag.Holder is not null) obj["holder"] = bag.Holder;
            obj["items"] = GameInventoryTotals(bag.Stacks, chargesOf);
            result.Add(obj);
        }
        return result;
    }

    public static JsonArray MarkGameInventoryInspected(JsonArray stacks, string id, string by, bool tried, bool suspect)
    {
        var key = InventoryCore.GameInventoryNameKey(by);
        var result = new JsonArray();
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack || Str(stack["id"]) != id)
            {
                result.Add(Clone(node));
                continue;
            }
            var copy = CloneObj(stack);
            JsonArray? inspected = copy["inspected"] as JsonArray;
            if (tried && !(inspected is not null && inspected.Any(n => Str(n) == key)))
            {
                inspected = inspected is null ? new JsonArray() : (JsonArray)Clone(inspected)!;
                inspected.Add(key);
                copy["inspected"] = inspected;
            }
            if (suspect)
                copy["suspect"] = CleanName(by)[..Math.Min(CleanName(by).Length, InventoryCore.GameInventoryHolderMaxLength)];
            result.Add(NormalizeStack(copy) ?? copy);
        }
        return result;
    }

    public static JsonObject? GameInventoryAddedItem(JsonArray stacks, string name, string? holder = null, bool hasHolder = false, InventoryItemRules? rules = null)
    {
        var cleaned = CleanName(name);
        if (cleaned.Length > InventoryCore.GameInventoryNameMaxLength) cleaned = cleaned[..InventoryCore.GameInventoryNameMaxLength];
        if (cleaned.Length == 0) return null;
        var bagHolder = hasHolder ? InventoryCore.CleanGameInventoryHolder(holder) : null;
        var items = ItemsNamed(stacks, cleaned);
        var typed = rules?.ItemNamed(cleaned);
        var plainOwn = InventoryCore.GameInventoryPlainItemId(cleaned);
        bool Held(JsonObject stack) =>
            items.Contains(InventoryCore.GameInventoryItemId(stack))
            && !(typed is not null && InventoryCore.GameInventoryItemId(stack) == plainOwn);
        var known = stacks.OfType<JsonObject>().FirstOrDefault(stack => Held(stack) && InBag(stack, bagHolder))
            ?? stacks.OfType<JsonObject>().FirstOrDefault(Held);
        if (known is not null)
        {
            var output = new JsonObject { ["name"] = Str(known["name"]) ?? "" };
            var item = Str(known["item"]);
            if (!string.IsNullOrEmpty(item)) output["item"] = item;
            return output;
        }
        if (typed is not null)
            return new JsonObject { ["name"] = typed.Name, ["item"] = typed.Item };
        if (rules?.PlainMode == "refuse") return null;
        return new JsonObject { ["name"] = cleaned };
    }
}
