using System.Text.Json.Nodes;

namespace FusionRpg.Core.Knowledge;

public sealed record LegacyPlayerFactsResult(IReadOnlySet<string> Keys, IReadOnlySet<string> Ambiguous);

/// <summary>
/// Pre-S1 saves can hold both definitions and per-holder notes (snapshot
/// <c>ext/action-facts.ts</c>, W8 T8.2f-1). A private definition remains private
/// even when another metadata list repeats the same reference.
/// </summary>
public static class LegacyPlayerFacts
{
    static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static bool IsTrue(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static LegacyPlayerFactsResult FromMeta(JsonObject? meta)
    {
        meta ??= new JsonObject();
        var sources = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var hidden = new HashSet<string>(StringComparer.Ordinal);

        void Read(JsonNode? rowsNode, string defaultSource, bool useFactId = false, bool fixedSource = false)
        {
            if (rowsNode is not JsonArray rows) return;
            foreach (var item in rows)
            {
                if (item is not JsonObject row) continue;
                var id = Str(useFactId ? row["factId"] : row["id"]);
                if (string.IsNullOrEmpty(id)) continue;
                var declaredNode = row.TryGetPropertyValue("factSource", out var fs) && fs is not null ? fs : row["source"];
                var declared = Str(declaredNode);
                var source = !fixedSource && declared is not null ? declared : defaultSource;
                if (IsTrue(row["secret"]) || IsTrue(row["hidden"]) || IsTrue(row["private"]) || IsTrue(row["gmOnly"])
                    || Str(row["visibility"]) == "secret")
                {
                    hidden.Add(source + ":" + id);
                    continue;
                }
                var holder = row["holderId"];
                if (holder is not null && Str(holder) != "pc") continue;
                if (Str(row["stance"]) == "denies") continue;
                if (!sources.TryGetValue(id!, out var known))
                {
                    known = new HashSet<string>(StringComparer.Ordinal);
                    sources[id!] = known;
                }
                known.Add(source);
            }
        }

        Read(meta["gameStudioFacts"], "studioFacts", false, true);
        if (meta["gameStory"] is JsonObject story) Read(story["knowledge"], "story", false, true);
        Read(meta["gameKnownFacts"], "prose");
        Read(meta["gameKnowledgeEntries"], "studioFacts", true);

        var keys = new HashSet<string>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in sources)
        {
            var visible = pair.Value.Where(source => !hidden.Contains(source + ":" + pair.Key)).ToList();
            foreach (var source in visible) keys.Add(source + ":" + pair.Key);
            if (visible.Count == 1) keys.Add(pair.Key);
            if (visible.Count > 1) ambiguous.Add(pair.Key);
        }
        return new LegacyPlayerFactsResult(keys, ambiguous);
    }
}
