using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2 pure helpers from Studio srcs/rpg/origin.mjs (digest, keyOK,
/// knownFacts), game-build.mjs build digest and god.mjs scope token. No fs/network.
/// </summary>
public static class StudioOriginCore
{
    public static string Digest(JsonNode? data)
    {
        var text = JsJson.Stringify(data);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    public static bool KeyOk(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
        var first = id[0];
        if (!((first >= 'a' && first <= 'z') || (first >= '0' && first <= '9'))) return false;
        foreach (var c in id)
            if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-')) return false;
        return true;
    }

    public static JsonArray KnownFacts(JsonArray facts, string role)
    {
        var result = new JsonArray();
        foreach (var node in facts)
        {
            if (node is not JsonObject fact) continue;
            var known = fact["known"] as JsonArray;
            var allowed = known is not null && known.OfType<JsonValue>().Any(v =>
                v.TryGetValue<string>(out var s) && (s == role || s == "*"));
            if (!allowed) continue;
            var item = new JsonObject();
            if (fact.ContainsKey("kind")) item["kind"] = fact["kind"] is null ? null : JsonNode.Parse(fact["kind"]!.ToJsonString());
            if (fact.ContainsKey("value")) item["value"] = fact["value"] is null ? null : JsonNode.Parse(fact["value"]!.ToJsonString());
            result.Add(item);
        }
        return result;
    }

    /// <summary>god.mjs godScope: "god-" + first 24 hex chars of digest([instance, branch]).</summary>
    public static string GodScope(string instance, string branch)
    {
        var digest = Digest(new JsonArray(instance, branch));
        return "god-" + digest[..24];
    }

    public static bool IsGodScope(string? raw)
    {
        if (raw is null || raw.Length != 28 || !raw.StartsWith("god-", StringComparison.Ordinal)) return false;
        foreach (var c in raw[4..])
            if (!((c >= 'a' && c <= 'f') || (c >= '0' && c <= '9'))) return false;
        return true;
    }
}

/// <summary>
/// Pure build-id hash from game-build.mjs: sha256 over ordered [path, byteLength]
/// JSON tuples and file bytes; host file scan/walk stays Studio shell.
/// </summary>
public static class GameBuildCore
{
    public static bool IncludeFile(string name) =>
        name.EndsWith(".js", StringComparison.Ordinal) || name.EndsWith(".mjs", StringComparison.Ordinal)
        || name.EndsWith(".cjs", StringComparison.Ordinal) || name.EndsWith(".json", StringComparison.Ordinal);

    public static string Compute(IReadOnlyList<(string Path, byte[] Bytes)> entries)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, bytes) in entries)
        {
            var meta = JsJson.Stringify(new JsonArray(path, bytes.Length));
            hash.AppendData(Encoding.UTF8.GetBytes(meta));
            hash.AppendData(bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
