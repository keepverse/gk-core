using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.EventPolicy;

/// <summary>
/// W12 T12.2 deterministic per-session cooldown/trigger/digest budget ported
/// from Story Teller bridge gm-machine/budget.mjs. Event-time only; caller
/// passes monotonic nowMs. State is a plain JSON object (maps serialized).
/// </summary>
public static class EventBudgetCore
{
    public const int MaxKeysPerRule = 256;

    static JsonObject O() => new();
    static JsonArray Arr() => new();

    public static JsonObject CreateBudgetState() => new()
    {
        ["ruleLast"] = O(),
        ["categoryLast"] = O(),
        ["keyLast"] = O(),
        ["ruleWindow"] = O(),
        ["budget"] = new JsonObject { ["trigger"] = Arr(), ["digest"] = Arr() },
    };

    static bool Present(JsonObject? o, string key) => o is not null && o.ContainsKey(key) && o[key] is not null;

    public static string? KeyToString(JsonNode? value)
    {
        if (value is null) return null;
        if (value is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsNumber(d);
            if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
        }
        if (value is JsonObject or JsonArray) return value.ToJsonString();
        return value.ToJsonString();
    }

    static string JsNumber(double d)
    {
        if (double.IsNaN(d) || double.IsInfinity(d)) return "null";
        if (Math.Floor(d) == d && Math.Abs(d) < 1e21)
            return ((long)d).ToString(CultureInfo.InvariantCulture);
        return d.ToString("R", CultureInfo.InvariantCulture);
    }

    static double Num(JsonNode? node, double fallback = 0)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
        }
        return fallback;
    }

    static JsonNode? Get(JsonObject? o, string key) => o is not null && o.ContainsKey(key) ? o[key] : null;

    public static JsonObject EffectiveCooldowns(JsonObject rule, JsonObject? preset)
    {
        var cooldown = rule["cooldown"] as JsonObject ?? O();
        double categoryFallback = 0;
        if (preset?["categoryCooldowns"] is JsonObject cats)
            categoryFallback = Num(cats[rule["category"] is JsonValue cv && cv.TryGetValue<string>(out var cat) ? cat : ""], 0);
        var categoryNode = Present(cooldown, "categoryMs") ? cooldown["categoryMs"] : null;
        var categoryMs = categoryNode is not null ? Num(categoryNode) : categoryFallback;
        var result = new JsonObject
        {
            ["ruleMs"] = Present(cooldown, "ruleMs") ? Num(cooldown["ruleMs"]) : 0,
            ["categoryMs"] = categoryMs,
            ["keyMs"] = Present(cooldown, "keyMs") ? Num(cooldown["keyMs"]) : 0,
        };
        if (Present(cooldown, "key")) result["key"] = JsonNode.Parse(cooldown["key"]!.ToJsonString());
        if (Present(cooldown, "maxPerWindow")) result["maxPerWindow"] = JsonNode.Parse(cooldown["maxPerWindow"]!.ToJsonString());
        if (Present(cooldown, "windowMs")) result["windowMs"] = JsonNode.Parse(cooldown["windowMs"]!.ToJsonString());
        return result;
    }

    static JsonArray ActiveWindow(JsonArray? timestamps, double nowMs, double windowMs)
    {
        if (timestamps is null) return Arr();
        var cut = 0;
        while (cut < timestamps.Count && nowMs - Num(timestamps[cut]) >= windowMs) cut++;
        for (var i = 0; i < cut; i++) timestamps.RemoveAt(0);
        return timestamps;
    }

    public static JsonObject CheckCooldown(JsonObject rule, JsonObject? preset, JsonObject state,
        double nowMs, JsonNode? keyValue = null)
    {
        var cd = EffectiveCooldowns(rule, preset);
        var checks = new JsonObject
        {
            ["rule"] = new JsonObject { ["blocked"] = false, ["remainingMs"] = 0d, ["cooldownMs"] = Num(cd["ruleMs"]) },
            ["category"] = new JsonObject { ["blocked"] = false, ["remainingMs"] = 0d, ["cooldownMs"] = Num(cd["categoryMs"]) },
            ["key"] = new JsonObject { ["blocked"] = false, ["remainingMs"] = 0d, ["cooldownMs"] = Num(cd["keyMs"]), ["keyValue"] = null },
            ["window"] = new JsonObject
            {
                ["blocked"] = false, ["remainingMs"] = 0d, ["count"] = 0,
                ["maxPerWindow"] = cd.ContainsKey("maxPerWindow") ? JsonNode.Parse(cd["maxPerWindow"]!.ToJsonString()) : null,
                ["windowMs"] = cd.ContainsKey("windowMs") ? JsonNode.Parse(cd["windowMs"]!.ToJsonString()) : null,
            },
        };
        var blocks = new List<string>();
        var ruleId = rule["id"] is JsonValue idv && idv.TryGetValue<string>(out var id) ? id : "";
        var category = rule["category"] is JsonValue catv && catv.TryGetValue<string>(out var cat) ? cat : "";
        var ruleMs = Num(cd["ruleMs"]);
        var categoryMs = Num(cd["categoryMs"]);
        var keyMs = Num(cd["keyMs"]);
        var ruleLast = state["ruleLast"] as JsonObject ?? O();
        if (ruleMs > 0 && ruleLast.ContainsKey(ruleId))
        {
            var remaining = ruleMs - (nowMs - Num(ruleLast[ruleId]));
            if (remaining > 0)
            {
                ((JsonObject)checks["rule"]!)["blocked"] = true;
                ((JsonObject)checks["rule"]!)["remainingMs"] = remaining;
                blocks.Add("rule");
            }
        }
        var catLast = state["categoryLast"] as JsonObject ?? O();
        if (categoryMs > 0 && catLast.ContainsKey(category))
        {
            var remaining = categoryMs - (nowMs - Num(catLast[category]));
            if (remaining > 0)
            {
                ((JsonObject)checks["category"]!)["blocked"] = true;
                ((JsonObject)checks["category"]!)["remainingMs"] = remaining;
                blocks.Add("category");
            }
        }
        var keyString = KeyToString(keyValue);
        ((JsonObject)checks["key"]!)["keyValue"] = keyString;
        var keyLast = state["keyLast"] as JsonObject ?? O();
        var hasKey = cd.ContainsKey("key") && KeyToString(cd["key"]) is { Length: > 0 };
        if (hasKey && keyString is not null && keyMs > 0)
        {
            if (keyLast[ruleId] is JsonObject map && map.ContainsKey(keyString))
            {
                var remaining = keyMs - (nowMs - Num(map[keyString]));
                if (remaining > 0)
                {
                    ((JsonObject)checks["key"]!)["blocked"] = true;
                    ((JsonObject)checks["key"]!)["remainingMs"] = remaining;
                    blocks.Add("key");
                }
            }
        }
        if (cd.ContainsKey("maxPerWindow") && cd.ContainsKey("windowMs"))
        {
            var windowMs = Num(cd["windowMs"]);
            var maxPerWindow = Num(cd["maxPerWindow"]);
            var ruleWindow = state["ruleWindow"] as JsonObject ?? O();
            var timestamps = ruleWindow[ruleId] as JsonArray;
            var pruned = timestamps is null ? Arr() : ActiveWindow(timestamps, nowMs, windowMs);
            if (timestamps is null) ruleWindow[ruleId] = pruned;
            var windowCheck = (JsonObject)checks["window"]!;
            windowCheck["count"] = pruned.Count;
            if (pruned.Count >= maxPerWindow)
            {
                windowCheck["blocked"] = true;
                if (windowMs == 0) windowCheck["remainingMs"] = 0d;
                else if (pruned.Count > 0 && windowMs > 0)
                    windowCheck["remainingMs"] = Math.Max(0, windowMs - (nowMs - Num(pruned[0])));
                blocks.Add("window");
            }
        }
        return new JsonObject
        {
            ["allowed"] = blocks.Count == 0,
            ["blockedBy"] = blocks.Count > 0 ? blocks[0] : null,
            ["blocks"] = new JsonArray(blocks.Select(s => (JsonNode?)s).ToArray()),
            ["checks"] = checks,
            ["cooldowns"] = cd,
        };
    }

    public static JsonObject CheckCooldownFromRule(JsonObject rule, JsonObject? preset, JsonObject state,
        double nowMs, JsonNode? keyValue = null) => CheckCooldown(rule, preset, state, nowMs, keyValue);

    public static void RecordCooldown(JsonObject rule, JsonObject? preset, JsonObject state,
        double nowMs, JsonNode? keyValue = null)
    {
        var cd = EffectiveCooldowns(rule, preset);
        var ruleId = rule["id"] is JsonValue idv && idv.TryGetValue<string>(out var id) ? id : "";
        var category = rule["category"] is JsonValue catv && catv.TryGetValue<string>(out var cat) ? cat : "";
        var ruleLast = state["ruleLast"] as JsonObject ?? (JsonObject)(state["ruleLast"] = O());
        ruleLast[ruleId] = nowMs;
        var catLast = state["categoryLast"] as JsonObject ?? (JsonObject)(state["categoryLast"] = O());
        catLast[category] = nowMs;
        var keyString = KeyToString(keyValue);
        var hasKey = cd.ContainsKey("key") && KeyToString(cd["key"]) is { Length: > 0 };
        if (hasKey && keyString is not null)
        {
            var keyLast = state["keyLast"] as JsonObject ?? (JsonObject)(state["keyLast"] = O());
            var map = keyLast[ruleId] as JsonObject ?? (JsonObject)(keyLast[ruleId] = O());
            if (map.ContainsKey(keyString)) map.Remove(keyString);
            map[keyString] = nowMs;
            while (map.Count > MaxKeysPerRule)
            {
                var oldest = map.First().Key;
                map.Remove(oldest);
            }
        }
        if (cd.ContainsKey("maxPerWindow") && cd.ContainsKey("windowMs"))
        {
            var ruleWindow = state["ruleWindow"] as JsonObject ?? (JsonObject)(state["ruleWindow"] = O());
            var timestamps = ruleWindow[ruleId] as JsonArray ?? (JsonArray)(ruleWindow[ruleId] = Arr());
            ActiveWindow(timestamps, nowMs, Num(cd["windowMs"]));
            timestamps.Add(nowMs);
        }
    }

    static JsonObject CheckOneBudget(JsonArray timed, JsonObject presetBudget, string maxKey, string gapKey, double nowMs)
    {
        var windowMs = Num(presetBudget["windowMs"]);
        var max = Num(presetBudget[maxKey]);
        var gapMs = Num(presetBudget[gapKey]);
        var pruned = ActiveWindow(timed, nowMs, windowMs);
        var count = pruned.Count;
        double? last = count > 0 ? Num(pruned[count - 1]) : null;
        var blocked = false;
        string? reason = null;
        double remainingMs = 0;
        if (count >= max)
        {
            blocked = true;
            reason = "count";
            remainingMs = pruned.Count > 0 ? Math.Max(0, windowMs - (nowMs - Num(pruned[0]))) : windowMs;
        }
        else if (last.HasValue && nowMs - last.Value < gapMs)
        {
            blocked = true;
            reason = "gap";
            remainingMs = gapMs - (nowMs - last.Value);
        }
        return new JsonObject
        {
            ["allowed"] = !blocked,
            ["blocked"] = blocked,
            ["reason"] = reason,
            ["count"] = count,
            ["max"] = max,
            ["gapMs"] = gapMs,
            ["windowMs"] = windowMs,
            ["remainingMs"] = remainingMs,
        };
    }

    static JsonObject BudgetStateBudget(JsonObject state) =>
        state["budget"] as JsonObject ?? (JsonObject)(state["budget"] = new JsonObject { ["trigger"] = Arr(), ["digest"] = Arr() });

    public static JsonObject CheckBudget(string action, JsonObject preset, JsonObject state, double nowMs)
    {
        var b = preset["budget"] as JsonObject ?? O();
        var budgetState = BudgetStateBudget(state);
        if (action == "trigger_story")
        {
            var timed = budgetState["trigger"] as JsonArray ?? (JsonArray)(budgetState["trigger"] = Arr());
            return CheckOneBudget(timed, b, "maxTriggerStory", "minTriggerGapMs", nowMs);
        }
        if (action == "digest")
        {
            var timed = budgetState["digest"] as JsonArray ?? (JsonArray)(budgetState["digest"] = Arr());
            return CheckOneBudget(timed, b, "maxDigest", "minDigestGapMs", nowMs);
        }
        return new JsonObject
        {
            ["allowed"] = true, ["blocked"] = false, ["reason"] = null, ["count"] = 0,
            ["max"] = null, ["gapMs"] = 0d, ["windowMs"] = 0d, ["remainingMs"] = 0d,
        };
    }

    public static void RecordBudget(string action, JsonObject preset, JsonObject state, double nowMs)
    {
        var b = preset["budget"] as JsonObject ?? O();
        var budgetState = BudgetStateBudget(state);
        var windowMs = Num(b["windowMs"]);
        if (action == "trigger_story")
        {
            var timed = budgetState["trigger"] as JsonArray ?? (JsonArray)(budgetState["trigger"] = Arr());
            ActiveWindow(timed, nowMs, windowMs);
            timed.Add(nowMs);
        }
        else if (action == "digest")
        {
            var timed = budgetState["digest"] as JsonArray ?? (JsonArray)(budgetState["digest"] = Arr());
            ActiveWindow(timed, nowMs, windowMs);
            timed.Add(nowMs);
        }
    }

    public static JsonObject ApplyBudgetGate(string action, JsonObject preset, JsonObject state, double nowMs)
    {
        if (action == "trigger_story")
        {
            var triggerCheck = CheckBudget("trigger_story", preset, state, nowMs);
            if (triggerCheck["allowed"] is JsonValue tv && tv.TryGetValue<bool>(out var ok) && ok)
                return new JsonObject
                {
                    ["action"] = "trigger_story", ["outcome"] = null, ["downgradedFrom"] = null,
                    ["checks"] = new JsonObject { ["trigger"] = JsonNode.Parse(triggerCheck.ToJsonString()) },
                };
            var digestCheck = CheckBudget("digest", preset, state, nowMs);
            var digestOk = digestCheck["allowed"] is JsonValue dv && dv.TryGetValue<bool>(out var dok) && dok;
            return new JsonObject
            {
                ["action"] = digestOk ? "digest" : "fold",
                ["outcome"] = "budget_exhausted",
                ["downgradedFrom"] = "trigger_story",
                ["checks"] = new JsonObject
                {
                    ["trigger"] = JsonNode.Parse(triggerCheck.ToJsonString()),
                    ["digest"] = JsonNode.Parse(digestCheck.ToJsonString()),
                },
            };
        }
        if (action == "digest")
        {
            var digestCheck = CheckBudget("digest", preset, state, nowMs);
            var digestOk = digestCheck["allowed"] is JsonValue dv && dv.TryGetValue<bool>(out var dok) && dok;
            if (digestOk)
                return new JsonObject
                {
                    ["action"] = "digest", ["outcome"] = null, ["downgradedFrom"] = null,
                    ["checks"] = new JsonObject { ["digest"] = JsonNode.Parse(digestCheck.ToJsonString()) },
                };
            return new JsonObject
            {
                ["action"] = "fold", ["outcome"] = "budget_exhausted", ["downgradedFrom"] = "digest",
                ["checks"] = new JsonObject { ["digest"] = JsonNode.Parse(digestCheck.ToJsonString()) },
            };
        }
        return new JsonObject { ["action"] = action, ["outcome"] = null, ["downgradedFrom"] = null, ["checks"] = O() };
    }
}
