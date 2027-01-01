using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Gateway;

public sealed class GatewayEnvelopeException : Exception
{
    public string Code { get; } = "invalid-gateway-contract";
    public int Status { get; } = 400;
    public IReadOnlyList<string> Errors { get; }
    public GatewayEnvelopeException(IReadOnlyList<string> errors, string message = "invalid gateway contract payload") : base(message)
    {
        Errors = errors;
    }
}

/// <summary>
/// W12 T12.3 deterministic universal engine interaction envelope ported from
/// Story Teller bridge gateway/contract.mjs. Transport-neutral validation,
/// normalization and fallback resolution only; receipt id/resolvedAt are
/// injected by host for determinism. D6 drops the vcmi_battle/rpg_combat
/// engine action options; battle.resolve falls back via canonical gateway.
/// </summary>
public static class GatewayEnvelopeCore
{
    public const int ContractVersion = 1;
    public static readonly string[] Engines = { "vcmi", "rpg-engine", "marinara" };
    public static readonly string[] Kinds =
    {
        "monster.encounter", "town.interaction", "object.interaction", "battle.resolve",
        "hero.death", "hero.retreat", "hero.surrender", "provision.request",
    };
    static readonly string[] BaseActions = { "show_options", "leave", "fallback", "default", "continue", "noop" };
    static readonly Dictionary<string, string[]> ActionsByKind = new(StringComparer.Ordinal)
    {
        ["monster.encounter"] = BaseActions,
        ["town.interaction"] = BaseActions.Concat(new[] { "go_alone", "lead_army", "siege", "capture" }).ToArray(),
        ["object.interaction"] = BaseActions.Concat(new[] { "interact", "attack", "enter", "use", "recruit", "capture", "collect", "flag" }).ToArray(),
        ["battle.resolve"] = BaseActions,
        ["hero.death"] = BaseActions.Concat(new[] { "respawn_hero", "end_session" }).ToArray(),
        ["hero.retreat"] = BaseActions.Concat(new[] { "respawn_hero", "end_session" }).ToArray(),
        ["hero.surrender"] = BaseActions.Concat(new[] { "respawn_hero", "end_session" }).ToArray(),
        ["provision.request"] = BaseActions.Concat(new[] { "grant_town", "grant_units", "grant_resources", "spawn_hero", "respawn_hero", "set_race" }).ToArray(),
    };
    const string IdPattern = "^[A-Za-z0-9][A-Za-z0-9_.:-]{0,127}$";
    const string ActionPattern = "^[a-z][a-z0-9_.-]{0,63}$";
    const string OptionIdPattern = "^[a-z][a-z0-9_.-]{0,63}$";
    static readonly Regex IdRe = new(IdPattern, RegexOptions.CultureInvariant);
    static readonly Regex ActionRe = new(ActionPattern, RegexOptions.CultureInvariant);
    static readonly Regex OptionIdRe = new(OptionIdPattern, RegexOptions.CultureInvariant);
    static readonly JsonSerializerOptions JsOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    // JS RegExp.prototype.toString() in error templates.
    const string IdReText = "/^[A-Za-z0-9][A-Za-z0-9_.:-]{0,127}$/";
    const string OptionIdReText = "/^[a-z][a-z0-9_.-]{0,63}$/";

    static JsonNode? Clone(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static bool IsObj(JsonNode? n) => n is JsonObject;
    static bool IsStr(JsonNode? n) => Str(n) is { Length: > 0 };
    static bool IsAction(string? v) => v is not null && ActionRe.IsMatch(v);
    static bool IsEngine(string? v) => v is not null && Engines.Contains(v);
    static bool IsKind(string? v) => v is not null && Kinds.Contains(v);
    static string[] AllowedActions(string? kind) => kind is not null && ActionsByKind.TryGetValue(kind, out var list) ? list : BaseActions;
    static string? StrValue(JsonNode? n)
    {
        if (n is null) return null;
        if (n is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        return n is JsonValue ? n.ToString() : null;
    }

    public static long JsonBytes(JsonNode? value)
    {
        try
        {
            var node = value is null ? new JsonObject() : value;
            return Encoding.UTF8.GetByteCount(node.ToJsonString(JsOptions));
        }
        catch
        {
            return long.MaxValue;
        }
    }

    static void ValidateOption(JsonNode? opt, string? kind, string prefix, List<string> errors, bool requireAction)
    {
        if (opt is not JsonObject obj)
        {
            errors.Add($"{prefix} must be an object");
            return;
        }
        var id = Str(obj["id"]);
        if (id is null || !OptionIdRe.IsMatch(id))
            errors.Add($"{prefix}.id must match {OptionIdReText}");
        var label = Str(obj["label"]);
        if (label is null || label.Length == 0 || label.Length > 200)
            errors.Add($"{prefix}.label must be a non-empty string up to 200 chars");
        if (obj.ContainsKey("engine") && !IsEngine(StrValue(obj["engine"])))
            errors.Add($"{prefix}.engine must be one of {string.Join("|", Engines)}");
        if (requireAction && !obj.ContainsKey("action"))
            errors.Add($"{prefix}.action is required for option");
        if (obj.ContainsKey("action"))
        {
            var action = Str(obj["action"]);
            if (!IsAction(action) || !AllowedActions(kind).Contains(action!))
                errors.Add($"{prefix}.action \"{StrValue(obj["action"])}\" is not allowed for {kind}");
        }
        if (obj.ContainsKey("params"))
        {
            if (obj["params"] is not JsonObject pars) errors.Add($"{prefix}.params must be an object");
            else if (JsonBytes(pars) > 8192) errors.Add($"{prefix}.params exceeds 8192 bytes");
        }
    }

    public static string[] ValidateInteractionRequest(JsonNode? raw)
    {
        var errors = new List<string>();
        if (raw is not JsonObject obj) return new[] { "request must be an object" };
        var requestId = Str(obj["requestId"]);
        if (requestId is null || requestId.Length == 0 || !IdRe.IsMatch(requestId))
            errors.Add($"requestId must match {IdReText}");
        var kind = Str(obj["kind"]);
        if (!IsKind(kind)) errors.Add($"kind must be one of {string.Join("|", Kinds)}");
        if (obj.ContainsKey("contractVersion") && !(obj["contractVersion"] is JsonValue cv && cv.TryGetValue<int>(out var cvi) && cvi == ContractVersion))
            errors.Add($"contractVersion must be {ContractVersion}");
        if (obj.ContainsKey("text"))
        {
            var text = Str(obj["text"]);
            if (text is null || text.Length > 4000) errors.Add("text must be a string up to 4000 chars");
        }
        if (obj.ContainsKey("context"))
        {
            if (obj["context"] is not JsonObject context) errors.Add("context must be an object");
            else if (JsonBytes(context) > 16384) errors.Add("context exceeds 16384 bytes");
        }
        if (obj.ContainsKey("defaultEngine") && !IsEngine(StrValue(obj["defaultEngine"])))
            errors.Add($"defaultEngine must be one of {string.Join("|", Engines)}");
        var validKind = IsKind(kind) ? kind : null;
        if (obj.ContainsKey("defaultAction"))
        {
            var defaultAction = Str(obj["defaultAction"]);
            if (!IsAction(defaultAction) || (validKind is not null && !AllowedActions(validKind).Contains(defaultAction!)))
                errors.Add($"defaultAction \"{StrValue(obj["defaultAction"])}\" is not allowed{(validKind is not null ? $" for {validKind}" : "")}");
        }
        if (obj.ContainsKey("defaultParams"))
        {
            if (obj["defaultParams"] is not JsonObject defaultParams) errors.Add("defaultParams must be an object");
            else if (JsonBytes(defaultParams) > 4096) errors.Add("defaultParams exceeds 4096 bytes");
        }
        if (obj.ContainsKey("defaultOptions"))
        {
            if (obj["defaultOptions"] is not JsonArray opts || opts.Count > 8)
                errors.Add("defaultOptions must be an array of up to 8 options");
            else
                for (var i = 0; i < opts.Count; i++) ValidateOption(opts[i], validKind, $"defaultOptions[{i}]", errors, false);
        }
        return errors.ToArray();
    }

    public static JsonObject? NormalizeInteractionRequest(JsonNode? raw, out string[] errors)
    {
        errors = ValidateInteractionRequest(raw);
        if (errors.Length > 0) return null;
        var obj = (JsonObject)raw!;
        var result = new JsonObject
        {
            ["contractVersion"] = ContractVersion,
            ["requestId"] = Clone(obj["requestId"]),
            ["kind"] = Clone(obj["kind"]),
            ["text"] = obj.ContainsKey("text") && obj["text"] is not null ? Clone(obj["text"]) : "",
            ["context"] = obj.ContainsKey("context") && obj["context"] is JsonObject ctx ? CloneObj(ctx) : new JsonObject(),
            ["defaultEngine"] = obj.ContainsKey("defaultEngine") && obj["defaultEngine"] is not null ? Clone(obj["defaultEngine"]) : "vcmi",
            ["defaultParams"] = obj.ContainsKey("defaultParams") && obj["defaultParams"] is JsonObject dp ? CloneObj(dp) : new JsonObject(),
            ["defaultOptions"] = obj.ContainsKey("defaultOptions") && obj["defaultOptions"] is JsonArray arr
                ? new JsonArray(arr.Select(o => o is JsonObject oo ? (JsonNode?)CloneObj(oo) : null).ToArray())
                : new JsonArray(),
        };
        if (obj.ContainsKey("defaultAction")) result["defaultAction"] = Clone(obj["defaultAction"]);
        return result;
    }

    public static JsonObject NormalizeInteractionRequest(JsonNode? raw)
    {
        var result = NormalizeInteractionRequest(raw, out var errors);
        if (errors.Length > 0) throw new GatewayEnvelopeException(errors);
        return result!;
    }

    static bool IntEquals(JsonNode? node, int expected) =>
        node is JsonValue v && ((v.TryGetValue<int>(out var i) && i == expected)
            || (v.TryGetValue<long>(out var l) && l == expected)
            || (v.TryGetValue<double>(out var d) && d == expected));

    public static string[] ValidateResolution(JsonNode? resolution, JsonObject? request = null)
    {
        var errors = new List<string>();
        if (resolution is not JsonObject obj) return new[] { "resolution must be an object" };
        if (!obj.ContainsKey("contractVersion") || !IntEquals(obj["contractVersion"], ContractVersion))
            errors.Add($"contractVersion must be {ContractVersion}");
        var requestId = Str(obj["requestId"]);
        if (requestId is null || requestId.Length == 0 || !IdRe.IsMatch(requestId)) errors.Add("requestId is missing/invalid");
        if (request is not null && requestId != Str(request["requestId"])) errors.Add("requestId does not match request");
        var kind = Str(obj["kind"]);
        if (!IsKind(kind)) errors.Add("kind is invalid");
        if (request is not null && kind != Str(request["kind"])) errors.Add("kind does not match request");
        if (!IsEngine(StrValue(obj["engine"]))) errors.Add($"engine must be one of {string.Join("|", Engines)}");
        var validKind = IsKind(kind) ? kind : Str(request?["kind"]);
        var action = Str(obj["action"]);
        if (!IsAction(action) || (validKind is not null && !AllowedActions(validKind).Contains(action!)))
            errors.Add($"action \"{StrValue(obj["action"])}\" is not allowed{(validKind is not null ? $" for {validKind}" : "")}");
        if (obj.ContainsKey("params"))
        {
            if (obj["params"] is not JsonObject pars) errors.Add("params must be an object");
            else if (JsonBytes(pars) > 8192) errors.Add("params exceeds 8192 bytes");
        }
        if (obj.ContainsKey("fallback") && !(obj["fallback"] is JsonValue fb && fb.TryGetValue<bool>(out _)))
            errors.Add("fallback must be a boolean");
        if (obj.ContainsKey("reason"))
        {
            var reason = Str(obj["reason"]);
            if (reason is null || reason.Length > 500) errors.Add("reason must be a string up to 500 chars");
        }
        if (obj.ContainsKey("options"))
        {
            if (obj["options"] is not JsonArray opts || opts.Count > 8)
                errors.Add("options must be an array of up to 8 options");
            else
                for (var i = 0; i < opts.Count; i++) ValidateOption(opts[i], validKind, $"options[{i}]", errors, true);
        }
        if (obj.ContainsKey("receiptId") && !IsStr(obj["receiptId"])) errors.Add("receiptId must be a non-empty string");
        return errors.ToArray();
    }

    public static string DefaultActionForKind(string? kind) => kind switch
    {
        "battle.resolve" => "fallback", // D6: vcmi_battle/rpg_combat options dropped; canonical gateway decides.
        "hero.death" or "hero.retreat" or "hero.surrender" => "continue",
        "provision.request" => "noop",
        _ => "leave",
    };

    public static bool TryFallbackResolution(
        JsonNode? request, JsonObject? options, string receiptId, string resolvedAt,
        out JsonObject? resolution, out string[] errors)
    {
        errors = Array.Empty<string>();
        resolution = null;
        JsonObject? req = request is JsonObject ro && ro.ContainsKey("kind") && IsStr(ro["kind"]) && IsKind(Str(ro["kind"]))
            ? ro : null;
        if (req is null)
        {
            req = NormalizeInteractionRequest(request ?? new JsonObject(), out errors);
            if (errors.Length > 0) return false;
        }
        var engineOpt = options is not null && options.ContainsKey("engine") ? Str(options["engine"]) : null;
        var reason = options is not null && options.ContainsKey("reason") && options["reason"] is not null
            ? Str(options["reason"]) ?? "" : "fallback";
        var fallback = options is null || !options.ContainsKey("fallback") || !(options["fallback"] is JsonValue fbv && fbv.TryGetValue<bool>(out var fb) && !fb);
        var opts = req!["defaultOptions"] is JsonArray arr ? arr : new JsonArray();
        var hasOptions = opts.Count > 0;
        var defaultEngine = StrValue(req["defaultEngine"]) ?? "vcmi";
        var defaultAction = StrValue(req["defaultAction"]);
        var action = hasOptions ? "show_options" : defaultAction ?? DefaultActionForKind(Str(req["kind"]));
        var result = new JsonObject
        {
            ["contractVersion"] = ContractVersion,
            ["requestId"] = Clone(req["requestId"]),
            ["kind"] = Clone(req["kind"]),
            ["engine"] = engineOpt is not null ? engineOpt : defaultEngine,
            ["action"] = action,
            ["params"] = req["defaultParams"] is JsonObject dp ? CloneObj(dp) : new JsonObject(),
        };
        if (hasOptions)
        {
            var outOpts = new JsonArray();
            foreach (var item in opts)
            {
                if (item is not JsonObject opt) continue;
                outOpts.Add(new JsonObject
                {
                    ["id"] = Clone(opt["id"]),
                    ["label"] = Clone(opt["label"]),
                    ["engine"] = opt.ContainsKey("engine") && opt["engine"] is not null ? Clone(opt["engine"]) : defaultEngine,
                    ["action"] = opt.ContainsKey("action") && opt["action"] is not null ? Clone(opt["action"]) : (defaultAction ?? DefaultActionForKind(Str(req["kind"]))),
                    ["params"] = opt["params"] is JsonObject op ? CloneObj(op) : new JsonObject(),
                });
            }
            result["options"] = outOpts;
        }
        result["fallback"] = fallback;
        result["reason"] = reason;
        result["receiptId"] = receiptId;
        result["resolvedAt"] = resolvedAt;
        resolution = result;
        return true;
    }

    public static JsonObject? NormalizeResolution(
        JsonNode? raw, JsonObject request, string defaultReceiptId, string defaultResolvedAt, out string[] errors)
    {
        errors = Array.Empty<string>();
        if (raw is not JsonObject obj)
        {
            errors = new[] { "resolution must be an object" };
            return null;
        }
        var result = new JsonObject
        {
            ["contractVersion"] = ContractVersion,
            ["requestId"] = obj.ContainsKey("requestId") && obj["requestId"] is not null ? Clone(obj["requestId"]) : Clone(request["requestId"]),
            ["kind"] = obj.ContainsKey("kind") && obj["kind"] is not null ? Clone(obj["kind"]) : Clone(request["kind"]),
            ["engine"] = obj.ContainsKey("engine") ? Clone(obj["engine"]) : null,
            ["action"] = obj.ContainsKey("action") ? Clone(obj["action"]) : null,
            ["params"] = obj["params"] is JsonObject pars ? CloneObj(pars) : new JsonObject(),
        };
        if (obj["options"] is JsonArray opts)
        {
            var outOpts = new JsonArray();
            foreach (var item in opts)
            {
                if (item is not JsonObject opt) continue;
                outOpts.Add(new JsonObject
                {
                    ["id"] = Clone(opt["id"]),
                    ["label"] = Clone(opt["label"]),
                    ["engine"] = opt.ContainsKey("engine") && opt["engine"] is not null ? Clone(opt["engine"]) : (obj.ContainsKey("engine") ? Clone(obj["engine"]) : null),
                    ["action"] = opt.ContainsKey("action") ? Clone(opt["action"]) : null,
                    ["params"] = opt["params"] is JsonObject op ? CloneObj(op) : new JsonObject(),
                });
            }
            result["options"] = outOpts;
        }
        result["fallback"] = obj["fallback"] is JsonValue fb && fb.TryGetValue<bool>(out var fallback) && fallback;
        result["receiptId"] = IsStr(obj["receiptId"]) ? Str(obj["receiptId"]) : defaultReceiptId;
        result["resolvedAt"] = obj["resolvedAt"] is JsonValue rv && rv.TryGetValue<string>(out var resolvedAt) ? resolvedAt : defaultResolvedAt;
        if (obj.ContainsKey("reason")) result["reason"] = Clone(obj["reason"]);
        errors = ValidateResolution(result, request);
        return errors.Length == 0 ? result : null;
    }

    public static string[] ValidateHandshakeResponse(JsonNode? body)
    {
        var errors = new List<string>();
        if (body is not JsonObject obj) return new[] { "handshake response must be an object" };
        if (!(obj["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var okb) && okb)) errors.Add("ok must be true");
        if (!(obj["managed"] is JsonValue managed && managed.TryGetValue<bool>(out var mb) && mb)) errors.Add("managed must be true");
        if (!obj.ContainsKey("contractVersion") || !IntEquals(obj["contractVersion"], ContractVersion))
            errors.Add($"contractVersion must be {ContractVersion}");
        if (!IsStr(obj["sessionId"])) errors.Add("sessionId must be a non-empty string");
        if (obj["engines"] is not JsonArray engines || engines.Count == 0 || engines.Any(e => !IsEngine(StrValue(e))))
            errors.Add("engines must be a non-empty engine array");
        return errors.ToArray();
    }
}
