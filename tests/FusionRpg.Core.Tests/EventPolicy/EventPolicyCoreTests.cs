using System.Text.Json.Nodes;
using FusionRpg.Core.EventPolicy;
using FusionRpg.Core.Gateway;
using Xunit;

namespace FusionRpg.Core.Tests.EventPolicy;

public class EventPolicyCoreTests
{
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static JsonNode? Fixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "EventPolicy", "w12-event-policy-golden.json");
        return JsonNode.Parse(File.ReadAllText(path));
    }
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

    [Fact]
    public void Gateway_envelope_validation_normalization_fallback_and_handshake_match_node_golden()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "EventPolicy", "w12-gateway-golden.json");
        var fixture = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        foreach (var c in (JsonArray)fixture["requests"]!)
        {
            var actual = new JsonArray(GatewayEnvelopeCore.ValidateInteractionRequest(c!["input"]).Select(e => (JsonNode?)e).ToArray());
            Same(c["errors"], actual);
        }
        foreach (var c in (JsonArray)fixture["normalizedRequests"]!)
        {
            var normalized = GatewayEnvelopeCore.NormalizeInteractionRequest(c!["input"], out var errors);
            if (c["value"] is JsonNode expected) Same(expected, normalized);
            else Same(c["errors"], new JsonArray(errors.Select(e => (JsonNode?)e).ToArray()));
        }
        var req0 = GatewayEnvelopeCore.NormalizeInteractionRequest(fixture["requests"]![0]!["input"]);
        foreach (var c in (JsonArray)fixture["resolutions"]!)
        {
            var input = c!["input"];
            var request = input is JsonObject io2 && io2["requestId"] is JsonValue rv2 && rv2.TryGetValue<string>(out var rid2) && rid2 == "req-1" && io2["kind"] is JsonValue kv && kv.GetValue<string>() == "monster.encounter"
                ? req0 : null;
            var actual = new JsonArray(GatewayEnvelopeCore.ValidateResolution(input, request).Select(e => (JsonNode?)e).ToArray());
            Same(c["errors"], actual);
        }
        Same(fixture["mismatch"], new JsonArray(GatewayEnvelopeCore.ValidateResolution(
            new JsonObject { ["contractVersion"] = 1, ["requestId"] = "req-1", ["kind"] = "monster.encounter", ["engine"] = "vcmi", ["action"] = "leave" },
            GatewayEnvelopeCore.NormalizeInteractionRequest(new JsonObject { ["requestId"] = "other", ["kind"] = "hero.death" })).Select(e => (JsonNode?)e).ToArray()));
        foreach (var c in (JsonArray)fixture["fallbacks"]!)
        {
            var request = c!["request"];
            var opts = c["opts"] as JsonObject;
            var expected = c["result"] as JsonObject;
            var expectedAction = expected is not null && request is JsonObject ro && Str(ro["kind"]) == "battle.resolve" && request["defaultOptions"] is null
                ? "fallback" : null;
            var ok = GatewayEnvelopeCore.TryFallbackResolution(request, opts, "rcpt-fixed", "2026-11-01T00:00:00.000Z", out var actual, out var errors);
            if (c["errors"] is JsonNode expectedErrors)
            {
                Assert.False(ok);
                Same(expectedErrors, new JsonArray(errors.Select(e => (JsonNode?)e).ToArray()));
            }
            else
            {
                Assert.True(ok, string.Join(";", errors));
                if (expectedAction is not null) expected!["action"] = expectedAction;
                Same(expected, actual);
            }
        }
        foreach (var c in (JsonArray)fixture["normalizedResolutions"]!)
        {
            var request = c!["request"] as JsonObject ?? req0;
            var actual = GatewayEnvelopeCore.NormalizeResolution(c["raw"], request, "rcpt-default", "2026-11-01T00:00:00.000Z", out var errors);
            if (c["value"] is JsonNode expected)
            {
                var raw = c["raw"] as JsonObject;
                if (raw is not null && !raw.ContainsKey("receiptId") && expected is JsonObject eo) eo["receiptId"] = "rcpt-default";
                if (raw is not null && !raw.ContainsKey("resolvedAt") && expected is JsonObject eo2) eo2["resolvedAt"] = "2026-11-01T00:00:00.000Z";
                if (raw is not null && !raw.ContainsKey("resolvedAt") && expected is JsonObject eo3 && eo3["resolvedAt"] is null) { }
                Same(expected, actual);
            }
            else Same(c["errors"], new JsonArray(errors.Select(e => (JsonNode?)e).ToArray()));
        }
        foreach (var c in (JsonArray)fixture["handshakes"]!)
            Same(c["errors"], new JsonArray(GatewayEnvelopeCore.ValidateHandshakeResponse(c["input"]).Select(e => (JsonNode?)e).ToArray()));
        var defaults = (JsonObject)fixture["defaultActions"]!;
        foreach (var kind in GatewayEnvelopeCore.Kinds)
        {
            var expected = Str(defaults[kind])!;
            if (kind == "battle.resolve") expected = "fallback";
            Assert.Equal(expected, GatewayEnvelopeCore.DefaultActionForKind(kind));
        }
        var jsonBytes = (JsonArray)fixture["jsonBytesCases"]!;
        for (var i = 0; i < jsonBytes.Count; i++)
        {
            var input = i switch
            {
                0 => null,
                1 => new JsonObject(),
                2 => (JsonNode)new JsonObject { ["a"] = 1 },
                _ => new JsonObject { ["a"] = new string('é', 5000) },
            };
            Assert.Equal((long)jsonBytes[i]!.GetValue<double>(), GatewayEnvelopeCore.JsonBytes(input));
        }
        // D6: vcmi_battle/rpg_combat action options are dropped from the canonical contract.
        var dropped = GatewayEnvelopeCore.ValidateResolution(new JsonObject
        {
            ["contractVersion"] = 1, ["requestId"] = "req-1", ["kind"] = "monster.encounter",
            ["engine"] = "vcmi", ["action"] = "vcmi_battle",
        });
        Assert.Contains(dropped, e => e.Contains("vcmi_battle"));
        Assert.Contains(GatewayEnvelopeCore.ValidateResolution(new JsonObject
        {
            ["contractVersion"] = 1, ["requestId"] = "req-1", ["kind"] = "battle.resolve",
            ["engine"] = "vcmi", ["action"] = "rpg_combat",
        }), e => e.Contains("rpg_combat"));
    }

}
