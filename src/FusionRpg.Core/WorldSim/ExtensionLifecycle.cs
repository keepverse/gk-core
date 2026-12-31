using System.Text.Json.Nodes;

namespace FusionRpg.Core.WorldSim;

public sealed record NormalizedExtensionFlag(bool Enabled, double SchemaVersion, JsonObject? Config);

/// <summary>
/// Extension flag/dependency subset of snapshot <c>shared/features/ext/lifecycle.ts</c>
/// (W8 T8.3-3b-2b-1, U3): normalize flags, deep-enabled config gate, dependency closure
/// and readiness. Golden vectors from Node 25.
/// </summary>
public static class ExtensionLifecycle
{
    public static readonly IReadOnlyList<string> P1CoreExtensionIds = new[]
    {
        "F1", "F2", "A1", "W1", "W2", "S1", "S2", "A2", "C1", "N1", "N2",
    };

    public static readonly IReadOnlyList<string> DeepExtensionIds = new[]
    {
        "S1", "S2", "A2", "C1", "N1", "N2", "GRID",
    };

    public static readonly IReadOnlyList<string> Sim2ExtensionIds = new[]
    {
        "SIM2", "MODE", "SANDBOX", "OPEN_WORLD", "FACT", "P1", "N10", "COUPLE", "DEFEAT", "SITUATION",
        "GRID", "SKIP", "WF1", "WF2", "WF3", "WF4", "WF5", "WF6", "WF7",
    };

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> ExtensionDependencies =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["SIM2"] = new[] { "F1" },
            ["MODE"] = new[] { "SIM2" },
            ["SANDBOX"] = new[] { "MODE", "A1" },
            ["OPEN_WORLD"] = new[] { "SANDBOX", "F2" },
            ["FACT"] = new[] { "SIM2", "S1" },
            ["P1"] = new[] { "FACT", "S3" },
            ["N10"] = new[] { "SIM2", "W2" },
            ["COUPLE"] = new[] { "N10", "A3", "S2" },
            ["DEFEAT"] = new[] { "MODE", "P1" },
            ["SITUATION"] = new[] { "DEFEAT" },
            ["GRID"] = new[] { "SANDBOX" },
            ["SKIP"] = new[] { "P1" },
            ["WF1"] = new[] { "F2" },
            ["WF2"] = new[] { "WF1", "S2", "A3", "P1", "S1" },
            ["WF3"] = new[] { "N1" },
            ["WF4"] = new[] { "P1", "FACT", "S3" },
            ["WF5"] = new[] { "GRID" },
            ["WF6"] = new[] { "W3", "A3", "S3", "A1" },
            ["WF7"] = new[] { "W1" },
        };

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        _ => true,
    };

    public static NormalizedExtensionFlag? NormalizeFlag(JsonNode? raw)
    {
        if (raw is JsonValue tv && tv.TryGetValue<bool>(out var b))
            return b ? new NormalizedExtensionFlag(true, 1, null) : null;
        if (raw is null) return null;
        if (raw is not JsonObject source) return null;
        if (source["enabled"] is not JsonValue ev || !ev.TryGetValue<bool>(out var enabled) || !enabled) return null;
        double schemaVersion = 1;
        if (source["schemaVersion"] is JsonValue sv && sv.TryGetValue<double>(out var sd) && double.IsFinite(sd))
            schemaVersion = Math.Max(1, Math.Floor(sd + 0.5));
        JsonObject? config = source["config"] is JsonObject cfg ? (JsonObject)JsonNode.Parse(cfg.ToJsonString())! : null;
        return new NormalizedExtensionFlag(true, schemaVersion, config);
    }

    /// <summary>Absent flag = off. Accepts full metadata (gameExtensions) or the map alone.</summary>
    public static NormalizedExtensionFlag? ExtensionFlag(JsonObject? source, string id)
    {
        if (source is null) return null;
        var map = source["gameExtensions"] is JsonObject ge ? ge : source;
        return map.TryGetPropertyValue(id, out var raw) ? NormalizeFlag(raw) : null;
    }

    public static bool IsExtensionEnabled(JsonObject? source, string id) =>
        ExtensionFlag(source, id)?.Enabled == true;

    /// <summary>True when the deep subset of an enabled extension is on (default true for legacy flags: deep !== false and coreOnly !== true).</summary>
    public static bool ExtensionDeepEnabled(JsonObject? source, string id)
    {
        var flag = ExtensionFlag(source, id);
        if (flag is null || !flag.Enabled) return false;
        if (!DeepExtensionIds.Contains(id)) return true;
        var config = flag.Config;
        if (config is null) return true;
        if (config["deep"] is JsonValue dv && dv.TryGetValue<bool>(out var deep) && deep == false) return false;
        if (config["coreOnly"] is JsonValue cv && cv.TryGetValue<bool>(out var coreOnly) && coreOnly) return false;
        return true;
    }

    public static IReadOnlyList<string> ExtensionDependencyClosure(string id)
    {
        var output = new List<string>();
        void Visit(string current)
        {
            if (!ExtensionDependencies.TryGetValue(current, out var deps)) return;
            foreach (var dep in deps)
            {
                if (output.Contains(dep)) continue;
                output.Add(dep);
                Visit(dep);
            }
        }
        Visit(id);
        return output;
    }

    public static bool ExtensionRequiresDeep(string id, string dependency) =>
        (id is "COUPLE" or "WF2") && dependency == "S2";

    public static IReadOnlyList<string> MissingExtensionDependencies(JsonObject? source, string id)
    {
        if (!Sim2ExtensionIds.Contains(id)) return Array.Empty<string>();
        return ExtensionDependencyClosure(id)
            .Where(dep => ExtensionRequiresDeep(id, dep)
                ? !ExtensionDeepEnabled(source, dep)
                : !IsExtensionEnabled(source, dep))
            .ToList();
    }

    public static bool IsExtensionReady(JsonObject? source, string id) =>
        IsExtensionEnabled(source, id) && MissingExtensionDependencies(source, id).Count == 0;
}
