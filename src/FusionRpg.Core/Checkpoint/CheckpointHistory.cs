using System.Text.Json.Nodes;

namespace FusionRpg.Core.Checkpoint;

/// <summary>Chat turn row as seen by the checkpoint path walk (id, role, extra metadata).</summary>
public sealed record CheckpointTurnRow(string Id, string Role, JsonNode? Extra = null);

/// <summary>
/// Snapshot <c>shared/features/ext/checkpoint-path.ts</c> (W8 T8.2d-1). Restores append a
/// system message; walking backwards to the saved tail keeps earlier restore points on
/// that path and drops the discarded future, while the transcript stays editable.
/// Legacy markers without <c>gameRestoreThrough</c> keep their original behaviour.
/// </summary>
public static class CheckpointPath
{
    public static IReadOnlyList<T> GameCheckpointPath<T>(
        IReadOnlyList<T> rows,
        Func<T, string> id,
        Func<T, string> role,
        Func<T, JsonNode?> extra)
    {
        List<T>? path = null;
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var row = rows[i];
            if (role(row) != "system")
            {
                path?.Add(row);
                continue;
            }
            var meta = JsonRecord.Parse(extra(row));
            var anchor = meta["gameStateAnchor"] is JsonValue av && av.TryGetValue<string>(out var anchorText) ? anchorText : null;
            if (anchor != "checkpoint_restore" || !meta.ContainsKey("gameRestoreThrough"))
            {
                path?.Add(row);
                continue;
            }
            if (path is null)
            {
                path = new List<T>();
                for (var j = rows.Count - 1; j > i; j--) path.Add(rows[j]);
            }
            path.Add(row);
            // Only follow an earlier row of this chat. An empty/deleted source cannot
            // justify including the discarded future. Every iteration moves backwards.
            var through = meta["gameRestoreThrough"] is JsonValue tv && tv.TryGetValue<string>(out var text) ? text : null;
            while (i > 0 && (through is null || id(rows[i - 1]) != through)) i--;
        }
        if (path is null) return rows;
        path.Reverse();
        return path;
    }

    public static IReadOnlyList<CheckpointTurnRow> GameHistory(IReadOnlyList<CheckpointTurnRow> rows) =>
        GameCheckpointPath(rows, r => r.Id, r => r.Role, r => r.Extra);
}
