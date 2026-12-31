using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Content;

public sealed record SelectAppearanceArgs(string SourceNarration, JsonArray Sections, string[] AllowedCharacterNames, string? ActivePersonaName = null);
public sealed record ResolveImagePromptsArgs(JsonArray Prompts, string[] Characters, IReadOnlyDictionary<string, string> CharacterDescriptions, bool IncludeCharacterAppearance, int Limit);
public sealed record ReconcileFrameArgs(JsonObject Frame, string[]? AllowedCharacterNames, string SourceNarration, int? MaxVisibleCharacters);
public sealed record FallbackPlanArgs(string SourceNarration, JsonArray Sections, JsonNode? KeyframeCount, double DurationSeconds, string AspectRatio, string[]? AllowedCharacterNames = null, int? MaxVisibleCharacters = null);
public sealed record SanitizePlanArgs(string SourceNarration, JsonArray Sections, JsonNode? KeyframeCount, double DurationSeconds, string AspectRatio, string[]? AllowedCharacterNames = null, int? MaxVisibleCharacters = null, double? NarrationBeatMaxChars = null);

/// <summary>
/// Pure storyboard appearance/plan reconciliation from snapshot <c>game-storyboards.ts</c>
/// (W8 T8.5-3b-2): character selection/roster sanitize, frame visibility scope,
/// character prompt resolution, fallback plan and plan sanitizer. LLM prompt
/// builders and DB/story storage stay host shell.
/// </summary>
public static class StoryboardPlanCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static JsonArray CloneArr(JsonArray arr) => (JsonArray)JsonNode.Parse(arr.ToJsonString())!;

    static double? ParseNumberText(string text)
    {
        var s = text.TrimStart();
        if (s.Length == 0) return null;
        var idx = 0; var sign = 1;
        if (s[0] == '+' || s[0] == '-') { sign = s[0] == '-' ? -1 : 1; idx = 1; }
        var start = idx;
        while (idx < s.Length && s[idx] >= '0' && s[idx] <= '9') idx++;
        if (idx == start) return null;
        if (!double.TryParse(s[start..idx], NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
        return sign * value;
    }

    static double? NumberOrParsed(JsonNode? value)
    {
        if (value is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
        }
        if (value is null) return ParseNumberText("");
        var s = value switch
        {
            JsonValue sv when sv.TryGetValue<string>(out var str) => str,
            JsonValue bv when bv.TryGetValue<bool>(out var b) => b ? "true" : "false",
            _ => "",
        };
        return ParseNumberText(s);
    }

    static bool TruthyString(JsonNode? node) => !string.IsNullOrEmpty(Str(node));

    static List<string> ParseCharacters(JsonNode? value)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        if (value is JsonArray arr)
        {
            foreach (var item in arr)
            {
                var text = Str(item)?.Trim() ?? "";
                if (text.Length > 0 && seen.Add(text)) list.Add(text);
                if (list.Count >= 8) break;
            }
            return list;
        }
        if (value is JsonValue sv && sv.TryGetValue<string>(out var s))
        {
            foreach (var raw in Regex.Split(s, "[,;\n]"))
            {
                var text = raw.Trim();
                if (text.Length > 0 && seen.Add(text)) list.Add(text);
                if (list.Count >= 8) break;
            }
        }
        return list;
    }

    static bool SourceMentionsCharacter(string sourceNarration, string name)
    {
        var clean = name.Trim();
        if (clean.Length == 0) return false;
        var pattern = "(^|[^\\p{L}\\p{N}])" + Regex.Escape(clean) + "([^\\p{L}\\p{N}]|$)";
        return Regex.IsMatch(sourceNarration, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    static List<string> MentionAliases(string name)
    {
        var normalized = StoryboardCharacterCore.NormalizeAvatarLookupName(name);
        var without = StoryboardCharacterCore.NameLookupWithoutLeadingPrefix(normalized);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        foreach (var alias in new[] { normalized, without })
            if (alias.Length > 0 && seen.Add(alias)) list.Add(alias);
        return list;
    }

    static Dictionary<string, HashSet<string>> MentionAliasOwners(IEnumerable<string> characterNames)
    {
        var owners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var name in characterNames)
        {
            var normalized = StoryboardCharacterCore.NormalizeAvatarLookupName(name);
            if (normalized.Length == 0) continue;
            foreach (var alias in MentionAliases(name))
            {
                if (!owners.TryGetValue(alias, out var set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    owners[alias] = set;
                }
                set.Add(normalized);
            }
        }
        return owners;
    }

    static int NormalizedMentionIndex(string text, string name, Dictionary<string, HashSet<string>> aliasOwners)
    {
        var stripped = Regex.Replace(text, "['\u2019]s\\b", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var normalizedText = " " + StoryboardCharacterCore.NormalizeAvatarLookupName(stripped) + " ";
        if (normalizedText.Trim().Length == 0) return -1;
        var bestIndex = -1;
        var normalizedName = StoryboardCharacterCore.NormalizeAvatarLookupName(name);
        foreach (var normalizedAlias in MentionAliases(name))
        {
            if (normalizedAlias != normalizedName && (!aliasOwners.TryGetValue(normalizedAlias, out var set) || set.Count != 1)) continue;
            if (normalizedAlias.Length < 2) continue;
            var match = Regex.Match(normalizedText, "(?:^| )" + Regex.Escape(normalizedAlias) + "(?= |$)", RegexOptions.CultureInvariant);
            if (!match.Success) continue;
            if (bestIndex < 0 || match.Index < bestIndex) bestIndex = match.Index;
        }
        return bestIndex;
    }

    public static string[] SelectStoryboardAppearanceCharacterNames(SelectAppearanceArgs args)
    {
        var sourceParts = new List<string>();
        if (args.SourceNarration.Length > 0) sourceParts.Add(args.SourceNarration);
        foreach (var node in args.Sections)
            if (node is JsonObject section && !string.IsNullOrEmpty(Str(section["speaker"])))
                sourceParts.Add(Str(section["speaker"])!);
        var sourceText = string.Join("\n", sourceParts);
        var activePersona = StoryboardCharacterCore.NormalizeAvatarLookupName(args.ActivePersonaName ?? "");
        var aliasOwners = MentionAliasOwners(args.AllowedCharacterNames);
        var candidates = args.AllowedCharacterNames
            .Select((name, order) => (
                Name: name,
                Order: order,
                MentionIndex: NormalizedMentionIndex(sourceText, name, aliasOwners),
                IsActivePersona: activePersona.Length > 0 && StoryboardCharacterCore.NormalizeAvatarLookupName(name) == activePersona))
            .Where(c => c.IsActivePersona || c.MentionIndex >= 0)
            .OrderByDescending(c => c.IsActivePersona)
            .ThenBy(c => c.MentionIndex)
            .ThenBy(c => c.Order)
            .Take(16)
            .Select(c => c.Name)
            .ToArray();
        return candidates;
    }

    static List<string> SanitizeCharactersForRoster(JsonNode? value, string[]? allowedCharacterNames, string sourceNarration)
    {
        var characters = ParseCharacters(value);
        if (allowedCharacterNames is null || allowedCharacterNames.Length == 0) return characters;
        var allowed = new HashSet<string>(allowedCharacterNames
            .Select(StoryboardCharacterCore.NormalizeAvatarLookupName)
            .Where(name => name.Length > 0), StringComparer.Ordinal);
        return characters.Where(name =>
        {
            var normalized = StoryboardCharacterCore.NormalizeAvatarLookupName(name);
            return allowed.Contains(normalized) || SourceMentionsCharacter(sourceNarration, name);
        }).ToList();
    }

    static (List<string> Characters, List<string> Omitted) ReconcileCharactersForFrame(
        JsonNode? value, string[]? allowedCharacterNames, string sourceNarration, string frameText, int? maxCharacters)
    {
        var max = Math.Min(16, Math.Max(1, maxCharacters ?? 8));
        var characters = SanitizeCharactersForRoster(value, allowedCharacterNames, sourceNarration);
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddCharacter(string name)
        {
            var normalized = StoryboardCharacterCore.NormalizeAvatarLookupName(name);
            if (normalized.Length == 0 || seen.Contains(normalized) || result.Count >= max) return;
            seen.Add(normalized);
            result.Add(name);
        }
        foreach (var name in characters) AddCharacter(name);
        var aliasOwners = MentionAliasOwners(allowedCharacterNames ?? Array.Empty<string>());
        var mentionedAllowed = (allowedCharacterNames ?? Array.Empty<string>())
            .Select(name => (Name: name, Index: NormalizedMentionIndex(frameText, name, aliasOwners)))
            .Where(entry => entry.Index >= 0)
            .OrderBy(entry => entry.Index)
            .ToList();
        foreach (var (name, _) in mentionedAllowed) AddCharacter(name);
        var selected = new HashSet<string>(result.Select(StoryboardCharacterCore.NormalizeAvatarLookupName), StringComparer.Ordinal);
        var omitted = mentionedAllowed.Select(entry => entry.Name)
            .Where(name => !selected.Contains(StoryboardCharacterCore.NormalizeAvatarLookupName(name))).ToList();
        return (result, omitted);
    }

    static string AppendCharacterScope(string prompt, IReadOnlyList<string> characters, IReadOnlyList<string> omitted)
    {
        var cleanPrompt = prompt.Trim();
        if (characters.Count == 0) return cleanPrompt;
        var basePrompt = Regex.Replace(cleanPrompt, @"\s+Final visibility rule:[\s\S]*\z", "").Trim();
        var guard = "Only depict these named visible characters: " + string.Join(", ", characters) + ".";
        if (omitted.Count > 0)
            guard += " Treat these other named characters as off-screen for this keyframe: " + string.Join(", ", omitted) + ".";
        return (basePrompt + " Final visibility rule: " + guard).Trim();
    }

    static string CharacterPromptIdentity(string name) =>
        Regex.Replace(Regex.Replace(name, @"[-_]+$", ""), @"\s+", " ").Trim();

    static string CompactValue(string? value, double max) =>
        StoryboardSectionsCore.CompactStoryboardTextValue(value, max);

    static string CompactNode(JsonNode? value, double max) =>
        StoryboardSectionsCore.CompactStoryboardText(value, max);

    public static JsonObject ReconcileStoryboardFrameForRendering(ReconcileFrameArgs args)
    {
        var frame = args.Frame;
        var basePrompt = TruthyString(frame["imagePrompt"]) ? Str(frame["imagePrompt"])!
            : TruthyString(frame["mangaPanelPrompt"]) ? Str(frame["mangaPanelPrompt"])!
            : Str(frame["narrationBeat"]) ?? "";
        var frameText = string.Join("\n", new[]
            {
                Str(frame["title"]), Str(frame["imagePrompt"]), Str(frame["mangaPanelPrompt"]), Str(frame["narrationBeat"]),
            }.Where(part => !string.IsNullOrEmpty(part)));
        var (characters, omitted) = ReconcileCharactersForFrame(
            frame.ContainsKey("characters") ? frame["characters"] : null,
            args.AllowedCharacterNames, args.SourceNarration, frameText, args.MaxVisibleCharacters);
        var scopedPrompt = AppendCharacterScope(basePrompt, characters, omitted);
        var rawManga = Str(frame["mangaPanelPrompt"]);
        var scopedMangaPanelPrompt = string.IsNullOrEmpty(rawManga)
            ? scopedPrompt
            : AppendCharacterScope(rawManga!, characters, omitted);
        var output = CloneObj(frame);
        output["imagePrompt"] = scopedPrompt;
        output["mangaPanelPrompt"] = scopedMangaPanelPrompt;
        output["characters"] = new JsonArray(characters.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray());
        output["characterPrompts"] = StoryboardCharacterCore.SanitizeCharacterPrompts(
            frame.ContainsKey("characterPrompts") ? frame["characterPrompts"] : null, characters.ToArray(), StoryboardCharacterCore.NovelAiV5MaxCharacterPrompts);
        return output;
    }

    public static JsonArray ResolveStoryboardCharacterPromptsForImage(ResolveImagePromptsArgs args)
    {
        var result = new JsonArray();
        if (args.Characters.Length == 0 || args.Limit <= 0) return result;
        var promptByName = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var node in args.Prompts)
            if (node is JsonObject entry)
                promptByName[StoryboardCharacterCore.NormalizeAvatarLookupName(Str(entry["name"]) ?? "")] = entry;
        foreach (var name in args.Characters.Take(args.Limit))
        {
            promptByName.TryGetValue(StoryboardCharacterCore.NormalizeAvatarLookupName(name), out var existing);
            var identity = CharacterPromptIdentity(name);
            var appearance = args.IncludeCharacterAppearance
                ? CompactValue(StoryboardCharacterCore.FindCharAvatarFuzzy(name, args.CharacterDescriptions) ?? "", 320)
                : "";
            var existingPrompt = existing is not null && TruthyString(existing["prompt"]) ? Str(existing["prompt"])! : "";
            var basePrompt = existingPrompt.Length > 0 ? existingPrompt : "character, " + identity;
            var prompt = basePrompt + (appearance.Length > 0 ? ", appearance: " + appearance : "");
            var entry = new JsonObject { ["name"] = name, ["prompt"] = prompt };
            if (existing is not null && existing.ContainsKey("negativePrompt"))
                entry["negativePrompt"] = Clone(existing["negativePrompt"]);
            if (existing is not null && existing["position"] is JsonNode pos && pos is not null)
                entry["position"] = Clone(pos);
            result.Add(entry);
        }
        return result;
    }

    static string NormalizeAspectRatio(JsonNode? value, string fallback)
    {
        var text = Str(value);
        return text == "9:16" || text == "16:9" ? text : fallback;
    }

    static string DominantSectionKind(JsonArray sections)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var node in sections)
        {
            if (node is not JsonObject section) continue;
            var kind = Str(section["kind"]) ?? "";
            if (!counts.ContainsKey(kind)) { counts[kind] = 0; order.Add(kind); }
            counts[kind]++;
        }
        var best = ""; var bestCount = 0;
        foreach (var kind in order)
            if (counts[kind] > bestCount) { best = kind; bestCount = counts[kind]; }
        return best;
    }

    static string SectionText(JsonObject section) =>
        StoryboardFallbackCore.FormatStoryboardFallbackSectionText(Str(section["content"]) ?? "", Str(section["speaker"]));

    static int? NormalizeSectionIndex(JsonNode? value, JsonArray sections)
    {
        var parsed = NumberOrParsed(value);
        if (parsed is not double parsedNumber || !double.IsFinite(parsedNumber)) return null;
        var index = (int)Math.Truncate(parsedNumber);
        if (index < 0) return null;
        if (sections.Count == 0) return index;
        var sorted = sections.OfType<JsonObject>()
            .Select(s => s["index"] is JsonValue iv ? (iv.TryGetValue<double>(out var d) ? d : iv.TryGetValue<int>(out var i) ? i : 0) : 0)
            .OrderBy(x => x).ToList();
        if (sorted.Contains(index)) return index;
        if (index <= sorted[0]) return (int)sorted[0];
        if (index >= sorted[^1]) return (int)sorted[^1];
        var best = sorted[0];
        foreach (var candidate in sorted.Skip(1))
            if (Math.Abs(candidate - index) < Math.Abs(best - index)) best = candidate;
        return (int)best;
    }

    static JsonObject BuildFrame(string title, int? startIndex, int? endIndex, string anchorQuote, string anchorKind,
        string beat, string mangaPanelPrompt, string imagePrompt, JsonArray characters, JsonArray characterPrompts, double duration, string aspectRatio) =>
        new()
        {
            ["title"] = title,
            ["sectionStartIndex"] = startIndex is null ? null : JsonValue.Create((double)startIndex.Value),
            ["sectionEndIndex"] = endIndex is null ? null : JsonValue.Create((double)endIndex.Value),
            ["anchorQuote"] = anchorQuote,
            ["anchorKind"] = anchorKind,
            ["narrationBeat"] = beat,
            ["mangaPanelPrompt"] = mangaPanelPrompt,
            ["imagePrompt"] = imagePrompt,
            ["videoPrompt"] = "",
            ["characters"] = characters,
            ["characterPrompts"] = characterPrompts,
            ["continuityNotes"] = "",
            ["cameraMotion"] = "",
            ["transitionHint"] = "",
            ["durationSeconds"] = duration,
            ["aspectRatio"] = aspectRatio,
        };

    public static JsonObject FallbackStoryboardPlan(FallbackPlanArgs args)
    {
        var cleanNarration = CompactValue(args.SourceNarration, 2000);
        var frameCount = StoryboardSectionsCore.NormalizeStoryboardKeyframeCount(args.KeyframeCount);
        var sentences = Regex.Split(cleanNarration, @"(?<=[.!?])\s+").Where(s => s.Length > 0).ToList();
        var chunks = new List<(string Text, JsonArray Sections, int? First, int? Last)>();
        for (var index = 0; index < frameCount; index++)
        {
            if (args.Sections.Count > 0)
            {
                var startPosition = (int)Math.Floor((double)index * args.Sections.Count / frameCount);
                var endPosition = Math.Max(startPosition, (int)Math.Floor((double)(index + 1) * args.Sections.Count / frameCount) - 1);
                var chosen = new JsonArray();
                for (var at = startPosition; at <= endPosition && at < args.Sections.Count; at++)
                    if (args.Sections[at] is JsonObject section) chosen.Add(CloneObj(section));
                var text = string.Join(" ", chosen.OfType<JsonObject>().Select(SectionText));
                if (text.Length == 0) text = cleanNarration;
                int? first = chosen.Count > 0 && chosen[0] is JsonObject f && f["index"] is JsonValue fv && fv.TryGetValue<double>(out var fi) ? (int)fi : null;
                int? last = chosen.Count > 0 && chosen[^1] is JsonObject l && l["index"] is JsonValue lv && lv.TryGetValue<double>(out var li) ? (int)li : null;
                chunks.Add((text, chosen, first, last));
            }
            else
            {
                var picked = string.Join(" ", sentences.Where((_, sentenceIndex) => sentenceIndex % frameCount == index));
                chunks.Add((picked.Length > 0 ? picked : cleanNarration, new JsonArray(), null, null));
            }
        }
        var keyframes = new JsonArray();
        for (var index = 0; index < chunks.Count; index++)
        {
            var chunk = chunks[index];
            var beat = StoryboardFallbackCore.CompactStoryboardFallbackBeat(JsonValue.Create(chunk.Text));
            var title = "Keyframe " + (index + 1);
            var imagePrompt = "Manga illustration keyframe, cinematic anime panel, expressive character acting, detailed environment, dramatic lighting. " + beat;
            var frameText = string.Join("\n", new[] { title, imagePrompt, beat });
            var (characters, omitted) = ReconcileCharactersForFrame(new JsonArray(), args.AllowedCharacterNames, args.SourceNarration, frameText, args.MaxVisibleCharacters);
            var scopedImagePrompt = AppendCharacterScope(imagePrompt, characters, omitted);
            keyframes.Add(BuildFrame(
                title, chunk.First, chunk.Last,
                CompactValue(string.Join(" ", chunk.Sections.OfType<JsonObject>().Select(SectionText)), 220),
                DominantSectionKind(chunk.Sections),
                beat, scopedImagePrompt, scopedImagePrompt,
                new JsonArray(characters.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
                new JsonArray(), args.DurationSeconds, args.AspectRatio));
        }
        var firstSentence = sentences.Count > 0 ? sentences[0] : "Turn storyboard";
        var planTitle = CompactValue(firstSentence, 120);
        if (planTitle.Length == 0) planTitle = "Turn storyboard";
        return new JsonObject { ["title"] = planTitle, ["summary"] = cleanNarration, ["keyframes"] = keyframes };
    }

    public static JsonObject SanitizeStoryboardPlan(JsonNode? raw, SanitizePlanArgs args)
    {
        var root = raw as JsonObject ?? new JsonObject();
        var rawKeyframes = root["keyframes"] as JsonArray ?? new JsonArray();
        var fallback = FallbackStoryboardPlan(new FallbackPlanArgs(
            args.SourceNarration, args.Sections, args.KeyframeCount, args.DurationSeconds, args.AspectRatio,
            args.AllowedCharacterNames, args.MaxVisibleCharacters));
        var fallbackFrames = (JsonArray)fallback["keyframes"]!;
        var keyframeCount = StoryboardSectionsCore.NormalizeStoryboardKeyframeCount(args.KeyframeCount);
        var frames = new List<JsonObject>();
        for (var index = 0; index < rawKeyframes.Count; index++)
        {
            var frame = rawKeyframes[index] as JsonObject ?? new JsonObject();
            var fallbackFrame = index < fallbackFrames.Count ? fallbackFrames[index] as JsonObject
                : fallbackFrames.Count > 0 ? fallbackFrames[0] as JsonObject : null;
            var beat = args.NarrationBeatMaxChars is double maxBeat && maxBeat != 0
                ? CompactNode(frame.ContainsKey("narrationBeat") ? frame["narrationBeat"] : null, maxBeat)
                : StoryboardCharacterCore.CompactStoryboardAnimationPrompt(frame.ContainsKey("narrationBeat") ? frame["narrationBeat"] : null);
            var manga = CompactNode(frame.ContainsKey("mangaPanelPrompt") ? frame["mangaPanelPrompt"] : null, 5000);
            var image = CompactNode(frame.ContainsKey("imagePrompt") ? frame["imagePrompt"] : null, 6500);
            if (image.Length == 0) image = manga.Length > 0 ? manga : beat;
            if (beat.Length == 0 && image.Length == 0) continue;
            var startIndex = NormalizeSectionIndex(frame.ContainsKey("sectionStartIndex") ? frame["sectionStartIndex"] : null, args.Sections);
            var endIndex = NormalizeSectionIndex(frame.ContainsKey("sectionEndIndex") ? frame["sectionEndIndex"] : null, args.Sections);
            if (startIndex is null && endIndex is not null) startIndex = endIndex;
            if (endIndex is null && startIndex is not null) endIndex = startIndex;
            if (startIndex is null && fallbackFrame is not null && fallbackFrame["sectionStartIndex"] is JsonValue fs && fs.TryGetValue<double>(out var fsd)) startIndex = (int)fsd;
            if (endIndex is null && fallbackFrame is not null && fallbackFrame["sectionEndIndex"] is JsonValue fe && fe.TryGetValue<double>(out var fed)) endIndex = (int)fed;
            if (startIndex is not null && endIndex is not null && endIndex < startIndex)
                (startIndex, endIndex) = (endIndex, startIndex);
            var covered = StoryboardSectionsCore.StoryboardSectionsForRange(args.Sections, startIndex, endIndex);
            var anchorKind = NormalizeAnchorKind(frame.ContainsKey("anchorKind") ? frame["anchorKind"] : null);
            if (anchorKind.Length == 0) anchorKind = DominantSectionKind(covered);
            if (anchorKind.Length == 0 && fallbackFrame is not null) anchorKind = Str(fallbackFrame["anchorKind"]) ?? "";
            var anchorQuote = CompactNode(frame.ContainsKey("anchorQuote") ? frame["anchorQuote"] : null, 300);
            if (anchorQuote.Length == 0)
                anchorQuote = CompactValue(string.Join(" ", covered.OfType<JsonObject>().Select(SectionText)), 220);
            if (anchorQuote.Length == 0 && fallbackFrame is not null) anchorQuote = Str(fallbackFrame["anchorQuote"]) ?? "";
            var title = CompactNode(frame.ContainsKey("title") ? frame["title"] : null, 120);
            if (title.Length == 0) title = "Keyframe " + (index + 1);
            var frameText = string.Join("\n", new[] { title, image, manga, beat }.Where(part => part.Length > 0));
            var (characters, omitted) = ReconcileCharactersForFrame(
                frame.ContainsKey("characters") ? frame["characters"] : null,
                args.AllowedCharacterNames, args.SourceNarration, frameText, args.MaxVisibleCharacters);
            var scopedImage = AppendCharacterScope(image, characters, omitted);
            var characterPrompts = StoryboardCharacterCore.SanitizeCharacterPrompts(
                frame.ContainsKey("characterPrompts") ? frame["characterPrompts"] : null,
                characters.ToArray(), StoryboardCharacterCore.NovelAiV5MaxCharacterPrompts);
            frames.Add(BuildFrame(
                title, startIndex, endIndex, anchorQuote, anchorKind, beat,
                manga.Length > 0 ? manga : scopedImage, scopedImage,
                new JsonArray(characters.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
                characterPrompts,
                StoryboardSectionsCore.NormalizeStoryboardDuration(frame.ContainsKey("durationSeconds") ? frame["durationSeconds"] : null, args.DurationSeconds),
                NormalizeAspectRatio(frame.ContainsKey("aspectRatio") ? frame["aspectRatio"] : null, args.AspectRatio)));
        }
        frames = frames.Take(keyframeCount).ToList();
        if (frames.Count < 1) return fallback;
        var planTitle = CompactNode(root.ContainsKey("title") ? root["title"] : null, 160);
        if (planTitle.Length == 0) planTitle = Str(fallback["title"]) ?? "";
        var planSummary = CompactNode(root.ContainsKey("summary") ? root["summary"] : null, 2000);
        if (planSummary.Length == 0) planSummary = Str(fallback["summary"]) ?? "";
        return new JsonObject
        {
            ["title"] = planTitle,
            ["summary"] = planSummary,
            ["keyframes"] = new JsonArray(frames.Select(f => (JsonNode?)f).ToArray()),
        };
    }

    static string NormalizeAnchorKind(JsonNode? value)
    {
        var text = Str(value);
        if (text is null) return "";
        var normalized = text.Trim().ToLowerInvariant();
        return normalized is "narration" or "dialogue" or "readable" or "system" or "user" or "assistant" ? normalized : "";
    }
}
