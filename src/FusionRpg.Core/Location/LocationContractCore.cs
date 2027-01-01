using System.Text.Json.Nodes;

namespace FusionRpg.Core.Location;

/// <summary>
/// W13 T13.2 canonical location-map contracts and command validation ported
/// from location-map/src/{contracts,commands}.ts. Pure JSON validation; no
/// Phaser/DOM/HTTP/fs/asset/pack imports. Viewer consumes read-only views;
/// canonical commands are validated here (not in gk-web).
/// </summary>
public static class LocationContractCore
{
    public static readonly string[] Kinds = { "town", "dungeon", "interior" };
    public static readonly string[] Capabilities = { "walk-spot", "walk-cell", "leave" };
    public static readonly string[] Facings = { "n", "e", "s", "w" };
    public static readonly string[] LayerRoles = { "ground", "decor", "overlay" };

    static JsonNode? Clone(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static JsonObject? Obj(JsonNode? n) => n as JsonObject;
    static string? Str(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<string>(out var s)) return s;
        try { return System.Text.Json.JsonSerializer.Deserialize<string>(n.ToJsonString()); } catch { return null; }
    }
    static bool IsNonEmpty(JsonNode? n) => Str(n) is { } s && s.Trim().Length > 0;
    static bool IsInt(JsonNode? n)
    {
        if (n is not JsonValue v) return false;
        if (v.TryGetValue<int>(out _) || v.TryGetValue<long>(out _)) return true;
        return v.TryGetValue<double>(out var d) && double.IsFinite(d) && Math.Floor(d) == d;
    }
    static int IntOf(JsonNode? n) => n is JsonValue v
        ? (v.TryGetValue<int>(out var i) ? i : (v.TryGetValue<long>(out var l) ? (int)l : (v.TryGetValue<double>(out var d) ? (int)d : 0)))
        : 0;
    static JsonArray Arr(JsonNode? n) => n as JsonArray ?? new JsonArray();
    static bool IsRecord(JsonNode? n) => n is JsonObject;
    static bool IsCell(JsonNode? n) => n is JsonObject o && IsInt(o["x"]) && IsInt(o["y"]);
    static bool InGrid(JsonObject cell, int width, int height)
    {
        var x = IntOf(cell["x"]); var y = IntOf(cell["y"]);
        return x >= 0 && y >= 0 && x < width && y < height;
    }
    static JsonObject Fail(string code, string message) => new() { ["ok"] = false, ["code"] = code, ["message"] = message };
    static JsonObject Ok(JsonNode value) => new() { ["ok"] = true, ["value"] = Clone(value) };

    public static JsonObject ValidateLocationView(JsonNode? value)
    {
        if (value is not JsonObject view) return Fail("invalid_view", "view must be an object");
        if (view["ref"] is not JsonObject refObj || Str(refObj["kind"]) is not { } refKind || !Kinds.Contains(refKind) || !IsNonEmpty(refObj["id"]))
            return Fail("invalid_view", "invalid ref");
        if (Str(view["kind"]) != refKind) return Fail("invalid_view", "kind/ref mismatch");
        if (!IsNonEmpty(view["revision"])) return Fail("invalid_view", "missing revision");
        if (view.ContainsKey("name") && Str(view["name"]) is null) return Fail("invalid_view", "invalid name");
        if (view.ContainsKey("hour") && (!IsInt(view["hour"]) || IntOf(view["hour"]) < 0 || IntOf(view["hour"]) > 23))
            return Fail("invalid_view", "invalid hour");
        if (view["grid"] is not JsonObject grid) return Fail("invalid_view", "missing grid");
        if (!IsInt(grid["width"]) || !IsInt(grid["height"])) return Fail("invalid_view", "invalid grid size");
        var width = IntOf(grid["width"]); var height = IntOf(grid["height"]);
        if (width <= 0 || height <= 0 || width > 512 || height > 512) return Fail("invalid_view", "invalid grid size");
        var cells = width * height;
        if (grid["walkable"] is not JsonArray walkable || walkable.Count != cells
            || walkable.Any(entry => !(entry is JsonValue bv && bv.TryGetValue<bool>(out _))))
            return Fail("invalid_view", "walkable must be width*height booleans");
        if (view["layers"] is not JsonArray layers || layers.Count == 0) return Fail("invalid_view", "layers must not be empty");
        foreach (var layerNode in layers)
        {
            if (layerNode is not JsonObject layer || !IsNonEmpty(layer["id"]) || Str(layer["role"]) is not { } role || !LayerRoles.Contains(role))
                return Fail("invalid_view", "invalid layer");
            if (layer["tiles"] is not JsonArray tiles || tiles.Count != cells) return Fail("invalid_view", "layer tiles must be width*height");
            foreach (var tile in tiles)
                if (tile is not null && !IsNonEmpty(tile)) return Fail("invalid_view", "invalid semantic tile");
        }
        if (view["spots"] is not JsonArray spots) return Fail("invalid_view", "spots must be an array");
        foreach (var spotNode in spots)
        {
            if (spotNode is not JsonObject spot || !IsNonEmpty(spot["id"]) || Str(spot["kind"]) is not ("building" or "square" or "exit")
                || spot["cell"] is not JsonObject spotCell || !IsCell(spot["cell"]) || !InGrid(spotCell, width, height)
                || !(spot["selectable"] is JsonValue sv && sv.TryGetValue<bool>(out _)))
                return Fail("invalid_view", "invalid spot");
            if (spot.ContainsKey("area"))
            {
                if (spot["area"] is not JsonObject area || !IsInt(area["x"]) || !IsInt(area["y"]) || !IsInt(area["w"]) || !IsInt(area["h"])
                    || IntOf(area["w"]) <= 0 || IntOf(area["h"]) <= 0)
                    return Fail("invalid_view", "invalid spot area");
            }
            if (spot.ContainsKey("label") && Str(spot["label"]) is null) return Fail("invalid_view", "invalid spot label");
        }
        if (view["actors"] is not JsonArray actors) return Fail("invalid_view", "actors must be an array");
        foreach (var actorNode in actors)
        {
            if (actorNode is not JsonObject actor || !IsNonEmpty(actor["id"]) || actor["cell"] is not JsonObject actorCell
                || !IsCell(actor["cell"]) || !InGrid(actorCell, width, height) || !IsNonEmpty(actor["visual"]))
                return Fail("invalid_view", "invalid actor");
            if (actor.ContainsKey("facing") && Str(actor["facing"]) is not { } facing || (actor.ContainsKey("facing") && !Facings.Contains(Str(actor["facing"]) ?? "")))
                return Fail("invalid_view", "invalid facing");
            if (actor.ContainsKey("isParty") && !(actor["isParty"] is JsonValue pv && pv.TryGetValue<bool>(out _)))
                return Fail("invalid_view", "invalid party flag");
        }
        if (view["exits"] is not JsonArray exits) return Fail("invalid_view", "exits must be an array");
        foreach (var exitNode in exits)
        {
            if (exitNode is not JsonObject exit || !IsNonEmpty(exit["id"]) || exit["cell"] is not JsonObject exitCell
                || !IsCell(exit["cell"]) || !InGrid(exitCell, width, height)
                || Str(exit["kind"]) is not ("way-out" or "door" or "host-leave"))
                return Fail("invalid_view", "invalid exit");
            if (exit.ContainsKey("labelKey") && Str(exit["labelKey"]) is null) return Fail("invalid_view", "invalid exit labelKey");
        }
        if (view["capabilities"] is not JsonArray capabilities) return Fail("invalid_view", "capabilities must be an array");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cap in capabilities)
        {
            var text = Str(cap);
            if (text is null || !Capabilities.Contains(text)) return Fail("invalid_view", "unknown capability");
            if (!seen.Add(text)) return Fail("invalid_view", "duplicate capability");
        }
        if (view.ContainsKey("hand") && !(view["hand"] is JsonValue hv && hv.TryGetValue<bool>(out _)))
            return Fail("invalid_view", "invalid hand flag");
        return Ok(view);
    }

    public static JsonObject ValidateLocationRef(JsonNode? value)
    {
        if (value is not JsonObject obj || Str(obj["kind"]) is not { } kind || !Kinds.Contains(kind) || !IsNonEmpty(obj["id"]))
            return Fail("invalid_ref", "ref must be {kind,id}");
        return Ok(new JsonObject { ["kind"] = kind, ["id"] = Clone(obj["id"]) });
    }

    static string? ValidId(JsonNode? node)
    {
        var s = Str(node);
        return s is { Length: > 0 and <= 200 } && s.Trim().Length > 0 ? s : null;
    }

    public static JsonObject ValidateCommandEnvelope(JsonNode? command)
    {
        if (command is not JsonObject obj) return Fail("invalid_command", "command must be an object");
        var requestId = ValidId(obj["requestId"]);
        if (requestId is null) return Fail("invalid_command", "requestId required");
        var baseRevision = Str(obj["baseRevision"]);
        if (baseRevision is null || baseRevision.Trim().Length == 0) return Fail("invalid_command", "baseRevision required");
        if (requestId != requestId.Trim()) return Fail("invalid_command", "requestId must be trimmed");
        var type = Str(obj["type"]);
        if (type == "leave")
        {
            if (obj.Select(p => p.Key).Any(k => k is not ("requestId" or "baseRevision" or "type")))
                return Fail("invalid_command", "unknown leave field");
            return Ok(new JsonObject { ["requestId"] = requestId, ["baseRevision"] = baseRevision, ["type"] = "leave" });
        }
        if (type != "walk" || obj["target"] is not JsonObject target) return Fail("invalid_command", "unknown command type");
        if (obj.Select(p => p.Key).Any(k => k is not ("requestId" or "baseRevision" or "type" or "target")))
            return Fail("invalid_command", "unknown walk field");
        var targetKind = Str(target["kind"]);
        if (targetKind == "spot")
        {
            if (target.Select(p => p.Key).Any(k => k is not ("kind" or "spotId"))) return Fail("invalid_command", "unknown spot target field");
            var spotId = ValidId(target["spotId"]);
            if (spotId is null) return Fail("invalid_command", "spotId required");
            return Ok(new JsonObject
            {
                ["requestId"] = requestId, ["baseRevision"] = baseRevision, ["type"] = "walk",
                ["target"] = new JsonObject { ["kind"] = "spot", ["spotId"] = spotId },
            });
        }
        if (targetKind == "cell")
        {
            if (target.Select(p => p.Key).Any(k => k is not ("kind" or "x" or "y"))) return Fail("invalid_command", "unknown cell target field");
            if (!IsCell(target)) return Fail("invalid_command", "cell x/y required");
            return Ok(new JsonObject
            {
                ["requestId"] = requestId, ["baseRevision"] = baseRevision, ["type"] = "walk",
                ["target"] = new JsonObject { ["kind"] = "cell", ["x"] = Clone(target["x"]), ["y"] = Clone(target["y"]) },
            });
        }
        return Fail("invalid_command", "unknown walk target");
    }

    public static JsonObject ValidateCommandForView(JsonObject view, JsonNode? command)
    {
        var envelope = ValidateCommandEnvelope(command);
        if (!(envelope["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var ok) && ok)) return envelope;
        var normalized = (JsonObject)envelope["value"]!;
        var capabilities = view["capabilities"] as JsonArray ?? new JsonArray();
        bool HasCap(string c) => capabilities.Any(n => Str(n) == c);
        if (Str(normalized["type"]) == "leave")
        {
            if (!HasCap("leave")) return Fail("unsupported_command", "leave is not available here");
            return Ok(normalized);
        }
        var target = (JsonObject)normalized["target"]!;
        if (Str(target["kind"]) == "spot")
        {
            if (!HasCap("walk-spot")) return Fail("unsupported_command", "spot walk is not available here");
            var spotId = Str(target["spotId"]);
            var spot = (view["spots"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().FirstOrDefault(s => Str(s["id"]) == spotId);
            if (spot is null) return Fail("unknown_target", "no such spot");
            if (!(spot["selectable"] is JsonValue sv && sv.TryGetValue<bool>(out var selectable) && selectable))
                return Fail("not_selectable", "spot is not selectable");
            return Ok(normalized);
        }
        if (!HasCap("walk-cell")) return Fail("unsupported_command", "cell walk is not available here");
        var grid = view["grid"] as JsonObject ?? new JsonObject();
        var width = IntOf(grid["width"]); var height = IntOf(grid["height"]);
        var x = IntOf(target["x"]); var y = IntOf(target["y"]);
        if (x < 0 || y < 0 || x >= width || y >= height) return Fail("out_of_bounds", "target is outside the grid");
        if (grid["walkable"] is not JsonArray walkable || y * width + x >= walkable.Count
            || !(walkable[y * width + x] is JsonValue wv && wv.TryGetValue<bool>(out var walk) && walk))
            return Fail("not_walkable", "target cell is not walkable");
        return Ok(normalized);
    }

    public static JsonObject CreateCommand(JsonObject view, string requestId, string type, JsonNode? target = null) =>
        type == "leave"
            ? new JsonObject { ["requestId"] = requestId, ["baseRevision"] = Clone(view["revision"]), ["type"] = "leave" }
            : new JsonObject
            {
                ["requestId"] = requestId, ["baseRevision"] = Clone(view["revision"]), ["type"] = "walk",
                ["target"] = target is null ? null : Clone(target),
            };

    public static JsonObject RefusalOutcome(string requestId, string code, string messageKey = "location.refused") => new()
    {
        ["receipt"] = new JsonObject
        {
            ["requestId"] = requestId, ["accepted"] = false, ["replayed"] = false,
            ["code"] = code, ["messageKey"] = messageKey,
        },
        ["view"] = null,
    };

    public static JsonObject CloneView(JsonObject view) => (JsonObject)Clone(view)!;
}
