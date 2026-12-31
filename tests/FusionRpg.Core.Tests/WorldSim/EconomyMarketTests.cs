using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.4-3a parity with snapshot <c>shared/features/ext/economy.ts</c> lines 1–463
/// (market conditions/multiplier/key, warehouse holders/stacks/view, deterministic
/// haggle). Golden vectors from snapshot TS under Node 25. warehouseMove and contract
/// sections are later slices; prose tag/tool parsers stay shell (D11).
/// </summary>
public class EconomyMarketTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonArray Arr(string json) => JsonNode.Parse(json)!.AsArray();
    static JsonObject? P(string? json) => json is null ? null : Obj(json);

    static readonly string[] MarketExpected = { "[]", "[]", "[]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1120}]", "[]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"prosperity\",\"multiplierMilli\":1050}]", "[]", "[]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"season\",\"multiplierMilli\":1120}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"season\",\"multiplierMilli\":980}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"season\",\"multiplierMilli\":1060}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"season\",\"multiplierMilli\":1020}]", "[]", "[]", "[]", "[]", "[]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1200}]", "[]", "[]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"ale\",\"reason\":\"trade_route\",\"multiplierMilli\":920}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1020}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1050}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1300}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1250}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"trade_route\",\"multiplierMilli\":990}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"trade_route\",\"multiplierMilli\":950}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"trade_route\",\"multiplierMilli\":800}]", "[]", "[]", "[]", "[{\"placeId\":\"p1\",\"day\":12,\"goodsTag\":\"*\",\"reason\":\"war\",\"multiplierMilli\":1270,\"sourceRef\":{\"newsKind\":\"conflict\",\"day\":100}},{\"placeId\":\"p1\",\"day\":12,\"goodsTag\":\"*\",\"reason\":\"crime\",\"multiplierMilli\":1100,\"sourceRef\":{\"newsKind\":\"crime\",\"day\":70}},{\"placeId\":\"p1\",\"day\":12,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1260,\"sourceRef\":{\"newsKind\":\"catastrophe\",\"day\":99}},{\"placeId\":\"p1\",\"day\":12,\"goodsTag\":\"*\",\"reason\":\"prosperity\",\"multiplierMilli\":1030,\"sourceRef\":{\"newsKind\":\"fortunes\"}}]", "[]", "[{\"placeId\":\"p1\",\"day\":1,\"goodsTag\":\"*\",\"reason\":\"war\",\"multiplierMilli\":1220,\"sourceRef\":{\"newsKind\":\"conflict\",\"day\":1}},{\"placeId\":\"p1\",\"day\":1,\"goodsTag\":\"*\",\"reason\":\"prosperity\",\"multiplierMilli\":1030,\"sourceRef\":{\"newsKind\":\"fortunes\",\"day\":50}}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"war\",\"multiplierMilli\":1270,\"sourceRef\":{\"deed\":\"conflict\"}},{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1320,\"sourceRef\":{\"deed\":\"fall\"}},{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"crime\",\"multiplierMilli\":1120,\"sourceRef\":{\"deed\":\"DAMAGE\"}},{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"prosperity\",\"multiplierMilli\":1080,\"sourceRef\":{\"deed\":\"fortunes\"}},{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"trade_route\",\"multiplierMilli\":960,\"sourceRef\":{\"deed\":\"ally\"}}]", "[{\"day\":0,\"goodsTag\":\"*\",\"reason\":\"war\",\"multiplierMilli\":1220,\"sourceRef\":{\"deed\":\"conflict\"}}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"war\",\"multiplierMilli\":1260,\"sourceRef\":{\"deed\":\"betray\"}},{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1320,\"sourceRef\":{\"deed\":\"destroy\"}}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1260,\"sourceRef\":{\"deed\":\"catastrophe\"}}]", "[{\"placeId\":\"p1\",\"day\":0,\"goodsTag\":\"*\",\"reason\":\"shortage\",\"multiplierMilli\":1260,\"sourceRef\":{\"deed\":\"catastrophe\"}}]", "[]" };
    static readonly string[] HaggleExpected = { "{\"accepted\":false,\"roll\":20,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":2,\"roundsLeft\":2,\"bestLevelId\":\"fair\",\"locked\":false,\"results\":{\"d1|m1|r1|1\":{\"requestId\":\"r1\",\"round\":1,\"roll\":20,\"accepted\":false,\"levelId\":\"fair\",\"patience\":2,\"roundsLeft\":2,\"locked\":false}}}}", "{\"accepted\":true,\"roll\":20,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":2,\"bestLevelId\":\"fair\",\"locked\":false,\"results\":{\"d1|m1|r1|1\":{\"requestId\":\"r1\",\"round\":1,\"roll\":20,\"accepted\":true,\"levelId\":\"fair\",\"patience\":3,\"roundsLeft\":2,\"locked\":false}}}}", "{\"accepted\":false,\"roll\":20,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":2,\"roundsLeft\":2,\"bestLevelId\":\"fair\",\"locked\":false,\"results\":{\"d1|m1|r1|1\":{\"requestId\":\"r1\",\"round\":1,\"roll\":20,\"accepted\":false,\"levelId\":\"fair\",\"patience\":2,\"roundsLeft\":2,\"locked\":false}}}}", "{\"accepted\":true,\"roll\":20,\"levelId\":\"great\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":2,\"bestLevelId\":\"great\",\"locked\":false,\"results\":{\"d1|m1|r1|1\":{\"requestId\":\"r1\",\"round\":1,\"roll\":20,\"accepted\":true,\"levelId\":\"great\",\"patience\":3,\"roundsLeft\":2,\"locked\":false}}}}", "{\"accepted\":false,\"roll\":38,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":2,\"roundsLeft\":2,\"bestLevelId\":\"fair\",\"locked\":false,\"results\":{\"d1|m1|r2|1\":{\"requestId\":\"r2\",\"round\":1,\"roll\":38,\"accepted\":false,\"levelId\":\"fair\",\"patience\":2,\"roundsLeft\":2,\"locked\":false}}}}", "{\"accepted\":false,\"roll\":58,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":0,\"roundsLeft\":4,\"bestLevelId\":\"fair\",\"locked\":true,\"results\":{\"d1|m1|fail1|1\":{\"requestId\":\"fail1\",\"round\":1,\"roll\":58,\"accepted\":false,\"levelId\":\"fair\",\"patience\":0,\"roundsLeft\":4,\"locked\":true}}}}", "{\"accepted\":false,\"roll\":50,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":4,\"roundsLeft\":0,\"bestLevelId\":\"fair\",\"locked\":true,\"results\":{\"d1|m1|last|1\":{\"requestId\":\"last\",\"round\":1,\"roll\":50,\"accepted\":false,\"levelId\":\"fair\",\"patience\":4,\"roundsLeft\":0,\"locked\":true}}}}", "{\"accepted\":false,\"roll\":-1,\"reason\":\"locked\",\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":0,\"roundsLeft\":3,\"bestLevelId\":\"fair\",\"locked\":true,\"results\":{}}}", "{\"accepted\":false,\"roll\":-1,\"reason\":\"locked\",\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":3,\"bestLevelId\":\"fair\",\"locked\":true,\"results\":{}}}", "{\"accepted\":true,\"roll\":55,\"levelId\":\"great\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":3,\"bestLevelId\":\"good\",\"locked\":false,\"results\":{\"d1|m1|cached|2\":{\"requestId\":\"cached\",\"round\":2,\"roll\":55,\"accepted\":true,\"levelId\":\"great\",\"patience\":2,\"roundsLeft\":2,\"locked\":false}}}}", "{\"accepted\":true,\"roll\":8,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":2,\"roundsLeft\":1,\"bestLevelId\":\"fair\",\"locked\":false,\"results\":{\"old1\":{\"requestId\":\"old1\",\"round\":1,\"roll\":1,\"accepted\":false,\"levelId\":\"fair\",\"patience\":2,\"roundsLeft\":2,\"locked\":false},\"old2\":{\"requestId\":\"old2\",\"round\":1,\"roll\":2,\"accepted\":false,\"levelId\":\"fair\",\"patience\":2,\"roundsLeft\":2,\"locked\":false},\"d1|m1|r3|1\":{\"requestId\":\"r3\",\"round\":1,\"roll\":8,\"accepted\":true,\"levelId\":\"fair\",\"patience\":2,\"roundsLeft\":1,\"locked\":false}}}}", "{\"accepted\":true,\"roll\":87,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m2\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":2,\"bestLevelId\":\"fair\",\"locked\":false,\"results\":{\"d1|m2|r1|1\":{\"requestId\":\"r1\",\"round\":1,\"roll\":87,\"accepted\":true,\"levelId\":\"fair\",\"patience\":3,\"roundsLeft\":2,\"locked\":false}}}}", "{\"accepted\":true,\"roll\":82,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":2,\"bestLevelId\":\"fair\",\"locked\":false,\"results\":{\"d1|m1|r9|3\":{\"requestId\":\"r9\",\"round\":3,\"roll\":82,\"accepted\":true,\"levelId\":\"fair\",\"patience\":3,\"roundsLeft\":2,\"locked\":false}}}}", "{\"accepted\":true,\"roll\":45,\"levelId\":\"fair\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":2,\"bestLevelId\":\"fair\",\"locked\":false,\"results\":{\"d1|m1|r0|1\":{\"requestId\":\"r0\",\"round\":1,\"roll\":45,\"accepted\":true,\"levelId\":\"fair\",\"patience\":3,\"roundsLeft\":2,\"locked\":false}}}}", "{\"accepted\":false,\"roll\":-1,\"reason\":\"no_rounds\",\"levelId\":\"good\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":0,\"bestLevelId\":\"good\",\"locked\":true,\"results\":{}}}", "{\"accepted\":false,\"roll\":-1,\"reason\":\"no_rounds\",\"levelId\":\"good\",\"state\":{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":0,\"bestLevelId\":\"good\",\"locked\":true,\"results\":{}}}" };

    static JsonArray Mc(JsonObject? present, string? placeId, double day, string? season = null, JsonObject? options = null) =>
        EconomyMarketCore.MarketConditions(present, placeId, day, season, options);

    static string RunCondition(int i)
    {
        var nan = new JsonObject();
        JsonArray? Ledger(string json) => Arr(json);
        switch (i)
        {
            case 0: return Mc(null, "p1", 3).ToJsonString();
            case 1: return Mc(null, null, -2.4).ToJsonString();
            case 2: return Mc(new JsonObject(), "", 3.6).ToJsonString();
            case 3: return Mc(Obj("{\"fortune\":{\"p1\":10,\"p2\":90}}"), "p1", 0).ToJsonString();
            case 4: return Mc(Obj("{\"fortune\":{\"p1\":34}}"), "p1", 0).ToJsonString();
            case 5: return Mc(Obj("{\"fortune\":{\"p1\":67}}"), "p1", 0).ToJsonString();
            case 6:
                var f = new JsonObject { ["fortune"] = new JsonObject { ["p1"] = JsonValue.Create(double.NaN) } };
                return Mc(f, "p1", 0).ToJsonString();
            case 7: return Mc(Obj("{\"fortune\":{\"p1\":10}}"), "p2", 0).ToJsonString();
            case 8: return Mc(new JsonObject(), "p1", 0, "winter").ToJsonString();
            case 9: return Mc(new JsonObject(), "p1", 0, "spring").ToJsonString();
            case 10: return Mc(new JsonObject(), "p1", 0, "autumn").ToJsonString();
            case 11: return Mc(new JsonObject(), "p1", 0, "summer").ToJsonString();
            case 12: return Mc(new JsonObject(), "p1", 0, "toString").ToJsonString();
            case 13: return Mc(new JsonObject(), "p1", 0, null).ToJsonString();
            case 14: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"goodsTag\":\" ale \"}")).ToJsonString();
            case 15: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"goodsTag\":\"   \"}")).ToJsonString();
            case 16: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"shortages\":[\"ale\"]}")).ToJsonString();
            case 17: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"shortages\":[\"*\"]}")).ToJsonString();
            case 18: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"shortages\":[\"wine\"],\"goodsTag\":\"ale\"}")).ToJsonString();
            case 19: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"surpluses\":[\"ale\"]}")).ToJsonString();
            case 20: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"surpluses\":[\"*\"],\"goodsTag\":\"ale\"}")).ToJsonString();
            case 21: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"w3YieldMilli\":999}")).ToJsonString();
            case 22: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"w3YieldMilli\":900}")).ToJsonString();
            case 23: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"w3YieldMilli\":0}")).ToJsonString();
            case 24: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"w3YieldMilli\":500}")).ToJsonString();
            case 25: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"w3YieldMilli\":1001}")).ToJsonString();
            case 26: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"w3YieldMilli\":1100}")).ToJsonString();
            case 27: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"w3YieldMilli\":2000}")).ToJsonString();
            case 28: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"w3YieldMilli\":1000}")).ToJsonString();
            case 29:
                var o29 = new JsonObject { ["w3YieldMilli"] = JsonValue.Create(double.NaN) };
                return Mc(new JsonObject(), "p1", 0, null, o29).ToJsonString();
            case 30:
                var o30 = new JsonObject { ["w3YieldMilli"] = JsonValue.Create(double.PositiveInfinity) };
                return Mc(new JsonObject(), "p1", 0, null, o30).ToJsonString();
            case 31:
                return Mc(Obj("{\"day\":100,\"news\":[{\"day\":100,\"kind\":\"conflict\",\"placeId\":\"p1\",\"severe\":true},{\"day\":70,\"kind\":\"crime\",\"placeId\":\"p1\"},{\"day\":69,\"kind\":\"crime\",\"placeId\":\"p1\"},{\"day\":101,\"kind\":\"fortunes\",\"placeId\":\"p1\"},{\"day\":99,\"kind\":\"catastrophe\",\"placeId\":\"p2\"},{\"day\":99,\"kind\":\"catastrophe\"},{\"day\":99,\"kind\":\"conflict\",\"placeId\":\"p1\",\"brewing\":true},{\"day\":95,\"kind\":\"unknown\",\"placeId\":\"p1\"},{\"day\":95,\"kind\":\"conflict\",\"placeId\":\"p1\"},{\"day\":\"x\",\"kind\":\"fortunes\",\"placeId\":\"p1\"}]}"), "p1", 12).ToJsonString();
            case 32: return Mc(Obj("{\"day\":100,\"news\":[{\"day\":10,\"kind\":\"conflict\"},{\"kind\":\"conflict\",\"placeId\":\"p2\"}]}"), "p1", 1).ToJsonString();
            case 33: return Mc(Obj("{\"news\":[{\"day\":1,\"kind\":\"conflict\",\"placeId\":\"p1\"},{\"day\":50,\"kind\":\"fortunes\",\"placeId\":\"p1\"}]}"), "p1", 1).ToJsonString();
            case 34:
                return Mc(new JsonObject(), "p1", 0, null, new JsonObject { ["ledgerEvents"] = Arr("[{\"placeId\":\"p1\",\"kind\":\"conflict\"},{\"placeId\":\"p1\",\"kind\":\"conflict\",\"severe\":true},{\"placeId\":\"p2\",\"kind\":\"crime\"},{\"kind\":\"catastrophe\"},{\"placeId\":\"p1\",\"deed\":\"DAMAGE\"},{\"placeId\":\"p1\",\"deed\":\"fall\"},{\"placeId\":\"p1\",\"deed\":\"help\"},{\"placeId\":\"p1\",\"deed\":\"ally\"},{\"placeId\":\"p1\",\"kind\":\"fortunes\",\"severe\":true},{\"placeId\":\"p1\",\"event\":\"conflict\"},{\"placeId\":\"p1\",\"kind\":\"\",\"event\":\"crime\"},{\"placeId\":\"p1\",\"deed\":\"unknown\"},{\"placeId\":\"p1\"},{\"placeId\":\"\",\"kind\":\"conflict\"}]") }).ToJsonString();
            case 35: return Mc(new JsonObject(), null, 0, null, new JsonObject { ["ledgerEvents"] = Arr("[{\"placeId\":\"p1\",\"kind\":\"conflict\"},{\"kind\":\"crime\"},{\"deed\":\"take\"}]") }).ToJsonString();
            case 36: return Mc(new JsonObject(), "p1", 0, null, new JsonObject { ["ledgerEvents"] = Arr("[{\"placeId\":\"p1\",\"deed\":\"betray\"},{\"placeId\":\"p1\",\"deed\":\"set_against\"},{\"placeId\":\"p1\",\"deed\":\"destroy\"},{\"placeId\":\"p1\",\"deed\":\"hinder\"}]") }).ToJsonString();
            case 37: return Mc(Obj("{\"fortune\":{\"p1\":10}}"), "p1", 0, null, new JsonObject { ["shortages"] = Arr("[\"*\"]"), ["ledgerEvents"] = Arr("[{\"placeId\":\"p1\",\"kind\":\"catastrophe\"}]") }).ToJsonString();
            case 38: return Mc(new JsonObject(), "p1", 0, null, new JsonObject { ["shortages"] = Arr("[\"ale\"]"), ["ledgerEvents"] = Arr("[{\"placeId\":\"p1\",\"kind\":\"catastrophe\"}]") }).ToJsonString();
            case 39: return Mc(new JsonObject(), "p1", 0, null, Obj("{\"supluses\":[\"ale\"]}")).ToJsonString();
            default: throw new ArgumentOutOfRangeException(nameof(i));
        }
    }

    [Fact]
    public void Market_constants_clamp_multiplier_key_and_conditions_match_golden()
    {
        Assert.Equal((600.0, 1400.0, 200.0, "warehouse:", 30.0),
            (EconomyMarketCore.MarketMultiplierMin, EconomyMarketCore.MarketMultiplierMax, EconomyMarketCore.ContractsPromptMax,
             EconomyMarketCore.WarehouseHolderPrefix, EconomyMarketCore.MarketShockWindowDays));
        Assert.Equal(new[] { 1000.0, 1000, 1000, 600, 600, 600, 600, 1000, 1235, 1234, 1400, 1400, 1400, 600 },
            new[] { double.PositiveInfinity, double.NegativeInfinity, double.NaN, 0, 599, 599.4, 600, 999.5, 1234.5, 1234.4, 1400, 1400.6, 5000, -50 }
                .Select(EconomyMarketCore.ClampMarketMultiplier).ToArray());
        Assert.Equal(new[] { 1000.0, 1000, 1400, 1000, 600, 1400, 600, 600, 600 }, new[]
        {
            EconomyMarketCore.MarketMultiplierMilli(null),
            EconomyMarketCore.MarketMultiplierMilli(new JsonArray()),
            EconomyMarketCore.MarketMultiplierMilli(Arr("[{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":1500,\"reason\":\"war\"}]")),
            EconomyMarketCore.MarketMultiplierMilli(Arr("[{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":100,\"reason\":\"war\"},{\"day\":1,\"goodsTag\":\"*\",\"multiplierMilli\":5000,\"reason\":\"season\"}]")),
            EconomyMarketCore.MarketMultiplierMilli(Arr("[{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":100,\"reason\":\"war\"},{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":200,\"reason\":\"war\"}]")),
            EconomyMarketCore.MarketMultiplierMilli(Arr("[{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":1500,\"reason\":\"war\"},{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":1400,\"reason\":\"war\"},{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":1300,\"reason\":\"war\"}]")),
            EconomyMarketCore.MarketMultiplierMilli(Arr("[{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":\"x\",\"reason\":\"war\"},{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":600,\"reason\":\"war\"}]")),
            EconomyMarketCore.MarketMultiplierMilli(Arr("[{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":0,\"reason\":\"war\"}]")),
            EconomyMarketCore.MarketMultiplierMilli(Arr("[{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":612,\"reason\":\"war\"},{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":613,\"reason\":\"war\"}]")),
        }.ToArray());
        Assert.Equal(new[]
        {
            "|ale|war|1000", "p1|*|war|1235", "|ale|war|999",
        }, new[]
        {
            EconomyMarketCore.MarketConditionKey(Obj("{\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":1000,\"reason\":\"war\"}")),
            EconomyMarketCore.MarketConditionKey(Obj("{\"placeId\":\"p1\",\"day\":3,\"goodsTag\":\"\",\"multiplierMilli\":1234.5,\"reason\":\"war\"}")),
            EconomyMarketCore.MarketConditionKey(Obj("{\"placeId\":\"\",\"day\":3,\"goodsTag\":\"ale\",\"multiplierMilli\":999.4,\"reason\":\"war\"}")),
        }.ToArray());

        for (var i = 0; i < MarketExpected.Length; i++)
            Assert.Equal(MarketExpected[i], RunCondition(i));
    }

    [Fact]
    public void Warehouse_holders_stacks_view_and_haggle_match_golden()
    {
        Assert.Equal(new string?[] { "warehouse:p1", null, null, "warehouse:" + new string('x', 70), null },
            new[] { " p1 ", "", "   ", new string('x', 80), null }.Select(EconomyMarketCore.WarehouseHolderFor).ToArray());
        Assert.Equal(new[] { true, true, true, false, false, false, false, false },
            new[] { "warehouse:x", " WAREHOUSE:p1 ", "warehouse:p-1", "warehouse", "transfer:x", null, "", "  " }
                .Select(EconomyMarketCore.IsWarehouseHolder).ToArray());
        var ws = Arr("[{\"id\":\"w1\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":3,\"holder\":\"warehouse:p1\"},{\"id\":\"w2\",\"name\":\"Silver\",\"quantity\":5,\"holder\":\" WAREHOUSE: p1 \"},{\"id\":\"w3\",\"name\":\"Gold\",\"item\":\"\",\"quantity\":1,\"holder\":\"Warehouse: P1\"},{\"id\":\"w4\",\"name\":\"Other\",\"quantity\":2,\"holder\":\"warehouse:p2\"},{\"id\":\"w5\",\"name\":\"Other\",\"quantity\":2,\"holder\":\"bag\"},{\"id\":\"w6\",\"name\":\"Other\",\"quantity\":2,\"holder\":5},{\"id\":\"w7\",\"name\":\"Other\",\"quantity\":2}]");
        Assert.Equal("{\"id\":\"w1\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":3,\"holder\":\"warehouse:p1\"}", EconomyMarketCore.WarehouseStacks(ws, "p1")[0]!.ToJsonString());
        Assert.Equal(3, EconomyMarketCore.WarehouseStacks(ws, "p1").Count);
        Assert.Equal("{\"id\":\"w4\",\"name\":\"Other\",\"quantity\":2,\"holder\":\"warehouse:p2\"}", EconomyMarketCore.WarehouseStacks(ws, "p2")[0]!.ToJsonString());
        Assert.Empty(EconomyMarketCore.WarehouseStacks(ws, ""));
        Assert.Equal(3, EconomyMarketCore.WarehouseStacks(ws, " p1 ").Count);
        Assert.Equal("[{\"stackId\":\"w1\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":3},{\"stackId\":\"w2\",\"name\":\"Silver\",\"quantity\":5},{\"stackId\":\"w3\",\"name\":\"Gold\",\"quantity\":1}]",
            EconomyMarketCore.WarehouseView(ws, "p1").ToJsonString());
        Assert.Equal("[{\"stackId\":\"w4\",\"name\":\"Other\",\"quantity\":2}]", EconomyMarketCore.WarehouseView(ws, "p2").ToJsonString());

        Assert.Equal("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":3,\"bestLevelId\":\"fair\",\"locked\":false}",
            EconomyMarketCore.InitialHaggleState(Obj("{\"merchantId\":\"m1\",\"dayKey\":\"d1\"}")).ToJsonString());
        Assert.Equal("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":0,\"roundsLeft\":3,\"bestLevelId\":\"fair\",\"locked\":true}",
            EconomyMarketCore.InitialHaggleState(Obj("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":0}")).ToJsonString());
        Assert.Equal("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":5,\"bestLevelId\":\"good\",\"locked\":true,\"results\":{\"k\":{\"requestId\":\"k\",\"round\":1,\"roll\":5,\"accepted\":true,\"levelId\":\"good\",\"patience\":2,\"roundsLeft\":4,\"locked\":false}}}",
            EconomyMarketCore.InitialHaggleState(Obj("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":2.7,\"roundsLeft\":4.9,\"bestLevelId\":\"good\",\"locked\":true,\"results\":{\"k\":{\"requestId\":\"k\",\"round\":1,\"roll\":5,\"accepted\":true,\"levelId\":\"good\",\"patience\":2,\"roundsLeft\":4,\"locked\":false}}}")).ToJsonString());
        Assert.Equal("{\"merchantId\":\"m2\",\"dayKey\":\"d2\",\"patience\":0,\"roundsLeft\":3,\"bestLevelId\":\"fair\",\"locked\":true}",
            EconomyMarketCore.InitialHaggleState(Obj("{\"merchantId\":\"m2\",\"dayKey\":\"d2\",\"patience\":-3,\"roundsLeft\":null,\"bestLevelId\":null,\"locked\":\"yes\"}")).ToJsonString());
        Assert.Equal("{\"merchantId\":\"m3\",\"dayKey\":\"d3\",\"patience\":3,\"roundsLeft\":0,\"bestLevelId\":\"fair\",\"locked\":true,\"results\":{}}",
            EconomyMarketCore.InitialHaggleState(Obj("{\"merchantId\":\"m3\",\"dayKey\":\"d3\",\"patience\":\"2\",\"roundsLeft\":0,\"results\":{}}")).ToJsonString());

        Assert.Equal(new[] { 20.0, 20, 38, 68, 79, 1, 71 }, new[]
        {
            EconomyMarketCore.HaggleRoll(42, "d1", "m1", "r1", 1),
            EconomyMarketCore.HaggleRoll(42, "d1", "m1", "r1", 1.9),
            EconomyMarketCore.HaggleRoll(42, "d1", "m1", "r2", 1),
            EconomyMarketCore.HaggleRoll(double.NaN, "d1", "m1", "r1", 1),
            EconomyMarketCore.HaggleRoll(double.PositiveInfinity, " d1 ", "m1", "r1", 2.2),
            EconomyMarketCore.HaggleRoll(-7.9, "", "", "", -1),
            EconomyMarketCore.HaggleRoll(0, "d", "m", "r", 0),
        }.ToArray());

        string Rh(string? stateJson, string inputJson)
        {
            var state = stateJson is null ? null : Obj(stateJson);
            var input = Obj(inputJson);
            var res = EconomyMarketCore.ResolveHaggle(state, input);
            var obj = new JsonObject { ["accepted"] = res.Accepted, ["roll"] = res.Roll };
            if (res.Reason is not null) obj["reason"] = res.Reason;
            obj["levelId"] = res.LevelId;
            obj["state"] = JsonNode.Parse(res.State.ToJsonString());
            return obj.ToJsonString();
        }
        string St(string extra = "") => "{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":3,\"bestLevelId\":\"fair\",\"locked\":false" + (extra.Length > 0 ? "," + extra : "") + "}";
        var results = new[]
        {
            Rh(null, "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1}"),
            Rh(null, "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1,\"difficulty\":-5}"),
            Rh(null, "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1,\"difficulty\":101}"),
            Rh(null, "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1,\"difficulty\":0,\"targetLevelId\":\"great\"}"),
            Rh(St(), "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r2\",\"round\":1,\"difficulty\":200}"),
            Rh("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":1,\"roundsLeft\":5,\"bestLevelId\":\"fair\",\"locked\":false}", "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"fail1\",\"round\":1,\"difficulty\":200}"),
            Rh("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":5,\"roundsLeft\":1,\"bestLevelId\":\"fair\",\"locked\":false}", "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"last\",\"round\":1,\"difficulty\":200}"),
            Rh("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":0,\"roundsLeft\":3,\"bestLevelId\":\"fair\",\"locked\":true}", "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1}"),
            Rh("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":3,\"bestLevelId\":\"fair\",\"locked\":true}", "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1}"),
            Rh("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":3,\"bestLevelId\":\"good\",\"locked\":false,\"results\":{\"d1|m1|cached|2\":{\"requestId\":\"cached\",\"round\":2,\"roll\":55,\"accepted\":true,\"levelId\":\"great\",\"patience\":2,\"roundsLeft\":2,\"locked\":false}}}", "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"cached\",\"round\":2}"),
            Rh("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":2,\"roundsLeft\":2,\"bestLevelId\":\"fair\",\"locked\":false,\"results\":{\"old1\":{\"requestId\":\"old1\",\"round\":1,\"roll\":1,\"accepted\":false,\"levelId\":\"fair\",\"patience\":2,\"roundsLeft\":2,\"locked\":false},\"old2\":{\"requestId\":\"old2\",\"round\":1,\"roll\":2,\"accepted\":false,\"levelId\":\"fair\",\"patience\":2,\"roundsLeft\":2,\"locked\":false}}}", "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r3\",\"round\":1,\"difficulty\":0}"),
            Rh(St(), "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m2\",\"requestId\":\"r1\",\"round\":1}"),
            Rh(St(), "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r9\",\"round\":2.6,\"difficulty\":0}"),
            Rh(St(), "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r0\",\"round\":0,\"difficulty\":0}"),
            Rh("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":0,\"bestLevelId\":\"good\",\"locked\":false,\"results\":{}}", "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1}"),
            Rh("{\"merchantId\":\"m1\",\"dayKey\":\"d1\",\"patience\":3,\"roundsLeft\":0,\"bestLevelId\":\"good\",\"locked\":true,\"results\":{}}", "{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1}"),
        };
        for (var i = 0; i < HaggleExpected.Length; i++)
            Assert.Equal(HaggleExpected[i], results[i]);
        var first = EconomyMarketCore.ResolveHaggle(null, Obj("{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1,\"difficulty\":0,\"targetLevelId\":\"great\"}"));
        var second = EconomyMarketCore.ResolveHaggle(first.State, Obj("{\"seed\":99,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"r1\",\"round\":1,\"difficulty\":200,\"targetLevelId\":\"bad\"}"));
        Assert.Equal(first.Roll, second.Roll);
        Assert.Equal(first.LevelId, second.LevelId);
        Assert.Equal(first.State.ToJsonString(), second.State.ToJsonString());

        var oldResults = new JsonObject();
        for (var i = 0; i < 32; i++)
            oldResults["old" + i] = Obj("{\"requestId\":\"old" + i + "\",\"round\":1,\"roll\":" + i + ",\"accepted\":true,\"levelId\":\"fair\",\"patience\":5,\"roundsLeft\":5,\"locked\":false}");
        var preloaded = new JsonObject { ["merchantId"] = "m1", ["dayKey"] = "d1", ["patience"] = 5, ["roundsLeft"] = 5, ["bestLevelId"] = "fair", ["locked"] = false, ["results"] = oldResults };
        var sliced = EconomyMarketCore.ResolveHaggle(preloaded, Obj("{\"seed\":42,\"dayKey\":\"d1\",\"merchantId\":\"m1\",\"requestId\":\"new\",\"round\":1,\"difficulty\":0}"));
        var kept = sliced.State["results"]!.AsObject();
        Assert.Equal(32, kept.Count);
        Assert.False(kept.ContainsKey("old0"));
        Assert.True(kept.ContainsKey("old1"));
        Assert.True(kept.ContainsKey("d1|m1|new|1"));
        Assert.Equal((true, 47.0, "fair"), (sliced.Accepted, sliced.Roll, sliced.LevelId));
    }
}
