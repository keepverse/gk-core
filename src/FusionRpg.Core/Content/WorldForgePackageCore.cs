using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2b pure WFE stable/digest/package functions from
/// srcs/rpg/wfe/template.mjs and package.mjs (stable JSON, template digests,
/// package build/recompute/validate/completeness/rollback/diff). Template build,
/// enrichment audit and compile stay separate slices; fs/LLM stay Studio shell.
/// </summary>
public static class WorldForgeStableCore
{
    public const string PipelineVersion = "wfe-1";
    public const int EnrichmentSchemaVersion = 1;

    public static string Stable(JsonNode? value)
    {
        if (value is JsonArray arr) return "[" + string.Join(",", arr.Select(Stable)) + "]";
        if (value is JsonObject obj)
        {
            var keys = obj.Select(pair => pair.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
            return "{" + string.Join(",", keys.Select(k => JsJson.Stringify(JsonValue.Create(k)) + ":" + Stable(obj[k]))) + "}";
        }
        return value is null ? "null" : JsJson.Stringify(value);
    }

    public static string HashStable(JsonNode? value)
    {
        var text = Stable(value);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonNode? Field(JsonObject obj, string key) => obj.ContainsKey(key) ? Clone(obj[key]) : null;

    static JsonObject TemplateBase(JsonObject template)
    {
        var baseObj = new JsonObject
        {
            ["templateVersion"] = Field(template, "templateVersion"),
            ["kit"] = Field(template, "kit"),
            ["seed"] = Field(template, "seed"),
            ["generatorVersion"] = Field(template, "generatorVersion"),
            ["sourceMode"] = Field(template, "sourceMode"),
            ["horizon"] = Field(template, "horizon"),
            ["canonDigest"] = Field(template, "canonDigest"),
            ["brief"] = Field(template, "brief"),
            ["world"] = Field(template, "world"),
            ["historySkeleton"] = Field(template, "historySkeleton"),
            ["slots"] = template.ContainsKey("slots") && template["slots"] is JsonObject ? Clone(template["slots"]) : new JsonObject(),
        };
        return baseObj;
    }

    public static string TemplateDigest(JsonObject template)
    {
        var obj = new JsonObject
        {
            ["templateVersion"] = Field(template, "templateVersion"),
            ["kit"] = Field(template, "kit"),
            ["seed"] = Field(template, "seed"),
            ["generatorVersion"] = Field(template, "generatorVersion"),
            ["sourceMode"] = Field(template, "sourceMode"),
            ["horizon"] = Field(template, "horizon"),
            ["canonDigest"] = Field(template, "canonDigest"),
            ["brief"] = Field(template, "brief"),
            ["world"] = Field(template, "world"),
            ["historySkeleton"] = Field(template, "historySkeleton"),
            ["needsSkeleton"] = Field(template, "needsSkeleton"),
            ["productionSkeleton"] = Field(template, "productionSkeleton"),
            ["localEnvSkeleton"] = Field(template, "localEnvSkeleton"),
            ["slots"] = template.ContainsKey("slots") && template["slots"] is JsonObject ? Clone(template["slots"]) : new JsonObject(),
        };
        return HashStable(obj);
    }

    public static JsonArray TemplateDigestLegacyVariants(JsonObject template)
    {
        var extras = new[] { "needsSkeleton", "productionSkeleton", "localEnvSkeleton" };
        var result = new JsonArray();
        for (var mask = 0; mask < 7; mask++)
        {
            var obj = TemplateBase(template);
            for (var i = 0; i < extras.Length; i++)
                if ((mask & (1 << i)) != 0) obj[extras[i]] = Field(template, extras[i]);
            result.Add(HashStable(obj));
        }
        return result;
    }
}

public static class WorldForgePackageCore
{
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static bool IsObjectNode(JsonNode? node) => node is JsonObject;

    static readonly Regex Hex64 = new("^[a-f0-9]{64}$", RegexOptions.CultureInvariant);

    static JsonNode? Field(JsonObject? obj, string key) =>
        obj is not null && obj.ContainsKey(key) ? Clone(obj[key]) : null;

    public static JsonObject BuildPackage(JsonObject template, JsonNode? enrichment = null, JsonNode? journal = null)
    {
        var enrichmentDigest = WorldForgeStableCore.HashStable(enrichment is null ? null : Clone(enrichment));
        var journalNode = journal is null ? new JsonArray() : Clone(journal)!;
        var journalDigest = WorldForgeStableCore.HashStable(journalNode);
        var version = template.ContainsKey("templateVersion") && template["templateVersion"] is not null
            ? Clone(template["templateVersion"]) : JsonValue.Create(3);
        var hashInput = new JsonObject
        {
            ["templateVersion"] = Clone(version),
            ["recipeDigest"] = Field(template, "recipeDigest"),
            ["enrichmentDigest"] = enrichmentDigest,
            ["journalDigest"] = journalDigest,
            ["pipelineVersion"] = WorldForgeStableCore.PipelineVersion,
            ["t2SchemaVersion"] = WorldForgeStableCore.EnrichmentSchemaVersion,
        };
        var finalDigest = WorldForgeStableCore.HashStable(hashInput);
        var result = new JsonObject
        {
            ["schemaVersion"] = 2,
            ["templateVersion"] = Clone(version),
        };
        var recipeDigest = Field(template, "recipeDigest");
        if (recipeDigest is not null) result["recipeDigest"] = recipeDigest;
        result["canonDigest"] = template.ContainsKey("canonDigest") && template["canonDigest"] is not null ? Clone(template["canonDigest"]) : null;
        result["template"] = CloneObj(template);
        result["enrichment"] = enrichment is null ? null : Clone(enrichment);
        result["decisionJournal"] = journalNode;
        result["enrichmentDigest"] = enrichmentDigest;
        result["journalDigest"] = journalDigest;
        result["finalDigest"] = finalDigest;
        return result;
    }

    public static string RecomputeFinalDigest(JsonObject pkg)
    {
        var hashInput = new JsonObject
        {
            ["templateVersion"] = Field(pkg, "templateVersion"),
            ["recipeDigest"] = Field(pkg, "recipeDigest"),
            ["enrichmentDigest"] = Field(pkg, "enrichmentDigest"),
            ["journalDigest"] = Field(pkg, "journalDigest"),
            ["pipelineVersion"] = WorldForgeStableCore.PipelineVersion,
            ["t2SchemaVersion"] = WorldForgeStableCore.EnrichmentSchemaVersion,
        };
        return WorldForgeStableCore.HashStable(hashInput);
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

    static JsonObject Issue(string path, string code, string message) =>
        new() { ["path"] = path, ["code"] = code, ["message"] = message };

    public static JsonArray ValidatePackage(JsonNode? pkgNode)
    {
        var issues = new JsonArray();
        if (pkgNode is not JsonObject pkg)
        {
            issues.Add(Issue("/", "not_object", "Package phải là object."));
            return issues;
        }
        var schemaVersion = Num(pkg.ContainsKey("schemaVersion") ? pkg["schemaVersion"] : null);
        if (schemaVersion is null || (schemaVersion != 1 && schemaVersion != 2))
            issues.Add(Issue("/schemaVersion", "version", "schemaVersion phải là 1 hoặc 2."));
        var templateVersion = Num(pkg.ContainsKey("templateVersion") ? pkg["templateVersion"] : null);
        if (templateVersion is null || (templateVersion != 2 && templateVersion != 3))
            issues.Add(Issue("/templateVersion", "version", "templateVersion phải là 2 (legacy) hoặc 3."));
        foreach (var field in new[] { "recipeDigest", "enrichmentDigest", "journalDigest", "finalDigest" })
        {
            var value = Str(pkg.ContainsKey(field) ? pkg[field] : null);
            if (value is null || !Hex64.IsMatch(value))
                issues.Add(Issue("/" + field, "digest", field + " phải là sha256 hex."));
        }
        if (!pkg.ContainsKey("template") || !IsObjectNode(pkg["template"]))
            issues.Add(Issue("/template", "missing", "Thiếu template T1."));
        var enrichmentPresent = pkg.ContainsKey("enrichment");
        if (!enrichmentPresent)
            issues.Add(Issue("/enrichment", "type", "enrichment phải là object hoặc null."));
        else
        {
            var enrichment = pkg["enrichment"];
            if (enrichment is not null && enrichment is not JsonObject)
                issues.Add(Issue("/enrichment", "type", "enrichment phải là object hoặc null."));
        }
        if (!pkg.ContainsKey("decisionJournal") || pkg["decisionJournal"] is not JsonArray)
            issues.Add(Issue("/decisionJournal", "type", "decisionJournal phải là mảng."));
        if (enrichmentPresent && WorldForgeStableCore.HashStable(Clone(pkg["enrichment"])) != Str(pkg["enrichmentDigest"]))
            issues.Add(Issue("/enrichmentDigest", "digest_mismatch", "enrichmentDigest không khớp nội dung."));
        if (pkg.ContainsKey("decisionJournal") && WorldForgeStableCore.HashStable(Clone(pkg["decisionJournal"])) != Str(pkg["journalDigest"]))
            issues.Add(Issue("/journalDigest", "digest_mismatch", "journalDigest không khớp nội dung."));
        if (pkg["template"] is JsonObject template && schemaVersion is not null && schemaVersion >= 2)
        {
            var computed = WorldForgeStableCore.TemplateDigest(template);
            var templateTv = Num(template.ContainsKey("templateVersion") ? template["templateVersion"] : null);
            var legacy = templateVersion == 2 || templateTv == 2
                ? WorldForgeStableCore.TemplateDigestLegacyVariants(template) : new JsonArray();
            var recipeDigest = Str(pkg["recipeDigest"]);
            var templateRecipe = Str(template["recipeDigest"]);
            var okLegacy = legacy.OfType<JsonValue>().Any(v => v.TryGetValue<string>(out var s) && s == templateRecipe)
                && recipeDigest == templateRecipe;
            if ((templateRecipe != computed || recipeDigest != computed) && !okLegacy)
                issues.Add(Issue("/template/recipeDigest", "digest_mismatch", "recipeDigest không khớp nội dung template (kể cả khi trường bị xoá)."));
        }
        else if (pkg["template"] is JsonObject templateFallback && templateFallback.ContainsKey("recipeDigest")
            && templateFallback["recipeDigest"] is JsonValue trv && trv.TryGetValue<string>(out var tRecipe)
            && tRecipe.Length > 0 && tRecipe != Str(pkg.ContainsKey("recipeDigest") ? pkg["recipeDigest"] : null))
        {
            issues.Add(Issue("/recipeDigest", "digest_mismatch", "recipeDigest không khớp template."));
        }
        if (new[] { "recipeDigest", "enrichmentDigest", "journalDigest" }.All(field => Str(pkg.ContainsKey(field) ? pkg[field] : null) is not null)
            && RecomputeFinalDigest(pkg) != Str(pkg["finalDigest"]))
            issues.Add(Issue("/finalDigest", "digest_mismatch", "finalDigest không khớp nội dung package."));
        return issues;
    }

    public static List<string> WorldCompleteness(JsonNode? pkgNode)
    {
        var pkg = pkgNode as JsonObject ?? new JsonObject();
        var template = pkg["template"] as JsonObject ?? new JsonObject();
        var enrichment = pkg["enrichment"] as JsonObject ?? new JsonObject();
        var world = template["world"] as JsonObject ?? new JsonObject();
        var missing = new List<string>();
        void Need(bool ok, string name) { if (!ok) missing.Add(name); }
        bool NonEmptyArray(JsonObject obj, string key) => obj[key] is JsonArray arr && arr.Count > 0;
        Need(NonEmptyArray(world, "places"), "places");
        Need(NonEmptyArray(world, "actors"), "actors");
        Need(NonEmptyArray(world, "factions"), "factions");
        Need(NonEmptyArray(template, "historySkeleton") || NonEmptyArray(enrichment, "historyEvents"), "history");
        foreach (var key in new[] { "grievances", "warCauses", "authorities", "enforcers", "norms", "bottlenecks", "seeds", "items", "recipes" })
            Need(NonEmptyArray(enrichment, key), key);
        Need(NonEmptyArray(enrichment, "needs") || NonEmptyArray(template, "needsSkeleton"), "needs");
        Need(Truthy(enrichment.ContainsKey("environment") ? enrichment["environment"] : null)
            || Truthy(world.ContainsKey("overview") ? world["overview"] : null), "environment");
        Need(NonEmptyArray(template, "productionSkeleton"), "production");
        return missing;
    }

    public static JsonObject RollbackPackage(JsonObject pkg, long seq)
    {
        if (seq < 0) throw new ArgumentException("seq phải là số nguyên ≥ 0.");
        var journalArr = pkg["decisionJournal"] as JsonArray ?? new JsonArray();
        var journal = new JsonArray();
        for (var i = 0; i < journalArr.Count; i++)
        {
            if (journalArr[i] is not JsonObject entry) continue;
            var clone = CloneObj(entry);
            var hasSeq = clone.ContainsKey("seq") && Num(clone["seq"]) is double d && Math.Floor(d) == d;
            if (!hasSeq) clone["seq"] = i + 1;
            journal.Add(clone);
        }
        var kept = new JsonArray();
        foreach (var node in journal)
        {
            if (node is not JsonObject entry) continue;
            var seqNum = Num(entry["seq"]);
            if (seqNum is not null && seqNum.Value <= seq) kept.Add(CloneObj(entry));
        }
        if (kept.Count == journal.Count)
            return new JsonObject { ["package"] = CloneObj(pkg), ["changed"] = false };
        var template = pkg["template"] as JsonObject ?? new JsonObject();
        var enrichment = pkg.ContainsKey("enrichment") ? pkg["enrichment"] : null;
        var rebuilt = BuildPackage(template, enrichment is null ? null : Clone(enrichment), kept);
        return new JsonObject { ["package"] = rebuilt, ["changed"] = true };
    }

    public static JsonObject DiffEnrichment(JsonNode? before, JsonNode? after, int cap = 200)
    {
        static void Flatten(JsonNode? value, string prefix, List<(string Path, JsonNode? Value)> outList)
        {
            if (value is JsonObject obj)
            {
                foreach (var pair in obj)
                {
                    var escaped = pair.Key.Replace("~", "~0").Replace("/", "~1");
                    Flatten(pair.Value, (prefix.Length > 0 ? prefix + "/" : "") + escaped, outList);
                }
                return;
            }
            if (value is JsonArray arr)
            {
                for (var i = 0; i < arr.Count; i++)
                    Flatten(arr[i], (prefix.Length > 0 ? prefix + "/" : "") + i.ToString(System.Globalization.CultureInfo.InvariantCulture), outList);
                return;
            }
            outList.Add((prefix.Length > 0 ? prefix : "/", Clone(value)));
        }
        var aList = new List<(string Path, JsonNode? Value)>();
        var bList = new List<(string Path, JsonNode? Value)>();
        Flatten(before, "", aList);
        Flatten(after, "", bList);
        var a = aList.ToDictionary(x => x.Path, x => x.Value, StringComparer.Ordinal);
        var b = bList.ToDictionary(x => x.Path, x => x.Value, StringComparer.Ordinal);
        var added = new List<string>();
        var removed = new List<string>();
        var changed = new List<string>();
        foreach (var pair in bList)
        {
            if (!a.ContainsKey(pair.Path)) added.Add(pair.Path);
            else if (WorldForgeStableCore.Stable(a[pair.Path]) != WorldForgeStableCore.Stable(pair.Value)) changed.Add(pair.Path);
        }
        foreach (var pair in aList)
            if (!b.ContainsKey(pair.Path)) removed.Add(pair.Path);
        return new JsonObject
        {
            ["added"] = new JsonArray(added.Take(cap).Select(x => (JsonNode?)x).ToArray()),
            ["removed"] = new JsonArray(removed.Take(cap).Select(x => (JsonNode?)x).ToArray()),
            ["changed"] = new JsonArray(changed.Take(cap).Select(x => (JsonNode?)x).ToArray()),
            ["counts"] = new JsonObject { ["added"] = added.Count, ["removed"] = removed.Count, ["changed"] = changed.Count },
        };
    }
}
