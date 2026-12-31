using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Actions;

namespace FusionRpg.Core.WorldSim;

public sealed record RouteRefusalResult(int Status, JsonObject Body);

/// <summary>
/// Pure travel routing helpers from snapshot <c>simulation-travel.ts</c> and
/// <c>native-travel.service.ts</c> (W8 T8.4-5b-1): map step validation, travel
/// quote gate over SIM2/OPEN_WORLD/action stamps, simulation-travel usage check,
/// native place/legs projection. Native worldTrip (world graph) stays with W13
/// world owner; DB route/service adapters stay host shell.
/// </summary>
public static class TravelRoutingCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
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
        }
        return true;
    }
    static double? Num(JsonNode? node)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
        }
        return null;
    }
    static bool StrictStrEq(JsonNode? a, string value) => a is JsonValue av && av.TryGetValue<string>(out var s) && s == value;
    static bool StrictNumEq(JsonNode? a, JsonNode? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return Num(a) is double da && Num(b) is double db && da == db;
    }
    static string? JsStringNode(JsonNode? node)
    {
        if (node is null) return null;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return Hashing.JsJson.NumberToString(d);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return "[object Object]";
    }

    static string SlugifyGameMapId(string value)
    {
        var s = Regex.Replace(value.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-");
        return s.Trim('-');
    }

    public static string? GetGameMapId(JsonObject? map, int fallbackIndex = 0)
    {
        if (map is null) return null;
        var explicitId = Str(map["id"])?.Trim();
        if (!string.IsNullOrEmpty(explicitId)) return explicitId;
        var slug = SlugifyGameMapId(Str(map["name"]) ?? "");
        return slug.Length > 0 ? slug : "map-" + (fallbackIndex + 1);
    }

    static RouteRefusalResult GridAdjacent(JsonObject map, JsonNode? position)
    {
        if (position is not JsonObject pos || !pos.ContainsKey("x"))
            return new RouteRefusalResult(400, new JsonObject { ["error"] = "Invalid position for this map.", ["code"] = "bad_position" });
        var cells = map["cells"] as JsonArray ?? new JsonArray();
        JsonObject? target = null;
        foreach (var cell in cells)
            if (cell is JsonObject c && StrictNumEq(c["x"], pos["x"]) && StrictNumEq(c["y"], pos["y"])) { target = c; break; }
        if (target is null)
            return new RouteRefusalResult(400, new JsonObject { ["error"] = "No such cell on this map.", ["code"] = "unknown_cell" });
        var previous = map["partyPosition"];
        if (previous is JsonObject prev && prev.ContainsKey("x"))
        {
            var dx = Math.Abs((Num(pos["x"]) ?? 0) - (Num(prev["x"]) ?? 0));
            var dy = Math.Abs((Num(pos["y"]) ?? 0) - (Num(prev["y"]) ?? 0));
            if (dx + dy != 1)
                return new RouteRefusalResult(400, new JsonObject { ["error"] = "Cells must be adjacent.", ["code"] = "not_adjacent" });
        }
        return null!;
    }

    static RouteRefusalResult NodeAdjacent(JsonObject map, JsonNode? position)
    {
        if (position is not JsonValue pv || !pv.TryGetValue<string>(out var pos))
            return new RouteRefusalResult(400, new JsonObject { ["error"] = "Invalid position for this map.", ["code"] = "bad_position" });
        var nodes = map["nodes"] as JsonArray ?? new JsonArray();
        var exists = nodes.OfType<JsonObject>().Any(n => Str(n["id"]) == pos);
        if (!exists)
            return new RouteRefusalResult(400, new JsonObject { ["error"] = "No such node on this map.", ["code"] = "unknown_node" });
        if (map["partyPosition"] is JsonValue prevv && prevv.TryGetValue<string>(out var prev) && prev != pos)
        {
            var edges = map["edges"] as JsonArray ?? new JsonArray();
            var adjacent = edges.OfType<JsonObject>().Any(e =>
                (Str(e["from"]) == prev && Str(e["to"]) == pos) || (Str(e["to"]) == prev && Str(e["from"]) == pos));
            if (!adjacent)
                return new RouteRefusalResult(400, new JsonObject { ["error"] = "Nodes must be connected by an edge.", ["code"] = "not_adjacent" });
        }
        return null!;
    }

    public static RouteRefusalResult? ValidateMapStep(JsonObject map, JsonNode? position, string? mapId = null)
    {
        if (mapId is not null && GetGameMapId(map) != mapId)
            return new RouteRefusalResult(400, new JsonObject { ["error"] = "The party is not on that map.", ["code"] = "map_mismatch" });
        var type = Str(map["type"]);
        if (type == "grid" && position is JsonObject && ((JsonObject)position).ContainsKey("x"))
            return GridAdjacent(map, position);
        if (type == "node" && position is JsonValue pv && pv.TryGetValue<string>(out _))
            return NodeAdjacent(map, position);
        return new RouteRefusalResult(400, new JsonObject { ["error"] = "Invalid position for this map.", ["code"] = "bad_position" });
    }

    public static JsonObject? CheckTravelQuote(
        JsonObject body, string chatId, JsonObject meta, double minutes, string key)
    {
        if (Truthy(meta["gameTransitStop"]) && ExtensionLifecycle.IsExtensionEnabled(meta, "OPEN_WORLD"))
            return new JsonObject { ["ok"] = false, ["code"] = "conflict", ["message"] = "Finish the current trip first" };
        if (!ExtensionLifecycle.IsExtensionEnabled(meta, "SIM2") && !Truthy(body["quoteId"])) return null;
        if (ExtensionLifecycle.IsExtensionEnabled(meta, "SIM2")
            && (!Sandbox.CanTravel(meta)
                || (Truthy(meta["gameDungeonMap"]) && !key.StartsWith("map.walk:", StringComparison.Ordinal))
                || (Truthy(meta["gameWorldRegions"]) && key.StartsWith("overworld.walk:", StringComparison.Ordinal))))
            return new JsonObject { ["ok"] = false, ["code"] = "conflict", ["message"] = "Travel unavailable" };
        var stamp = new ActionStampBody(
            QuoteId: Str(body["quoteId"]),
            RequestId: Str(body["requestId"]),
            ExpectedHead: Str(body["expectedHead"]),
            ExpectedRevision: Num(body["expectedRevision"]));
        var intent = ActionQuoteCore.ActionIntent(key, body);
        var check = ActionQuoteCore.ValidateActionStamp(chatId, meta, stamp, intent, minutes);
        if (!check.Ok)
        {
            var failure = new JsonObject { ["ok"] = false, ["code"] = check.Code ?? "refused" };
            if (check.Message is not null) failure["message"] = check.Message;
            if (check.CurrentRevision is double cr) failure["currentRevision"] = cr;
            return failure;
        }
        body["expectedRevision"] = check.ExpectedRevision;
        return null;
    }

    public static bool UsesSimulationTravel(JsonObject meta, JsonObject body) =>
        ExtensionLifecycle.IsExtensionEnabled(meta, "SIM2")
        || ExtensionLifecycle.IsExtensionEnabled(meta, "F1")
        || Truthy(body["quoteId"])
        || Truthy(body["requestId"]);

    public static JsonObject NativePlace(JsonObject meta, string? placeId = null)
    {
        var regions = meta["gameWorldRegions"] as JsonObject;
        var current = regions?["current"] as JsonObject;
        var currentWorld = current is not null && current.ContainsKey("worldId") ? Str(current["worldId"]) : null;
        var campaignNode = meta["gameCampaignId"];
        var worldId = currentWorld ?? (Truthy(campaignNode) ? JsStringNode(campaignNode) ?? "native" : "native");
        var currentRegion = current is not null && current.ContainsKey("regionId") ? Str(current["regionId"]) : null;
        var regionId = currentRegion ?? "local";
        var resolvedPlace = !string.IsNullOrEmpty(placeId) ? placeId!
            : Str(current?["placeId"]) is string cp && cp.Length > 0 ? cp
            : Places.HerePlaceId(meta) is string here && here.Length > 0 ? here : "local";
        return new JsonObject
        {
            ["worldId"] = worldId,
            ["regionId"] = regionId,
            ["placeId"] = resolvedPlace,
        };
    }

    static double JsRound(double value) => Math.Floor(value + 0.5);

    public static JsonArray NativeLegs(JsonObject meta, JsonObject route)
    {
        var output = new JsonArray();
        var legs = route["legs"] as JsonArray ?? new JsonArray();
        var path = route["path"] as JsonArray ?? new JsonArray();
        for (var i = 0; i < legs.Count; i++)
        {
            var leg = legs[i] as JsonObject ?? new JsonObject();
            var fromPlace = Str(path.Count > i ? path[i] : null);
            var toPlace = Str(path.Count > i + 1 ? path[i + 1] : null);
            var from = NativePlace(meta, fromPlace);
            var to = NativePlace(meta, toPlace);
            var way = Str(leg["way"]) ?? "";
            var days = Num(leg["days"]) ?? 0;
            output.Add(new JsonObject
            {
                ["from"] = new JsonObject { ["kind"] = "place", ["place"] = from },
                ["to"] = new JsonObject { ["kind"] = "place", ["place"] = to },
                ["edgeId"] = $"{Str(from["placeId"])}->{Str(to["placeId"])}:{way}",
                ["minutes"] = JsRound(days * 1440),
            });
        }
        return output;
    }
}
