using System.Text.Json.Nodes;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.Time;

namespace FusionRpg.Core.Checkpoint;

/// <summary>
/// Pure extension hooks of checkpoint restore from snapshot <c>ext/checkpoint-extensions.ts</c>
/// (W8 T8.2f-1, non-intimacy part). OW7: restore changes branch life so in-flight GM results
/// for the old branch are rejected and the action head moves. Intimacy rating/instance hooks
/// stay MOD-private (RO6).
/// </summary>
public static class CheckpointExtensions
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static double JsTruncNumber(JsonNode? node)
    {
        var value = JsJson.Number(node);
        return double.IsNaN(value) ? 0 : Math.Truncate(value);
    }

    public static void RestoreBranchLife(string chatId, JsonObject current, JsonObject patch)
    {
        var currentSim = current["gameSim"] as JsonObject;
        var nextBranchLife = Math.Max(0, JsTruncNumber(currentSim?["branchLife"])) + 1;

        if (CheckpointMetadata.IsExtensionEnabled(patch, "SIM2") && patch["gameSim"] is null)
        {
            patch["gameSim"] = new JsonObject
            {
                ["version"] = 1,
                ["serial"] = 0,
                ["revision"] = 0,
                ["appliedMinute"] = GameClock.GameTimeMinutesFromMeta(patch),
            };
        }

        if (patch["gameSim"] is JsonObject sim)
        {
            var restoredSim = JsonNode.Parse(sim.ToJsonString())!.AsObject();
            restoredSim["branchLife"] = nextBranchLife;
            restoredSim["head"] = "";
            // { ...current, ...patch, gameSim: restoredSim }
            var merged = JsonNode.Parse(current.ToJsonString())!.AsObject();
            foreach (var pair in patch)
                merged[pair.Key] = Clone(pair.Value);
            merged["gameSim"] = Clone(restoredSim);
            restoredSim["head"] = ActionQuoteCore.ActionHeadForMeta(chatId, merged);
            patch["gameSim"] = restoredSim;
        }

        if (patch["gameNarrationPending"] is JsonObject pending)
        {
            var next = JsonNode.Parse(pending.ToJsonString())!.AsObject();
            next["branchLife"] = nextBranchLife;
            patch["gameNarrationPending"] = next;
        }
    }
}
