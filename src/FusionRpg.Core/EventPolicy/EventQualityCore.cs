using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.EventPolicy;

/// <summary>
/// W12 T12.2 deterministic per-session quality state/event-time decay/update
/// ported from Story Teller bridge gm-machine/qualities.mjs. No wall clock:
/// time advances only with event.ts; quality updates evaluate closed conditions.
/// </summary>
public static class EventQualityCore
{
    public const int RecentHistoryLimit = 64;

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

    public static double Clamp(double value, double min, double max)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return min;
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }

    public static JsonObject CreateQualityState(JsonArray qualityDefs)
    {
        var values = new JsonObject();
        foreach (var node in qualityDefs.OfType<JsonObject>())
        {
            var id = node["id"] is JsonValue iv && iv.TryGetValue<string>(out var s) ? s : "";
            values[id] = node.ContainsKey("initial") ? JsonNode.Parse(node["initial"]!.ToJsonString()) : null;
        }
        return new JsonObject
        {
            ["values"] = values,
            ["clockMs"] = 0d,
            ["hasClock"] = false,
            ["lastStoryTsMs"] = null,
            ["lastStorySeq"] = 0d,
            ["eventIndex"] = 0d,
            ["recentEvents"] = new JsonArray(),
        };
    }

    static bool ParseEventTs(JsonObject? ev, out double ms)
    {
        ms = 0;
        if (ev?["ts"] is not JsonValue tv || !tv.TryGetValue<string>(out var text) || string.IsNullOrEmpty(text)) return false;
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)) return false;
        ms = parsed.ToUnixTimeMilliseconds();
        return true;
    }

    static string? StrValue(JsonNode? node)
    {
        if (node is null) return null;
        if (node is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        return node is JsonValue ? node.ToString() : null;
    }

    static string EventTypeOf(JsonObject? ev)
    {
        if (ev is null) return "";
        return StrValue(ev["name"]) ?? StrValue(ev["type"]) ?? "";
    }

    public static JsonObject AdvanceEvent(
        JsonObject state, JsonObject? eventNode, JsonArray qualityDefs, JsonObject preset,
        int recentTypesLimit = 12, double? initialSinceStoryMs = null)
    {
        var parsed = ParseEventTs(eventNode, out var parsedMs) ? parsedMs : (double?)null;
        var elapsedMs = 0d;
        double tsMs;
        var hasClock = state["hasClock"] is JsonValue hb && hb.TryGetValue<bool>(out var has) && has;
        var clockMs = Num(state["clockMs"]);
        if (!hasClock)
        {
            tsMs = parsed ?? 0;
            state["clockMs"] = tsMs;
            state["hasClock"] = true;
            elapsedMs = 0;
        }
        else
        {
            tsMs = parsed ?? clockMs;
            var nextClock = Math.Max(clockMs, tsMs);
            elapsedMs = nextClock - clockMs;
            state["clockMs"] = nextClock;
        }
        tsMs = Num(state["clockMs"]);

        var values = state["values"] as JsonObject ?? new JsonObject();
        if (elapsedMs > 0)
        {
            var elapsedMin = elapsedMs / 60_000;
            foreach (var def in qualityDefs.OfType<JsonObject>())
            {
                var id = def["id"] is JsonValue iv && iv.TryGetValue<string>(out var s) ? s : "";
                var current = Num(values[id]);
                var min = Num(def["min"]);
                var max = Num(def["max"]);
                var decay = Num(def["decayPerMinute"]);
                values[id] = Clamp(current - decay * elapsedMin, min, max);
            }
        }

        var eventIndex = Num(state["eventIndex"]) + 1;
        state["eventIndex"] = eventIndex;
        var recentEvents = state["recentEvents"] as JsonArray ?? new JsonArray();
        if (eventNode is not null) recentEvents.Add(JsonNode.Parse(eventNode.ToJsonString()));
        else recentEvents.Add(null);
        while (recentEvents.Count > RecentHistoryLimit) recentEvents.RemoveAt(0);
        state["recentEvents"] = recentEvents;

        if (state["lastStoryTsMs"] is null)
        {
            var initial = initialSinceStoryMs.HasValue && double.IsFinite(initialSinceStoryMs.Value) && initialSinceStoryMs.Value >= 0
                ? initialSinceStoryMs.Value : 0;
            state["lastStoryTsMs"] = Num(state["clockMs"]) - initial;
        }
        var limit = recentTypesLimit > 0 ? recentTypesLimit : 12;
        var recentTypes = new JsonArray();
        var start = Math.Max(0, recentEvents.Count - limit);
        for (var i = recentEvents.Count - 1; i >= start; i--)
            recentTypes.Add(EventTypeOf(recentEvents[i] as JsonObject));
        var context = new JsonObject
        {
            ["sessionId"] = eventNode is not null && eventNode.ContainsKey("sessionId")
                ? JsonNode.Parse(eventNode["sessionId"]?.ToJsonString() ?? "null") : null,
            ["decisionSeq"] = eventNode is not null && eventNode["seq"] is JsonNode seqNode && seqNode is not null
                ? JsonNode.Parse(seqNode.ToJsonString()) : 0d,
            ["eventIndex"] = eventIndex,
            ["sinceStoryMs"] = Math.Max(0, Num(state["clockMs"]) - Num(state["lastStoryTsMs"])),
            ["lastStorySeq"] = Num(state["lastStorySeq"]),
            ["recentTypes"] = recentTypes,
            ["preset"] = new JsonObject
            {
                ["id"] = preset.ContainsKey("id") && preset["id"] is not null ? JsonNode.Parse(preset["id"]!.ToJsonString()) : null,
                ["thresholds"] = preset.ContainsKey("thresholds") && preset["thresholds"] is not null
                    ? JsonNode.Parse(preset["thresholds"]!.ToJsonString()) : null,
            },
            ["clockMs"] = Num(state["clockMs"]),
        };

        var currentEventName = EventTypeOf(eventNode);
        foreach (var def in qualityDefs.OfType<JsonObject>())
        {
            var id = def["id"] is JsonValue iv && iv.TryGetValue<string>(out var s) ? s : "";
            if (def["updates"] is not JsonArray updates) continue;
            foreach (var update in updates.OfType<JsonObject>())
            {
                var onList = new List<string>();
                if (update["on"] is JsonArray onArr)
                    foreach (var n in onArr) { var os = StrValue(n); if (os is not null) onList.Add(os); }
                else { var onStr = StrValue(update["on"]); if (onStr is not null) onList.Add(onStr); }
                var matches = onList.Contains("*") || onList.Contains(currentEventName);
                if (!matches) continue;
                if (update.ContainsKey("when"))
                {
                    var baseEnv = new JsonObject
                    {
                        ["qualities"] = JsonNode.Parse(values.ToJsonString()),
                        ["context"] = JsonNode.Parse(context.ToJsonString()),
                        ["recentEvents"] = JsonNode.Parse(recentEvents.ToJsonString()),
                    };
                    var env = EventConditionCore.BuildEventEnv(eventNode, baseEnv);
                    if (!EventConditionCore.EvaluateCondition(update["when"], env)) continue;
                }
                var current = Num(values[id]);
                double next;
                if (update.ContainsKey("set")) next = Num(update["set"]);
                else if (update.ContainsKey("add")) next = current + Num(update["add"]);
                else next = double.NaN;
                var min = Num(def["min"]);
                var max = Num(def["max"]);
                values[id] = Clamp(next, min, max);
            }
        }

        return new JsonObject
        {
            ["clockMs"] = Num(state["clockMs"]),
            ["elapsedMs"] = elapsedMs,
            ["tsMs"] = tsMs,
            ["context"] = JsonNode.Parse(context.ToJsonString()),
            ["values"] = JsonNode.Parse(values.ToJsonString()),
        };
    }

    public static JsonObject ResetQualityState(JsonObject state, JsonArray qualityDefs)
    {
        var fresh = CreateQualityState(qualityDefs);
        foreach (var key in state.Select(p => p.Key).ToList()) state.Remove(key);
        foreach (var pair in fresh) state[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
        return state;
    }
}
