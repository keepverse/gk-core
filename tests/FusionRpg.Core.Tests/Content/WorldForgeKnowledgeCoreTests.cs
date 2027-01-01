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

    static readonly string SnapshotPlanJson = "{\"glossary\":[{\"id\":\"g1\",\"chapter\":1,\"target\":\"Bến\",\"value\":\"bến\",\"known\":[\"*\"]},{\"id\":\"g2\",\"chapter\":4,\"target\":\"Tương lai\"},{\"id\":\"g3\",\"target\":\"Không mốc\",\"text\":\"x\"}],\"timeline\":[{\"id\":\"t1\",\"at\":2,\"target\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến.\",\"visibility\":\"public\"},{\"id\":\"t2\",\"at\":2,\"target\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến lần hai.\"},{\"id\":\"t3\",\"at\":3,\"target\":\"Chợ\",\"key\":\"k\",\"text\":\"Trùng\",\"storyTime\":\"Sáng\",\"holders\":[\"npc:1\"]}],\"sharded\":[{\"id\":\"s1\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Cùng\"},{\"id\":\"s2\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Khác\"},{\"id\":\"s3\",\"chapter\":2,\"subject\":\"B\",\"key\":\"k\",\"text\":\"B2\"},{\"id\":\"s4\",\"src\":\"origin:ch5\",\"subject\":\"C\",\"text\":\"Tương lai shard\"}],\"books\":[{\"id\":\"b1\",\"name\":\"Book không mốc\",\"value\":\"meta\"}],\"empty\":[]}";
    static readonly string[] SnapshotExpected = new[]
    {
        "{\"manifest\":{\"version\":1,\"tag\":\"c8ae69c363160e632221\",\"sourceDigest\":\"913fc10de04bd0a0ff7947128a0e88fe8e12aa17a54f0b448cfc06cd4eeefbdb\",\"horizon\":3,\"domains\":[\"glossary\",\"timeline\",\"sharded\",\"books\",\"empty\"],\"records\":8,\"health\":{\"domains\":{\"glossary\":{\"kept\":1,\"droppedFuture\":2},\"timeline\":{\"kept\":3,\"droppedFuture\":0},\"sharded\":{\"kept\":3,\"droppedFuture\":1},\"books\":{\"kept\":1,\"droppedFuture\":0},\"empty\":{\"kept\":0,\"droppedFuture\":0}},\"unmarked\":1,\"quarantined\":1,\"droppedFuture\":3,\"brokenLines\":0,\"timelineRecords\":3,\"explanations\":0,\"storyTime\":1,\"sameTargetKeyChapterGroups\":2,\"records\":8,\"horizon\":3,\"sourceDigest\":\"913fc10de04bd0a0ff7947128a0e88fe8e12aa17a54f0b448cfc06cd4eeefbdb\",\"sourceBytes\":577}},\"records\":[{\"id\":\"g1\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":1,\"subject\":\"Bến\",\"key\":null,\"text\":\"bến\",\"storyTime\":null,\"visibility\":\"public\",\"holders\":[\"*\"],\"status\":null,\"raw\":{\"id\":\"g1\",\"chapter\":1,\"target\":\"Bến\",\"value\":\"bến\",\"known\":[\"*\"]}},{\"id\":\"t1\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"t1\",\"at\":2,\"target\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến.\",\"visibility\":\"public\"}},{\"id\":\"t2\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến lần hai.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"t2\",\"at\":2,\"target\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến lần hai.\"}},{\"id\":\"t3\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":3,\"subject\":\"Chợ\",\"key\":\"k\",\"text\":\"Trùng\",\"storyTime\":\"Sáng\",\"visibility\":\"public\",\"holders\":[\"npc:1\"],\"status\":null,\"raw\":{\"id\":\"t3\",\"at\":3,\"target\":\"Chợ\",\"key\":\"k\",\"text\":\"Trùng\",\"storyTime\":\"Sáng\",\"holders\":[\"npc:1\"]}},{\"id\":\"s1\",\"domain\":\"sharded\",\"kind\":\"sharded\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Cùng\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"s1\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Cùng\"}},{\"id\":\"s2\",\"domain\":\"sharded\",\"kind\":\"sharded\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Khác\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"s2\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Khác\"}},{\"id\":\"s3\",\"domain\":\"sharded\",\"kind\":\"sharded\",\"chapter\":2,\"subject\":\"B\",\"key\":\"k\",\"text\":\"B2\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"s3\",\"chapter\":2,\"subject\":\"B\",\"key\":\"k\",\"text\":\"B2\"}},{\"id\":\"b1\",\"domain\":\"books\",\"kind\":\"books\",\"chapter\":null,\"subject\":\"Book không mốc\",\"key\":null,\"text\":\"meta\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"b1\",\"name\":\"Book không mốc\",\"value\":\"meta\"}}]}",
        "{\"manifest\":{\"version\":1,\"tag\":\"44dec7bac963c9c83ce0\",\"sourceDigest\":\"913fc10de04bd0a0ff7947128a0e88fe8e12aa17a54f0b448cfc06cd4eeefbdb\",\"horizon\":null,\"domains\":[\"glossary\",\"timeline\",\"sharded\",\"books\",\"empty\"],\"records\":11,\"health\":{\"domains\":{\"glossary\":{\"kept\":3,\"droppedFuture\":0},\"timeline\":{\"kept\":3,\"droppedFuture\":0},\"sharded\":{\"kept\":4,\"droppedFuture\":0},\"books\":{\"kept\":1,\"droppedFuture\":0},\"empty\":{\"kept\":0,\"droppedFuture\":0}},\"unmarked\":2,\"quarantined\":0,\"droppedFuture\":0,\"brokenLines\":0,\"timelineRecords\":3,\"explanations\":0,\"storyTime\":1,\"sameTargetKeyChapterGroups\":2,\"records\":11,\"horizon\":null,\"sourceDigest\":\"913fc10de04bd0a0ff7947128a0e88fe8e12aa17a54f0b448cfc06cd4eeefbdb\",\"sourceBytes\":740}},\"records\":[{\"id\":\"g1\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":1,\"subject\":\"Bến\",\"key\":null,\"text\":\"bến\",\"storyTime\":null,\"visibility\":\"public\",\"holders\":[\"*\"],\"status\":null,\"raw\":{\"id\":\"g1\",\"chapter\":1,\"target\":\"Bến\",\"value\":\"bến\",\"known\":[\"*\"]}},{\"id\":\"g2\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":4,\"subject\":\"Tương lai\",\"key\":null,\"text\":\"\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"g2\",\"chapter\":4,\"target\":\"Tương lai\"}},{\"id\":\"g3\",\"domain\":\"glossary\",\"kind\":\"glossary\",\"chapter\":null,\"subject\":\"Không mốc\",\"key\":null,\"text\":\"x\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"g3\",\"target\":\"Không mốc\",\"text\":\"x\"}},{\"id\":\"t1\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"t1\",\"at\":2,\"target\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến.\",\"visibility\":\"public\"}},{\"id\":\"t2\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến lần hai.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"t2\",\"at\":2,\"target\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến lần hai.\"}},{\"id\":\"t3\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":3,\"subject\":\"Chợ\",\"key\":\"k\",\"text\":\"Trùng\",\"storyTime\":\"Sáng\",\"visibility\":\"public\",\"holders\":[\"npc:1\"],\"status\":null,\"raw\":{\"id\":\"t3\",\"at\":3,\"target\":\"Chợ\",\"key\":\"k\",\"text\":\"Trùng\",\"storyTime\":\"Sáng\",\"holders\":[\"npc:1\"]}},{\"id\":\"s1\",\"domain\":\"sharded\",\"kind\":\"sharded\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Cùng\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"s1\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Cùng\"}},{\"id\":\"s2\",\"domain\":\"sharded\",\"kind\":\"sharded\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Khác\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"s2\",\"chapter\":1,\"subject\":\"A\",\"key\":\"k\",\"text\":\"Khác\"}},{\"id\":\"s3\",\"domain\":\"sharded\",\"kind\":\"sharded\",\"chapter\":2,\"subject\":\"B\",\"key\":\"k\",\"text\":\"B2\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"s3\",\"chapter\":2,\"subject\":\"B\",\"key\":\"k\",\"text\":\"B2\"}},{\"id\":\"s4\",\"domain\":\"sharded\",\"kind\":\"sharded\",\"chapter\":5,\"subject\":\"C\",\"key\":null,\"text\":\"Tương lai shard\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"s4\",\"src\":\"origin:ch5\",\"subject\":\"C\",\"text\":\"Tương lai shard\"}},{\"id\":\"b1\",\"domain\":\"books\",\"kind\":\"books\",\"chapter\":null,\"subject\":\"Book không mốc\",\"key\":null,\"text\":\"meta\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"b1\",\"name\":\"Book không mốc\",\"value\":\"meta\"}}]}",
        "{\"manifest\":{\"version\":1,\"tag\":\"b7789eaebdcd9a608754\",\"sourceDigest\":\"913fc10de04bd0a0ff7947128a0e88fe8e12aa17a54f0b448cfc06cd4eeefbdb\",\"horizon\":2,\"domains\":[\"timeline\"],\"records\":2,\"health\":{\"domains\":{\"timeline\":{\"kept\":2,\"droppedFuture\":1}},\"unmarked\":0,\"quarantined\":0,\"droppedFuture\":1,\"brokenLines\":0,\"timelineRecords\":2,\"explanations\":0,\"storyTime\":0,\"sameTargetKeyChapterGroups\":1,\"records\":2,\"horizon\":2,\"sourceDigest\":\"913fc10de04bd0a0ff7947128a0e88fe8e12aa17a54f0b448cfc06cd4eeefbdb\",\"sourceBytes\":170}},\"records\":[{\"id\":\"t1\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"t1\",\"at\":2,\"target\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến.\",\"visibility\":\"public\"}},{\"id\":\"t2\",\"domain\":\"timeline\",\"kind\":\"timeline\",\"chapter\":2,\"subject\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến lần hai.\",\"storyTime\":null,\"visibility\":\"public\",\"status\":null,\"raw\":{\"id\":\"t2\",\"at\":2,\"target\":\"Bến\",\"key\":\"mở\",\"text\":\"Mở bến lần hai.\"}}]}",
    };

    [Fact]
    public void BuildKnowledgeSnapshotMatchesNodeGolden()
    {
        var plan = O(SnapshotPlanJson);
        var domains = new List<(string Domain, JsonArray RawRecords)>();
        foreach (var pair in plan)
            domains.Add((pair.Key, (JsonArray)pair.Value!));
        const string digest = "913fc10de04bd0a0ff7947128a0e88fe8e12aa17a54f0b448cfc06cd4eeefbdb";
        var results = new JsonArray
        {
            WorldForgeKnowledgeCore.BuildSnapshot(domains, digest, 3),
            WorldForgeKnowledgeCore.BuildSnapshot(domains, digest, null),
            WorldForgeKnowledgeCore.BuildSnapshot(domains, digest, 2, new[] { "timeline", "shards" }),
        };
        for (var i = 0; i < SnapshotExpected.Length; i++)
            Same(SnapshotExpected[i], results[i]!);
    }
}
