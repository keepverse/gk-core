using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class StudioStoryWorkflowCoreTests
{
    static readonly string FixtureJson = "{\"inputs\":{\"material\":{\"src\":{\"session\":\"s1\",\"branch\":\"b1\",\"turns\":[]},\"store\":{\"r1\":{\"id\":\"r1\",\"hidden\":false,\"revision\":2,\"session\":\"s1\",\"branch\":\"b1\",\"from\":1,\"to\":3,\"blocks\":[{\"turn\":1,\"key\":\"1.0\",\"text\":\"a\",\"speaker\":\"An\"},{\"turn\":1,\"key\":\"1.1\",\"text\":\"b\"}]},\"r2\":{\"id\":\"r2\",\"hidden\":false,\"revision\":\"3\",\"session\":\"s1\",\"branch\":\"b1\",\"from\":3,\"to\":5,\"blocks\":[{\"key\":\"2.0\",\"text\":\"c\"},{\"turn\":2,\"key\":\"2.1\",\"text\":\"d\",\"speaker\":\"Bình\"}]},\"rHidden\":{\"id\":\"rHidden\",\"hidden\":true,\"revision\":1,\"session\":\"s1\",\"branch\":\"b1\",\"from\":6,\"to\":7,\"blocks\":[]},\"rOtherSession\":{\"id\":\"rOtherSession\",\"hidden\":false,\"revision\":1,\"session\":\"s2\",\"branch\":\"b1\",\"from\":6,\"to\":7,\"blocks\":[]},\"rOtherBranch\":{\"id\":\"rOtherBranch\",\"hidden\":false,\"revision\":1,\"session\":\"s1\",\"branch\":\"b2\",\"from\":6,\"to\":7,\"blocks\":[]},\"rOverlap\":{\"id\":\"rOverlap\",\"hidden\":false,\"revision\":1,\"session\":\"s1\",\"branch\":\"b1\",\"from\":2,\"to\":8,\"blocks\":[]},\"rEqualFrom\":{\"id\":\"rEqualFrom\",\"hidden\":false,\"revision\":1,\"session\":\"s1\",\"branch\":\"b1\",\"from\":5,\"to\":8,\"blocks\":[]}},\"refs\":[[{\"id\":\"r1\",\"revision\":2,\"summary\":\"1\"}],[{\"id\":\"r1\",\"revision\":2,\"summary\":\"1.1\"},{\"id\":\"r2\",\"revision\":\"3\"}],[{\"id\":\"r1\",\"revision\":\"2\"}],[{\"id\":\"rHidden\",\"revision\":1}],[{\"id\":\"rOtherSession\",\"revision\":1}],[{\"id\":\"rOtherBranch\",\"revision\":1}],[{\"id\":\"missing\",\"revision\":1}],[],\"bad\",[{\"id\":\"r1\",\"revision\":2},{\"id\":\"rOverlap\",\"revision\":1}],[{\"id\":\"r2\",\"revision\":\"3\"},{\"id\":\"rEqualFrom\",\"revision\":1}]]},\"adapt\":[[[],[]],[null,[\"d1\"]],[[{\"severity\":\"error\",\"code\":\"x\"},{\"severity\":\"warning\"},null,{\"severity\":\"other\"}],[\"d1\"]],[[{\"severity\":\"error\"},{\"severity\":\"error\"}],[\"d1\",\"d2\",\"d3\"]],[\"bad\",[\"d1\",\"d2\"]]],\"n3\":[null,{},{\"extensions\":{\"N3\":true}},{\"extensions\":{\"N3\":{\"enabled\":true}}},{\"extensions\":{\"N3\":false}}],\"draft\":[[{},{\"extensions\":{\"N3\":true}},[]],[null,{\"extensions\":{\"N3\":true}},[]],[{\"ledger\":null},{\"extensions\":{\"N3\":true}},[]],[{\"ledger\":{\"schemaVersion\":1,\"digest\":\"ldg\",\"fromTurn\":1,\"toTurn\":2,\"povHolderId\":\"pc\",\"clockMinutes\":30,\"placeId\":\"p1\",\"timeLabel\":\"sáng\",\"excluded\":[\"hit\"],\"events\":[{\"id\":\"e1\",\"kind\":\"move\",\"visibility\":\"public\",\"outcome\":\"moved\"},{\"id\":\"e2\",\"kind\":\"inventory\",\"visibility\":\"public\",\"outcome\":\"add\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"text\":\"Mặt trời\",\"eventId\":\"e1\"}]},\"ledgerDigest\":\"draft-dig\",\"blocks\":[{\"key\":\"1.0\",\"turn\":1,\"original\":\"“Xin chào”\",\"text\":\"“Xin chào” đây\",\"speaker\":\"An\"},{\"key\":\"1.1\",\"turn\":2,\"text\":\"Không dấu\",\"speaker\":\"\"},{\"key\":\"1.2\",\"text\":5,\"original\":null}]},{\"extensions\":{\"N3\":true}},[]],[{\"ledger\":{\"schemaVersion\":1,\"digest\":5,\"fromTurn\":1,\"toTurn\":2,\"povHolderId\":\"pc\",\"clockMinutes\":1.5,\"placeId\":\"\",\"timeLabel\":\"\",\"excluded\":\"bad\",\"events\":[{\"kind\":\"body\",\"visibility\":\"public\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"text\":\"Mặt trời\",\"eventId\":\"e1\"}]},\"blocks\":[],\"ledgerDigest\":null},{\"extensions\":{\"N3\":{\"enabled\":true,\"config\":{\"maxChars\":120,\"checkRequiredFacts\":true}}}},[{\"code\":\"required_fact_missing\",\"quote\":\"thiếu “Mặt trời”\",\"severity\":\"warning\",\"eventId\":\"e1\"}]],[{\"ledger\":{\"schemaVersion\":1,\"digest\":\"ldg\",\"fromTurn\":1,\"toTurn\":2,\"povHolderId\":\"pc\",\"clockMinutes\":0,\"placeId\":\"\",\"timeLabel\":\"\",\"excluded\":[\"hit\"],\"events\":[],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"text\":\"Mặt trời\",\"eventId\":\"e1\"}]},\"blocks\":null},{},[]],[{\"ledger\":{\"schemaVersion\":1,\"digest\":\"ldg\",\"fromTurn\":1,\"toTurn\":2,\"povHolderId\":\"pc\",\"clockMinutes\":null,\"placeId\":\"\",\"timeLabel\":\"\",\"excluded\":[\"hit\"],\"events\":[{\"kind\":\"action\",\"visibility\":\"public\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"text\":\"Mặt trời\",\"eventId\":\"e1\"}]}},{},[]],[{\"ledger\":{\"schemaVersion\":1,\"digest\":\"led\",\"fromTurn\":1,\"toTurn\":2,\"povHolderId\":\"pc\",\"clockMinutes\":30,\"placeId\":\"p1\",\"timeLabel\":\"sáng\",\"excluded\":[\"hit\"],\"events\":[{\"id\":\"e1\",\"kind\":\"move\",\"visibility\":\"public\",\"outcome\":\"moved\"},{\"id\":\"e2\",\"kind\":\"inventory\",\"visibility\":\"public\",\"outcome\":\"add\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"text\":\"Mặt trời\",\"eventId\":\"e1\"}]},\"ledgerDigest\":\"override\",\"blocks\":[{\"key\":\"x\",\"text\":\"“Xin chào” mất 5 phút\"}]},{},[{\"code\":\"invented_cost\",\"quote\":\"“Xin chào” mất 5 phút\",\"severity\":\"warning\"}]],[{\"ledger\":{\"schemaVersion\":1,\"digest\":\"led2\",\"fromTurn\":1,\"toTurn\":2,\"povHolderId\":\"pc\",\"clockMinutes\":30,\"placeId\":\"p1\",\"timeLabel\":\"sáng\",\"excluded\":[\"hit\"],\"events\":[{\"id\":\"e1\",\"kind\":\"move\",\"visibility\":\"public\",\"outcome\":\"moved\"},{\"id\":\"e2\",\"kind\":\"inventory\",\"visibility\":\"public\",\"outcome\":\"add\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"text\":\"Mặt trời\",\"eventId\":\"e1\"}]},\"ledgerDigest\":null,\"blocks\":[{\"key\":\"x\",\"text\":\"hello\"}]},{},[]]],\"rows\":[{\"extra\":{\"a\":1}},{\"extra\":\"{\\\"a\\\":1,\\\"hidden\\\":true}\"},{\"extra\":\"\"},{\"extra\":\"bad\"},{\"extra\":\"[1,2]\"},{\"extra\":null},null,{}],\"rowCases\":[{\"role\":\"user\",\"id\":\"m1\",\"content\":\"hello\",\"extra\":{}},{\"role\":\"assistant\",\"id\":\"m2\",\"content\":\"hi\",\"extra\":\"{\\\"hiddenFromUser\\\":true}\"},{\"role\":\"assistant\",\"id\":\"m3\",\"content\":\"hi\",\"extra\":\"{\\\"commandOnly\\\":true}\"},{\"role\":\"assistant\",\"id\":\"m4\",\"content\":\"hi\",\"extra\":\"{\\\"isPrivate\\\":true}\"},{\"role\":\"assistant\",\"id\":\"m5\",\"content\":\"hi\",\"extra\":\"{\\\"isOoc\\\":true}\"},{\"role\":\"assistant\",\"id\":\"m6\",\"content\":\"hi\",\"extra\":\"{\\\"private\\\":true}\"},{\"role\":\"assistant\",\"id\":\"m7\",\"content\":\"hi\",\"extra\":\"{\\\"whisperTarget\\\":\\\"x\\\"}\"},{\"role\":\"assistant\",\"id\":\"m8\",\"content\":\"hi\",\"extra\":\"bad json\"},{\"role\":\"assistant\",\"id\":\"m9\",\"content\":\"hi\",\"extra\":\"\"},{\"role\":\"assistant\",\"id\":\"\",\"content\":\"hi\"},{\"role\":\"assistant\",\"id\":\"m10\",\"content\":5},{\"role\":\"system\",\"id\":\"m11\",\"content\":\"hi\"},{\"role\":\"assistant\",\"id\":5,\"content\":\"hi\",\"extra\":\"[1]\"},{\"role\":\"assistant\",\"id\":\"m12\",\"content\":\"hi\",\"extra\":\"{\\\"a\\\":1}\"},{\"role\":\"assistant\",\"id\":\"m13\",\"content\":\"hi\",\"extra\":null}],\"quoted\":[[\"A “hello” B\",\"hello\"],[\"A «hello» B\",\"hello\"],[\"A \\\"hello\\\" B\",\"hello\"],[\"A 「hello」 B\",\"hello\"],[\"A 『hello』 B\",\"hello\"],[\"A “hello” and «hello»\",\"hello\"],[\"no quotes\",\"hello\"],[\"\",\"\"]],\"same\":[[{\"revision\":1},{\"revision\":\"r2\"},{},null,{\"revision\":3}],[[],[{\"evidence\":[{\"turn\":1,\"revision\":1}]}],[{\"evidence\":[{\"turn\":1,\"revision\":2}]}],[{\"evidence\":[{\"turn\":2,\"revision\":\"r2\"}]}],[{\"evidence\":[{\"turn\":4,\"revision\":3}]}],[{\"evidence\":[{\"turn\":3}]}],[{\"evidence\":[{\"turn\":4}]}],[{\"evidence\":[]},{\"evidence\":[{\"turn\":1,\"revision\":1},{\"turn\":2,\"revision\":\"r2\"}]}],[{\"evidence\":[{\"turn\":1,\"revision\":null}]}]]],\"range\":{\"src\":{\"turns\":[{\"turn\":1},{\"turn\":2},{\"turn\":3},{\"turn\":4}]},\"cases\":[[1,1],[1,4],[2,3],[3,2],[0,1],[1,5],[\"1\",2],[1,1.5],[null,2]],\"badSrc\":{\"turns\":\"bad\"}}},\"outputs\":{\"material\":[{\"value\":[{\"id\":\"r1\",\"revision\":2,\"from\":1,\"to\":3,\"beats\":[{\"turn\":1,\"key\":\"1.0\",\"text\":\"a\",\"name\":\"An\",\"mode\":\"full\",\"speaker\":\"player\"},{\"turn\":1,\"key\":\"1.1\",\"text\":\"b\",\"mode\":\"full\",\"speaker\":\"world\"}]}]},{\"error\":\"Chọn các cảnh theo thời gian, không chồng lượt.\"},{\"error\":\"Nguồn đã đổi hoặc không thuộc nhánh này.\"},{\"error\":\"Nguồn đã đổi hoặc không thuộc nhánh này.\"},{\"error\":\"Nguồn đã đổi hoặc không thuộc nhánh này.\"},{\"error\":\"Nguồn đã đổi hoặc không thuộc nhánh này.\"},{\"error\":\"Nguồn đã đổi hoặc không thuộc nhánh này.\"},{\"error\":\"Chọn các cảnh cho chương.\"},{\"error\":\"Chọn các cảnh cho chương.\"},{\"error\":\"Chọn các cảnh theo thời gian, không chồng lượt.\"},{\"error\":\"Chọn các cảnh theo thời gian, không chồng lượt.\"}],\"adapt\":[{\"checked\":{\"ledgerDigest\":null,\"issueCount\":0,\"issues\":[],\"severityCounts\":{\"error\":0,\"warning\":0}}},{\"checked\":{\"ledgerDigest\":\"d1\",\"issueCount\":0,\"issues\":[],\"severityCounts\":{\"error\":0,\"warning\":0}}},{\"checked\":{\"ledgerDigest\":\"d1\",\"issueCount\":4,\"issues\":[{\"severity\":\"error\",\"code\":\"x\"},{\"severity\":\"warning\"},null,{\"severity\":\"other\"}],\"severityCounts\":{\"error\":1,\"warning\":3}}},{\"checked\":{\"ledgerDigest\":\"808923504d2120e177a4555278f2a4f24c0b817ddde483445f2659062e34df46\",\"issueCount\":2,\"issues\":[{\"severity\":\"error\"},{\"severity\":\"error\"}],\"severityCounts\":{\"error\":2,\"warning\":0}}},{\"checked\":{\"ledgerDigest\":\"16d8e8df132660fe39edba9250c85cd85de919c95eadc39fc0bab433632f7c5c\",\"issueCount\":0,\"issues\":[],\"severityCounts\":{\"error\":0,\"warning\":0}}}],\"n3\":[false,false,true,true,false],\"draft\":[{\"issues\":[],\"adaptation\":null,\"writerInput\":null,\"snapshot\":{\"present\":false}},{\"issues\":[],\"adaptation\":null,\"writerInput\":null,\"snapshot\":{\"present\":false}},{\"issues\":[],\"adaptation\":null,\"writerInput\":null,\"snapshot\":{\"present\":false}},{\"issues\":[],\"adaptation\":{\"checked\":{\"ledgerDigest\":\"draft-dig\",\"issueCount\":0,\"issues\":[],\"severityCounts\":{\"error\":0,\"warning\":0}}},\"writerInput\":{\"maxChars\":4000,\"text\":\"SCENE_LEDGER (writer, pov=pc): turn 1–2; time sáng; place p1\\nmove: moved\\ninventory: add\\ndialogue ?: “Xin chào”\\nfact [e1]: Mặt trời\",\"facts\":{\"schemaVersion\":1,\"povHolderId\":\"pc\",\"fromTurn\":1,\"toTurn\":2,\"placeId\":\"p1\",\"timeLabel\":\"sáng\",\"clockMinutes\":30,\"events\":[{\"kind\":\"move\",\"outcome\":\"moved\"},{\"kind\":\"inventory\",\"outcome\":\"add\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"eventId\":\"e1\",\"text\":\"Mặt trời\"}]},\"omitted\":[],\"excluded\":[\"hit\"]},\"snapshot\":{\"present\":true}},{\"issues\":[{\"code\":\"required_fact_missing\",\"quote\":\"thiếu “Mặt trời”\",\"severity\":\"warning\",\"eventId\":\"e1\"}],\"adaptation\":{\"checked\":{\"ledgerDigest\":null,\"issueCount\":1,\"issues\":[{\"code\":\"required_fact_missing\",\"quote\":\"thiếu “Mặt trời”\",\"severity\":\"warning\",\"eventId\":\"e1\"}],\"severityCounts\":{\"error\":0,\"warning\":1}}},\"writerInput\":{\"maxChars\":1000,\"text\":\"SCENE_LEDGER (writer, pov=pc): turn 1–2\\nbody: changed\\ndialogue ?: “Xin chào”\\nfact [e1]: Mặt trời\",\"facts\":{\"schemaVersion\":1,\"povHolderId\":\"pc\",\"fromTurn\":1,\"toTurn\":2,\"events\":[{\"kind\":\"body\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"eventId\":\"e1\",\"text\":\"Mặt trời\"}]},\"omitted\":[],\"excluded\":[]},\"snapshot\":{\"present\":true}},{\"issues\":[],\"adaptation\":{\"checked\":{\"ledgerDigest\":\"ldg\",\"issueCount\":0,\"issues\":[],\"severityCounts\":{\"error\":0,\"warning\":0}}},\"writerInput\":{\"maxChars\":4000,\"text\":\"SCENE_LEDGER (writer, pov=pc): turn 1–2\\ndialogue ?: “Xin chào”\\nfact [e1]: Mặt trời\",\"facts\":{\"schemaVersion\":1,\"povHolderId\":\"pc\",\"fromTurn\":1,\"toTurn\":2,\"clockMinutes\":0,\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"eventId\":\"e1\",\"text\":\"Mặt trời\"}]},\"omitted\":[],\"excluded\":[\"hit\"]},\"snapshot\":{\"present\":true}},{\"issues\":[],\"adaptation\":{\"checked\":{\"ledgerDigest\":\"ldg\",\"issueCount\":0,\"issues\":[],\"severityCounts\":{\"error\":0,\"warning\":0}}},\"writerInput\":{\"maxChars\":4000,\"text\":\"SCENE_LEDGER (writer, pov=pc): turn 1–2\\naction: changed\\ndialogue ?: “Xin chào”\\nfact [e1]: Mặt trời\",\"facts\":{\"schemaVersion\":1,\"povHolderId\":\"pc\",\"fromTurn\":1,\"toTurn\":2,\"events\":[{\"kind\":\"action\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"eventId\":\"e1\",\"text\":\"Mặt trời\"}]},\"omitted\":[],\"excluded\":[\"hit\"]},\"snapshot\":{\"present\":false}},{\"issues\":[{\"code\":\"invented_cost\",\"quote\":\"“Xin chào” mất 5 phút\",\"severity\":\"warning\"}],\"adaptation\":{\"checked\":{\"ledgerDigest\":\"override\",\"issueCount\":1,\"issues\":[{\"code\":\"invented_cost\",\"quote\":\"“Xin chào” mất 5 phút\",\"severity\":\"warning\"}],\"severityCounts\":{\"error\":0,\"warning\":1}}},\"writerInput\":{\"maxChars\":4000,\"text\":\"SCENE_LEDGER (writer, pov=pc): turn 1–2; time sáng; place p1\\nmove: moved\\ninventory: add\\ndialogue ?: “Xin chào”\\nfact [e1]: Mặt trời\",\"facts\":{\"schemaVersion\":1,\"povHolderId\":\"pc\",\"fromTurn\":1,\"toTurn\":2,\"placeId\":\"p1\",\"timeLabel\":\"sáng\",\"clockMinutes\":30,\"events\":[{\"kind\":\"move\",\"outcome\":\"moved\"},{\"kind\":\"inventory\",\"outcome\":\"add\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"eventId\":\"e1\",\"text\":\"Mặt trời\"}]},\"omitted\":[],\"excluded\":[\"hit\"]},\"snapshot\":{\"present\":true}},{\"issues\":[],\"adaptation\":{\"checked\":{\"ledgerDigest\":\"led2\",\"issueCount\":0,\"issues\":[],\"severityCounts\":{\"error\":0,\"warning\":0}}},\"writerInput\":{\"maxChars\":4000,\"text\":\"SCENE_LEDGER (writer, pov=pc): turn 1–2; time sáng; place p1\\nmove: moved\\ninventory: add\\ndialogue ?: “Xin chào”\\nfact [e1]: Mặt trời\",\"facts\":{\"schemaVersion\":1,\"povHolderId\":\"pc\",\"fromTurn\":1,\"toTurn\":2,\"placeId\":\"p1\",\"timeLabel\":\"sáng\",\"clockMinutes\":30,\"events\":[{\"kind\":\"move\",\"outcome\":\"moved\"},{\"kind\":\"inventory\",\"outcome\":\"add\"}],\"dialogue\":[{\"text\":\"“Xin chào”\"}],\"requiredFacts\":[{\"eventId\":\"e1\",\"text\":\"Mặt trời\"}]},\"omitted\":[],\"excluded\":[\"hit\"]},\"snapshot\":{\"present\":true}}],\"rows\":[{\"a\":1},{\"a\":1,\"hidden\":true},{},{},{},{},{},{}],\"publicRows\":[true,false,false,false,false,false,false,false,true,false,false,false,true,true,true],\"quoted\":[\"“hello”\",\"«hello»\",\"\\\"hello\\\"\",\"「hello」\",\"『hello』\",\"“hello”\",\"hello\",\"\"],\"same\":[true,true,false,true,false,true,true,true,false],\"range\":[{\"value\":[{\"turn\":1}]},{\"value\":[{\"turn\":1},{\"turn\":2},{\"turn\":3},{\"turn\":4}]},{\"value\":[{\"turn\":2},{\"turn\":3}]},{\"error\":\"Chọn các lượt đã chơi trong nhánh này.\"},{\"error\":\"Chọn các lượt đã chơi trong nhánh này.\"},{\"error\":\"Chọn các lượt đã chơi trong nhánh này.\"},{\"error\":\"Chọn các lượt đã chơi trong nhánh này.\"},{\"error\":\"Chọn các lượt đã chơi trong nhánh này.\"},{\"error\":\"Chọn các lượt đã chơi trong nhánh này.\"}],\"rangeBad\":{\"value\":\"b\"}}}";
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static JsonObject Fixture() => O(FixtureJson);
    static void Same(JsonNode expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"{actual?.ToJsonString()}");

    [Fact]
    public void ChaptersCandidatesAndNativeHelpersMatchNodeGolden()
    {
        var fixture = Fixture();
        var inputs = (JsonObject)fixture["inputs"]!;
        var outputs = (JsonObject)fixture["outputs"]!;

        var matIn = (JsonObject)inputs["material"]!;
        var matOut = new JsonArray();
        foreach (var refs in (JsonArray)matIn["refs"]!)
        {
            try
            {
                var value = SceneLedgerCore.ChapterMaterial((JsonObject)matIn["src"]!, (JsonObject)matIn["store"]!, refs);
                matOut.Add(new JsonObject { ["value"] = value });
            }
            catch (SceneLedgerValidationException e)
            {
                matOut.Add(new JsonObject { ["error"] = e.Message });
            }
        }
        Same(outputs["material"]!, matOut);

        var adaptOut = new JsonArray();
        foreach (var row in (JsonArray)inputs["adapt"]!)
        {
            var c = (JsonArray)row!;
            adaptOut.Add(SceneLedgerCore.ChapterAdaptationSummary(c[0], c[1]));
        }
        Same(outputs["adapt"]!, adaptOut);

        var n3Out = new JsonArray();
        foreach (var row in (JsonArray)inputs["n3"]!)
            n3Out.Add(SceneLedgerCore.N3EnabledFor(row));
        Same(outputs["n3"]!, n3Out);

        var draftOut = new JsonArray();
        foreach (var row in (JsonArray)inputs["draft"]!)
        {
            var c = (JsonArray)row!;
            draftOut.Add(SceneLedgerCore.DraftAdaptation(c[0], c[1], c.Count > 2 ? c[2] as JsonArray : null));
        }
        Same(outputs["draft"]!, draftOut);

        var rowsOut = new JsonArray();
        foreach (var row in (JsonArray)inputs["rows"]!)
            rowsOut.Add(SceneLedgerCore.RowExtra(row));
        Same(outputs["rows"]!, rowsOut);

        var publicOut = new JsonArray();
        foreach (var row in (JsonArray)inputs["rowCases"]!)
            publicOut.Add(SceneLedgerCore.PublicRow(row));
        Same(outputs["publicRows"]!, publicOut);

        var quotedOut = new JsonArray();
        foreach (var row in (JsonArray)inputs["quoted"]!)
        {
            var c = (JsonArray)row!;
            quotedOut.Add(SceneLedgerCore.QuotedBody(c[0]!.GetValue<string>(), c[1]!.GetValue<string>()));
        }
        Same(outputs["quoted"]!, quotedOut);

        var sameIn = (JsonArray)inputs["same"]!;
        var sameOut = new JsonArray();
        foreach (var drafts in (JsonArray)sameIn[1]!)
            sameOut.Add(SceneLedgerCore.SameSources(sameIn[0], drafts));
        Same(outputs["same"]!, sameOut);

        var rangeIn = (JsonObject)inputs["range"]!;
        var rangeOut = new JsonArray();
        foreach (var row in (JsonArray)rangeIn["cases"]!)
        {
            var c = (JsonArray)row!;
            try
            {
                var value = SceneLedgerCore.NativeRange(rangeIn["src"], c[0], c[1]);
                rangeOut.Add(new JsonObject { ["value"] = value });
            }
            catch (SceneLedgerValidationException e)
            {
                rangeOut.Add(new JsonObject { ["error"] = e.Message });
            }
        }
        Same(outputs["range"]!, rangeOut);
        var bad = SceneLedgerCore.NativeRange(rangeIn["badSrc"], 1, 1);
        Same(outputs["rangeBad"]!, new JsonObject { ["value"] = bad });
    }
}
