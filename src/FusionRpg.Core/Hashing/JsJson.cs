using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Hashing;

/// <summary>
/// JS-compatible JSON stringify for deterministic hashing (W8 T8.2f-1). Mirrors
/// <c>JSON.stringify</c>: object insertion order, raw non-ASCII strings, control escapes,
/// and ECMAScript Number::toString shortest round-trip formatting (non-finite → null).
/// </summary>
public static class JsJson
{
    public static string Stringify(JsonNode? node)
    {
        var sb = new StringBuilder();
        Write(sb, node);
        return sb.ToString();
    }

    static void Write(StringBuilder sb, JsonNode? node)
    {
        switch (node)
        {
            case null:
                sb.Append("null");
                break;
            case JsonObject obj:
                sb.Append('{');
                var first = true;
                foreach (var pair in obj)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, pair.Key);
                    sb.Append(':');
                    if (pair.Value is null) sb.Append("null");
                    else Write(sb, pair.Value);
                }
                sb.Append('}');
                break;
            case JsonArray array:
                sb.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    if (array[i] is null) sb.Append("null");
                    else Write(sb, array[i]);
                }
                sb.Append(']');
                break;
            case JsonValue value:
                if (value.TryGetValue<bool>(out var b)) sb.Append(b ? "true" : "false");
                else if (value.TryGetValue<string>(out var s)) WriteString(sb, s);
                else if (TryDouble(value, out var d)) sb.Append(NumberToString(d));
                else sb.Append("null");
                break;
        }
    }

    static bool TryDouble(JsonValue value, out double d)
    {
        if (value.TryGetValue<double>(out d)) return true;
        if (value.TryGetValue<long>(out var l)) { d = l; return true; }
        if (value.TryGetValue<int>(out var i)) { d = i; return true; }
        if (value.TryGetValue<decimal>(out var dec)) { d = (double)dec; return true; }
        d = 0;
        return false;
    }

    static void WriteString(StringBuilder sb, string value)
    {
        sb.Append('"');
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                    else sb.Append(ch);
                    break;
            }
        }
        sb.Append('"');
    }

    /// <summary>ECMAScript Number::toString for finite doubles; NaN/Infinity → "null" (JSON.stringify).</summary>
    public static string NumberToString(double d)
    {
        if (double.IsNaN(d) || double.IsInfinity(d)) return "null";
        if (d == 0) return "0";
        var negative = d < 0;
        var abs = Math.Abs(d);
        var raw = abs.ToString("R", CultureInfo.InvariantCulture);
        var exp = 0;
        var eIndex = raw.IndexOfAny(new[] { 'E', 'e' });
        if (eIndex >= 0)
        {
            exp = int.Parse(raw[(eIndex + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            raw = raw[..eIndex];
        }
        var dot = raw.IndexOf('.');
        var intPart = dot >= 0 ? raw[..dot] : raw;
        var fracPart = dot >= 0 ? raw[(dot + 1)..] : "";
        var all = intPart + fracPart;
        var firstNonZero = 0;
        while (firstNonZero < all.Length && all[firstNonZero] == '0') firstNonZero++;
        if (firstNonZero >= all.Length) return "0";
        var digits = all[firstNonZero..].TrimEnd('0');
        var n = intPart.Length - firstNonZero + exp;
        var k = digits.Length;
        string result;
        if (k <= n && n <= 21)
        {
            result = digits + new string('0', n - k);
        }
        else if (0 < n && n <= 21)
        {
            result = digits[..n] + "." + digits[n..];
        }
        else if (-6 < n && n <= 0)
        {
            result = "0." + new string('0', -n) + digits;
        }
        else
        {
            var e = n - 1;
            result = digits[0] + (k > 1 ? "." + digits[1..] : "") + "e" + (e >= 0 ? "+" : "") + e.ToString(CultureInfo.InvariantCulture);
        }
        return negative ? "-" + result : result;
    }

    /// <summary>JS <c>Number(value)</c> for JSON nodes; NaN when not convertible.</summary>
    public static double Number(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return 0; // JSON null → Number(null) = 0
            case JsonValue v:
                if (TryDouble(v, out var d)) return d;
                if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
                if (v.TryGetValue<string>(out var s)) return ParseJsNumber(s);
                return double.NaN;
            default:
                return double.NaN; // object/array: Number({}) NaN; [] = 0 edge not needed
        }
    }

    public static double ParseJsNumber(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return 0;
        if (trimmed == "Infinity" || trimmed == "+Infinity") return double.PositiveInfinity;
        if (trimmed == "-Infinity") return double.NegativeInfinity;
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? d
            : double.NaN;
    }
}
