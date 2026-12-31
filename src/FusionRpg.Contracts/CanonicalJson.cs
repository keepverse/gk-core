using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FusionRpg.Contracts;

/// <summary>
/// Deterministic JSON with sorted object keys, ported from blueprint
/// `data-engine/src/canonical.ts`. Platform deviations (recorded in the W2
/// inventory §3): payloads are <see cref="JsonNode"/> trees, so JS `toJSON`
/// hooks and shared/cyclic references are unrepresentable and dropped;
/// numbers use invariant formatting. String escaping uses the relaxed encoder
/// so `+`, `&lt;`, `&gt;` stay literal exactly as `JSON.stringify` leaves them.
/// Lives in Contracts (net6.0) so both Core and Data can share it; node kind
/// is derived from CLR type because `JsonNode.GetValueKind()` is net8-only.
/// </summary>
public static class CanonicalJson
{
    public static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// net6-compatible deep clone via serialize+parse. (JsonNode.DeepClone is
    /// net8-only; Core/Contracts target net6.0.)
    /// </summary>
    public static JsonNode? DeepClone(JsonNode? node) =>
        node is null ? null : JsonNode.Parse(node.ToJsonString(Relaxed));

    /// <summary>Discriminates a node without net8-only GetValueKind().</summary>
    public static JsonValueKind KindOfPublic(JsonNode? node) => KindOf(node);

    public static string Serialize(JsonNode? value)
    {
        var sb = new StringBuilder();
        Write(sb, value);
        return sb.ToString();
    }

    /// <summary>SHA-256 (lowercase hex) over the canonical JSON of a value.</summary>
    public static string ComputeIntentHash(JsonNode? value)
    {
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(Serialize(value)));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    static JsonValueKind KindOf(JsonNode? node)
    {
        if (node is null) return JsonValueKind.Null;
        if (node is JsonObject) return JsonValueKind.Object;
        if (node is JsonArray) return JsonValueKind.Array;
        if (node is JsonValue value)
        {
            // net6 has no JsonValueKind accessor: discriminate by readable CLR type.
            // Non-finite constructed numbers throw ArgumentException on write — map to
            // Undefined here so NumberText canonicalizes them to null (JS parity).
            try
            {
                if (value.TryGetValue<string>(out var s)) return s is null ? JsonValueKind.Null : JsonValueKind.String;
            }
            catch (ArgumentException) { return JsonValueKind.Undefined; }
            try
            {
                if (value.TryGetValue<bool>(out var b)) return b ? JsonValueKind.True : JsonValueKind.False;
            }
            catch (ArgumentException) { return JsonValueKind.Undefined; }
            return JsonValueKind.Number;
        }
        return JsonValueKind.Undefined;
    }

    static void Write(StringBuilder sb, JsonNode? node)
    {
        if (node is null)
        {
            sb.Append("null");
            return;
        }

        switch (KindOf(node))
        {
            case JsonValueKind.Object:
            {
                var obj = (JsonObject)node;
                var keys = obj.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
                sb.Append('{');
                var first = true;
                foreach (var key in keys)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(JsonSerializer.Serialize(key, Relaxed));
                    sb.Append(':');
                    Write(sb, obj[key]);
                }
                sb.Append('}');
                break;
            }
            case JsonValueKind.Array:
            {
                sb.Append('[');
                var first = true;
                foreach (var item in (JsonArray)node)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, item);
                }
                sb.Append(']');
                break;
            }
            case JsonValueKind.String:
                sb.Append(JsonSerializer.Serialize(node.GetValue<string>(), Relaxed));
                break;
            case JsonValueKind.Number:
                sb.Append(NumberText(node));
                break;
            case JsonValueKind.True:
                sb.Append("true");
                break;
            case JsonValueKind.False:
                sb.Append("false");
                break;
            default: // Null / Undefined (incl. non-finite numbers -> null, JS parity)
                sb.Append("null");
                break;
        }
    }

    /// <summary>
    /// Deep copy with non-finite numbers replaced by JSON null, so a
    /// programmatically built payload stays persistable like JS
    /// `JSON.stringify` output. Parsed JSON never contains non-finite values.
    /// </summary>
    public static JsonNode? ToSerializableCopy(JsonNode? node)
    {
        if (node is null) return null;
        switch (node)
        {
            case JsonObject obj:
            {
                var copy = new JsonObject();
                foreach (var kv in obj) copy[kv.Key] = ToSerializableCopy(kv.Value);
                return copy;
            }
            case JsonArray arr:
            {
                var copy = new JsonArray();
                foreach (var item in arr) copy.Add(ToSerializableCopy(item));
                return copy;
            }
            default:
                return KindOf(node) == JsonValueKind.Undefined ? null : JsonNode.Parse(node.ToJsonString(Relaxed));
        }
    }

    static string NumberText(JsonNode node)
    {
        // Mirror JS number normalization: integers print bare, fractions use
        // shortest round-trip spelling, non-finite values canonicalize to
        // null (blueprint `normalize` maps them before stringify).
        try
        {
            return node.GetValue<long>().ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException)
        {
            // fall through to double formatting
        }

        double d;
        try
        {
            d = node.GetValue<double>();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException)
        {
            return node.ToJsonString(Relaxed);
        }
        if (!double.IsFinite(d)) return "null";
        if (d == Math.Truncate(d) && Math.Abs(d) < 1e21)
            return d.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        var text = d.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        var eIndex = text.IndexOf('E');
        if (eIndex < 0) return text;
        var mantissa = text[..eIndex];
        var expPart = text[(eIndex + 1)..];
        var sign = expPart.StartsWith('-') ? "-" : "+";
        var digits = expPart.TrimStart('+', '-').TrimStart('0');
        if (digits.Length == 0) digits = "0";
        return $"{mantissa}e{sign}{digits}";
    }
}
