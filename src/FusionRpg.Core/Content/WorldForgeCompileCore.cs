using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2e deterministic WFE T3 compile from srcs/rpg/wfe/compile.mjs:
/// enrichment package -> game data (brief/opening/lorebooks/runtime) with exact
/// visibility filtering and canonical digest. No model/IO.
/// </summary>
public static class WorldForgeCompileCore
{
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string Str0(JsonNode? node) => Str(node) ?? "";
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
    static string JsVal(JsonNode? node)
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
        return node.ToJsonString();
    }
    static string FieldVal(JsonObject row, string field) =>
        row.ContainsKey(field) ? JsVal(row[field]) : "undefined";
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static JsonArray CloneArr(JsonArray a) => (JsonArray)JsonNode.Parse(a.ToJsonString())!;

    static string Clip(JsonNode? value, int max)
    {
        var text = value is null ? "" : value is JsonValue v && v.TryGetValue<string>(out var s) ? s : value.ToJsonString();
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length <= max ? text : text[..max];
    }

    static JsonObject Book(string name, IEnumerable<JsonObject> entries)
    {
        var list = new JsonArray();
        var uid = 0;
        foreach (var entry in entries)
        {
            if (!Truthy(entry.ContainsKey("content") ? entry["content"] : null)) continue;
            var keyNode = entry.ContainsKey("key") && entry["key"] is not null ? Clone(entry["key"]) : new JsonArray();
            list.Add(new JsonObject
            {
                ["uid"] = uid++,
                ["key"] = keyNode,
                ["comment"] = Clip(entry.ContainsKey("comment") ? entry["comment"] : null, 120),
                ["content"] = Clip(entry["content"], 1200),
            });
        }
        return new JsonObject { ["name"] = name, ["entries"] = list };
    }

    static bool Visible(JsonObject row)
    {
        string? mode = null;
        if (row["visibility"] is JsonObject visObj) mode = Str(visObj["mode"]);
        else if (row["visibility"] is JsonValue vv && vv.TryGetValue<string>(out var vs)) mode = vs;
        var effective = mode ?? (Truthy(row["secret"]) ? "secret" : "public");
        if (effective != "public") return false;
        if (row["known"] is JsonArray known) return known.OfType<JsonValue>().Any(v => v.TryGetValue<string>(out var s) && s == "*");
        return true;
    }

    static List<JsonObject> Arr(JsonObject? obj, string key) =>
        obj is not null && obj[key] is JsonArray arr ? arr.OfType<JsonObject>().ToList() : new List<JsonObject>();
    static JsonArray CloneArrayOf(JsonObject? obj, string key, Func<JsonObject, JsonNode?> map)
    {
        var outArr = new JsonArray();
        foreach (var row in Arr(obj, key)) outArr.Add(map(row));
        return outArr;
    }

    public static JsonObject CompilePackage(JsonObject pkg)
    {
        var template = pkg["template"] as JsonObject ?? new JsonObject();
        var enrichment = pkg["enrichment"] as JsonObject ?? new JsonObject();
        var brief = template["brief"] as JsonObject ?? new JsonObject();
        var world = template["world"] as JsonObject ?? new JsonObject();
        var history = Arr(template, "historySkeleton");
        var grievances = Arr(enrichment, "grievances");
        var warCauses = Arr(enrichment, "warCauses");
        var authorities = Arr(enrichment, "authorities");
        var enforcers = Arr(enrichment, "enforcers");
        var norms = Arr(enrichment, "norms");
        var bottlenecks = Arr(enrichment, "bottlenecks");
        var seeds = Arr(enrichment, "seeds");
        var causalLinks = Arr(enrichment, "causalLinks");
        var items = Arr(enrichment, "items");
        var recipes = Arr(enrichment, "recipes");
        var worldNeeds = Arr(enrichment, "needs");
        var environment = enrichment.ContainsKey("environment") && enrichment["environment"] is not null ? Clone(enrichment["environment"]) : null;
        var config = enrichment.ContainsKey("config") && enrichment["config"] is not null ? Clone(enrichment["config"]) : null;
        var places = Arr(world, "places");
        var actors = Arr(world, "actors");
        var factions = Arr(world, "factions");

        var canon = Str(template["sourceMode"]) == "canon";
        var briefWorld = Str0(brief["world"]); var worldOverview = Str0(world["overview"]);
        string overview;
        if (canon) overview = Truthy(briefWorld.Length > 0 ? JsonValue.Create(briefWorld) : null) ? briefWorld
            : Truthy(worldOverview.Length > 0 ? JsonValue.Create(worldOverview) : null) ? worldOverview : "";
        else
        {
            var distinct = new List<string>();
            foreach (var item in new[] { briefWorld, worldOverview })
                if (Truthy(JsonValue.Create(item)) && !distinct.Contains(item)) distinct.Add(item);
            var joined = string.Join("\n\n", distinct);
            overview = joined.Length > 0 ? joined : worldOverview;
        }
        var publicGrievance = grievances.FirstOrDefault(Visible);
        var publicHistory = history.FirstOrDefault(Visible);
        string tension;
        if (canon)
            tension = Truthy(publicGrievance?.ContainsKey("issue") == true ? publicGrievance!["issue"] : null) ? Str0(publicGrievance!["issue"])
                : Truthy(publicHistory?.ContainsKey("outcome") == true ? publicHistory!["outcome"] : null) ? Str0(publicHistory!["outcome"])
                : overview.Length > 0 ? overview[..Math.Min(160, overview.Length)]
                : "Một điều chưa rõ đang chờ bạn ở nơi này.";
        else
            tension = Truthy(brief["tension"]) ? Str0(brief["tension"])
                : Truthy(publicGrievance?.ContainsKey("issue") == true ? publicGrievance!["issue"] : null) ? Str0(publicGrievance!["issue"])
                : Truthy(publicHistory?.ContainsKey("outcome") == true ? publicHistory!["outcome"] : null) ? Str0(publicHistory!["outcome"])
                : "Một điều chưa rõ đang chờ bạn ở nơi này.";
        var player = Truthy(brief["player"]) ? Str0(brief["player"]) : "nhân vật chính";
        var canonOpeningParts = new List<string>
        {
            "Bạn là " + player + ".",
        };
        if (overview.Length > 0) canonOpeningParts.Add(overview.Length > 350 ? overview[..350] : overview);
        canonOpeningParts.Add(tension);
        canonOpeningParts.Add("Đoạn trên là bối cảnh thế giới; những nhân vật được nhắc ở đó là NPC riêng, không phải bạn trừ khi trùng đúng tên bạn.");
        canonOpeningParts.Add("Bạn đứng ở nơi câu chuyện bắt đầu. Xung quanh, những việc đã xảy ra để lại dấu vết; một số người còn nhớ, một số đã quên.");
        var canonOpening = string.Join("\n\n", canonOpeningParts.Where(p => p.Length > 0));
        var opening = canon ? canonOpening : (Truthy(brief["opening"]) ? Str0(brief["opening"]) : canonOpening);

        var worldBookEntries = new List<JsonObject>
        {
            new() { ["comment"] = "Bối cảnh", ["content"] = overview },
            new() { ["comment"] = "Nơi chốn", ["content"] = string.Join(" · ", places.Select(place =>
                Str0(place["name"]) + (Truthy(place["kind"]) ? " (" + Str0(place["kind"]) + ")" : ""))) },
            new() { ["comment"] = "Thế lực", ["content"] = string.Join(" · ", factions.Select(faction =>
                Str0(faction["name"]) + (Truthy(faction["kind"]) ? " (" + Str0(faction["kind"]) + ")" : ""))) },
        };
        var historyEntries = history.Where(Visible).Select(ev =>
        {
            var subjectNode = ev.ContainsKey("subjectId") && ev["subjectId"] is not null ? ev["subjectId"] : null;
            var parts = new List<string>();
            if (Truthy(ev.ContainsKey("atChapter") ? ev["atChapter"] : null)) parts.Add("Chương " + FieldVal(ev, "atChapter"));
            if (Truthy(ev.ContainsKey("key") ? ev["key"] : null)) parts.Add(Str0(ev["key"]));
            if (Truthy(ev.ContainsKey("outcome") ? ev["outcome"] : null)) parts.Add(Str0(ev["outcome"]));
            if (Truthy(ev.ContainsKey("storyTime") ? ev["storyTime"] : null)) parts.Add("(" + Str0(ev["storyTime"]) + ")");
            return new JsonObject
            {
                ["comment"] = Clone(ev.ContainsKey("id") ? ev["id"] : null),
                ["key"] = subjectNode is null ? new JsonArray() : new JsonArray(new JsonNode?[] { Str0(subjectNode) }),
                ["content"] = string.Join(" · ", parts),
            };
        }).ToList();
        var factionEntries = new List<JsonObject>();
        foreach (var row in grievances.Where(Visible))
        {
            var keys = new List<JsonNode?>();
            if (Truthy(row["byId"])) keys.Add(Str0(row["byId"]));
            if (Truthy(row["againstId"])) keys.Add(Str0(row["againstId"]));
            factionEntries.Add(new JsonObject
            {
                ["comment"] = Truthy(row.ContainsKey("grievanceId") ? row["grievanceId"] : null) ? Str0(row["grievanceId"]) : "grievance",
                ["key"] = new JsonArray(keys.ToArray()),
                ["content"] = $"{Str0(row["byId"])} bất bình với {Str0(row["againstId"])} ({Str0(row["motive"])}): {Str0(row["issue"])}. Đòi: {Str0(row["demand"])}. Nguồn: {Str0(row["causeRef"])}.",
            });
        }
        foreach (var row in warCauses)
        {
            var keys = new List<JsonNode?>();
            if (Truthy(row["aggressorId"])) keys.Add(Str0(row["aggressorId"]));
            if (Truthy(row["defenderId"])) keys.Add(Str0(row["defenderId"]));
            factionEntries.Add(new JsonObject
            {
                ["comment"] = Truthy(row.ContainsKey("warId") ? row["warId"] : null) ? Str0(row["warId"]) : "war",
                ["key"] = new JsonArray(keys.ToArray()),
                ["content"] = $"{Str0(row["aggressorId"])} → {Str0(row["defenderId"])}, mục tiêu {Str0(row["aim"])}, do {Str0(row["declaredByRef"])} tuyên bố; duy trì {FieldVal(row, "sustainDays")} ngày.",
            });
        }
        var itemEnvEntries = new List<JsonObject>();
        foreach (var row in items)
            itemEnvEntries.Add(new JsonObject
            {
                ["comment"] = Truthy(row.ContainsKey("id") ? row["id"] : null) ? Str0(row["id"]) : "item",
                ["key"] = new JsonArray(new JsonNode?[] { Str0(row["name"]) }),
                ["content"] = $"{Str0(row["name"])}: {Str0(row["description"])}",
            });
        foreach (var row in recipes)
        {
            var inputs = Arr(row, "inputs");
            itemEnvEntries.Add(new JsonObject
            {
                ["comment"] = Truthy(row.ContainsKey("id") ? row["id"] : null) ? Str0(row["id"]) : "recipe",
                ["content"] = $"Công thức {Str0(row["output"])}: {string.Join(", ", inputs.Select(entry => FieldVal(entry, "count") + "× " + Str0(entry["name"])))} trong {FieldVal(row, "minutes")} phút.",
            });
        }
        foreach (var row in worldNeeds)
            itemEnvEntries.Add(new JsonObject
            {
                ["comment"] = "need · " + Str0(row.ContainsKey("id") ? row["id"] : null),
                ["content"] = $"{Str0(row["label"])}: {FieldVal(row, "value")}/{FieldVal(row, "max")}, giảm {(row.ContainsKey("decayPerDay") && row["decayPerDay"] is not null ? FieldVal(row, "decayPerDay") : "0")}/ngày.",
            });
        if (environment is JsonObject envObj)
            itemEnvEntries.Add(new JsonObject
            {
                ["comment"] = "Môi trường",
                ["content"] = $"{Str0(envObj["biome"])}: {Str0(envObj["summary"])}",
            });
        var lawEntries = new List<JsonObject>();
        foreach (var row in norms)
            lawEntries.Add(new JsonObject
            {
                ["comment"] = Truthy(row.ContainsKey("id") ? row["id"] : null) ? Str0(row["id"]) : "norm",
                ["content"] = $"Luật tại {Str0(row["scope"])}: {Str0(row["rule"])} ({Str0(row["causeRef"])}).",
            });
        foreach (var row in bottlenecks)
            lawEntries.Add(new JsonObject
            {
                ["comment"] = Truthy(row.ContainsKey("id") ? row["id"] : null) ? Str0(row["id"]) : "bottleneck",
                ["content"] = $"Thiếu {Str0(row["good"])} ở {Str0(row["placeId"])}: cầu {FieldVal(row, "demand")}, cung {FieldVal(row, "supply")}.",
            });

        var books = new JsonArray
        {
            Book("Thế giới", worldBookEntries), Book("Lịch sử trước ván", historyEntries),
            Book("Phe và ân oán", factionEntries), Book("Vật phẩm & môi trường", itemEnvEntries),
            Book("Luật và thiếu hụt", lawEntries),
        };

        var runtime = new JsonObject
        {
            ["version"] = 1,
            ["packageDigest"] = Clone(pkg.ContainsKey("finalDigest") ? pkg["finalDigest"] : null),
            ["recipeDigest"] = Clone(pkg.ContainsKey("recipeDigest") ? pkg["recipeDigest"] : null),
            ["historyEvents"] = new JsonArray(history.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["grievances"] = new JsonArray(grievances.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["warCauses"] = new JsonArray(warCauses.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["authorities"] = new JsonArray(authorities.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["enforcers"] = new JsonArray(enforcers.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["norms"] = new JsonArray(norms.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["bottlenecks"] = new JsonArray(bottlenecks.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["seeds"] = new JsonArray(seeds.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["causalLinks"] = new JsonArray(causalLinks.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["items"] = new JsonArray(items.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["recipes"] = new JsonArray(recipes.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["places"] = new JsonArray(places.Select(place => (JsonNode?)new JsonObject
            {
                ["id"] = Clone(place["id"]), ["name"] = Clone(place["name"]),
            }).ToArray()),
            ["needs"] = template.ContainsKey("needsSkeleton") && template["needsSkeleton"] is JsonArray ns
                ? (JsonNode?)CloneArr(ns) : new JsonArray(),
            ["worldNeeds"] = new JsonArray(worldNeeds.Select(x => (JsonNode?)CloneObj(x)).ToArray()),
            ["environment"] = Clone(environment),
            ["config"] = Clone(config),
            ["production"] = template.ContainsKey("productionSkeleton") && template["productionSkeleton"] is JsonArray ps
                ? (JsonNode?)CloneArr(ps) : new JsonArray(),
            ["localEnv"] = template.ContainsKey("localEnvSkeleton") && template["localEnvSkeleton"] is not null
                ? Clone(template["localEnvSkeleton"]) : null,
        };

        var result = new JsonObject
        {
            ["name"] = Truthy(brief["name"]) ? Str0(brief["name"]) : Truthy(world["name"]) ? Str0(world["name"]) : "World-Forge",
            ["genre"] = Truthy(brief["genre"]) ? Str0(brief["genre"]) : Truthy(world["genre"]) ? Str0(world["genre"]) : "",
            ["player"] = Truthy(brief["player"]) ? Str0(brief["player"]) : "nhân vật chính",
            ["overview"] = overview,
            ["playerDescription"] = Str(brief["description"]) is string pd && pd.Trim().Length > 0
                ? pd.Trim()
                : "Bạn là " + (Truthy(brief["player"]) ? Str0(brief["player"]) : "nhân vật chính") + ", một vai trong thế giới này.",
            ["tension"] = tension,
            ["opening"] = opening,
        };
        if (canon)
            result["openingGuidance"] = $"Người chơi là {(Truthy(brief["player"]) ? Str0(brief["player"]) : "nhân vật chính")}. Các nhân vật canon là NPC riêng: không viết họ như người chơi, không đổi tên người chơi, và phân biệt rõ tên người chơi với tên nhân vật trong truyện.";
        result["places"] = new JsonArray(places.Select(place => (JsonNode?)Clone(place["name"])).ToArray());
        result["cast"] = new JsonArray(actors.Select(actor => (JsonNode?)new JsonObject
        {
            ["name"] = Clone(actor["name"]),
            ["description"] = Clip(JsonValue.Create(string.Join(" · ",
                new[] { actor["role"], actor["note"] }.Where(Truthy).Select(JsVal))), 300),
        }).ToArray());
        result["factions"] = new JsonArray(factions.Select(faction => (JsonNode?)new JsonObject
        {
            ["id"] = Clone(faction["id"]), ["name"] = Clone(faction["name"]), ["kind"] = Clone(faction["kind"]),
        }).ToArray());
        result["books"] = books;
        result["runtime"] = runtime;
        var digestInput = new JsonObject
        {
            ["finalDigest"] = Clone(pkg.ContainsKey("finalDigest") ? pkg["finalDigest"] : null),
            ["books"] = CloneArr(books), ["runtime"] = CloneObj(runtime),
        };
        result["digest"] = WorldForgeStableCore.HashStable(digestInput);
        return result;
    }
}
