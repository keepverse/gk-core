using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class WorldBridgePromptBudgetTests
{
    static readonly string FixtureJson = "{\"inputs\":[null,{\"version\":1,\"gmDeltaMaxChars\":5000,\"actorMaxChars\":300,\"writerMaxChars\":6000,\"perBlockMaxChars\":{\"SCENE_LEDGER\":2500,\"UNKNOWN\":100},\"updatedBy\":\"god\",\"updatedAtRevision\":3.7},{\"gmDeltaMaxChars\":100,\"writerMaxChars\":99999,\"updatedBy\":\"bad\",\"version\":2},{}],\"outputs\":[null,{\"version\":1,\"gmDeltaMaxChars\":5000,\"actorMaxChars\":300,\"writerMaxChars\":6000,\"perBlockMaxChars\":{\"SCENE_LEDGER\":2500},\"updatedBy\":\"god\",\"updatedAtRevision\":4},{\"version\":1,\"gmDeltaMaxChars\":800,\"actorMaxChars\":400,\"writerMaxChars\":12000,\"updatedBy\":\"profile\"},{\"version\":1,\"gmDeltaMaxChars\":3200,\"actorMaxChars\":400,\"writerMaxChars\":4000,\"updatedBy\":\"profile\"}]}\n";
    [Fact]
    public void NormalizeStudioPromptBudgetMatchesNodeGolden()
    {
        var fixture = (JsonObject)JsonNode.Parse(FixtureJson)!;
        var inputs = (JsonArray)fixture["inputs"]!;
        var expected = (JsonArray)fixture["outputs"]!;
        var actual = new JsonArray();
        foreach (var raw in inputs) actual.Add(WorldBridgeHelpersCore.NormalizeStudioPromptBudget(raw));
        Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString());
    }
}
