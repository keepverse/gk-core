using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>JsonNode shape guards (blueprint `guards.ts` adapted to typed nodes).</summary>
internal static class ContentGuards
{
    public static bool IsRecord(JsonNode? node) => node is JsonObject;

    /// <summary>Kind-checked string read: non-string kinds read as null (never throws on hostile shapes).</summary>
    public static string? Str(JsonObject node, string field)
    {
        var value = node[field];
        return value is not null && CanonicalJson.KindOfPublic(value) == System.Text.Json.JsonValueKind.String
            ? value.GetValue<string>()
            : null;
    }

    /// <summary>Kind-checked bool read (true only for JSON true).</summary>
    public static bool Bool(JsonObject node, string field) =>
        CanonicalJson.KindOfPublic(node[field]) == System.Text.Json.JsonValueKind.True;

    public static bool IsNonEmptyString(string? value) => !string.IsNullOrWhiteSpace(value);

    public static bool IsStringArray(JsonNode? node) =>
        node is JsonArray arr && arr.All(item => item is not null && CanonicalJson.KindOfPublic(item) == System.Text.Json.JsonValueKind.String);

    public static IReadOnlyList<string> StringArray(JsonNode? node) =>
        node is JsonArray arr
            ? arr.Select(item => item is not null && CanonicalJson.KindOfPublic(item) == System.Text.Json.JsonValueKind.String
                ? item.GetValue<string>()
                : "").ToArray()
            : Array.Empty<string>();

    public static double? FiniteNumber(JsonNode? node)
    {
        if (node is null || CanonicalJson.KindOfPublic(node) != System.Text.Json.JsonValueKind.Number) return null;
        if (node is not JsonValue value) return null;
        // JsonValue<T> only converts to its own CLR type in some runtimes: try each numeric type.
        if (value.TryGetValue<double>(out var d) && double.IsFinite(d)) return d;
        if (value.TryGetValue<int>(out var i)) return i;
        if (value.TryGetValue<long>(out var l)) return l;
        if (value.TryGetValue<float>(out var f) && float.IsFinite(f)) return f;
        if (value.TryGetValue<decimal>(out var m)) return (double)m;
        if (value.TryGetValue<short>(out var s)) return s;
        if (value.TryGetValue<byte>(out var b)) return b;
        return null;
    }

    public static bool IsFiniteNumber(JsonNode? node) => FiniteNumber(node) is not null;

    public static bool IsPositiveInteger(JsonNode? node)
    {
        var value = FiniteNumber(node);
        return value is > 0 && value.Value.Equals(Math.Truncate(value.Value));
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
