using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Content;

/// <summary>
/// Pure storyboard source-section helpers from snapshot <c>game-storyboards.ts</c>
/// (W8 T8.5-3a): duration/keyframe clamps, text compaction, section normalization and
/// range selection, XML sections block, turn numbering and slug. Character/planner
/// reconciliation staying for T8.5-3b; LLM prompt builders stay shell.
/// </summary>
public static class StoryboardSectionsCore
{
    public const int AnimationDurationSecondsMin = 1;
    public const int AnimationDurationSecondsMax = 15;
    public const int KeyframeCountMin = 1;
    public const int KeyframeCountMax = 200;
    public const int KeyframeCountDefault = 3;

    static readonly HashSet<string> AnchorKinds = new(StringComparer.Ordinal)
    { "narration", "dialogue", "readable", "system", "user", "assistant" };

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }

    static string JsString(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsJsonNumber(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
        }
        if (node is JsonArray arr) return string.Join(",", arr.Select(JsString));
        return "[object Object]";
    }

    static string JsJsonNumber(double d) => double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture);

    static double ParseJsInt10(string text)
    {
        var s = text.TrimStart();
        if (s.Length == 0) return double.NaN;
        var idx = 0;
        var sign = 1;
        if (s[0] == '+' || s[0] == '-') { sign = s[0] == '-' ? -1 : 1; idx = 1; }
        var start = idx;
        while (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') idx++;
        if (idx == start) return double.NaN;
        var digits = s[start..idx];
        if (!double.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            return double.IsFinite(sign) ? (digits.TrimStart('0').Length > 0 ? sign * double.PositiveInfinity : 0) : double.NaN;
        return sign * value;
    }

    static double ClampDuration(double value) =>
        Math.Min(AnimationDurationSecondsMax, Math.Max(AnimationDurationSecondsMin, Math.Truncate(value)));

    public static double NormalizeStoryboardDuration(JsonNode? value, double fallback)
    {
        var parsed = Num(value) ?? ParseJsInt10(value is null ? "" : JsString(value));
        return double.IsFinite(parsed) ? ClampDuration(parsed) : ClampDuration(fallback);
    }

    public static int NormalizeStoryboardKeyframeCount(JsonNode? value, int fallback = KeyframeCountDefault)
    {
        var parsed = Num(value) ?? ParseJsInt10(value is null ? "" : JsString(value));
        if (!double.IsFinite(parsed)) return fallback;
        return (int)Math.Min(KeyframeCountMax, Math.Max(KeyframeCountMin, Math.Truncate(parsed)));
    }

    static string JsSlice(string text, double endValue)
    {
        if (double.IsNaN(endValue)) return "";
        double end = double.IsPositiveInfinity(endValue) ? text.Length : double.IsNegativeInfinity(endValue) ? 0 : Math.Truncate(endValue);
        int cut = end < 0 ? Math.Max(text.Length + (int)end, 0) : Math.Min((int)Math.Min(end, text.Length), text.Length);
        return text[..cut];
    }

    public static string CompactStoryboardText(JsonNode? value, double max)
    {
        var raw = Str(value);
        var text = raw is null ? "" : Regex.Replace(raw.Trim(), @"\s+", " ");
        if (text.Length > max)
            return JsSlice(text, max - 1).Trim() + "...";
        return text;
    }

    public static string CompactStoryboardTextValue(string? value, double max)
    {
        var text = value is null ? "" : Regex.Replace(value.Trim(), @"\s+", " ");
        return text.Length > max ? JsSlice(text, max - 1).Trim() + "..." : text;
    }

    public static string CompactStoryboardSourceNarration(string value)
    {
        var text = value.Replace("\r\n", "\n");
        text = Regex.Replace(text, @"[ \t]+\n", "\n");
        text = Regex.Replace(text, @"\n{3,}", "\n\n");
        return text.Trim();
    }

    static string NormalizeAnchorKind(JsonNode? value)
    {
        var text = Str(value);
        if (text is null) return "";
        var normalized = text.Trim().ToLowerInvariant();
        return AnchorKinds.Contains(normalized) ? normalized : "";
    }

    static string NormalizeSectionKind(JsonNode? value)
    {
        var kind = NormalizeAnchorKind(value);
        return kind.Length > 0 ? kind : "narration";
    }

    public static JsonArray NormalizeStoryboardSections(JsonNode? rawSections, string sourceNarration)
    {
        var sections = new List<(int Index, JsonObject Value)>();
        if (rawSections is JsonArray rawArray)
            foreach (var raw in rawArray)
            {
                var section = raw as JsonObject ?? new JsonObject();
                var indexNode = section["index"];
                double parsedIndex = Num(indexNode) ?? ParseJsInt10(section.ContainsKey("index") && indexNode is not null ? JsString(indexNode) : "");
                if (!double.IsFinite(parsedIndex)) continue;
                var index = Math.Truncate(parsedIndex);
                if (index < 0 || index > 1000) continue;
                var content = CompactStoryboardText(section["content"], 2000);
                if (content.Length == 0) continue;
                var speakerText = CompactStoryboardText(section["speaker"], 200);
                sections.Add(((int)index, new JsonObject
                {
                    ["index"] = (int)index,
                    ["kind"] = NormalizeSectionKind(section["kind"]),
                    ["speaker"] = speakerText.Length > 0 ? JsonValue.Create(speakerText) : null,
                    ["content"] = content,
                }));
            }
        var sorted = sections.OrderBy(s => s.Index).ToList();
        var output = new JsonArray();
        var seen = new HashSet<int>();
        foreach (var (index, value) in sorted)
            if (seen.Add(index) && output.Count < 160)
                output.Add(value);
        if (output.Count > 0) return output;

        // JS split(/\n{2,}/): split on runs of two or more newlines.
        var paragraphs = Regex.Split(sourceNarration, @"\n{2,}");
        var cleaned = paragraphs.Select(p => CompactStoryboardTextValue(p, 2000)).Where(p => p.Length > 0).ToList();
        if (cleaned.Count == 0)
        {
            var single = CompactStoryboardTextValue(sourceNarration, 2000);
            if (single.Length > 0) cleaned.Add(single);
        }
        var result = new JsonArray();
        for (var i = 0; i < cleaned.Count && i < 160; i++)
            result.Add(new JsonObject { ["index"] = i, ["kind"] = "narration", ["content"] = cleaned[i] });
        return result;
    }

    public static string EscapeXmlAttribute(string value) =>
        value.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static string BuildStoryboardSectionsBlock(JsonArray sections)
    {
        if (sections.Count == 0) return "<turn_sections>\n</turn_sections>";
        var rows = new List<string>();
        foreach (var node in sections)
        {
            var section = node as JsonObject ?? new JsonObject();
            var speaker = Str(section["speaker"]);
            var speakerAttr = !string.IsNullOrEmpty(speaker) ? $" speaker=\"{EscapeXmlAttribute(speaker!)}\"" : "";
            var indexText = Num(section["index"]) is double idx ? JsJsonNumber(idx) : "0";
            var kind = Str(section["kind"]) ?? "";
            var content = Str(section["content"]) ?? "";
            rows.Add($"<section index=\"{indexText}\" kind=\"{kind}\"{speakerAttr}>{EscapeXmlAttribute(content)}</section>");
        }
        return "<turn_sections>\n" + string.Join("\n", rows) + "\n</turn_sections>";
    }

    public static JsonArray StoryboardSectionsForRange(JsonArray sections, int? startIndex, int? endIndex)
    {
        var result = new JsonArray();
        if (startIndex is null || endIndex is null) return result;
        var start = Math.Min(startIndex.Value, endIndex.Value);
        var end = Math.Max(startIndex.Value, endIndex.Value);
        foreach (var node in sections)
            if (node is JsonObject section && Num(section["index"]) is double index
                && index >= start && index <= end)
                result.Add(Clone(section));
        return result;
    }

    public static int? StoryboardTurnNumberForMessage(JsonArray messages, string messageId)
    {
        var turnNumber = 0;
        foreach (var node in messages)
        {
            var message = node as JsonObject;
            if (message is null) continue;
            var role = Str(message["role"]);
            if (role == "assistant" || role == "narrator") turnNumber++;
            if (Str(message["id"]) == messageId) return turnNumber > 0 ? turnNumber : null;
        }
        return null;
    }

    public static string StoryboardSlug(string value, string fallback)
    {
        var normalized = value.Normalize(System.Text.NormalizationForm.FormKD);
        normalized = Regex.Replace(normalized, "[\u0300-\u036f]", "");
        var slug = normalized.ToLowerInvariant();
        slug = Regex.Replace(slug, "[^a-z0-9]+", "-");
        slug = slug.Trim('-');
        if (slug.Length > 60) slug = slug[..60];
        return slug.Length > 0 ? slug : fallback;
    }
}
