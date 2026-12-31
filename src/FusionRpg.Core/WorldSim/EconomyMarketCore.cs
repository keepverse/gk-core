using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record MarketShock(string Reason, double MultiplierMilli);

public sealed record HaggleResolution(
    bool Accepted,
    double Roll,
    string? LevelId,
    JsonObject State,
    string? Reason = null);

/// <summary>
/// A3 economy market conditions, warehouse views and deterministic haggle from snapshot
/// <c>shared/features/ext/economy.ts</c> lines 1–463 (W8 T8.4-3a). Pure JSON in/out;
/// warehouseMove waits for inventory ops (T8.4-6). Golden vectors from snapshot TS
/// under Node 25.
/// </summary>
public static class EconomyMarketCore
{
    public const double MarketMultiplierMin = 600;
    public const double MarketMultiplierMax = 1400;
    public const double ContractsPromptMax = 200;
    public const string WarehouseHolderPrefix = "warehouse:";
    public const double MarketShockWindowDays = 30;

    static readonly IReadOnlyDictionary<string, double> SeasonPrice = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["spring"] = 980, ["summer"] = 1020, ["autumn"] = 1060, ["winter"] = 1120,
    };

    static double JsRound(double value) => Math.Floor(value + 0.5);
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string NumText(double value) => JsJson.NumberToString(value);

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

    static double NumberOr(JsonNode? node, double fallback) => TryNumber(node, out var value) ? value : fallback;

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

    public static double ClampMarketMultiplier(double value)
    {
        if (!double.IsFinite(value)) return 1000;
        return Math.Max(MarketMultiplierMin, Math.Min(MarketMultiplierMax, JsRound(value)));
    }

    public static double MarketMultiplierMilli(JsonArray? conditions)
    {
        if (conditions is null || conditions.Count == 0) return 1000;
        double delta = 0;
        foreach (var item in conditions)
        {
            if (item is not JsonObject condition) { delta += 0; continue; }
            var raw = TryNumber(condition["multiplierMilli"], out var value) ? value : double.NaN;
            var clamped = ClampMarketMultiplier(raw);
            delta += clamped - 1000;
        }
        delta = Math.Max(-400, Math.Min(400, JsRound(delta)));
        return 1000 + delta;
    }

    public static string MarketConditionKey(JsonObject condition)
    {
        var placeId = condition["placeId"] is null ? "" : Str(condition["placeId"]) ?? "";
        var goodsTag = condition["goodsTag"] is not null && Truthy(condition["goodsTag"])
            ? (Str(condition["goodsTag"]) ?? "")
            : "*";
        var reason = Str(condition["reason"]) ?? "";
        var multiplier = ClampMarketMultiplier(TryNumber(condition["multiplierMilli"], out var m) ? m : double.NaN);
        return $"{placeId}|{goodsTag}|{reason}|{NumText(multiplier)}";
    }

    static MarketShock? ShockForWorldKind(string? kind, bool severe)
    {
        var extra = severe ? 50 : 0;
        switch (kind)
        {
            case "conflict": return new MarketShock("war", Math.Min(MarketMultiplierMax, 1220 + extra));
            case "crime": return new MarketShock("crime", Math.Min(MarketMultiplierMax, 1100 + extra));
            case "catastrophe": return new MarketShock("shortage", Math.Min(MarketMultiplierMax, 1260 + extra));
            case "fortunes": return new MarketShock("prosperity", 1030 + extra);
            default: return null;
        }
    }

    static MarketShock? ShockForDeed(string? deed)
    {
        switch ((deed ?? "").ToLowerInvariant())
        {
            case "damage": return new MarketShock("crime", 1120);
            case "destroy":
            case "fall":
            case "hinder": return new MarketShock("shortage", 1320);
            case "take": return new MarketShock("war", 1230);
            case "betray":
            case "set_against": return new MarketShock("war", 1260);
            case "improve":
            case "help": return new MarketShock("prosperity", 1030);
            case "ally":
            case "befriend": return new MarketShock("trade_route", 960);
            default: return null;
        }
    }

    static string BasePlace(JsonObject condition) =>
        condition["placeId"] is null ? "" : Str(condition["placeId"]) ?? "";

    static string GoodsTagOf(JsonObject condition) => Str(condition["goodsTag"]) ?? "";

    static void AddCondition(List<JsonObject> conditions, JsonObject condition)
    {
        var reason = Str(condition["reason"]);
        var place = BasePlace(condition);
        var goods = GoodsTagOf(condition);
        var same = conditions.FirstOrDefault(entry =>
            Str(entry["reason"]) == reason
            && BasePlace(entry) == place
            && (GoodsTagOf(entry) == "*" || goods == "*" || GoodsTagOf(entry) == goods));
        if (same is not null)
        {
            var current = ClampMarketMultiplier(TryNumber(same["multiplierMilli"], out var sm) ? sm : double.NaN);
            var incoming = ClampMarketMultiplier(TryNumber(condition["multiplierMilli"], out var cm) ? cm : double.NaN);
            if (incoming > current)
            {
                foreach (var pair in condition)
                    same[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
                same["multiplierMilli"] = incoming;
            }
            return;
        }
        var copy = CloneObj(condition);
        copy["multiplierMilli"] = ClampMarketMultiplier(TryNumber(condition["multiplierMilli"], out var value) ? value : double.NaN);
        conditions.Add(copy);
    }

    static JsonArray StringArrayOrEmpty(JsonNode? node) => node as JsonArray ?? new JsonArray();

    static JsonObject BaseCondition(string? placeId, double wholeDay, string goodsTag)
    {
        var obj = new JsonObject();
        if (!string.IsNullOrEmpty(placeId)) obj["placeId"] = placeId;
        obj["day"] = wholeDay;
        obj["goodsTag"] = goodsTag;
        return obj;
    }

    public static JsonArray MarketConditions(JsonObject? present, string? placeId, double day, string? season = null, JsonObject? options = null)
    {
        var conditions = new List<JsonObject>();
        var rawTag = options?["goodsTag"] is JsonValue tv && tv.TryGetValue<string>(out var tagText) ? tagText.Trim() : null;
        var goodsTag = string.IsNullOrEmpty(rawTag) ? "*" : rawTag;
        var wholeDay = double.IsFinite(day) ? Math.Max(0, JsRound(day)) : 0;
        var baseCondition = BaseCondition(placeId, wholeDay, goodsTag);

        var fortuneValue = !string.IsNullOrEmpty(placeId) && present?["fortune"] is JsonObject fortuneObj
            && fortuneObj.TryGetPropertyValue(placeId, out var fortuneNode) && TryNumber(fortuneNode, out var fortuneNumber)
            && double.IsFinite(fortuneNumber) ? fortuneNumber : (double?)null;
        if (fortuneValue.HasValue)
        {
            if (fortuneValue.Value < 34)
            {
                var c = CloneObj(baseCondition);
                c["reason"] = "shortage";
                c["multiplierMilli"] = 1120;
                AddCondition(conditions, c);
            }
            else if (fortuneValue.Value >= 67)
            {
                var c = CloneObj(baseCondition);
                c["reason"] = "prosperity";
                c["multiplierMilli"] = 1050;
                AddCondition(conditions, c);
            }
        }

        foreach (var tag in StringArrayOrEmpty(options?["shortages"]))
            if (Str(tag) == goodsTag) { AddSimple(conditions, baseCondition, "shortage", 1200); break; }
            else if (Str(tag) == "*") { AddSimple(conditions, baseCondition, "shortage", 1200); break; }
        foreach (var tag in StringArrayOrEmpty(options?["surpluses"]))
            if (Str(tag) == goodsTag) { AddSimple(conditions, baseCondition, "trade_route", 920); break; }
            else if (Str(tag) == "*") { AddSimple(conditions, baseCondition, "trade_route", 920); break; }

        if (!string.IsNullOrEmpty(season) && SeasonPrice.TryGetValue(season, out var seasonPrice))
            AddSimple(conditions, baseCondition, "season", seasonPrice);

        if (options?["w3YieldMilli"] is not null && TryNumber(options["w3YieldMilli"], out var yieldMilli)
            && double.IsFinite(yieldMilli) && yieldMilli != 1000)
        {
            if (yieldMilli < 1000)
            {
                var delta = Math.Min(300, Math.Max(20, JsRound((1000 - yieldMilli) / 2)));
                AddSimple(conditions, baseCondition, "shortage", 1000 + delta);
            }
            else
            {
                var delta = Math.Min(200, Math.Max(10, JsRound((yieldMilli - 1000) / 2)));
                AddSimple(conditions, baseCondition, "trade_route", 1000 - delta);
            }
        }

        double? pressDay = null;
        if (present is not null && TryNumber(present["day"], out var pd) && double.IsFinite(pd)) pressDay = pd;
        if (present?["news"] is JsonArray newsArray)
        {
            foreach (var item in newsArray)
            {
                if (item is not JsonObject news) continue;
                if (news["brewing"] is JsonValue bv && bv.TryGetValue<bool>(out var brewing) && brewing) continue;
                if (news.ContainsKey("placeId") && placeId is not null)
                {
                    var newsPlace = news["placeId"];
                    if (newsPlace is null || Str(newsPlace) != placeId) continue;
                }
                if (pressDay.HasValue && TryNumber(news["day"], out var newsDay) && (pressDay.Value - newsDay > MarketShockWindowDays || newsDay > pressDay.Value))
                    continue;
                bool severe = news["severe"] is JsonValue sv && sv.TryGetValue<bool>(out var severeValue) && severeValue;
                var shock = ShockForWorldKind(Str(news["kind"]), severe);
                if (shock is null) continue;
                var condition = CloneObj(baseCondition);
                condition["reason"] = shock.Reason;
                condition["multiplierMilli"] = shock.MultiplierMilli;
                var sourceRef = new JsonObject();
                var kindText = Str(news["kind"]);
                if (!string.IsNullOrEmpty(kindText)) sourceRef["newsKind"] = kindText;
                if (TryNumber(news["day"], out var newsDayNumber)) sourceRef["day"] = newsDayNumber;
                condition["sourceRef"] = sourceRef;
                AddCondition(conditions, condition);
            }
        }

        if (options?["ledgerEvents"] is JsonArray ledgerEvents)
        {
            foreach (var item in ledgerEvents)
            {
                if (item is not JsonObject entry) continue;
                JsonNode? entryPlaceNode = null;
                var hasPlace = entry.ContainsKey("placeId");
                if (hasPlace && entry["placeId"] is not null) entryPlaceNode = entry["placeId"];
                else if (entry.ContainsKey("place") && entry["place"] is not null) entryPlaceNode = entry["place"];
                var entryPlace = entryPlaceNode is null ? null : Str(entryPlaceNode);
                if (!string.IsNullOrEmpty(entryPlace) && !string.IsNullOrEmpty(placeId) && entryPlace != placeId) continue;
                if (string.IsNullOrEmpty(entryPlace) && placeId is null) continue;
                string? kindVal = null;
                if (entry.ContainsKey("kind") && entry["kind"] is not null && Truthy(entry["kind"])) kindVal = Str(entry["kind"]);
                string? eventVal = null;
                if (entry.ContainsKey("event") && entry["event"] is not null && Truthy(entry["event"])) eventVal = Str(entry["event"]);
                bool severe = entry["severe"] is JsonValue sev && sev.TryGetValue<bool>(out var sevBool) && sevBool;
                MarketShock? shock = null;
                if (kindVal is not null || eventVal is not null)
                    shock = ShockForWorldKind(kindVal ?? eventVal, severe);
                shock ??= ShockForDeed(Str(entry["deed"]));
                if (shock is null) continue;
                var condition = CloneObj(baseCondition);
                condition["reason"] = shock.Reason;
                condition["multiplierMilli"] = shock.MultiplierMilli;
                JsonNode? deedValue = null;
                if (entry.ContainsKey("deed") && entry["deed"] is not null) deedValue = Clone(entry["deed"]);
                else if (entry.ContainsKey("kind") && entry["kind"] is not null) deedValue = Clone(entry["kind"]);
                else if (entry.ContainsKey("event") && entry["event"] is not null) deedValue = Clone(entry["event"]);
                else deedValue = JsonValue.Create("event");
                condition["sourceRef"] = new JsonObject { ["deed"] = deedValue };
                AddCondition(conditions, condition);
            }
        }
        var output = new JsonArray();
        foreach (var condition in conditions) output.Add(condition);
        return output;
    }

    static void AddSimple(List<JsonObject> conditions, JsonObject baseCondition, string reason, double multiplier)
    {
        var condition = CloneObj(baseCondition);
        condition["reason"] = reason;
        condition["multiplierMilli"] = multiplier;
        AddCondition(conditions, condition);
    }

    // ── Warehouse views ─────────────────────────────────────────────────────

    public static string? WarehouseHolderFor(string? placeId)
    {
        if (placeId is null) return null;
        var key = placeId.Trim();
        if (key.Length > 70) key = key.Substring(0, 70);
        return key.Length > 0 ? WarehouseHolderPrefix + key : null;
    }

    public static bool IsWarehouseHolder(string? holder) =>
        holder is not null && holder.Trim().ToLowerInvariant().StartsWith(WarehouseHolderPrefix, StringComparison.Ordinal);

    public static JsonArray WarehouseStacks(JsonArray stacks, string placeId)
    {
        var holder = WarehouseHolderFor(placeId);
        var output = new JsonArray();
        if (holder is null) return output;
        var wanted = holder.Trim().ToLowerInvariant();
        var holderKey = InventoryCore.GameInventoryBagKey(holder);
        foreach (var item in stacks)
        {
            if (item is not JsonObject stack) continue;
            var stackHolder = Str(stack["holder"]);
            if (stackHolder is null) continue;
            if (stackHolder.Trim().ToLowerInvariant() == wanted
                || (IsWarehouseHolder(stackHolder) && InventoryCore.GameInventoryBagKey(stackHolder) == holderKey))
                output.Add(CloneObj(stack));
        }
        return output;
    }

    public static JsonArray WarehouseView(JsonArray stacks, string placeId)
    {
        var output = new JsonArray();
        foreach (var item in WarehouseStacks(stacks, placeId))
        {
            var stack = (JsonObject)item!;
            var view = new JsonObject
            {
                ["stackId"] = stack["id"] is null ? null : Clone(stack["id"]),
                ["name"] = stack["name"] is null ? null : Clone(stack["name"]),
            };
            if (Truthy(stack["item"])) view["item"] = Clone(stack["item"]);
            view["quantity"] = stack["quantity"] is null ? null : Clone(stack["quantity"]);
            output.Add(view);
        }
        return output;
    }

    // ── Haggle ──────────────────────────────────────────────────────────────

    public static JsonObject InitialHaggleState(JsonObject input)
    {
        var merchantId = Str(input["merchantId"]) ?? "";
        var dayKey = Str(input["dayKey"]) ?? "";
        double patience = TryNumber(input["patience"], out var patientValue) && double.IsFinite(patientValue)
            ? Math.Max(0, JsRound(patientValue)) : 3;
        double roundsLeft = TryNumber(input["roundsLeft"], out var roundsValue) && double.IsFinite(roundsValue)
            ? Math.Max(0, JsRound(roundsValue)) : 3;
        var bestLevelRaw = input["bestLevelId"];
        var bestLevelId = bestLevelRaw is null ? "fair" : Str(bestLevelRaw);
        var locked = (input["locked"] is JsonValue lv && lv.TryGetValue<bool>(out var lockedValue) && lockedValue)
            || patience <= 0 || roundsLeft <= 0;
        var output = new JsonObject
        {
            ["merchantId"] = merchantId,
            ["dayKey"] = dayKey,
            ["patience"] = patience,
            ["roundsLeft"] = roundsLeft,
            ["bestLevelId"] = bestLevelId,
            ["locked"] = locked,
        };
        var resultsRaw = input["results"];
        if (resultsRaw is not null && Truthy(resultsRaw))
        {
            if (resultsRaw is JsonObject resultsObj) output["results"] = CloneObj(resultsObj);
            else output["results"] = new JsonObject();
        }
        return output;
    }

    static string JsTruncText(double value)
    {
        if (double.IsNaN(value)) return "NaN";
        if (double.IsPositiveInfinity(value)) return "Infinity";
        if (double.IsNegativeInfinity(value)) return "-Infinity";
        var truncated = Math.Truncate(value);
        return JsJson.NumberToString(truncated == 0 ? 0 : truncated);
    }

    public static double HaggleRoll(double seed, string dayKey, string merchantId, string requestId, double round)
    {
        // JS `Math.trunc(Number(seed) || 0)`: falsy/NaN seed collapses to 0, Infinity stays Infinity.
        var seedValue = double.IsNaN(seed) || seed == 0 ? 0 : seed;
        var seedText = JsTruncText(seedValue);
        var roundText = JsTruncText(round);
        var key = $"{seedText}|{dayKey}|{merchantId}|{requestId}|{roundText}";
        return SimHash.String(key) % 100;
    }

    public static HaggleResolution ResolveHaggle(JsonObject? stateInput, JsonObject input)
    {
        var merchantId = Str(input["merchantId"]) ?? "";
        var dayKey = Str(input["dayKey"]) ?? "";
        var requestId = Str(input["requestId"]) ?? "";
        JsonObject baseState;
        if (stateInput is null || Str(stateInput["merchantId"]) != merchantId || Str(stateInput["dayKey"]) != dayKey)
            baseState = InitialHaggleState(new JsonObject { ["merchantId"] = merchantId, ["dayKey"] = dayKey });
        else
        {
            baseState = CloneObj(stateInput);
            baseState["results"] = stateInput["results"] is JsonObject existing ? CloneObj(existing) : new JsonObject();
        }
        var roundValue = input["round"] is null ? 0 : (TryNumber(input["round"], out var rv) ? rv : 0);
        if (roundValue == 0 || double.IsNaN(roundValue)) roundValue = 1; // JS `input.round || 1`
        var round = Math.Max(1, JsRound(roundValue));
        var key = $"{dayKey}|{merchantId}|{requestId}|{NumText(round)}";
        var results = baseState["results"] as JsonObject ?? new JsonObject();
        if (results.TryGetPropertyValue(key, out var cachedNode) && cachedNode is JsonObject cached)
        {
            var cachedAccepted = cached["accepted"] is JsonValue ca && ca.TryGetValue<bool>(out var cab) && cab;
            var cachedRoll = TryNumber(cached["roll"], out var cr) ? cr : 0;
            return new HaggleResolution(cachedAccepted, cachedRoll, Str(cached["levelId"]) ?? "", baseState);
        }
        var roundsLeftBefore = TryNumber(baseState["roundsLeft"], out var rlb) ? rlb : 0;
        var patienceBefore = TryNumber(baseState["patience"], out var pb) ? pb : 0;
        var bestBefore = Str(baseState["bestLevelId"]) ?? "";
        if (roundsLeftBefore <= 0)
        {
            var lockedState = CloneObj(baseState);
            lockedState["locked"] = true;
            return new HaggleResolution(false, -1, bestBefore, lockedState, "no_rounds");
        }
        if (Truthy(baseState["locked"]))
            return new HaggleResolution(false, -1, bestBefore, baseState, "locked");
        var seed = TryNumber(input["seed"], out var sv) ? sv : double.NaN;
        var roll = HaggleRoll(seed, dayKey, merchantId, requestId, round);
        var difficulty = input.ContainsKey("difficulty") && input["difficulty"] is not null
            ? (TryNumber(input["difficulty"], out var dv) ? dv : double.NaN)
            : 45;
        var threshold = Math.Max(0, Math.Min(100, difficulty));
        var accepted = roll >= threshold;
        var patience = accepted ? patienceBefore : Math.Max(0, patienceBefore - 1);
        var roundsLeft = Math.Max(0, roundsLeftBefore - 1);
        string? targetLevel = null;
        if (input.ContainsKey("targetLevelId") && input["targetLevelId"] is not null) targetLevel = Str(input["targetLevelId"]);
        var levelId = accepted ? (targetLevel ?? bestBefore) : bestBefore;
        var locked = patience <= 0 || roundsLeft <= 0;
        var record = new JsonObject
        {
            ["requestId"] = requestId,
            ["round"] = round,
            ["roll"] = roll,
            ["accepted"] = accepted,
            ["levelId"] = levelId,
            ["patience"] = patience,
            ["roundsLeft"] = roundsLeft,
            ["locked"] = locked,
        };
        var merged = CloneObj(results);
        merged[key] = record;
        var entries = merged.ToList();
        if (entries.Count > 32) entries = entries.Skip(entries.Count - 32).ToList();
        var kept = new JsonObject();
        foreach (var pair in entries) kept[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
        var next = new JsonObject
        {
            ["merchantId"] = merchantId,
            ["dayKey"] = dayKey,
            ["patience"] = patience,
            ["roundsLeft"] = roundsLeft,
            ["bestLevelId"] = levelId,
            ["locked"] = locked,
            ["results"] = kept,
        };
        return new HaggleResolution(accepted, roll, levelId, next);
    }
}
