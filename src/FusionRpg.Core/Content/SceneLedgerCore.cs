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
public static partial class SceneLedgerCore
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

    readonly struct Opt
    {
        public Opt(bool exists, JsonNode? value) { Exists = exists; Value = value; }
        public bool Exists { get; }
        public JsonNode? Value { get; }
    }
    static Opt GetOpt(JsonObject obj, string key) => obj.ContainsKey(key) ? new Opt(true, obj[key]) : new Opt(false, null);
    static void SetOpt(JsonObject target, string key, Opt opt) { if (opt.Exists) target[key] = Clone(opt.Value); }
    static bool SameOpt(Opt a, Opt b)
    {
        if (!a.Exists && !b.Exists) return true;
        if (a.Exists != b.Exists) return false;
        return SameValue(a.Value, b.Value);
    }
    static bool IsNonEmptyStr(JsonNode? node) => Str(node) is { } s && s.Trim().Length > 0;
    static string CoerceText(JsonNode? value)
    {
        if (value is null) return "null";
        if (value is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsJson.Stringify(v);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return JsJson.Stringify(value);
    }
    static string CoerceTextOpt(Opt opt, string whenMissing = "undefined") => opt.Exists ? CoerceText(opt.Value) : whenMissing;
    public static string FormatValue(JsonNode? value)
    {
        if (value is null) return "null";
        if (value is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            return JsJson.Stringify(v);
        }
        if (value is JsonArray arr) return "[" + string.Join(", ", arr.Select(item => FormatValue(item))) + "]";
        if (value is JsonObject) return FormatValueObject(value);
        return JsJson.Stringify(value);
    }
    static string FormatValueObject(JsonNode value)
    {
        var text = CanonicalJson(value);
        return text.Length > 120 ? text[..117] + "…" : text;
    }
    static string FormatValueOpt(Opt opt) => opt.Exists ? FormatValue(opt.Value) : "—";
    static List<string> UniqSorted(IEnumerable<string> values)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        foreach (var v in values)
        {
            if (string.IsNullOrEmpty(v) || string.IsNullOrWhiteSpace(v)) continue;
            var trimmed = v.Trim();
            if (set.Add(trimmed)) list.Add(trimmed);
        }
        list.Sort(StringComparer.Ordinal);
        return list;
    }
    static readonly Regex StatBodyRegex = new(@"^(?:hp|health|wounds?|injur|body|fatigue|stress|corruption|hunger|thirst)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static string KindForStatKey(string key) => StatBodyRegex.IsMatch(key) ? "body" : "ruleset";
    static int? ParseClockMinutes(string? value)
    {
        if (value is null) return null;
        var match = Regex.Match(value, @"^\s*([01]?\d|2[0-3]):([0-5]\d)\s*$");
        if (!match.Success) return null;
        return int.Parse(match.Groups[1].Value) * 60 + int.Parse(match.Groups[2].Value);
    }
    static JsonObject PoolPartsOpt(Opt raw)
    {
        if (!raw.Exists || raw.Value is null) return new JsonObject();
        if (raw.Value is JsonObject obj) return obj;
        return new JsonObject { ["value"] = Clone(raw.Value) };
    }
    static string SummaryWound(Opt opt)
    {
        if (opt.Exists && opt.Value is JsonObject obj)
        {
            var marks = obj.ContainsKey("marks") && obj["marks"] is JsonArray ma ? ma.Count : (int?)null;
            var overflow = NumberOrUndefined(obj.ContainsKey("overflow") ? obj["overflow"] : null);
            if (marks.HasValue)
            {
                var overflowText = overflow.HasValue && overflow.Value != 0
                    ? "+" + JsNumberText(overflow.Value) : "";
                return marks.Value + overflowText;
            }
        }
        return FormatValueOpt(opt);
    }
    static string JsNumberText(double value) => JsJson.Stringify(JsonValue.Create(value));
    static string SummaryConditions(JsonArray oldArr, JsonArray newArr)
    {
        var oldList = oldArr.Select(Str).Where(v => v is not null).Cast<string>().ToList();
        var nextList = newArr.Select(Str).Where(v => v is not null).Cast<string>().ToList();
        var oldSet = new HashSet<string>(oldList, StringComparer.Ordinal);
        var nextSet = new HashSet<string>(nextList, StringComparer.Ordinal);
        var added = nextList.Where(v => !oldSet.Contains(v)).ToList();
        var removed = oldList.Where(v => !nextSet.Contains(v)).ToList();
        if (added.Count > 0 || removed.Count > 0)
        {
            var parts = new List<string>();
            if (added.Count > 0) parts.Add("+" + string.Join(",", added));
            if (removed.Count > 0) parts.Add("-" + string.Join(",", removed));
            return string.Join(" ", parts);
        }
        return (oldList.Count > 0 ? string.Join(",", oldList) : "none") + "→" + (nextList.Count > 0 ? string.Join(",", nextList) : "none");
    }
    static Dictionary<string, JsonObject> MapByName(JsonNode? list)
    {
        var map = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (list is not JsonArray arr) return map;
        foreach (var node in arr)
        {
            if (node is not JsonObject item) continue;
            var name = Str(item.ContainsKey("name") ? item["name"] : null);
            if (string.IsNullOrWhiteSpace(name)) continue;
            map[name.Trim().ToLowerInvariant()] = item;
        }
        return map;
    }
    static string LabelOf(JsonNode? item)
    {
        if (item is not JsonObject obj) return "";
        var name = GetOpt(obj, "name");
        if (name.Exists && name.Value is not null) return CoerceText(name.Value);
        var cid = GetOpt(obj, "characterId");
        if (cid.Exists && cid.Value is not null) return CoerceText(cid.Value);
        return "";
    }
    static JsonNode? PresenceId(JsonNode? item)
    {
        if (item is not JsonObject obj) return null;
        if (obj.ContainsKey("characterId") && obj["characterId"] is not null) return Clone(obj["characterId"]);
        if (obj.ContainsKey("name") && obj["name"] is not null) return Clone(obj["name"]);
        return null;
    }
    static bool Truthy(JsonNode? node)
    {
        if (node is null) return false;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s)) return s.Length > 0;
            if (v.TryGetValue<double>(out var d)) return d != 0 && !double.IsNaN(d);
            if (v.TryGetValue<int>(out var i)) return i != 0;
            if (v.TryGetValue<long>(out var l)) return l != 0;
            return true;
        }
        return true;
    }
    static bool StrictNodeEqual(JsonNode? a, JsonNode? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;
        if (a is JsonValue av && b is JsonValue bv)
        {
            if (av.TryGetValue<string>(out var as_) || bv.TryGetValue<string>(out _))
                return av.TryGetValue<string>(out as_) && bv.TryGetValue<string>(out var bs) && as_ == bs;
            if (av.TryGetValue<bool>(out var ab) || bv.TryGetValue<bool>(out _))
                return av.TryGetValue<bool>(out ab) && bv.TryGetValue<bool>(out var bb) && ab == bb;
            if (Num(a) is { } an && Num(b) is { } bn) return an == bn;
        }
        return false;
    }
    static bool StrictOptEqual(Opt a, Opt b)
    {
        if (!a.Exists && !b.Exists) return true;
        if (a.Exists != b.Exists) return false;
        return StrictNodeEqual(a.Value, b.Value);
    }
    static JsonObject AWS(JsonObject obj) => obj;
    static void AddPresentField(JsonObject target, JsonObject source, string key)
    {
        if (source.ContainsKey(key)) target[key] = Clone(source[key]);
    }
    static string NullishText(JsonObject obj, string key, string fallback)
    {
        if (obj.ContainsKey(key) && obj[key] is not null) return CoerceText(obj[key]);
        return fallback;
    }

    /// <summary>
    /// Pure Studio scene-ledger diffSnapshots: deterministic time/location/presence,
    /// stats, ruleset live pools/tracks/conditions/wounds, clocks descriptors sorted
    /// by path. Host actor id resolver is an injected callback.
    /// </summary>
    public static JsonArray DiffSnapshots(JsonNode? beforeNode, JsonNode? afterNode, Func<string, string?>? resolveActorId = null)
    {
        if (beforeNode is not JsonObject before || afterNode is not JsonObject after) return new JsonArray();
        var output = new List<JsonObject>();
        void Add(JsonObject desc) => output.Add(desc);

        foreach (var field in new[] { "date", "time", "weather", "temperature" })
        {
            var oldOpt = GetOpt(before, field);
            var nextOpt = GetOpt(after, field);
            if (!oldOpt.Exists && !nextOpt.Exists) continue;
            if (SameOpt(oldOpt, nextOpt)) continue;
            var desc = new JsonObject { ["kind"] = "time", ["path"] = field };
            SetOpt(desc, "before", oldOpt);
            SetOpt(desc, "after", nextOpt);
            desc["outcome"] = field == "time"
                ? FormatValueOpt(oldOpt) + "→" + FormatValueOpt(nextOpt)
                : field + " " + FormatValueOpt(oldOpt) + "→" + FormatValueOpt(nextOpt);
            if (field == "time")
            {
                var oldMinutes = oldOpt.Exists ? ParseClockMinutes(Str(oldOpt.Value)) : null;
                var nextMinutes = nextOpt.Exists ? ParseClockMinutes(Str(nextOpt.Value)) : null;
                if (oldMinutes.HasValue && nextMinutes.HasValue && nextMinutes.Value > oldMinutes.Value && nextMinutes.Value - oldMinutes.Value > 0)
                    desc["cost"] = new JsonObject { ["minutes"] = nextMinutes.Value - oldMinutes.Value };
            }
            Add(desc);
        }

        var bLoc = GetOpt(before, "location");
        var aLoc = GetOpt(after, "location");
        if (!SameOpt(bLoc, aLoc))
        {
            var desc = new JsonObject { ["kind"] = "move", ["path"] = "location" };
            SetOpt(desc, "before", bLoc);
            SetOpt(desc, "after", aLoc);
            desc["outcome"] = FormatValueOpt(bLoc) + "→" + FormatValueOpt(aLoc);
            var placeOpt = GetOpt(after, "placeId");
            if (IsNonEmptyStr(placeOpt.Value))
            {
                var arr = new JsonArray();
                arr.Add(Str(placeOpt.Value)!.Trim());
                desc["targetIds"] = arr;
            }
            Add(desc);
        }

        var presentBefore = before["presentCharacters"] as JsonArray ?? new JsonArray();
        var presentAfter = after["presentCharacters"] as JsonArray ?? new JsonArray();
        var idsBefore = new JsonArray(presentBefore.Select(PresenceId).ToArray());
        var idsAfter = new JsonArray(presentAfter.Select(PresenceId).ToArray());
        if (!SameValue(idsBefore, idsAfter))
        {
            var labelsBefore = new JsonArray(presentBefore.Select(i => (JsonNode?)LabelOf(i)).ToArray());
            var labelsAfter = new JsonArray(presentAfter.Select(i => (JsonNode?)LabelOf(i)).ToArray());
            var labelTextsAfter = presentAfter.Select(LabelOf).Where(x => x.Length > 0).ToList();
            var desc = new JsonObject
            {
                ["kind"] = "move",
                ["path"] = "presentCharacters",
                ["before"] = labelsBefore,
                ["after"] = labelsAfter,
                ["outcome"] = "present " + (labelTextsAfter.Count > 0 ? string.Join(", ", labelTextsAfter) : "none"),
            };
            var addedIds = new List<string>();
            foreach (var item in presentAfter)
            {
                if (item is not JsonObject afterItem) continue;
                var cidOpt = GetOpt(afterItem, "characterId");
                if (!Truthy(cidOpt.Value)) continue;
                var cid = Str(cidOpt.Value);
                if (cid is null) continue;
                var found = presentBefore.OfType<JsonObject>().Any(oldItem =>
                    GetOpt(oldItem, "characterId").Value is JsonNode oldId && Str(oldId) == cid);
                if (!found && !addedIds.Contains(cid)) addedIds.Add(cid);
            }
            var targetIds = UniqSorted(addedIds);
            if (targetIds.Count > 0)
            {
                var arr = new JsonArray();
                foreach (var v in targetIds) arr.Add(v);
                desc["targetIds"] = arr;
            }
            Add(desc);
        }

        JsonObject? FindAfterChar(JsonObject old)
        {
            var cid = GetOpt(old, "characterId");
            if (Truthy(cid.Value))
                return presentAfter.OfType<JsonObject>().FirstOrDefault(c =>
                    GetOpt(c, "characterId").Value is JsonNode cc && StrictNodeEqual(cc, cid.Value));
            var name = GetOpt(old, "name");
            if (Truthy(name.Value))
                return presentAfter.OfType<JsonObject>().FirstOrDefault(c =>
                    GetOpt(c, "name").Value is JsonNode cn && StrictNodeEqual(cn, name.Value));
            return null;
        }
        foreach (var oldNode in presentBefore.OfType<JsonObject>())
        {
            if (oldNode["stats"] is not JsonObject oldStats) continue;
            var nextChar = FindAfterChar(oldNode);
            if (nextChar is null || nextChar["stats"] is not JsonObject nextStats) continue;
            var label = NullishText(oldNode, "name", NullishText(oldNode, "characterId", "character"));
            var keys = UniqSorted(oldStats.Select(p => p.Key).Concat(nextStats.Select(p => p.Key)));
            foreach (var key in keys)
            {
                var oldValue = GetOpt(oldStats, key);
                var newValue = GetOpt(nextStats, key);
                if (SameOpt(oldValue, newValue)) continue;
                var cidOpt = GetOpt(oldNode, "characterId");
                var actorId = cidOpt.Exists && cidOpt.Value is not null ? CoerceText(cidOpt.Value) : null;
                var desc = new JsonObject
                {
                    ["kind"] = KindForStatKey(key),
                    ["path"] = $"presentCharacters.{label}.stats.{key}",
                };
                if (!string.IsNullOrEmpty(actorId)) desc["actorId"] = actorId;
                SetOpt(desc, "before", oldValue);
                SetOpt(desc, "after", newValue);
                desc["outcome"] = $"{label} {key} {FormatValueOpt(oldValue)}→{FormatValueOpt(newValue)}";
                Add(desc);
            }
        }

        foreach (var field in new[] { "playerStats", "personaStats" })
        {
            var bField = before[field] as JsonObject;
            var aField = after[field] as JsonObject;
            if (bField is null && aField is null) continue;
            var old = bField ?? new JsonObject();
            var next = aField ?? new JsonObject();
            var keys = UniqSorted(old.Select(p => p.Key).Concat(next.Select(p => p.Key)));
            foreach (var key in keys)
            {
                var oldVal = GetOpt(old, key);
                var nextVal = GetOpt(next, key);
                if (SameOpt(oldVal, nextVal)) continue;
                var desc = new JsonObject
                {
                    ["kind"] = KindForStatKey(key),
                    ["path"] = $"{field}.{key}",
                    ["actorId"] = "pc",
                };
                SetOpt(desc, "before", oldVal);
                SetOpt(desc, "after", nextVal);
                desc["outcome"] = $"{field} {key} {FormatValueOpt(oldVal)}→{FormatValueOpt(nextVal)}";
                Add(desc);
            }
        }

        var liveBefore = before["rulesetLive"] as JsonObject ?? new JsonObject();
        var liveAfter = after["rulesetLive"] as JsonObject ?? new JsonObject();
        var liveKeys = UniqSorted(liveBefore.Select(p => p.Key).Concat(liveAfter.Select(p => p.Key)));
        foreach (var characterKey in liveKeys)
        {
            var oldState = liveBefore[characterKey] as JsonObject ?? new JsonObject();
            var newState = liveAfter[characterKey] as JsonObject ?? new JsonObject();
            string? actorId = characterKey == "pc" ? "pc" : characterKey == "party" ? "party" : resolveActorId?.Invoke(characterKey);
            var prefix = characterKey == "pc" ? "" : characterKey + " ";
            JsonObject BaseDesc(string kind, string path)
            {
                var d = new JsonObject { ["kind"] = kind, ["path"] = path };
                if (!string.IsNullOrEmpty(actorId)) d["actorId"] = actorId;
                return d;
            }

            var oldPools = oldState["pools"] as JsonObject ?? new JsonObject();
            var newPools = newState["pools"] as JsonObject ?? new JsonObject();
            foreach (var pool in UniqSorted(oldPools.Select(p => p.Key).Concat(newPools.Select(p => p.Key))))
            {
                var oldPool = PoolPartsOpt(GetOpt(oldPools, pool));
                var newPool = PoolPartsOpt(GetOpt(newPools, pool));
                if (SameValue(oldPool, newPool)) continue;
                foreach (var part in new[] { "value", "temp", "sealed", "lasting", "above" })
                {
                    var oldVal = GetOpt(oldPool, part);
                    var newVal = GetOpt(newPool, part);
                    if (SameOpt(oldVal, newVal)) continue;
                    if (!oldVal.Exists && !newVal.Exists) continue;
                    var suffix = part == "value" ? "" : "." + part;
                    var desc = BaseDesc("ruleset", $"{characterKey}.pools.{pool}{suffix}");
                    SetOpt(desc, "before", oldVal);
                    SetOpt(desc, "after", newVal);
                    desc["outcome"] = $"{prefix}{pool}{suffix} {FormatValueOpt(oldVal)}→{FormatValueOpt(newVal)}";
                    Add(desc);
                }
            }

            foreach (var field in new[] { "tracks", "progress", "lowered", "raised" })
            {
                var oldMap = oldState[field] as JsonObject ?? new JsonObject();
                var newMap = newState[field] as JsonObject ?? new JsonObject();
                foreach (var key in UniqSorted(oldMap.Select(p => p.Key).Concat(newMap.Select(p => p.Key))))
                {
                    var oldVal = GetOpt(oldMap, key);
                    var newVal = GetOpt(newMap, key);
                    if (SameOpt(oldVal, newVal)) continue;
                    var desc = BaseDesc("ruleset", $"{characterKey}.{field}.{key}");
                    SetOpt(desc, "before", oldVal);
                    SetOpt(desc, "after", newVal);
                    desc["outcome"] = $"{prefix}{field}.{key} {FormatValueOpt(oldVal)}→{FormatValueOpt(newVal)}";
                    Add(desc);
                }
            }

            var oldAbilities = oldState["abilities"] as JsonObject ?? new JsonObject();
            var newAbilities = newState["abilities"] as JsonObject ?? new JsonObject();
            foreach (var key in UniqSorted(oldAbilities.Select(p => p.Key).Concat(newAbilities.Select(p => p.Key))))
            {
                var oldAbility = oldAbilities[key] as JsonObject ?? new JsonObject();
                var newAbility = newAbilities[key] as JsonObject ?? new JsonObject();
                foreach (var part in new[] { "score", "max" })
                {
                    var oldVal = GetOpt(oldAbility, part);
                    var newVal = GetOpt(newAbility, part);
                    if (SameOpt(oldVal, newVal)) continue;
                    if (!oldVal.Exists && !newVal.Exists) continue;
                    var desc = BaseDesc("ruleset", $"{characterKey}.abilities.{key}.{part}");
                    SetOpt(desc, "before", oldVal);
                    SetOpt(desc, "after", newVal);
                    desc["outcome"] = $"{prefix}{key}.{part} {FormatValueOpt(oldVal)}→{FormatValueOpt(newVal)}";
                    Add(desc);
                }
            }

            var oldConditions = GetOpt(oldState, "conditions");
            var newConditions = GetOpt(newState, "conditions");
            if (!SameOpt(oldConditions, newConditions))
            {
                var oldArr = oldConditions.Exists && oldConditions.Value is JsonArray oa ? oa : new JsonArray();
                var newArr = newConditions.Exists && newConditions.Value is JsonArray na ? na : new JsonArray();
                var desc = BaseDesc("body", $"{characterKey}.conditions");
                desc["before"] = Clone(oldArr);
                desc["after"] = Clone(newArr);
                desc["outcome"] = $"{prefix}conditions {SummaryConditions(oldArr, newArr)}";
                Add(desc);
            }

            var oldWounds = oldState["wounds"] as JsonObject ?? new JsonObject();
            var newWounds = newState["wounds"] as JsonObject ?? new JsonObject();
            foreach (var key in UniqSorted(oldWounds.Select(p => p.Key).Concat(newWounds.Select(p => p.Key))))
            {
                var oldVal = GetOpt(oldWounds, key);
                var newVal = GetOpt(newWounds, key);
                if (SameOpt(oldVal, newVal)) continue;
                var desc = BaseDesc("body", $"{characterKey}.wounds.{key}");
                SetOpt(desc, "before", oldVal);
                SetOpt(desc, "after", newVal);
                desc["outcome"] = $"{prefix}wounds.{key} {SummaryWound(oldVal)}→{SummaryWound(newVal)}";
                Add(desc);
            }
        }

        var oldClocks = MapByName(before["rulesetClocks"]);
        var newClocks = MapByName(after["rulesetClocks"]);
        var clockKeys = UniqSorted(oldClocks.Keys.Concat(newClocks.Keys));
        foreach (var key in clockKeys)
        {
            oldClocks.TryGetValue(key, out var oldClock);
            newClocks.TryGetValue(key, out var nextClock);
            var oldLabel = oldClock is not null
                ? CoerceTextOpt(GetOpt(oldClock, "filled")) + "/" + CoerceTextOpt(GetOpt(oldClock, "size"))
                : "—";
            var newLabel = nextClock is not null
                ? CoerceTextOpt(GetOpt(nextClock, "filled")) + "/" + CoerceTextOpt(GetOpt(nextClock, "size"))
                : "—";
            if (oldClock is not null && nextClock is not null
                && StrictOptEqual(GetOpt(oldClock, "size"), GetOpt(nextClock, "size"))
                && StrictOptEqual(GetOpt(oldClock, "filled"), GetOpt(nextClock, "filled"))
                && StrictOptEqual(GetOpt(oldClock, "name"), GetOpt(nextClock, "name")))
                continue;
            var desc = new JsonObject { ["kind"] = "ruleset", ["path"] = $"rulesetClocks.{key}" };
            if (oldClock is not null)
            {
                var oldDesc = new JsonObject();
                AddPresentField(oldDesc, oldClock, "name");
                AddPresentField(oldDesc, oldClock, "size");
                AddPresentField(oldDesc, oldClock, "filled");
                desc["before"] = oldDesc;
            }
            if (nextClock is not null)
            {
                var nextDesc = new JsonObject();
                AddPresentField(nextDesc, nextClock, "name");
                AddPresentField(nextDesc, nextClock, "size");
                AddPresentField(nextDesc, nextClock, "filled");
                desc["after"] = nextDesc;
            }
            var clockName = nextClock is not null && nextClock.ContainsKey("name") && nextClock["name"] is not null
                ? CoerceText(nextClock["name"])
                : oldClock is not null && oldClock.ContainsKey("name") && oldClock["name"] is not null
                    ? CoerceText(oldClock["name"])
                    : key;
            desc["outcome"] = $"clock {clockName} {oldLabel}→{newLabel}";
            Add(desc);
        }

        output.Sort((a, b) => string.CompareOrdinal(Str(a["path"]) ?? "", Str(b["path"]) ?? ""));
        var result = new JsonArray();
        foreach (var item in output) result.Add(item);
        return result;
    }

    sealed class SelItem
    {
        public JsonNode? Turn { get; init; }
        public object? TurnEntry { get; init; }
        public double TurnNumber { get; init; }
        public JsonObject Block { get; init; } = new();
        public int BlockIndex { get; init; }
        public long OrderIndex { get; init; }
        public string Key { get; init; } = "";
        public JsonObject? Source { get; init; }
    }
    sealed class SelEntry
    {
        public JsonObject Turn { get; init; } = new();
        public double TurnNumber { get; init; }
        public int Index { get; init; }
        public List<SelItem> Blocks { get; } = new();
    }
    sealed class SelResult
    {
        public List<SelEntry> TurnEntries { get; } = new();
        public Dictionary<string, SelItem> ByKey { get; } = new(StringComparer.Ordinal);
        public List<SelItem> Selected { get; } = new();
    }

    static double? IntegerOrUndefined(JsonNode? node, double min = 0)
    {
        var n = NumberOrUndefined(node);
        if (!n.HasValue || Math.Floor(n.Value) != n.Value || n.Value < min) return null;
        return n.Value;
    }
    static string JsToString(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            return JsJson.Stringify(v);
        }
        if (node is JsonArray arr) return string.Join(",", arr.Select(item => item is null ? "" : JsToString(item)));
        return "[object Object]";
    }
    static string JsPropText(JsonObject obj, string key) =>
        !obj.ContainsKey(key) ? "undefined" : JsToString(obj[key]);
    static string NumberTemplate(double value) =>
        Math.Floor(value) == value && Math.Abs(value) <= 9007199254740991 ? ((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture) : JsJson.Stringify(JsonValue.Create(value));
    static string BlockKey(JsonObject? block, double turn, int index)
    {
        if (block is not null && block.ContainsKey("key") && block["key"] is not null) return JsToString(block["key"]);
        return NumberTemplate(turn) + "." + index;
    }
    static JsonObject? NormalizeSource(JsonNode? sourceNode)
    {
        if (sourceNode is not JsonObject source) return null;
        var rawMessage = GetOpt(source, "message");
        JsonNode? messageNode;
        if (rawMessage.Exists && rawMessage.Value is not null) messageNode = rawMessage.Value;
        else
        {
            var messageId = GetOpt(source, "messageId");
            if (messageId.Exists && messageId.Value is not null) messageNode = messageId.Value;
            else
            {
                var id = GetOpt(source, "id");
                messageNode = id.Exists && id.Value is not null ? id.Value : null;
            }
        }
        if (messageNode is null || JsToString(messageNode) == "") return null;
        var swipe = IntegerOrUndefined(GetOpt(source, "swipe").Value, 0)
            ?? IntegerOrUndefined(GetOpt(source, "swipeIndex").Value, 0)
            ?? 0;
        var result = new JsonObject
        {
            ["message"] = JsToString(messageNode),
            ["swipe"] = (long)swipe,
        };
        if (source.ContainsKey("hash") && source["hash"] is JsonValue hv && hv.TryGetValue<string>(out var hs))
            result["hash"] = hs;
        return result;
    }
    static List<JsonObject> TurnSources(JsonNode? turnNode)
    {
        var output = new List<JsonObject>();
        if (turnNode is not JsonObject turn) return output;
        var raw = new List<JsonNode?>();
        var sourceOpt = GetOpt(turn, "source");
        if (sourceOpt.Exists && sourceOpt.Value is JsonArray srcArr) raw.AddRange(srcArr);
        else
        {
            var sourcesOpt = GetOpt(turn, "sources");
            if (sourcesOpt.Exists && sourcesOpt.Value is JsonArray srcsArr) raw.AddRange(srcsArr);
            else if (sourceOpt.Exists && Truthy(sourceOpt.Value)) raw.Add(sourceOpt.Value);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in raw)
        {
            var src = NormalizeSource(item);
            if (src is null) continue;
            var key = SourceKey(src);
            if (!seen.Add(key)) continue;
            output.Add(src);
        }
        if (output.Count == 0 && turn["blocks"] is JsonArray blocks)
        {
            foreach (var blockNode in blocks)
            {
                var block = blockNode as JsonObject;
                var src = block is null ? null : NormalizeSource(GetOpt(block, "source").Value);
                if (src is null) continue;
                var key = SourceKey(src);
                if (!seen.Add(key)) continue;
                output.Add(src);
            }
        }
        return output;
    }
    static string SourceKey(JsonObject source) =>
        (Str(source["message"]) ?? JsToString(source["message"])) + ":" + (Num(source["swipe"]) is { } sw ? NumberTemplate(sw) : "0");
    static List<(bool IsNum, double Num, string Text)> NaturalKeyParts(string key)
    {
        var output = new List<(bool, double, string)>();
        foreach (var part in key.Split('.'))
        {
            var n = NumberOrUndefined(JsonValue.Create(part));
            if (n.HasValue) output.Add((true, n.Value, ""));
            else output.Add((false, 0, part));
        }
        return output;
    }
    static int CompareBlockKeys(string a, string b)
    {
        var pa = NaturalKeyParts(a);
        var pb = NaturalKeyParts(b);
        var len = Math.Max(pa.Count, pb.Count);
        for (var i = 0; i < len; i++)
        {
            var hasA = i < pa.Count;
            var hasB = i < pb.Count;
            if (!hasA && !hasB) continue;
            if (hasA && hasB)
            {
                if (pa[i].IsNum && pb[i].IsNum)
                {
                    if (pa[i].Num == pb[i].Num) continue;
                    return pa[i].Num < pb[i].Num ? -1 : 1;
                }
                if (!pa[i].IsNum && !pb[i].IsNum && pa[i].Text == pb[i].Text) continue;
            }
            var sa = hasA ? (pa[i].IsNum ? NumberTemplate(pa[i].Num) : pa[i].Text) : "";
            var sb = hasB ? (pb[i].IsNum ? NumberTemplate(pb[i].Num) : pb[i].Text) : "";
            var cmp = string.CompareOrdinal(sa, sb);
            if (cmp != 0) return cmp < 0 ? -1 : 1;
        }
        var final = string.CompareOrdinal(a, b);
        return final < 0 ? -1 : final > 0 ? 1 : 0;
    }
    static SelResult ResolveSelection(JsonObject input, JsonArray turnsInput)
    {
        var result = new SelResult();
        for (var index = 0; index < turnsInput.Count; index++)
        {
            if (turnsInput[index] is not JsonObject turn) continue;
            var turnNumber = IntegerOrUndefined(GetOpt(turn, "turn").Value, 1) ?? index + 1;
            var entry = new SelEntry { Turn = turn, TurnNumber = turnNumber, Index = index };
            result.TurnEntries.Add(entry);
            var blocks = turn["blocks"] as JsonArray ?? new JsonArray();
            for (var blockIndex = 0; blockIndex < blocks.Count; blockIndex++)
            {
                if (blocks[blockIndex] is not JsonObject block) continue;
                var key = BlockKey(block, turnNumber, blockIndex);
                var sources = TurnSources(turn);
                var explicitSource = NormalizeSource(GetOpt(block, "source").Value);
                JsonObject? source;
                if (explicitSource is not null) source = explicitSource;
                else if (Str(GetOpt(block, "role").Value) == "player")
                    source = sources.Count > 0 ? sources[0] : null;
                else source = sources.Count > 0 ? (sources[^1] ?? sources[0]) : null;
                var item = new SelItem
                {
                    Turn = turn,
                    TurnEntry = entry,
                    TurnNumber = turnNumber,
                    Block = block,
                    BlockIndex = blockIndex,
                    OrderIndex = (long)result.TurnEntries.Count * 100000 + blockIndex,
                    Key = key,
                    Source = source,
                };
                entry.Blocks.Add(item);
                if (!result.ByKey.ContainsKey(key)) result.ByKey[key] = item;
            }
        }
        var explicitBlocks = input.ContainsKey("blocks") && input["blocks"] is JsonArray blocksArr && blocksArr.Count > 0;
        HashSet<string>? selectedKeys = null;
        if (input.ContainsKey("selectedKeys"))
        {
            selectedKeys = new HashSet<string>(StringComparer.Ordinal);
            if (input["selectedKeys"] is JsonArray sk)
                foreach (var k in sk) selectedKeys.Add(JsToString(k));
        }
        var seenEntries = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (explicitBlocks)
        {
            var inputBlocks = (JsonArray)input["blocks"]!;
            for (var index = 0; index < inputBlocks.Count; index++)
            {
                if (inputBlocks[index] is not JsonObject block) continue;
                var key = block.ContainsKey("key") ? JsToString(block["key"]) : "";
                result.ByKey.TryGetValue(key, out var found);
                if (key.Length == 0) found = null;
                var turnOpt = GetOpt(block, "turn");
                JsonNode? turnObj = found?.Turn ?? (turnOpt.Value is JsonObject turnObjCandidate ? turnObjCandidate : null);
                var turnNumber = IntegerOrUndefined(turnOpt.Value, 1)
                    ?? found?.TurnNumber
                    ?? IntegerOrUndefined(turnObj is JsonObject tro ? GetOpt(tro, "turn").Value : null, 1)
                    ?? 0;
                var source = NormalizeSource(GetOpt(block, "source").Value) ?? found?.Source;
                var item = new SelItem
                {
                    Turn = turnObj,
                    TurnEntry = found?.TurnEntry,
                    TurnNumber = turnNumber,
                    Block = block,
                    BlockIndex = found?.BlockIndex ?? index,
                    OrderIndex = found?.OrderIndex ?? index,
                    Key = key.Length > 0 ? key : BlockKey(block, turnNumber, index),
                    Source = source,
                };
                var identity = (object?)found ?? item;
                if (!seenEntries.Add(identity)) continue;
                result.Selected.Add(item);
            }
        }
        else
        {
            foreach (var entry in result.TurnEntries)
            {
                foreach (var item in entry.Blocks)
                {
                    if (selectedKeys is not null && !selectedKeys.Contains(item.Key)) continue;
                    if (!seenEntries.Add(item)) continue;
                    result.Selected.Add(item);
                }
            }
        }
        result.Selected.Sort((a, b) =>
        {
            var c = a.TurnNumber.CompareTo(b.TurnNumber);
            if (c != 0) return c;
            c = a.OrderIndex.CompareTo(b.OrderIndex);
            if (c != 0) return c;
            return CompareBlockKeys(a.Key, b.Key);
        });
        return result;
    }
    static string RevisionText(JsonNode? turnNode)
    {
        if (turnNode is not JsonObject turn) return "";
        var revision = GetOpt(turn, "revision");
        if (!revision.Exists) return "";
        if (revision.Value is JsonValue sv && sv.TryGetValue<string>(out var s)) return s;
        return JsToString(revision.Value);
    }
    public static JsonArray CollectSourceRevisions(JsonNode? turnsInput, JsonNode? selectedKeys = null)
    {
        var turns = turnsInput as JsonArray ?? new JsonArray();
        var input = new JsonObject();
        if (selectedKeys is not null) input["selectedKeys"] = Clone(selectedKeys);
        var selection = ResolveSelection(input, turns);
        var byTurn = new Dictionary<double, List<SelItem>>();
        foreach (var item in selection.Selected)
        {
            if (!byTurn.TryGetValue(item.TurnNumber, out var list)) byTurn[item.TurnNumber] = list = new List<SelItem>();
            list.Add(item);
        }
        var output = new JsonArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var turnNumber in byTurn.Keys.OrderBy(x => x))
        {
            var items = byTurn[turnNumber];
            var turn = items[0].Turn;
            var turnRevision = RevisionText(turn);
            var sources = new List<JsonObject>(TurnSources(turn));
            foreach (var item in items) if (item.Source is not null) sources.Add(item.Source);
            foreach (var source in sources)
            {
                var key = SourceKey(source);
                if (!seen.Add(key)) continue;
                output.Add(new JsonObject
                {
                    ["messageId"] = Clone(source["message"]),
                    ["swipeIndex"] = Clone(source["swipe"]),
                    ["hash"] = source.ContainsKey("hash") && source["hash"] is JsonValue hv && hv.TryGetValue<string>(out var hs) ? hs : "",
                    ["turnRevision"] = turnRevision,
                });
            }
        }
        return output;
    }
    public static bool SameSourceRevisions(JsonNode? ledgerNode, JsonNode? turnsInput)
    {
        if (ledgerNode is not JsonObject ledger || ledger["sourceRevisions"] is not JsonArray revisions) return false;
        var turns = turnsInput as JsonArray ?? new JsonArray();
        var current = new Dictionary<string, (string Hash, string TurnRevision)>(StringComparer.Ordinal);
        for (var index = 0; index < turns.Count; index++)
        {
            if (turns[index] is not JsonObject turn) continue;
            var turnRevision = RevisionText(turn);
            _ = IntegerOrUndefined(GetOpt(turn, "turn").Value, 1) ?? index + 1;
            foreach (var source in TurnSources(turn))
            {
                var hash = source.ContainsKey("hash") && source["hash"] is JsonValue hv && hv.TryGetValue<string>(out var hs) ? hs : "";
                current[SourceKey(source)] = (hash, turnRevision);
            }
        }
        foreach (var entryNode in revisions)
        {
            if (entryNode is not JsonObject entry) return false;
            var key = JsPropText(entry, "messageId") + ":" + JsPropText(entry, "swipeIndex");
            if (!current.TryGetValue(key, out var found)) return false;
            var hashOpt = GetOpt(entry, "hash");
            var expectedHash = !hashOpt.Exists || hashOpt.Value is null ? "" : Str(hashOpt.Value);
            if (expectedHash is null || found.Hash != expectedHash) return false;
            var revOpt = GetOpt(entry, "turnRevision");
            var expectedRev = !revOpt.Exists || revOpt.Value is null ? "" : Str(revOpt.Value);
            if (expectedRev is null || found.TurnRevision != expectedRev) return false;
        }
        return true;
    }
}
