using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.EventPolicy;

public sealed class EventPolicySession
{
    public string SessionId { get; set; } = "";
    public string SeedRef { get; set; } = "";
    public JsonObject QualityState { get; }
    public JsonObject BudgetState { get; }
    public double? InitialSinceStoryMs { get; set; }
    public JsonObject? LastExplain { get; set; }

    public EventPolicySession(JsonObject pack, string sessionId, string seedRef)
    {
        SessionId = sessionId;
        SeedRef = seedRef;
        QualityState = EventQualityCore.CreateQualityState(pack["qualities"] as JsonArray ?? new JsonArray());
        BudgetState = EventBudgetCore.CreateBudgetState();
    }

    public JsonObject CreateQualityStateForReset(JsonObject pack) =>
        EventQualityCore.CreateQualityState(pack["qualities"] as JsonArray ?? new JsonArray());

    public void ResetSession(JsonObject pack)
    {
        QualityState.Clear();
        var fresh = CreateQualityStateForReset(pack);
        foreach (var pair in fresh) QualityState[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
        BudgetState.Clear();
        var budget = EventBudgetCore.CreateBudgetState();
        foreach (var pair in budget) BudgetState[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
        LastExplain = null;
    }
}

/// <summary>
/// W12 T12.2 deterministic GM Machine L0 decision policy ported from Story Teller
/// bridge gm-machine/policy.mjs: data-driven rules + qualities + deterministic
/// RNG + per-session cooldown/budget. Host loader/random session-seed generation
/// stays Story Teller shell; this core receives a normalized pack/preset/seed.
/// </summary>
public static class EventPolicyCore
{
    public const string GMPolicyName = "gm-machine";
    public const int DefaultMaxSessions = 16;

    static JsonNode? Clone(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static string? Str(JsonNode? n)
    {
        if (n is null) return null;
        if (n is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        return n is JsonValue ? n.ToString() : null;
    }
    static double Num(JsonNode? n, double fallback = 0)
    {
        if (n is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
        }
        return fallback;
    }
    static double? NumOrNull(JsonNode? n)
    {
        if (n is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
        }
        return null;
    }
    static string JsNumber(double d)
    {
        if (Math.Floor(d) == d && Math.Abs(d) < 1e21)
            return ((long)d).ToString(CultureInfo.InvariantCulture);
        return d.ToString("R", CultureInfo.InvariantCulture);
    }
    static double Clamp01(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return 0;
        if (value < 0) return 0;
        if (value > 1) return 1;
        return value;
    }
    static string EventTypePolicy(JsonObject? ev)
    {
        if (ev is null) return "";
        return Str(ev["type"]) ?? Str(ev["name"]) ?? "";
    }
    static long SeqOf(JsonNode? node)
    {
        var d = NumOrNull(node) ?? 0;
        return (long)d;
    }

    static JsonObject ContextSnapshot(JsonObject context)
    {
        var preset = context["preset"] as JsonObject ?? new JsonObject();
        var snapshot = new JsonObject
        {
            ["sessionId"] = context.ContainsKey("sessionId") && context["sessionId"] is not null ? Clone(context["sessionId"]) : null,
            ["decisionSeq"] = Clone(context["decisionSeq"]),
            ["eventIndex"] = Clone(context["eventIndex"]),
            ["sinceStoryMs"] = Clone(context["sinceStoryMs"]),
            ["lastStorySeq"] = Clone(context["lastStorySeq"]),
            ["recentTypes"] = Clone(context["recentTypes"]),
            ["preset"] = new JsonObject
            {
                ["id"] = preset.ContainsKey("id") && preset["id"] is not null ? Clone(preset["id"]) : null,
                ["thresholds"] = preset.ContainsKey("thresholds") && preset["thresholds"] is JsonObject th
                    ? CloneObj(th) : new JsonObject(),
            },
            ["clockMs"] = Clone(context["clockMs"]),
        };
        return snapshot;
    }

    public static JsonObject DecideEvent(
        JsonObject pack, JsonObject preset, EventPolicySession session, JsonObject eventNode)
    {
        var defaults = pack["defaults"] as JsonObject ?? new JsonObject();
        var recentLimit = defaults["recentTypesLimit"] is JsonNode rl && NumOrNull(rl) is > 0 ? (int)NumOrNull(rl)!.Value : 12;
        var qualityResult = EventQualityCore.AdvanceEvent(
            session.QualityState, eventNode, pack["qualities"] as JsonArray ?? new JsonArray(), preset,
            recentLimit, session.InitialSinceStoryMs);
        var nowMs = Num(qualityResult["clockMs"]);
        var context = qualityResult["context"] as JsonObject ?? new JsonObject();
        var values = qualityResult["values"] as JsonObject ?? new JsonObject();
        var eventName = EventTypePolicy(eventNode);
        var eventSession = Str(eventNode["sessionId"]) ?? session.SessionId;
        var eventSeqDouble = Num(eventNode["seq"], 0);
        var eventSeqNode = eventNode.ContainsKey("seq") && eventNode["seq"] is JsonNode seqNode && seqNode is not null
            ? Clone(seqNode) : JsonValue.Create(0d);
        var eventSeq = (long)eventSeqDouble;
        var eventId = Str(eventNode["id"]) ?? $"evt-{eventSession}-{(eventSeqNode is JsonValue sv && sv.TryGetValue<double>(out var sd) ? JsNumber(sd) : JsNumber(eventSeqDouble))}";
        var envBase = new JsonObject
        {
            ["qualities"] = CloneObj(values),
            ["context"] = CloneObj(context),
            ["recentEvents"] = session.QualityState["recentEvents"] is JsonArray rr ? (JsonArray)Clone(rr)! : new JsonArray(),
        };
        var env = EventConditionCore.BuildEventEnv(eventNode, envBase);
        var disabledSet = new HashSet<string>(StringComparer.Ordinal);
        if (preset["disabledRules"] is JsonArray disabled)
            foreach (var n in disabled) if (Str(n) is string ds) disabledSet.Add(ds);

        var entries = new JsonArray();
        var matchedEntries = new List<JsonObject>();
        var eligible = new List<(JsonObject Rule, JsonObject Entry, double Weight, JsonNode? KeyValue, double? ChanceRoll)>();

        foreach (var rule in (pack["rules"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            var ruleId = Str(rule["id"]) ?? "";
            var entry = new JsonObject
            {
                ["ruleId"] = ruleId,
                ["category"] = rule.ContainsKey("category") && rule["category"] is not null ? Clone(rule["category"]) : null,
                ["version"] = rule.ContainsKey("version") && rule["version"] is not null ? Clone(rule["version"]) : null,
                ["priority"] = rule.ContainsKey("priority") && rule["priority"] is not null ? Clone(rule["priority"]) : null,
                ["action"] = rule.ContainsKey("action") && rule["action"] is not null ? Clone(rule["action"]) : null,
                ["ruleEnabled"] = !(rule["enabled"] is JsonValue evb && evb.TryGetValue<bool>(out var eb) && !eb),
                ["presetDisabled"] = disabledSet.Contains(ruleId),
                ["matched"] = false,
                ["blocked"] = null,
                ["eligible"] = false,
                ["selected"] = false,
            };
            entries.Add(entry);
            if (entry["ruleEnabled"]!.GetValue<bool>() is false)
            {
                entry["blocked"] = "rule_disabled";
                continue;
            }
            if (entry["presetDisabled"]!.GetValue<bool>())
            {
                entry["blocked"] = "preset_disabled";
                continue;
            }
            var matched = EventConditionCore.EvaluateCondition(rule["when"], env);
            if (!matched)
            {
                entry["blocked"] = "no_match";
                continue;
            }
            entry["matched"] = true;
            matchedEntries.Add(entry);
            var cooldown = rule["cooldown"] as JsonObject;
            JsonNode? keyValue = null;
            var hasKeyPath = cooldown is not null && cooldown.ContainsKey("key") && Str(cooldown["key"]) is { Length: > 0 };
            if (hasKeyPath && EventConditionCore.TryResolvePath(Str(cooldown!["key"]), env, out var resolvedKey))
                keyValue = resolvedKey is null ? null : Clone(resolvedKey);
            entry["cooldownKeyValue"] = keyValue is null ? null : Clone(keyValue);
            var cooldownResult = EventBudgetCore.CheckCooldown(rule, preset, session.BudgetState, nowMs, keyValue is null ? null : Clone(keyValue));
            entry["cooldown"] = Clone(cooldownResult);
            if (!(cooldownResult["allowed"] is JsonValue av && av.TryGetValue<bool>(out var allowed) && allowed))
            {
                entry["blocked"] = "cooldown";
                entry["blockedBy"] = cooldownResult["blockedBy"] is JsonNode bb && bb is not null ? Clone(bb) : null;
                continue;
            }
            var effectiveChance = Clamp01(Num(rule.ContainsKey("chance") && rule["chance"] is not null ? rule["chance"] : JsonValue.Create(1), 1)
                * Num(preset.ContainsKey("chanceMultiplier") && preset["chanceMultiplier"] is not null ? preset["chanceMultiplier"] : JsonValue.Create(1), 1));
            entry["effectiveChance"] = effectiveChance;
            double? chanceRollValue = null;
            if (effectiveChance < 1)
            {
                chanceRollValue = EventRngCore.ChanceRoll(session.SeedRef, eventSession, eventSeq, ruleId, eventId);
                entry["chanceRoll"] = chanceRollValue.Value;
                entry["chance"] = new JsonObject
                {
                    ["roll"] = chanceRollValue.Value, ["threshold"] = effectiveChance, ["passed"] = chanceRollValue.Value < effectiveChance,
                };
                if (!(chanceRollValue.Value < effectiveChance))
                {
                    entry["blocked"] = "chance_failed";
                    continue;
                }
            }
            else
            {
                entry["chance"] = new JsonObject { ["roll"] = null, ["threshold"] = effectiveChance, ["passed"] = true };
            }
            var baseWeight = NumOrNull(rule["weight"]) ?? double.NaN;
            var ruleWeight = preset["ruleWeights"] is JsonObject rw && rw.ContainsKey(ruleId) && rw[ruleId] is not null
                ? Num(rw[ruleId], 1) : 1;
            var category = Str(rule["category"]) ?? "";
            var categoryWeight = preset["categoryWeights"] is JsonObject cw && cw.ContainsKey(category) && cw[category] is not null
                ? Num(cw[category], 1) : 1;
            var effectiveWeight = baseWeight * ruleWeight * categoryWeight;
            entry["weights"] = new JsonObject
            {
                ["base"] = double.IsNaN(baseWeight) ? null : baseWeight,
                ["ruleWeight"] = ruleWeight,
                ["categoryWeight"] = categoryWeight,
                ["effective"] = double.IsNaN(effectiveWeight) || double.IsInfinity(effectiveWeight) ? null : effectiveWeight,
            };
            if (double.IsNaN(effectiveWeight) || double.IsInfinity(effectiveWeight) || !(effectiveWeight > 0))
            {
                entry["blocked"] = "zero_weight";
                continue;
            }
            entry["eligible"] = true;
            entry["effectiveWeight"] = effectiveWeight;
            eligible.Add((rule, entry, effectiveWeight, keyValue is null ? null : Clone(keyValue), chanceRollValue));
        }

        var contextSnapshot = ContextSnapshot(context);
        var baseExplain = new JsonObject
        {
            ["sessionId"] = eventSession,
            ["seq"] = Clone(eventSeqNode),
            ["eventId"] = eventId,
            ["eventName"] = eventName,
            ["presetId"] = preset.ContainsKey("id") && preset["id"] is not null ? Clone(preset["id"]) : null,
            ["seedRef"] = session.SeedRef,
            ["matchedRuleIds"] = new JsonArray(matchedEntries.Select(e => (JsonNode?)(Str(e["ruleId"]) ?? "")).ToArray()),
            ["eligibleRuleIds"] = new JsonArray(eligible.Select(i => (JsonNode?)(Str(i.Rule["id"]) ?? "")).ToArray()),
            ["qualityValues"] = CloneObj(values),
            ["context"] = contextSnapshot,
            ["rules"] = entries,
        };

        if (eligible.Count == 0)
        {
            var reason = "no_rule";
            if (matchedEntries.Count > 0)
            {
                var blocked = new HashSet<string>(StringComparer.Ordinal);
                foreach (var m in matchedEntries)
                    if (Str(m["blocked"]) is string b) blocked.Add(b);
                if (blocked.Contains("chance_failed")) reason = "chance_failed";
                else if (blocked.Contains("cooldown")) reason = "cooldown";
            }
            var action = Str(defaults["noMatchAction"]) ?? "";
            var decision = new JsonObject
            {
                ["action"] = action,
                ["reason"] = reason,
                ["policy"] = GMPolicyName,
                ["ruleId"] = null,
                ["category"] = null,
                ["score"] = null,
                ["rng"] = new JsonObject { ["seedRef"] = session.SeedRef },
            };
            var explain = (JsonObject)Clone(baseExplain)!;
            explain["action"] = action;
            explain["reason"] = reason;
            explain["ruleId"] = null;
            explain["outcome"] = null;
            explain["downgradedFrom"] = null;
            explain["selectedRuleId"] = null;
            explain["topPriority"] = null;
            explain["topTierRuleIds"] = new JsonArray();
            explain["selectRoll"] = null;
            explain["totalWeight"] = 0d;
            explain["budget"] = null;
            session.LastExplain = explain;
            return new JsonObject
            {
                ["decision"] = decision,
                ["explain"] = explain,
            };
        }

        var maxPriority = eligible.Max(i => Num(i.Rule["priority"]));
        var tier = eligible.Where(i => Num(i.Rule["priority"]) == maxPriority)
            .OrderBy(i => Str(i.Rule["id"]) ?? "", StringComparer.Ordinal).ToList();
        var tierIds = new HashSet<string>(tier.Select(i => Str(i.Rule["id"]) ?? ""), StringComparer.Ordinal);
        foreach (var pair in entries.OfType<JsonObject>())
            if (pair["eligible"] is JsonValue evv && evv.TryGetValue<bool>(out var isEligible) && isEligible)
                pair["inTopTier"] = tierIds.Contains(Str(pair["ruleId"]) ?? "");
        var totalWeight = tier.Sum(i => i.Weight);
        var selectRollValue = EventRngCore.SelectRoll(session.SeedRef, eventSession, eventSeq, eventId);
        var target = selectRollValue * totalWeight;
        var cumulative = 0d;
        (JsonObject Rule, JsonObject Entry, double Weight, JsonNode? KeyValue, double? ChanceRoll)? selected = null;
        foreach (var item in tier)
        {
            cumulative += item.Weight;
            if (cumulative > target) { selected = item; break; }
        }
        selected ??= tier[^1];
        var chosen = selected.Value;
        chosen.Entry["selected"] = true;
        var ruleChosen = chosen.Rule;
        var chosenRuleId = Str(ruleChosen["id"]) ?? "";
        var ruleAction = Str(ruleChosen["action"]) ?? "";
        var ruleReason = Str(ruleChosen["reason"]) ?? "";
        var decisionFinal = new JsonObject
        {
            ["action"] = ruleAction,
            ["reason"] = ruleReason,
            ["policy"] = GMPolicyName,
            ["ruleId"] = chosenRuleId,
            ["category"] = ruleChosen.ContainsKey("category") && ruleChosen["category"] is not null ? Clone(ruleChosen["category"]) : null,
            ["score"] = chosen.Weight,
            ["rng"] = new JsonObject
            {
                ["seedRef"] = session.SeedRef,
                ["selectRoll"] = selectRollValue,
            },
        };
        if (chosen.ChanceRoll.HasValue)
            ((JsonObject)decisionFinal["rng"]!)["chanceRoll"] = chosen.ChanceRoll.Value;
        if (ruleChosen["hints"] is JsonObject hints) decisionFinal["hints"] = CloneObj(hints);

        var gate = EventBudgetCore.ApplyBudgetGate(ruleAction, preset, session.BudgetState, nowMs);
        var gateAction = Str(gate["action"]) ?? "";
        if (gateAction != ruleAction)
        {
            decisionFinal["action"] = gateAction;
            decisionFinal["outcome"] = "budget_exhausted";
            decisionFinal["reason"] = gateAction == "fold" ? "budget_exhausted" : ruleReason;
        }
        EventBudgetCore.RecordCooldown(ruleChosen, preset, session.BudgetState, nowMs, chosen.KeyValue);
        EventBudgetCore.RecordBudget(Str(decisionFinal["action"]) ?? "", preset, session.BudgetState, nowMs);
        var finalAction = Str(decisionFinal["action"]) ?? "";
        if (finalAction is "trigger_story" or "digest")
        {
            session.QualityState["lastStoryTsMs"] = nowMs;
            session.QualityState["lastStorySeq"] = Clone(eventSeqNode);
        }

        var explainFinal = (JsonObject)Clone(baseExplain)!;
        explainFinal["rules"] = Clone(entries); // ensure mutated entries serialized
        explainFinal["action"] = finalAction;
        explainFinal["reason"] = Str(decisionFinal["reason"]) ?? "";
        explainFinal["ruleId"] = chosenRuleId;
        explainFinal["requestedAction"] = ruleAction;
        explainFinal["outcome"] = decisionFinal.ContainsKey("outcome") && decisionFinal["outcome"] is not null
            ? Clone(decisionFinal["outcome"]) : null;
        explainFinal["downgradedFrom"] = gate.ContainsKey("downgradedFrom") && gate["downgradedFrom"] is not null
            ? Clone(gate["downgradedFrom"]) : null;
        explainFinal["selectedRuleId"] = chosenRuleId;
        explainFinal["topPriority"] = maxPriority;
        explainFinal["topTierRuleIds"] = new JsonArray(tier.Select(i => (JsonNode?)(Str(i.Rule["id"]) ?? "")).ToArray());
        explainFinal["selectRoll"] = selectRollValue;
        explainFinal["totalWeight"] = totalWeight;
        explainFinal["budget"] = CloneObj(gate);
        explainFinal["score"] = chosen.Weight;
        session.LastExplain = explainFinal;
        return new JsonObject { ["decision"] = decisionFinal, ["explain"] = explainFinal };
    }
}
