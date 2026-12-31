using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Pinned-content loading, ported 1:1 from blueprint
/// `world-sim-engine/src/content.ts`: refs are validated, conflicting
/// duplicates (same key, different version/digest) refuse by name, reads run
/// in sorted key order, and port failures refuse closed — providers never
/// tick against a partially pinned content set.
/// </summary>
public static class SimulationContent
{
    public const string KeySeparator = ":";

    public static string ContentRefKey(ContentRef contentRef) => contentRef.Kind + KeySeparator + contentRef.Id;

    static Refusal? ValidateRef(ContentRef? contentRef)
    {
        if (contentRef is null)
            return new Refusal("invalid_content_ref", "content ref must be an object");
        if (string.IsNullOrWhiteSpace(contentRef.Kind))
            return new Refusal("invalid_content_ref", "content ref kind must be a non-empty string");
        if (string.IsNullOrWhiteSpace(contentRef.Id))
            return new Refusal("invalid_content_ref", "content ref id must be a non-empty string");
        if (string.IsNullOrWhiteSpace(contentRef.Version))
            return new Refusal("invalid_content_ref", "content ref version must be a non-empty string");
        if (contentRef.Digest is not null && string.IsNullOrWhiteSpace(contentRef.Digest))
            return new Refusal("invalid_content_ref", "content ref digest must be a non-empty string when provided");
        return null;
    }

    public static async Task<ReadResult<IReadOnlyDictionary<string, JsonNode?>>> LoadPinnedContentAsync(
        SimulationContentPort? content, IReadOnlyList<ContentRef> contentRefs)
    {
        var pinned = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        if (contentRefs is null || contentRefs.Count == 0)
            return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Success(pinned);
        if (content is null)
        {
            return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Refused(new Refusal(
                "content_port_missing",
                "contentRefs were configured but no SimulationContentPort was injected"));
        }

        var byKey = new Dictionary<string, ContentRef>(StringComparer.Ordinal);
        foreach (var contentRef in contentRefs)
        {
            if (ValidateRef(contentRef) is { } issue)
                return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Refused(issue);
            var key = ContentRefKey(contentRef);
            if (byKey.TryGetValue(key, out var existing))
            {
                if (existing.Version != contentRef.Version || existing.Digest != contentRef.Digest)
                {
                    var versions = new JsonArray { JsonValue.Create(existing.Version), JsonValue.Create(contentRef.Version) };
                    return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Refused(new Refusal(
                        "duplicate_content_ref",
                        $"Conflicting content refs resolve to the same key \"{key}\"",
                        new Dictionary<string, JsonNode?>
                        {
                            ["key"] = JsonValue.Create(key),
                            ["versions"] = versions,
                        }));
                }
                continue;
            }
            byKey[key] = contentRef;
        }

        foreach (var key in byKey.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var contentRef = byKey[key];
            ReadResult<JsonNode?> read;
            try
            {
                read = await content.ReadContentAsync(contentRef);
            }
            catch (Exception ex)
            {
                return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Refused(new Refusal(
                    "content_read_failed",
                    $"Reading content \"{key}\" failed: {ex.Message}",
                    new Dictionary<string, JsonNode?> { ["key"] = JsonValue.Create(key) }));
            }
            if (!read.Ok)
                return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Refused(read.Refusal!);
            if (read.Value is not null && !SimulationSnapshotKind.IsJsonValue(read.Value))
            {
                return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Refused(new Refusal(
                    "invalid_content_value",
                    $"Content \"{key}\" is not a JSON value",
                    new Dictionary<string, JsonNode?> { ["key"] = JsonValue.Create(key) }));
            }
            pinned[key] = read.Value is null ? null : CanonicalJson.DeepClone(read.Value);
        }
        return ReadResult<IReadOnlyDictionary<string, JsonNode?>>.Success(pinned);
    }
}
