using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.MapBridge;

/// <summary>
/// W9 authoritative VCMI world-patch validation core (ADR-0072), ported from the
/// bridge blueprint world-patch-gateway.mjs + world-contract.generated.mjs:
/// closed operation vocabulary/fields, limits and field rules, proposal wrapper
/// validation (requestId/action/source/payload/expectedRevision), and canonical
/// sorted-key SHA-256 intent hash. VCMI still owns application via port.
/// </summary>
public static class WorldPatchCore
{
    public const int MaxBatchOps = 64;
    public const int MaxTileEditTiles = 512;
    static readonly string[] ActiveSources = { "world_sim", "map_outcome", "provision", "hero_defeat" };
    static readonly HashSet<string> AllowedTop = new(StringComparer.Ordinal)
        { "requestId", "proposalId", "action", "source", "expectedRevision", "payload" };
    static readonly HashSet<string> AllowedPayload = new(StringComparer.Ordinal) { "chatId", "mapInstanceId", "ops" };
    static readonly HashSet<string> ResourceKeys = new(StringComparer.Ordinal)
        { "gold", "wood", "mercury", "ore", "sulfur", "crystal", "gems" };
    static readonly string[] TerrainValues = { "dirt", "sand", "grass", "snow", "swamp", "rough", "subterranean", "lava", "water", "rock" };
    static readonly string[] RoadValues = { "none", "dirt", "gravel", "cobblestone" };
    static readonly string[] RiverValues = { "none", "water", "ice", "mud", "lava" };
    static readonly string[] VisibilityValues = { "visible", "hidden" };
    static readonly string[] AppearanceFields = { "terrainView", "terrainRotation", "riverRotation", "roadRotation", "coastal", "favorableWinds" };

    sealed record OpSpec(string[] Fields, string[] Required, string[]? ArmyEntryFields = null,
        string[]? ResourceKeys = null, string[]? VisibilityValues = null, string[]? TerrainValues = null,
        string[]? RoadValues = null, string[]? RiverValues = null);

    static readonly Dictionary<string, OpSpec> Operations = new(StringComparer.Ordinal)
    {
        ["spawn_object"] = new(new[] { "op", "contentRef", "position", "owner", "count", "storyId" }, new[] { "op", "contentRef", "position" }),
        ["remove_object"] = new(new[] { "op", "objectKey" }, new[] { "op", "objectKey" }),
        ["move_object"] = new(new[] { "op", "objectKey", "position" }, new[] { "op", "objectKey", "position" }),
        ["update_object"] = new(new[] { "op", "objectKey", "owner", "army" }, new[] { "op", "objectKey" }, ArmyEntryFields: new[] { "creatureRef", "count" }),
        ["grant_resources"] = new(new[] { "op", "player", "resources" }, new[] { "op", "player", "resources" }, ResourceKeys: ResourceKeys.ToArray()),
        ["grant_units"] = new(new[] { "op", "player", "army" }, new[] { "op", "player", "army" }, ArmyEntryFields: new[] { "creature", "count" }),
        ["set_fog"] = new(new[] { "op", "player", "tiles", "visibility" }, new[] { "op", "player", "tiles", "visibility" }, VisibilityValues: VisibilityValues),
        ["set_hero_army"] = new(new[] { "op", "objectKey", "army" }, new[] { "op", "objectKey", "army" }, ArmyEntryFields: new[] { "creatureRef", "count" }),
        ["set_tile_terrain"] = new(new[] { "op", "tiles", "terrain" }, new[] { "op", "tiles", "terrain" }, TerrainValues: TerrainValues),
        ["set_tile_road"] = new(new[] { "op", "tiles", "road", "direction" }, new[] { "op", "tiles", "road" }, RoadValues: RoadValues),
        ["set_tile_river"] = new(new[] { "op", "tiles", "river", "direction" }, new[] { "op", "tiles", "river" }, RiverValues: RiverValues),
        ["set_tile_flags"] = new(new[] { "op", "tiles", "terrainView", "terrainRotation", "riverRotation", "roadRotation", "coastal", "favorableWinds" }, new[] { "op", "tiles" }),
        ["spawn_hero"] = new(new[] { "op", "player", "heroType", "position", "army" }, new[] { "op", "player" }, ArmyEntryFields: new[] { "creatureRef", "count" }),
        ["respawn_hero"] = new(new[] { "op", "player", "heroType", "position", "army" }, new[] { "op", "player" }, ArmyEntryFields: new[] { "creatureRef", "count" }),
    };

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static bool IsNonEmptyString(JsonNode? node) => Str(node) is string s && s.Trim().Length > 0;

    static JsonObject Refused(string code, string message, JsonObject? details = null)
    {
        var refusal = new JsonObject { ["code"] = code, ["message"] = message };
        if (details is not null) refusal["details"] = details;
        return new JsonObject { ["ok"] = false, ["status"] = "refused", ["refusal"] = refusal, ["receipt"] = null };
    }

    static bool HasKey(JsonObject obj, string key) => obj.ContainsKey(key) && obj[key] is not null;
    static bool IsInt(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<double>(out var d) && double.IsFinite(d) && Math.Floor(d) == d) { value = (long)d; return true; }
        return false;
    }

    static JsonObject ValidateOps(JsonNode? rawOps)
    {
        if (rawOps is not JsonArray ops || ops.Count == 0 || ops.Count > MaxBatchOps)
            return Refused("invalid_request", $"ops must be a non-empty array within {MaxBatchOps} entries");
        for (var index = 0; index < ops.Count; index++)
        {
            if (ops[index] is not JsonObject op || Str(op["op"]) is not string opName)
                return Refused("invalid_field", $"ops[{index}] must be an object with an op name");
            var name = opName;
            if (!Operations.TryGetValue(name, out var spec))
                return Refused("unsupported_operation", $"Unsupported operation \"{name}\"",
                    new JsonObject { ["op"] = name });
            var allowed = new HashSet<string>(spec.Fields, StringComparer.Ordinal);
            foreach (var pair in op)
                if (!allowed.Contains(pair.Key))
                    return Refused("invalid_field", $"Unsupported field \"{pair.Key}\" in operation \"{name}\"",
                        new JsonObject { ["field"] = pair.Key, ["op"] = name });
            // JS required check is `op[field] === undefined`; JSON missing fails, explicit null passes.
            foreach (var field in spec.Required)
                if (!op.ContainsKey(field))
                    return Refused("invalid_field", $"Operation \"{name}\" requires field \"{field}\"",
                        new JsonObject { ["field"] = field, ["op"] = name });
            if (op.ContainsKey("army") && spec.ArmyEntryFields is not null)
            {
                if (op["army"] is not JsonArray army)
                    return Refused("invalid_field", "army must be an array", new JsonObject { ["op"] = name });
                var allowedStack = new HashSet<string>(spec.ArmyEntryFields, StringComparer.Ordinal);
                foreach (var node in army)
                {
                    if (node is not JsonObject stack)
                        return Refused("invalid_field", "army entry must be an object", new JsonObject { ["op"] = name });
                    foreach (var pair in stack)
                        if (!allowedStack.Contains(pair.Key))
                            return Refused("invalid_field", $"Unsupported army entry field \"{pair.Key}\"",
                                new JsonObject { ["field"] = pair.Key, ["op"] = name });
                }
            }
            if (name == "grant_resources")
            {
                if (op["resources"] is not JsonObject resources || resources.Count == 0)
                    return Refused("invalid_field", "resources must be a non-empty object", new JsonObject { ["op"] = name });
                foreach (var pair in resources)
                    if (!ResourceKeys.Contains(pair.Key))
                        return Refused("invalid_field", $"Unsupported resource \"{pair.Key}\"",
                            new JsonObject { ["field"] = pair.Key, ["op"] = name });
            }
            if (name == "set_fog")
            {
                if (op["tiles"] is not JsonArray)
                    return Refused("invalid_field", "tiles must be an array", new JsonObject { ["op"] = name });
                if (!VisibilityValues.Contains(Str(op["visibility"]) ?? ""))
                    return Refused("invalid_field", "visibility must be visible or hidden", new JsonObject { ["op"] = name });
            }
            if (name == "grant_units")
            {
                if (op["army"] is not JsonArray army || army.Count == 0 || army.Count > 7)
                    return Refused("invalid_field", "army must contain between 1 and 7 stacks", new JsonObject { ["op"] = name });
                foreach (var node in army)
                {
                    if (node is not JsonObject stack)
                        return Refused("invalid_field", "army entry must be an object", new JsonObject { ["op"] = name });
                    if (!IsInt(stack["creature"], out var creature) || creature < 0)
                        return Refused("invalid_field", "army creature must be a non-negative integer id", new JsonObject { ["op"] = name });
                    if (!IsInt(stack["count"], out var count) || count < 1 || count > 1_000_000)
                        return Refused("invalid_amount", "army count must be an integer between 1 and 1000000", new JsonObject { ["op"] = name });
                }
            }
            if (name is "set_tile_terrain" or "set_tile_road" or "set_tile_river" or "set_tile_flags")
            {
                if (op["tiles"] is not JsonArray tiles || tiles.Count == 0 || tiles.Count > MaxTileEditTiles)
                    return Refused("invalid_field", $"tiles must contain between 1 and {MaxTileEditTiles} coordinates",
                        new JsonObject { ["op"] = name });
                foreach (var node in tiles)
                {
                    if (node is not JsonObject tile || !IsInt(tile["x"], out _) || !IsInt(tile["y"], out _) || !IsInt(tile["z"], out _))
                        return Refused("invalid_position", "tile must be integer {x,y,z}", new JsonObject { ["op"] = name });
                }
                if (name == "set_tile_terrain" && !TerrainValues.Contains(Str(op["terrain"]) ?? ""))
                    return Refused("invalid_field", "Unsupported terrain value", new JsonObject { ["op"] = name });
                if (name == "set_tile_road" && !RoadValues.Contains(Str(op["road"]) ?? ""))
                    return Refused("invalid_field", "Unsupported road value", new JsonObject { ["op"] = name });
                if (name == "set_tile_river" && !RiverValues.Contains(Str(op["river"]) ?? ""))
                    return Refused("invalid_field", "Unsupported river value", new JsonObject { ["op"] = name });
                if (name == "set_tile_flags")
                {
                    if (!AppearanceFields.Any(field => op.ContainsKey(field)))
                        return Refused("invalid_field", "set_tile_flags requires at least one appearance field", new JsonObject { ["op"] = name });
                    if (op.ContainsKey("terrainView") && (!IsInt(op["terrainView"], out var tv) || tv < 0 || tv > 255))
                        return Refused("invalid_field", "terrainView must be an integer between 0 and 255", new JsonObject { ["op"] = name });
                    foreach (var field in new[] { "terrainRotation", "riverRotation", "roadRotation" })
                        if (op.ContainsKey(field) && (!IsInt(op[field], out var rot) || rot < 0 || rot > 3))
                            return Refused("invalid_field", $"{field} must be an integer between 0 and 3", new JsonObject { ["op"] = name });
                    foreach (var field in new[] { "coastal", "favorableWinds" })
                        if (op.ContainsKey(field) && !(op[field] is JsonValue bv && bv.TryGetValue<bool>(out _)))
                            return Refused("invalid_field", $"{field} must be a boolean", new JsonObject { ["op"] = name });
                }
                if (op.ContainsKey("direction") && (!IsInt(op["direction"], out var dir) || dir < 0 || dir > 3))
                    return Refused("invalid_field", "direction must be an integer between 0 and 3", new JsonObject { ["op"] = name });
            }
        }
        return new JsonObject { ["ok"] = true };
    }

    /// <summary>Validate a canonical bridge proposal wrapper exactly like the snapshot world-patch gateway.</summary>
    public static JsonObject ValidateProposal(JsonNode? raw, bool allowInternal = false)
    {
        if (raw is not JsonObject proposal)
            return Refused("invalid_request", "world patch proposal must be an object");
        foreach (var pair in proposal)
            if (!AllowedTop.Contains(pair.Key))
                return Refused("invalid_field", $"Unsupported proposal field \"{pair.Key}\"",
                    new JsonObject { ["field"] = pair.Key });
        if (!IsNonEmptyString(proposal["requestId"]))
            return Refused("invalid_request", "requestId is required");
        if (proposal.ContainsKey("proposalId") && !IsNonEmptyString(proposal["proposalId"]))
            return Refused("invalid_field", "proposalId must be a non-empty string");
        if (Str(proposal["action"]) != "apply_world_patch")
            return Refused("unsupported_operation", "Only action \"apply_world_patch\" is supported",
                new JsonObject { ["action"] = proposal.ContainsKey("action") && proposal["action"] is not null ? proposal["action"]!.DeepCloneCompat() : null });
        var source = Str(proposal["source"]);
        var sourceOk = allowInternal ? source is not null && ActiveSources.Contains(source) : source == "world_sim";
        if (!sourceOk)
            return Refused("forbidden_source", "World patch proposals require source \"world_sim\"",
                new JsonObject { ["source"] = proposal.ContainsKey("source") && proposal["source"] is not null ? proposal["source"]!.DeepCloneCompat() : null });
        if (proposal.ContainsKey("expectedRevision"))
        {
            // Blueprint check is `!== undefined`: an explicit JSON null is present and fails integer validation.
            if (!IsInt(proposal["expectedRevision"], out var rev) || rev < 0)
                return Refused("invalid_field", "expectedRevision must be a non-negative integer",
                    new JsonObject { ["field"] = "expectedRevision" });
        }
        if (proposal["payload"] is not JsonObject payload)
            return Refused("invalid_field", "payload must be an object");
        foreach (var pair in payload)
            if (!AllowedPayload.Contains(pair.Key))
                return Refused("invalid_field", $"Unsupported proposal payload field \"{pair.Key}\"",
                    new JsonObject { ["field"] = pair.Key });
        if (source == "world_sim" && !IsNonEmptyString(payload["chatId"]))
            return Refused("invalid_request", "payload.chatId is required for world_sim proposals");
        if (payload.ContainsKey("chatId") && !IsNonEmptyString(payload["chatId"]))
            return Refused("invalid_field", "payload.chatId must be a non-empty string");
        return ValidateOps(payload["ops"]);
    }

    static string JsonKey(string key) => JsJson.Stringify(JsonValue.Create(key));

    /// <summary>Canonical sorted-key JSON matching bridge canonicalJson (recursive key sort).</summary>
    public static string CanonicalJson(JsonNode? value)
    {
        if (value is JsonArray arr) return "[" + string.Join(",", arr.Select(CanonicalJson)) + "]";
        if (value is JsonObject obj)
        {
            var keys = obj.Select(pair => pair.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
            return "{" + string.Join(",", keys.Select(k => JsonKey(k) + ":" + CanonicalJson(obj[k]))) + "}";
        }
        return value is null ? "null" : JsJson.Stringify(value);
    }

    public static string HashIntent(JsonNode? value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJson(value)));
        return "sha256:" + Convert.ToHexString(hash).ToLowerInvariant();
    }

    static readonly HashSet<string> AuthoringOps = new(StringComparer.Ordinal)
    {
        "spawn_object", "remove_object", "move_object", "update_object", "set_hero_army",
        "set_fog", "set_tile_terrain", "set_tile_road", "set_tile_river", "set_tile_flags",
    };

    /// <summary>Build and validate the canonical authoring proposal from host-derived context + tool ops.</summary>
    public static JsonObject ValidateAuthoringProposal(OperationContext context, JsonNode? ops)
    {
        var proposal = new JsonObject
        {
            ["requestId"] = context.RequestId,
            ["action"] = "apply_world_patch",
            ["source"] = "world_sim",
            ["payload"] = new JsonObject
            {
                ["chatId"] = context.ChatId,
                ["ops"] = ops is null ? null : JsonNode.Parse(ops.ToJsonString()),
            },
        };
        var checkedProposal = ValidateProposal(proposal, allowInternal: false);
        if (!(checkedProposal["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var ok) && ok)) return checkedProposal;
        var payload = (JsonObject)proposal["payload"]!;
        if (payload["ops"] is JsonArray opsArr)
            foreach (var node in opsArr)
            {
                var name = node is JsonObject op ? Str(op["op"]) ?? "" : "";
                if (!AuthoringOps.Contains(name))
                    return Refused("unsupported_operation", $"Operation \"{name}\" is not allowed through the GM authoring tool",
                        new JsonObject { ["op"] = name });
            }
        return checkedProposal;
    }
}

internal static class WorldPatchNodeCompat
{
    public static JsonNode? DeepCloneCompat(this JsonNode? node) =>
        node is null ? null : JsonNode.Parse(node.ToJsonString());
}
