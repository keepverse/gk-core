using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class WorldForgeKnowledgeCoreTests
{
    static readonly string[] ChapterInputs = new[]
    {
        "null",
        "{}",
        "{\"id\":\"a\",\"at\":2}",
        "{\"id\":\"b\",\"chapter\":5,\"at\":1}",
        "{\"id\":\"CHR-O151-002\"}",
        "{\"src\":\"origin:ch7\"}",
        "{\"id\":\"x-O99-3\",\"upd\":4}",
        "{\"id\":\"c1\",\"chapter\":\"3\"}",
        "{\"id\":\"d\",\"at\":0,\"chapter\":-1}",
        "{\"id\":\"e\",\"src\":\"CHCH12\"}",
        "{\"id\":\"f\",\"src\":\"a-ch8\"}",
    };
    static readonly string ChapterExpected = "[null,null,2,5,151,7,99,null,null,null,8]";
    static readonly string[] NormInputs = new[]
    {
        "{\"domain\":\"glossary\",\"raw\":{\"id\":\"g1\",\"target\":\"Bến\",\"field\":\"kind\",\"value\":\"bến cảng\",\"chapter\":2,\"status\":\"active\",\"visibility\":\"public\"}}",
        "{\"domain\":\"glossary\",\"raw\":{\"subject\":\"Chợ\",\"kind\":\"place\",\"text\":123,\"secret\":true,\"known\":[\"npc:a\"]}}",
        "{\"domain\":\"secrets\",\"raw\":{\"name\":\"Bí\",\"note\":{\"x\":1},\"audience\":\"gm\",\"holders\":[\"npc:b\"]}}",
        "{\"domain\":\"characters\",\"raw\":{\"title\":\"Bình\",\"quote\":\"x\",\"visibility\":\"gm\",\"gmOnly\":true,\"file\":\"custom\"}}",
        "{\"domain\":\"timeline\",\"raw\":{\"zh\":\"某\",\"value\":null,\"storyTime\":\"Sáng\"}}",
        "{\"domain\":\"summaries\",\"raw\":{\"text\":true}}",
    };
    static readonly string NormExpected = "[{\"id\":\"g1\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":2,\"subject\":\"Bến\",\"key\":\"kind\",\"text\":\"bến cảng\",\"storyTime\":null,\"visibility\":\"public\",\"status\":\"active\",\"raw\":{\"id\":\"g1\",\"target\":\"Bến\",\"field\":\"kind\",\"value\":\"bến cảng\",\"chapter\":2,\"status\":\"active\",\"visibility\":\"public\"}},{\"id\":\"glossary:e93efe5e23f9\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":null,\"subject\":\"Chợ\",\"key\":\"place\",\"text\":\"123\",\"storyTime\":null,\"visibility\":\"secret\",\"holders\":[\"npc:a\"],\"status\":null,\"raw\":{\"subject\":\"Chợ\",\"kind\":\"place\",\"text\":123,\"secret\":true,\"known\":[\"npc:a\"]}},{\"id\":\"secrets:90ce29873605\",\"domain\":\"secrets\",\"kind\":\"secrets\",\"chapter\":null,\"subject\":\"Bí\",\"key\":null,\"text\":\"{\\\"x\\\":1}\",\"storyTime\":null,\"visibility\":\"secret\",\"holders\":[\"npc:b\"],\"status\":null,\"raw\":{\"name\":\"Bí\",\"note\":{\"x\":1},\"audience\":\"gm\",\"holders\":[\"npc:b\"]}},{\"id\":\"characters:dc6e093070fa\",\"domain\":\"characters\",\"kind\":\"custom\",\"chapter\":null,\"subject\":\"Bình\",\"key\":null,\"text\":\"x\",\"storyTime\":null,\"visibility\":\"secret\",\"status\":null,\"raw\":{\"title\":\"Bình\",\"quote\":\"x\",\"visibility\":\"gm\",\"gmOnly\":true,\"file\":\"custom\"}},{\"id\":\"timeline:765d0245f446\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":null,\"subject\":\"某\",\"key\":null,\"text\":\"\",\"storyTime\":\"Sáng\",\"visibility\":\"public\",\"status\":null,\"raw\":{\"zh\":\"某\",\"value\":null,\"storyTime\":\"Sáng\"}},{\"id\":\"summaries:77f74f5392e5\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":null,\"subject\":null,\"key\":null,\"text\":\"true\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"text\":true}}]";
    static readonly string RecordsJson = "[{\"id\":\"r1\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":1,\"subject\":\"Bến Cũ\",\"key\":\"k\",\"text\":\"Trời mưa lớn ở bến.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"quote\":\"mưa\"}},{\"id\":\"r2\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Chợ Muối\",\"key\":\"mưa\",\"text\":\"Chợ đóng cửa.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{}},{\"id\":\"r3\",\"domain\":\"characters\",\"kind\":\"characters\",\"chapter\":2,\"subject\":\"Bình\",\"key\":\"c\",\"text\":\"Bình đi chợ mưa.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"quote\":\"đi\"}},{\"id\":\"r4\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":3,\"subject\":\"Xa\",\"key\":\"k\",\"text\":\"Không liên quan.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{}},{\"id\":\"r0\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":1,\"subject\":\"Mưa\",\"key\":\"t\",\"text\":\"Mưa\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{}},{\"id\":\"r5\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":1,\"subject\":null,\"key\":null,\"text\":\"Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài \",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{}}]";
    static readonly string[] QueryInputs = new[]
    {
        "{}",
        "{\"text\":\"Mưa chợ\"}",
        "{\"text\":\"mưa\",\"kinds\":[\"summaries\",\"timeline\"]}",
        "{\"text\":\"\",\"kinds\":[\"missing\"]}",
        "{\"text\":\"mưa\",\"kinds\":[],\"subjects\":[\"bến\"]}",
        "{\"text\":\"mua\",\"subjects\":[\"chợ\",\"bình\"]}",
        "{\"text\":\"mưa\",\"limit\":2}",
        "{\"text\":\"mưa\",\"budgetChars\":40}",
        "{\"text\":\"MƯA\",\"subjects\":[\"mưa\"],\"limit\":10}",
        "{\"text\":\"  a  b  \",\"kinds\":[\"summaries\"],\"limit\":1}",
    };
    static readonly string QueryExpected = "[{\"items\":[{\"id\":\"r0\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":1,\"subject\":\"Mưa\",\"key\":\"t\",\"text\":\"Mưa\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":1},{\"id\":\"r1\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":1,\"subject\":\"Bến Cũ\",\"key\":\"k\",\"text\":\"Trời mưa lớn ở bến.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"quote\":\"mưa\"},\"score\":1},{\"id\":\"r2\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Chợ Muối\",\"key\":\"mưa\",\"text\":\"Chợ đóng cửa.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":1},{\"id\":\"r3\",\"domain\":\"characters\",\"kind\":\"characters\",\"chapter\":2,\"subject\":\"Bình\",\"key\":\"c\",\"text\":\"Bình đi chợ mưa.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"quote\":\"đi\"},\"score\":1},{\"id\":\"r4\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":3,\"subject\":\"Xa\",\"key\":\"k\",\"text\":\"Không liên quan.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":1},{\"id\":\"r5\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":1,\"subject\":null,\"key\":null,\"text\":\"Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài Rất dài \",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":1}],\"chars\":450,\"totalCandidates\":6,\"budgetChars\":12000,\"limit\":20},{\"items\":[{\"id\":\"r2\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Chợ Muối\",\"key\":\"mưa\",\"text\":\"Chợ đóng cửa.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":2},{\"id\":\"r3\",\"domain\":\"characters\",\"kind\":\"characters\",\"chapter\":2,\"subject\":\"Bình\",\"key\":\"c\",\"text\":\"Bình đi chợ mưa.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"quote\":\"đi\"},\"score\":2},{\"id\":\"r0\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":1,\"subject\":\"Mưa\",\"key\":\"t\",\"text\":\"Mưa\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":1},{\"id\":\"r1\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":1,\"subject\":\"Bến Cũ\",\"key\":\"k\",\"text\":\"Trời mưa lớn ở bến.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"quote\":\"mưa\"},\"score\":1}],\"chars\":152,\"totalCandidates\":4,\"budgetChars\":12000,\"limit\":20},{\"items\":[{\"id\":\"r1\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":1,\"subject\":\"Bến Cũ\",\"key\":\"k\",\"text\":\"Trời mưa lớn ở bến.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"quote\":\"mưa\"},\"score\":1},{\"id\":\"r2\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Chợ Muối\",\"key\":\"mưa\",\"text\":\"Chợ đóng cửa.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":1}],\"chars\":86,\"totalCandidates\":2,\"budgetChars\":12000,\"limit\":20},{\"items\":[],\"chars\":0,\"totalCandidates\":0,\"budgetChars\":12000,\"limit\":20},{\"items\":[],\"chars\":0,\"totalCandidates\":0,\"budgetChars\":12000,\"limit\":20},{\"items\":[],\"chars\":0,\"totalCandidates\":0,\"budgetChars\":12000,\"limit\":20},{\"items\":[{\"id\":\"r0\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":1,\"subject\":\"Mưa\",\"key\":\"t\",\"text\":\"Mưa\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":1},{\"id\":\"r1\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":1,\"subject\":\"Bến Cũ\",\"key\":\"k\",\"text\":\"Trời mưa lớn ở bến.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"quote\":\"mưa\"},\"score\":1}],\"chars\":71,\"totalCandidates\":4,\"budgetChars\":12000,\"limit\":2},{\"items\":[{\"id\":\"r0\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":1,\"subject\":\"Mưa\",\"key\":\"t\",\"text\":\"Mưa\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":1}],\"chars\":26,\"totalCandidates\":4,\"budgetChars\":40,\"limit\":20},{\"items\":[{\"id\":\"r0\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":1,\"subject\":\"Mưa\",\"key\":\"t\",\"text\":\"Mưa\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{},\"score\":1}],\"chars\":26,\"totalCandidates\":1,\"budgetChars\":12000,\"limit\":10},{\"items\":[{\"id\":\"r1\",\"domain\":\"summaries\",\"kind\":\"summaries\",\"chapter\":1,\"subject\":\"Bến Cũ\",\"key\":\"k\",\"text\":\"Trời mưa lớn ở bến.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"quote\":\"mưa\"},\"score\":1}],\"chars\":45,\"totalCandidates\":3,\"budgetChars\":12000,\"limit\":1}]";
    static readonly string[] FileDomains = { "glossary", "chars", "chars", "missing" };
    static readonly string[] FilePaths = { "g.jsonl", "g/a.jsonl", "g/b.jsonl", "nope.jsonl" };
    static readonly string[] FileContents =
    {
        "{\"id\":\"g1\",\"at\":1}\n{\"id\":\"g2\",\"chapter\":2}\n",
        "{\"id\":\"a1\",\"src\":\"ch1\"}\n",
        "not json\n{\"id\":\"b1\",\"chapter\":3}\n",
        "",
    };

    static JsonNode N(string raw) => JsonNode.Parse(raw)!;
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static void Same(string expected, JsonNode actual) => Assert.True(JsonNode.DeepEquals(N(expected), actual), $"{expected} != {actual.ToJsonString()}");

    [Fact]
    public void RecordChapterNormalizeDigestAndQueryMatchNodeGolden()
    {
        var chapters = new JsonArray();
        foreach (var raw in ChapterInputs)
            chapters.Add(WorldForgeKnowledgeCore.RecordChapter(raw == "null" ? null : O(raw)));
        Same(ChapterExpected, chapters);

        var normalized = new JsonArray();
        foreach (var raw in NormInputs)
        {
            var c = O(raw);
            normalized.Add(WorldForgeKnowledgeCore.NormalizeRecord(c["domain"]!.GetValue<string>(), (JsonObject)c["raw"]!));
        }
        Same(NormExpected, normalized);

        var files = new List<(string Domain, string Path, string Sha)>();
        for (var i = 0; i < FileDomains.Length; i++)
        {
            var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FileContents[i]))).ToLowerInvariant();
            files.Add((FileDomains[i], FilePaths[i], sha));
        }
        Assert.Equal("44290b2452aecd2a9aef33753aee4198a39074e7f4a152275d090d5a0a7db76d", WorldForgeKnowledgeCore.SourceDigest(files));

        var records = (JsonArray)N(RecordsJson);
        var results = new JsonArray();
        foreach (var raw in QueryInputs)
            results.Add(WorldForgeKnowledgeCore.QuerySnapshot((JsonArray)records.DeepClone(), O(raw)));
        Same(QueryExpected, results);
    }
}
