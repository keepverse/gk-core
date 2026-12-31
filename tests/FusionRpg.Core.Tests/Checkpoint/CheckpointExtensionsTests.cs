using System.Text.Json.Nodes;
using FusionRpg.Core.Checkpoint;
using Xunit;

namespace FusionRpg.Core.Tests.Checkpoint;

/// <summary>
/// W8 T8.2f-1 parity with snapshot <c>ext/checkpoint-extensions.ts restoreBranchLife</c>
/// (golden vectors executed from snapshot TS under Node 25). OW7: restore changes branch
/// life and moves the action head so in-flight results for the old branch are rejected.
/// </summary>
public class CheckpointExtensionsTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Restore_branch_life_extends_branch_moves_head_and_keeps_prior_order()
    {
        var current = Obj("{\"gameSim\":{\"branchLife\":2,\"revision\":5,\"appliedMinute\":2500},\"gameTime\":{\"day\":1,\"hour\":9,\"minute\":0},\"gameWorldPlaceId\":\"gate\",\"keep\":1}");
        var patch = Obj("{\"gameTime\":{\"day\":2,\"hour\":3,\"minute\":4},\"gameNarrationPending\":{\"version\":1,\"throughMinute\":3000},\"gameSim\":{\"version\":1,\"serial\":2,\"revision\":3,\"appliedMinute\":2800}}");
        CheckpointExtensions.RestoreBranchLife("chat-z", current, patch);
        var sim = patch["gameSim"]!.AsObject();
        Assert.Equal(3, sim["branchLife"]!.GetValue<double>());
        Assert.Equal("h:c02530d3:c570341f", sim["head"]!.GetValue<string>());
        Assert.Equal(2, sim["serial"]!.GetValue<double>());
        Assert.Equal(2800, sim["appliedMinute"]!.GetValue<double>());
        Assert.Equal(3, patch["gameNarrationPending"]!["branchLife"]!.GetValue<double>());
        Assert.Equal(3000, patch["gameNarrationPending"]!["throughMinute"]!.GetValue<double>());
    }

    [Fact]
    public void Restore_branch_life_defaults_sim_for_sim2_and_truncates_current_branch_life()
    {
        var current2 = Obj("{\"gameSim\":{\"branchLife\":\"3.9\",\"revision\":1}}");
        var patch2 = Obj("{\"gameExtensions\":{\"SIM2\":true},\"gameTime\":{\"day\":2,\"hour\":0,\"minute\":0},\"gameSim\":null}");
        CheckpointExtensions.RestoreBranchLife("chat-y", current2, patch2);
        var sim2 = patch2["gameSim"]!.AsObject();
        Assert.Equal(1, sim2["version"]!.GetValue<double>());
        Assert.Equal(0, sim2["serial"]!.GetValue<double>());
        Assert.Equal(0, sim2["revision"]!.GetValue<double>());
        Assert.Equal(2880, sim2["appliedMinute"]!.GetValue<double>());
        Assert.Equal(4, sim2["branchLife"]!.GetValue<double>());
        Assert.Equal("h:23888dff:c570341f", sim2["head"]!.GetValue<string>());

        var patch3 = Obj("{\"gameSim\":{\"branchLife\":99,\"head\":\"old\",\"revision\":4}}");
        CheckpointExtensions.RestoreBranchLife("chat-x", Obj("{\"gameSim\":{\"branchLife\":-5},\"gameWorldPlaceId\":\"p\"}"), patch3);
        var sim3 = patch3["gameSim"]!.AsObject();
        Assert.Equal(1, sim3["branchLife"]!.GetValue<double>());
        Assert.Equal("h:73c129e8:c570341f", sim3["head"]!.GetValue<string>());
        Assert.Equal(4, sim3["revision"]!.GetValue<double>());
        Assert.Equal(new[] { "branchLife", "head", "revision" }, sim3.Select(p => p.Key).ToArray());

        var patch4 = Obj("{\"gameNarrationPending\":{\"branchLife\":1,\"receiptIds\":[\"r1\"]}}");
        CheckpointExtensions.RestoreBranchLife("chat-w", Obj("{\"gameSim\":{}}"), patch4);
        Assert.Equal(1, patch4["gameNarrationPending"]!["branchLife"]!.GetValue<double>());
        Assert.False(patch4.ContainsKey("gameSim"));
    }
}
