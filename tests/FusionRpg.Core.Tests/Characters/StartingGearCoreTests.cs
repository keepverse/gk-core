using System.Text.Json.Nodes;
using FusionRpg.Core.Characters;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

/// <summary>W10 T10.5a parity with snapshot readGameStartingGearTaken.</summary>
public class StartingGearCoreTests
{
    static readonly string Expected = "[{},{},{},{},{\"player\":[\"a\",\"b\",\"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\"],\"many\":[\"id5\",\"id6\",\"id7\",\"id8\",\"id9\",\"id10\",\"id11\",\"id12\",\"id13\",\"id14\",\"id15\",\"id16\",\"id17\",\"id18\",\"id19\",\"id20\",\"id21\",\"id22\",\"id23\",\"id24\",\"id25\",\"id26\",\"id27\",\"id28\",\"id29\",\"id30\",\"id31\",\"id32\",\"id33\",\"id34\",\"id35\",\"id36\",\"id37\",\"id38\",\"id39\",\"id40\",\"id41\",\"id42\",\"id43\",\"id44\"],\"mixed\":[\"ok\",\"bad\",\"\"],\"__proto__x\":[\"p1\",\"p1\"]},{\"k\":[\"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\",\"short\"]}]";
    static JsonNode? J(string json) => JsonNode.Parse(json);
    static bool Matches(string expected, JsonNode? actual) => JsonNode.Parse(expected)!.ToJsonString() == actual!.ToJsonString();
    [Fact]
    public void Starting_gear_taken_ledger_reader_matches_golden()
    {
        var longId = new string('x', 64);
        var tooLong = new string('x', 65);
        var many = new JsonArray(Enumerable.Range(0, 45).Select(i => (JsonNode?)JsonValue.Create("id" + i)).ToArray());
        var raw = new JsonObject
        {
            ["player"] = J("[\"a\",1,null,\"b\",\"" + tooLong + "\",\"" + longId + "\"]"),
            ["empty"] = new JsonArray(),
            ["bad"] = "x",
            ["many"] = many,
            ["mixed"] = J("[\"ok\",2,\"bad\",\"\"]"),
            ["__proto__x"] = J("[\"p1\",\"p1\"]"),
        };
        var actual = new JsonArray(
            StartingGearCore.ReadGameStartingGearTaken(null),
            StartingGearCore.ReadGameStartingGearTaken(JsonValue.Create(",")),
            StartingGearCore.ReadGameStartingGearTaken(new JsonArray()),
            StartingGearCore.ReadGameStartingGearTaken(new JsonObject()),
            StartingGearCore.ReadGameStartingGearTaken(raw),
            StartingGearCore.ReadGameStartingGearTaken(J("{\"k\":[\"" + longId.Substring(1) + "\",\"short\"]}")));
        Assert.True(Matches(Expected, actual), "ledger: " + actual.ToJsonString());
    }
}
