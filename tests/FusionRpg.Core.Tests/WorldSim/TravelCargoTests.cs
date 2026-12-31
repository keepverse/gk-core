using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.4-5a parity with snapshot <c>travel-locations.ts</c>, <c>warehouse-site.ts</c>
/// and <c>cargo.service.ts</c> pure core (timetable validation/defaults, prepare plans,
/// boundary, progress transfers/sales, proof of delivery, cargo knowledge). Golden
/// vectors from snapshot TS under Node 25. cargoChoices/change/guard wait for normalized
/// inventory stacks (T8.4-6) and prompt scrubbers stay shell.
/// </summary>
public class TravelCargoTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonArray Arr(string json) => JsonNode.Parse(json)!.AsArray();
    static JsonNode? Clone(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static JsonObject With(string baseJson, string extra = "")
    {
        var obj = Obj(baseJson);
        var clean = extra.TrimStart(',');
        if (clean.Length > 0)
            foreach (var pair in Obj("{" + clean + "}"))
                obj[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
        return obj;
    }

    static readonly string?[] TraveledExpected = { null, null, "Gate", "Lake", "Dup", null, null };
    static readonly string?[] SiteExpected = { null, "{\"id\":\"p0\",\"bag\":\"p0\"}", null, null, "{\"id\":\"fallback\",\"bag\":\"fallback\"}", "{\"id\":\"w1/r1/p1\",\"bag\":\"w1/r1/p1\"}", null, null, null, null, null, "{\"id\":\"w1/r1/p3\",\"bag\":\"w1/r1/p3\"}", "{\"id\":\"World-A/R-1/P_1\",\"bag\":\"ref-26bbc1ea3d5f0c06b8777b9c569457c1f566490480282479306c3e6ecde04854\"}", "{\"id\":\"p0\",\"bag\":\"p0\"}", "{\"id\":\"fb\",\"bag\":\"fb\"}", "{\"id\":\"fb\",\"bag\":\"fb\"}" };
    static readonly string[] RoutesExpected = { "[]", "[]", "[]", "[]", "[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"w1/r1/p1\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\"}]", "[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"w1/r1/p1\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"lost\",\"causeRef\":\"storm\"}]", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"w1/r1/p1\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"held\",\"causeRef\":\"hold\",\"releaseMinute\":300}]", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"w1/r1/p1\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"buyer\":{\"atMinute\":500,\"name\":\"Buyer\",\"witnesses\":[\"a\",\"b\"]}}]", "[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"w1/r1/p1\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"buyer\":{\"atMinute\":500,\"name\":\"B\",\"witnesses\":[\"a\"]}}]", "[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"w1/r1/p1\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"buyer\":{\"atMinute\":500,\"name\":\"B\",\"witnesses\":[]}}]", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"w1/r1/p1\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\"}]", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "{\"error\":\"Invalid cargo timetable\",\"status\":400}", "0", "3150", "60", "-1440" };
    static readonly string[] PrepareExpected = { "[]", "[]", "[]", "[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"dest\",\"item\":\"grain\",\"departureMinute\":1,\"arrivalMinute\":2,\"price\":1,\"currency\":\"gold\",\"outcome\":\"delivered\",\"holder\":\"warehouse:dest\"}]", "[{\"id\":\"r1\",\"from\":\"Alpha\",\"to\":\"w1/r1/p1\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"holder\":\"warehouse:w1/r1/p1\",\"sale\":500,\"witnessRef\":\"9bbbc01bba6c90bf6807ddbc1b8c372e7460c5841d1cb38f8f374681d32d64fc\"}]", "[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"a/b/c/d\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"holder\":\"warehouse:a/b/c/d\"}]", "[{\"id\":\"r1\",\"from\":\"Alpha\",\"to\":\"w1/r1/p1\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"holder\":\"warehouse:w1/r1/p1\",\"sale\":500,\"witnessRef\":\"9bbbc01bba6c90bf6807ddbc1b8c372e7460c5841d1cb38f8f374681d32d64fc\"}]", "[{\"id\":\"r1\",\"from\":\"Alpha\",\"to\":\"w1/r1/p1\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"holder\":\"warehouse:w1/r1/p1\",\"sale\":500,\"witnessRef\":\"9bbbc01bba6c90bf6807ddbc1b8c372e7460c5841d1cb38f8f374681d32d64fc\"}]" };
    static readonly string?[] BoundaryExpected = { "null", "null", "null", "null", "null", "null", "null", "null", "1440" };
    static readonly string?[] ProofExpected = { "null", "{\"obligationId\":\"o1\",\"operation\":\"dispatch\",\"status\":\"delivered\",\"routeId\":\"r1\",\"cargoStackId\":\"s1\",\"quantity\":1,\"toHolder\":\"warehouse:x\",\"settledAtMinute\":100}", "{\"obligationId\":\"o1\",\"operation\":\"deliver\",\"status\":\"delivered\",\"routeId\":\"r1\",\"cargoStackId\":\"s1\",\"quantity\":1,\"toHolder\":\"warehouse:x\",\"settledAtMinute\":100}", "null", "null", "null", "null", "null" };
    static readonly string[] KnowledgeExpected = { "{\"definitions\":[{\"id\":\"cargo.r1.buyer\",\"source\":\"prose\",\"text\":\"Buyer\",\"secret\":true,\"site\":\"w1/r1/p1\",\"kind\":\"fact\",\"derivedBy\":\"sim\",\"occurredAtMinute\":1940}],\"entries\":[{\"eventId\":\"t1:w1\",\"holderId\":\"w1\",\"factId\":\"cargo.r1.buyer\",\"factSource\":\"prose\",\"stance\":\"knows\",\"via\":\"seen\",\"atMinute\":1940,\"sourceRef\":{\"chatId\":\"chat-1\",\"messageId\":\"\",\"swipeIndex\":0,\"owner\":\"S1\",\"eventId\":\"t1:w1\",\"effectId\":\"t1\",\"revision\":0}},{\"eventId\":\"t1:w2\",\"holderId\":\"w2\",\"factId\":\"cargo.r1.buyer\",\"factSource\":\"prose\",\"stance\":\"knows\",\"via\":\"seen\",\"atMinute\":1940,\"sourceRef\":{\"chatId\":\"chat-1\",\"messageId\":\"\",\"swipeIndex\":0,\"owner\":\"S1\",\"eventId\":\"t1:w2\",\"effectId\":\"t1\",\"revision\":0}}]}", "{\"definitions\":[],\"entries\":[]}", "{\"definitions\":[],\"entries\":[]}", "{\"definitions\":[],\"entries\":[]}", "{\"definitions\":[],\"entries\":[]}" };
    static readonly string[] ProgressExpected = { "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"transfer:t1\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"in_transit\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200,\"departedAtMinute\":100}]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"transfer:t1\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"in_transit\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200}]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"delivered\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200,\"departedAtMinute\":100,\"settledAtMinute\":200}]}}", "{\"stacks\":[{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"lost\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200,\"departedAtMinute\":100,\"settledAtMinute\":200,\"lossRef\":\"storm\"}]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"bag\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"returned\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200,\"departedAtMinute\":100,\"settledAtMinute\":200}]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"transfer:t1\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"in_transit\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200,\"departedAtMinute\":100,\"heldAtMinute\":200,\"causeRef\":\"hold\"}]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"delivered\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200,\"departedAtMinute\":100,\"heldAtMinute\":200,\"causeRef\":\"hold\",\"settledAtMinute\":300}]}}", "{\"error\":\"Cargo ownership mismatch\",\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"in_transit\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200,\"departedAtMinute\":100}]},\"inventory\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":2,\"holder\":\"transfer:t1\"}]}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"transfer:t1\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"other\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"in_transit\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200,\"departedAtMinute\":100}]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"transfer:t1\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"},{\"id\":\"other\",\"name\":\"Gold\",\"item\":\"gold\",\"quantity\":5},{\"id\":\"s0\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"buyer\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"tS1\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":100,\"status\":\"delivered\",\"operation\":\"dispatch\",\"routeId\":\"rx\",\"settledAtMinute\":200},{\"transferId\":\"tS0\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s0\",\"cargoStackId\":\"s0\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":90,\"status\":\"delivered\",\"operation\":\"dispatch\",\"routeId\":\"ry\",\"settledAtMinute\":150},{\"transferId\":\"cargo-sale-r1\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"buyer\",\"itemId\":\"grain\",\"sourceStackId\":\"s0\",\"cargoStackId\":\"s0\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":500,\"status\":\"delivered\",\"causeRef\":\"market:r1\",\"operation\":\"sale\",\"routeId\":\"r1\",\"witnessRef\":\"wit\",\"settledAtMinute\":500,\"price\":50,\"currency\":\"gold\"}]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"tS1\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":100,\"status\":\"delivered\",\"operation\":\"dispatch\",\"routeId\":\"rx\",\"settledAtMinute\":200},{\"transferId\":\"tsale\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"buyer\",\"itemId\":\"grain\",\"sourceStackId\":\"s9\",\"cargoStackId\":\"s9\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":400,\"status\":\"delivered\",\"operation\":\"sale\",\"routeId\":\"r1\",\"settledAtMinute\":500}]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Wood\",\"item\":\"wood\",\"quantity\":1,\"holder\":\"warehouse:B\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[]}}", "{\"stacks\":[{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"},{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"buyer\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"delivered\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":200,\"arrivalMinute\":300,\"departedAtMinute\":200,\"settledAtMinute\":300},{\"transferId\":\"cargo-sale-r1\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"buyer\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":300,\"status\":\"delivered\",\"causeRef\":\"market:r1\",\"operation\":\"sale\",\"routeId\":\"r1\",\"witnessRef\":\"wit\",\"settledAtMinute\":300,\"price\":50,\"currency\":\"gold\"}]}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}],\"economy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"delivered\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200,\"departedAtMinute\":100,\"settledAtMinute\":300}]}}" };

    static string? Raw(string? json) => json;

    static string RoutesJson(JsonObject meta)
    {
        try { return TravelCargoCore.CargoRoutes(meta).ToJsonString(); }
        catch (GameRouteException e) { return new JsonObject { ["error"] = e.Message, ["status"] = e.StatusCode }.ToJsonString(); }
    }

    static JsonObject Atlas(string extra = "") =>
        With("{\"worldId\":\"w1\",\"current\":{\"worldId\":\"w1\",\"regionId\":\"r1\",\"placeId\":\"p1\"},\"regions\":[{\"regionId\":\"r1\",\"places\":[{\"placeId\":\"p1\",\"name\":\"P1\"},{\"placeId\":\"p2\",\"name\":\"P2\",\"ruined\":true}]}]}", extra);

    static JsonObject CfgMeta(JsonNode? cargo, string flagsExtra = "")
    {
        var extensions = new JsonObject();
        if (cargo is not null)
            extensions["A3"] = new JsonObject { ["enabled"] = true, ["config"] = new JsonObject { ["cargo"] = Clone(cargo) } };
        else extensions["A3"] = new JsonObject { ["enabled"] = true, ["config"] = new JsonObject() };
        extensions["SIM2"] = true;
        extensions["F1"] = true;
        if (flagsExtra.Length > 0)
            foreach (var pair in Obj("{" + flagsExtra.TrimStart(',') + "}"))
                extensions[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
        return new JsonObject
        {
            ["gameExtensions"] = extensions,
            ["gameTime"] = new JsonObject { ["day"] = 3, ["hour"] = 4, ["minute"] = 30 },
            ["gameWorldRegions"] = Atlas(),
        };
    }

    static JsonObject RouteBase(string extra = "") =>
        With("{\"id\":\"r1\",\"from\":\"A\",\"to\":\"w1/r1/p1\",\"fromLabel\":\"  Alpha  \",\"toLabel\":\" Beta \",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\"}", extra);

    [Fact]
    public void Travel_sites_and_cargo_timetable_prepare_boundary_match_golden()
    {
        var atlasRegions = "{\"current\":{\"placeId\":\"p3\"},\"regions\":[{\"places\":[{\"placeId\":\"p1\",\"name\":\"  Gate  \"},{\"placeId\":\"p2\",\"name\":\"Town\"},{\"placeId\":\"p2\",\"name\":\"Dup\"},{\"placeId\":\"p3\",\"name\":\" \"},{\"placeId\":\"p4\",\"name\":\"Lake\"}]}]}";
        var travelInputs = new JsonNode?[]
        {
            new JsonObject(),
            Obj("{\"gameWorldRegions\":{\"regions\":[]}}"),
            Obj("{\"gameWorldPlaceId\":\"p1\",\"gameWorldWalk\":{\"to\":\"p2\"},\"gameWorldRegions\":" + atlasRegions + "}"),
            Obj("{\"gameWorldPlaceId\":\"p4\",\"gameWorldRegions\":" + atlasRegions + "}"),
            Obj("{\"gameWorldRegions\":{\"current\":{\"placeId\":\"p2\"},\"regions\":[{\"places\":[{\"placeId\":\"p1\",\"name\":\"  Gate  \"},{\"placeId\":\"p2\",\"name\":\"Town\"},{\"placeId\":\"p2\",\"name\":\"Dup\"},{\"placeId\":\"p3\",\"name\":\" \"},{\"placeId\":\"p4\",\"name\":\"Lake\"}]}]}}"),
            Obj("{\"gameWorldPlaceId\":\"p3\",\"gameWorldRegions\":" + atlasRegions + "}"),
            Obj("{\"gameWorldPlaceId\":\"nope\",\"gameWorldRegions\":" + atlasRegions + "}"),
        };
        for (var i = 0; i < TraveledExpected.Length; i++)
            Assert.Equal(TraveledExpected[i], TravelCargoCore.TraveledPlaceName(travelInputs[i]!.AsObject()));

        var ext = "{\"gameExtensions\":{\"OPEN_WORLD\":{\"enabled\":true}}}";
        (string Json, string? Fallback)[] siteInputs =
        {
            ("{}", null),
            ("{\"gameWorldPlaceId\":\" p0 \"}", null),
            ("{\"gameTransitStop\":{\"at\":1},\"gameWorldPlaceId\":\"p0\"}", null),
            (ext, null),
            (MergeText(ext, "{\"gameWorldPlaceId\":\"fallback\"}"), null),
            (MergeText(ext, "{\"gameWorldRegions\":" + Atlas().ToJsonString() + "}"), null),
            (MergeText(ext, "{\"gameWorldRegions\":" + Atlas().ToJsonString() + ",\"gameTransitStop\":{\"at\":2}}"), null),
            (MergeText(ext, "{\"gameWorldRegions\":" + Atlas(",\"current\":{\"worldId\":\"w2\",\"regionId\":\"r1\",\"placeId\":\"p1\"}").ToJsonString() + "}"), null),
            (MergeText(ext, "{\"gameWorldRegions\":" + Atlas(",\"current\":{\"worldId\":\"w1\",\"regionId\":\"r1\",\"placeId\":\"p2\"}").ToJsonString() + "}"), null),
            (MergeText(ext, "{\"gameWorldRegions\":" + Atlas(",\"current\":{\"worldId\":\"w/1\",\"regionId\":\"r1\",\"placeId\":\"p1\"}").ToJsonString() + "}"), null),
            (MergeText(ext, "{\"gameWorldRegions\":" + Atlas(",\"regions\":[{\"regionId\":\"r1\",\"places\":[{\"placeId\":\"p1\",\"name\":\"P1\",\"ruined\":true}]}]").ToJsonString() + "}"), null),
            (MergeText(ext, "{\"gameWorldRegions\":" + Atlas(",\"current\":{\"worldId\":\"w1\",\"regionId\":\"r1\",\"placeId\":\"p3\"},\"regions\":[{\"regionId\":\"r1\",\"places\":[{\"placeId\":\"p3\",\"name\":\"P3\"}]}]").ToJsonString() + "}"), null),
            (MergeText(ext, "{\"gameWorldRegions\":" + Atlas(",\"worldId\":\"World-A\",\"current\":{\"worldId\":\"World-A\",\"regionId\":\"R-1\",\"placeId\":\"P_1\"},\"regions\":[{\"regionId\":\"R-1\",\"places\":[{\"placeId\":\"P_1\",\"name\":\"P1\"}]}]").ToJsonString() + "}"), null),
            ("{\"gameExtensions\":{\"OPEN_WORLD\":false},\"gameWorldPlaceId\":\"p0\",\"gameWorldRegions\":" + Atlas().ToJsonString() + "}", null),
            ("{\"gameWorldRegions\":" + Atlas().ToJsonString() + "}", "fb"),
            ("{\"gameWorldRegions\":" + Atlas(",\"worldId\":null").ToJsonString() + "}", "fb"),
        };
        for (var i = 0; i < SiteExpected.Length; i++)
        {
            var result = TravelCargoCore.WarehouseSite(Obj(siteInputs[i].Json), siteInputs[i].Fallback);
            Assert.Equal(SiteExpected[i], result?.ToJsonString());
        }

        JsonObject? MetaFlags(string cargoJson, string flags = "") =>
            cargoJson == "UNDEF" ? CfgMeta(null, flags) : CfgMeta(Arr(cargoJson), flags);
        var routeCases = new[]
        {
            RoutesJson(new JsonObject()),
            RoutesJson(Obj("{\"gameExtensions\":{\"A3\":true}}")),
            RoutesJson(CfgMeta(null)),
            RoutesJson(CfgMeta(Arr("[]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase().ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"fromLabel\":\"  Alpha  \",\"outcome\":\"lost\",\"causeRef\":\"storm\"").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase().ToJsonString() + "," + RouteBase(",\"id\":\"r2\"").ToJsonString() + "," + RouteBase().ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + string.Join(",", Enumerable.Range(0, 33).Select(i => RouteBase(",\"id\":\"r" + i + "\"").ToJsonString())) + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"id\":\"bad id!\"").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"from\":\" \"").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"arrivalMinute\":100").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"item\":\"gold\"").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"to\":\"A\"").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"outcome\":\"lost\"").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"outcome\":\"held\",\"releaseMinute\":200").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"outcome\":\"held\",\"releaseMinute\":300,\"causeRef\":\"hold\"").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"releaseMinute\":300").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"buyer\":{\"atMinute\":500,\"name\":\" Buyer \",\"witnesses\":[\"a\",\"b\"]}").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"buyer\":{\"atMinute\":500,\"name\":\"B\",\"witnesses\":[\"a\"],\"extra\":1}").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"buyer\":{\"atMinute\":500,\"name\":\"B\"}").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"buyer\":{\"atMinute\":500,\"name\":\"B\",\"witnesses\":[" + string.Join(",", Enumerable.Range(0, 17).Select(i => "\"w" + i + "\"")) + "]}").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"price\":0").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"price\":1000000").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"price\":1.5").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"departureMinute\":-1").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"extraField\":1").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"fromLabel\":\"" + new string('x', 129) + "\"").ToJsonString() + "]"))),
            RoutesJson(CfgMeta(Arr("[" + RouteBase(",\"outcome\":\"returned\"").ToJsonString() + "]"))),
            TravelCargoCore.CargoMinute(new JsonObject()).ToString(),
            TravelCargoCore.CargoMinute(Obj("{\"gameTime\":{\"day\":3,\"hour\":4,\"minute\":30}}")).ToString(),
            TravelCargoCore.CargoMinute(Obj("{\"gameTime\":{\"hour\":1}}")).ToString(),
            TravelCargoCore.CargoMinute(Obj("{\"gameTime\":{\"day\":0,\"hour\":0,\"minute\":0}}")).ToString(),
        };
        for (var i = 0; i < routeCases.Length; i++) Assert.True(RoutesExpected[i] == routeCases[i], $"idx {i}: expected {RoutesExpected[i]} actual {routeCases[i]}");

        var validRoute = With("{\"id\":\"r1\",\"from\":\"Alpha\",\"to\":\"w1/r1/p1\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"buyer\":{\"atMinute\":500,\"name\":\"Buyer\",\"witnesses\":[\"w1\",\"w1\",\"w2\"]}}");
        var validRoute2 = With("{\"id\":\"r2\",\"from\":\"Alpha\",\"to\":\"w1/r1/p3\",\"item\":\"wood\",\"departureMinute\":102,\"arrivalMinute\":202,\"price\":51,\"currency\":\"gold\",\"outcome\":\"delivered\",\"buyer\":{\"atMinute\":300,\"name\":\"Buyer2\",\"witnesses\":[]}}");
        var validJson = validRoute.ToJsonString();
        var longTo = string.Concat(Enumerable.Repeat("long", 20));
        var prepareInputs = new JsonObject[]
        {
            CfgMeta(Arr("[" + validJson + "]")),
            CfgMeta(Arr("[" + validRoute2.ToJsonString() + "]")),
            CfgMeta(Arr("[" + With(validJson, ",\"to\":\"" + longTo + "\"").ToJsonString() + "," + With(validRoute.ToJsonString(), ",\"id\":\"r3\",\"to\":\"w1/r1/p2\"").ToJsonString() + "]")),
            Obj("{\"gameExtensions\":{\"A3\":{\"enabled\":true,\"config\":{\"cargo\":[{\"id\":\"r1\",\"from\":\"A\",\"to\":\"dest\",\"item\":\"grain\",\"departureMinute\":1,\"arrivalMinute\":2,\"price\":1,\"currency\":\"gold\"}]}},\"SIM2\":true,\"F1\":true}}"),
            Obj("{\"gameExtensions\":{\"A3\":{\"enabled\":true,\"config\":{\"cargo\":[" + validJson + "]}},\"SIM2\":true,\"F1\":true}}"),
            Obj("{\"gameExtensions\":{\"A3\":{\"enabled\":true,\"config\":{\"cargo\":[" + RouteBase(",\"to\":\"a/b/c/d\"").ToJsonString() + "]}},\"SIM2\":true,\"F1\":true}}"),
            CfgMeta(Arr("[" + validJson + "]"), ",\"OPEN_WORLD\":{\"enabled\":true}"),
            With(CfgMeta(Arr("[" + validJson + "]"), ",\"OPEN_WORLD\":{\"enabled\":true}").ToJsonString(), ",\"gameTransitStop\":{\"at\":1}"),
        };
        for (var i = 0; i < PrepareExpected.Length; i++)
            Assert.Equal(PrepareExpected[i], TravelCargoCore.PrepareCargo(prepareInputs[i]).ToJsonString());

        var plans = TravelCargoCore.PrepareCargo(CfgMeta(Arr("[" + validJson + "," + validRoute2.ToJsonString() + "]")));
        var manual = Obj("{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"item\":\"grain\",\"departureMinute\":0,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"holder\":\"warehouse:B\",\"sale\":500,\"witnessRef\":\"wit\"}");
        var boundaries = new double?[]
        {
            TravelCargoCore.CargoBoundary(plans, 0, 100000), TravelCargoCore.CargoBoundary(plans, 0, 0), TravelCargoCore.CargoBoundary(plans, 100, 200),
            TravelCargoCore.CargoBoundary(plans, 100, 201), TravelCargoCore.CargoBoundary(plans, 4599, 4641), TravelCargoCore.CargoBoundary(plans, 4640, 4641),
            TravelCargoCore.CargoBoundary(plans, 999999, 1000000), TravelCargoCore.CargoBoundary(new JsonArray(), 0, 100),
            TravelCargoCore.CargoBoundary(new JsonArray(manual), 0, 1440),
        };
        for (var i = 0; i < BoundaryExpected.Length; i++)
        {
            var actual = boundaries[i].HasValue ? System.Text.Json.JsonSerializer.Serialize(boundaries[i]!.Value) : "null";
            Assert.Equal(BoundaryExpected[i], actual);
        }
    }

    [Fact]
    public void Cargo_proof_knowledge_progress_match_golden()
    {
        var proofRecords = new JsonNode?[]
        {
            null,
            Arr("[{\"obligationId\":\"o1\",\"operation\":\"dispatch\",\"status\":\"delivered\",\"routeId\":\"r1\",\"cargoStackId\":\"s1\",\"quantity\":1,\"toHolder\":\"warehouse:x\",\"settledAtMinute\":100}]"),
            Arr("[{\"obligationId\":\"o1\",\"operation\":\"deliver\",\"status\":\"delivered\",\"routeId\":\"r1\",\"cargoStackId\":\"s1\",\"quantity\":1,\"toHolder\":\"warehouse:x\",\"settledAtMinute\":100}]"),
            Arr("[{\"obligationId\":\"o1\",\"operation\":\"sale\",\"status\":\"delivered\",\"routeId\":\"r1\",\"cargoStackId\":\"s1\",\"quantity\":1,\"toHolder\":\"warehouse:x\",\"settledAtMinute\":100}]"),
            Arr("[{\"obligationId\":\"o1\",\"operation\":\"dispatch\",\"status\":\"delivered\",\"routeId\":\"r1\",\"cargoStackId\":\"s1\",\"quantity\":2,\"toHolder\":\"warehouse:x\",\"settledAtMinute\":100}]"),
            Arr("[{\"obligationId\":\"o1\",\"operation\":\"dispatch\",\"status\":\"delivered\",\"routeId\":\"r1\",\"cargoStackId\":\"s1\",\"quantity\":1,\"toHolder\":\"bag\",\"settledAtMinute\":100}]"),
            Arr("[{\"obligationId\":\"o1\",\"operation\":\"dispatch\",\"status\":\"delivered\",\"routeId\":\"r1\",\"cargoStackId\":\"s1\",\"quantity\":1,\"toHolder\":\"warehouse:x\"}]"),
            Arr("[{\"obligationId\":\"o1\",\"operation\":\"dispatch\",\"status\":\"in_transit\",\"routeId\":\"r1\",\"cargoStackId\":\"s1\",\"quantity\":1,\"toHolder\":\"warehouse:x\",\"settledAtMinute\":100}]"),
        };
        var days = new double[] { 5, 5, 1, 5, 5, 5, 5, 5 };
        for (var i = 0; i < ProofExpected.Length; i++)
        {
            var result = TravelCargoCore.ProofOfDelivery(proofRecords[i] as JsonArray, "o1", days[i]);
            Assert.Equal(ProofExpected[i] == "null" ? null : ProofExpected[i], result?.ToJsonString());
        }

        var validRoute = With("{\"id\":\"r1\",\"from\":\"Alpha\",\"to\":\"w1/r1/p1\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"buyer\":{\"atMinute\":500,\"name\":\"Buyer\",\"witnesses\":[\"w1\",\"w1\",\"w2\"]}}");
        var validJson = validRoute.ToJsonString();
        var proofRec = "{\"transferId\":\"t1\",\"routeId\":\"r1\",\"operation\":\"sale\",\"status\":\"delivered\",\"itemId\":\"grain\",\"witnessRef\":\"9bbbc01bba6c90bf6807ddbc1b8c372e7460c5841d1cb38f8f374681d32d64fc\",\"settledAtMinute\":500}";
        JsonObject KnowledgeMeta(string time, string recJson, string buyerWitnessOverride = "", bool s1Enabled = true)
        {
            var routeJson = buyerWitnessOverride.Length > 0 ? With(validJson, buyerWitnessOverride).ToJsonString() : validJson;
            return With("{\"gameExtensions\":{\"S1\":" + (s1Enabled ? "true" : "false") + ",\"A3\":{\"enabled\":true,\"config\":{\"cargo\":[" + routeJson + "]}},\"SIM2\":true,\"F1\":true},\"gameTime\":" + time + ",\"gameEconomy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[" + recJson + "]}}");
        }
        var knowledgeCases = new[]
        {
            TravelCargoCore.CargoKnowledge(KnowledgeMeta("{\"day\":3,\"hour\":0,\"minute\":0}", proofRec), "chat-1"),
            TravelCargoCore.CargoKnowledge(KnowledgeMeta("{\"day\":1,\"hour\":0,\"minute\":0}", proofRec), "chat-1"),
            TravelCargoCore.CargoKnowledge(KnowledgeMeta("{\"day\":3,\"hour\":0,\"minute\":0}", proofRec.Replace("9bbbc01bba6c90bf6807ddbc1b8c372e7460c5841d1cb38f8f374681d32d64fc", "other")), "chat-1"),
            TravelCargoCore.CargoKnowledge(KnowledgeMeta("{\"day\":3,\"hour\":0,\"minute\":0}", proofRec, ",\"buyer\":{\"atMinute\":500,\"name\":\"Buyer\",\"witnesses\":[\"w1\",\"w2\",\"w1\"]}"), "chat-1"),
            TravelCargoCore.CargoKnowledge(KnowledgeMeta("{\"day\":3,\"hour\":0,\"minute\":0}", proofRec, "", false), "chat-1"),
        };
        for (var i = 0; i < KnowledgeExpected.Length; i++)
            Assert.Equal(KnowledgeExpected[i], new JsonObject { ["definitions"] = Clone(knowledgeCases[i].Definitions), ["entries"] = Clone(knowledgeCases[i].Entries) }.ToJsonString());

        string PlanP(string extra = "") => With("{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"holder\":\"warehouse:B\",\"sale\":500,\"witnessRef\":\"wit\"}", extra).ToJsonString();
        JsonObject PlanO(string extra = "") => With("{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"item\":\"grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"gold\",\"outcome\":\"delivered\",\"holder\":\"warehouse:B\",\"sale\":500,\"witnessRef\":\"wit\"}", extra);
        string ShipRec(string extra = "") => With("{\"transferId\":\"t1\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":100,\"status\":\"in_transit\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"departureMinute\":100,\"arrivalMinute\":200}", extra).ToJsonString();
        string InvP() => "[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"transfer:t1\"},{\"id\":\"s2\",\"name\":\"Other\",\"item\":\"wood\",\"quantity\":2,\"holder\":\"bag\"}]";
        string EconomyWith(string recs) => "{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":" + recs + "}";
        string Prog(string plansJson, string economyJson, string inventoryJson, double minute)
        {
            var economy = Obj(economyJson);
            var inventory = Arr(inventoryJson);
            try
            {
                var stacks = TravelCargoCore.ProgressCargo(Arr(plansJson), economy, inventory, minute);
                return new JsonObject { ["stacks"] = Clone(stacks), ["economy"] = Clone(economy) }.ToJsonString();
            }
            catch (InvalidOperationException e)
            {
                return new JsonObject { ["error"] = e.Message, ["economy"] = Clone(economy), ["inventory"] = Clone(inventory) }.ToJsonString();
            }
        }
        string P(string planJson) => "[" + planJson + "]";
        var pCases = new[]
        {
            Prog(P(PlanP()), EconomyWith("[" + ShipRec() + "]"), InvP(), 100),
            Prog(P(PlanP()), EconomyWith("[" + ShipRec() + "]"), InvP(), 150),
            Prog(P(PlanP()), EconomyWith("[" + ShipRec(",\"departedAtMinute\":100") + "]"), InvP(), 200),
            Prog(P(PlanP(",\"outcome\":\"lost\",\"causeRef\":\"storm\"")), EconomyWith("[" + ShipRec(",\"departedAtMinute\":100") + "]"), InvP(), 200),
            Prog(P(PlanP(",\"outcome\":\"returned\"")), EconomyWith("[" + ShipRec(",\"departedAtMinute\":100") + "]"), InvP(), 200),
            Prog(P(PlanP(",\"outcome\":\"held\",\"releaseMinute\":300,\"causeRef\":\"hold\"")), EconomyWith("[" + ShipRec(",\"departedAtMinute\":100") + "]"), InvP(), 200),
            Prog(P(PlanP(",\"outcome\":\"held\",\"releaseMinute\":300,\"causeRef\":\"hold\"")), EconomyWith("[" + ShipRec(",\"departedAtMinute\":100,\"heldAtMinute\":200,\"causeRef\":\"hold\"") + "]"), InvP(), 300),
            Prog(P(PlanP()), EconomyWith("[" + ShipRec(",\"departedAtMinute\":100") + "]"), "[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":2,\"holder\":\"transfer:t1\"}]", 200),
            Prog(P(PlanP()), EconomyWith("[" + ShipRec(",\"departedAtMinute\":100,\"toHolder\":\"other\"") + "]"), InvP(), 200),
            Prog(P(PlanP()), EconomyWith("[]"), InvP(), 500),
            Prog(P(PlanP()), EconomyWith("[{\"transferId\":\"tS1\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":100,\"status\":\"delivered\",\"operation\":\"dispatch\",\"routeId\":\"rx\",\"settledAtMinute\":200},{\"transferId\":\"tS0\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s0\",\"cargoStackId\":\"s0\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":90,\"status\":\"delivered\",\"operation\":\"dispatch\",\"routeId\":\"ry\",\"settledAtMinute\":150}]"), "[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"},{\"id\":\"s0\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"},{\"id\":\"other\",\"name\":\"Gold\",\"item\":\"gold\",\"quantity\":5}]", 500),
            Prog(P(PlanP()), EconomyWith("[{\"transferId\":\"tS1\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"warehouse:B\",\"itemId\":\"grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":100,\"status\":\"delivered\",\"operation\":\"dispatch\",\"routeId\":\"rx\",\"settledAtMinute\":200},{\"transferId\":\"tsale\",\"fromHolder\":\"warehouse:B\",\"toHolder\":\"buyer\",\"itemId\":\"grain\",\"sourceStackId\":\"s9\",\"cargoStackId\":\"s9\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":400,\"status\":\"delivered\",\"operation\":\"sale\",\"routeId\":\"r1\",\"settledAtMinute\":500}]"), "[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"}]", 500),
            Prog(P(PlanP()), EconomyWith("[]"), "[{\"id\":\"s1\",\"name\":\"Wood\",\"item\":\"wood\",\"quantity\":1,\"holder\":\"warehouse:B\"}]", 500),
            Prog(P(PlanP().Replace(",\"sale\":500", "")), EconomyWith("[]"), "[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"grain\",\"quantity\":1,\"holder\":\"warehouse:B\"}]", 500),
            Prog("[" + PlanP(",\"departureMinute\":200,\"arrivalMinute\":300") + "," + PlanP(",\"sale\":300") + "]", EconomyWith("[" + ShipRec(",\"departureMinute\":200,\"arrivalMinute\":300,\"departedAtMinute\":200") + "]"), InvP(), 300),
            Prog(P(PlanP(",\"outcome\":\"held\",\"releaseMinute\":300,\"causeRef\":\"hold\"")), EconomyWith("[" + ShipRec(",\"departedAtMinute\":100") + "]"), InvP(), 300),
        };
        for (var i = 0; i < ProgressExpected.Length; i++) Assert.Equal(ProgressExpected[i], pCases[i]);
    }

    static string MergeText(string baseJson, string extraJson)
    {
        var obj = Obj(baseJson);
        foreach (var pair in Obj(extraJson))
            obj[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
        return obj.ToJsonString();
    }
}
