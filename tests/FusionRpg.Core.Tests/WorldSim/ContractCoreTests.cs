using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.4-3b parity with snapshot <c>shared/features/ext/economy.ts</c> contracts section
/// (lines 464–1066): normalize, evidence from resolved tags/action receipts, fail/remap/
/// offer/accept/cancel/add/settle contracts, prompt text. Golden vectors from snapshot TS
/// under Node 25. Prose is never evidence (structured tags/receipts only).
/// </summary>
public class ContractCoreTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonArray Arr(string json) => JsonNode.Parse(json)!.AsArray();
    static JsonObject Merge(string baseJson, string extra = "")
    {
        var obj = Obj(baseJson);
        var clean = extra.TrimStart(',');
        if (clean.Length > 0)
            foreach (var pair in Obj("{" + clean + "}"))
                obj[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
        return obj;
    }
    static JsonObject Con(string extra = "")
    {
        var obj = Merge("{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]}", extra);
        return obj;
    }
    static JsonObject State(params JsonObject[] contracts)
    {
        var arr = new JsonArray();
        foreach (var contract in contracts) arr.Add(JsonNode.Parse(contract.ToJsonString()));
        return new JsonObject { ["version"] = 1, ["contracts"] = arr };
    }
    static JsonObject Clone(JsonNode? node) => node is null ? null! : JsonNode.Parse(node.ToJsonString())!.AsObject();

    static readonly string[] NormEcoExpected = { "{\"version\":1,\"accounts\":[],\"haggles\":{}}", "{\"version\":1,\"accounts\":[],\"haggles\":{}}", "{\"version\":1,\"accounts\":[],\"haggles\":{}}", "{\"version\":1,\"transfers\":[{\"id\":1}],\"cargoDeclines\":[\"a\",2],\"accounts\":[{\"id\":\"acc\"}],\"haggles\":{\"m\":{\"patience\":1}},\"conditions\":[{\"day\":1}],\"lastTickMinute\":0,\"trades\":{\"t\":{\"ok\":true}}}", "{\"version\":1,\"accounts\":[],\"haggles\":{}}", "{\"version\":1,\"accounts\":[],\"haggles\":{},\"lastTickMinute\":3.5}" };
    static readonly string[] NormConExpected = { "{\"version\":1,\"contracts\":[]}", "{\"version\":1,\"contracts\":[]}", "{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]},{\"id\":\"c2\",\"extra\":1}]}", "{\"version\":1,\"contracts\":[]}" };
    static readonly string[] EvTagsExpected = { "[{\"receiptId\":\"tag:m1:2:0\",\"messageId\":\"m1\",\"swipeIndex\":2,\"turn\":\"t1\",\"tag\":\"give\",\"item\":\"ale\",\"count\":2,\"sender\":\"pc\",\"recipient\":\"npc:inn\",\"atMinute\":50},{\"receiptId\":\"tag:m1:2:1\",\"messageId\":\"m1\",\"swipeIndex\":2,\"turn\":\"t1\",\"tag\":\"add\",\"item\":\"wood\",\"count\":3,\"recipient\":\"pc\",\"atMinute\":50},{\"receiptId\":\"tag:m1:2:2\",\"messageId\":\"m1\",\"swipeIndex\":2,\"turn\":\"t1\",\"tag\":\"use\",\"item\":\"key\",\"count\":1,\"sender\":\"pc\",\"atMinute\":50},{\"receiptId\":\"tag:m1:2:3\",\"messageId\":\"m1\",\"swipeIndex\":2,\"turn\":\"t1\",\"tag\":\"remove\",\"item\":\"coin\",\"count\":1,\"recipient\":\"bob\",\"atMinute\":50},{\"receiptId\":\"tag:m1:2:6\",\"messageId\":\"m1\",\"swipeIndex\":2,\"turn\":\"t1\",\"tag\":\"add\",\"item\":\"x\",\"count\":1.9,\"recipient\":\"carol\",\"atMinute\":50},{\"receiptId\":\"tag:m1:2:7\",\"messageId\":\"m1\",\"swipeIndex\":2,\"turn\":\"t1\",\"tag\":\"give\",\"item\":\"x\",\"count\":1,\"atMinute\":50}]", "[{\"receiptId\":\"tag:m2:0:0\",\"messageId\":\"m2\",\"swipeIndex\":0,\"tag\":\"give\",\"item\":\"ale\",\"count\":2,\"sender\":\"pc\",\"recipient\":\"npc:inn\"},{\"receiptId\":\"tag:m2:0:1\",\"messageId\":\"m2\",\"swipeIndex\":0,\"tag\":\"add\",\"item\":\"wood\",\"count\":3,\"recipient\":\"pc\"},{\"receiptId\":\"tag:m2:0:2\",\"messageId\":\"m2\",\"swipeIndex\":0,\"tag\":\"use\",\"item\":\"key\",\"count\":1,\"sender\":\"pc\"},{\"receiptId\":\"tag:m2:0:3\",\"messageId\":\"m2\",\"swipeIndex\":0,\"tag\":\"remove\",\"item\":\"coin\",\"count\":1,\"recipient\":\"bob\"},{\"receiptId\":\"tag:m2:0:6\",\"messageId\":\"m2\",\"swipeIndex\":0,\"tag\":\"add\",\"item\":\"x\",\"count\":1.9,\"recipient\":\"carol\"},{\"receiptId\":\"tag:m2:0:7\",\"messageId\":\"m2\",\"swipeIndex\":0,\"tag\":\"give\",\"item\":\"x\",\"count\":1}]", "[{\"receiptId\":\"tag::0:0\",\"messageId\":\"\",\"swipeIndex\":0,\"tag\":\"give\",\"item\":\"ale\",\"count\":1,\"atMinute\":0}]", "[]" };
    static readonly string[] EvReceiptExpected = { "[]", "[]", "[]", "[]", "[]", "[{\"receiptId\":\"r1\",\"messageId\":\"m1\",\"swipeIndex\":2,\"turn\":\"m1:2\",\"tag\":\"action\",\"item\":\"Attack n1 n2\",\"itemId\":\"act:1\",\"count\":3,\"atMinute\":12}]", "[]", "[{\"receiptId\":\"a1:qh\",\"messageId\":\"mm\",\"swipeIndex\":0,\"turn\":\"mm:0\",\"tag\":\"action\",\"count\":1}]", "[{\"receiptId\":\"r2\",\"messageId\":\"anchor\",\"swipeIndex\":0,\"turn\":\"anchor:0\",\"tag\":\"action\",\"item\":\"Go\",\"itemId\":\"a2\",\"count\":1}]", "[{\"receiptId\":\"f1\",\"messageId\":\"a:b\",\"swipeIndex\":2,\"turn\":\"a:b:2\",\"tag\":\"action\",\"count\":1}]", "[{\"receiptId\":\"a1:t\",\"messageId\":\"abc\",\"swipeIndex\":4,\"turn\":\"abc\",\"tag\":\"action\",\"count\":1}]", "[{\"receiptId\":\"r3\",\"messageId\":\"keep\",\"swipeIndex\":2,\"turn\":\"x:abc\",\"tag\":\"action\",\"count\":1}]", "[{\"receiptId\":\"r4\",\"messageId\":\":2\",\"swipeIndex\":0,\"turn\":\":2\",\"tag\":\"action\",\"count\":1}]", "[{\"receiptId\":\"r5\",\"messageId\":\"m\",\"swipeIndex\":0,\"turn\":\"m:\",\"tag\":\"action\",\"count\":1}]", "[]", "[{\"receiptId\":\"r6\",\"messageId\":\"m:1\",\"swipeIndex\":5,\"turn\":\"m:1:5\",\"tag\":\"action\",\"count\":1}]", "[{\"receiptId\":\"r7\",\"swipeIndex\":0,\"tag\":\"action\",\"count\":1}]", "[{\"receiptId\":\"r8\",\"swipeIndex\":0,\"tag\":\"action\",\"count\":1}]" };
    static readonly string[] FailExpected = { "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]}]},\"changed\":false,\"reason\":\"missing-receipt\"}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]}]},\"changed\":false,\"reason\":\"unknown-contract\"}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]}]},\"changed\":false,\"reason\":\"not-active\"}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"failed\",\"evidence\":[{\"receiptId\":\"r1\",\"tag\":\"fail\",\"atMinute\":30}]}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"failed\",\"evidence\":[{\"receiptId\":\"r1\",\"tag\":\"fail\",\"atMinute\":30}]},\"event\":{\"kind\":\"contract.failed\",\"owner\":\"A3\",\"atMinute\":30,\"data\":{\"contractId\":\"c1\",\"reason\":\"broke\",\"receiptId\":\"r1\"}},\"changed\":true}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"failed\",\"evidence\":[{\"receiptId\":\"r1\"}]}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"failed\",\"evidence\":[{\"receiptId\":\"r1\"}]},\"event\":{\"kind\":\"contract.failed\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\",\"receiptId\":\"r1\"}},\"changed\":true}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"failed\",\"evidence\":[{\"receiptId\":\"r1\",\"tag\":\"fail\",\"atMinute\":0}]},{\"id\":\"c2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"failed\",\"evidence\":[{\"receiptId\":\"r1\",\"tag\":\"fail\",\"atMinute\":0}]},\"event\":{\"kind\":\"contract.failed\",\"owner\":\"A3\",\"atMinute\":0,\"data\":{\"contractId\":\"c1\",\"receiptId\":\"r1\"}},\"changed\":true}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"failed\",\"evidence\":[{\"receiptId\":\"r1\",\"tag\":\"fail\"}]},{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"failed\",\"evidence\":[{\"receiptId\":\"r1\",\"tag\":\"fail\"}]},\"event\":{\"kind\":\"contract.failed\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\",\"receiptId\":\"r1\"}},\"changed\":true}" };
    static readonly string[] RemapExpected = { "{\"version\":1,\"contracts\":[]}", "{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"r1\",\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"give\"},{\"receiptId\":\"r2\",\"messageId\":\"m2\"},{\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"use\"}],\"sourceRef\":{\"messageId\":\"m1\",\"swipeIndex\":1}}]}", "{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"r1\",\"messageId\":\"n1\",\"swipeIndex\":9,\"tag\":\"give\"},{\"messageId\":\"n1\",\"swipeIndex\":9,\"tag\":\"use\"}],\"sourceRef\":{\"messageId\":\"n1\",\"swipeIndex\":9}}]}", "{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"r1\",\"messageId\":\"n1\",\"swipeIndex\":1,\"tag\":\"give\"},{\"messageId\":\"n1\",\"swipeIndex\":1,\"tag\":\"use\"}],\"sourceRef\":{\"messageId\":\"n1\",\"swipeIndex\":1}}]}", "{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"r1\",\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"give\"},{\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"use\"}],\"sourceRef\":{\"messageId\":\"m1\",\"swipeIndex\":1}}]}", "{\"version\":1,\"contracts\":[]}", "{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"r1\"}]}]}", "{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"messageId\":\"n1\",\"swipeIndex\":1}],\"sourceRef\":{\"messageId\":\"n1\",\"swipeIndex\":1}}]}", "{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[],\"sourceRef\":{\"messageId\":\"n1\",\"swipeIndex\":1}}]}" };
    static readonly string[] OfferExpected = { "{\"ok\":false,\"reason\":\"invalid-id\"}", "{\"ok\":false,\"reason\":\"invalid-id\"}", "{\"ok\":false,\"reason\":\"invalid-id\"}", "{\"ok\":true,\"state\":{\"version\":1,\"contracts\":[{\"id\":\"a-b_1\",\"giverId\":\"g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"rewardMinor\":10,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]}]},\"contract\":{\"id\":\"a-b_1\",\"giverId\":\"g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"rewardMinor\":10,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]},\"event\":{\"kind\":\"contract.offered\",\"owner\":\"A3\",\"data\":{\"contractId\":\"a-b_1\",\"dueDay\":5,\"rewardMinor\":10}}}", "{\"ok\":false,\"reason\":\"duplicate-id\"}", "{\"ok\":false,\"reason\":\"invalid-reward\"}", "{\"ok\":false,\"reason\":\"invalid-reward\"}", "{\"ok\":false,\"reason\":\"invalid-due-day\"}", "{\"ok\":false,\"reason\":\"invalid-due-day\"}", "{\"ok\":true,\"state\":{\"version\":1,\"contracts\":[{\"id\":\"old\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]},{\"id\":\"c1\",\"title\":\"T\",\"giverId\":\"g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemName\":\"X\",\"count\":3,\"fromPlaceId\":\"p1\",\"rewardMinor\":0,\"currency\":\"gold\",\"dueDay\":5,\"status\":\"offer\",\"obligationId\":\"o1\",\"evidence\":[],\"sourceRef\":{\"messageId\":\"m\",\"swipeIndex\":1},\"createdAtMinute\":0}]},\"contract\":{\"id\":\"c1\",\"title\":\"T\",\"giverId\":\"g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemName\":\"X\",\"count\":3,\"fromPlaceId\":\"p1\",\"rewardMinor\":0,\"currency\":\"gold\",\"dueDay\":5,\"status\":\"offer\",\"obligationId\":\"o1\",\"evidence\":[],\"sourceRef\":{\"messageId\":\"m\",\"swipeIndex\":1},\"createdAtMinute\":0},\"event\":{\"kind\":\"contract.offered\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\",\"dueDay\":5,\"rewardMinor\":0}}}", "{\"ok\":true,\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:unknown\",\"takerId\":\"party\",\"kind\":\"delivery\",\"count\":1,\"rewardMinor\":5,\"dueDay\":0,\"status\":\"offer\",\"evidence\":[],\"createdAtMinute\":7}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:unknown\",\"takerId\":\"party\",\"kind\":\"delivery\",\"count\":1,\"rewardMinor\":5,\"dueDay\":0,\"status\":\"offer\",\"evidence\":[],\"createdAtMinute\":7},\"event\":{\"kind\":\"contract.offered\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\",\"dueDay\":0,\"rewardMinor\":5}}}", "{\"ok\":true,\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"count\":1,\"rewardMinor\":10,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"count\":1,\"rewardMinor\":10,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]},\"event\":{\"kind\":\"contract.offered\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\",\"dueDay\":5,\"rewardMinor\":10}}}", "{\"ok\":true,\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"rewardMinor\":10,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"rewardMinor\":10,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]},\"event\":{\"kind\":\"contract.offered\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\",\"dueDay\":5,\"rewardMinor\":10}}}" };
    static readonly string[] AcceptExpected = { "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"r1\"}],\"obligationId\":\"o2\"}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"r1\"}],\"obligationId\":\"o2\"},\"event\":{\"kind\":\"contract.accepted\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\",\"obligationId\":\"o2\"}},\"changed\":true}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]},\"event\":{\"kind\":\"contract.accepted\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\"}},\"changed\":true}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]}]},\"changed\":false}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[],\"obligationId\":\"old\"}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[],\"obligationId\":\"old\"},\"event\":{\"kind\":\"contract.accepted\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\",\"obligationId\":\"old\"}},\"changed\":true}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]}]},\"changed\":false}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[],\"obligationId\":\"new\"}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[],\"obligationId\":\"new\"},\"event\":{\"kind\":\"contract.accepted\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\",\"obligationId\":\"new\"}},\"changed\":true}" };
    static readonly string[] CancelExpected = { "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"cancelled\",\"evidence\":[]}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"cancelled\",\"evidence\":[]},\"event\":{\"kind\":\"contract.cancelled\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\"}},\"changed\":true}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"cancelled\",\"evidence\":[]}]},\"contract\":{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"cancelled\",\"evidence\":[]},\"event\":{\"kind\":\"contract.cancelled\",\"owner\":\"A3\",\"data\":{\"contractId\":\"c1\"}},\"changed\":true}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"failed\",\"evidence\":[]}]},\"changed\":false}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]}]},\"changed\":false}" };
    static readonly string[] AddEvExpected = { "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"r1\",\"tag\":\"give\"},{\"receiptId\":\" r1 \"}]}]},\"added\":[{\"receiptId\":\"r1\",\"tag\":\"give\"},{\"receiptId\":\" r1 \"}]}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"r1\"},{\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"use\"}]}]},\"added\":[]}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]}]},\"added\":[]}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]}]},\"added\":[]}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"\",\"messageId\":\"m\",\"swipeIndex\":0,\"tag\":\"give\",\"item\":\"x\"}]}]},\"added\":[]}" };
    static readonly string[] SettleExpected = { "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"del1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[{\"receiptId\":\"e1\",\"itemId\":\"food/ale\",\"count\":1,\"tag\":\"\"}]},{\"id\":\"del2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":1,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]},{\"id\":\"srv1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"fulfilled\",\"evidence\":[{\"receiptId\":\"e1\",\"itemId\":\"food/ale\",\"count\":1,\"tag\":\"\"}]},{\"id\":\"srv2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"fulfilled\",\"evidence\":[{\"receiptId\":\"existing\"},{\"receiptId\":\"e1\",\"itemId\":\"food/ale\",\"count\":1,\"tag\":\"\"}]},{\"id\":\"bnt1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"bounty\",\"itemId\":\"wolf\",\"itemName\":\"Wolf\",\"count\":2,\"rewardMinor\":100,\"dueDay\":10,\"status\":\"active\",\"evidence\":[]},{\"id\":\"debt1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"debt\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":10,\"status\":\"active\",\"evidence\":[]},{\"id\":\"exp1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":3,\"status\":\"expired\",\"evidence\":[]},{\"id\":\"done\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"fulfilled\",\"evidence\":[]},{\"id\":\"del3\",\"giverId\":\"npc: Giver\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"wood\",\"itemName\":\"Wood\",\"count\":1,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]},{\"id\":\"del4\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemName\":\"Stone\",\"count\":1,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]},{\"id\":\"srv3\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"act:heal\",\"itemName\":\"Heal\",\"count\":2,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]},{\"id\":\"bnt2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"bounty\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"fulfilled\",\"evidence\":[{\"receiptId\":\"e1\",\"itemId\":\"food/ale\",\"count\":1,\"tag\":\"\"},{\"receiptId\":\"e3\",\"itemId\":\"food/ale\",\"count\":5,\"tag\":\"add\",\"recipient\":\"giver\"}]},{\"id\":\"del5\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"x\",\"itemName\":\"X\",\"count\":1,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]}]},\"events\":[{\"kind\":\"contract.fulfilled\",\"owner\":\"A3\",\"atMinute\":50,\"data\":{\"contractId\":\"srv1\",\"rewardMinor\":100,\"evidence\":[\"e1\"]}},{\"kind\":\"contract.fulfilled\",\"owner\":\"A3\",\"atMinute\":50,\"data\":{\"contractId\":\"srv2\",\"rewardMinor\":100,\"evidence\":[\"existing\",\"e1\"]}},{\"kind\":\"contract.expired\",\"owner\":\"A3\",\"atMinute\":50,\"data\":{\"contractId\":\"exp1\",\"dueDay\":3}},{\"kind\":\"contract.fulfilled\",\"owner\":\"A3\",\"atMinute\":50,\"data\":{\"contractId\":\"bnt2\",\"rewardMinor\":100,\"evidence\":[\"e1\",\"e3\"]}}],\"rewards\":[{\"contractId\":\"srv1\",\"rewardMinor\":100,\"takerId\":\"party\"},{\"contractId\":\"srv2\",\"rewardMinor\":100,\"takerId\":\"party\"},{\"contractId\":\"bnt2\",\"rewardMinor\":100,\"takerId\":\"party\"}],\"evidenceUsed\":[{\"receiptId\":\"e1\",\"itemId\":\"food/ale\",\"count\":1,\"tag\":\"\"},{\"receiptId\":\"e1\",\"itemId\":\"food/ale\",\"count\":1,\"tag\":\"\"},{\"receiptId\":\"e1\",\"itemId\":\"food/ale\",\"count\":1,\"tag\":\"\"},{\"receiptId\":\"e1\",\"itemId\":\"food/ale\",\"count\":1,\"tag\":\"\"},{\"receiptId\":\"e3\",\"itemId\":\"food/ale\",\"count\":5,\"tag\":\"add\",\"recipient\":\"giver\"}]}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"del1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]},{\"id\":\"del2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":1,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]},{\"id\":\"srv1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]},{\"id\":\"srv2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"fulfilled\",\"evidence\":[{\"receiptId\":\"existing\"}]},{\"id\":\"bnt1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"bounty\",\"itemId\":\"wolf\",\"itemName\":\"Wolf\",\"count\":2,\"rewardMinor\":100,\"dueDay\":10,\"status\":\"active\",\"evidence\":[]},{\"id\":\"debt1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"debt\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":10,\"status\":\"active\",\"evidence\":[]},{\"id\":\"exp1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":3,\"status\":\"expired\",\"evidence\":[]},{\"id\":\"done\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"fulfilled\",\"evidence\":[]},{\"id\":\"del3\",\"giverId\":\"npc: Giver\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"wood\",\"itemName\":\"Wood\",\"count\":1,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]},{\"id\":\"del4\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemName\":\"Stone\",\"count\":1,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]},{\"id\":\"srv3\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"act:heal\",\"itemName\":\"Heal\",\"count\":2,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"fulfilled\",\"evidence\":[{\"receiptId\":\"p2\",\"tag\":\"action\",\"item\":\"HEAL something\",\"itemId\":\"other\"}]},{\"id\":\"bnt2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"bounty\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"fulfilled\",\"evidence\":[{\"receiptId\":\"p4\",\"tag\":\"contract:bnt2:foo\"}]},{\"id\":\"del5\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"x\",\"itemName\":\"X\",\"count\":1,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]}]},\"events\":[{\"kind\":\"contract.fulfilled\",\"owner\":\"A3\",\"data\":{\"contractId\":\"srv2\",\"rewardMinor\":100,\"evidence\":[\"existing\"]}},{\"kind\":\"contract.expired\",\"owner\":\"A3\",\"data\":{\"contractId\":\"exp1\",\"dueDay\":3}},{\"kind\":\"contract.fulfilled\",\"owner\":\"A3\",\"data\":{\"contractId\":\"srv3\",\"rewardMinor\":100,\"evidence\":[\"p2\"]}},{\"kind\":\"contract.fulfilled\",\"owner\":\"A3\",\"data\":{\"contractId\":\"bnt2\",\"rewardMinor\":100,\"evidence\":[\"p4\"]}}],\"rewards\":[{\"contractId\":\"srv2\",\"rewardMinor\":100,\"takerId\":\"party\"},{\"contractId\":\"srv3\",\"rewardMinor\":100,\"takerId\":\"party\"},{\"contractId\":\"bnt2\",\"rewardMinor\":100,\"takerId\":\"party\"}],\"evidenceUsed\":[{\"receiptId\":\"p2\",\"tag\":\"action\",\"item\":\"HEAL something\",\"itemId\":\"other\"},{\"receiptId\":\"p4\",\"tag\":\"contract:bnt2:foo\"}]}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"del1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]},{\"id\":\"del2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":1,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"offer\",\"evidence\":[]},{\"id\":\"srv1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]},{\"id\":\"srv2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"fulfilled\",\"evidence\":[{\"receiptId\":\"existing\"}]},{\"id\":\"bnt1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"bounty\",\"itemId\":\"wolf\",\"itemName\":\"Wolf\",\"count\":2,\"rewardMinor\":100,\"dueDay\":10,\"status\":\"active\",\"evidence\":[]},{\"id\":\"debt1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"debt\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":10,\"status\":\"active\",\"evidence\":[]},{\"id\":\"exp1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":3,\"status\":\"active\",\"evidence\":[]},{\"id\":\"done\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"fulfilled\",\"evidence\":[]},{\"id\":\"del3\",\"giverId\":\"npc: Giver\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"wood\",\"itemName\":\"Wood\",\"count\":1,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]},{\"id\":\"del4\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemName\":\"Stone\",\"count\":1,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]},{\"id\":\"srv3\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"act:heal\",\"itemName\":\"Heal\",\"count\":2,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]},{\"id\":\"bnt2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"bounty\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]},{\"id\":\"del5\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"x\",\"itemName\":\"X\",\"count\":1,\"rewardMinor\":100,\"dueDay\":20,\"status\":\"active\",\"evidence\":[]}]},\"events\":[{\"kind\":\"contract.fulfilled\",\"owner\":\"A3\",\"data\":{\"contractId\":\"srv2\",\"rewardMinor\":100,\"evidence\":[\"existing\"]}}],\"rewards\":[{\"contractId\":\"srv2\",\"rewardMinor\":100,\"takerId\":\"party\"}],\"evidenceUsed\":[]}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"srv0\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"service\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]}]},\"events\":[],\"rewards\":[],\"evidenceUsed\":[]}", "{\"state\":{\"version\":1,\"contracts\":[{\"id\":\"b1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"bounty\",\"itemId\":\"t1\",\"itemName\":\"Target\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"fulfilled\",\"evidence\":[{\"receiptId\":\"b1r\",\"tag\":\"action\",\"itemId\":\"t1\"}]},{\"id\":\"b2\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"bounty\",\"itemId\":\"t2\",\"itemName\":\"Target2\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"fulfilled\",\"evidence\":[{\"receiptId\":\"b3r\",\"itemId\":\"t2\"},{\"receiptId\":\"b4r\",\"tag\":\"service\",\"itemId\":\"t2\"}]}]},\"events\":[{\"kind\":\"contract.fulfilled\",\"owner\":\"A3\",\"data\":{\"contractId\":\"b1\",\"rewardMinor\":100,\"evidence\":[\"b1r\"]}},{\"kind\":\"contract.fulfilled\",\"owner\":\"A3\",\"data\":{\"contractId\":\"b2\",\"rewardMinor\":100,\"evidence\":[\"b3r\",\"b4r\"]}}],\"rewards\":[{\"contractId\":\"b1\",\"rewardMinor\":100,\"takerId\":\"party\"},{\"contractId\":\"b2\",\"rewardMinor\":100,\"takerId\":\"party\"}],\"evidenceUsed\":[{\"receiptId\":\"b1r\",\"tag\":\"action\",\"itemId\":\"t1\"},{\"receiptId\":\"b3r\",\"itemId\":\"t2\"},{\"receiptId\":\"b4r\",\"tag\":\"service\",\"itemId\":\"t2\"}]}" };
    static readonly string[] PromptExpected = { "", "", "", "CONTRACTS (engine): c 1×wood reward 0 due day 2; f 2×goods reward 1 due day 4; a service reward 50 due day 5; b 2×Ale reward 100 gold due day 5; e bounty reward 7 due day 9", "", "CONTRACTS (engine): c 1×wood reward 0 due day 2; f 2×goods reward 1 due day 4", "CONTRACTS (engine): c 1×wood reward 0 due day 2; f 2×goods reward 1 due day 4; a service reward 50 due day 5; b 2×Ale reward 100 gold due day 5; e bounty reward 7 due day 9", "", "", "" };

    static string ChangeJson(ContractChangeResult r)
    {
        var obj = new JsonObject { ["state"] = JsonNode.Parse(r.State.ToJsonString()) };
        if (r.Contract is not null) obj["contract"] = JsonNode.Parse(r.Contract.ToJsonString());
        if (r.Event is not null) obj["event"] = JsonNode.Parse(r.Event.ToJsonString());
        obj["changed"] = r.Changed;
        if (r.Reason is not null) obj["reason"] = r.Reason;
        return obj.ToJsonString();
    }

    static string OfferJson(ContractOfferResult r)
    {
        if (!r.Ok) return new JsonObject { ["ok"] = false, ["reason"] = r.Reason }.ToJsonString();
        return new JsonObject
        {
            ["ok"] = true,
            ["state"] = JsonNode.Parse(r.State!.ToJsonString()),
            ["contract"] = JsonNode.Parse(r.Contract!.ToJsonString()),
            ["event"] = JsonNode.Parse(r.Event!.ToJsonString()),
        }.ToJsonString();
    }

    static string AddJson(ContractEvidenceAddResult r) => new JsonObject
    {
        ["state"] = JsonNode.Parse(r.State.ToJsonString()),
        ["added"] = JsonNode.Parse(r.Added.ToJsonString()),
    }.ToJsonString();

    static string SettleJson(SettleContractsResult r) => new JsonObject
    {
        ["state"] = JsonNode.Parse(r.State.ToJsonString()),
        ["events"] = JsonNode.Parse(r.Events.ToJsonString()),
        ["rewards"] = JsonNode.Parse(r.Rewards.ToJsonString()),
        ["evidenceUsed"] = JsonNode.Parse(r.EvidenceUsed.ToJsonString()),
    }.ToJsonString();

    [Fact]
    public void Contracts_empty_normalize_evidence_fail_remap_match_golden()
    {
        Assert.Equal("{\"version\":1,\"accounts\":[],\"haggles\":{}}", ContractCore.EmptyEconomyState().ToJsonString());
        Assert.Equal("{\"version\":1,\"contracts\":[]}", ContractCore.EmptyContractsState().ToJsonString());
        Assert.Equal(new[] { true, true, false }, new[] { "offer", "active", "failed" }.Select(s => ContractCore.ContractIsOpen(Obj("{\"status\":\"" + s + "\"}"))).ToArray());

        var econInputs = new JsonNode?[]
        {
            null, Arr("[]"), JsonValue.Create("x"),
            Obj("{\"version\":9,\"extra\":1,\"transfers\":[{\"id\":1}],\"cargoDeclines\":[\"a\",2],\"accounts\":[{\"id\":\"acc\"}],\"haggles\":{\"m\":{\"patience\":1}},\"conditions\":[{\"day\":1}],\"lastTickMinute\":0,\"trades\":{\"t\":{\"ok\":true}}}"),
            Obj("{\"transfers\":\"x\",\"cargoDeclines\":null,\"accounts\":\"x\",\"haggles\":[],\"conditions\":{},\"lastTickMinute\":\"5\",\"trades\":[]}"),
            Obj("{\"lastTickMinute\":3.5}"),
        };
        for (var i = 0; i < econInputs.Length; i++)
            Assert.Equal(NormEcoExpected[i], ContractCore.NormalizeEconomyState(econInputs[i]).ToJsonString());

        var conInputs = new JsonNode?[]
        {
            null, Arr("[]"),
            Obj("{\"version\":9,\"extra\":1,\"contracts\":[{\"id\":\"c1\",\"giverId\":\"npc:g\",\"takerId\":\"party\",\"kind\":\"delivery\",\"itemId\":\"food/ale\",\"itemName\":\"Ale\",\"count\":2,\"rewardMinor\":100,\"dueDay\":5,\"status\":\"active\",\"evidence\":[]},{\"id\":5},null,\"x\",{\"id\":\"c2\",\"extra\":1}]}"),
            Obj("{\"contracts\":\"x\"}"),
        };
        for (var i = 0; i < conInputs.Length; i++)
            Assert.Equal(NormConExpected[i], ContractCore.NormalizeContractsState(conInputs[i]).ToJsonString());

        var anchor = Obj("{\"messageId\":\"m1\",\"swipeIndex\":2,\"turn\":\"t1\",\"atMinute\":50}");
        var tags = Arr("[{\"action\":\"give\",\"ok\":true,\"item\":\"ale\",\"itemId\":\"food/ale\",\"count\":2,\"who\":\"pc\",\"to\":\"npc:inn\"},{\"action\":\"add\",\"ok\":true,\"item\":\"wood\",\"count\":3,\"who\":\"pc\"},{\"action\":\"use\",\"ok\":true,\"item\":\"key\",\"count\":0,\"who\":\"pc\"},{\"action\":\"remove\",\"ok\":true,\"item\":\"coin\",\"count\":1,\"to\":\"bob\"},{\"action\":\"give\",\"ok\":false,\"item\":\"x\",\"count\":1},{\"action\":\"other\",\"ok\":true,\"item\":\"x\"},{\"action\":\"add\",\"ok\":true,\"item\":\"x\",\"who\":\"bob\",\"to\":\"carol\",\"count\":1.9},{\"action\":\"give\",\"ok\":true,\"item\":\"x\"}]");
        var evTagResults = new[]
        {
            ContractCore.EvidenceFromResolvedTags(tags, anchor),
            ContractCore.EvidenceFromResolvedTags(tags, Obj("{\"messageId\":\"m2\"}")),
            ContractCore.EvidenceFromResolvedTags(Arr("[{\"action\":\"give\",\"ok\":true,\"item\":\"ale\"}]"), Obj("{\"messageId\":\"\",\"atMinute\":0}")),
            ContractCore.EvidenceFromResolvedTags(new JsonArray(), anchor),
        };
        for (var i = 0; i < evTagResults.Length; i++)
            Assert.Equal(EvTagsExpected[i], evTagResults[i].ToJsonString());

        var receiptInputs = new (JsonNode? Raw, JsonObject? Anchor)[]
        {
            (null, null), (Arr("[]"), null), (Obj("{\"receiptId\":\"r1\",\"outcomeCode\":\"failure\"}"), null),
            (Obj("{\"receiptId\":\"r1\",\"outcome\":\"refused\"}"), null), (Obj("{\"receiptId\":\"r1\",\"paid\":false}"), null),
            (Obj("{\"receiptId\":\" r1 \",\"turn\":\"m1:2\",\"action\":{\"id\":\"act:1\",\"label\":\"Attack\",\"count\":\"3\",\"atMinute\":12.9},\"targetIds\":[\"n1\",5,\"n2\"]}"), null),
            (Obj("{\"token\":\"tok\",\"f1ReceiptId\":\"f1\",\"outcomeCode\":\"critical_failure\",\"outcome\":\"success\"}"), null),
            (Obj("{\"quoteHash\":\"qh\",\"outcome\":\"success\",\"messageId\":\"mm\",\"action\":{}}"), null),
            (Obj("{\"receiptId\":\"r2\",\"f1ReceiptId\":\"f1\",\"actionId\":\"a2\",\"actionLabel\":\"Go\",\"targetIds\":[],\"action\":[]}"), Obj("{\"messageId\":\"anchor\",\"swipeIndex\":-3}")),
            (Obj("{\"f1ReceiptId\":\" f1 \",\"turn\":\"a:b:2\",\"action\":{\"atMinute\":null,\"count\":-5}}"), null),
            (Obj("{\"token\":\" t \",\"turn\":\"abc\",\"action\":{\"count\":true,\"atMinute\":null}}"), Obj("{\"swipeIndex\":4.9}")),
            (Obj("{\"receiptId\":\"r3\",\"turn\":\"x:abc\",\"action\":{\"count\":0}}"), Obj("{\"messageId\":\"keep\",\"swipeIndex\":2}")),
            (Obj("{\"receiptId\":\"r4\",\"turn\":\":2\",\"action\":{\"count\":null}}"), null),
            (Obj("{\"receiptId\":\"r5\",\"turn\":\"m:\",\"action\":{}}"), null),
            (Obj("{\"receiptId\":\"\",\"f1ReceiptId\":\"\",\"token\":\"\",\"quoteHash\":\"\"}"), null),
            (Obj("{\"receiptId\":\"r6\",\"turn\":\"m:1:5\"}"), Obj("{\"messageId\":\"\",\"swipeIndex\":7}")),
            (Obj("{\"receiptId\":\"r7\",\"outcomeCode\":\"\",\"outcome\":\"success\"}"), null),
            (Obj("{\"receiptId\":\"r8\",\"outcomeCode\":\"custom\",\"outcome\":\"failure\"}"), null),
        };
        for (var i = 0; i < receiptInputs.Length; i++)
            Assert.Equal(EvReceiptExpected[i], ContractCore.EvidenceFromActionReceipt(receiptInputs[i].Raw, receiptInputs[i].Anchor).ToJsonString());

        var failResults = new[]
        {
            ContractCore.FailContract(State(Con()), "c1", Obj("{\"receiptId\":\"  \"}")),
            ContractCore.FailContract(State(Con()), "missing", Obj("{\"receiptId\":\"r1\"}")),
            ContractCore.FailContract(State(Con(",\"status\":\"offer\"")), "c1", Obj("{\"receiptId\":\"r1\"}")),
            ContractCore.FailContract(State(Con()), "c1", Obj("{\"receiptId\":\"r1\",\"reason\":\"broke\",\"atMinute\":30}")),
            ContractCore.FailContract(State(Con(",\"evidence\":[{\"receiptId\":\"r1\"}]")), "c1", Obj("{\"receiptId\":\"r1\"}")),
            ContractCore.FailContract(State(Con(), Con(",\"id\":\"c2\"")), "c1", Obj("{\"receiptId\":\"r1\",\"atMinute\":0}")),
        };
        for (var i = 0; i < failResults.Length; i++)
            Assert.Equal(FailExpected[i], ChangeJson(failResults[i]));

        var rich = Con(",\"sourceRef\":{\"messageId\":\"m1\",\"swipeIndex\":1},\"evidence\":[{\"receiptId\":\"r1\",\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"give\"},{\"receiptId\":\"r2\",\"messageId\":\"m2\"},{\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"use\"}]");
        var remapResults = new[]
        {
            ContractCore.RemapContractsForBranch(null, Obj("{\"messageIdMap\":{\"m1\":\"n1\"},\"swipeIndexMap\":{}}")),
            ContractCore.RemapContractsForBranch(State(rich), Obj("{\"messageIdMap\":{},\"swipeIndexMap\":{\"m1:1\":9}}")),
            ContractCore.RemapContractsForBranch(State(rich), Obj("{\"messageIdMap\":{\"m1\":\"n1\"},\"swipeIndexMap\":{\"m1:1\":9,\"m2:0\":5}}")),
            ContractCore.RemapContractsForBranch(State(rich), Obj("{\"messageIdMap\":{\"m1\":\"n1\"},\"swipeIndexMap\":{}}")),
            ContractCore.RemapContractsForBranch(State(rich), Obj("{\"messageIdMap\":{\"m1\":\"m1\"},\"swipeIndexMap\":{}}")),
            ContractCore.RemapContractsForBranch(State(Con(",\"sourceRef\":{\"messageId\":\"drop\",\"swipeIndex\":1},\"evidence\":[]")), Obj("{\"messageIdMap\":{\"m1\":\"n1\"},\"swipeIndexMap\":{}}")),
            ContractCore.RemapContractsForBranch(State(Con(",\"evidence\":[{\"receiptId\":\"r1\"},{\"messageId\":\"drop\",\"swipeIndex\":2,\"tag\":\"give\"}]")), Obj("{\"messageIdMap\":{\"m1\":\"n1\"},\"swipeIndexMap\":{}}")),
            ContractCore.RemapContractsForBranch(State(Con(",\"sourceRef\":{\"messageId\":\"m1\",\"swipeIndex\":1},\"evidence\":[{\"messageId\":\"m1\",\"swipeIndex\":1}]")), Obj("{\"messageIdMap\":{\"m1\":\"n1\"},\"swipeIndexMap\":{}}")),
            ContractCore.RemapContractsForBranch(State(Con(",\"sourceRef\":{\"messageId\":\"m1\",\"swipeIndex\":1},\"evidence\":[]")), Obj("{\"messageIdMap\":{\"m1\":\"n1\",\"drop\":\"\"},\"swipeIndexMap\":{}}")),
        };
        for (var i = 0; i < remapResults.Length; i++)
            Assert.Equal(RemapExpected[i], remapResults[i].ToJsonString());
    }

    [Fact]
    public void Contracts_offer_accept_cancel_evidence_and_prompt_match_golden()
    {
        JsonObject OfferInput(string extra = "") => Merge("{\"id\":\"c1\",\"giverId\":\"g\",\"rewardMinor\":10,\"dueDay\":5}", extra);
        var offerResults = new[]
        {
            ContractCore.OfferContract(State(), OfferInput(",\"id\":\"Bad\"")),
            ContractCore.OfferContract(State(), OfferInput(",\"id\":\"\"")),
            ContractCore.OfferContract(State(), OfferInput(",\"id\":\"a" + new string('b', 64) + "\"")),
            ContractCore.OfferContract(State(), OfferInput(",\"id\":\"a-b_1\"")),
            ContractCore.OfferContract(State(Con()), OfferInput()),
            ContractCore.OfferContract(State(), OfferInput(",\"rewardMinor\":1.5")),
            ContractCore.OfferContract(State(), OfferInput(",\"rewardMinor\":-1")),
            ContractCore.OfferContract(State(), OfferInput(",\"dueDay\":1.2")),
            ContractCore.OfferContract(State(), OfferInput(",\"dueDay\":-1")),
            ContractCore.OfferContract(State(Con(",\"id\":\"old\"")), OfferInput(",\"title\":\"T\",\"takerId\":\"\",\"kind\":\"service\",\"itemId\":\"\",\"itemName\":\"X\",\"count\":2.6,\"fromPlaceId\":\"p1\",\"toPlaceId\":\"\",\"rewardMinor\":0,\"currency\":\"gold\",\"obligationId\":\"o1\",\"sourceRef\":{\"messageId\":\"m\",\"swipeIndex\":1},\"atMinute\":0")),
            ContractCore.OfferContract(State(), Merge("{\"id\":\"c1\",\"giverId\":\"\",\"rewardMinor\":5,\"dueDay\":0}", ",\"count\":0,\"atMinute\":7,\"currency\":\"\"")),
            ContractCore.OfferContract(State(), OfferInput(",\"count\":null,\"title\":\"\",\"sourceRef\":null,\"obligationId\":\"\"")),
            ContractCore.OfferContract(State(), OfferInput()),
        };
        for (var i = 0; i < offerResults.Length; i++)
            Assert.Equal(OfferExpected[i], OfferJson(offerResults[i]));

        var acceptResults = new[]
        {
            ContractCore.AcceptContract(State(Con(",\"status\":\"offer\",\"evidence\":[{\"receiptId\":\"r1\"}]")), "c1", "o2"),
            ContractCore.AcceptContract(State(Con(",\"status\":\"offer\"")), "c1"),
            ContractCore.AcceptContract(State(Con(",\"status\":\"offer\"")), "missing", "o"),
            ContractCore.AcceptContract(State(Con(",\"status\":\"offer\",\"obligationId\":\"old\"")), "c1", ""),
            ContractCore.AcceptContract(State(Con(",\"status\":\"active\"")), "c1", "o"),
            ContractCore.AcceptContract(State(Con(",\"status\":\"offer\",\"obligationId\":\"old\"")), "c1", "new"),
        };
        for (var i = 0; i < acceptResults.Length; i++)
            Assert.Equal(AcceptExpected[i], ChangeJson(acceptResults[i]));

        var cancelResults = new[]
        {
            ContractCore.CancelContract(State(Con(",\"status\":\"offer\"")), "c1"),
            ContractCore.CancelContract(State(Con(",\"status\":\"active\"")), "c1"),
            ContractCore.CancelContract(State(Con(",\"status\":\"failed\"")), "c1"),
            ContractCore.CancelContract(State(Con(",\"status\":\"offer\"")), "missing"),
        };
        for (var i = 0; i < cancelResults.Length; i++)
            Assert.Equal(CancelExpected[i], ChangeJson(cancelResults[i]));

        var addResults = new[]
        {
            ContractCore.AddContractEvidence(State(Con()), "c1", Arr("[{\"receiptId\":\"r1\",\"tag\":\"give\"},{\"receiptId\":\" r1 \"},{\"receiptId\":\"\"},null,{\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"use\"},{\"receiptId\":\"r1\",\"tag\":\"dup\"}]")),
            ContractCore.AddContractEvidence(State(Con(",\"evidence\":[{\"receiptId\":\"r1\"},{\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"use\"}]")), "c1", Arr("[{\"receiptId\":\"r1\"},{\"messageId\":\"m1\",\"swipeIndex\":1,\"tag\":\"use\"}]")),
            ContractCore.AddContractEvidence(State(Con()), "missing", Arr("[{\"receiptId\":\"r1\"}]")),
            ContractCore.AddContractEvidence(State(Con()), "c1", new JsonArray()),
            ContractCore.AddContractEvidence(State(Con(",\"evidence\":[{\"receiptId\":\"\",\"messageId\":\"m\",\"swipeIndex\":0,\"tag\":\"give\",\"item\":\"x\"}]")), "c1", Arr("[{\"receiptId\":\"\",\"messageId\":\"m\",\"swipeIndex\":0,\"tag\":\"give\",\"item\":\"x\"},{\"receiptId\":\"\",\"messageId\":\"m\",\"swipeIndex\":0,\"tag\":\"give\",\"item\":\"y\"}]")),
        };
        for (var i = 0; i < addResults.Length; i++)
            Assert.Equal(AddEvExpected[i], AddJson(addResults[i]));

        var pState = State(
            Con(",\"id\":\"b\",\"status\":\"offer\",\"kind\":\"delivery\",\"count\":2,\"itemName\":\"Ale\",\"rewardMinor\":100,\"currency\":\"gold\",\"dueDay\":5"),
            Con(",\"id\":\"a\",\"status\":\"active\",\"kind\":\"service\",\"dueDay\":5,\"rewardMinor\":50"),
            Con(",\"id\":\"c\",\"status\":\"active\",\"kind\":\"delivery\",\"itemId\":\"wood\",\"count\":null,\"dueDay\":2,\"rewardMinor\":0"),
            Con(",\"id\":\"d\",\"status\":\"failed\",\"dueDay\":1"),
            Con(",\"id\":\"e\",\"status\":\"offer\",\"kind\":\"bounty\",\"dueDay\":9,\"rewardMinor\":7,\"currency\":\"\""),
            Con(",\"id\":\"f\",\"status\":\"offer\",\"kind\":\"delivery\",\"dueDay\":4,\"rewardMinor\":1")
        );
        // Remove itemId/itemName from c and f to match snapshot fixtures where keys were explicitly undefined.
        var pContracts = pState["contracts"]!.AsArray();
        ((JsonObject)pContracts[2]!).Remove("itemName"); pContracts[2]!["count"] = null; pContracts[2]!.AsObject().Remove("count");
        ((JsonObject)pContracts[5]!).Remove("itemId"); pContracts[5]!.AsObject().Remove("itemName");
        var prompts = new[]
        {
            ContractCore.ContractsPromptText(null),
            ContractCore.ContractsPromptText(Obj("{\"version\":1,\"contracts\":[]}")),
            ContractCore.ContractsPromptText(pState, 0),
            ContractCore.ContractsPromptText(pState),
            ContractCore.ContractsPromptText(pState, 30),
            ContractCore.ContractsPromptText(pState, 80),
            ContractCore.ContractsPromptText(pState, 500),
            ContractCore.ContractsPromptText(pState, double.NaN),
            ContractCore.ContractsPromptText(Obj("{\"version\":1,\"contracts\":[{\"id\":\"x\",\"status\":\"offer\",\"kind\":\"delivery\",\"dueDay\":1,\"rewardMinor\":1}]}"), 10),
            ContractCore.ContractsPromptText(Obj("{\"version\":1,\"contracts\":[{\"id\":\"x\",\"status\":\"active\",\"kind\":\"delivery\",\"dueDay\":1,\"rewardMinor\":1}]}"), 26),
        };
        for (var i = 0; i < prompts.Length; i++)
            Assert.Equal(PromptExpected[i], prompts[i]);
    }

    [Fact]
    public void Contracts_settle_matches_golden()
    {
        JsonObject SettleState() => State(
            Con(",\"id\":\"del1\",\"status\":\"active\",\"count\":2"),
            Con(",\"id\":\"del2\",\"status\":\"offer\",\"count\":1"),
            Con(",\"id\":\"srv1\",\"status\":\"active\",\"kind\":\"service\""),
            Con(",\"id\":\"srv2\",\"status\":\"active\",\"kind\":\"service\",\"evidence\":[{\"receiptId\":\"existing\"}]"),
            Con(",\"id\":\"bnt1\",\"status\":\"active\",\"kind\":\"bounty\",\"itemId\":\"wolf\",\"itemName\":\"Wolf\",\"dueDay\":10"),
            Con(",\"id\":\"debt1\",\"status\":\"active\",\"kind\":\"debt\",\"dueDay\":10"),
            Con(",\"id\":\"exp1\",\"status\":\"active\",\"dueDay\":3"),
            Con(",\"id\":\"done\",\"status\":\"fulfilled\""),
            Con(",\"id\":\"del3\",\"status\":\"active\",\"kind\":\"delivery\",\"itemId\":\"wood\",\"itemName\":\"Wood\",\"count\":1,\"giverId\":\"npc: Giver\",\"evidence\":[],\"dueDay\":20"),
            Con(",\"id\":\"del4\",\"status\":\"active\",\"kind\":\"delivery\",\"itemName\":\"Stone\",\"count\":1,\"evidence\":[],\"dueDay\":20"),
            Con(",\"id\":\"srv3\",\"status\":\"active\",\"kind\":\"service\",\"itemId\":\"act:heal\",\"itemName\":\"Heal\",\"evidence\":[],\"dueDay\":20"),
            Con(",\"id\":\"bnt2\",\"status\":\"active\",\"kind\":\"bounty\",\"evidence\":[],\"dueDay\":20"),
            Con(",\"id\":\"del5\",\"status\":\"active\",\"kind\":\"delivery\",\"itemId\":\"x\",\"itemName\":\"X\",\"count\":1,\"evidence\":[],\"dueDay\":20")
        );
        // del4 in the snapshot fixture had itemId explicitly undefined: remove itemId.
        var baseState = SettleState();
        ((JsonObject)baseState["contracts"]![9]!).AsObject().Remove("itemId");

        var s1 = ContractCore.SettleContracts(baseState, Obj("{\"nowDay\":4,\"atMinute\":50,\"evidence\":[{\"receiptId\":\"e1\",\"itemId\":\"food/ale\",\"count\":1,\"tag\":\"\"},{\"receiptId\":\"e2\",\"item\":\" ale \",\"count\":1,\"tag\":\"give\",\"recipient\":\"giver\"},{\"receiptId\":\"e3\",\"itemId\":\"food/ale\",\"count\":5,\"tag\":\"add\",\"recipient\":\"giver\"},{\"receiptId\":\"e4\",\"tag\":\"use\",\"item\":\"something\"}],\"resolvedTags\":[{\"action\":\"give\",\"ok\":true,\"item\":\"ale\",\"itemId\":\"food/ale\",\"count\":1,\"to\":\"giver\"},{\"action\":\"give\",\"ok\":true,\"item\":\"wood\",\"itemId\":\"wood\",\"count\":1,\"to\":\"Giver\"},{\"action\":\"service\",\"ok\":true,\"item\":\"Heal\",\"itemId\":\"act:heal\"},{\"action\":\"action\",\"ok\":true,\"item\":\"Wolf\",\"itemId\":\"wolf\"},{\"action\":\"add\",\"ok\":true,\"item\":\"Stone\"}],\"anchor\":{\"messageId\":\"m9\",\"swipeIndex\":1,\"turn\":\"m9:1\"}}"));
        var s2 = ContractCore.SettleContracts(baseState, Obj("{\"nowDay\":\"5\",\"evidence\":[{\"receiptId\":\"p1\",\"tag\":\"give\",\"item\":\"Stone\",\"recipient\":\"giver\"},{\"receiptId\":\"p2\",\"tag\":\"action\",\"item\":\"HEAL something\",\"itemId\":\"other\"},{\"receiptId\":\"p3\",\"tag\":\"action\"},{\"receiptId\":\"p4\",\"tag\":\"contract:bnt2:foo\"}]}"));
        var s3 = ContractCore.SettleContracts(baseState, Obj("{\"nowDay\":-2}"));
        var s4 = ContractCore.SettleContracts(State(Con(",\"id\":\"srv0\",\"status\":\"active\",\"kind\":\"service\",\"evidence\":[]")), Obj("{\"nowDay\":1,\"resolvedTags\":[{\"action\":\"use\",\"ok\":true,\"item\":\"anything\"}],\"anchor\":{\"messageId\":\"m\"}}"));
        JsonObject S5State()
        {
            var state = State(
                Con(",\"id\":\"b1\",\"status\":\"active\",\"kind\":\"bounty\",\"itemId\":\"t1\",\"itemName\":\"Target\",\"evidence\":[],\"dueDay\":5"),
                Con(",\"id\":\"b2\",\"status\":\"active\",\"kind\":\"bounty\",\"itemId\":\"t2\",\"itemName\":\"Target2\",\"evidence\":[],\"dueDay\":5"));
            return state;
        }
        var s5 = ContractCore.SettleContracts(S5State(), Obj("{\"nowDay\":1,\"evidence\":[{\"receiptId\":\"b1r\",\"tag\":\"action\",\"itemId\":\"t1\"},{\"receiptId\":\"b2r\",\"tag\":\"action\",\"itemId\":\"other\",\"item\":\"target2\"},{\"receiptId\":\"b3r\",\"itemId\":\"t2\"},{\"receiptId\":\"b4r\",\"tag\":\"service\",\"itemId\":\"t2\"}]}"));
        var settles = new[] { s1, s2, s3, s4, s5 };
        for (var i = 0; i < settles.Length; i++)
            Assert.Equal(SettleExpected[i], SettleJson(settles[i]));
    }
}
