using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Content;

/// <summary>
/// Pure storyboard character helpers from snapshot <c>npc-avatar-utils.ts</c>,
/// <c>image/character-prompts.ts</c>, <c>video/prompt-context.ts</c> and
/// <c>video/storyboard-animation-refinement.ts</c> (W8 T8.5-3b-1): avatar name
/// normalization/fuzzy lookup, character caption sanitizing, and animation prompt
/// compaction. Storage maps/tracked lookup writes remain host.
/// </summary>
public static class StoryboardCharacterCore
{
    public const int NovelAiV4MaxCharacterPrompts = 6;
    public const int NovelAiV5MaxCharacterPrompts = 22;
    public const int StoryboardAnimationPromptMaxChars = 6000;

    static readonly HashSet<string> LeadingPrefixWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "il", "lo", "la", "le", "l", "el", "sir", "lady", "lord",
        "professor", "old", "young", "elder", "great", "captain",
    };

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string TrimmedStringOrEmpty(JsonNode? node) => (Str(node) ?? "").Trim();

    public static string NormalizeAvatarLookupName(string value)
    {
        var text = value.Normalize(System.Text.NormalizationForm.FormKD);
        text = Regex.Replace(text, "[\u0300-\u036f]", "");
        text = text.Replace("'", "").Replace("’", "");
        text = text.ToLowerInvariant();
        text = Regex.Replace(text, @"[^\p{L}\p{N}\p{M}]+", " ");
        text = Regex.Replace(text, @"\s+", " ");
        return text.Trim();
    }

    public static string NameLookupWithoutLeadingPrefix(string normalizedName)
    {
        var words = Regex.Split(normalizedName, @"\s+").Where(w => w.Length > 0).ToList();
        return words.Count > 1 && LeadingPrefixWords.Contains(words[0])
            ? string.Join(" ", words.Skip(1))
            : normalizedName;
    }

    static List<string> PrimaryAvatarLookupAliases(string value)
    {
        var normalized = NormalizeAvatarLookupName(value);
        var withoutLeadingPrefix = NameLookupWithoutLeadingPrefix(normalized);
        var raw = value.Normalize(System.Text.NormalizationForm.FormKC).Trim().ToLowerInvariant();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        foreach (var alias in new[] { raw, normalized, withoutLeadingPrefix })
            if (alias.Length > 0 && seen.Add(alias)) list.Add(alias);
        return list;
    }

    static List<string> AvatarLookupAliases(string value)
    {
        var normalized = NormalizeAvatarLookupName(value);
        var words = Regex.Split(normalized, @"\s+").Where(w => w.Length > 0).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        foreach (var alias in PrimaryAvatarLookupAliases(value)
                     .Concat(words.Where(w => w.Length >= 3 && !LeadingPrefixWords.Contains(w))))
            if (seen.Add(alias)) list.Add(alias);
        return list;
    }

    static bool ContainsLookupPhrase(string value, string phrase) =>
        (" " + value + " ").Contains(" " + phrase + " ", StringComparison.Ordinal);

    public static string? FindCharAvatarFuzzy(string npcName, IReadOnlyDictionary<string, string> charAvatarByName)
    {
        var npcAliases = AvatarLookupAliases(npcName);
        var exactCandidates = new HashSet<string>(StringComparer.Ordinal);
        foreach (var alias in PrimaryAvatarLookupAliases(npcName))
            if (charAvatarByName.TryGetValue(alias, out var exact) && !string.IsNullOrEmpty(exact))
                exactCandidates.Add(exact);
        if (exactCandidates.Count > 0)
            return exactCandidates.Count == 1 ? exactCandidates.First() : null;

        var fuzzyCandidates = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in charAvatarByName)
        {
            var charAliases = AvatarLookupAliases(pair.Key);
            foreach (var npcAlias in npcAliases)
            foreach (var charAlias in charAliases)
            {
                if (npcAlias == charAlias) fuzzyCandidates.Add(pair.Value);
                if (charAlias.Length >= 3 && ContainsLookupPhrase(npcAlias, charAlias)) fuzzyCandidates.Add(pair.Value);
                if (npcAlias.Length >= 3 && ContainsLookupPhrase(charAlias, npcAlias)) fuzzyCandidates.Add(pair.Value);
            }
        }
        return fuzzyCandidates.Count == 1 ? fuzzyCandidates.First() : null;
    }

    static string PromptText(JsonNode? node)
    {
        var raw = Str(node);
        return raw is null ? "" : Regex.Replace(raw.Trim(), @"\s+", " ");
    }

    static string? MatchCharacterPromptName(JsonNode? value, string[] characters)
    {
        var exact = TrimmedStringOrEmpty(value);
        if (characters.Contains(exact, StringComparer.Ordinal)) return exact;
        var requested = NormalizeAvatarLookupName(exact);
        if (requested.Length == 0) return null;
        var matches = characters.Where(name => NormalizeAvatarLookupName(name) == requested).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    static double JsNumberFromProperty(JsonObject record, string key)
    {
        if (!record.ContainsKey(key)) return double.NaN;
        return JsToNumber(record[key]);
    }

    static double JsToNumber(JsonNode? node)
    {
        if (node is null) return 0;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
            if (v.TryGetValue<string>(out var s))
            {
                var t = s.Trim();
                if (t.Length == 0) return 0;
                if (t == "Infinity" || t == "+Infinity") return double.PositiveInfinity;
                if (t == "-Infinity") return double.NegativeInfinity;
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    && long.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex)) return hex;
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) return parsed;
                return double.NaN;
            }
        }
        if (node is JsonArray arr)
        {
            if (arr.Count == 0) return 0;
            if (arr.Count == 1) return JsToNumber(arr[0]);
            return double.NaN;
        }
        return double.NaN;
    }

    public static double NormalizeCharacterPromptCoordinate(JsonNode? value, double fallback)
    {
        double numeric = value is JsonValue iv && iv.TryGetValue<double>(out var d) ? d : JsToNumber(value);
        if (!double.IsFinite(numeric)) return fallback;
        var clamped = Math.Min(1, Math.Max(0, numeric));
        return Math.Floor(clamped * 100 + 0.5) / 100;
    }

    public static JsonArray SanitizeCharacterPrompts(JsonNode? value, string[] characters, int limit)
    {
        var result = new JsonArray();
        if (value is not JsonArray rawArray || characters.Length == 0 || limit <= 0) return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var candidates = new List<JsonObject>();
        foreach (var rawEntry in rawArray)
        {
            if (candidates.Count >= limit) break;
            var entry = rawEntry as JsonObject ?? new JsonObject();
            var name = MatchCharacterPromptName(entry.ContainsKey("name") ? entry["name"] : null, characters);
            var prompt = PromptText(entry.ContainsKey("prompt") ? entry["prompt"] : null);
            if (name is null || prompt.Length == 0) continue;
            if (!seen.Add(name)) continue;
            var rawPosition = entry.ContainsKey("position") ? entry["position"] as JsonObject ?? new JsonObject() : new JsonObject();
            var hasPosition = rawPosition.ContainsKey("x") && rawPosition["x"] is not null
                || rawPosition.ContainsKey("y") && rawPosition["y"] is not null;
            var candidate = new JsonObject { ["name"] = name, ["prompt"] = prompt };
            var negative = PromptText(entry.ContainsKey("negativePrompt") ? entry["negativePrompt"] : null);
            if (negative.Length > 0) candidate["negativePrompt"] = negative;
            if (hasPosition)
            {
                double Coord(string key) => rawPosition.ContainsKey(key)
                    ? NormalizeCharacterPromptCoordinate(rawPosition[key], 0.5)
                    : 0.5;
                candidate["position"] = new JsonObject { ["x"] = Coord("x"), ["y"] = Coord("y") };
            }
            candidates.Add(candidate);
        }
        foreach (var candidate in candidates) result.Add(candidate);
        return result;
    }

    static string NormalizePromptWhitespace(string value) => Regex.Replace(value, @"\s+", " ").Trim();

    static string ClipAtBoundary(string value, int maxLength)
    {
        if (value.Length <= maxLength) return value;
        var limit = Math.Max(0, maxLength - 3);
        var slice = value[..Math.Min(limit, value.Length)];
        var boundary = Math.Max(slice.LastIndexOf(". ", StringComparison.Ordinal),
            Math.Max(slice.LastIndexOf(", ", StringComparison.Ordinal), slice.LastIndexOf("; ", StringComparison.Ordinal)));
        var clipped = (boundary > Math.Floor(limit * 0.55) ? slice[..(boundary + 1)] : slice).Trim();
        return clipped + "...";
    }

    public static string CompactVideoPromptText(JsonNode? value, int maxLength)
    {
        var raw = Str(value);
        if (raw is null || maxLength <= 0) return "";
        var clean = NormalizePromptWhitespace(raw);
        if (clean.Length <= maxLength) return clean;
        return ClipAtBoundary(clean, maxLength);
    }

    public static string CompactStoryboardAnimationPrompt(JsonNode? value) =>
        CompactVideoPromptText(value, StoryboardAnimationPromptMaxChars);
}
