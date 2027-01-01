using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class StudioOriginCoreTests
{
    static JsonNode? N(string raw) => raw == "null" ? null : JsonNode.Parse(raw);
    static void Same(string expected, JsonNode actual) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"{expected} != {actual.ToJsonString()}");

    [Fact]
    public void OriginDigestKeyKnownFactsGodScopeAndBuildIdMatchGolden()
    {
        string[] digests =
        {
            "74234e98afe7498fb5daf1f36ac2d78acc339464f950703b8c019892f982b90b",
            "b5bea41b6c623f7c09f1bf24dcae58ebab3c0cdd90ad966bc43a45b44867e12b",
            "4ebc4a141b378980461430980948a55988fbf56f85d084ac33d8a8f61b9fab88",
            "7078dbb759c0462cb31bd41ecccff8395944061eaf6696b4039e83009fee23d7",
            "8cfe1cef8b1c8e8952c3c27bc9bfa179370c7b864af2a06b5b9affd49758670c",
            "4a7e18f0db387516f202e2e5688b53b5ffd69da9764fc9381059f36f916eb737",
        };
        string[] digestInput =
        {
            "null", "true", "123.45", "\"a\\u0001\\\"\\\\/é\"",
            "[1,\"x\",null,{\"b\":2,\"a\":1}]",
            "{\"z\":[true,{\"ключ\":\"знач\"}],\"a\":0.1}",
        };
        for (var i = 0; i < digests.Length; i++) Assert.Equal(digests[i], StudioOriginCore.Digest(N(digestInput[i])));

        bool[] keys = { true, true, false, true, true, true, false, false, false, false, false, true };
        string?[] keyInput = { "a", "a1", "A", "1abc", "ab-c_d", new string('a', 64), new string('a', 65), "", "-a", "é", null, "5" };
        for (var i = 0; i < keys.Length; i++) Assert.Equal(keys[i], StudioOriginCore.KeyOk(keyInput[i]));

        var facts = (JsonArray)JsonNode.Parse("""
        [
          {"id":"f1","kind":"fact","value":"V1","known":["hero","ally"]},
          {"id":"f2","value":"V2","known":["*"]},
          {"id":"f3","kind":"belief","value":"V3","known":["npc:a"]},
          {"id":"f4","kind":"fact","value":"V4","known":[]},
          {"id":"f5","value":"V5","known":["ally","hero"]}
        ]
        """)!;
        Same("""[{"kind":"fact","value":"V1"},{"value":"V2"},{"value":"V5"}]""", StudioOriginCore.KnownFacts(facts, "hero"));
        Same("""[{"kind":"fact","value":"V1"},{"value":"V2"},{"value":"V5"}]""", StudioOriginCore.KnownFacts(facts, "ally"));
        Same("""[{"value":"V2"}]""", StudioOriginCore.KnownFacts(facts, "nobody"));

        Assert.Equal("god-c21dd2a54d8be9ed12ee60fe", StudioOriginCore.GodScope("inst-1", "main"));
        Assert.Equal("god-98b6e7ba84d5d4f58195de09", StudioOriginCore.GodScope("abc", "branch-2"));
        Assert.True(StudioOriginCore.IsGodScope("god-c21dd2a54d8be9ed12ee60fe"));
        Assert.False(StudioOriginCore.IsGodScope("god-C21dd2a54d8be9ed12ee60fe"));
        Assert.False(StudioOriginCore.IsGodScope("god-short"));

        var entries = new (string Path, byte[] Bytes)[]
        {
            ("client/dist/index.html", System.Text.Encoding.UTF8.GetBytes("INDEX")),
            ("server/dist/a.js", System.Text.Encoding.UTF8.GetBytes("A")),
            ("server/dist/b.json", System.Text.Encoding.UTF8.GetBytes("{\"b\":1}")),
            ("server/dist/sub/c.mjs", System.Text.Encoding.UTF8.GetBytes("C")),
            ("shared/dist/x.cjs", System.Text.Encoding.UTF8.GetBytes("X")),
            ("shared/dist/y.json", System.Text.Encoding.UTF8.GetBytes("Y")),
        };
        Assert.Equal("15d14a6e705d814b769722e43bf12ab21798d24fbed0797297efe6354ffc23c9", GameBuildCore.Compute(entries));
        Assert.True(GameBuildCore.IncludeFile("a.js") && GameBuildCore.IncludeFile("a.mjs") && GameBuildCore.IncludeFile("a.cjs") && GameBuildCore.IncludeFile("a.json"));
        Assert.False(GameBuildCore.IncludeFile("a.txt") || GameBuildCore.IncludeFile("index.html"));
    }
}
