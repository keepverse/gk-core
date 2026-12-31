using System.Text.Json.Nodes;

namespace FusionRpg.Core.WorldSim;

public sealed record StackAddResult(JsonArray Stacks, string Id);
public sealed record TakeResult(JsonArray Stacks, double Taken, JsonObject? Fakes);
public sealed record GiveResult(JsonArray Stacks, string Id);
public sealed record GiveNamedResult(JsonArray Stacks, double Given);
public sealed record PlaceShare(string? Holder, double Count);
public sealed record PlaceResult(List<PlaceShare> Shares, double Left);
public sealed record PlacedShare(string? Holder, double Count, string Id);
public sealed record PlacedResult(JsonArray Stacks, List<PlacedShare> Shares, double Left);

public sealed class PlaceDestination
{
    public bool Among { get; init; }
    public List<string?> Holders { get; init; } = new();
    public static PlaceDestination Single(string? holder) => new() { Among = false, Holders = { holder } };
    public static PlaceDestination AmongHolders(params string?[] holders) => new() { Among = true, Holders = holders.ToList() };
}

public sealed class PlaceOptions
{
    public bool PastLimit { get; init; }
}

/// <summary>
/// Inventory mutation helpers from snapshot <c>game-inventory-stacks.ts</c>
/// (W8 T8.4-6c-2): addLike and add/ruleset/named additions, take/fight spend,
/// give and giveNamed, placement shares and placed additions. Wear/draw/set/
/// split/merge/rename/carry and ops/warehouseMove follow in c-3/d.
/// </summary>
public static partial class InventoryRulesCore
{
    static bool KeptByCurse(JsonObject stack, InventoryItemRules? rules)
    {
        if (rules is null || rules.Actor != "player") return false;
        if (!Truthy(stack["bound"])) return false;
        var item = Str(stack["item"]);
        if (string.IsNullOrEmpty(item)) return false;
        return rules.ItemOf(item!)?.Binds?.Cursed == true;
    }

    public static bool GameInventoryKeptByCurse(JsonObject stack, InventoryItemRules? rules) => KeptByCurse(stack, rules);

    public static (bool Equipped, bool Bound) GameInventoryWearNeeds(InventoryItemRule item)
    {
        var takesSlots = !item.DrawOnUse && item.Slots.Values.Any(count => count > 0);
        return (takesSlots, item.Binds is not null);
    }

    public static bool GameInventoryWearMet(JsonObject stack, (bool Equipped, bool Bound) needs) =>
        (!needs.Equipped || Truthy(stack["equipped"]))
        && (!needs.Bound || Truthy(stack["bound"]));

    public static bool GameInventoryUsableStack(JsonObject stack, InventoryItemRules? rules)
    {
        var item = Str(stack["item"]);
        var read = !string.IsNullOrEmpty(item) ? rules?.ItemOf(item!) : null;
        return read is null || GameInventoryWearMet(stack, GameInventoryWearNeeds(read));
    }

    static bool HasCopyState(JsonObject stack)
    {
        foreach (var field in new[] { "loaded", "charges", "corroded", "absorbedEver", "callRoll", "form", "usesLeft", "waits", "storedEntries" })
            if (stack.ContainsKey(field) && stack[field] is not null) return true;
        return stack["on"] is JsonValue onv && onv.TryGetValue<bool>(out var onBool) && onBool;
    }

    static bool IsMustVanish(JsonObject stack) => Truthy(stack["vanishesIn"]);

    static bool HasInspection(JsonObject stack) =>
        (stack["inspected"] is JsonArray arr && arr.Count > 0) || Truthy(stack["suspect"]);

    static List<(JsonObject Stack, int Index)> StacksNamedWithIndex(
        JsonArray stacks, string name, bool hasFrom = false, string? fromHolder = null)
    {
        var scope = hasFrom
            ? new JsonArray(stacks.OfType<JsonObject>().Where(s => InBag(s, fromHolder)).Select(s => (JsonNode?)CloneObj(s)).ToArray())
            : stacks;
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
            .ToList();
    }

    static JsonObject FreshStack(string id, JsonObject named, JsonObject like, double quantity, string? holder)
    {
        var raw = new JsonObject { ["id"] = id, ["name"] = Str(named["name"]) ?? "" };
        var nickname = Str(named["nickname"]);
        if (!string.IsNullOrEmpty(nickname)) raw["nickname"] = nickname;
        var item = Str(like["item"]);
        if (!string.IsNullOrEmpty(item)) raw["item"] = item;
        var truly = Str(like["truly"]);
        if (!string.IsNullOrEmpty(truly) && truly != item) raw["truly"] = truly;
        raw["quantity"] = quantity;
        if (!string.IsNullOrEmpty(holder)) raw["holder"] = holder;
        if (like.ContainsKey("vanishesIn") && like["vanishesIn"] is not null) raw["vanishesIn"] = Clone(like["vanishesIn"]);
        if (like["inspected"] is JsonArray inspected && inspected.Count > 0) raw["inspected"] = Clone(inspected);
        var suspect = Str(like["suspect"]);
        if (!string.IsNullOrEmpty(suspect)) raw["suspect"] = suspect;
        return NormalizeStack(raw) ?? raw;
    }

    static StackAddResult? AddLike(JsonArray stacks, JsonObject like, double amount, string? holder, Func<string> makeId, double limit)
    {
        var kind = InventoryCore.GameInventoryStackKind(like);
        double left = amount;
        string? id = null;
        JsonObject? first = null;
        var next = new JsonArray();
        foreach (var node in stacks)
        {
            if (node is not JsonObject stack || InventoryCore.GameInventoryStackKind(stack) != kind || !InBag(stack, holder))
            {
                next.Add(Clone(node));
                continue;
            }
            first ??= CloneObj(stack);
            if (IsWorn(stack) || HasCopyState(stack) || IsMustVanish(stack) || IsMustVanish(like)
                || HasItemConditionFields(stack) || HasInspection(stack) || HasInspection(like))
            {
                next.Add(CloneObj(stack));
                continue;
            }
            double qty = TryNum(stack["quantity"], out var q) ? q : 1;
            var topUp = Math.Min(Math.Max(0, limit - qty), left);
            if (topUp < 1)
            {
                next.Add(CloneObj(stack));
                continue;
            }
            left -= topUp;
            id ??= Str(stack["id"]);
            var updated = CloneObj(stack);
            updated["quantity"] = qty + topUp;
            next.Add(updated);
        }
        if (left > 0 && Math.Ceiling(left / limit) > InventoryCore.GameInventoryMaxNewStacks) return null;
        var named = first ?? like;
        var fresh = new List<JsonObject>();
        while (left > 0)
        {
            var quantity = Math.Min(left, limit);
            left -= quantity;
            fresh.Add(FreshStack(makeId(), named, like, quantity, holder));
        }
        if (fresh.Count > 0)
            foreach (var item in fresh) next.Add(item);
        var freshId = fresh.Count > 0 ? Str(fresh[0]["id"]) : null;
        var firstId = first is not null ? Str(first["id"]) : null;
        var finalId = id ?? freshId ?? firstId ?? "";
        return new StackAddResult(next, finalId);
    }

    public static StackAddResult? AddToGameInventoryNamed(
        JsonArray stacks, string name, double count, Func<string>? newId = null, string? holder = null, InventoryItemRules? rules = null)
    {
        if (!double.IsFinite(count)) return null;
        var amount = Math.Floor(count);
        if (amount < 1 || amount > InventoryCore.GameInventoryMaxQuantity) return null;
        var like = GameInventoryAddedItem(stacks, name, holder, holder is not null, rules);
        if (like is null) return null;
        var makeId = newId ?? (() => InventoryCore.NextGameInventoryStackId(stacks));
        var bag = InventoryCore.CleanGameInventoryHolder(holder);
        return AddLike(stacks, like, amount, bag, makeId, StackLimit(InventoryCore.GameInventoryItemId(like), rules));
    }

    public static StackAddResult? AddGameInventoryRulesetItem(
        JsonArray stacks, string item, double count, Func<string>? newId = null, string? holder = null, InventoryItemRules? rules = null)
    {
        var known = rules?.Offers(item) == true ? rules.ItemOf(item) : null;
        if (known is null || !double.IsFinite(count)) return null;
        var amount = Math.Floor(count);
        if (amount < 1 || amount > InventoryCore.GameInventoryMaxQuantity) return null;
        var makeId = newId ?? (() => InventoryCore.NextGameInventoryStackId(stacks));
        var like = new JsonObject { ["name"] = known.Name, ["item"] = known.Item };
        return AddLike(stacks, like, amount, InventoryCore.CleanGameInventoryHolder(holder), makeId, StackLimit(item, rules));
    }

    public static JsonArray AddToGameInventory(
        JsonArray stacks, string name, double count, Func<string>? newId = null, string? holder = null, InventoryItemRules? rules = null) =>
        AddToGameInventoryNamed(stacks, name, count, newId, holder, rules)?.Stacks ?? stacks;

    public static TakeResult TakeFromGameInventory(
        JsonArray stacks, string name, double count, string? fromHolder = null, bool hasFrom = false,
        InventoryItemRules? rules = null, bool worn = false, string? kind = null)
    {
        double left = double.IsFinite(count) ? Math.Floor(count) : 0;
        if (InventoryCore.GameInventoryNameKey(name).Length == 0 || left < 1)
            return new TakeResult(stacks, 0, null);
        var takeAt = new Dictionary<int, double>();
        JsonObject? fakes = null;
        double taken = 0;
        foreach (var (stack, index) in StacksNamedWithIndex(stacks, name, hasFrom, fromHolder))
        {
            if (left < 1) break;
            if (KeptByCurse(stack, rules) || (worn && !GameInventoryUsableStack(stack, rules))) continue;
            if (kind is not null && InventoryCore.GameInventoryStackKind(stack) != kind) continue;
            double qty = TryNum(stack["quantity"], out var q) ? q : 1;
            var take = Math.Min(left, qty);
            left -= take;
            taken += take;
            takeAt[index] = take;
            var truly = Str(stack["truly"]);
            if (!string.IsNullOrEmpty(truly))
            {
                fakes ??= new JsonObject();
                double prev = fakes[truly!] is JsonValue fv && fv.TryGetValue<double>(out var fd) ? fd : 0;
                fakes[truly!] = prev + take;
            }
        }
        if (taken == 0) return new TakeResult(stacks, 0, null);
        var next = new JsonArray();
        for (var i = 0; i < stacks.Count; i++)
        {
            if (stacks[i] is not JsonObject stack) { next.Add(Clone(stacks[i])); continue; }
            if (!takeAt.TryGetValue(i, out var take) || take == 0) { next.Add(CloneObj(stack)); continue; }
            double qty = TryNum(stack["quantity"], out var q) ? q : 1;
            if (qty - take > 0)
            {
                var copy = CloneObj(stack);
                copy["quantity"] = qty - take;
                next.Add(copy);
            }
        }
        return new TakeResult(next, taken, fakes);
    }

    public static JsonObject? GameInventoryFightSpendStack(JsonArray stacks, string name, InventoryItemRules? rules = null, double nth = 0)
    {
        double left = nth;
        foreach (var (stack, _) in StacksNamedWithIndex(stacks, name, false, null))
        {
            if (KeptByCurse(stack, rules) || !GameInventoryUsableStack(stack, rules)) continue;
            double qty = TryNum(stack["quantity"], out var q) ? q : 1;
            if (left < qty) return CloneObj(stack);
            left -= qty;
        }
        return null;
    }

    public static GiveResult? GiveGameInventoryStack(
        JsonArray stacks, string id, string? to, double? count = null, Func<string>? newId = null, InventoryItemRules? rules = null)
    {
        var source = stacks.OfType<JsonObject>().FirstOrDefault(stack => Str(stack["id"]) == id);
        if (source is null) return null;
        double sourceQty = TryNum(source["quantity"], out var sq) ? sq : 1;
        double amount = count ?? sourceQty;
        if (!double.IsFinite(amount) || amount != Math.Floor(amount) || amount < 1 || amount > sourceQty) return null;
        var receiverHolder = InventoryCore.CleanGameInventoryHolder(to);
        if (InBag(source, receiverHolder)) return new GiveResult(stacks, id);
        if (KeptByCurse(source, rules) || PastLimit(stacks, receiverHolder, WeightOf(source, rules) * amount, rules)) return null;
        var makeId = newId ?? (() => InventoryCore.NextGameInventoryStackId(stacks));
        var item = InventoryCore.GameInventoryItemId(source);
        var kind = InventoryCore.GameInventoryStackKind(source);
        var rest = new JsonArray();
        if (amount == sourceQty)
        {
            foreach (var node in stacks)
                if (node is JsonObject s && Str(s["id"]) == id) continue;
                else rest.Add(Clone(node));
        }
        else
        {
            foreach (var node in stacks)
            {
                if (node is JsonObject s && Str(s["id"]) == id)
                {
                    var copy = CloneObj(s);
                    copy["quantity"] = sourceQty - amount;
                    rest.Add(copy);
                }
                else rest.Add(Clone(node));
            }
        }
        JsonObject? existing = null;
        if (!HasItemConditionFields(source))
            existing = rest.OfType<JsonObject>().FirstOrDefault(stack =>
                InventoryCore.GameInventoryStackKind(stack) == kind
                && InBag(stack, receiverHolder)
                && !IsMustVanish(stack) && !IsMustVanish(source)
                && !HasCopyState(stack) && !HasItemConditionFields(stack));
        var limit = StackLimit(item, rules);
        if (amount == sourceQty && amount <= limit && (existing is null || limit == 1 || HasCopyState(source)))
        {
            var sourceIndex = -1;
            for (var i = 0; i < stacks.Count; i++)
                if (stacks[i] is JsonObject s && Str(s["id"]) == id) { sourceIndex = i; break; }
            var replaced = new JsonArray();
            for (var i = 0; i < stacks.Count; i++)
            {
                if (stacks[i] is JsonObject s && i == sourceIndex)
                    replaced.Add(WithHolder(Unworn(s), receiverHolder));
                else replaced.Add(Clone(stacks[i]));
            }
            return new GiveResult(replaced, id);
        }
        var added = AddLike(rest, source, amount, receiverHolder, makeId, limit);
        return added is null ? null : new GiveResult(added.Stacks, added.Id);
    }

    public static GiveNamedResult GiveFromGameInventoryNamed(
        JsonArray stacks, string name, double count, string? fromHolder, bool hasFrom,
        string? to, Func<string>? newId = null, InventoryItemRules? rules = null)
    {
        double left = double.IsFinite(count) ? Math.Floor(count) : 0;
        var receiverHolder = InventoryCore.CleanGameInventoryHolder(to);
        if (left < 1 || InventoryCore.GameInventoryBagKey(fromHolder) == InventoryCore.GameInventoryBagKey(receiverHolder))
            return new GiveNamedResult(stacks, 0);
        var current = stacks;
        double given = 0;
        foreach (var (stack, _) in StacksNamedWithIndex(stacks, name, hasFrom, fromHolder))
        {
            if (left < 1) break;
            double qty = TryNum(stack["quantity"], out var q) ? q : 1;
            var amount = Math.Min(left, qty);
            var next = GiveGameInventoryStack(current, Str(stack["id"]) ?? "", receiverHolder, amount, newId, rules);
            if (next is null) break;
            current = next.Stacks;
            left -= amount;
            given += amount;
        }
        return given > 0 ? new GiveNamedResult(current, given) : new GiveNamedResult(stacks, 0);
    }

    static double Fits(double room, double weight) =>
        double.IsPositiveInfinity(room) ? double.PositiveInfinity : Math.Max(0, Math.Floor(room / weight + LoadSlack));

    sealed class BearerState
    {
        public string? Holder;
        public double Free;
        public double Most;
        public double Over;
        public double Got;
    }

    public static PlaceResult PlaceGameInventoryAddition(
        JsonArray stacks, JsonObject like, double amount, PlaceDestination destination,
        InventoryItemRules? rules = null, PlaceOptions? options = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var candidates = new List<string?>();
        foreach (var holder in destination.Holders)
        {
            var cleaned = InventoryCore.CleanGameInventoryHolder(holder);
            var key = InventoryCore.GameInventoryBagKey(cleaned);
            if (!seen.Add(key)) continue;
            candidates.Add(cleaned);
        }
        var weight = WeightOf(like, rules);
        if (candidates.Count == 0) return new PlaceResult(new List<PlaceShare>(), amount);
        if (weight <= 0 || rules is null || !rules.HasBearer)
            return new PlaceResult(new List<PlaceShare> { new(candidates[0], amount) }, 0);
        var bearers = candidates.Select(holder =>
        {
            var bearer = rules.BearerFor(holder);
            var load = GameInventoryLoad(stacks, holder, rules);
            var encumberedAbove = bearer.EncumberedAbove ?? double.PositiveInfinity;
            var limit = bearer.Limit ?? double.PositiveInfinity;
            return new BearerState
            {
                Holder = holder,
                Free = Fits(encumberedAbove - load, weight),
                Most = Fits(limit - load, weight),
                Over = load - encumberedAbove,
                Got = 0,
            };
        }).ToList();
        if (!destination.Among)
        {
            var count = options?.PastLimit == true ? amount : Math.Min(amount, bearers[0].Most);
            var shares = count > 0 ? new List<PlaceShare> { new(candidates[0], count) } : new List<PlaceShare>();
            return new PlaceResult(shares, amount - count);
        }
        double left = amount;
        var whole = bearers.FirstOrDefault(bearer => Math.Min(bearer.Free, bearer.Most) >= amount);
        if (whole is not null)
        {
            whole.Got = amount;
            left = 0;
        }
        else
        {
            foreach (var bearer in bearers.OrderByDescending(b => b.Free))
            {
                var take = Math.Min(left, Math.Min(bearer.Free, bearer.Most));
                bearer.Got += take;
                left -= take;
            }
            while (left > 0)
            {
                BearerState? best = null;
                var bestOver = double.PositiveInfinity;
                foreach (var bearer in bearers)
                {
                    if (bearer.Got >= bearer.Most) continue;
                    var over = bearer.Over + weight * (bearer.Got + 1);
                    if (over < bestOver) { best = bearer; bestOver = over; }
                }
                if (best is null) break;
                best.Got += 1;
                left -= 1;
            }
        }
        var resultShares = bearers.Where(b => b.Got > 0).Select(b => new PlaceShare(b.Holder, b.Got)).ToList();
        return new PlaceResult(resultShares, left);
    }

    public static PlacedResult? AddGameInventoryPlaced(
        JsonArray stacks, JsonObject like, double amount, PlaceDestination destination,
        Func<string>? newId = null, InventoryItemRules? rules = null, PlaceOptions? options = null)
    {
        var placed = PlaceGameInventoryAddition(stacks, like, amount, destination, rules, options);
        var current = stacks;
        var makeId = newId ?? (() => InventoryCore.NextGameInventoryStackId(current));
        var shares = new List<PlacedShare>();
        foreach (var share in placed.Shares)
        {
            var added = AddLike(current, like, share.Count, share.Holder, makeId, StackLimit(InventoryCore.GameInventoryItemId(like), rules));
            if (added is null) return null;
            current = added.Stacks;
            shares.Add(new PlacedShare(share.Holder, share.Count, added.Id));
        }
        return new PlacedResult(current, shares, placed.Left);
    }
}
