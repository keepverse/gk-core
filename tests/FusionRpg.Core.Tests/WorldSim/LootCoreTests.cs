using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.4-6d-2 parity with snapshot native loot generation and world loot pick
/// rules. Golden vectors from snapshot TS under Node 25.
/// </summary>
public class LootCoreTests
{
    static readonly string DifficultyExpected = "[\"normal\",\"normal\",\"casual\",\"normal\",\"hard\",\"brutal\",\"normal\",\"normal\",\"normal\",\"normal\"]";
    static readonly string PicksExpected = "[\"U1\",\"U1\",\"U2\",\"U2\",null,\"U1\",\"U1\",\"U2\",\"U2\",null,\"R1\",\"R1\",\"R1\",\"R1\",null,\"R1\",\"R1\",\"R1\",\"R1\",null,\"L1\",\"L1\",\"L2\",\"L3\",null,\"U1\",\"U1\",\"U2\",\"U2\",null]";
    static readonly string EmptyPickExpected = "[\"Coins\",\"B\"]";
    static readonly string CombatExpected = "[[],[{\"item\":{\"name\":\"Small Tool\",\"rarity\":\"common\"},\"quantity\":1}],[{\"item\":{\"name\":\"Bandages\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Bandages\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Keepsake\",\"rarity\":\"uncommon\"},\"quantity\":1},{\"item\":{\"name\":\"Valuable Trinket\",\"rarity\":\"rare\"},\"quantity\":1}],[{\"item\":{\"name\":\"Priceless Heirloom\",\"rarity\":\"legendary\"},\"quantity\":1},{\"item\":{\"name\":\"Priceless Heirloom\",\"rarity\":\"legendary\"},\"quantity\":1},{\"item\":{\"name\":\"Priceless Heirloom\",\"rarity\":\"legendary\"},\"quantity\":1}],[{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1},{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1},{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1},{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1},{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1},{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1},{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1},{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1},{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1},{\"item\":{\"name\":\"Rare Curiosity\",\"rarity\":\"epic\"},\"quantity\":1}],[{\"item\":{\"name\":\"Keepsake\",\"rarity\":\"uncommon\"},\"quantity\":1}],[{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1},{\"item\":{\"name\":\"Coins\",\"rarity\":\"common\"},\"quantity\":1}],[{\"item\":{\"name\":\"U1\",\"rarity\":\"uncommon\"},\"quantity\":1},{\"item\":{\"name\":\"U1\",\"rarity\":\"uncommon\"},\"quantity\":1}],[]]";
    static JsonNode? Clone(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static bool Matches(string expected, JsonNode? actual) => JsonNode.Parse(expected)!.ToJsonString() == actual!.ToJsonString();
    static Func<double> Seq(params double[] vals) { var i = 0; return () => vals[i++ % vals.Length]; }
    static readonly string CustomLootJson = "{\"common\":[],\"uncommon\":[\"U1\",\"U2\"],\"rare\":[\"R1\"],\"epic\":[],\"legendary\":[\"L1\",\"L2\",\"L3\"]}";

    [Fact]
    public void Native_loot_combat_generation_and_picks_match_golden()
    {
        var inputs = new[] { "", "  ", "Casual", " NORMAL ", "hard", "brutal", "nightmare", null, "123", "true" };
        var diffs = new JsonArray(inputs.Select(v => (JsonNode?)JsonValue.Create(LootCore.NormalizeGameDifficulty(v))).ToArray());
        Assert.True(Matches(DifficultyExpected, diffs), "difficulty");

        var custom = JsonNode.Parse(CustomLootJson);
        var picks = new JsonArray();
        foreach (var rarity in new[] { "common", "uncommon", "rare", "epic", "legendary", "bogus" })
            foreach (var r in new[] { 0d, 0.01, 0.5, 0.99, 1d })
            {
                var val = LootCore.WorldLootPick(custom, rarity, () => r);
                picks.Add(val is null ? null : JsonValue.Create(val));
            }
        Assert.True(Matches(PicksExpected, picks), "picks: " + picks.ToJsonString());

        var empty = JsonNode.Parse("{\"common\":[],\"uncommon\":[],\"rare\":[],\"epic\":[],\"legendary\":[]}");
        var someCommon = JsonNode.Parse("{\"common\":[\"A\",\"B\"],\"uncommon\":[],\"rare\":[],\"epic\":[],\"legendary\":[]}");
        var emptyPick = new JsonArray(
            JsonValue.Create(LootCore.WorldLootPick(empty, "rare", () => 0.5)),
            JsonValue.Create(LootCore.WorldLootPick(someCommon, "legendary", () => 0.5)));
        Assert.True(Matches(EmptyPickExpected, emptyPick), "emptyPick");

        var combat = new JsonArray(
            LootCore.GenerateCombatLoot(0, "normal", Seq(0.5)),
            LootCore.GenerateCombatLoot(1, "normal", Seq(0.1, 0.01, 0.9, 0.5, 0.3)),
            LootCore.GenerateCombatLoot(2, "casual", Seq(0.999, 0.0, 0.5, 0.25, 0.6, 0.7, 0.2, 0.9)),
            LootCore.GenerateCombatLoot(2, "hard", Seq(0.0, 0.99)),
            LootCore.GenerateCombatLoot(5, "brutal", Seq(0.9, 0.8)),
            LootCore.GenerateCombatLoot(1, "unknown", Seq(0.2, 0.7, 0.4, 0.2, 0.8)),
            LootCore.GenerateCombatLoot(20, "normal", Seq(0.0)),
            LootCore.GenerateCombatLoot(1, " hard ", () => 0.4, custom),
            LootCore.GenerateCombatLoot(-3, "normal", () => 0.5));
        Assert.True(Matches(CombatExpected, combat), "combat");
    }
}
