using System.Text.Json.Nodes;

namespace FusionRpg.Core.Actions;

/// <summary>
/// Location identity helpers from snapshot <c>shared/features/ext/ids.ts</c> (<c>herePlaceId</c>)
/// and <c>utils/game-survival.ts</c> (<c>fieldSite</c>) — W8 T8.2f-1. One place identity for
/// extension modules; the map grid fallback keeps the classic field site.
/// </summary>
public static class Places
{
    static JsonNode? Pick(JsonObject? obj, params string[] keys)
    {
        if (obj is null) return null;
        foreach (var key in keys)
            if (obj.TryGetPropertyValue(key, out var value) && value is not null) return value;
        return null;
    }

    static string? TrimmedString(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;

    public static string? HerePlaceId(JsonObject? meta)
    {
        if (meta is null) meta = new JsonObject();
        var direct = Pick(meta, "gameWorldPlaceId", "gameWorldHereId", "overworldPlaceId", "gameOverworldPlaceId", "herePlaceId");
        var directText = TrimmedString(direct);
        if (directText is not null) return directText;

        var objectDirect = Pick(meta, "gameWorldHere", "overworldHere", "gameWorldPlace");
        var objectText = TrimmedString(objectDirect);
        if (objectText is not null) return objectText;
        if (objectDirect is JsonObject obj)
        {
            var id = TrimmedString(Pick(obj, "placeId", "id"));
            if (id is not null) return id;
        }

        if (meta["gameWorldWalk"] is JsonObject walk)
        {
            var to = TrimmedString(walk["to"]);
            if (to is not null) return to;
        }
        if (meta["overworldHere"] is JsonObject overworld)
        {
            var placeId = TrimmedString(overworld["placeId"]);
            if (placeId is not null) return placeId;
        }
        if (meta["gameWorld"] is JsonObject world)
        {
            var worldId = TrimmedString(Pick(world, "partyPlaceId", "herePlaceId", "placeId"));
            if (worldId is not null) return worldId;
        }
        return FieldSite(meta);
    }

    static string JsText(JsonObject? obj, string key)
    {
        if (obj is null) return "undefined";
        if (!obj.TryGetPropertyValue(key, out var node)) return "undefined";
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return FusionRpg.Core.Hashing.JsJson.NumberToString(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return "undefined";
    }

    static bool IsTruthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        _ => true,
    };

    public static string? FieldSite(JsonObject? meta)
    {
        if (meta is null) meta = new JsonObject();
        if (meta["gameDungeonMap"] is JsonObject dungeon && IsTruthy(dungeon["at"]))
        {
            var at = dungeon["at"] as JsonObject;
            return $"dungeon/{JsText(dungeon, "id")}/{JsText(at, "x")}/{JsText(at, "y")}";
        }
        if (meta["gameTownSpot"] is JsonObject town && IsTruthy(town["at"]))
        {
            var at = town["at"] as JsonObject;
            return $"town/{JsText(town, "settlementId")}/{JsText(at, "x")}/{JsText(at, "y")}";
        }
        if (meta["gameMap"] is JsonObject map && map.TryGetPropertyValue("partyPosition", out var party) && party is not null)
        {
            if (party is JsonValue pv && pv.TryGetValue<string>(out var text)) return text;
            if (IsTruthy(party))
            {
                var at = party as JsonObject;
                return $"grid/{JsText(at, "x")}/{JsText(at, "y")}";
            }
        }
        return null;
    }
}
