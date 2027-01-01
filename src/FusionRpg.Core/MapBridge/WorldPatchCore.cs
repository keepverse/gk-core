using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.MapBridge;

/// <summary>
/// W9 bridge-intervention direct map-data edit validator (ADR-0072): validates
/// structured patch proposals (VCMI owns map data; gk-core owns validation and
/// deterministic receipts; an optional bridge port applies them). Pure JSON.
/// </summary>
public static class WorldPatchCore
{
    public const int MaxOperations = 64;
    public const int MaxCoordinate = 100_000;

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string Str0(JsonNode? node) => Str(node) ?? "";
    static bool IsInt(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<double>(out var d) && double.IsFinite(d) && Math.Floor(d) == d && d >= long.MinValue && d <= long.MaxValue) { value = (long)d; return true; }
        return false;
    }
    static bool ValidText(string value, int max) =>
        value.Length > 0 && value.Length <= max && value.All(c => c > 0x1f && c != 0x7f && c != '[' && c != ']');
    static JsonObject Refuse(string code, string message) =>
        new() { ["ok"] = false, ["code"] = code, ["message"] = message };

    static bool TryCoord(JsonObject op, string field, out long value)
    {
        if (!IsInt(op[field], out value) || value < 0 || value > MaxCoordinate)
        {
            value = 0;
            return false;
        }
        return true;
    }

    static JsonNode? NormalizeValue(JsonNode? node)
    {
        if (node is null) return null;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return JsonValue.Create(b);
            if (v.TryGetValue<double>(out var d) && double.IsFinite(d)) return JsonValue.Create(d);
            if (v.TryGetValue<string>(out var s)) return JsonValue.Create(s);
        }
        return null;
    }

    public static JsonObject Validate(JsonNode? raw)
    {
        if (raw is not JsonObject proposal) return Refuse("invalid_patch", "world patch proposal must be an object");
        var campaignId = Str0(proposal["campaignId"]).Trim();
        var mapInstanceId = Str0(proposal["mapInstanceId"]).Trim();
        var patchId = Str0(proposal["patchId"]).Trim();
        if (!ValidText(campaignId, 120)) return Refuse("invalid_campaign_id", "campaignId must be a non-empty string up to 120 chars");
        if (!ValidText(mapInstanceId, 120)) return Refuse("invalid_map_instance_id", "mapInstanceId must be a non-empty string up to 120 chars");
        if (!ValidText(patchId, 120)) return Refuse("invalid_patch_id", "patchId must be a non-empty string up to 120 chars");
        string? baseDigest = null;
        if (proposal.ContainsKey("baseDigest") && proposal["baseDigest"] is not null)
        {
            baseDigest = Str(proposal["baseDigest"])?.Trim();
            if (baseDigest is null || !ValidText(baseDigest, 200))
                return Refuse("invalid_base_digest", "baseDigest must be a non-empty string up to 200 chars");
        }
        if (proposal["operations"] is not JsonArray ops)
            return Refuse("invalid_operations", "operations must be an array");
        if (ops.Count < 1 || ops.Count > MaxOperations)
            return Refuse("invalid_operations", $"operations must contain 1..{MaxOperations} entries");

        var normalized = new JsonArray();
        for (var i = 0; i < ops.Count; i++)
        {
            if (ops[i] is not JsonObject op) { return Refuse("invalid_operation", $"operations[{i}] must be an object"); }
            var name = Str0(op["op"]).Trim();
            JsonObject next;
            switch (name)
            {
                case "setTile":
                {
                    if (!TryCoord(op, "x", out var x) || !TryCoord(op, "y", out var y))
                        return Refuse("invalid_coordinate", $"operations[{i}] requires integer x/y in 0..{MaxCoordinate}");
                    var terrain = Str0(op["terrain"]).Trim();
                    if (!ValidText(terrain, 64)) return Refuse("invalid_field", $"operations[{i}].terrain must be a non-empty string up to 64 chars");
                    next = new JsonObject { ["op"] = name, ["x"] = x, ["y"] = y, ["terrain"] = terrain };
                    break;
                }
                case "setObject":
                {
                    if (!TryCoord(op, "x", out var x) || !TryCoord(op, "y", out var y))
                        return Refuse("invalid_coordinate", $"operations[{i}] requires integer x/y in 0..{MaxCoordinate}");
                    var kind = Str0(op["kind"]).Trim();
                    if (!ValidText(kind, 80)) return Refuse("invalid_field", $"operations[{i}].kind must be a non-empty string up to 80 chars");
                    var id = Str0(op["id"]).Trim();
                    next = new JsonObject { ["op"] = name, ["x"] = x, ["y"] = y, ["kind"] = kind };
                    if (id.Length > 0)
                    {
                        if (!ValidText(id, 120)) return Refuse("invalid_field", $"operations[{i}].id must be up to 120 chars");
                        next["id"] = id;
                    }
                    break;
                }
                case "removeObject":
                {
                    if (!TryCoord(op, "x", out var x) || !TryCoord(op, "y", out var y))
                        return Refuse("invalid_coordinate", $"operations[{i}] requires integer x/y in 0..{MaxCoordinate}");
                    var id = Str0(op["id"]).Trim();
                    if (!ValidText(id, 120)) return Refuse("invalid_field", $"operations[{i}].id must be a non-empty string up to 120 chars");
                    next = new JsonObject { ["op"] = name, ["x"] = x, ["y"] = y, ["id"] = id };
                    break;
                }
                case "setHeroPosition":
                {
                    if (!TryCoord(op, "x", out var x) || !TryCoord(op, "y", out var y))
                        return Refuse("invalid_coordinate", $"operations[{i}] requires integer x/y in 0..{MaxCoordinate}");
                    var heroId = Str0(op["heroId"]).Trim();
                    if (!ValidText(heroId, 120)) return Refuse("invalid_field", $"operations[{i}].heroId must be a non-empty string up to 120 chars");
                    next = new JsonObject { ["op"] = name, ["heroId"] = heroId, ["x"] = x, ["y"] = y };
                    break;
                }
                case "setProperty":
                {
                    var key = Str0(op["key"]).Trim();
                    if (!ValidText(key, 80)) return Refuse("invalid_field", $"operations[{i}].key must be a non-empty string up to 80 chars");
                    var value = NormalizeValue(op["value"]);
                    if (value is null) return Refuse("invalid_field", $"operations[{i}].value must be a string, number or boolean");
                    if (value is JsonValue sv && sv.TryGetValue<string>(out var text) && (text.Length > 500 || !ValidText(text, 500)))
                        return Refuse("invalid_field", $"operations[{i}].value string must be up to 500 chars");
                    next = new JsonObject { ["op"] = name, ["key"] = key, ["value"] = value };
                    break;
                }
                default:
                    return Refuse("invalid_op", $"operations[{i}].op \"{name}\" is not supported");
            }
            normalized.Add(next);
        }
        var patch = new JsonObject
        {
            ["campaignId"] = campaignId, ["mapInstanceId"] = mapInstanceId, ["patchId"] = patchId,
        };
        if (baseDigest is not null) patch["baseDigest"] = baseDigest;
        patch["operations"] = normalized;
        var digest = Digest(patch);
        return new JsonObject { ["ok"] = true, ["patch"] = patch, ["digest"] = digest };
    }

    public static string Digest(JsonObject normalizedPatch)
    {
        var text = JsJson.Stringify(normalizedPatch);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return "sha256:" + Convert.ToHexString(hash).ToLowerInvariant();
    }
}
