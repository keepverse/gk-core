using System.Text.Json.Nodes;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Native loot generation from snapshot <c>game/loot.service.ts</c> and world loot
/// pick rules (W8 T8.4-6d-2): difficulty rarity weights, weighted rarity pick,
/// loot-word pick with nearest non-empty rarity fallback, combat loot drops.
/// Caller supplies the deterministic random stream (no ambient RNG in core).
/// </summary>
public static class LootCore
{
    public static readonly string[] Rarities = { "common", "uncommon", "rare", "epic", "legendary" };

    public static JsonObject NeutralLoot() => new()
    {
        ["common"] = Arr("Coins", "Supplies", "Bandages", "Small Tool"),
        ["uncommon"] = Arr("Keepsake", "Old Map"),
        ["rare"] = Arr("Valuable Trinket"),
        ["epic"] = Arr("Rare Curiosity"),
        ["legendary"] = Arr("Priceless Heirloom"),
    };

    static JsonArray Arr(params string[] values) =>
        new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    static readonly Dictionary<string, double[]> Weights = new(StringComparer.Ordinal)
    {
        ["casual"] = new double[] { 50, 30, 15, 4, 1 },
        ["normal"] = new double[] { 40, 30, 20, 8, 2 },
        ["hard"] = new double[] { 30, 30, 25, 12, 3 },
        ["brutal"] = new double[] { 20, 25, 30, 18, 7 },
    };

    public static string NormalizeGameDifficulty(string? value)
    {
        var key = (value ?? "").Trim().ToLowerInvariant();
        return key is "casual" or "normal" or "hard" or "brutal" ? key : "normal";
    }

    static string PickRarity(string difficulty, Func<double> random)
    {
        var weights = Weights[NormalizeGameDifficulty(difficulty)];
        double total = weights.Sum();
        var roll = random() * total;
        for (var i = 0; i < Rarities.Length; i++)
        {
            roll -= weights[i];
            if (roll <= 0) return Rarities[i];
        }
        return "common";
    }

    public static string? WorldLootPick(JsonNode? loot, string rarity, Func<double> random)
    {
        var at = Array.IndexOf(Rarities, rarity);
        var order = new List<int> { at };
        order.AddRange(Enumerable.Range(0, Rarities.Length).Where(index => index != at)
            .OrderBy(index => Math.Abs(index - at)).ThenBy(index => index));
        foreach (var index in order)
        {
            if (index < 0 || index >= Rarities.Length) continue;
            if (loot is JsonObject obj && obj[Rarities[index]] is JsonArray words && words.Count > 0)
            {
                var pick = (int)Math.Floor(random() * words.Count);
                if (pick < 0 || pick >= words.Count) return null;
                if (words[pick] is JsonValue v && v.TryGetValue<string>(out var word)) return word;
            }
        }
        return "Coins";
    }

    public static JsonArray GenerateCombatLoot(
        double enemyCount, string difficulty = "normal", Func<double>? random = null, JsonNode? loot = null)
    {
        var rng = random ?? (() => 0.5);
        var norm = NormalizeGameDifficulty(difficulty);
        double bonus = norm == "hard" ? 1 : norm == "brutal" ? 2 : 0;
        var countRaw = Math.Min(10, enemyCount + Math.Floor(rng() * (enemyCount + 1)) + bonus);
        var count = countRaw > 0 ? (int)Math.Truncate(countRaw) : 0;
        var drops = new JsonArray();
        for (var i = 0; i < count; i++)
        {
            var rarity = PickRarity(difficulty, rng);
            var name = WorldLootPick(loot ?? NeutralLoot(), rarity, rng);
            var item = new JsonObject();
            if (name is not null) item["name"] = name;
            item["rarity"] = rarity;
            drops.Add(new JsonObject { ["item"] = item, ["quantity"] = 1 });
        }
        return drops;
    }
}
