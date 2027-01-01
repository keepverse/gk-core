using System.Text.Json.Nodes;

namespace FusionRpg.Core.Characters;

/// <summary>
/// Starting-gear taken ledger reader from snapshot <c>game-starting-gear.service.ts</c>
/// (W10 T10.5a partial): tolerant per-bag ids ledger, newest 40 string ids ≤64 chars.
/// Resolution/granting over ruleset item book and inventory ops stays host adapter.
/// </summary>
public static class StartingGearCore
{
    public const string TakenKey = "gameStartingGearTaken";

    public static JsonObject ReadGameStartingGearTaken(JsonNode? raw)
    {
        var output = new JsonObject();
        if (raw is not JsonObject obj) return output;
        foreach (var pair in obj)
        {
            if (pair.Value is not JsonArray ids) continue;
            var kept = new List<string>();
            foreach (var node in ids)
            {
                if (node is JsonValue v && v.TryGetValue<string>(out var id) && id.Length <= 64)
                    kept.Add(id);
            }
            if (kept.Count > 40) kept = kept.Skip(kept.Count - 40).ToList();
            if (kept.Count == 0) continue;
            var arr = new JsonArray();
            foreach (var id in kept) arr.Add(id);
            output[pair.Key] = arr;
        }
        return output;
    }
}
