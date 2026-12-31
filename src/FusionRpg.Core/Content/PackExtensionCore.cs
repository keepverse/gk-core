using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Content;

/// <summary>
/// Pure N2 pack-extension metadata helpers from snapshot <c>pack-extensions.service.ts</c>
/// (W8 T8.5-2b): key/unique record merges, deep-flag runtime gate, setup save
/// ownership reconciliation. Full packExtensionPatch needs gameSurvival/action
/// schemas/content models and is deferred; package-manager I/O stays host shell.
/// </summary>
public static class PackExtensionCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        JsonValue v when v.TryGetValue<long>(out var l) => l != 0,
        JsonValue v when v.TryGetValue<int>(out var i) => i != 0,
        _ => true,
    };

    static string IdOf(JsonObject entry, string key) => Str(entry[key]) ?? "";

    public static JsonArray MergeByKey(JsonNode? existing, JsonNode? incoming, string key = "id", bool incomingWins = false)
    {
        var output = new JsonArray();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        void AddExisting(JsonArray? source)
        {
            if (source is null) return;
            foreach (var item in source)
            {
                if (item is not JsonObject record) continue;
                var clone = CloneObj(record);
                var at = output.Count;
                var id = IdOf(clone, key);
                output.Add(clone);
                if (id.Length > 0) index[id] = at;
            }
        }
        AddExisting(existing as JsonArray);
        if (incoming is JsonArray incomingArray)
            foreach (var item in incomingArray)
            {
                if (item is not JsonObject record) continue;
                var clone = CloneObj(record);
                var id = IdOf(clone, key);
                if (id.Length > 0 && index.TryGetValue(id, out var at))
                {
                    if (incomingWins) output[at] = clone;
                    continue;
                }
                if (id.Length > 0) index[id] = output.Count;
                output.Add(clone);
            }
        return output;
    }

    public static JsonArray MergeUnique(JsonNode? existing, JsonNode? incoming)
    {
        var output = new JsonArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (existing is JsonArray existingArray)
            foreach (var item in existingArray)
            {
                if (item is not JsonObject record) continue;
                var clone = CloneObj(record);
                seen.Add(JsJson.Stringify(clone));
                output.Add(clone);
            }
        if (incoming is JsonArray incomingArray)
            foreach (var item in incomingArray)
            {
                if (item is not JsonObject record) continue;
                var clone = CloneObj(record);
                var key = JsJson.Stringify(clone);
                if (!seen.Add(key)) continue;
                output.Add(clone);
            }
        return output;
    }

    public static bool PackExtensionRuntimeActive(JsonObject meta) =>
        ExtensionLifecycle.ExtensionDeepEnabled(meta, "N2");

    public static JsonObject PackSetupSave(JsonObject meta, JsonObject generated)
    {
        if (Str(meta["gameSessionStatus"]) != "setup"
            || (!Truthy(meta["gameMapPack"]) && !Truthy(meta["gameExperienceId"]))
            || !PackExtensionRuntimeActive(meta))
            return CloneObj(generated);
        var saved = CloneObj(generated);
        if (ExtensionLifecycle.IsExtensionEnabled(meta, "S2")
            && generated["gameNpcs"] is JsonArray generatedNpcs && meta["gameNpcs"] is JsonArray metaNpcs)
            saved["gameNpcs"] = MergeByKey(generatedNpcs, metaNpcs);
        if (meta["gameBlueprint"] is not JsonObject seed
            || generated["gameBlueprint"] is not JsonObject generatedBlueprint
            || ReferenceEquals(seed, generatedBlueprint))
            return saved;
        var blueprint = CloneObj(generatedBlueprint);
        if (ExtensionLifecycle.IsExtensionEnabled(meta, "N1"))
        {
            if (seed.ContainsKey("campaignPlan")) blueprint["campaignPlan"] = Clone(seed["campaignPlan"]);
            if (seed.ContainsKey("director")) blueprint["director"] = Clone(seed["director"]);
            if (seed["threads"] is JsonArray seedThreads)
                blueprint["threads"] = MergeByKey(blueprint["threads"], seedThreads);
        }
        if (ExtensionLifecycle.IsExtensionEnabled(meta, "C4") && seed["ecology"] is JsonObject seedEcology)
        {
            var current = blueprint["ecology"] as JsonObject ?? new JsonObject();
            var ecology = CloneObj(current);
            foreach (var pair in seedEcology)
                ecology[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
            if (seedEcology["regions"] is JsonArray seedRegions)
                ecology["regions"] = MergeByKey(current["regions"], seedRegions, "regionId", true);
            foreach (var key in new[] { "families", "species" })
                if (seedEcology[key] is JsonArray seedList)
                    ecology[key] = MergeByKey(current[key], seedList);
            blueprint["ecology"] = ecology;
        }
        if (seed["packExtensions"] is JsonObject seedExtensions)
            blueprint["packExtensions"] = CloneObj(seedExtensions);
        saved["gameBlueprint"] = blueprint;
        return saved;
    }
}
