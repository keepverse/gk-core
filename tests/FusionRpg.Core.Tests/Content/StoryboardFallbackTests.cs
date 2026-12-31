using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>
/// W8 T8.5-1 parity with snapshot <c>storyboard-planner-fallback.ts</c> pure helpers
/// and local-inference URL classification. Golden vectors from snapshot TS under Node 25.
/// </summary>
public class StoryboardFallbackTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonNode? J(string? json) => json is null ? null : JsonNode.Parse(json);

    static readonly bool[] RetryExpected = { false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, false, true, true, true, false, true, true, true, false, false, false, false, false, true, true, true, false, true, true, true, false, false, false, false, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true, false, true, true, true };
    static readonly string[] CompactExpected = { "", "", "hello world", "hello...", "hello...", "hello", "ab...", "a...", "...", "..", "", "", "a b...", ".", "", "ééé...", "abcdef...", "..." };
    const int BeatLength = 2000;
    const string BeatTail = "rd word...";
    const int BeatFull = 2000;
    const string BeatNull = "";
    static readonly bool[] KeyframeExpected = { false, false, false, false, false, false, false, false, false, true, true, true, true, true };
    static readonly string[] FormatExpected = { "Hello", "Hello", "Hello", "Alice: Hello", "alice: Hello", "ALICE: Hello", "Alice:", "Alice: Other: Hi", "Alice:", "A.B (x)+*?[]\\: Hi", "Bob: hi\nBob: there", "A: Al: ice" };
    static readonly string[] EnvelopeCreateExpected = { "{\"kind\":\"marinara-storyboard-review-plan-v1\",\"plan\":{\"keyframes\":[1]},\"plannerError\":null,\"usedFallbackPlanner\":false}", "{\"kind\":\"marinara-storyboard-review-plan-v1\",\"plan\":\"p\",\"plannerError\":\" err \",\"usedFallbackPlanner\":true}" };
    static readonly string[] ResolveRaw = { null, "[]", "\"x\"", "{}", "{\"kind\":\"other\",\"plan\":5}", "{\"kind\":\"marinara-storyboard-review-plan-v1\"}", "{\"kind\":\"marinara-storyboard-review-plan-v1\",\"plan\":{\"a\":1},\"plannerError\":\"  boom  \",\"usedFallbackPlanner\":false}", "{\"kind\":\"marinara-storyboard-review-plan-v1\",\"plan\":null,\"plannerError\":\"   \",\"usedFallbackPlanner\":false}", "{\"kind\":\"marinara-storyboard-review-plan-v1\",\"plan\":null,\"plannerError\":\"EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\",\"usedFallbackPlanner\":false}", "{\"kind\":\"marinara-storyboard-review-plan-v1\",\"plan\":null,\"plannerError\":5,\"usedFallbackPlanner\":true}", "{\"kind\":\"marinara-storyboard-review-plan-v1\",\"plan\":null,\"plannerError\":5,\"usedFallbackPlanner\":false}", "{\"kind\":\"marinara-storyboard-review-plan-v1\",\"usedFallbackPlanner\":\"yes\"}" };
    static readonly string[] ResolveExpected = { "{\"plan\":null,\"plannerError\":null,\"usedFallbackPlanner\":false}", "{\"plan\":[],\"plannerError\":null,\"usedFallbackPlanner\":false}", "{\"plan\":\"x\",\"plannerError\":null,\"usedFallbackPlanner\":false}", "{\"plan\":{},\"plannerError\":null,\"usedFallbackPlanner\":false}", "{\"plan\":{\"kind\":\"other\",\"plan\":5},\"plannerError\":null,\"usedFallbackPlanner\":false}", "{\"plan\":{\"kind\":\"marinara-storyboard-review-plan-v1\"},\"plannerError\":null,\"usedFallbackPlanner\":false}", "{\"plan\":{\"a\":1},\"plannerError\":\"boom\",\"usedFallbackPlanner\":true}", "{\"plan\":null,\"plannerError\":null,\"usedFallbackPlanner\":false}", "{\"plan\":null,\"plannerError\":\"EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE\",\"usedFallbackPlanner\":true}", "{\"plan\":null,\"plannerError\":null,\"usedFallbackPlanner\":true}", "{\"plan\":null,\"plannerError\":null,\"usedFallbackPlanner\":false}", "{\"plan\":{\"kind\":\"marinara-storyboard-review-plan-v1\",\"usedFallbackPlanner\":\"yes\"},\"plannerError\":null,\"usedFallbackPlanner\":false}" };

    static string ResolveJson(StoryboardReviewPlanEnvelopeResult r) =>
        new JsonObject
        {
            ["plan"] = r.Plan is null ? null : JsonNode.Parse(r.Plan.ToJsonString()),
            ["plannerError"] = r.PlannerError,
            ["usedFallbackPlanner"] = r.UsedFallbackPlanner,
        }.ToJsonString();

    [Fact]
    public void Retry_local_url_classification_and_compact_keyframe_format_envelope_match_golden()
    {
        Assert.Equal(2000, StoryboardFallbackCore.StoryboardFallbackBeatMaxChars);
        var connections = new[]
        {
            "{\"provider\":\"custom\",\"baseUrl\":\"http://localhost:1234/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://127.0.0.1:1234/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://10.1.2.3:8080/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://192.168.1.9/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://172.17.0.1:1234/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://[::1]:1234/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://[::ffff:127.0.0.1]:1234/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://my-box:1234/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://box.local/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://host.docker.internal:1234/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://host.containers.internal/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://foo.internal/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://example.com/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"https://api.openai.com/v1\"}",
            "{\"provider\":\"openai\",\"baseUrl\":\"http://localhost/v1\"}",
            "{\"provider\":\"grok_subscription\",\"baseUrl\":\"http://localhost/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"not a url\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"\"}",
            "{\"provider\":\"custom\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://example.com/v1\",\"treatAsLocalEndpoint\":true}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://example.com/v1\",\"treatAsLocalEndpoint\":\"true\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://example.com/v1\",\"treatAsLocalEndpoint\":\"false\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://192.168.0.200/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://100.64.0.1/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://100.128.0.1/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://169.254.1.1/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://[fe80::1]/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://[fc00::1]/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://LOCALHOST.:1234/v1\"}",
            "{\"provider\":\"custom\",\"baseUrl\":\"http://127.0.0.2:1/v1\"}",
        };
        var efforts = new string?[] { "none", null, "high", "" };
        var retry = new List<bool>();
        foreach (var json in connections)
            foreach (var effort in efforts)
                retry.Add(StoryboardFallbackCore.ShouldRetryStoryboardWithoutReasoning(Obj(json), effort));
        Assert.Equal(RetryExpected, retry.ToArray());

        var compactInputs = new (JsonNode? Value, double Max)[]
        {
            (null, 10), (JsonValue.Create(5), 10), (JsonValue.Create("  hello   world  "), 20),
            (JsonValue.Create("hello world this is a long sentence"), 10), (JsonValue.Create("hello world"), 10),
            (JsonValue.Create("hello"), 10), (JsonValue.Create("abcdef ghijkl"), 5), (JsonValue.Create("abcdef"), 4),
            (JsonValue.Create("abcdef"), 3), (JsonValue.Create("abcdef"), 2), (JsonValue.Create("abcdef"), 0),
            (JsonValue.Create("abcdef"), -2), (JsonValue.Create("a b c d e f"), 6), (JsonValue.Create("word"), 1),
            (JsonValue.Create("  "), 5), (JsonValue.Create("ééé ééé ééé"), 7), (JsonValue.Create("abcdefghij"), 9.9),
            (JsonValue.Create("abcdefghij"), 3.5),
        };
        for (var i = 0; i < compactInputs.Length; i++)
        {
            var actual = StoryboardFallbackCore.CompactStoryboardTextAtWordBoundary(compactInputs[i].Value, compactInputs[i].Max);
            Assert.Equal(CompactExpected[i], actual);
        }
        var beat = StoryboardFallbackCore.CompactStoryboardFallbackBeat(JsonValue.Create(new string('x', 2500)));
        Assert.Equal(BeatLength, beat.Length);
        var repeated = StoryboardFallbackCore.CompactStoryboardFallbackBeat(JsonValue.Create(string.Concat(Enumerable.Repeat("word ", 500))));
        Assert.Equal(BeatTail, repeated.Substring(repeated.Length - BeatTail.Length));
        Assert.Equal(BeatFull, StoryboardFallbackCore.CompactStoryboardFallbackBeat(JsonValue.Create(new string('x', 2000))).Length);
        Assert.Equal(BeatNull, StoryboardFallbackCore.CompactStoryboardFallbackBeat(null));

        var keyframeInputs = new JsonNode?[]
        {
            null, J("[]"), J("\"x\""), J("{}"), J("{\"keyframes\":\"x\"}"), J("{\"keyframes\":[]}"),
            J("{\"keyframes\":[null]}"), J("{\"keyframes\":[{}]}"), J("{\"keyframes\":[{\"narrationBeat\":\" \"}]}"),
            J("{\"keyframes\":[{\"narrationBeat\":\"beat\"}]}"), J("{\"keyframes\":[{\"imagePrompt\":\"img\"}]}"),
            J("{\"keyframes\":[{\"mangaPanelPrompt\":\"panel\"}]}"), J("{\"keyframes\":[{\"narrationBeat\":5,\"imagePrompt\":\" img \"}]}"),
            J("{\"keyframes\":[{\"imagePrompt\":\"\"},{\"mangaPanelPrompt\":\"x\"}]}"),
        };
        Assert.Equal(KeyframeExpected, keyframeInputs.Select(StoryboardFallbackCore.StoryboardPlanHasRenderableKeyframe).ToArray());

        var formatActual = new[]
        {
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("  Hello  "),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("  Hello  ", null),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("  Hello  ", "  "),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("  Hello  ", " Alice "),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("Alice: Hello", "alice"),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("Alice : alice:  Hello", "ALICE"),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("Alice: Alice:", "Alice"),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("Other: Hi", "Alice"),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("", "Alice"),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("A.B (x)+*?[]\\: Hi", "A.B (x)+*?[]\\"),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("Bob: hi\nBob: there", "Bob"),
            StoryboardFallbackCore.FormatStoryboardFallbackSectionText("Al: ice", "A"),
        };
        // Direct string comparison (FormatExpected are plain strings, not JSON-encoded).
        for (var i = 0; i < FormatExpected.Length; i++) Assert.Equal(FormatExpected[i], formatActual[i]);

        var e0 = StoryboardFallbackCore.CreateStoryboardReviewPlanEnvelope(J("{\"keyframes\":[1]}"), null, false);
        var e1 = StoryboardFallbackCore.CreateStoryboardReviewPlanEnvelope(J("\"p\""), " err ", true);
        Assert.Equal(EnvelopeCreateExpected[0], e0.ToJsonString());
        Assert.Equal(EnvelopeCreateExpected[1], e1.ToJsonString());

        for (var i = 0; i < ResolveRaw.Length; i++)
        {
            var raw = ResolveRaw[i] is null ? null : JsonNode.Parse(ResolveRaw[i]);
            var resolved = StoryboardFallbackCore.ResolveStoryboardReviewPlanEnvelope(raw);
            var expected = JsonNode.Parse(ResolveExpected[i])!.ToJsonString();
            Assert.True(expected == ResolveJson(resolved), $"resolve idx {i}: expected {expected} actual {ResolveJson(resolved)}");
        }
    }
}
