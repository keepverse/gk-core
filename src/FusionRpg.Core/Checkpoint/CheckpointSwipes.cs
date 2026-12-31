using System.Text.Json.Nodes;

namespace FusionRpg.Core.Checkpoint;

public sealed record CapturedSwipe(string MessageId, long SwipeIndex);

public sealed record SoleSwipeAnchor(string MessageId, string SwipeId);

public sealed record SwipeTurn(string? Id, double? Swipe = null);

/// <summary>
/// Pure swipe-selection helpers from snapshot <c>ext/checkpoint-swipe.ts</c> (W8 T8.2d-1).
/// A swipe is a branch of the reply; restoring a checkpoint puts the same active telling
/// back on screen without replaying swipe side effects. DB anchor capture/restore stays
/// in the storage adapter.
/// </summary>
public static class CheckpointSwipes
{
    public const string SwipeSelectionField = "gameSwipeSelection";
    public const string SoleSwipeAnchorsField = "gameSoleSwipeAnchors";
    public const string DeletedSwipeMessagesField = "gameDeletedSwipeMessages";

    static bool TryInteger(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        if (v.TryGetValue<double>(out var d) && double.IsFinite(d) && Math.Floor(d) == d)
        {
            value = (long)d;
            return true;
        }
        return false;
    }

    public static IReadOnlyList<CapturedSwipe> ReadSelection(JsonNode? value)
    {
        if (value is not JsonArray array) return Array.Empty<CapturedSwipe>();
        var output = new List<CapturedSwipe>();
        foreach (var entry in array)
        {
            if (entry is not JsonObject row) continue;
            if (row["messageId"] is not JsonValue mv || !mv.TryGetValue<string>(out var messageId) || messageId.Length == 0) continue;
            if (!TryInteger(row["swipeIndex"], out var index) || index < 0) continue;
            output.Add(new CapturedSwipe(messageId, index));
        }
        return output;
    }

    public static IReadOnlyList<SoleSwipeAnchor> ReadSoleSwipeAnchors(JsonNode? value)
    {
        if (value is not JsonArray array) return Array.Empty<SoleSwipeAnchor>();
        var output = new List<SoleSwipeAnchor>();
        foreach (var entry in array)
        {
            if (entry is not JsonObject row) continue;
            if (row["messageId"] is not JsonValue mv || !mv.TryGetValue<string>(out var messageId) || messageId.Length == 0) continue;
            if (row["swipeId"] is not JsonValue sv || !sv.TryGetValue<string>(out var swipeId) || swipeId.Length == 0) continue;
            output.Add(new SoleSwipeAnchor(messageId, swipeId));
        }
        return output;
    }

    /// <summary>Effective path turns captured by reference; only real message ids kept.</summary>
    public static JsonObject CaptureSwipeSelection(IReadOnlyList<SwipeTurn> turns)
    {
        var selection = new JsonArray();
        foreach (var turn in turns)
        {
            if (string.IsNullOrEmpty(turn.Id)) continue;
            long swipeIndex = 0;
            if (turn.Swipe is double swipe && double.IsFinite(swipe) && Math.Floor(swipe) == swipe && swipe >= 0)
                swipeIndex = (long)swipe;
            selection.Add(new JsonObject { ["messageId"] = turn.Id, ["swipeIndex"] = swipeIndex });
        }
        return selection.Count > 0
            ? new JsonObject { [SwipeSelectionField] = selection }
            : new JsonObject();
    }

    /// <summary>Keep captured telling indexes aligned when a swipe is deleted after the save.</summary>
    public static IReadOnlyList<CapturedSwipe>? ShiftSwipeSelection(JsonNode? value, string removedMessageId, long removedIndex)
    {
        if (value is not JsonArray) return null;
        var output = new List<CapturedSwipe>();
        foreach (var entry in ReadSelection(value))
        {
            if (entry.MessageId != removedMessageId) { output.Add(entry); continue; }
            if (entry.SwipeIndex == removedIndex) continue;
            output.Add(entry.SwipeIndex > removedIndex
                ? entry with { SwipeIndex = entry.SwipeIndex - 1 }
                : entry);
        }
        return output;
    }

    /// <summary>Remember that a swipe of this message disappeared after the checkpoint saved.</summary>
    public static JsonObject? RecordSwipeDeletion(JsonNode? value, string messageId)
    {
        if (string.IsNullOrEmpty(messageId) || value is not JsonObject record) return null;
        var previous = new List<string>();
        if (record[DeletedSwipeMessagesField] is JsonArray array)
        {
            foreach (var entry in array)
                if (entry is JsonValue ev && ev.TryGetValue<string>(out var s) && s.Length > 0)
                    previous.Add(s);
        }
        if (previous.Contains(messageId)) return null;
        previous.Add(messageId);
        var deleted = new JsonArray();
        foreach (var id in previous) deleted.Add(id);
        return new JsonObject { [DeletedSwipeMessagesField] = deleted };
    }
}
