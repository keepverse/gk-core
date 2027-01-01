using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class SceneLedgerSourceRevisionsTests
{
    static readonly string TurnsJson = "[{\"turn\":1,\"revision\":\"r1\",\"source\":{\"message\":\"m1\",\"swipe\":0,\"hash\":\"h1\"},\"blocks\":[{\"key\":\"1.0\",\"role\":\"player\",\"text\":\"a\"},{\"key\":\"1.1\",\"text\":\"b\",\"source\":{\"message\":\"m1b\",\"swipe\":1}}]},{\"revision\":7,\"sources\":[{\"message\":\"m2\",\"swipe\":2,\"hash\":\"h2\"},{\"message\":\"m1\",\"swipe\":0,\"hash\":\"ignored\"}],\"blocks\":[{\"key\":\"2.0\",\"role\":\"player\",\"text\":\"p\"},{\"key\":\"2.1\",\"role\":\"world\",\"text\":\"w\"}]},{\"turn\":3,\"revision\":null,\"source\":{\"message\":\"m3\",\"swipe\":0},\"blocks\":[{\"key\":\"3.0\",\"blockSource\":{\"message\":\"mb0\",\"swipe\":0},\"source\":{\"message\":\"mb1\",\"swipe\":4,\"hash\":\"hb\"}},{\"key\":\"3.1\",\"source\":{\"messageId\":\"mblk\",\"swipeIndex\":5}}]},{\"turn\":4,\"blocks\":[{\"key\":\"4.0\",\"source\":{\"messageId\":\"onlyblock\",\"swipeIndex\":1}}]},{\"turn\":5,\"source\":{\"message\":\"m5\",\"swipe\":0},\"blocks\":[]},null,{\"turn\":6,\"source\":{\"messageId\":123,\"swipeIndex\":\"2\",\"hash\":9},\"blocks\":[{\"key\":\"6.0\",\"source\":{\"id\":\"real\",\"swipe\":3}}]}]";
    static readonly string EdgeTurnsJson = "[{\"turn\":2,\"blocks\":[{\"key\":\"x\",\"source\":{\"message\":\"\",\"swipe\":0}},{\"key\":\"y\",\"source\":{\"messageId\":\"ok\",\"swipe\":-2}}]},{\"turn\":\"3\",\"blocks\":[{\"key\":\"z\",\"source\":{\"id\":\"zid\",\"swipe\":\"4.5\"}}]}]";
    static readonly string AllExpected = "[{\"messageId\":\"m1\",\"swipeIndex\":0,\"hash\":\"h1\",\"turnRevision\":\"r1\"},{\"messageId\":\"m1b\",\"swipeIndex\":1,\"hash\":\"\",\"turnRevision\":\"r1\"},{\"messageId\":\"m2\",\"swipeIndex\":2,\"hash\":\"h2\",\"turnRevision\":\"7\"},{\"messageId\":\"m3\",\"swipeIndex\":0,\"hash\":\"\",\"turnRevision\":\"null\"},{\"messageId\":\"mb1\",\"swipeIndex\":4,\"hash\":\"hb\",\"turnRevision\":\"null\"},{\"messageId\":\"mblk\",\"swipeIndex\":5,\"hash\":\"\",\"turnRevision\":\"null\"},{\"messageId\":\"onlyblock\",\"swipeIndex\":1,\"hash\":\"\",\"turnRevision\":\"\"},{\"messageId\":\"123\",\"swipeIndex\":2,\"hash\":\"\",\"turnRevision\":\"\"},{\"messageId\":\"real\",\"swipeIndex\":3,\"hash\":\"\",\"turnRevision\":\"\"}]";
    static readonly string FilteredExpected = "[{\"messageId\":\"m1\",\"swipeIndex\":0,\"hash\":\"h1\",\"turnRevision\":\"r1\"},{\"messageId\":\"m1b\",\"swipeIndex\":1,\"hash\":\"\",\"turnRevision\":\"r1\"},{\"messageId\":\"m3\",\"swipeIndex\":0,\"hash\":\"\",\"turnRevision\":\"null\"},{\"messageId\":\"mblk\",\"swipeIndex\":5,\"hash\":\"\",\"turnRevision\":\"null\"},{\"messageId\":\"onlyblock\",\"swipeIndex\":1,\"hash\":\"\",\"turnRevision\":\"\"}]";
    static readonly string EdgeExpected = "[{\"messageId\":\"ok\",\"swipeIndex\":0,\"hash\":\"\",\"turnRevision\":\"\"},{\"messageId\":\"zid\",\"swipeIndex\":0,\"hash\":\"\",\"turnRevision\":\"\"}]";
    static readonly string SameExpected = "[false,false,false,true,false,false,false,false]";

    static JsonNode N(string raw) => JsonNode.Parse(raw)!;
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static JsonArray A(string raw) => (JsonArray)JsonNode.Parse(raw)!;
    static void Same(string expected, JsonNode actual) =>
        Assert.True(JsonNode.DeepEquals(N(expected), actual), $"{actual.ToJsonString()}");

    [Fact]
    public void CollectAndSameSourceRevisionsMatchGolden()
    {
        var turns = A(TurnsJson);
        var all = SceneLedgerCore.CollectSourceRevisions(turns);
        Same(AllExpected, all);
        Same(FilteredExpected, SceneLedgerCore.CollectSourceRevisions(turns, A("""["1.1","3.1","4.0","none"]""")));
        Assert.Empty(SceneLedgerCore.CollectSourceRevisions(turns, O("""{"a":1}""")));
        Assert.Empty(SceneLedgerCore.CollectSourceRevisions(turns, A("[]")));
        Same(EdgeExpected, SceneLedgerCore.CollectSourceRevisions(A(EdgeTurnsJson), A("""["x","y","z"]""")));
        Assert.Empty(SceneLedgerCore.CollectSourceRevisions(null));
        Assert.Empty(SceneLedgerCore.CollectSourceRevisions(JsonValue.Create("bad")));
        Assert.Empty(SceneLedgerCore.CollectSourceRevisions(O("{}")));

        var ledger = new JsonObject { ["sourceRevisions"] = all.DeepClone() };
        var sameActual = new JsonArray
        {
            SceneLedgerCore.SameSourceRevisions(ledger, A(TurnsJson)),
            SceneLedgerCore.SameSourceRevisions(O("""{"sourceRevisions":[{"messageId":"m1","swipeIndex":0,"hash":"","turnRevision":"x"}]}"""), A("""[{"turn":1,"revision":"r1","source":{"message":"m1","swipe":0}}]""")),
            SceneLedgerCore.SameSourceRevisions(O("""{"sourceRevisions":[{"messageId":"m1","swipeIndex":0,"hash":"h1","turnRevision":"r1"},null]}"""), A("""[{"turn":1,"revision":"r1","source":{"message":"m1","swipe":0,"hash":"h1"}}]""")),
            SceneLedgerCore.SameSourceRevisions(O("""{"sourceRevisions":[]}"""), A("[]")),
            SceneLedgerCore.SameSourceRevisions(O("""{"sourceRevisions":[{"messageId":"m1","swipeIndex":0,"hash":null,"turnRevision":null}]}"""), A("""[{"turn":1,"revision":2,"source":{"message":"m1","swipe":0}}]""")),
            SceneLedgerCore.SameSourceRevisions(O("""{"sourceRevisions":[{"swipeIndex":0}]}"""), A("[]")),
            SceneLedgerCore.SameSourceRevisions(null, A(TurnsJson)),
            SceneLedgerCore.SameSourceRevisions(O("""{"sourceRevisions":"x"}"""), A(TurnsJson)),
        };
        Same(SameExpected, sameActual);
    }
}
