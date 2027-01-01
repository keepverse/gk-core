using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2h pure helpers from Studio srcs/rpg/world-bridge.mjs: extension
/// normalization/default maps/dependency validation/deep gate and sanitized
/// Studio world summary. Full world building/compilation stays separate.
/// </summary>
public static class WorldBridgeHelpersCore
{
    public static readonly string[] GameExtensionIds =
    {
        "F1", "F2", "A1", "A2", "A3", "A4", "W1", "W2", "W3", "S1", "S2", "S3",
        "C1", "C2", "C3", "C4", "N1", "N2", "N3", "SIM2", "MODE", "SANDBOX", "OPEN_WORLD",
        "FACT", "P1", "N10", "COUPLE", "DEFEAT", "SITUATION", "GRID", "SKIP",
        "WF1", "WF2", "WF3", "WF4", "WF5", "WF6", "WF7",
    };

    public static readonly string[] StudioExtensionIds =
    {
        "F1", "F2", "A1", "A2", "A3", "A4", "W1", "W2", "W3", "S1", "S2", "S3",
        "C1", "C2", "C3", "C4", "N1", "N2", "N3", "SIM2", "MODE", "SANDBOX", "OPEN_WORLD",
        "FACT", "P1", "N10", "COUPLE", "DEFEAT", "SITUATION", "GRID", "SKIP",
        "WF1", "WF2", "WF3", "WF4", "WF5", "WF6", "WF7",
    };

    static readonly string[] P1CoreIds = { "F1", "F2", "A1", "W1", "W2", "S1", "S2", "A2", "C1", "N1", "N2" };
    static readonly string[] DeepIds = { "S1", "S2", "A2", "C1", "N1", "N2", "GRID" };
    static readonly string[] Sim2Ids = { "SIM2", "MODE", "SANDBOX", "OPEN_WORLD", "FACT", "P1", "N10", "COUPLE", "DEFEAT", "SITUATION", "GRID", "SKIP", "WF1", "WF2", "WF3", "WF4", "WF5", "WF6", "WF7" };
    static readonly Dictionary<string, string[]> Dependencies = new(StringComparer.Ordinal)
    {
        ["SIM2"] = new[] { "F1" }, ["MODE"] = new[] { "SIM2" }, ["SANDBOX"] = new[] { "MODE", "A1" },
        ["OPEN_WORLD"] = new[] { "SANDBOX", "F2" }, ["FACT"] = new[] { "SIM2", "S1" },
        ["P1"] = new[] { "FACT", "S3" }, ["N10"] = new[] { "SIM2", "W2" },
        ["COUPLE"] = new[] { "N10", "A3", "S2" }, ["DEFEAT"] = new[] { "MODE", "P1" },
        ["SITUATION"] = new[] { "DEFEAT" }, ["GRID"] = new[] { "SANDBOX" }, ["SKIP"] = new[] { "P1" },
        ["WF1"] = new[] { "F2" }, ["WF2"] = new[] { "WF1", "S2", "A3", "P1", "S1" },
        ["WF3"] = new[] { "N1" }, ["WF4"] = new[] { "P1", "FACT", "S3" }, ["WF5"] = new[] { "GRID" },
        ["WF6"] = new[] { "W3", "A3", "S3", "A1" }, ["WF7"] = new[] { "W1" },
    };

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
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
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
    static string StringOrEmpty(JsonNode? node) => node is null ? "" : JsString(node);
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static JsonObject? NormalizeFlag(JsonNode? raw)
    {
        if (raw is JsonValue bv && bv.TryGetValue<bool>(out var b))
            return b ? new JsonObject { ["enabled"] = true, ["schemaVersion"] = 1 } : null;
        if (raw is not JsonObject source) return null;
        if (source["enabled"] is not JsonValue ev || !ev.TryGetValue<bool>(out var enabled) || !enabled) return null;
        double version = 1;
        if (source["schemaVersion"] is JsonValue sv && sv.TryGetValue<double>(out var sd) && double.IsFinite(sd))
            version = Math.Max(1, Math.Floor(sd + 0.5));
        var result = new JsonObject { ["enabled"] = true, ["schemaVersion"] = version };
        if (source["config"] is JsonObject cfg) result["config"] = Clone(cfg);
        return result;
    }

    public static JsonObject NormalizeStudioExtensions(JsonNode? raw)
    {
        if (raw is not JsonObject map) return new JsonObject();
        var output = new JsonObject();
        foreach (var id in GameExtensionIds)
            if (map.ContainsKey(id) && NormalizeFlag(map[id]) is { } flag)
                output[id] = flag;
        return output;
    }

    public static JsonArray StudioExtensionDependencyIssues(JsonNode? raw)
    {
        var extensions = NormalizeStudioExtensions(raw);
        var missing = new JsonArray();
        foreach (var id in GameExtensionIds)
        {
            if (!(ExtensionLifecycle.IsExtensionEnabled(extensions, id))) continue;
            var needs = ExtensionLifecycle.MissingExtensionDependencies(extensions, id);
            if (needs.Count > 0)
                missing.Add(new JsonObject { ["id"] = id, ["missing"] = new JsonArray(needs.Select(n => (JsonNode?)n).ToArray()) });
        }
        return missing;
    }

    public static JsonObject BuildStudioCoreExtensions(bool deep = false)
    {
        var output = new JsonObject();
        foreach (var id in P1CoreIds)
        {
            var flag = new JsonObject { ["enabled"] = true, ["schemaVersion"] = 1 };
            if (DeepIds.Contains(id) && !deep) flag["config"] = new JsonObject { ["deep"] = false };
            output[id] = flag;
        }
        return output;
    }

    public static JsonObject BuildStudioDefaultExtensions()
    {
        var output = new JsonObject();
        foreach (var id in GameExtensionIds)
        {
            var config = new JsonObject();
            if (DeepIds.Contains(id)) config["deep"] = true;
            if (id == "SIM2") config["drama"] = true;
            if (id == "SKIP") config["mergeRules"] = new JsonObject
            {
                ["wait"] = true, ["rest"] = true, ["meditate"] = true, ["seclusion"] = true, ["hibernate"] = true,
            };
            var flag = new JsonObject { ["enabled"] = true, ["schemaVersion"] = 1 };
            if (config.Count > 0) flag["config"] = config;
            output[id] = flag;
        }
        return output;
    }

    public static bool StudioExtensionDeepEnabled(JsonNode? source, string id)
    {
        if (source is not JsonObject obj) return false;
        return ExtensionLifecycle.ExtensionDeepEnabled(obj, id);
    }

    public static JsonObject SummarizeStudioWorld(JsonNode? output, bool enabled = true)
    {
        var data = output as JsonObject ?? new JsonObject();
        var diagnostics = data["diagnostics"] is JsonArray darr ? darr.OfType<JsonObject>().ToList() : new List<JsonObject>();
        var badKit = diagnostics.FirstOrDefault(d => Str(d["code"]) == "bad_kit");
        if (badKit is null && enabled && !(Truthy(data.ContainsKey("worldKit") ? data["worldKit"] : null) && Truthy(data.ContainsKey("world") ? data["world"] : null)))
            badKit = new JsonObject { ["code"] = "bad_kit", ["path"] = "world", ["detail"] = "Chưa dựng được thế giới Overworld." };
        var badStory = diagnostics.FirstOrDefault(d => Str(d["code"]) == "bad_story");
        var errors = new JsonArray();
        string DetailFallback(JsonObject diag, string fallback)
        {
            var detail = Str(diag["detail"]);
            return string.IsNullOrEmpty(detail) ? fallback : detail;
        }
        if (badKit is not null) errors.Add(new JsonObject { ["code"] = "world_invalid", ["detail"] = DetailFallback(badKit, "Thế giới không hợp lệ.") });
        if (badStory is not null) errors.Add(new JsonObject { ["code"] = "story_invalid", ["detail"] = DetailFallback(badStory, "Truyện không khớp thế giới.") });
        var extensions = data["extensions"] as JsonObject ?? new JsonObject();
        var flags = new JsonArray();
        foreach (var id in StudioExtensionIds)
        {
            var ext = extensions[id] as JsonObject;
            var isEnabled = ext is not null && ext["enabled"] is JsonValue ev && ev.TryGetValue<bool>(out var eb) && eb;
            flags.Add(new JsonObject { ["id"] = id, ["enabled"] = isEnabled });
        }
        var nameMap = data["nameMap"] as JsonObject;
        var namePlaces = nameMap?["places"] as JsonObject ?? new JsonObject();
        var places = new List<(string Name, string Id)>();
        foreach (var pair in namePlaces.OrderBy(p => p.Key, StringComparer.Ordinal))
            places.Add((pair.Key, StringOrEmpty(pair.Value)));
        var placeNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, id) in places) placeNames[id] = name;
        var placesArr = new JsonArray();
        foreach (var (name, id) in places) placesArr.Add(new JsonObject { ["name"] = name, ["id"] = id });
        var climateArr = new JsonArray();
        if (data["climate"] is JsonArray climate)
            foreach (var node in climate)
            {
                if (node is not JsonObject entry) continue;
                var placeId = JsString(entry.ContainsKey("placeId") ? entry["placeId"] : null);
                var entryObj = new JsonObject
                {
                    ["placeId"] = placeId,
                    ["placeName"] = placeNames.TryGetValue(placeId, out var pn) ? pn : placeId,
                    ["biome"] = JsString(entry.ContainsKey("biome") ? entry["biome"] : null),
                };
                if (entry.ContainsKey("climateOffsetC")) entryObj["climateOffsetC"] = Clone(entry["climateOffsetC"]);
                climateArr.Add(entryObj);
            }
        JsonNode? storyNode = null;
        if (Truthy(data.ContainsKey("story") ? data["story"] : null))
        {
            var story = (JsonObject)data["story"]!;
            int Len(string key) => story[key] is JsonArray a ? a.Count : 0;
            storyNode = new JsonObject
            {
                ["valid"] = true, ["flags"] = Len("flags"), ["events"] = Len("events"),
                ["endings"] = Len("endings"), ["cutscenes"] = Len("cutscenes"),
            };
        }
        else if (badStory is not null)
            storyNode = new JsonObject { ["valid"] = false, ["issues"] = StringOrEmpty(badStory["detail"]) };
        var diagArr = new JsonArray();
        foreach (var diag in diagnostics)
            diagArr.Add(new JsonObject
            {
                ["code"] = JsString(diag.ContainsKey("code") ? diag["code"] : null),
                ["path"] = StringOrEmpty(diag.ContainsKey("path") ? diag["path"] : null),
                ["detail"] = StringOrEmpty(diag.ContainsKey("detail") ? diag["detail"] : null),
            });
        string? worldKitId = null;
        if (enabled && data["worldKit"] is JsonObject kit && kit.ContainsKey("id") && kit["id"] is not null)
            worldKitId = JsString(kit["id"]);
        return new JsonObject
        {
            ["ok"] = errors.Count == 0,
            ["enabled"] = enabled,
            ["mode"] = enabled ? (errors.Count > 0 ? "invalid" : "overworld") : "classic",
            ["worldKitId"] = worldKitId,
            ["places"] = placesArr,
            ["climate"] = climateArr,
            ["story"] = storyNode,
            ["flags"] = flags,
            ["diagnostics"] = diagArr,
            ["errors"] = errors,
            ["digest"] = Str(data.ContainsKey("digest") ? data["digest"] : null) ?? "",
            ["playerSees"] = enabled
                ? "Mở đầu theo truyện · mục tiêu & đồng hồ truyện trong tab Thế giới của Nhật ký · tin thế giới"
                : "Cảnh mở đầu và lượt kể Classic · không có bản đồ thế giới hay truyện Overworld",
        };
    }

    public static JsonNode? NormalizeStudioPromptBudget(JsonNode? raw)
    {
        if (raw is null) return null;
        var normalized = PromptBudgetCore.NormalizePromptBudget(raw)["budget"] as JsonObject;
        if (normalized is null) return null;
        var result = (JsonObject)JsonNode.Parse(normalized.ToJsonString())!;
        if (!result.ContainsKey("updatedBy") || result["updatedBy"] is null)
            result["updatedBy"] = "profile";
        return result;
    }
}
