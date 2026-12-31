using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Simulation version compatibility from snapshot <c>ext/epoch.service.ts pinSimVersions</c>
/// and <c>ext/sim-compat.service.ts compatibleSimulation</c> (W8 T8.3-3b-2b-1, U3).
/// </summary>
public static class SimCompat
{
    public const double SeedVersion = 2;
    public const string DefaultRulesVersion = "sim2:1";

    static JsonNode? ConfigValue(JsonObject meta, string extension, string key)
    {
        if (meta["gameExtensions"] is not JsonObject extensions) return null;
        if (extensions[extension] is not JsonObject flag) return null;
        if (flag["config"] is not JsonObject config) return null;
        return config.TryGetPropertyValue(key, out var value) ? value : null;
    }

    static bool IsNumberOne(JsonNode? node) =>
        node is JsonValue v && ((v.TryGetValue<double>(out var d) && d == 1)
            || (v.TryGetValue<long>(out var l) && l == 1)
            || (v.TryGetValue<int>(out var i) && i == 1));

    /// <summary>Pin/verify sim rulesSeed/packDigest/seedVersion in place; false on any version mismatch.</summary>
    public static bool PinSimVersions(JsonObject sim, JsonObject meta)
    {
        var configured = ConfigValue(meta, "SIM2", "rulesVersion");
        string? rulesVersion;
        if (configured is null)
        {
            rulesVersion = DefaultRulesVersion;
        }
        else if (configured is JsonValue rv && rv.TryGetValue<string>(out var rs))
        {
            rulesVersion = rs;
        }
        else
        {
            rulesVersion = null; // non-string config version never equals "sim2:1"
        }

        string packDigest;
        if (!meta.TryGetPropertyValue("gameWorldKit", out var kit) || kit is null)
        {
            packDigest = "none";
        }
        else
        {
            packDigest = "sha256:" + Sha256Hex.Of(CanonicalEncoding.Stringify(kit));
        }

        if (rulesVersion != DefaultRulesVersion) return false;
        if (sim.TryGetPropertyValue("rulesVersion", out var simRules))
        {
            if (simRules is not JsonValue srv || !srv.TryGetValue<string>(out var srs) || srs != rulesVersion) return false;
        }
        if (sim.TryGetPropertyValue("seedVersion", out var simSeedVersion))
        {
            if (!(simSeedVersion is JsonValue sv && sv.TryGetValue<double>(out var sd) && sd == SeedVersion))
                return false;
        }
        if (sim.TryGetPropertyValue("packDigest", out var simPack))
        {
            if (simPack is not JsonValue spv || !spv.TryGetValue<string>(out var sps) || (sps != "none" && sps != packDigest))
                return false;
        }
        sim["rulesVersion"] = rulesVersion;
        sim["packDigest"] = packDigest;
        sim["seedVersion"] = SeedVersion;
        return true;
    }

    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;

    public static bool CompatibleSimulation(JsonObject meta)
    {
        var sim = meta["gameSim"] is JsonObject simObj ? simObj : new JsonObject();
        if (sim.TryGetPropertyValue("version", out var version) && !IsNumberOne(version)) return false;
        if (!PinSimVersions(CloneObj(sim), meta)) return false;
        foreach (var key in new[] { "gameEconomy", "gameContracts" })
        {
            if (meta[key] is JsonObject section && section.TryGetPropertyValue("version", out var sectionVersion) && !IsNumberOne(sectionVersion))
                return false;
        }
        if (meta["gameExtensions"] is JsonObject extensions)
        {
            foreach (var pair in extensions)
            {
                if (pair.Value is not JsonObject flag) continue;
                if (flag.TryGetPropertyValue("schemaVersion", out var schemaVersion) && !IsNumberOne(schemaVersion)) return false;
            }
        }
        return true;
    }
}

public sealed class GameRouteException : Exception
{
    public int StatusCode { get; }
    public string Code { get; }

    public GameRouteException(int statusCode, string code, string message) : base(message)
    {
        StatusCode = statusCode;
        Code = code;
    }
}

/// <summary>Sandbox pure parts from snapshot <c>ext/sandbox.service.ts</c> (W8 T8.3-3b-2b-1, U3).</summary>
public static class Sandbox
{
    public const string SandboxGameType = "experience:marinara-engine.sandbox";

    public static string Cadence(JsonObject meta)
    {
        if (meta["gameCadence"] is JsonValue cv && cv.TryGetValue<string>(out var cadence)
            && cadence is "every-action" or "on-trigger" or "hybrid")
            return cadence;
        return ExtensionLifecycle.IsExtensionReady(meta, "SANDBOX") ? "hybrid" : "every-action";
    }

    static bool KnownOverlay(JsonNode? value) =>
        value is JsonValue v && v.TryGetValue<string>(out var id) && ModeModel.BuiltinOverlays.Any(o => o.Id == id);

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        _ => true,
    };

    /// <summary>MODE-owned overlays from metadata; captive merges an active situation profile's decisions/routes.</summary>
    public static IReadOnlyList<ModeOverlay> OverlaysFromMeta(JsonObject meta)
    {
        if (!ExtensionLifecycle.IsExtensionReady(meta, "MODE")) return Array.Empty<ModeOverlay>();
        var ids = meta["gameOverlays"] is JsonArray array ? array.ToList() : new List<JsonNode?>();
        SituationProfile? situation = null;
        if (meta["gameSituation"] is JsonObject current
            && current["kind"] is JsonValue kv && kv.TryGetValue<string>(out var kind) && kind.Length > 0
            && ExtensionLifecycle.IsExtensionReady(meta, "SITUATION"))
            situation = Situation.FindProfile(kind);
        var output = new List<ModeOverlay>();
        foreach (var builtin in ModeModel.BuiltinOverlays)
        {
            var present = ids.Any(value => value is JsonValue v && v.TryGetValue<string>(out var id) && id == builtin.Id);
            if (!present) continue;
            var copy = new ModeOverlay
            {
                Id = builtin.Id,
                Allows = builtin.Allows.ToList(),
                Forbids = builtin.Forbids.ToList(),
                Exits = builtin.Exits.ToList(),
                Conflicts = builtin.Conflicts?.ToList(),
                Profile = builtin.Profile,
            };
            if (copy.Id == "captive" && situation is not null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var allows = new List<string>();
                foreach (var verb in situation.Decisions.Concat(situation.Routes.Select(r => r.Verb)))
                    if (seen.Add(verb)) allows.Add(verb);
                copy.Allows = allows;
            }
            output.Add(copy);
        }
        return output;
    }

    public static ModeViewData ModeViewForMeta(JsonObject meta, string? placeId = null)
    {
        var baseState = meta["gameActiveState"] is JsonValue bv && bv.TryGetValue<string>(out var bs) && bs.Length > 0
            ? bs
            : "exploration";
        var overlays = OverlaysFromMeta(meta);
        return ModeModel.ModeViewFor(baseState, overlays, string.IsNullOrEmpty(placeId) ? "here" : placeId!, Cadence(meta));
    }

    public static bool CanTravel(JsonObject meta, bool existingTrip = false)
    {
        if ((!existingTrip && Truthy(meta["gameTransitStop"])) || Truthy(meta["gameSituation"])
            || Truthy(meta["gameDefeat"]) || Truthy(meta["gameDead"]))
            return false;
        var mode = ModeViewForMeta(meta, FusionRpg.Core.Actions.Places.HerePlaceId(meta));
        return (mode.Base == "exploration" && mode.Allowed.Contains("move"))
            || (mode.Base == "travel_rest" && mode.Allowed.Contains("travel"));
    }

    public static JsonObject OverlayPatch(JsonObject meta, string id, string action)
    {
        JsonNode? previousNode = meta["gameOverlays"];
        if (previousNode is not null && previousNode is not JsonArray)
            throw new GameRouteException(409, "unsupported_version", "Unsupported overlay state");
        var previous = previousNode is JsonArray arr ? arr.ToList() : new List<JsonNode?>();
        if (previous.Any(value => !KnownOverlay(value)))
            throw new GameRouteException(409, "unsupported_version", "Unsupported overlay state");
        var overlay = ModeModel.BuiltinOverlays.FirstOrDefault(entry => entry.Id == id);
        if (overlay is null || ModeModel.OverlayIssues(ModeModel.BuiltinOverlays).Count > 0)
            throw new GameRouteException(400, "bad_proposal", "Invalid overlay definition");
        var active = new HashSet<string>(previous.Select(v => v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : ""), StringComparer.Ordinal);
        if (action == "enter")
        {
            if (overlay.Conflicts is not null && overlay.Conflicts.Any(other => active.Contains(other)))
                throw new GameRouteException(409, "conflict", "Overlay conflict");
            active.Add(id);
        }
        else
        {
            active.Remove(id);
        }
        var order = new JsonArray();
        foreach (var entry in ModeModel.BuiltinOverlays)
            if (active.Contains(entry.Id)) order.Add(entry.Id);
        return new JsonObject { ["gameOverlays"] = order };
    }
}
