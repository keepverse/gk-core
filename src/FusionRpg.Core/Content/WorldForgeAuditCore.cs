using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2d deterministic WFE T2 enrichment audit from srcs/rpg/wfe/enrich.mjs:
/// required/optional shape, ref resolution with bare-id repair, enum/range/text/
/// pattern checks, caps, item/recipe/need/environment/config validation. LLM
/// enrichment/repair loop stays Studio host shell.
/// </summary>
public static class WorldForgeAuditCore
{
    public static readonly string[] GrievanceMotives = { "economic", "political", "cultural", "ethnic", "territorial", "religious", "kinship", "betrayal" };
    public static readonly string[] WarAims = { "defend", "capture_place", "tribute", "punish", "secede", "install_ruler" };
    public static readonly string[] AuthorityScopes = { "gate", "tax", "seat", "craft", "holy", "market", "military" };
    static readonly string[] RequiredArrays = { "grievances", "warCauses", "authorities", "enforcers", "norms", "bottlenecks", "seeds", "causalLinks" };
    static readonly string[] OptionalArrays = { "items", "recipes", "needs" };
    static readonly string[] OptionalObjects = { "environment", "config" };
    static readonly Regex AspectKey = new("^[a-zA-Z0-9][a-zA-Z0-9.:_-]{0,31}$", RegexOptions.CultureInvariant);

    static bool IsObject(JsonNode? node) => node is JsonObject;
    static bool Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static bool FiniteNum(JsonNode? node) => Num(node) is double d && double.IsFinite(d);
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
    static string JsStr(JsonObject row, string field)
    {
        if (!row.ContainsKey(field)) return "undefined";
        var node = row[field];
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }
    static string StrKey(JsonNode? node) => node is null ? "null" : Str(node) ?? node.ToJsonString();

    static JsonObject Issue(string path, string code, string message) =>
        new() { ["path"] = path, ["code"] = code, ["message"] = message };

    static List<JsonObject> ObjArray(JsonObject obj, string key)
    {
        if (obj[key] is JsonArray arr) return arr.OfType<JsonObject>().ToList();
        return new List<JsonObject>();
    }
    static List<JsonNode?> RawArray(JsonObject obj, string key) =>
        obj[key] is JsonArray arr ? arr.ToList() : new List<JsonNode?>();

    public static JsonObject EmptyEnrichment() => new()
    {
        ["grievances"] = new JsonArray(), ["warCauses"] = new JsonArray(), ["authorities"] = new JsonArray(),
        ["enforcers"] = new JsonArray(), ["norms"] = new JsonArray(), ["bottlenecks"] = new JsonArray(),
        ["seeds"] = new JsonArray(), ["causalLinks"] = new JsonArray(),
    };

    public static JsonNode AuditEnrichment(JsonNode? enrichmentNode, JsonObject template, JsonArray? canonIds = null)
    {
        var issues = new List<JsonObject>();
        void Add(string path, string code, string message) => issues.Add(Issue(path, code, message));
        if (enrichmentNode is not JsonObject enrichment)
            return new JsonArray(Issue("/", "not_object", "Enrichment phải là object."));
        var allowed = RequiredArrays.Concat(OptionalArrays).Concat(OptionalObjects).ToHashSet(StringComparer.Ordinal);
        foreach (var pair in enrichment)
            if (!allowed.Contains(pair.Key))
                Add("/" + pair.Key, "unknown_field", "Field lạ; sẽ giữ nhưng không dùng: " + pair.Key);
        foreach (var key in RequiredArrays)
            if (enrichment[key] is not JsonArray) Add("/" + key, "not_array", key + " phải là mảng.");
        foreach (var key in OptionalArrays)
            if (enrichment.ContainsKey(key) && enrichment[key] is not JsonArray) Add("/" + key, "not_array", key + " phải là mảng.");
        foreach (var key in OptionalObjects)
            if (enrichment.ContainsKey(key) && enrichment[key] is not JsonObject) Add("/" + key, "not_object", key + " phải là object.");

        var world = template["world"] as JsonObject ?? new JsonObject();
        var refs = new HashSet<string>(StringComparer.Ordinal);
        var bare = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void AddRef(string prefix, JsonNode? id)
        {
            var reference = prefix + ":" + StrKey(id);
            refs.Add(reference);
        }
        foreach (var place in ObjArray(world, "places")) AddRef("place", place["id"]);
        foreach (var actor in ObjArray(world, "actors")) AddRef("actor", actor["id"]);
        foreach (var faction in ObjArray(world, "factions")) AddRef("faction", faction["id"]);
        foreach (var ev in ObjArray(template, "historySkeleton")) AddRef("history", ev["id"]);
        if (canonIds is not null)
            foreach (var id in canonIds) AddRef("canon", id);
        foreach (var reference in refs)
        {
            var idx = reference.IndexOf(':');
            var bareId = reference[(idx + 1)..];
            if (!bare.TryGetValue(bareId, out var set)) { set = new HashSet<string>(StringComparer.Ordinal); bare[bareId] = set; }
            set.Add(reference);
        }
        bool Resolve(JsonNode? node)
        {
            if (Str(node) is not string r) return false;
            return refs.Contains(r) || (bare.TryGetValue(r, out var set) && set.Count == 1);
        }
        var actorIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var actor in ObjArray(world, "actors")) if (Str(actor["id"]) is string s) actorIds.Add(s);
        foreach (var faction in ObjArray(world, "factions")) if (Str(faction["id"]) is string s) actorIds.Add(s);
        var placeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var place in ObjArray(world, "places")) if (Str(place["id"]) is string s) placeIds.Add(s);
        var caps = template["slots"] as JsonObject ?? new JsonObject();
        int CapOf(string key) => (int)(Num((caps[key] as JsonObject)?["cap"]) ?? 0);

        var grievancesAll = RawArray(enrichment, "grievances");
        var grievances = grievancesAll.OfType<JsonObject>().ToList();
        for (var i = 0; i < grievancesAll.Count; i++)
        {
            var at = $"/grievances/{i}";
            if (grievancesAll[i] is not JsonObject row) { Add(at, "not_object", "Grievance phải là object."); continue; }
            foreach (var field in new[] { "byId", "againstId" })
                if (Str(row[field]) is not string s || !actorIds.Contains(s))
                    Add(at + "/" + field, "ref_missing", "Không có actor/faction: " + JsStr(row, field));
            if (!GrievanceMotives.Contains(Str(row["motive"]) ?? "")) Add(at + "/motive", "enum", "motive không hợp lệ.");
            if (!Text(row["issue"])) Add(at + "/issue", "required", "issue rỗng.");
            if (!Text(row["demand"])) Add(at + "/demand", "required", "demand rỗng.");
            if (Int(row["severity"]) is not long sev || sev < 1 || sev > 5) Add(at + "/severity", "range", "severity 1..5.");
            if (!Resolve(row["causeRef"])) Add(at + "/causeRef", "ref_missing", "causeRef không resolve: " + JsStr(row, "causeRef"));
        }
        if (grievancesAll.Count > CapOf("grievances")) Add("/grievances", "cap", "Quá trần " + CapOf("grievances"));
        var grievanceIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < grievancesAll.Count; i++)
        {
            var row = grievancesAll[i] as JsonObject;
            var idNode = row is not null && row.ContainsKey("grievanceId") && row["grievanceId"] is not null ? row["grievanceId"] : JsonValue.Create("grievance_" + i);
            grievanceIds.Add(StrKey(idNode));
        }
        var authoritiesAll = RawArray(enrichment, "authorities");
        var authorityIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < authoritiesAll.Count; i++)
        {
            var row = authoritiesAll[i] as JsonObject;
            var idNode = row is not null && row.ContainsKey("authorityId") && row["authorityId"] is not null ? row["authorityId"] : JsonValue.Create("authority_" + i);
            authorityIds.Add(StrKey(idNode));
        }
        var enforcersAll = RawArray(enrichment, "enforcers");
        var enforcerIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < enforcersAll.Count; i++)
        {
            var row = enforcersAll[i] as JsonObject;
            var idNode = row is not null && row.ContainsKey("enforcerId") && row["enforcerId"] is not null ? row["enforcerId"] : JsonValue.Create("enforcer_" + i);
            enforcerIds.Add(StrKey(idNode));
        }
        for (var i = 0; i < enforcersAll.Count; i++)
        {
            var at = $"/enforcers/{i}";
            if (enforcersAll[i] is not JsonObject row) { Add(at, "not_object", "Enforcer phải là object."); continue; }
            if (!FiniteNum(row["capacity"]) || Num(row["capacity"]) < 0) Add(at + "/capacity", "range", "capacity ≥ 0.");
            if (!FiniteNum(row["loyalty"]) || Num(row["loyalty"]) < 0 || Num(row["loyalty"]) > 100) Add(at + "/loyalty", "range", "loyalty 0..100.");
        }
        for (var i = 0; i < authoritiesAll.Count; i++)
        {
            var at = $"/authorities/{i}";
            if (authoritiesAll[i] is not JsonObject row) { Add(at, "not_object", "Authority phải là object."); continue; }
            if (!AuthorityScopes.Contains(Str(row["scope"]) ?? "")) Add(at + "/scope", "enum", "scope không hợp lệ.");
            if (!Resolve(row["causeRef"])) Add(at + "/causeRef", "ref_missing", "causeRef không resolve: " + JsStr(row, "causeRef"));
            if (row.ContainsKey("enforcerRef") && !enforcerIds.Contains(StrKey(row["enforcerRef"])))
                Add(at + "/enforcerRef", "ref_missing", "enforcerRef không có trong enforcers.");
        }
        var warCausesAll = RawArray(enrichment, "warCauses");
        for (var i = 0; i < warCausesAll.Count; i++)
        {
            var at = $"/warCauses/{i}";
            if (warCausesAll[i] is not JsonObject row) { Add(at, "not_object", "WarCause phải là object."); continue; }
            var list = row["grievanceRefs"] is JsonArray garr ? garr.ToList() : new List<JsonNode?>();
            if (list.Count == 0) Add(at + "/grievanceRefs", "required", "Cần ≥1 grievance.");
            foreach (var refNode in list)
            {
                if (!grievanceIds.Contains(StrKey(refNode)) && !grievances.Any(g => g.ContainsKey("grievanceId") && StrKey(g["grievanceId"]) == StrKey(refNode)))
                    Add(at + "/grievanceRefs", "ref_missing", "Không có grievance: " + StrKey(refNode));
            }
            foreach (var field in new[] { "aggressorId", "defenderId" })
                if (Str(row[field]) is not string s || !actorIds.Contains(s))
                    Add(at + "/" + field, "ref_missing", "Không có actor/faction: " + JsStr(row, field));
            if (!WarAims.Contains(Str(row["aim"]) ?? "")) Add(at + "/aim", "enum", "aim không hợp lệ.");
            if (!Resolve(row["declaredByRef"]) && !authorityIds.Contains(StrKey(row["declaredByRef"])))
                Add(at + "/declaredByRef", "ref_missing", "declaredByRef cần authority/ref có thật.");
            if (Int(row["sustainDays"]) is not long days || days < 1 || days > 3650) Add(at + "/sustainDays", "range", "sustainDays 1..3650.");
        }
        if (warCausesAll.Count > CapOf("warCauses")) Add("/warCauses", "cap", "Quá trần " + CapOf("warCauses"));
        var normsAll = RawArray(enrichment, "norms");
        for (var i = 0; i < normsAll.Count; i++)
        {
            var at = $"/norms/{i}";
            if (normsAll[i] is not JsonObject row) { Add(at, "not_object", "Norm phải là object."); continue; }
            if (!Text(row["rule"])) Add(at + "/rule", "required", "rule rỗng.");
            if (!Resolve(row["causeRef"])) Add(at + "/causeRef", "ref_missing", "causeRef không resolve.");
            if (row.ContainsKey("scope") && Truthy(row["scope"])
                && !(Str(row["scope"]) is string sc && (placeIds.Contains(sc) || actorIds.Contains(sc))))
                Add(at + "/scope", "ref_missing", "scope không tồn tại.");
        }
        var bottlenecksAll = RawArray(enrichment, "bottlenecks");
        for (var i = 0; i < bottlenecksAll.Count; i++)
        {
            var at = $"/bottlenecks/{i}";
            if (bottlenecksAll[i] is not JsonObject row) { Add(at, "not_object", "Bottleneck phải là object."); continue; }
            if (row.ContainsKey("placeId") && Truthy(row["placeId"]) && !(Str(row["placeId"]) is string pid && placeIds.Contains(pid)))
                Add(at + "/placeId", "ref_missing", "placeId không tồn tại.");
            if (!FiniteNum(row["demand"]) || Num(row["demand"]) < 0) Add(at + "/demand", "range", "demand ≥ 0.");
            if (!FiniteNum(row["supply"]) || Num(row["supply"]) < 0) Add(at + "/supply", "range", "supply ≥ 0.");
        }
        var seedsAll = RawArray(enrichment, "seeds");
        for (var i = 0; i < seedsAll.Count; i++)
        {
            var at = $"/seeds/{i}";
            if (seedsAll[i] is not JsonObject row) { Add(at, "not_object", "Seed phải là object."); continue; }
            if (Int(row["plantedAtDay"]) is not long planted || Int(row["dueAtDay"]) is not long due || planted >= due)
                Add(at + "/dueAtDay", "range", "plantedAtDay < dueAtDay.");
            if (!Text(row["payoffRef"])) Add(at + "/payoffRef", "required", "payoffRef rỗng.");
        }
        var linksAll = RawArray(enrichment, "causalLinks");
        for (var i = 0; i < linksAll.Count; i++)
        {
            var at = $"/causalLinks/{i}";
            if (linksAll[i] is not JsonObject row) { Add(at, "not_object", "CausalLink phải là object."); continue; }
            if (!Text(row["from"]) || !Text(row["to"])) Add(at, "/from", "from/to rỗng.");
        }
        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        var itemsAll = RawArray(enrichment, "items");
        for (var i = 0; i < itemsAll.Count; i++)
        {
            var at = "/items/" + i;
            if (itemsAll[i] is not JsonObject row) { Add(at, "not_object", "Item phải là object."); continue; }
            if (!Text(row["id"])) Add(at + "/id", "required", "id rỗng.");
            else if (itemIds.Contains(Str(row["id"])!)) Add(at + "/id", "duplicate_id", "Item id trùng: " + Str(row["id"]));
            else itemIds.Add(Str(row["id"])!);
            if (!Text(row["name"])) Add(at + "/name", "required", "name rỗng.");
            if (row.ContainsKey("aspects"))
            {
                if (row["aspects"] is not JsonObject aspects) Add(at + "/aspects", "not_object", "aspects phải là object.");
                else
                    foreach (var pair in aspects)
                    {
                        if (!AspectKey.IsMatch(pair.Key)) Add(at + "/aspects/" + pair.Key, "invalid_key", "Aspect key không hợp lệ.");
                        if (Int(pair.Value) is not long count || count < 1 || count > 100) Add(at + "/aspects/" + pair.Key, "range", "Aspect count 1..100.");
                    }
            }
        }
        var recipesAll = RawArray(enrichment, "recipes");
        for (var i = 0; i < recipesAll.Count; i++)
        {
            var at = "/recipes/" + i;
            if (recipesAll[i] is not JsonObject row) { Add(at, "not_object", "Recipe phải là object."); continue; }
            if (!Text(row["id"])) Add(at + "/id", "required", "id rỗng.");
            if (!Text(row["output"])) Add(at + "/output", "required", "output rỗng.");
            if (row["inputs"] is not JsonArray inputs || inputs.Count == 0) Add(at + "/inputs", "required", "Cần ≥1 nguyên liệu.");
            else
                for (var n = 0; n < inputs.Count; n++)
                {
                    var entry = inputs[n] as JsonObject;
                    if (entry is null || !Text(entry["name"]) || Int(entry["count"]) is not long c || c < 1)
                        Add(at + "/inputs/" + n, "range", "Cần name và count nguyên ≥1.");
                }
            if (Int(row["minutes"]) is not long mins || mins < 1 || mins > 10080) Add(at + "/minutes", "range", "minutes 1..10080.");
        }
        var needsAll = RawArray(enrichment, "needs");
        for (var i = 0; i < needsAll.Count; i++)
        {
            var at = "/needs/" + i;
            if (needsAll[i] is not JsonObject row) { Add(at, "not_object", "Need phải là object."); continue; }
            if (!Text(row["id"]) || !Text(row["label"])) Add(at + "/id", "required", "id/label rỗng.");
            var max = Num(row["max"]);
            if (!FiniteNum(row["max"]) || max <= 0) Add(at + "/max", "range", "max > 0.");
            var value = Num(row["value"]);
            var maxForCompare = max ?? double.PositiveInfinity;
            if (!FiniteNum(row["value"]) || value < 0 || value > maxForCompare) Add(at + "/value", "range", "0 ≤ value ≤ max.");
            if (row.ContainsKey("decayPerDay") && (!FiniteNum(row["decayPerDay"]) || Num(row["decayPerDay"]) < 0))
                Add(at + "/decayPerDay", "range", "decayPerDay ≥ 0.");
        }
        if (enrichment.ContainsKey("environment") && enrichment["environment"] is JsonObject env)
        {
            if (!Text(env["biome"])) Add("/environment/biome", "required", "biome rỗng.");
            if (!Text(env["summary"])) Add("/environment/summary", "required", "summary rỗng.");
        }
        if (enrichment.ContainsKey("config") && enrichment["config"] is JsonObject cfg)
            foreach (var key in new[] { "daysPerYear", "travelMinutesPerPlace" })
                if (cfg.ContainsKey(key) && (Int(cfg[key]) is not long val || val < 1 || val > 100000))
                    Add("/config/" + key, "range", key + " phải là số nguyên dương.");
        var errors = issues.Count(issue => Str(issue["code"]) != "unknown_field");
        return new JsonObject
        {
            ["ok"] = errors == 0,
            ["issues"] = new JsonArray(issues.Select(i => (JsonNode?)i).ToArray()),
            ["errors"] = errors,
            ["warnings"] = issues.Count - errors,
        };
    }
}
