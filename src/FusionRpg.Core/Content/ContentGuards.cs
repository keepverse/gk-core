using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>JsonNode shape guards (blueprint `guards.ts` adapted to typed nodes).</summary>
internal static class ContentGuards
{
    public static bool IsRecord(JsonNode? node) => node is JsonObject;

    public static string? Str(JsonObject node, string field) => node[field]?.GetValue<string>();

    public static bool IsNonEmptyString(string? value) => !string.IsNullOrWhiteSpace(value);

    public static bool IsStringArray(JsonNode? node) =>
        node is JsonArray arr && arr.All(item => item is not null && CanonicalJson.KindOfPublic(item) == System.Text.Json.JsonValueKind.String);

    public static IReadOnlyList<string> StringArray(JsonNode? node) =>
        node is JsonArray arr
            ? arr.Select(item => item?.GetValue<string>() ?? "").ToArray()
            : Array.Empty<string>();

    public static double? FiniteNumber(JsonNode? node)
    {
        if (node is null || CanonicalJson.KindOfPublic(node) != System.Text.Json.JsonValueKind.Number) return null;
        return node is JsonValue value && value.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;
    }

    public static bool IsFiniteNumber(JsonNode? node) => FiniteNumber(node) is not null;

    public static bool IsPositiveInteger(JsonNode? node)
    {
        var value = node is JsonValue v && v.TryGetValue<long>(out var l) ? l
            : node is JsonValue v2 && v2.TryGetValue<double>(out var d) && d.Equals(Math.Truncate(d)) && Math.Abs(d) <= long.MaxValue ? (long)d
            : (long?)null;
        return value is > 0;
    }

    public static bool IsDangerTier(string? raw) => DangerTiers.TryParse(raw, out _);

    public static bool IsWorldScale(string? raw) => WorldScales.TryParse(raw, out _);

    public static bool IsJsonValue(JsonNode? node)
    {
        if (node is null) return true;
        return CanonicalJson.KindOfPublic(node) switch
        {
            System.Text.Json.JsonValueKind.String => true,
            System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False => true,
            System.Text.Json.JsonValueKind.Number => FiniteNumber(node) is not null,
            System.Text.Json.JsonValueKind.Array =>
                node is JsonArray arr && arr.All(IsJsonValue),
            System.Text.Json.JsonValueKind.Object =>
                node is JsonObject obj && obj.All(kv => kv.Value is null || IsJsonValue(kv.Value)),
            _ => false,
        };
    }

    /// <summary>Content-ref shape check (blueprint `isContentRefShape`): kind/id/version non-empty, digest optional string.</summary>
    public static bool IsContentRefShape(JsonNode? node, out ContentRef? contentRef)
    {
        contentRef = null;
        if (node is not JsonObject obj) return false;
        var kind = Str(obj, "kind");
        var id = Str(obj, "id");
        var version = Str(obj, "version");
        if (string.IsNullOrEmpty(kind) || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(version)) return false;
        if (obj["digest"] is not null && CanonicalJson.KindOfPublic(obj["digest"]) != System.Text.Json.JsonValueKind.String) return false;
        contentRef = new ContentRef(kind!, id!, version!, Str(obj, "digest"));
        return true;
    }
}
