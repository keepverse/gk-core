using System.Text.Json.Nodes;

namespace FusionRpg.Core.Checkpoint;

public sealed record SceneMessage(string? Id, string? Role, string? Content, JsonNode? Extra = null);

/// <summary>
/// Opening milestone restore boundary (snapshot <c>ext/checkpoint-opening-scene.ts</c>,
/// W8 T8.2d-1, pure half). The opening checkpoint was saved before the first reply; a load
/// includes the opening narration the game already showed while keeping later turns hidden.
/// </summary>
public static class CheckpointOpeningScene
{
    static JsonObject? ExtraOf(JsonNode? value)
    {
        if (value is JsonValue v && v.TryGetValue<string>(out var text))
        {
            try
            {
                return JsonNode.Parse(text) as JsonObject;
            }
            catch
            {
                return null;
            }
        }
        return value as JsonObject;
    }

    /// <summary>The first Game Master reply the player sees (assistant or narrator, visible and non-empty).</summary>
    public static string? OpeningSceneMessageId(IReadOnlyList<SceneMessage> messages)
    {
        foreach (var message in messages)
        {
            if (message.Role != "assistant" && message.Role != "narrator") continue;
            if (string.IsNullOrEmpty(message.Id)) continue;
            if (message.Content is null || message.Content.Trim().Length == 0) continue;
            var extra = ExtraOf(message.Extra) ?? new JsonObject();
            if (extra["hiddenFromUser"] is JsonValue hv && hv.TryGetValue<bool>(out var hidden) && hidden) continue;
            if (extra["commandOnly"] is JsonValue cv && cv.TryGetValue<bool>(out var commandOnly) && commandOnly) continue;
            return message.Id;
        }
        return null;
    }

    /// <summary>
    /// The restore boundary a load puts on its marker: only the opening milestone gains the
    /// opening scene it was saved before; every other checkpoint keeps its captured boundary.
    /// </summary>
    public static JsonNode? OpeningCheckpointRestoreThrough(string? label, string? messageId, JsonNode? through, IReadOnlyList<SceneMessage> messages)
    {
        if (!CheckpointMapState.IsOpeningCheckpoint(label, messageId) || through is not null) return through;
        var opening = OpeningSceneMessageId(messages);
        return opening is null ? through : JsonValue.Create(opening);
    }
}
