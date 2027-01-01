using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

public sealed class SceneLedgerValidationException : Exception
{
    public SceneLedgerValidationException(string message) : base(message) { }
}

/// <summary>
/// W11 T11.2l foundational pure scene-ledger/chapters helpers: canonical JSON,
/// ledger digests/schema check, Unicode quote extraction, N3 flag/config/cap,
/// adaptation error predicate, dialogue restore/check. buildSceneLedger /
/// renderAdaptationInput / checkAdaptation / diffSnapshots / source-revision
/// selection remain later W11 slices.
/// </summary>
public static class SceneLedgerCore
{
    public const int SceneLedgerSchemaVersion = 1;
    public const double N3DefaultMaxChars = 4000;
    public const double N3MaxCharsMin = 1000;
    public const double N3MaxCharsMax = 12000;
    static readonly Regex QuoteRegex = new(@"“[^”]+”|«[^»]+»|""[^""]+""|「[^」]+」|『[^』]+』", RegexOptions.CultureInvariant);
    static readonly Regex PovRegex = new(@"^[a-z0-9:_.-]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static void Check(bool condition, string message) { if (!condition) throw new SceneLedgerValidationException(message); }
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static bool IsObj(JsonNode? node) => node is JsonObject;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<decimal>(out var m)) return (double)m;
        return null;
    }
    static bool IsTrue(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static JsonNode? Canonicalize(JsonNode? value)
    {
        if (value is null) return null;
        if (value is JsonValue) return Clone(value);
        if (value is JsonArray arr)
        {
            var output = new JsonArray();
            foreach (var item in arr) output.Add(Canonicalize(item));
            return output;
        }
        if (value is JsonObject obj)
        {
            var output = new JsonObject();
            foreach (var key in obj.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal))
                output[key] = Canonicalize(obj[key]);
            return output;
        }
        return Clone(value);
    }

    public static string CanonicalJson(JsonNode? value) => JsJson.Stringify(Canonicalize(value));

    static bool SameValue(JsonNode? a, JsonNode? b) => CanonicalJson(a) == CanonicalJson(b);

    public static string LedgerDigest(JsonNode? ledger)
    {
        if (ledger is not JsonObject obj) return StudioOriginCore.Digest(null);
        var rest = new JsonObject();
        foreach (var pair in obj)
            if (pair.Key != "digest") rest[pair.Key] = Clone(pair.Value);
        return StudioOriginCore.Digest(Canonicalize(rest));
    }

    public static JsonArray LedgerDigests(JsonNode? ledgers)
    {
        if (ledgers is not JsonArray arr) return new JsonArray();
        var output = new JsonArray();
        foreach (var item in arr) output.Add(LedgerDigest(item));
        return output;
    }

    public static bool HasSceneLedger(JsonNode? value)
    {
        if (value is not JsonObject obj) return false;
        var version = obj.ContainsKey("schemaVersion") ? Num(obj["schemaVersion"]) : null;
        return version.HasValue && version.Value == SceneLedgerSchemaVersion
            && obj.ContainsKey("digest") && Str(obj["digest"]) is not null
            && obj["events"] is JsonArray && obj["dialogue"] is JsonArray;
    }

    public static List<string> Quotes(string? text)
    {
        var output = new List<string>();
        if (string.IsNullOrEmpty(text)) return output;
        foreach (System.Text.RegularExpressions.Match match in QuoteRegex.Matches(text)) output.Add(match.Value);
        return output;
    }

    static JsonObject? ResolveExtensionMap(JsonNode? input)
    {
        if (input is not JsonObject obj) return null;
        if (obj.ContainsKey("gameExtensions") && obj["gameExtensions"] is JsonObject ge) return ge;
        if (obj.ContainsKey("extensions") && obj["extensions"] is JsonObject ext)
        {
            if (ext.ContainsKey("gameExtensions") && ext["gameExtensions"] is JsonObject extGe) return extGe;
            return ext;
        }
        if (obj.ContainsKey("metadata") && obj["metadata"] is JsonObject meta) return ResolveExtensionMap(meta);
        if (obj.ContainsKey("N3")) return obj;
        return null;
    }

    static JsonNode? ResolvePromptBudgetInput(JsonNode? input)
    {
        if (input is not JsonObject obj) return null;
        if (obj.ContainsKey("gamePromptBudget")) return obj["gamePromptBudget"];
        if (obj.ContainsKey("promptBudget")) return obj["promptBudget"];
        if (obj.ContainsKey("metadata") && obj["metadata"] is JsonObject meta) return ResolvePromptBudgetInput(meta);
        return null;
    }

    static double? PromptWriterMaxChars(JsonNode? raw)
    {
        if (raw is not JsonObject obj) return null;
        var budget = (JsonObject)PromptBudgetCore.NormalizePromptBudget(obj)["budget"]!;
        var per = budget["perBlockMaxChars"] as JsonObject;
        var hasBlockOverride = per is not null && per.ContainsKey("SCENE_LEDGER");
        var writer = Num(budget["writerMaxChars"]) ?? 4000;
        // Defaults writerMaxChars is 4000 (PROMPT_BUDGET_DEFAULTS); compare against that fixed default.
        var writerTouched = writer != 4000;
        if (!writerTouched && !hasBlockOverride) return null;
        var cap = PromptBudgetCore.BlockCap(budget, "SCENE_LEDGER");
        return cap > 0 ? Math.Min(writer, cap) : writer;
    }

    public static bool N3FlagEnabled(JsonNode? input)
    {
        var map = ResolveExtensionMap(input);
        if (map is null) return false;
        var flag = map.ContainsKey("N3") ? map["N3"] : null;
        if (flag is JsonValue v && v.TryGetValue<bool>(out var b) && b) return true;
        return flag is JsonObject fo && fo.ContainsKey("enabled") && IsTrue(fo["enabled"]);
    }

    static double? NumberOrUndefined(JsonNode? value)
    {
        if (value is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return double.IsFinite(d) ? d : null;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<decimal>(out var m)) return (double)m;
            if (v.TryGetValue<string>(out var s))
            {
                var trimmed = s.Trim();
                if (trimmed.Length == 0) return null;
                if (double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed)) return parsed;
            }
        }
        return null;
    }

    public static double N3MaxChars(JsonNode? value)
    {
        var n = NumberOrUndefined(value);
        if (!n.HasValue) return N3DefaultMaxChars;
        var rounded = Math.Floor(n.Value + 0.5);
        return Math.Max(N3MaxCharsMin, Math.Min(N3MaxCharsMax, rounded));
    }

    static string TrimStr(JsonNode? node) => Str(node)?.Trim() ?? "";

    public static JsonObject N3Config(JsonNode? input = null)
    {
        var map = ResolveExtensionMap(input);
        var flag = map is not null && map.ContainsKey("N3") ? map["N3"] as JsonObject : null;
        var config = flag is not null && flag.ContainsKey("config") ? flag["config"] as JsonObject ?? new JsonObject() : new JsonObject();
        var checkRequiredFacts = (config.ContainsKey("checkRequiredFacts") && IsTrue(config["checkRequiredFacts"]))
            || (config.ContainsKey("requiredFacts") && IsTrue(config["requiredFacts"]));
        string rawPov;
        if (config.ContainsKey("povHolderId") && config["povHolderId"] is not null) rawPov = TrimStr(config["povHolderId"]);
        else if (config.ContainsKey("pov") && config["pov"] is not null) rawPov = TrimStr(config["pov"]);
        else rawPov = "";
        var povHolderId = rawPov.Length > 0 && rawPov.Length <= 120 && PovRegex.IsMatch(rawPov) ? rawPov : "pc";
        var budgetMaxChars = PromptWriterMaxChars(ResolvePromptBudgetInput(input));
        var maxChars = !budgetMaxChars.HasValue ? N3MaxChars(config.ContainsKey("maxChars") ? config["maxChars"] : null) : budgetMaxChars.Value;
        return new JsonObject
        {
            ["enabled"] = N3FlagEnabled(input),
            ["maxChars"] = maxChars,
            ["checkRequiredFacts"] = checkRequiredFacts,
            ["povHolderId"] = povHolderId,
        };
    }

    public static bool HasAdaptationErrors(JsonNode? issues)
    {
        if (issues is not JsonArray arr) return false;
        return arr.OfType<JsonObject>().Any(issue => Str(issue.ContainsKey("severity") ? issue["severity"] : null) == "error");
    }

    public static string RestoreDialogue(string prose, JsonArray lines)
    {
        var list = lines.Select(n => Str(n) ?? "").ToList();
        return RestoreDialogue(prose, list);
    }

    public static string RestoreDialogue(string prose, IReadOnlyList<string> lines)
    {
        var offset = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var words = line.Length >= 2 ? line[1..^1] : "";
            var rest = prose[offset..];
            var marker = "{{line" + (i + 1) + "}}";
            var candidates = new List<string> { marker };
            candidates.AddRange(Quotes(rest).Where(q =>
            {
                var inner = q.Length >= 2 ? q[1..^1] : "";
                return inner == words || inner == marker;
            }));
            var found = candidates
                .Select(value => (Value: value, At: rest.IndexOf(value, StringComparison.Ordinal)))
                .Where(x => x.At >= 0)
                .OrderBy(x => x.At)
                .FirstOrDefault();
            if (found.Value is null) break;
            var at = offset + found.At;
            prose = prose[..at] + line + prose[(at + found.Value.Length)..];
            offset = at + line.Length;
        }
        return prose;
    }

    public static void CheckDialogue(JsonObject source, string prose)
    {
        var expected = new List<string>();
        if (source.ContainsKey("beats") && source["beats"] is JsonArray beats)
            foreach (var beat in beats.OfType<JsonObject>())
                expected.AddRange(Quotes(Str(beat.ContainsKey("text") ? beat["text"] : null)));
        var actual = Quotes(prose);
        Check(expected.All(actual.Contains), "Đoạn văn còn thiếu lời thoại đã chọn. Giữ nguyên lời thoại khi sửa.");
        Check(actual.Count == expected.Count && actual.Select((line, i) => line == expected[i]).All(x => x), "Có câu thoại không thuộc phần đã chọn.");
    }
}
