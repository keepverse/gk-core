using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2f WFE knowledge-source deterministic core from
/// srcs/rpg/wfe/knowledge-source.mjs: record chapter detection, raw row
/// normalization, source digest over host-read file hashes and ranked snapshot
/// query. Filesystem root/index/jsonl walking and writes stay Studio host shell.
/// </summary>
public static class WorldForgeKnowledgeCore
{
    static readonly Regex ChapterPattern = new(@"(?:^|[^a-z])ch(\d+)|-O(\d+)-", RegexOptions.CultureInvariant);
    static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static long? Int(JsonNode? node)
    {
        var n = Num(node);
        if (n is null || !double.IsFinite(n.Value) || Math.Floor(n.Value) != n.Value) return null;
        return (long)n.Value;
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
    static string JsString(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (node is JsonArray arr) return string.Join(",", arr.Select(JsString));
        return "[object Object]";
    }
    static string HashRaw(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    static string HashRawJson(JsonNode? node) => HashRaw(JsJson.Stringify(node));
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    public static long? RecordChapter(JsonObject? record)
    {
        if (record is null) return null;
        var values = new List<long>();
        foreach (var key in new[] { "at", "chapter", "first", "from", "since", "upd" })
        {
            if (!record.ContainsKey(key)) continue;
            var value = Int(record[key]);
            if (value is long n && n > 0) values.Add(n);
        }
        foreach (var key in new[] { "src", "id" })
        {
            if (Str(record.ContainsKey(key) ? record[key] : null) is not string text) continue;
            var match = ChapterPattern.Match(text);
            if (!match.Success) continue;
            var digits = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            if (long.TryParse(digits, out var chapter)) values.Add(chapter);
        }
        var positive = values.Where(v => v > 0).ToList();
        return positive.Count > 0 ? positive.Max() : null;
    }

    static JsonNode? NullishField(JsonObject raw, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!raw.ContainsKey(key) || raw[key] is null) continue;
            return raw[key];
        }
        return null;
    }

    public static JsonObject NormalizeRecord(string domain, JsonObject raw)
    {
        var chapter = RecordChapter(raw);
        var subjectNode = NullishField(raw, "target", "subject", "name", "term", "title", "zh", "id");
        var keyNode = NullishField(raw, "key", "field", "kind");
        var valueNode = NullishField(raw, "value", "text", "note", "quote");
        var visibility = domain == "secrets" || IsTrue(raw, "secret") || Str(raw.ContainsKey("visibility") ? raw["visibility"] : null) == "secret"
            || IsTrue(raw, "gmOnly") || Str(raw.ContainsKey("audience") ? raw["audience"] : null) == "gm"
            ? "secret"
            : Str(raw.ContainsKey("visibility") ? raw["visibility"] : null) == "gm" || Str(raw.ContainsKey("audience") ? raw["audience"] : null) == "gm"
                ? "gm" : "public";
        JsonArray? holders = raw.ContainsKey("known") && raw["known"] is JsonArray known ? (JsonArray)Clone(known)!
            : raw.ContainsKey("holders") && raw["holders"] is JsonArray hs ? (JsonArray)Clone(hs)! : null;
        JsonNode? idNode = raw.ContainsKey("id") && raw["id"] is not null ? raw["id"] : null;
        var id = idNode is not null ? JsString(idNode) : domain + ":" + HashRawJson(raw)[..12];
        var kind = raw.ContainsKey("file") && raw["file"] is not null ? JsString(raw["file"]) : domain;
        string text;
        if (valueNode is JsonValue sv && sv.TryGetValue<string>(out var st)) text = st;
        else if (valueNode is null) text = "";
        else text = JsJson.Stringify(valueNode);
        var result = new JsonObject
        {
            ["id"] = id,
            ["domain"] = domain,
            ["kind"] = kind,
            ["chapter"] = chapter.HasValue ? JsonValue.Create(chapter.Value) : null,
            ["subject"] = subjectNode is null ? null : JsonValue.Create(JsString(subjectNode)),
            ["key"] = keyNode is null ? null : JsonValue.Create(JsString(keyNode)),
            ["text"] = text,
            ["storyTime"] = Str(raw.ContainsKey("storyTime") ? raw["storyTime"] : null) is string storyTime ? JsonValue.Create(storyTime) : null,
            ["visibility"] = visibility,
        };
        if (holders is not null) result["holders"] = holders;
        result["status"] = Str(raw.ContainsKey("status") ? raw["status"] : null) is string status ? JsonValue.Create(status) : null;
        result["raw"] = Clone(raw);
        return result;
    }

    static bool IsTrue(JsonObject obj, string key) =>
        obj.ContainsKey(key) && obj[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>sourceDigest over host-read files: parts [domain, relativePath, fileSha256], sorted by path.</summary>
    public static string SourceDigest(IReadOnlyList<(string Domain, string RelativePath, string FileSha256)> files)
    {
        var parts = files.Select(file => new JsonArray(
            file.Domain, file.RelativePath.Replace('\\', '/'), file.FileSha256)).ToList();
        var sorted = parts.OrderBy(part => part[1]!.GetValue<string>(), StringComparer.Ordinal).ToList();
        return HashRawJson(new JsonArray(sorted.Select(p => (JsonNode?)p).ToArray()));
    }

    public static JsonObject QuerySnapshot(JsonArray records, JsonObject? options = null)
    {
        var opts = options ?? new JsonObject();
        var text = opts.ContainsKey("text") ? (opts["text"] is null ? "null" : JsString(opts["text"])) : "";
        var words = Whitespace.Split(text.ToLowerInvariant()).Where(word => word.Length > 1).ToList();
        var kinds = opts.ContainsKey("kinds") && opts["kinds"] is JsonArray karr ? karr : null;
        var subjects = opts.ContainsKey("subjects") && opts["subjects"] is JsonArray sarr ? sarr : null;
        var limit = opts.ContainsKey("limit") && opts["limit"] is not null ? (long)(Num(opts["limit"]) ?? 20) : 20;
        var budgetChars = opts.ContainsKey("budgetChars") && opts["budgetChars"] is not null ? Num(opts["budgetChars"]) ?? 12000 : 12000;
        var scored = new List<(JsonObject Row, double Score)>();
        foreach (var node in records)
        {
            if (node is not JsonObject row) continue;
            var domain = Str(row["domain"]); var kind = Str(row["kind"]);
            if (kinds is not null && !kinds.OfType<JsonValue>().Any(v => v.TryGetValue<string>(out var s) && (s == domain || s == kind))) continue;
            var subjectText = row.ContainsKey("subject") && row["subject"] is not null ? JsString(row["subject"]) : "";
            if (subjects is not null)
            {
                var includes = subjects.OfType<JsonValue>().Any(v =>
                    v.TryGetValue<string>(out var subj) && subjectText.ToLowerInvariant().Contains(subj.ToLowerInvariant(), StringComparison.Ordinal));
                if (!includes) continue;
            }
            var hayParts = new List<string>();
            foreach (var field in new[] { row.ContainsKey("subject") ? row["subject"] : null, row.ContainsKey("key") ? row["key"] : null, row.ContainsKey("text") ? row["text"] : null,
                row["raw"] is JsonObject raw && raw.ContainsKey("quote") ? raw["quote"] : null })
                if (Truthy(field)) hayParts.Add(JsString(field));
            var haystack = string.Join(" ", hayParts).ToLowerInvariant();
            double score = 0;
            foreach (var word in words) if (haystack.Contains(word, StringComparison.Ordinal)) score += 1;
            if (words.Count == 0) score = 1;
            if (score > 0) scored.Add((row, score));
        }
        var sortedScored = scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Row.ContainsKey("id") ? JsString(x.Row["id"]) : "undefined", StringComparer.Ordinal)
            .ToList();
        var outItems = new JsonArray();
        double chars = 0;
        foreach (var (row, score) in sortedScored)
        {
            var textLen = row.ContainsKey("text") && row["text"] is not null ? Str(row["text"])?.Length ?? 0 : 0;
            var subjectLen = row.ContainsKey("subject") && row["subject"] is not null ? (Str(row["subject"])?.Length ?? JsString(row["subject"]).Length) : 0;
            var size = textLen + subjectLen + 20;
            if (outItems.Count >= limit || (outItems.Count > 0 && chars + size > budgetChars)) break;
            var clone = (JsonObject)JsonNode.Parse(row.ToJsonString())!;
            clone["score"] = score;
            outItems.Add(clone);
            chars += size;
        }
        return new JsonObject
        {
            ["items"] = outItems,
            ["chars"] = chars,
            ["totalCandidates"] = sortedScored.Count,
            ["budgetChars"] = budgetChars,
            ["limit"] = limit,
        };
    }

    public static JsonObject BuildSnapshot(
        IReadOnlyList<(string Domain, JsonArray RawRecords)> domains,
        string sourceDigest,
        long? horizon,
        IReadOnlyList<string>? domainFilter = null)
    {
        var finite = horizon.HasValue;
        var horizonKey = finite ? (JsonNode?)JsonValue.Create(horizon!.Value) : null;
        var domainsNode = domainFilter is null ? null : new JsonArray(domainFilter.Select(d => (JsonNode?)d).ToArray());
        var tagInput = new JsonObject
        {
            ["digest"] = sourceDigest,
            ["horizon"] = horizonKey is null ? null : Clone(horizonKey),
            ["domains"] = domainsNode is null ? null : Clone(domainsNode),
            ["adapter"] = 3,
        };
        var tag = HashRawJson(tagInput)[..20];
        var domainMap = domains.ToDictionary(d => d.Domain, d => d.RawRecords, StringComparer.Ordinal);
        var wanted = domains.Select(d => d.Domain)
            .Where(name => domainFilter is null || domainFilter.Contains(name)).ToList();
        var records = new JsonArray();
        var healthDomains = new JsonObject();
        long unmarked = 0, quarantined = 0, droppedFuture = 0, timelineRecords = 0, explanations = 0, storyTime = 0;
        var normalizedList = new List<JsonObject>();
        foreach (var name in wanted)
        {
            var rawList = domainMap.TryGetValue(name, out var raws) ? raws : new JsonArray();
            long kept = 0, dropped = 0;
            foreach (var node in rawList)
            {
                if (node is not JsonObject raw) continue;
                var chapter = RecordChapter(raw);
                if (chapter.HasValue && finite && chapter.Value > horizon!.Value) { dropped++; continue; }
                if (!chapter.HasValue && finite && name != "books") { quarantined++; dropped++; continue; }
                var normalized = NormalizeRecord(name, raw);
                normalizedList.Add(normalized);
                records.Add(Clone(normalized));
                kept++;
                if (!chapter.HasValue) unmarked++;
                if (name == "timeline") timelineRecords++;
                if (name == "explanations") explanations++;
                if (normalized["storyTime"] is JsonValue stv && stv.TryGetValue<string>(out var sts) && sts.Length > 0) storyTime++;
            }
            healthDomains[name] = new JsonObject { ["kept"] = kept, ["droppedFuture"] = dropped };
            droppedFuture += dropped;
        }
        var groups = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var row in normalizedList)
        {
            if (row["chapter"] is null || row["subject"] is null || row["key"] is null) continue;
            var groupKey = Str0(row["subject"]) + "\u0000" + Str0(row["key"]) + "\u0000" + Str0(row["chapter"]);
            if (!groups.TryGetValue(groupKey, out var set)) { set = new HashSet<string>(StringComparer.Ordinal); groups[groupKey] = set; }
            set.Add(Str0(row["text"]));
        }
        var multiGroups = groups.Values.Count(set => set.Count > 1);
        long sourceBytes = 0;
        foreach (var row in normalizedList)
            if (row["raw"] is not null) sourceBytes += Encoding.UTF8.GetByteCount(JsJson.Stringify(row["raw"]));
        var health = new JsonObject
        {
            ["domains"] = healthDomains,
            ["unmarked"] = unmarked,
            ["quarantined"] = quarantined,
            ["droppedFuture"] = droppedFuture,
            ["brokenLines"] = 0,
            ["timelineRecords"] = timelineRecords,
            ["explanations"] = explanations,
            ["storyTime"] = storyTime,
            ["sameTargetKeyChapterGroups"] = multiGroups,
            ["records"] = records.Count,
            ["horizon"] = horizonKey,
            ["sourceDigest"] = sourceDigest,
            ["sourceBytes"] = sourceBytes,
        };
        var manifest = new JsonObject
        {
            ["version"] = 1,
            ["tag"] = tag,
            ["sourceDigest"] = sourceDigest,
            ["horizon"] = Clone(horizonKey),
            ["domains"] = new JsonArray(wanted.Select(d => (JsonNode?)d).ToArray()),
            ["records"] = records.Count,
            ["health"] = health,
        };
        return new JsonObject { ["manifest"] = manifest, ["records"] = records };
    }

    static string Str0(JsonNode? node)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<double>(out var d)) return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
        }
        return "";
    }
}
