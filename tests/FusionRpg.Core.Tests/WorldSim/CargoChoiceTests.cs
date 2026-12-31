using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.4-6b cargo choices/change/guard + inventoryWithoutCargo from snapshot
/// <c>cargo.service.ts</c> (second half) using the ported normalized stacks and
/// transfer stack core. Golden vectors from snapshot TS under Node 25.
/// </summary>
public class CargoChoiceTests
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

    static readonly string[] ChoicesExpected = { "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"choices\":[\"dispatch\",\"decline\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"choices\":[\"dispatch\",\"decline\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"receipt\":{\"id\":\"t0\",\"status\":\"reserved\"},\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"stock\":2,\"choices\":[\"buy\",\"deliver\",\"sell\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"stock\":2,\"choices\":[\"deliver\",\"sell\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"stock\":0,\"choices\":[\"deliver\",\"sell\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"stock\":2,\"priceConflict\":true,\"choices\":[\"deliver\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"receipt\":{\"id\":\"t1\",\"status\":\"reserved\"},\"stock\":0,\"choices\":[\"sell\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"receipt\":{\"id\":\"t1\",\"status\":\"held\"},\"stock\":2,\"choices\":[\"buy\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"receipt\":{\"id\":\"t1\",\"status\":\"in_transit\"},\"stock\":2,\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"receipt\":{\"id\":\"t1\",\"status\":\"in_transit\"},\"stock\":2,\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"stock\":2,\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"receipt\":{\"id\":\"t1\",\"status\":\"in_transit\"},\"stock\":2,\"choices\":[\"buy\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"choices\":[]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"stock\":2,\"choices\":[\"buy\",\"deliver\",\"sell\"]}", "{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"price\":50,\"currency\":\"coin:gold\",\"departureMinute\":100,\"arrivalMinute\":200,\"choices\":[\"dispatch\",\"decline\"]}" };
    static readonly string?[] ChangeExpected = { null, "{\"stacks\":[{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":2}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"cargoDeclines\":[\"r1\"]}},\"journal\":[],\"value\":{}}", "{\"stacks\":[{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":2}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"transfers\":[{\"transferId\":\"told\",\"fromHolder\":\"x\",\"toHolder\":\"y\",\"itemId\":\"core/grain\",\"sourceStackId\":\"zz\",\"cargoStackId\":\"zz\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":1,\"status\":\"delivered\"}],\"cargoDeclines\":[\"old\",\"r1\"],\"accounts\":[],\"haggles\":{}}},\"journal\":[],\"value\":{}}", "{\"stacks\":[{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1},{\"id\":\"g1:t:cargo-req1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"transfer:cargo-req1\"}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"transfers\":[{\"transferId\":\"told\",\"fromHolder\":\"x\",\"toHolder\":\"y\",\"itemId\":\"core/grain\",\"sourceStackId\":\"zz\",\"cargoStackId\":\"zz\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":1,\"status\":\"delivered\"},{\"transferId\":\"cargo-req1\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-req1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":60,\"status\":\"in_transit\",\"causeRef\":\"route:r1\",\"operation\":\"dispatch\",\"routeId\":\"r1\",\"departureMinute\":100,\"arrivalMinute\":200}],\"accounts\":[],\"haggles\":{}}},\"journal\":[],\"value\":{\"transferId\":\"cargo-req1\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-req1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":60,\"status\":\"in_transit\",\"causeRef\":\"route:r1\",\"operation\":\"dispatch\",\"routeId\":\"r1\",\"departureMinute\":100,\"arrivalMinute\":200}}", "{\"stacks\":[{\"id\":\"s1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"bag\"},{\"id\":\"s1:t:cargo-req2\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"transfer:cargo-req2\"}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"cargo-req2\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1:t:cargo-req2\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":60,\"status\":\"in_transit\",\"causeRef\":\"route:r1\",\"operation\":\"dispatch\",\"routeId\":\"r1\",\"departureMinute\":100,\"arrivalMinute\":200,\"obligationId\":\"ob1\"}]}},\"journal\":[],\"value\":{\"transferId\":\"cargo-req2\",\"fromHolder\":\"bag\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1:t:cargo-req2\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":60,\"status\":\"in_transit\",\"causeRef\":\"route:r1\",\"operation\":\"dispatch\",\"routeId\":\"r1\",\"departureMinute\":100,\"arrivalMinute\":200,\"obligationId\":\"ob1\"}}", "{\"stacks\":[{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"transfer:cargo-req3\"}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"cargo-req3\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":60,\"status\":\"in_transit\",\"causeRef\":\"route:r1\",\"operation\":\"dispatch\",\"routeId\":\"r1\",\"departureMinute\":100,\"arrivalMinute\":200}]}},\"journal\":[],\"value\":{\"transferId\":\"cargo-req3\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1\",\"initialStatus\":\"in_transit\",\"quantity\":1,\"atMinute\":60,\"status\":\"in_transit\",\"causeRef\":\"route:r1\",\"operation\":\"dispatch\",\"routeId\":\"r1\",\"departureMinute\":100,\"arrivalMinute\":200}}", null, "{\"stacks\":[{\"id\":\"m1\",\"name\":\"Gold\",\"item\":\"coin:gold\",\"quantity\":10,\"holder\":\"bag\"},{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"warehouse:b\"},{\"id\":\"g1:t:cargo-buy1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"bag\"}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"cargo-buy1\",\"fromHolder\":\"warehouse:b\",\"toHolder\":\"bag\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-buy1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"buy\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"price\":50,\"currency\":\"coin:gold\"}]}},\"journal\":[],\"value\":{\"transferId\":\"cargo-buy1\",\"fromHolder\":\"warehouse:b\",\"toHolder\":\"bag\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-buy1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"buy\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"price\":50,\"currency\":\"coin:gold\"}}", "{\"stacks\":[{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"warehouse:b\"},{\"id\":\"g1:t:cargo-buy2\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"bag\"}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"cargo-buy2\",\"fromHolder\":\"warehouse:b\",\"toHolder\":\"bag\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-buy2\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"buy\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"price\":50,\"currency\":\"coin:gold\"}]}},\"journal\":[],\"value\":{\"transferId\":\"cargo-buy2\",\"fromHolder\":\"warehouse:b\",\"toHolder\":\"bag\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-buy2\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"buy\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"price\":50,\"currency\":\"coin:gold\"}}", null, "{\"stacks\":[{\"id\":\"m1\",\"name\":\"Gold\",\"item\":\"coin:gold\",\"quantity\":60,\"holder\":\"bag\"},{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1},{\"id\":\"g1:t:cargo-del1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"warehouse:b\"}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"cargo-del1\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-del1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"deliver\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"obligationId\":\"obD\"}]}},\"journal\":[],\"value\":{\"transferId\":\"cargo-del1\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-del1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"deliver\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"obligationId\":\"obD\"}}", "{\"stacks\":[{\"id\":\"m1\",\"name\":\"Gold\",\"item\":\"coin:gold\",\"quantity\":60,\"holder\":\"bag\"},{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"warehouse:b\"}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"cargo-del2\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"deliver\",\"routeId\":\"r1\",\"settledAtMinute\":60}]}},\"journal\":[],\"value\":{\"transferId\":\"cargo-del2\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"deliver\",\"routeId\":\"r1\",\"settledAtMinute\":60}}", "{\"stacks\":[{\"id\":\"m1\",\"name\":\"Gold\",\"item\":\"coin:gold\",\"quantity\":60,\"holder\":\"bag\"},{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1},{\"id\":\"g1:t:cargo-sell1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"warehouse:b\"},{\"id\":\"payment-sell1\",\"name\":\"coin:gold\",\"item\":\"coin:gold\",\"quantity\":50}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"transfers\":[{\"transferId\":\"told\",\"fromHolder\":\"x\",\"toHolder\":\"y\",\"itemId\":\"core/grain\",\"sourceStackId\":\"zz\",\"cargoStackId\":\"zz\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":1,\"status\":\"delivered\"},{\"transferId\":\"cargo-sell1\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-sell1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"sell\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"price\":50,\"currency\":\"coin:gold\"}],\"accounts\":[],\"haggles\":{}}},\"journal\":[],\"value\":{\"transferId\":\"cargo-sell1\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-sell1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"sell\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"price\":50,\"currency\":\"coin:gold\"}}", null, "{\"stacks\":[{\"id\":\"m1\",\"name\":\"Gold\",\"item\":\"coin:gold\",\"quantity\":60,\"holder\":\"bag\"},{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1},{\"id\":\"g1:t:cargo-sell3\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":1,\"holder\":\"warehouse:b\"},{\"id\":\"payment-sell3\",\"name\":\"coin:gold\",\"item\":\"coin:gold\",\"quantity\":50}],\"metadata\":{\"gameEconomy\":{\"version\":1,\"accounts\":[],\"haggles\":{},\"transfers\":[{\"transferId\":\"cargo-sell3\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-sell3\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"sell\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"price\":50,\"currency\":\"coin:gold\"}]}},\"journal\":[],\"value\":{\"transferId\":\"cargo-sell3\",\"toHolder\":\"warehouse:b\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1:t:cargo-sell3\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":60,\"status\":\"delivered\",\"causeRef\":\"route:r1\",\"operation\":\"sell\",\"routeId\":\"r1\",\"settledAtMinute\":60,\"price\":50,\"currency\":\"coin:gold\"}}", null, null, null, null };
    static readonly string[] WithoutExpected = { "[]", "[{\"id\":\"z\",\"name\":\"Other\"}]", "[{\"id\":\"raw\",\"name\":\"Wood\",\"quantity\":2,\"holder\":\"warehouse:dest\"},{\"id\":\"raw2\",\"name\":\"Grain\",\"quantity\":1,\"holder\":\"bag\"}]" };

    static JsonObject R(string extra = "") =>
        With("{\"id\":\"r1\",\"from\":\"A\",\"to\":\"b\",\"fromLabel\":\"Alpha\",\"toLabel\":\"Beta\",\"item\":\"core/grain\",\"departureMinute\":100,\"arrivalMinute\":200,\"price\":50,\"currency\":\"coin:gold\",\"outcome\":\"delivered\"}", extra);

    static JsonObject Grain(int qty, string? holder = null, string extra = "")
    {
        var obj = With("{\"id\":\"g1\",\"name\":\"Grain\",\"item\":\"core/grain\",\"quantity\":" + qty + "}", extra);
        if (holder is not null) obj["holder"] = holder;
        return obj;
    }

    static JsonObject Gold(int qty, string? holder = null, string extra = "")
    {
        var obj = With("{\"id\":\"m1\",\"name\":\"Gold\",\"item\":\"coin:gold\",\"quantity\":" + qty + "}", extra);
        if (holder is not null) obj["holder"] = holder;
        return obj;
    }

    static string Eco(string extra = "") => With("{\"version\":1,\"accounts\":[],\"haggles\":{}}", extra).ToJsonString();

    static JsonObject Mk(string invJson, string ecoJson = "{\"version\":1,\"accounts\":[],\"haggles\":{}}",
        string timeJson = "{\"day\":1,\"hour\":1,\"minute\":0}", string? place = "A", string? cargoJson = null,
        bool s1 = true, string metaExtra = "")
    {
        var obj = new JsonObject
        {
            ["gameExtensions"] = new JsonObject
            {
                ["A3"] = new JsonObject
                {
                    ["enabled"] = true,
                    ["config"] = new JsonObject { ["cargo"] = Arr(cargoJson ?? "[" + R().ToJsonString() + "]") },
                },
                ["SIM2"] = true,
                ["F1"] = true,
                ["S1"] = s1,
            },
            ["gameTime"] = Obj(timeJson),
            ["gameInventory"] = Arr(invJson),
            ["gameEconomy"] = Obj(ecoJson),
        };
        if (place is not null) obj["gameWorldPlaceId"] = place;
        if (metaExtra.Length > 0)
            foreach (var pair in Obj("{" + metaExtra.TrimStart(',') + "}"))
                obj[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
        return obj;
    }

    static string Inv(params JsonObject[] stacks)
    {
        var arr = new JsonArray();
        foreach (var stack in stacks) arr.Add(Clone(stack));
        return arr.ToJsonString();
    }

    static string? FormatChange(Func<JsonObject?> call)
    {
        var result = call();
        return result?.ToJsonString();
    }

    [Fact]
    public void Cargo_choices_change_guard_and_without_cargo_match_golden()
    {
        JsonObject Disp(string? holder = null, string extra = "", int qty = 2, string eco = "{\"version\":1,\"accounts\":[],\"haggles\":{}}", string time = "{\"day\":1,\"hour\":1,\"minute\":0}", JsonObject[]? more = null, string? place = "A") =>
            Mk(Inv(new[] { Grain(qty, holder, extra) }.Concat(more ?? Array.Empty<JsonObject>()).ToArray()), eco, time, place);
        var conflict = R(",\"id\":\"r2\",\"price\":60").ToJsonString();
        JsonObject AtB(string inv, string eco = "{\"version\":1,\"accounts\":[],\"haggles\":{}}", string time = "{\"day\":1,\"hour\":1,\"minute\":0}", string? cargoJson = null) => Mk(inv, eco, time, "b", cargoJson);
        var oldRec = "{\"transferId\":\"told\",\"fromHolder\":\"x\",\"toHolder\":\"y\",\"itemId\":\"core/grain\",\"sourceStackId\":\"zz\",\"cargoStackId\":\"zz\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":1,\"status\":\"delivered\"}";
        var dupBuyRec = "{\"transferId\":\"cargo-repeat\",\"fromHolder\":\"warehouse:b\",\"toHolder\":\"bag\",\"itemId\":\"core/grain\",\"sourceStackId\":\"g1\",\"cargoStackId\":\"g1\",\"initialStatus\":\"delivered\",\"quantity\":1,\"atMinute\":100,\"status\":\"delivered\",\"causeRef\":\"route:r1\"}";
        var choices = new[]
        {
            TravelCargoCore.CargoChoices(Disp(), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(Disp("bag"), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(Disp("pc"), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(Disp(null, ",\"bound\":true", 1), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(Disp(null, ",\"equipped\":true", 1), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(Disp(eco: Eco(",\"cargoDeclines\":[\"r1\"]")), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(Disp(time: "{\"day\":1,\"hour\":1,\"minute\":40}"), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(Disp(eco: Eco(",\"transfers\":[{\"transferId\":\"t0\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"status\":\"reserved\"}]")), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(2, "warehouse:b"), Grain(1, "bag", ",\"id\":\"bagg\""), Gold(60, "bag"))), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(2, "warehouse:b"), Grain(1, "bag", ",\"id\":\"bagg\""), Gold(49, "bag"))), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(1, "bag"), Gold(60, "bag"))), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(2, "warehouse:b"), Grain(1, "bag", ",\"id\":\"bagg\""), Gold(60, "bag")), cargoJson: "[" + R().ToJsonString() + "," + conflict + "]"), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(1, "bag"), Gold(60, "bag")), Eco(",\"transfers\":[{\"transferId\":\"t1\",\"routeId\":\"r1\",\"operation\":\"deliver\",\"status\":\"reserved\"}]")), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(2, "warehouse:b"), Gold(60, "bag")), Eco(",\"transfers\":[{\"transferId\":\"t1\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"status\":\"in_transit\",\"settledAtMinute\":70,\"heldAtMinute\":5}]"), "{\"day\":1,\"hour\":1,\"minute\":100}"), R(",\"noticeMinutes\":20")).ToJsonString(),
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(2, "warehouse:b")), Eco(",\"transfers\":[{\"transferId\":\"t1\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"status\":\"in_transit\",\"settledAtMinute\":70}]"), "{\"day\":1,\"hour\":1,\"minute\":109}"), R(",\"noticeMinutes\":20")).ToJsonString(),
            TravelCargoCore.CargoChoices(Mk(Inv(Grain(2, "warehouse:b")), Eco(",\"transfers\":[{\"transferId\":\"t1\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"status\":\"in_transit\",\"settledAtMinute\":70}]"), "{\"day\":1,\"hour\":1,\"minute\":109}", "b", null, false), R(",\"noticeMinutes\":20")).ToJsonString(),
        };
        choices = choices.Concat(new[]
        {
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(2, "warehouse:b"), Gold(49, "bag")), time: "{\"day\":1,\"hour\":0,\"minute\":0}"), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(2, "warehouse:b"), Gold(60, "bag")), Eco(",\"transfers\":[{\"transferId\":\"t1\",\"routeId\":\"r1\",\"operation\":\"dispatch\",\"status\":\"in_transit\",\"settledAtMinute\":100}]"), "{\"day\":1,\"hour\":0,\"minute\":59}"), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(Mk(Inv(Grain(2, "warehouse:b"), Gold(60, "bag")), timeJson: "{\"day\":1,\"hour\":0,\"minute\":0}", place: "X"), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(AtB(Inv(Grain(2, "warehouse:b"), Grain(1, "bag", ",\"id\":\"bagg\""), Gold(60, "bag")), Eco(",\"transfers\":[{\"transferId\":\"t1\",\"routeId\":\"r1\",\"operation\":\"sale\",\"status\":\"delivered\"}]"), "{\"day\":1,\"hour\":1,\"minute\":40}"), R()).ToJsonString(),
            TravelCargoCore.CargoChoices(Mk(Inv(Grain(2)), place: "A"), R()).ToJsonString(),
        }).ToArray();
        for (var i = 0; i < ChoicesExpected.Length; i++)
            Assert.True(ChoicesExpected[i] == choices[i], $"choices idx {i}: expected {ChoicesExpected[i]} actual {choices[i]}");

        var oldRecJson = "[" + oldRec + "]";
        var changes = new[]
        {
            FormatChange(() => TravelCargoCore.CargoChange(Disp(), R(), "bogus", "req1")),
            FormatChange(() => TravelCargoCore.CargoChange(Disp(), R(), "decline", "req1")),
            FormatChange(() => TravelCargoCore.CargoChange(Disp(eco: Eco(",\"cargoDeclines\":[\"old\"],\"transfers\":" + oldRecJson)), R(), "decline", "req1")),
            FormatChange(() => TravelCargoCore.CargoChange(Disp(eco: Eco(",\"transfers\":" + oldRecJson)), R(), "dispatch", "req1")),
            FormatChange(() => TravelCargoCore.CargoChange(Disp("bag", ",\"id\":\"s1\""), R(), "dispatch", "req2", "ob1")),
            FormatChange(() => TravelCargoCore.CargoChange(Disp(qty: 1, eco: "{\"version\":1,\"accounts\":[],\"haggles\":{}}"), R(), "dispatch", "req3", "")),
            FormatChange(() => TravelCargoCore.CargoChange(Mk("[]", place: "A"), R(), "dispatch", "req4")),
            FormatChange(() => TravelCargoCore.CargoChange(AtB(Inv(Grain(2, "warehouse:b"), Gold(60, "bag"))), R(), "buy", "buy1")),
            FormatChange(() => TravelCargoCore.CargoChange(AtB(Inv(Grain(2, "warehouse:b"), Gold(20), Gold(30, "bag", ",\"id\":\"m2\""))), R(), "buy", "buy2", "obIg")),
            FormatChange(() => TravelCargoCore.CargoChange(AtB(Inv(Grain(2, "warehouse:b"), Gold(49, "bag"))), R(), "buy", "buy3")),
            FormatChange(() => TravelCargoCore.CargoChange(AtB(Inv(Grain(2), Gold(60, "bag"))), R(), "deliver", "del1", "obD")),
            FormatChange(() => TravelCargoCore.CargoChange(AtB(Inv(Grain(1), Gold(60, "bag"))), R(), "deliver", "del2")),
            FormatChange(() => TravelCargoCore.CargoChange(AtB(Inv(Grain(2), Gold(60, "bag")), Eco(",\"transfers\":" + oldRecJson)), R(), "sell", "sell1", "obS")),
            FormatChange(() => TravelCargoCore.CargoChange(AtB(Inv(Grain(2), Gold(60, "bag"), With("{\"id\":\"payment-sell2\",\"name\":\"coin:gold\",\"item\":\"coin:gold\",\"quantity\":1}"))), R(), "sell", "sell2")),
            FormatChange(() => TravelCargoCore.CargoChange(AtB(Inv(Grain(2), Gold(60, "bag"))), R(), "sell", "sell3")),
            FormatChange(() => TravelCargoCore.CargoChange(AtB(Inv(Grain(1, "warehouse:b"), Gold(60, "bag")), Eco(",\"transfers\":[" + dupBuyRec + "]")), R(), "buy", "repeat")),
            FormatChange(() => TravelCargoCore.CargoChange(Disp(), R(",\"to\":\"" + new string('x', 80) + "\""), "dispatch", "reqlong")),
            FormatChange(() => TravelCargoCore.CargoChange(Mk(Inv(Grain(2, "pc")), place: "A", cargoJson: null), R(), "dispatch", "reqpc")),
            FormatChange(() => TravelCargoCore.CargoChange(Disp(null, ",\"bound\":true", 1), R(), "dispatch", "reqbound")),
        };
        for (var i = 0; i < ChangeExpected.Length; i++)
        {
            if (ChangeExpected[i] != changes[i])
                Assert.True(false, $"change idx {i}: expected {ChangeExpected[i]} actual {changes[i]}");
        }

        var gm = Mk("[]", place: "w1/r1/p1", cargoJson: "[{\"id\":\"r1\",\"to\":\"w1/r1/p1\",\"item\":\"grain\"},{\"id\":\"r2\",\"to\":\"dest\",\"item\":\"wood\"},{\"id\":\"r3\",\"to\":5,\"item\":\"iron\"},{\"id\":\"r4\",\"to\":\"dest\",\"item\":7},null,{\"id\":\"r5\",\"to\":\"" + new string('l', 4) + "\",\"item\":\"salt\"}]");
        gm["gameExtensions"]!["A3"]!["config"]!["cargo"] = Arr("[{\"id\":\"r1\",\"to\":\"w1/r1/p1\",\"item\":\"grain\"},{\"id\":\"r2\",\"to\":\"dest\",\"item\":\"wood\"},{\"id\":\"r3\",\"to\":5,\"item\":\"iron\"},{\"id\":\"r4\",\"to\":\"dest\",\"item\":7},null,{\"id\":\"r5\",\"to\":\"" + new string('l', 80) + "\",\"item\":\"salt\"}]");
        gm["gameExtensions"]!["OPEN_WORLD"] = Obj("{\"enabled\":true}");
        gm["gameWorldRegions"] = Obj("{\"worldId\":\"w1\",\"current\":{\"worldId\":\"w1\",\"regionId\":\"r1\",\"placeId\":\"p1\"},\"regions\":[{\"regionId\":\"r1\",\"places\":[{\"placeId\":\"p1\",\"name\":\"P1\"}]}]}");
        var guardStacks = new JsonObject?[]
        {
            Obj("{\"id\":\"a\",\"name\":\"Grain\",\"item\":\"grain\",\"holder\":\"warehouse:w1/r1/p1\"}"),
            Obj("{\"id\":\"b\",\"name\":\"Wood\",\"holder\":\"warehouse:dest\"}"),
            Obj("{\"id\":\"c\",\"name\":\"Grain\",\"item\":\"grain\",\"holder\":\"warehouse:dest\"}"),
            Obj("{\"id\":\"d\",\"name\":\"Gold\",\"item\":\"gold\",\"holder\":\"buyer\"}"),
            Obj("{\"id\":\"e\",\"name\":\"Thing\",\"holder\":\"transfer:cargo-x\"}"),
            Obj("{\"id\":\"f\",\"name\":\"Thing\",\"holder\":\"transfer:other\"}"),
            Obj("{\"id\":\"g\",\"name\":\"Grain\",\"item\":\"grain\",\"holder\":\"bag\"}"),
            Obj("{\"id\":\"h\",\"name\":\"Grain\",\"item\":\"grain\"}"),
            Obj("{\"id\":\"i\",\"name\":\"Grain\",\"holder\":5}"),
        };
        var guard = TravelCargoCore.CargoGuard(gm);
        Assert.Equal(new[] { true, false, false, true, true, false, false, false, false }, guardStacks.Select(s => guard(s!)).ToArray());
        var guardNoAtlas = TravelCargoCore.CargoGuard(With(gm.ToJsonString(), ",\"gameWorldRegions\":{\"worldId\":\"w1\",\"current\":{\"worldId\":\"w1\",\"regionId\":\"r1\",\"placeId\":\"p1\"}}"));
        Assert.Equal(new[] { false, false, false }, guardStacks.Take(3).Select(s => guardNoAtlas(s!)).ToArray());
        var guardDisabled = TravelCargoCore.CargoGuard(With(gm.ToJsonString(), ",\"gameExtensions\":{\"A3\":{\"enabled\":true,\"config\":{\"cargo\":[]}},\"OPEN_WORLD\":true}"));
        Assert.Equal(new[] { false, false }, guardStacks.Take(2).Select(s => guardDisabled(s!)).ToArray());
        var guardMissing = TravelCargoCore.CargoGuard(With(gm.ToJsonString(), ",\"gameExtensions\":{\"A3\":{\"enabled\":true,\"config\":{\"cargo\":\"x\"}}}"));
        Assert.Equal(new[] { false, false }, guardStacks.Take(2).Select(s => guardMissing(s!)).ToArray());

        var without = new[]
        {
            TravelCargoCore.InventoryWithoutCargo(gm).ToJsonString(),
            TravelCargoCore.InventoryWithoutCargo(gm, Arr("[{\"id\":\"x\",\"name\":\"Grain\",\"item\":\"grain\",\"holder\":\"warehouse:w1/r1/p1\"},{\"id\":\"y\",\"name\":\"Gold\",\"holder\":\"buyer\"},{\"id\":\"z\",\"name\":\"Other\"}]")).ToJsonString(),
            TravelCargoCore.InventoryWithoutCargo(With(gm.ToJsonString(), ",\"gameInventory\":[{\"id\":\"raw\",\"name\":\"Wood\",\"quantity\":\"2\",\"holder\":\"warehouse:dest\"},{\"id\":\"raw2\",\"name\":\"Grain\",\"holder\":\"bag\"}]")).ToJsonString(),
        };
        for (var i = 0; i < WithoutExpected.Length; i++) Assert.Equal(WithoutExpected[i], without[i]);
    }
}
