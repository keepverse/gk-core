using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// Deterministic JSON with sorted object keys, ported from blueprint
/// `data-engine/src/canonical.ts`. Platform deviations (recorded in the W2
/// inventory §3): payloads are <see cref="JsonNode"/> trees, so JS `toJSON`
/// hooks and shared/cyclic references are unrepresentable and dropped;
/// numbers keep their parsed raw text, constructed numbers use invariant
/// formatting. String escaping uses the relaxed encoder so `+`, `&lt;`, `&gt;`
/// stay literal exactly as `JSON.stringify` leaves them.
/// </summary>
public static class CanonicalJson
{
    internal static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Serialize(JsonNode? value)
    {
        var sb = new StringBuilder();
        Write(sb, value);
        return sb.ToString();
    }

    /// <summary>SHA-256 (lowercase hex) over the canonical JSON of a value.</summary>
    public static string ComputeIntentHash(JsonNode? value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(Serialize(value)));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    static void Write(StringBuilder sb, JsonNode? node)
    {
        if (node is null)
        {
            sb.Append("null");
            return;
        }

        JsonValueKind kind;
        try
        {
            kind = node.GetValueKind();
        }
        catch (ArgumentException)
        {
            // Non-finite constructed numbers have no JSON kind; NumberText maps them to null.
            sb.Append(NumberText(node));
            return;
        }

        switch (kind)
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
            default: // Null / Undefined
                sb.Append("null");
                break;
        }
    }

    /// <summary>
    /// Deep copy with non-finite numbers replaced by JSON null, so a
    /// programmatically built payload stays persistable like JS
    /// `JSON.stringify` output. Parsed JSON never contains non-finite values.
    /// </summary>
    internal static JsonNode? ToSerializableCopy(JsonNode? node)
    {
        if (node is null) return null;
        try
        {
            _ = node.GetValueKind();
        }
        catch (ArgumentException)
        {
            return null;
        }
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
                return node.DeepClone();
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
