using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class SceneLedgerCoreTests
{
    static readonly string CanonExpected = "{\"a\":[{\"y\":3,\"z\":2},null],\"b\":1,\"c\":{\"a\":5,\"d\":4}}";
    static readonly string CanonJsonExpected = "{\"a\":2,\"b\":1,\"x\":null}";
    static readonly string LedgerDigestsExpected = "[\"fb4fda2948cd1c8250d476ba1f07d88651b9d5ca0a7b4ff41f6dc9e764dc8660\",\"bafebd36189ad3688b7b3915ea55d461e0bfcfbdde11e54b0a123999fb6be50f\",\"74234e98afe7498fb5daf1f36ac2d78acc339464f950703b8c019892f982b90b\",\"74234e98afe7498fb5daf1f36ac2d78acc339464f950703b8c019892f982b90b\",\"74234e98afe7498fb5daf1f36ac2d78acc339464f950703b8c019892f982b90b\",\"5a500990ba99154abecbc6da7af2caf5850e8f302b14e0e8279908829f5500c3\"]";
    static readonly string HasLedgersExpected = "[{\"schemaVersion\":1,\"digest\":\"d\",\"events\":[],\"dialogue\":[]},{\"schemaVersion\":1,\"digest\":5,\"events\":[],\"dialogue\":[]},{\"schemaVersion\":2,\"digest\":\"d\",\"events\":[],\"dialogue\":[]},{\"schemaVersion\":1,\"digest\":\"d\",\"events\":{},\"dialogue\":[]},null]";
    static readonly string QuotesExpected = "[[\"\u201ctho\u1ea1i 1\u201d\",\"\u00abtho\u1ea1i 2\u00bb\",\"\\\"tho\u1ea1i 3\\\"\",\"\u300ctho\u1ea1i 4\u300d\",\"\u300etho\u1ea1i 5\u300f\"],[],[],[\"\\\"a\\\"\",\"\\\"b\\\"\"]]";
    static readonly string N3FlagsExpected = "[false,true,true,false,true,true,true,true,false]";
    static readonly string N3MaxExpected = "[4000,4000,4000,4000,4000,1000,1000,12000,12000,2501,2501,1000]";
    static readonly string N3ConfigsExpected = "[{\"enabled\":false,\"maxChars\":4000,\"checkRequiredFacts\":false,\"povHolderId\":\"pc\"},{\"enabled\":true,\"maxChars\":4000,\"checkRequiredFacts\":false,\"povHolderId\":\"pc\"},{\"enabled\":true,\"maxChars\":5000,\"checkRequiredFacts\":true,\"povHolderId\":\"boss:1_A.b-c\"},{\"enabled\":true,\"maxChars\":3000,\"checkRequiredFacts\":true,\"povHolderId\":\"npc-2\"},{\"enabled\":true,\"maxChars\":4000,\"checkRequiredFacts\":false,\"povHolderId\":\"pc\"},{\"enabled\":true,\"maxChars\":12000,\"checkRequiredFacts\":false,\"povHolderId\":\"pc\"},{\"enabled\":true,\"maxChars\":4000,\"checkRequiredFacts\":false,\"povHolderId\":\"pc\"}]";
    static readonly string HasErrorsExpected = "[false,false,false,true]";
    static readonly string RestoreExpected = "[\"An n\u00f3i \u201cxin ch\u00e0o\u201d r\u1ed3i \u0111i.\",\"An n\u00f3i \u201cc\u00e2u hai\u201d r\u1ed3i \u0111i.\",\"An n\u00f3i \u201ckh\u00e1c\u201d r\u1ed3i \\\"kh\u00e1c\\\".\",\"A \\\"a\\\" B \u201cb\u201d C \u201cc\u201d.\",\"A \\\"a\\\" B {{line2}} C.\",\"A \\\"a\\\".\",\"A \u201cone\u201d and \u201ctwo\u201d.\"]";
    static readonly string CheckDialogueExpected = "[{\"error\":\"C\u00f3 c\u00e2u tho\u1ea1i kh\u00f4ng thu\u1ed9c ph\u1ea7n \u0111\u00e3 ch\u1ecdn.\"},{\"error\":\"\u0110o\u1ea1n v\u0103n c\u00f2n thi\u1ebfu l\u1eddi tho\u1ea1i \u0111\u00e3 ch\u1ecdn. Gi\u1eef nguy\u00ean l\u1eddi tho\u1ea1i khi s\u1eeda.\"},{\"error\":\"C\u00f3 c\u00e2u tho\u1ea1i kh\u00f4ng thu\u1ed9c ph\u1ea7n \u0111\u00e3 ch\u1ecdn.\"},{\"value\":\"ok\"},{\"value\":\"ok\"}]";

    static JsonNode N(string raw) => JsonNode.Parse(raw)!;
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static JsonArray A(string raw) => (JsonArray)JsonNode.Parse(raw)!;
    static void Same(string expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(N(expected), actual), $"{actual?.ToJsonString()}");

    [Fact]
    public void CanonDigestQuotesAndN3MatchGolden()
    {
        Same(CanonExpected, SceneLedgerCore.Canonicalize(O("""{"b":1,"a":[{"z":2,"y":3},null],"c":{"d":4,"a":5}}""")));
        Assert.Equal(CanonJsonExpected, SceneLedgerCore.CanonicalJson(O("""{"b":1,"a":2,"x":null}""")));
        var ledgers = A("""[{"schemaVersion":1,"digest":"old","b":2,"a":1,"events":[],"dialogue":[]},{"schemaVersion":2,"digest":"x"},null,"str",[1,2],{"schemaVersion":1,"digest":"d","events":[],"dialogue":[]}]""");
        Same(LedgerDigestsExpected, SceneLedgerCore.LedgerDigests(ledgers));
        Assert.True(SceneLedgerCore.HasSceneLedger(O("""{"schemaVersion":1,"digest":"d","events":[],"dialogue":[]}""")));
        Assert.False(SceneLedgerCore.HasSceneLedger(O("""{"schemaVersion":1,"digest":5,"events":[],"dialogue":[]}""")));
        Assert.False(SceneLedgerCore.HasSceneLedger(O("""{"schemaVersion":2,"digest":"d","events":[],"dialogue":[]}""")));
        Assert.False(SceneLedgerCore.HasSceneLedger(O("""{"schemaVersion":1,"digest":"d","events":{},"dialogue":[]}""")));
        Assert.False(SceneLedgerCore.HasSceneLedger(null));
        var quotes = new JsonArray();
        foreach (var s in new[] { "A “thoại 1” và «thoại 2» rồi \"thoại 3\" 「thoại 4」 『thoại 5』", "", "no quotes", "\"a\" \"b\"" })
        {
            var arr = new JsonArray();
            foreach (var x in SceneLedgerCore.Quotes(s)) arr.Add(x);
            quotes.Add(arr);
        }
        Same(QuotesExpected, quotes);

        var flagInputs = new JsonNode?[]
        {
            null, O("""{"gameExtensions":{"N3":true}}"""), O("""{"gameExtensions":{"N3":{"enabled":true}}}"""),
            O("""{"gameExtensions":{"N3":{"enabled":false}}}"""), O("""{"extensions":{"N3":true}}"""),
            O("""{"extensions":{"gameExtensions":{"N3":true}}}"""),
            O("""{"metadata":{"extensions":{"gameExtensions":{"N3":true}}}}"""),
            O("""{"N3":true}"""), O("""{"gameExtensions":{"N3":1}}"""),
        };
        var flags = new JsonArray(flagInputs.Select(i => (JsonNode?)SceneLedgerCore.N3FlagEnabled(i)).ToArray());
        Same(N3FlagsExpected, flags);

        var maxInputs = new JsonNode?[]
        {
            null, null, JsonValue.Create("abc"), JsonValue.Create(""), JsonValue.Create("  "),
            JsonValue.Create(500), JsonValue.Create(1000), JsonValue.Create(12000), JsonValue.Create(13000),
            JsonValue.Create("2500.6"), JsonValue.Create(2500.5), JsonValue.Create(999.5),
        };
        var maxes = new JsonArray(maxInputs.Select(x => (JsonNode?)JsonValue.Create(SceneLedgerCore.N3MaxChars(x))).ToArray());
        Same(N3MaxExpected, maxes);

        var configs = new JsonArray
        {
            SceneLedgerCore.N3Config(null),
            SceneLedgerCore.N3Config(O("""{"gameExtensions":{"N3":true}}""")),
            SceneLedgerCore.N3Config(O("""{"gameExtensions":{"N3":{"enabled":true,"config":{"maxChars":5000,"checkRequiredFacts":true,"povHolderId":" boss:1_A.b-c "}}}}""")),
            SceneLedgerCore.N3Config(O("""{"extensions":{"gameExtensions":{"N3":{"enabled":true,"config":{"requiredFacts":true,"pov":"npc-2","maxChars":"3000"}}}}}""")),
            SceneLedgerCore.N3Config(O("""{"metadata":{"extensions":{"N3":{"enabled":true,"config":{"povHolderId":"","pov":"bad id!"}}}}}""")),
            SceneLedgerCore.N3Config(O("""{"gameExtensions":{"N3":{"enabled":true,"config":{"povHolderId":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","maxChars":99999}}}}""")),
            SceneLedgerCore.N3Config(O("""{"gameExtensions":{"N3":{"enabled":true,"config":{"povHolderId":5,"pov":"ok:9"}}}}""")),
        };
        Same(N3ConfigsExpected, configs);
        Assert.False(SceneLedgerCore.HasAdaptationErrors(null));
        Assert.False(SceneLedgerCore.HasAdaptationErrors(new JsonArray()));
        Assert.False(SceneLedgerCore.HasAdaptationErrors(A("""[{"severity":"warning"}]""")));
        Assert.True(SceneLedgerCore.HasAdaptationErrors(A("""[{"severity":"error"}]""")));
    }

    [Fact]
    public void N3ConfigBudgetOverridesUsePromptBudgetDefaults()
    {
        Assert.Equal(4000, SceneLedgerCore.N3Config(O("""{"gameExtensions":{"N3":{"enabled":true,"config":{"maxChars":5000}}},"gamePromptBudget":{"writerMaxChars":6000}}"""))["maxChars"]!.GetValue<double>());
        Assert.Equal(2500, SceneLedgerCore.N3Config(O("""{"gameExtensions":{"N3":{"enabled":true}},"promptBudget":{"perBlockMaxChars":{"SCENE_LEDGER":2500}}}"""))["maxChars"]!.GetValue<double>());
        Assert.Equal(5500, SceneLedgerCore.N3Config(O("""{"metadata":{"promptBudget":{"writerMaxChars":5500,"perBlockMaxChars":{"SCENE_LEDGER":0}}}}"""))["maxChars"]!.GetValue<double>());
        Assert.Equal(4000, SceneLedgerCore.N3Config(O("""{"gamePromptBudget":{"writerMaxChars":5000}}"""))["maxChars"]!.GetValue<double>());
    }

    [Fact]
    public void RestoreAndCheckDialogueMatchGolden()
    {
        var restore = new JsonArray
        {
            SceneLedgerCore.RestoreDialogue("An nói \"xin chào\" rồi đi.", new JsonArray("“xin chào”")),
            SceneLedgerCore.RestoreDialogue("An nói {{line1}} rồi đi.", new JsonArray("“câu hai”")),
            SceneLedgerCore.RestoreDialogue("An nói «khác» rồi \"khác\".", new JsonArray("“khác”")),
            SceneLedgerCore.RestoreDialogue("A \"a\" B \"b\" C \"c\".", new JsonArray("“b”", "“c”")),
            SceneLedgerCore.RestoreDialogue("A \"a\" B {{line2}} C.", new JsonArray("“khác”", "“c”")),
            SceneLedgerCore.RestoreDialogue("A \"a\".", new JsonArray()),
            SceneLedgerCore.RestoreDialogue("A \"one\" and \"two\".", new JsonArray("“one”", "“two”")),
        };
        Same(RestoreExpected, restore);

        var results = new JsonArray();
        object? Run(Action act)
        {
            try { act(); return new JsonObject { ["value"] = "ok" }; }
            catch (SceneLedgerValidationException e) { return new JsonObject { ["error"] = e.Message }; }
        }
        results.Add((JsonNode?)Run(() => SceneLedgerCore.CheckDialogue(O("""{"beats":[{"text":"“a” \"b\""},{"text":"«c»"}]}"""), "x \"b\" y «c» z “a”")));
        results.Add((JsonNode?)Run(() => SceneLedgerCore.CheckDialogue(O("""{"beats":[{"text":"“a”"}]}"""), "no")));
        results.Add((JsonNode?)Run(() => SceneLedgerCore.CheckDialogue(O("""{"beats":[{"text":"“a”"}]}"""), "“a” “b”")));
        results.Add((JsonNode?)Run(() => SceneLedgerCore.CheckDialogue(O("""{"beats":[{"text":"“a”"}]}"""), "“a”")));
        results.Add((JsonNode?)Run(() => SceneLedgerCore.CheckDialogue(O("""{"beats":[]}"""), "")));
        Same(CheckDialogueExpected, results);
    }
}
