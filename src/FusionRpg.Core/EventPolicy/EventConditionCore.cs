using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.EventPolicy;

/// <summary>
/// W12 T12.2 deterministic closed condition AST ported from Story Teller bridge
/// gm-machine/conditions.mjs: path validation, AST validation (depth/node caps),
/// read-only environment construction/path resolution, countRecent aggregate and
/// evaluation without eval/turing-complete expressions.
/// </summary>
public static class EventConditionCore
{
    public static readonly string[] AstConditionOps =
    {
        "all", "any", "not", "eq", "ne", "gt", "gte", "lt", "lte", "in", "contains", "prefix", "exists",
    };
    static readonly HashSet<string> ConditionOps = new(AstConditionOps, StringComparer.Ordinal);
    static readonly string[] PathPrefixes = { "event.", "quality.", "context." };
    static readonly Regex PayloadPathRe = new("^[A-Za-z0-9_$-]+(?:\\.[A-Za-z0-9_$-]+)*$", RegexOptions.CultureInvariant);
    static readonly HashSet<string> ContextRootPaths = new(StringComparer.Ordinal)
    {
        "context.sessionId", "context.decisionSeq", "context.eventIndex", "context.sinceStoryMs",
        "context.lastStorySeq", "context.recentTypes", "context.preset.id",
    };
    public const string ThresholdPrefix = "context.preset.thresholds.";
    public const int MaxRecentLast = 64;
    public const int DefaultCountRecentLast = 12;

    public static bool IsPlainObject(JsonNode? value) => value is JsonObject;
    public static bool HasOwn(JsonObject? obj, string key) => obj is not null && obj.ContainsKey(key);
    public static bool IsPathString(string? value) => value is not null && PathPrefixes.Any(p => value.StartsWith(p, StringComparison.Ordinal));

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return double.IsFinite(d) ? d : null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static bool IsInteger(JsonNode? node) => Num(node) is { } d && double.IsFinite(d) && Math.Floor(d) == d;

    static HashSet<string> SetOf(JsonNode? node)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (node is JsonArray arr)
            foreach (var n in arr)
                if (Str(n) is string s) set.Add(s);
        return set;
    }

    public sealed class PathContext
    {
        public HashSet<string> QualityIds { get; init; } = new(StringComparer.Ordinal);
        public Dictionary<string, HashSet<string>> ThresholdsByPreset { get; init; } = new(StringComparer.Ordinal);
        public static PathContext FromJson(JsonObject? ctx)
        {
            var result = new PathContext();
            if (ctx?["qualityIds"] != null)
                foreach (var id in SetOf(ctx["qualityIds"])) result.QualityIds.Add(id);
            if (ctx?["thresholdsByPreset"] is JsonObject tp)
                foreach (var pair in tp)
                    result.ThresholdsByPreset[pair.Key] = SetOf(pair.Value);
            return result;
        }
    }

    static string? PathError(string? path, PathContext ctx)
    {
        if (string.IsNullOrEmpty(path)) return "path must be a non-empty string";
        if (path.StartsWith("event.", StringComparison.Ordinal))
        {
            var rest = path["event.".Length..];
            if (rest is "name" or "type" or "seq" or "ts" or "tsMs" or "sessionId" or "payload") return null;
            if (rest.StartsWith("payload.", StringComparison.Ordinal))
            {
                var payloadPath = rest["payload.".Length..];
                return PayloadPathRe.IsMatch(payloadPath) ? null : $"invalid payload path: {path}";
            }
            return $"unknown event path: {path}";
        }
        if (path.StartsWith("quality.", StringComparison.Ordinal))
        {
            var id = path["quality.".Length..];
            if (id.Length == 0 || id.Contains('.')) return $"invalid quality path: {path}";
            return ctx.QualityIds.Contains(id) ? null : $"unknown quality: {id}";
        }
        if (path.StartsWith("context.", StringComparison.Ordinal))
        {
            if (ContextRootPaths.Contains(path)) return null;
            if (path.StartsWith(ThresholdPrefix, StringComparison.Ordinal))
            {
                var key = path[ThresholdPrefix.Length..];
                if (key.Length == 0 || key.Contains('.')) return $"invalid threshold path: {path}";
                var missing = new List<string>();
                foreach (var presetId in ctx.ThresholdsByPreset.Keys)
                    if (!ctx.ThresholdsByPreset[presetId].Contains(key)) missing.Add(presetId);
                return missing.Count > 0
                    ? $"threshold \"{key}\" missing in preset(s): {string.Join(", ", missing)}"
                    : null;
            }
            return $"unknown context path: {path}";
        }
        return $"path must start with event./quality./context.: {path}";
    }

    public static string? ThresholdKeyOf(string? path)
    {
        if (path is null || !path.StartsWith(ThresholdPrefix, StringComparison.Ordinal)) return null;
        var key = path[ThresholdPrefix.Length..];
        return key.Length > 0 && !key.Contains('.') ? key : null;
    }

    public static JsonObject ValidatePathJson(string? path, JsonObject? ctx = null)
    {
        var error = PathError(path, PathContext.FromJson(ctx));
        return error is null ? new JsonObject { ["ok"] = true } : new JsonObject { ["ok"] = false, ["error"] = error };
    }

    public static (bool Ok, string? Error) ValidatePath(string? path, PathContext? ctx = null)
    {
        var error = PathError(path, ctx ?? new PathContext());
        return (error is null, error);
    }

    static string JoinField(string? field, string segment) =>
        string.IsNullOrEmpty(field) ? segment : $"{field}.{segment}";
    static string ArrayField(string? field, int index) => $"{field}[{index}]";

    static bool IsFinitePrimitive(JsonNode? value)
    {
        if (value is null) return true;
        if (value is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return double.IsFinite(d);
            if (v.TryGetValue<int>(out _) || v.TryGetValue<long>(out _)) return true;
            if (v.TryGetValue<string>(out _) || v.TryGetValue<bool>(out _)) return true;
        }
        return false;
    }

    public static JsonObject ValidateConditionAst(JsonNode? ast, JsonObject? ctx = null)
    {
        var maxDepth = IsInteger(ctx?["maxDepth"]) && Num(ctx!["maxDepth"]) is > 0
            ? (int)Num(ctx!["maxDepth"])! : 12;
        var maxNodes = IsInteger(ctx?["maxNodes"]) && Num(ctx!["maxNodes"]) is > 0
            ? (int)Num(ctx!["maxNodes"])! : 200;
        var prefix = Str(ctx?["prefix"]) is string p && p.Length > 0 ? p : "";
        var pathCtx = PathContext.FromJson(ctx);
        var errors = new JsonArray();
        var nodes = 0;
        var depthSeen = 0;
        var depthReported = false;
        var nodesReported = false;

        void Err(string? field, string message) => errors.Add(new JsonObject
        {
            ["field"] = string.IsNullOrEmpty(field) ? "$ast" : field,
            ["message"] = message,
        });
        void Enter(int depth)
        {
            nodes++;
            if (depth > depthSeen) depthSeen = depth;
            if (depth > maxDepth && !depthReported)
            {
                depthReported = true;
                Err(string.IsNullOrEmpty(prefix) ? "$ast" : prefix, $"AST depth exceeds maxRuleDepth {maxDepth}");
            }
            if (nodes > maxNodes && !nodesReported)
            {
                nodesReported = true;
                Err(string.IsNullOrEmpty(prefix) ? "$ast" : prefix, $"AST nodes exceed maxRuleNodes {maxNodes}");
            }
        }
        bool CheckPath(string? path, string field)
        {
            var error = PathError(path, pathCtx);
            if (error is not null) Err(field, error);
            return error is null;
        }
        void ValidateLiteralPrimitive(JsonNode? value, string field)
        {
            if (IsFinitePrimitive(value)) return;
            Err(field, "literal value must be string, finite number, boolean or null");
        }
        void ValidateLiteralItem(JsonNode? item, string field)
        {
            if (item is JsonObject obj)
            {
                var keys = obj.Select(p => p.Key).ToList();
                if (keys.Count == 1 && keys[0] == "literal") { ValidateLiteralPrimitive(obj["literal"], field); return; }
                Err(field, "literal array items must be primitive values or {literal:value}");
                return;
            }
            ValidateLiteralPrimitive(item, field);
        }

        void ValidateValue(JsonNode? expr, int depth, string field, bool insideCountRecent)
        {
            Enter(depth);
            if (expr is JsonValue val && val.TryGetValue<string>(out var s))
            {
                if (IsPathString(s)) CheckPath(s, field);
                return;
            }
            if (expr is JsonValue valNum && (valNum.TryGetValue<double>(out var d) || valNum.TryGetValue<int>(out _) || valNum.TryGetValue<long>(out _)))
            {
                if (!IsFinitePrimitive(expr)) Err(field, "number literal must be finite");
                return;
            }
            if (expr is null) return;
            if (expr is JsonValue b && b.TryGetValue<bool>(out _)) return;
            if (expr is JsonArray) { Err(field, "array literal is only allowed as the second operand of in"); return; }
            if (expr is not JsonObject obj) { Err(field, "invalid value expression"); return; }
            var keys = obj.Select(p => p.Key).ToList();
            if (keys.Count != 1)
            {
                Err(field, "value expression object must have exactly one key");
                return;
            }
            var key = keys[0];
            if (key == "literal")
            {
                ValidateLiteralPrimitive(obj["literal"], JoinField(field, "literal"));
                return;
            }
            if (key == "countRecent")
            {
                if (insideCountRecent)
                {
                    Err(JoinField(field, "countRecent"), "nested countRecent is not allowed");
                    return;
                }
                if (obj["countRecent"] is not JsonObject spec)
                {
                    Err(JoinField(field, "countRecent"), "countRecent must be an object");
                    return;
                }
                var allowed = new HashSet<string>(StringComparer.Ordinal) { "types", "last", "where" };
                foreach (var specKey in spec.Select(p => p.Key))
                    if (!allowed.Contains(specKey))
                        Err(JoinField(JoinField(field, "countRecent"), specKey), $"unknown countRecent field: {specKey}");
                if (spec["types"] is not JsonArray types || types.Count == 0)
                    Err(JoinField(JoinField(field, "countRecent"), "types"), "countRecent.types must be a non-empty string array");
                else
                    for (var index = 0; index < types.Count; index++)
                    {
                        var typeName = Str(types[index]);
                        if (string.IsNullOrEmpty(typeName))
                            Err(JoinField(JoinField(field, "countRecent"), $"types[{index}]"), "type must be a non-empty string");
                    }
                if (spec.ContainsKey("last"))
                {
                    var lastVal = spec["last"];
                    if (!IsInteger(lastVal) || Num(lastVal) is not { } last || last < 1 || last > MaxRecentLast)
                        Err(JoinField(JoinField(field, "countRecent"), "last"), $"countRecent.last must be an integer 1..{MaxRecentLast}");
                }
                if (spec.ContainsKey("where"))
                    ValidateCondition(spec["where"], depth + 1, JoinField(JoinField(field, "countRecent"), "where"), true);
                return;
            }
            Err(JoinField(field, key), $"unknown operator: {key}");
        }

        void ValidateCondition(JsonNode? node, int depth, string field, bool insideCountRecent)
        {
            Enter(depth);
            if (node is not JsonObject obj)
            {
                Err(string.IsNullOrEmpty(field) ? "$ast" : field, "condition must be an object");
                return;
            }
            var keys = obj.Select(p => p.Key).ToList();
            if (keys.Count != 1)
            {
                Err(string.IsNullOrEmpty(field) ? "$ast" : field, "condition must have exactly one operator");
                return;
            }
            var op = keys[0];
            if (!ConditionOps.Contains(op))
            {
                if (op is "countRecent" or "literal")
                    Err(JoinField(field, op), $"{op} is a value expression, not a condition");
                else Err(JoinField(field, op), $"unknown operator: {op}");
                return;
            }
            var arg = obj[op];
            var opField = JoinField(field, op);
            if (op is "all" or "any")
            {
                if (arg is not JsonArray arr)
                {
                    Err(opField, $"{op} must take an array of conditions");
                    return;
                }
                for (var i = 0; i < arr.Count; i++)
                    ValidateCondition(arr[i], depth + 1, ArrayField(opField, i), insideCountRecent);
                return;
            }
            if (op == "not")
            {
                ValidateCondition(arg, depth + 1, opField, insideCountRecent);
                return;
            }
            if (op == "exists")
            {
                if (arg is not JsonValue av || !av.TryGetValue<string>(out var existsPath) || !IsPathString(existsPath))
                {
                    Err(opField, "exists requires a read-only path string");
                    return;
                }
                CheckPath(existsPath, opField);
                return;
            }
            if (arg is not JsonArray binary || binary.Count != 2)
            {
                Err(opField, $"{op} requires an array of exactly [left, right]");
                return;
            }
            if (op == "in")
            {
                ValidateValue(binary[0], depth + 1, ArrayField(opField, 0), insideCountRecent);
                if (binary[1] is not JsonArray literalArray)
                    Err(ArrayField(opField, 1), "in requires a literal array as its second operand");
                else
                    for (var i = 0; i < literalArray.Count; i++)
                        ValidateLiteralItem(literalArray[i], ArrayField(ArrayField(opField, 1), i));
                return;
            }
            ValidateValue(binary[0], depth + 1, ArrayField(opField, 0), insideCountRecent);
            ValidateValue(binary[1], depth + 1, ArrayField(opField, 1), insideCountRecent);
        }

        ValidateCondition(ast, 1, prefix, false);
        return new JsonObject { ["ok"] = errors.Count == 0, ["errors"] = errors, ["nodes"] = nodes, ["depth"] = depthSeen };
    }

    static bool ParseEventTs(JsonNode? tsNode, out double ms)
    {
        ms = 0;
        if (tsNode is not JsonValue tv || !tv.TryGetValue<string>(out var text) || string.IsNullOrEmpty(text)) return false;
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)) return false;
        ms = parsed.ToUnixTimeMilliseconds();
        return true;
    }

    static string EventTypeOf(JsonObject? ev)
    {
        if (ev is null) return "";
        if (ev["name"] is JsonValue nv && nv.TryGetValue<string>(out var name)) return name;
        if (ev["type"] is JsonValue tv && tv.TryGetValue<string>(out var type)) return type;
        return "";
    }

    public static JsonObject BuildEventEnv(JsonObject? ev, JsonObject? baseEnv = null)
    {
        var env = baseEnv is null ? new JsonObject() : (JsonObject)JsonNode.Parse(baseEnv.ToJsonString())!;
        var name = EventTypeOf(ev);
        double tsMs = 0;
        if (ev is not null && !ParseEventTs(ev["ts"], out tsMs))
            tsMs = Num(env["context"] is JsonObject c ? c["clockMs"] : null) ?? 0;
        env["event"] = ev is null ? null : JsonNode.Parse(ev.ToJsonString());
        env["eventName"] = name;
        env["payload"] = ev?["payload"] is JsonObject payload ? JsonNode.Parse(payload.ToJsonString()) : new JsonObject();
        env["eventTsMs"] = tsMs;
        return env;
    }

    static JsonNode? ReadPath(JsonNode? current, string[] segments)
    {
        foreach (var segment in segments)
        {
            if (current is null) return null;
            if (current is JsonObject obj)
            {
                if (!obj.ContainsKey(segment)) return null;
                current = obj[segment];
            }
            else if (current is JsonArray arr)
            {
                if (!int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var idx) || idx < 0 || idx >= arr.Count) return null;
                current = arr[idx];
            }
            else return null;
        }
        return current;
    }

    public static bool TryResolvePath(string? path, JsonObject? env, out JsonNode? value)
    {
        value = null;
        if (path is null || env is null) return false;
        var ev = env["event"] as JsonObject;
        if (path.StartsWith("event.", StringComparison.Ordinal))
        {
            var rest = path["event.".Length..];
            if (rest is "name" or "type")
            {
                if (env["eventName"] is JsonNode en && en is not null) { value = en; return true; }
                if (ev?["name"] is JsonNode nv && nv is not null) { value = nv; return true; }
                if (ev?["type"] is JsonNode tv && tv is not null) { value = tv; return true; }
                return false;
            }
            if (rest == "seq") { if (ev is not null && ev.ContainsKey("seq") && ev["seq"] is not null) { value = ev["seq"]; return true; } return false; }
            if (rest == "ts") { if (ev is not null && ev.ContainsKey("ts") && ev["ts"] is not null) { value = ev["ts"]; return true; } return false; }
            if (rest == "tsMs") { if (env.ContainsKey("eventTsMs")) { value = env["eventTsMs"]; return true; } return false; }
            if (rest == "sessionId")
            {
                if (ev is not null && ev.ContainsKey("sessionId") && ev["sessionId"] is not null) { value = ev["sessionId"]; return true; }
                if (env["context"] is JsonObject c && c.ContainsKey("sessionId") && c["sessionId"] is not null) { value = c["sessionId"]; return true; }
                return false;
            }
            if (rest == "payload")
            {
                if (env.ContainsKey("payload") && env["payload"] is not null) { value = env["payload"]; return true; }
                if (ev is not null && ev.ContainsKey("payload") && ev["payload"] is not null) { value = ev["payload"]; return true; }
                return false;
            }
            if (rest.StartsWith("payload.", StringComparison.Ordinal))
            {
                var payload = env["payload"] ?? ev?["payload"];
                if (payload is null) return false;
                var result = ReadPath(payload, rest["payload.".Length..].Split('.'));
                if (result is null) return false;
                value = result; return true;
            }
            return false;
        }
        if (path.StartsWith("quality.", StringComparison.Ordinal))
        {
            var id = path["quality.".Length..];
            if (env["qualities"] is not JsonObject qualities || !qualities.ContainsKey(id)) return false;
            value = qualities[id]; return true;
        }
        if (path.StartsWith("context.", StringComparison.Ordinal))
        {
            if (env["context"] is not JsonObject ctx) return false;
            if (path == "context.preset.id" || path.StartsWith(ThresholdPrefix, StringComparison.Ordinal))
            {
                if (ctx["preset"] is not JsonObject preset) return false;
                if (path == "context.preset.id") { if (preset.ContainsKey("id") && preset["id"] is not null) { value = preset["id"]; return true; } return false; }
                var key = path[ThresholdPrefix.Length..];
                if (preset["thresholds"] is not JsonObject thresholds || !thresholds.ContainsKey(key)) return false;
                value = thresholds[key]; return true;
            }
            var name = path["context.".Length..];
            if (!ctx.ContainsKey(name)) return false;
            value = ctx[name]; return true;
        }
        return false;
    }

    // ---- JS-like value model for evaluation ----
    readonly struct JsVal
    {
        public readonly bool Defined;
        public readonly object? Value; // null=JS null, string, double, bool, JsonArray, JsonObject
        public JsVal(bool defined, object? value) { Defined = defined; Value = value; }
        public static JsVal Undef => new(false, null);
    }

    static JsVal FromNode(JsonNode? node)
    {
        if (node is null) return new JsVal(true, null);
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return new JsVal(true, s);
            if (v.TryGetValue<bool>(out var b)) return new JsVal(true, b);
            if (v.TryGetValue<double>(out var d)) return new JsVal(true, d);
            if (v.TryGetValue<int>(out var i)) return new JsVal(true, (double)i);
            if (v.TryGetValue<long>(out var l)) return new JsVal(true, (double)l);
            if (v.TryGetValue<decimal>(out var m)) return new JsVal(true, (double)m);
        }
        return new JsVal(true, node);
    }

    static bool StrictEq(JsVal a, JsVal b)
    {
        if (!a.Defined || !b.Defined) return false;
        if (a.Value is null || b.Value is null) return a.Value is null && b.Value is null;
        if (a.Value is string sa && b.Value is string sb) return sa == sb;
        if (a.Value is bool ba && b.Value is bool bb) return ba == bb;
        if (a.Value is double da && b.Value is double db) return da == db;
        return ReferenceEquals(a.Value, b.Value);
    }

    static JsVal LiteralItemValue(JsonNode? item)
    {
        if (item is JsonObject obj && obj.ContainsKey("literal")) return FromNode(obj["literal"]);
        return FromNode(item);
    }

    static JsVal ResolvePathVal(string? path, JsonObject? env) =>
        path is not null && TryResolvePath(path, env, out var node) ? FromNode(node) : JsVal.Undef;

    static JsVal EvaluateValue(JsonNode? expr, JsonObject? env)
    {
        if (expr is JsonValue sv && sv.TryGetValue<string>(out var s))
        {
            if (IsPathString(s)) return ResolvePathVal(s, env);
            return new JsVal(true, s);
        }
        if (expr is JsonValue nv && (nv.TryGetValue<double>(out var d) || nv.TryGetValue<int>(out _) || nv.TryGetValue<long>(out _)))
        {
            return IsFinitePrimitive(expr) ? FromNode(expr) : JsVal.Undef;
        }
        if (expr is null) return new JsVal(true, null);
        if (expr is JsonValue bv && bv.TryGetValue<bool>(out var b)) return new JsVal(true, b);
        if (expr is not JsonObject obj) return JsVal.Undef;
        var keys = obj.Select(p => p.Key).ToList();
        if (keys.Count != 1) return JsVal.Undef;
        var key = keys[0];
        if (key == "literal") return FromNode(obj["literal"]);
        if (key == "countRecent")
        {
            if (obj["countRecent"] is not JsonObject spec || spec["types"] is not JsonArray types) return JsVal.Undef;
            var typeSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tn in types) if (Str(tn) is string ts) typeSet.Add(ts);
            var last = IsInteger(spec["last"]) && Num(spec["last"]) is > 0 ? (int)Num(spec["last"])! : DefaultCountRecentLast;
            var recent = env?["recentEvents"] as JsonArray ?? new JsonArray();
            var start = Math.Max(0, recent.Count - last);
            var count = 0;
            for (var i = start; i < recent.Count; i++)
            {
                var pastEvent = recent[i] as JsonObject;
                var pastName = EventTypeOf(pastEvent);
                if (!typeSet.Contains(pastName)) continue;
                if (spec.ContainsKey("where"))
                {
                    var baseEnv = new JsonObject
                    {
                        ["qualities"] = env?["qualities"] is JsonNode q ? JsonNode.Parse(q.ToJsonString()) : null,
                        ["context"] = env?["context"] is JsonNode c ? JsonNode.Parse(c.ToJsonString()) : null,
                        ["recentEvents"] = env?["recentEvents"] is JsonNode rr ? JsonNode.Parse(rr.ToJsonString()) : null,
                    };
                    var pastEnv = BuildEventEnv(pastEvent, baseEnv);
                    if (!EvaluateCondition(spec["where"], pastEnv)) continue;
                }
                count++;
            }
            return new JsVal(true, (double)count);
        }
        return JsVal.Undef;
    }

    public static bool EvaluateCondition(JsonNode? ast, JsonObject? env)
    {
        if (ast is not JsonObject obj) return false;
        var keys = obj.Select(p => p.Key).ToList();
        if (keys.Count != 1) return false;
        var op = keys[0];
        var arg = obj[op];
        switch (op)
        {
            case "all":
                return arg is JsonArray allArr && allArr.All(child => EvaluateCondition(child, env));
            case "any":
                return arg is JsonArray anyArr && anyArr.Any(child => EvaluateCondition(child, env));
            case "not":
                return !EvaluateCondition(arg, env);
            case "exists":
                return arg is JsonValue ev && ev.TryGetValue<string>(out var path)
                    && TryResolvePath(path, env, out var node) && node is not null;
            case "eq":
            {
                if (arg is not JsonArray eqArr || eqArr.Count != 2) return false;
                var left = EvaluateValue(eqArr[0], env);
                var right = EvaluateValue(eqArr[1], env);
                if (!left.Defined || !right.Defined) return false;
                return StrictEq(left, right);
            }
            case "ne":
            {
                if (arg is not JsonArray neArr || neArr.Count != 2) return false;
                var left = EvaluateValue(neArr[0], env);
                var right = EvaluateValue(neArr[1], env);
                if (!left.Defined || !right.Defined) return false;
                return !StrictEq(left, right);
            }
            case "gt":
            case "gte":
            case "lt":
            case "lte":
            {
                if (arg is not JsonArray cmp || cmp.Count != 2) return false;
                var left = EvaluateValue(cmp[0], env);
                var right = EvaluateValue(cmp[1], env);
                if (!left.Defined || !right.Defined || left.Value is not double dl || right.Value is not double dr) return false;
                if (!double.IsFinite(dl) || !double.IsFinite(dr)) return false;
                return op switch { "gt" => dl > dr, "gte" => dl >= dr, "lt" => dl < dr, _ => dl <= dr };
            }
            case "in":
            {
                if (arg is not JsonArray inArr || inArr.Count != 2 || inArr[1] is not JsonArray literal) return false;
                var value = EvaluateValue(inArr[0], env);
                if (!value.Defined) return false;
                return literal.Any(item => StrictEq(value, LiteralItemValue(item)));
            }
            case "contains":
            {
                if (arg is not JsonArray ca || ca.Count != 2) return false;
                var container = EvaluateValue(ca[0], env);
                var needle = EvaluateValue(ca[1], env);
                if (!container.Defined || !needle.Defined) return false;
                if (container.Value is string cs) return needle.Value is string ns && cs.Contains(ns, StringComparison.Ordinal);
                if (container.Value is JsonArray arr) return arr.Any(item => StrictEq(FromNode(item), needle));
                return false;
            }
            case "prefix":
            {
                if (arg is not JsonArray pa || pa.Count != 2) return false;
                var value = EvaluateValue(pa[0], env);
                var prefix = EvaluateValue(pa[1], env);
                return value.Value is string vs && prefix.Value is string ps && vs.StartsWith(ps, StringComparison.Ordinal);
            }
            default:
                return false;
        }
    }

    public static bool TryEvaluateValue(JsonNode? expr, JsonObject? env, out JsonNode? value)
    {
        var val = EvaluateValue(expr, env);
        if (!val.Defined) { value = null; return false; }
        value = val.Value switch
        {
            null => null,
            string s => JsonValue.Create(s),
            double d => JsonValue.Create(d),
            bool b => JsonValue.Create(b),
            JsonNode n => JsonNode.Parse(n.ToJsonString()),
            _ => null,
        };
        return true;
    }

    public static JsonNode? EvaluateValueNode(JsonNode? expr, JsonObject? env)
    {
        var val = EvaluateValue(expr, env);
        if (!val.Defined) return null;
        return val.Value switch
        {
            null => null,
            string s => JsonValue.Create(s),
            double d => JsonValue.Create(d),
            bool b => JsonValue.Create(b),
            JsonNode n => JsonNode.Parse(n.ToJsonString()),
            _ => null,
        };
    }
}
