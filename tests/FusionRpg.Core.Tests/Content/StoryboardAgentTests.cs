using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>
/// W8 T8.5-2a parity with snapshot <c>storyboard-agent-settings.ts</c> pure mode/suppression
/// helpers. Golden vectors from snapshot TS under Node 25.
/// </summary>
public class StoryboardAgentTests
{
    static readonly bool[] SuppressExpected = { false, true, true, false, false, false, true, true, true, true, true, true, false, true, true, false, true, true, false, true, true, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false };

    [Fact]
    public void Mode_resolution_and_illustrator_suppression_match_golden()
    {
        var metas = new[]
        {
            "{}", "{\"roleplayStoryboardAutoGenerateMode\":\"manual\"}", "{\"roleplayStoryboardAutoGenerateMode\":\"illustration\"}",
            "{\"roleplayStoryboardAutoGenerateMode\":\"animation\"}", "{\"roleplayStoryboardAutoGenerateMode\":\"bogus\"}",
            "{\"roleplayStoryboardAutoGenerateMode\":null}", "{\"roleplayStoryboardAutoGenerateMode\":\"Manual\"}",
        };
        var fallbacks = new[] { "manual", "illustration", "animation" };
        var resolved = new List<string>();
        foreach (var m in metas)
            foreach (var f in fallbacks)
                resolved.Add(StoryboardAgentCore.ResolveRoleplayStoryboardAutoGenerateMode(JsonNode.Parse(m)!.AsObject(), f));
        Assert.Equal(new[]
        {
            "manual", "illustration", "animation", "manual", "manual", "manual",
            "illustration", "illustration", "illustration", "animation", "animation", "animation",
            "manual", "illustration", "animation", "manual", "illustration", "animation",
            "manual", "illustration", "animation",
        }, resolved.ToArray());

        var suppressed = new List<bool>();
        foreach (var owner in new[] { "roleplay", "game", "other" })
        foreach (var active in new[] { true, false })
        foreach (var creates in new[] { true, false })
        foreach (var m in metas)
        foreach (var f in fallbacks)
            suppressed.Add(StoryboardAgentCore.ShouldSuppressIllustratorForegroundForStoryboard(
                owner, active, creates, JsonNode.Parse(m)!.AsObject(), f));
        Assert.Equal(SuppressExpected, suppressed.ToArray());
    }
}
