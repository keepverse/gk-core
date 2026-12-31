using System.Text.Json.Nodes;
using FusionRpg.Core.Actions;

namespace FusionRpg.Core.Knowledge;

/// <summary>
/// Structured parts of snapshot <c>shared/features/ext/knowledge/clue.ts</c>
/// (W8 T8.2g-2, U3): clue rule reading from authored story metadata and knowledge
/// ledger branch remap. D11: prose <c>[knowledge:]</c>/<c>[clue:]</c> tag readers,
/// redactor and stream filter are NOT ported (host/clean-fork transport).
/// </summary>
public static class ClueRules
{
    static readonly IReadOnlyDictionary<string, string> FactSources = new Dictionary<string, string>
    {
        ["story"] = "story", ["studioFacts"] = "studioFacts", ["settingEvidence"] = "settingEvidence",
        ["prose"] = "prose", ["worldgen"] = "worldgen",
    };

    static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string? AsFactSource(JsonNode? node)
    {
        var value = Str(node);
        return value is not null && FactSources.ContainsKey(value) ? value : null;
    }

    static string JsString(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return FusionRpg.Core.Hashing.JsJson.NumberToString(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }

    /// <summary>Read basic ClueRules from authored story metadata (never from a reply tag or tool).</summary>
    public static IReadOnlyList<ClueRule> ReadClueRules(JsonObject? meta)
    {
        var story = meta?["gameStory"] as JsonObject;
        if (story?["clueRules"] is not JsonArray raw) return Array.Empty<ClueRule>();
        var rules = new List<ClueRule>();
        foreach (var entry in raw)
        {
            if (entry is not JsonObject record) continue;
            var id = (Str(record["id"]) ?? "").Trim();
            if (id.Length == 0) continue;
            var requires = new List<ClueRuleRequirement>();
            if (record["requires"] is JsonArray reqArray)
            {
                foreach (var requirement in reqArray)
                {
                    if (requirement is not JsonObject req) continue;
                    var holderId = (Str(req["holderId"]) ?? "").Trim();
                    var factId = (Str(req["factId"]) ?? "").Trim();
                    if (holderId.Length == 0 || factId.Length == 0) continue;
                    List<string>? via = null;
                    if (req["via"] is JsonArray viaArray)
                    {
                        var values = viaArray.Select(JsString).Where(v => KnowledgeCore.ViasList.Contains(v)).ToList();
                        if (values.Count > 0) via = values;
                    }
                    var stanceRaw = Str(req["stance"]);
                    var stance = stanceRaw is not null && KnowledgeCore.StancesList.Contains(stanceRaw) ? stanceRaw : null;
                    var reqItem = new ClueRuleRequirement
                    {
                        HolderId = holderId,
                        FactId = factId,
                        FactSource = AsFactSource(req["factSource"]),
                        Via = via,
                        Stance = stance,
                    };
                    requires.Add(reqItem);
                }
            }
            var yields = new List<ClueRuleYield>();
            if (record["yields"] is JsonArray yieldArray)
            {
                foreach (var yieldItem in yieldArray)
                {
                    if (yieldItem is not JsonObject y) continue;
                    var factId = (Str(y["factId"]) ?? "").Trim();
                    if (factId.Length == 0) continue;
                    var stanceRaw = Str(y["stance"]);
                    var holderId = (Str(y["holderId"]) ?? "").Trim();
                    yields.Add(new ClueRuleYield
                    {
                        FactId = factId,
                        FactSource = AsFactSource(y["factSource"]),
                        Stance = stanceRaw is "knows" or "believes" ? stanceRaw : null,
                        HolderId = holderId.Length > 0 ? holderId : null,
                    });
                }
            }
            if (requires.Count > 0 && yields.Count > 0)
                rules.Add(new ClueRule { Id = id, Requires = requires, Yields = yields });
        }
        return rules;
    }

    public static KnowledgeEntry? RemapKnowledgeEntry(
        KnowledgeEntry entry,
        IReadOnlyDictionary<string, string> messageIdMap,
        IReadOnlyDictionary<string, long> swipeIndexMap)
    {
        var anchorMessageId = entry.Anchor is not null ? entry.Anchor.MessageId : entry.SourceRef?.MessageId;
        var anchorSwipe = entry.Anchor is not null ? entry.Anchor.SwipeIndex : entry.SourceRef?.SwipeIndex ?? 0;
        var nextMessageId = anchorMessageId;
        if (!string.IsNullOrEmpty(anchorMessageId) && messageIdMap.Count > 0)
        {
            if (!messageIdMap.TryGetValue(anchorMessageId!, out var mapped) || string.IsNullOrEmpty(mapped))
                return null;
            nextMessageId = mapped;
        }
        var nextSwipe = anchorSwipe;
        if (!string.IsNullOrEmpty(anchorMessageId)
            && swipeIndexMap.TryGetValue($"{anchorMessageId}:{anchorSwipe}", out var sw))
            nextSwipe = sw;

        var eventId = entry.EventId;
        if (!string.IsNullOrEmpty(anchorMessageId))
        {
            var oldPrefix = $"{anchorMessageId}:{anchorSwipe}:";
            if (eventId.StartsWith(oldPrefix, StringComparison.Ordinal))
                eventId = $"{nextMessageId}:{nextSwipe}:{eventId[oldPrefix.Length..]}";
        }
        var next = entry.Clone();
        next.EventId = eventId;
        if (!string.IsNullOrEmpty(nextMessageId))
        {
            next.Anchor = new KnowledgeAnchor(nextMessageId!, nextSwipe);
            next.SourceRef.MessageId = nextMessageId!;
            next.SourceRef.SwipeIndex = nextSwipe;
        }
        return next;
    }

    public static IReadOnlyList<KnowledgeEntry> RemapKnowledgeEntries(
        IReadOnlyList<KnowledgeEntry> entries,
        IReadOnlyDictionary<string, string> messageIdMap,
        IReadOnlyDictionary<string, long> swipeIndexMap)
    {
        var output = new List<KnowledgeEntry>();
        foreach (var entry in entries)
        {
            var remapped = RemapKnowledgeEntry(entry, messageIdMap, swipeIndexMap);
            if (remapped is not null) output.Add(remapped);
        }
        return output;
    }
}
