using System.Text.Json.Nodes;
using FusionRpg.Core.EventPolicy;
using Xunit;

namespace FusionRpg.Core.Tests.EventPolicy;

public class EventPolicyCoreTests
{
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static JsonNode? Fixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "EventPolicy", "w12-event-policy-golden.json");
        return JsonNode.Parse(File.ReadAllText(path));
    }
    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static long? LongOrNull(JsonNode? n)
    {
        if (n is null) return null;
        if (n is JsonValue v)
        {
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<double>(out var d)) return (long)d;
        }
        return null;
    }
    static JsonObject CleanCtx(JsonObject? ctx)
    {
        if (ctx is null) return new JsonObject();
        var o = (JsonObject)ctx.DeepClone();
        return o;
    }
    static void Same(JsonNode? expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected?.ToJsonString()} actual {actual?.ToJsonString()}");

    [Fact]
    public void Rng_paths_asts_and_evaluation_match_node_golden()
    {
        var fixture = Fixture()!;
        foreach (var rngNode in (JsonArray)fixture["rng"]!)
        {
            var args = (JsonArray)rngNode!["args"]!;
            string? S(int i) => args[i] is null ? null : Str(args[i]);
            long? N(int i) => LongOrNull(args[i]);
            var expectedKey = Str(rngNode["key"]);
            Assert.Equal(expectedKey, EventRngCore.RngKey(S(0), S(1), N(2), S(3), S(4), S(5)));
            Assert.Equal(rngNode["roll"]!.GetValue<double>(), EventRngCore.Roll(S(0), S(1), N(2), S(3), S(4), S(5)), 15);
            Assert.Equal(rngNode["chance"]!.GetValue<double>(), EventRngCore.ChanceRoll(S(0), S(1), N(2), S(4), S(5)), 15);
            Assert.Equal(rngNode["select"]!.GetValue<double>(), EventRngCore.SelectRoll(S(0), S(1), N(2), S(5)), 15);
        }
        foreach (var p in (JsonArray)fixture["paths"]!)
        {
            var path = Str(p!["path"]);
            var ctx = p["ctx"] as JsonObject ?? new JsonObject();
            Same(p["result"], EventConditionCore.ValidatePathJson(path, ctx));
            var expectedThreshold = Str(p["thresholdKey"]);
            Assert.Equal(expectedThreshold, EventConditionCore.ThresholdKeyOf(path));
        }
        foreach (var a in (JsonArray)fixture["asts"]!)
        {
            Same(a!["result"], EventConditionCore.ValidateConditionAst(a["ast"], a["ctx"] as JsonObject));
        }
        var goldenEnv = (JsonObject)fixture["env"]!;
        var eventObj = (JsonObject)goldenEnv["event"]!;
        var baseEnv = (JsonObject)goldenEnv.DeepClone();
        foreach (var key in new[] { "event", "eventName", "payload", "eventTsMs", "qualities", "context", "recentEvents" })
            baseEnv.Remove(key);
        // Base env pieces are restored from the golden env's own sub-objects.
        baseEnv = new JsonObject
        {
            ["qualities"] = JsonNode.Parse(goldenEnv["qualities"]!.ToJsonString()),
            ["context"] = JsonNode.Parse(goldenEnv["context"]!.ToJsonString()),
            ["recentEvents"] = JsonNode.Parse(goldenEnv["recentEvents"]!.ToJsonString()),
        };
        Same(goldenEnv, EventConditionCore.BuildEventEnv(eventObj, baseEnv));
        foreach (var ev in (JsonArray)fixture["evals"]!)
        {
            if (ev!.AsObject().ContainsKey("ast"))
                Assert.Equal(ev["condition"]!.GetValue<bool>(), EventConditionCore.EvaluateCondition(ev["ast"], goldenEnv));
            else
            {
                var path = Str(ev["path"])!;
                var defined = EventConditionCore.TryResolvePath(path, goldenEnv, out var value);
                if (ev["value"] is JsonObject sentinel && sentinel.ContainsKey("__undef"))
                    Assert.False(defined);
                else
                {
                    Assert.True(defined, path);
                    Same(ev["value"], value);
                }
            }
        }
        foreach (var val in (JsonArray)fixture["evalValues"]!)
        {
            var defined = EventConditionCore.TryEvaluateValue(val!["expr"], goldenEnv, out var value);
            Assert.Equal(val["defined"]!.GetValue<bool>(), defined);
            if (defined) Same(val["value"], value);
        }
    }

    [Fact]
    public void Budget_and_qualities_match_node_golden()
    {
        var fixture = Fixture()!;
        var b = (JsonObject)fixture["budget"]!;
        var preset = (JsonObject)b["preset"]!;
        var ruleA = (JsonObject)b["ruleA"]!;
        var ruleB = (JsonObject)b["ruleB"]!;
        var state = EventBudgetCore.CreateBudgetState();
        foreach (var item in (JsonArray)b["steps"]!)
        {
            var step = (JsonObject)item!["step"]!;
            var rule = Str(step["rule"]?["id"]) == "r1" ? ruleA : ruleB;
            var nowMs = step["nowMs"]!.GetValue<double>();
            var kind = Str(step["t"])!;
            var action = Str(step["action"]) ?? "";
            JsonNode? actual = null;
            switch (kind)
            {
                case "checkCooldown":
                    actual = EventBudgetCore.CheckCooldown(rule, preset, state, nowMs, step["keyValue"]?.DeepClone());
                    break;
                case "recordCooldown":
                    EventBudgetCore.RecordCooldown(rule, preset, state, nowMs, step["keyValue"]?.DeepClone());
                    break;
                case "checkBudget":
                    actual = EventBudgetCore.CheckBudget(action, preset, state, nowMs);
                    break;
                case "recordBudget":
                    EventBudgetCore.RecordBudget(action, preset, state, nowMs);
                    break;
                case "applyBudgetGate":
                    actual = EventBudgetCore.ApplyBudgetGate(action, preset, state, nowMs);
                    break;
            }
            if (actual is not null) Same(item["result"], actual);
            else Assert.True(item["result"] is null or JsonObject { Count: 0 });
        }
        Same(b["finalState"], state);

        var q = (JsonObject)fixture["qualities"]!;
        var defs = (JsonArray)q["qualityDefs"]!;
        var qPreset = (JsonObject)q["preset"]!;
        var qState = EventQualityCore.CreateQualityState(defs);
        foreach (var step in (JsonArray)q["steps"]!)
        {
            var input = (JsonObject)step!["input"]!;
            var ev = input["event"] as JsonObject;
            int limit = input["recentTypesLimit"] is JsonValue lv && lv.TryGetValue<int>(out var li) ? li : 12;
            double? initial = input["initialSinceStoryMs"] is JsonValue iv && iv.TryGetValue<double>(out var id) ? id : null;
            var result = EventQualityCore.AdvanceEvent(qState, ev, defs, qPreset, limit, initial);
            Same(step["result"], result);
        }
        Same(q["finalState"], qState);
        var clampExpected = (JsonArray)q["clamp"]!;
        var clampCases = new (double Value, double Min, double Max)[]
        {
            (2, 0, 5), (-1, 0, 5), (9, 0, 5), (double.NaN, 0, 5), (5, 0, 5),
        };
        for (var i = 0; i < clampCases.Length; i++)
        {
            var c = clampCases[i];
            Assert.Equal(clampExpected[i]!.GetValue<double>(), EventQualityCore.Clamp(c.Value, c.Min, c.Max));
        }
    }
    [Fact]
    public void Policy_decisions_explanations_budget_and_qualities_match_node_golden()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "EventPolicy", "w12-policy-golden.json");
        var fixture = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var pack = (JsonObject)fixture["pack"]!;
        var preset = (JsonObject)pack["presets"]![fixture["presetId"]!.GetValue<string>()]!;
        var sessionId = fixture["results"]![0]!["event"]!["sessionId"]!.GetValue<string>();
        var session = new EventPolicySession(pack, sessionId, fixture["seedRef"]!.GetValue<string>());
        foreach (var item in (JsonArray)fixture["results"]!)
        {
            var ev = (JsonObject)item!["event"]!;
            var result = EventPolicyCore.DecideEvent(pack, preset, session, ev);
            Same(item["decision"], result["decision"]);
            Same(item["explain"], result["explain"]);
        }
    }

    [Fact]
    public void Funnel_pipeline_ingest_counts_and_packets_match_node_golden()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "EventPolicy", "w12-funnel-golden.json");
        var fixture = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var pack = (JsonObject)fixture["pack"]!;
        var preset = (JsonObject)pack["presets"]![fixture["presetId"]!.GetValue<string>()]!;
        var funnel = new EventFunnelCore(pack, preset, fixture["seedRef"]!.GetValue<string>(), fixture["limits"] as JsonObject);
        var inputs = (JsonArray)fixture["inputs"]!;
        var expected = (JsonArray)fixture["results"]!;
        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i] as JsonObject;
            var actual = funnel.Ingest(input, "", "vcmi", "2026-01-01T00:00:00.000Z", "2026-01-01T00:00:00.000Z");
            Same(expected[i], actual);
        }
        Same(fixture["counts"], funnel.GetCounts());
    }

}
