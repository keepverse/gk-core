using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Content;

/// <summary>
/// Pure world-brief canon helpers from snapshot <c>world-brief-writer.ts</c>
/// (W8 T8.5-2b): lore batching with JS slice budget and repair prompt. Prompt
/// builders and checkWorldBrief schema validation depend world-kit/brief schemas
/// not yet ported; LLM calls stay shell.
/// </summary>
public static class WorldBriefCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string JsText(JsonNode? node)
    {
        if (node is null) return "undefined";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<double>(out var d)) return JsNumber(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
        }
        return node.ToJsonString();
    }

    static string JsNumber(double value) => double.IsNaN(value) || double.IsInfinity(value) ? "null" : value.ToString("R", CultureInfo.InvariantCulture);

    static string JsSlice(string content, double endValue)
    {
        double end;
        if (double.IsNaN(endValue)) end = 0;
        else if (double.IsPositiveInfinity(endValue)) end = content.Length;
        else if (double.IsNegativeInfinity(endValue)) end = 0;
        else end = Math.Truncate(endValue);
        int endIndex;
        if (end < 0) endIndex = Math.Max(content.Length + (int)end, 0);
        else endIndex = Math.Min((int)Math.Min(end, content.Length), content.Length);
        return content[..Math.Max(0, endIndex)];
    }

    public static JsonArray LoreBatches(JsonArray entries, double budget = 12000)
    {
        var batches = new JsonArray();
        var current = new JsonArray();
        double size = 0;
        foreach (var item in entries)
        {
            if (item is not JsonObject entry) continue;
            var text = CloneObj(entry);
            var content = Str(entry["content"]) ?? "";
            var sliced = JsSlice(content, budget);
            text["content"] = sliced;
            var name = Str(entry["name"]) ?? "";
            double length = name.Length + sliced.Length;
            if (current.Count > 0 && size + length > budget)
            {
                batches.Add(current);
                current = new JsonArray();
                size = 0;
            }
            current.Add(text);
            size += length;
        }
        if (current.Count > 0) batches.Add(current);
        return batches;
    }

    public static string WorldBriefRepairPrompt(JsonArray issues)
    {
        var lines = new List<string> { "That brief was refused for these reasons:" };
        foreach (var issue in issues.Take(20)) lines.Add("- " + JsText(issue));
        lines.Add("Return the whole corrected brief as one JSON object.");
        return string.Join("\n", lines);
    }
}
