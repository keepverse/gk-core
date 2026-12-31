using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Pinned-content loading, ported from blueprint `world-sim-engine/src/content.ts`:
/// refs are read through the content port and keyed `kind:id`, all-or-refuse —
/// a provider never ticks against a partially pinned content set.
/// </summary>
public static class SimulationContent
{
    public const string KeySeparator = ":";

    public static string ContentRefKey(ContentRef contentRef) => contentRef.Kind + KeySeparator + contentRef.Id;

    public static async Task<ReadResult<IReadOnlyDictionary<string, JsonNode?>>> LoadPinnedContentAsync(
        SimulationContentPort? content, IReadOnlyList<ContentRef> contentRefs)
    {
        var pinned = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        if (contentRefs.Count == 0) return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Success(pinned);
        if (content is null)
        {
            return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Refused(new Refusal(
                "content_unavailable",
                "Simulation content refs were supplied but no content port is configured"));
        }

        foreach (var contentRef in contentRefs)
        {
            var key = ContentRefKey(contentRef);
            if (pinned.ContainsKey(key)) continue;
            var loaded = await content.ReadContentAsync(contentRef);
            if (!loaded.Ok)
                return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Refused(loaded.Refusal!);
            pinned[key] = loaded.Value is null ? null : CanonicalJson.DeepClone(loaded.Value);
        }
        return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Success(pinned);
    }
}
