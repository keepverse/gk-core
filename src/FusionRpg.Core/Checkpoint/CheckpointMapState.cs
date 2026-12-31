using System.Text.Json.Nodes;

namespace FusionRpg.Core.Checkpoint;

/// <summary>
/// Studio opening-milestone map restore (snapshot <c>ext/checkpoint-map-state.ts</c>,
/// W8 T8.2d-1). The opening map lives in one non-captured metadata key so checkpoint
/// payload bytes and legacy captures stay unchanged.
/// </summary>
public static class CheckpointMapState
{
    public const string OpeningMapKey = "gameOpeningMap";

    static readonly string[] MapKeys = { "gameMap", "gameMaps", "activeGameMapId", "gameInitialMapFallback" };

    public static JsonObject? CaptureOpeningMap(JsonObject meta)
    {
        var saved = new JsonObject();
        foreach (var key in MapKeys)
            if (meta.TryGetPropertyValue(key, out var value))
                saved[key] = JsonRecord.Clone(value);
        return saved.Count > 0 ? saved : null;
    }

    public static JsonObject OpeningMapMetadataPatch(JsonObject meta)
    {
        var saved = CaptureOpeningMap(meta);
        return saved is null ? new JsonObject() : new JsonObject { [OpeningMapKey] = saved };
    }

    public static bool IsOpeningCheckpoint(string? label, string? messageId) =>
        messageId == "" && label == "SIM2 · WorldEpoch";

    public static JsonObject CheckpointOpeningMapRestorePatch(string? label, string? messageId, JsonObject current)
    {
        if (!IsOpeningCheckpoint(label, messageId)) return new JsonObject();
        if (current[OpeningMapKey] is not JsonObject saved) return new JsonObject();
        var patch = new JsonObject();
        foreach (var key in MapKeys)
            if (saved.TryGetPropertyValue(key, out var value))
                patch[key] = JsonRecord.Clone(value);
        return patch;
    }
}
