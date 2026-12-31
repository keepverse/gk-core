using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.4-4a parity with snapshot <c>shared/features/ext/field.ts</c> helpers,
/// add-plot/herd/source, harvest, repair, validation and prompt line (tickField is
/// T8.4-4b). Golden vectors from snapshot TS under Node 25.
/// </summary>
public class FieldCoreTests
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

    static readonly string[] AddPlotExpected = { "{\"ok\":true,\"state\":{\"plots\":[{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":1,\"growDays\":1,\"stages\":1,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"growing\"}]}}", "{\"ok\":true,\"state\":{\"plots\":[{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":1,\"growDays\":1,\"stages\":1,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"growing\"}]}}", "{\"ok\":false,\"code\":\"site_mismatch\"}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":true,\"state\":{\"plots\":[{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":0,\"growDays\":1,\"stages\":2,\"waterPerDay\":0,\"seasons\":[\"spring\"],\"products\":[{\"name\":\"x\",\"count\":2}],\"status\":\"ripe\",\"waterDebt\":0,\"lastTickDay\":5}]}}", "{\"ok\":false,\"code\":\"duplicate_id\"}", "{\"ok\":false,\"code\":\"limit_exceeded\"}", "{\"ok\":true,\"state\":{\"plots\":[null,{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":1,\"growDays\":1,\"stages\":1,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"growing\"}]}}", "{\"ok\":true,\"state\":{\"extra\":1,\"plots\":[{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":1,\"growDays\":1,\"stages\":1,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"growing\"}]}}", "{\"ok\":true,\"state\":{\"plots\":[{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":1},{\"id\":null},{\"id\":\"p2\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":1,\"growDays\":1,\"stages\":1,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"growing\"}]}}" };
    static readonly string[] AddHerdExpected = { "{\"ok\":true,\"state\":{\"herds\":[{\"id\":\"h1\",\"site\":\"s1\",\"kind\":\"cow\",\"count\":1,\"feedItem\":\"grass\",\"feedPerDay\":1,\"products\":[],\"produceEveryDays\":1,\"health\":100}]}}", "{\"ok\":true,\"state\":{\"herds\":[{\"id\":\"h1\",\"site\":\"s1\",\"kind\":\"cow\",\"count\":1,\"feedItem\":\"grass\",\"feedPerDay\":1,\"products\":[],\"produceEveryDays\":1,\"health\":100}]}}", "{\"ok\":false,\"code\":\"site_mismatch\"}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":true,\"state\":{\"herds\":[{\"id\":\"h1\",\"site\":\"s1\",\"kind\":\"cow\",\"count\":0,\"feedItem\":\"grass\",\"feedPerDay\":0,\"products\":[{\"name\":\"milk\",\"count\":1}],\"produceEveryDays\":1,\"health\":0,\"lastTickDay\":4}]}}", "{\"ok\":false,\"code\":\"duplicate_id\"}", "{\"ok\":false,\"code\":\"limit_exceeded\"}", "{\"ok\":true,\"state\":{\"herds\":[null,{\"id\":\"h1\",\"site\":\"s1\",\"kind\":\"cow\",\"count\":1,\"feedItem\":\"grass\",\"feedPerDay\":1,\"products\":[],\"produceEveryDays\":1,\"health\":100}]}}" };
    static readonly string[] AddSourceExpected = { "null", "{\"ok\":true,\"state\":{\"sources\":[{\"id\":\"src1\",\"site\":\"s1\",\"remaining\":0}]}}", "{\"ok\":true,\"state\":{\"sources\":[{\"id\":\"src1\",\"site\":\"s1\",\"remaining\":0}]}}", "{\"ok\":false,\"code\":\"site_mismatch\"}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":true,\"state\":{\"sources\":[{\"id\":\"src1\",\"site\":\"s1\",\"remaining\":0,\"fight\":\"wolf\",\"cap\":10,\"regrow\":{\"perDay\":1,\"cap\":10,\"seasons\":[\"spring\"]}}]}}", "{\"ok\":true,\"state\":{\"sources\":[{\"id\":\"src1\",\"site\":\"s1\",\"remaining\":2.9,\"regrow\":{\"perDay\":0,\"cap\":0}}]}}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":false,\"code\":\"invalid_entry\"}", "{\"ok\":false,\"code\":\"duplicate_id\"}", "{\"ok\":false,\"code\":\"limit_exceeded\"}", "{\"ok\":true,\"state\":{\"sources\":[null,{\"id\":\"src2\",\"site\":\"s1\",\"remaining\":0}]}}" };
    static readonly string[] HarvestExpected = { "{\"ok\":false,\"code\":\"unknown_plot\"}", "{\"ok\":false,\"code\":\"site_mismatch\"}", "{\"ok\":false,\"code\":\"not_ripe\"}", "{\"ok\":true,\"state\":{\"plots\":[],\"other\":1},\"inventory\":[{\"op\":\"add\",\"name\":\"grain\",\"count\":3,\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"straw\",\"count\":2,\"item\":\"st\",\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"noitem\",\"count\":1,\"site\":\"s1\"}],\"event\":{\"eventId\":\"ev:W3:1:s1:plot_harvested:p1\",\"kind\":\"field.plot_harvested\",\"owner\":\"W3\",\"sourceRef\":{\"owner\":\"W3\",\"revision\":1},\"atMinute\":1440,\"data\":{\"plotId\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"products\":[{\"name\":\"grain\",\"count\":3},{\"name\":\"straw\",\"count\":2,\"item\":\"st\"},{\"name\":\"noitem\",\"count\":1}]}}}", "{\"ok\":true,\"state\":{\"plots\":[],\"other\":1},\"inventory\":[{\"op\":\"add\",\"name\":\"grain\",\"count\":3,\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"straw\",\"count\":2,\"item\":\"st\",\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"noitem\",\"count\":1,\"site\":\"s1\"}],\"event\":{\"eventId\":\"ev:W3:3:s1:plot_harvested:p1\",\"kind\":\"field.plot_harvested\",\"owner\":\"W3\",\"sourceRef\":{\"owner\":\"x\"},\"atMinute\":4370,\"data\":{\"plotId\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"products\":[{\"name\":\"grain\",\"count\":3},{\"name\":\"straw\",\"count\":2,\"item\":\"st\"},{\"name\":\"noitem\",\"count\":1}]}}}", "{\"ok\":true,\"state\":{\"plots\":[],\"other\":1},\"inventory\":[{\"op\":\"add\",\"name\":\"grain\",\"count\":3,\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"straw\",\"count\":2,\"item\":\"st\",\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"noitem\",\"count\":1,\"site\":\"s1\"}],\"event\":{\"eventId\":\"ev:W3:5:s1:plot_harvested:p1\",\"kind\":\"field.plot_harvested\",\"owner\":\"W3\",\"sourceRef\":{\"owner\":\"W3\",\"revision\":1},\"atMinute\":7200,\"data\":{\"plotId\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"products\":[{\"name\":\"grain\",\"count\":3},{\"name\":\"straw\",\"count\":2,\"item\":\"st\"},{\"name\":\"noitem\",\"count\":1}]}}}", "{\"ok\":true,\"state\":{\"plots\":[],\"other\":1},\"inventory\":[{\"op\":\"add\",\"name\":\"grain\",\"count\":3,\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"straw\",\"count\":2,\"item\":\"st\",\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"noitem\",\"count\":1,\"site\":\"s1\"}],\"event\":{\"eventId\":\"ev:W3:0:s1:plot_harvested:p1\",\"kind\":\"field.plot_harvested\",\"owner\":\"W3\",\"sourceRef\":{\"owner\":\"W3\",\"revision\":1},\"atMinute\":-5,\"data\":{\"plotId\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"products\":[{\"name\":\"grain\",\"count\":3},{\"name\":\"straw\",\"count\":2,\"item\":\"st\"},{\"name\":\"noitem\",\"count\":1}]}}}", "{\"ok\":true,\"state\":{\"plots\":[],\"other\":1},\"inventory\":[{\"op\":\"add\",\"name\":\"grain\",\"count\":3,\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"straw\",\"count\":2,\"item\":\"st\",\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"noitem\",\"count\":1,\"site\":\"s1\"}],\"event\":{\"eventId\":\"ev:W3:1:s1:plot_harvested:p1\",\"kind\":\"field.plot_harvested\",\"owner\":\"W3\",\"sourceRef\":{\"owner\":\"W3\",\"revision\":1},\"atMinute\":1440,\"data\":{\"plotId\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"products\":[{\"name\":\"grain\",\"count\":3},{\"name\":\"straw\",\"count\":2,\"item\":\"st\"},{\"name\":\"noitem\",\"count\":1}]}}}", "{\"ok\":true,\"state\":{\"plots\":[{\"id\":\"p2\"}],\"other\":1},\"inventory\":[{\"op\":\"add\",\"name\":\"grain\",\"count\":3,\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"straw\",\"count\":2,\"item\":\"st\",\"site\":\"s1\"},{\"op\":\"add\",\"name\":\"noitem\",\"count\":1,\"site\":\"s1\"}],\"event\":{\"eventId\":\"ev:W3:1:s1:plot_harvested:p1\",\"kind\":\"field.plot_harvested\",\"owner\":\"W3\",\"sourceRef\":{\"owner\":\"W3\",\"revision\":1},\"atMinute\":1440,\"data\":{\"plotId\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"products\":[{\"name\":\"grain\",\"count\":3},{\"name\":\"straw\",\"count\":2,\"item\":\"st\"},{\"name\":\"noitem\",\"count\":1}]}}}" };
    static readonly string[] RepairExpected = { "{\"ok\":false,\"code\":\"invalid_amount\"}", "{\"ok\":false,\"code\":\"invalid_amount\"}", "{\"ok\":false,\"code\":\"invalid_amount\"}", "{\"ok\":false,\"code\":\"invalid_amount\"}", "{\"ok\":false,\"code\":\"unknown_structure\"}", "{\"ok\":false,\"code\":\"site_mismatch\"}", "{\"ok\":true,\"state\":{\"structures\":[{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":15,\"max\":20,\"status\":\"ok\"}],\"other\":2},\"structure\":{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":15,\"max\":20,\"status\":\"ok\"}}", "{\"ok\":true,\"state\":{\"structures\":[{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":20,\"max\":20,\"status\":\"ok\",\"repairedAtMinute\":1500,\"lastWearDay\":1}],\"other\":2},\"structure\":{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":20,\"max\":20,\"status\":\"ok\",\"repairedAtMinute\":1500,\"lastWearDay\":1}}", "{\"ok\":true,\"state\":{\"structures\":[{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":1,\"max\":20,\"collapseAtZero\":true,\"status\":\"damaged\"}],\"other\":2},\"structure\":{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":1,\"max\":20,\"collapseAtZero\":true,\"status\":\"damaged\"}}", "{\"ok\":true,\"state\":{\"structures\":[{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":0,\"max\":0,\"status\":\"damaged\"}]},\"structure\":{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":0,\"max\":0,\"status\":\"damaged\"}}", "{\"ok\":true,\"state\":{\"structures\":[{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":1,\"max\":null,\"status\":\"ok\"}]},\"structure\":{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":1,\"max\":null,\"status\":\"ok\"}}" };
    static readonly string[] ValidateExpected = { "{\"ok\":true,\"issues\":[]}", "{\"ok\":false,\"issues\":[\"duplicate_source_id\",\"duplicate_plot_id\",\"duplicate_herd_id\",\"duplicate_structure_id\"]}", "{\"ok\":false,\"issues\":[\"sources_limit\",\"plots_limit\",\"herds_limit\",\"structures_limit\"]}", "{\"ok\":false,\"issues\":[\"duplicate_source_id\",\"duplicate_herd_id\",\"duplicate_structure_id\"]}" };
    static readonly string[] LineExpected = { "", "", "s1: s1a 5/9 (regrow 1.5/day); s1b 7; s1c 3/4 (regrow 2/day); wheat growing (4d); corn ripe; rice growing (10d); cow 2.5 (health 88, feed 1.25/day); Barn 9/20 (damaged); Well 15/20; Odd 4/20", "s1: s1a 5/9 (regrow 1.5/day); s1b 7; s1c 3/4 (regrow 2/day); wheat growing (1d); corn ripe; rice growing (6d); cow 2.5 (health 88, feed 1.25/day); Barn 9/20 (damaged); Well 15/20; Odd 4/20", "s1: s1a 5/9 (regrow 1.5/day); s1b 7; s1c 3/4 (regrow 2/day); wheat growing (0d); corn ripe; rice growing (0d); cow 2.5 (health 88, feed 1.25/day); Barn 9/20 (damaged); Well 15/20; Odd 4/20", "s2: s2 99; x withered", "s1: wheat growing (4d); corn ripe; rice growing (10d)", "s1: B 5/10", "s1: s 2/5 (regrow 0/day)", "s1: s 2/5 (regrow 1/day)", "", "s1: s1a 5/9 (regrow 1.5/day);…", "s", "FIELD: s1: s1a 5/9 (regr…", "s1: s 2/5 (regrow 1/day); wheat growing (8d)" };

    static string AddJson(FieldAddResult r) => r.Ok
        ? new JsonObject { ["ok"] = true, ["state"] = JsonNode.Parse(r.State!.ToJsonString()) }.ToJsonString()
        : new JsonObject { ["ok"] = false, ["code"] = r.Code }.ToJsonString();

    static string HarvestJson(FieldHarvestResult r) => r.Ok
        ? new JsonObject
        {
            ["ok"] = true,
            ["state"] = JsonNode.Parse(r.State!.ToJsonString()),
            ["inventory"] = JsonNode.Parse(r.Inventory!.ToJsonString()),
            ["event"] = JsonNode.Parse(r.Event!.ToJsonString()),
        }.ToJsonString()
        : new JsonObject { ["ok"] = false, ["code"] = r.Code }.ToJsonString();

    static string RepairJson(FieldRepairResult r) => r.Ok
        ? new JsonObject
        {
            ["ok"] = true,
            ["state"] = JsonNode.Parse(r.State!.ToJsonString()),
            ["structure"] = JsonNode.Parse(r.Structure!.ToJsonString()),
        }.ToJsonString()
        : new JsonObject { ["ok"] = false, ["code"] = r.Code }.ToJsonString();

    static string ValidateJson(FieldValidationResult r) => new JsonObject
    {
        ["ok"] = r.Ok,
        ["issues"] = new JsonArray(r.Issues.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray()),
    }.ToJsonString();

    [Fact]
    public void Field_constants_day_add_actions_match_golden()
    {
        Assert.Equal((1440.0, 365.0, 2.0, 1.0, 24.0, 250.0, 64.0, 32.0, 16.0, 64.0),
            (FieldCore.MinutesPerDay, FieldCore.MaxFieldCatchupDays, FieldCore.W3DroughtLimitDays,
             FieldCore.W3HerdStarveHealthLoss, FieldCore.W3WearHoursPerDay, FieldCore.W3FieldLineMax,
             FieldCore.SourcesLimit, FieldCore.PlotsLimit, FieldCore.HerdsLimit, FieldCore.StructuresLimit));
        Assert.Equal(new[] { "rain", "heavy_rain", "storm" }, FieldCore.W3RainTypes.ToArray());
        Assert.Equal(new double[] { 0, 0, 1, 1, 2, 0, 0, 0, 0 }, new double[] { 0, 1439, 1440, 2879, 2880, -5, 5.9, double.NaN, double.PositiveInfinity }.Select(FieldCore.DayIndexAtMinute).ToArray());
        Assert.Equal(new double[] { 0, 1440, 7200, 0, 0, 0, 2880 }, new double[] { 0, 1, 5.9, -3, double.NaN, double.PositiveInfinity, 2 }.Select(FieldCore.DayBoundaryMinute).ToArray());

        JsonObject PlotIn(string extra = "") => Merge("{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\"}", extra);
        var plotCases = new[]
        {
            AddJson(FieldCore.AddPlot(new JsonObject(), PlotIn())),
            AddJson(FieldCore.AddPlot(new JsonObject(), PlotIn(), "s1")),
            AddJson(FieldCore.AddPlot(new JsonObject(), PlotIn(), "s2")),
            AddJson(FieldCore.AddPlot(new JsonObject(), PlotIn(",\"id\":\"  \""))),
            AddJson(FieldCore.AddPlot(new JsonObject(), PlotIn(",\"site\":\" \""))),
            AddJson(FieldCore.AddPlot(new JsonObject(), Obj("{\"id\":5,\"site\":\"s1\",\"crop\":\"wheat\"}"))),
            AddJson(FieldCore.AddPlot(new JsonObject(), PlotIn(",\"plantedDay\":-2,\"growDays\":0.5,\"stages\":2.9,\"waterPerDay\":-1,\"seasons\":[\"spring\"],\"products\":[{\"name\":\"x\",\"count\":2}],\"status\":\"ripe\",\"waterDebt\":-4,\"lastTickDay\":5.9"))),
            AddJson(FieldCore.AddPlot(Obj("{\"plots\":[{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\"}]}"), PlotIn())),
            AddJson(FieldCore.AddPlot(Obj("{\"plots\":[" + string.Join(",", Enumerable.Range(0, 32).Select(i => "{\"id\":\"p" + i + "\",\"site\":\"s1\"}")) + "]}"), PlotIn())),
            AddJson(FieldCore.AddPlot(Obj("{\"plots\":[null]}"), PlotIn())),
            AddJson(FieldCore.AddPlot(Obj("{\"extra\":1}"), PlotIn(",\"waterDebt\":\"x\",\"lastTickDay\":null,\"status\":null"))),
            AddJson(FieldCore.AddPlot(Obj("{\"plots\":[{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":1},{\"id\":null}]}"), PlotIn(",\"id\":\"p2\""))),
        };
        for (var i = 0; i < AddPlotExpected.Length; i++) Assert.Equal(AddPlotExpected[i], plotCases[i]);

        JsonObject HerdIn(string extra = "") => Merge("{\"id\":\"h1\",\"site\":\"s1\",\"kind\":\"cow\",\"feedItem\":\"grass\"}", extra);
        var herdCases = new[]
        {
            AddJson(FieldCore.AddHerd(new JsonObject(), HerdIn())),
            AddJson(FieldCore.AddHerd(new JsonObject(), HerdIn(), "s1")),
            AddJson(FieldCore.AddHerd(new JsonObject(), HerdIn(), "s2")),
            AddJson(FieldCore.AddHerd(new JsonObject(), Obj("{\"id\":\"\",\"site\":\"\"}"))),
            AddJson(FieldCore.AddHerd(new JsonObject(), Obj("{\"id\":3,\"site\":\"s1\"}"))),
            AddJson(FieldCore.AddHerd(new JsonObject(), HerdIn(",\"count\":-2,\"feedPerDay\":-1,\"products\":[{\"name\":\"milk\",\"count\":1}],\"produceEveryDays\":0,\"health\":-5,\"lastTickDay\":4.8"))),
            AddJson(FieldCore.AddHerd(Obj("{\"herds\":[{\"id\":\"h1\",\"site\":\"s1\"}]}"), HerdIn())),
            AddJson(FieldCore.AddHerd(Obj("{\"herds\":[" + string.Join(",", Enumerable.Range(0, 16).Select(i => "{\"id\":\"h" + i + "\",\"site\":\"s1\"}")) + "]}"), HerdIn())),
            AddJson(FieldCore.AddHerd(Obj("{\"herds\":[null]}"), HerdIn(",\"lastTickDay\":null"))),
        };
        for (var i = 0; i < AddHerdExpected.Length; i++) Assert.Equal(AddHerdExpected[i], herdCases[i]);

        JsonObject SrcIn(string extra = "") => Merge("{\"id\":\"src1\",\"site\":\"s1\"}", extra);
        var srcCases = new[]
        {
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn())),
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn(), "s1")),
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn(), "s2")),
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn(",\"id\":\" \""))),
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn(",\"remaining\":-5,\"fight\":\"wolf\",\"cap\":10,\"regrow\":{\"perDay\":1,\"cap\":10,\"seasons\":[\"spring\"]}"))),
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn(",\"fight\":\"\",\"remaining\":2.9,\"regrow\":{\"perDay\":0,\"cap\":0}"))),
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn(",\"regrow\":{\"perDay\":-1,\"cap\":2}"))),
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn(",\"regrow\":{\"perDay\":1,\"cap\":-2}"))),
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn(",\"regrow\":{\"cap\":2}"))),
            AddJson(FieldCore.AddRenewableSource(new JsonObject(), SrcIn(",\"regrow\":{\"perDay\":1}"))),
            AddJson(FieldCore.AddRenewableSource(Obj("{\"sources\":[{\"id\":\"src1\",\"site\":\"s1\"}]}"), SrcIn())),
            AddJson(FieldCore.AddRenewableSource(Obj("{\"sources\":[" + string.Join(",", Enumerable.Range(0, 64).Select(i => "{\"id\":\"s" + i + "\",\"site\":\"s1\"}")) + "]}"), SrcIn())),
            AddJson(FieldCore.AddRenewableSource(Obj("{\"sources\":[null]}"), SrcIn(",\"id\":\"src2\",\"remaining\":null"))),
        };
        for (var i = 0; i < srcCases.Length; i++)
            Assert.Equal(AddSourceExpected[i + 1], srcCases[i]);
    }

    [Fact]
    public void Field_harvest_repair_validate_format_match_golden()
    {
        string RipePlot(string extra = "") => Merge("{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":1,\"growDays\":2,\"stages\":2,\"waterPerDay\":1,\"seasons\":[],\"products\":[{\"name\":\"grain\",\"count\":3},{\"name\":\"straw\",\"count\":2,\"item\":\"st\"},{\"name\":\"bad\",\"count\":0},null,{\"name\":\"noitem\",\"count\":1,\"item\":\"\"}],\"status\":\"ripe\"}", extra).ToJsonString();
        JsonObject HState(string extra = "") => Merge("{\"plots\":[" + RipePlot() + "],\"other\":1}", extra);
        var harvestCases = new[]
        {
            HarvestJson(FieldCore.HarvestPlot(new JsonObject(), "p1")),
            HarvestJson(FieldCore.HarvestPlot(HState(), "p1", Obj("{\"site\":\"s2\"}"))),
            HarvestJson(FieldCore.HarvestPlot(Merge("{\"plots\":[" + RipePlot(",\"status\":\"growing\"") + "]}"), "p1")),
            HarvestJson(FieldCore.HarvestPlot(HState(), "p1")),
            HarvestJson(FieldCore.HarvestPlot(HState(), "p1", Obj("{\"site\":\"s1\",\"atMinute\":4370.9,\"sourceRef\":{\"owner\":\"x\"}}"))),
            HarvestJson(FieldCore.HarvestPlot(Merge("{\"plots\":[" + RipePlot(",\"lastTickDay\":5.9") + "],\"other\":1}"), "p1")),
            HarvestJson(FieldCore.HarvestPlot(Merge("{\"plots\":[" + RipePlot(",\"lastTickDay\":null") + "],\"other\":1}"), "p1", Obj("{\"atMinute\":-5}"))),
            HarvestJson(FieldCore.HarvestPlot(HState(), "p1", Obj("{\"atMinute\":null}"))),
            HarvestJson(FieldCore.HarvestPlot(Obj("{\"plots\":[null," + RipePlot() + ",{\"id\":\"p2\"}],\"other\":1}"), "p1")),
        };
        for (var i = 0; i < HarvestExpected.Length; i++) Assert.Equal(HarvestExpected[i], harvestCases[i]);

        JsonObject StrStruct(string extra = "") => Merge("{\"id\":\"b1\",\"site\":\"s1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":10,\"max\":20}", extra);
        JsonObject StState(string extra = "") => Merge("{\"structures\":[" + StrStruct(extra).ToJsonString() + "],\"other\":2}");
        var repairCases = new[]
        {
            RepairJson(FieldCore.RepairStructure(StState(), "b1", 0)),
            RepairJson(FieldCore.RepairStructure(StState(), "b1", -1)),
            RepairJson(FieldCore.RepairStructure(StState(), "b1", double.NaN)),
            RepairJson(FieldCore.RepairStructure(StState(), "b1", double.NaN)),
            RepairJson(FieldCore.RepairStructure(StState(), "no", 5)),
            RepairJson(FieldCore.RepairStructure(StState(), "b1", 5, Obj("{\"site\":\"s2\"}"))),
            RepairJson(FieldCore.RepairStructure(StState(), "b1", 5)),
            RepairJson(FieldCore.RepairStructure(StState(), "b1", 20, Obj("{\"site\":\"s1\",\"atMinute\":1500.7}"))),
            RepairJson(FieldCore.RepairStructure(StState(",\"durability\":0,\"collapseAtZero\":true"), "b1", 1)),
            RepairJson(FieldCore.RepairStructure(Obj("{\"structures\":[" + StrStruct(",\"durability\":null,\"max\":0").ToJsonString() + "]}"), "b1", 0.0001)),
            RepairJson(FieldCore.RepairStructure(Obj("{\"structures\":[" + StrStruct(",\"durability\":2,\"max\":null").ToJsonString() + "]}"), "b1", 3)),
        };
        for (var i = 0; i < RepairExpected.Length; i++) Assert.Equal(RepairExpected[i], repairCases[i]);

        var validateCases = new[]
        {
            ValidateJson(FieldCore.ValidateFieldState(new JsonObject())),
            ValidateJson(FieldCore.ValidateFieldState(Obj("{\"sources\":[{\"id\":\"a\"},{\"id\":\"a\"}],\"plots\":[{\"id\":\"p\"},{\"id\":\"p\"}],\"herds\":[{\"id\":\"h\"},{\"id\":\"h\"}],\"structures\":[{\"site\":\"s\",\"id\":\"b\"},{\"site\":\"s\",\"id\":\"b\"}]}"))),
            ValidateJson(FieldCore.ValidateFieldState(Obj("{\"sources\":[" + string.Join(",", Enumerable.Range(0, 65).Select(i => "{\"id\":\"s" + i + "\"}")) + "],\"plots\":[" + string.Join(",", Enumerable.Range(0, 33).Select(i => "{\"id\":\"p" + i + "\"}")) + "],\"herds\":[" + string.Join(",", Enumerable.Range(0, 17).Select(i => "{\"id\":\"h" + i + "\"}")) + "],\"structures\":[" + string.Join(",", Enumerable.Range(0, 65).Select(i => "{\"site\":\"s\",\"id\":\"b" + i + "\"}")) + "]}"))),
            ValidateJson(FieldCore.ValidateFieldState(Obj("{\"sources\":[null,null],\"plots\":[null],\"herds\":[null,null],\"structures\":[null,{\"site\":\"s\"},{\"site\":\"s\",\"id\":\"\"},{\"site\":\"s\"}]}"))),
        };
        for (var i = 0; i < ValidateExpected.Length; i++) Assert.Equal(ValidateExpected[i], validateCases[i]);

        var lineState = Obj("{\"sources\":[{\"id\":\"s1a\",\"site\":\"s1\",\"remaining\":5.9,\"regrow\":{\"perDay\":1.5,\"cap\":9.9}},{\"id\":\"s1b\",\"site\":\"s1\",\"remaining\":7.2},{\"id\":\"s1c\",\"site\":\"s1\",\"remaining\":3,\"cap\":4,\"regrow\":{\"perDay\":2}},{\"id\":\"s2\",\"site\":\"s2\",\"remaining\":99}],\"plots\":[{\"id\":\"p1\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":2,\"growDays\":5.5,\"stages\":2,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"growing\",\"lastTickDay\":4},{\"id\":\"p2\",\"site\":\"s1\",\"crop\":\"corn\",\"plantedDay\":3,\"growDays\":2,\"stages\":2,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"ripe\"},{\"id\":\"p3\",\"site\":\"s1\",\"crop\":\"rice\",\"plantedDay\":3,\"growDays\":10,\"stages\":2,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"growing\"},{\"id\":\"p4\",\"site\":\"s2\",\"crop\":\"x\",\"plantedDay\":1,\"growDays\":2,\"stages\":2,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"withered\"}],\"herds\":[{\"id\":\"h1\",\"site\":\"s1\",\"kind\":\"cow\",\"count\":2.5,\"feedItem\":\"grass\",\"feedPerDay\":1.25,\"products\":[],\"produceEveryDays\":1,\"health\":88.9}],\"structures\":[{\"site\":\"s1\",\"id\":\"b1\",\"label\":\"Barn\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":9.9,\"max\":20,\"status\":\"damaged\"},{\"site\":\"s1\",\"id\":\"b2\",\"label\":\"Well\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":15.9,\"max\":20},{\"site\":\"s1\",\"id\":\"b3\",\"label\":\"Ruin\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":0,\"max\":20,\"status\":\"ruined\"},{\"site\":\"s1\",\"id\":\"b4\",\"label\":\"Odd\",\"owner\":\"pc\",\"stages\":1,\"progress\":1,\"durability\":4,\"max\":20,\"status\":\"ok\"}]}");
        var lineCases = new[]
        {
            FieldCore.FormatFieldLine(lineState, ""),
            FieldCore.FormatFieldLine(Obj("{\"sources\":[{\"id\":\"x\",\"site\":\"s1\",\"remaining\":1}],\"structures\":[{\"site\":\"s1\",\"id\":\"b\",\"label\":\"B\",\"durability\":1,\"max\":2}]}"), "s1"),
            FieldCore.FormatFieldLine(lineState, "s1"),
            FieldCore.FormatFieldLine(lineState, "s1", Obj("{\"day\":7}")),
            FieldCore.FormatFieldLine(lineState, "s1", Obj("{\"day\":100}")),
            FieldCore.FormatFieldLine(lineState, "s2"),
            FieldCore.FormatFieldLine(Obj("{\"plots\":" + lineState["plots"]!.ToJsonString() + "}"), "s1"),
            FieldCore.FormatFieldLine(Obj("{\"structures\":[{\"site\":\"s1\",\"id\":\"b\",\"label\":\"B\",\"durability\":5,\"max\":10,\"lastWearDay\":3}]}"), "s1"),
            FieldCore.FormatFieldLine(Obj("{\"sources\":[{\"id\":\"s\",\"site\":\"s1\",\"remaining\":2,\"regrow\":{\"perDay\":0,\"cap\":5}}]}"), "s1"),
            FieldCore.FormatFieldLine(Obj("{\"sources\":[{\"id\":\"s\",\"site\":\"s1\",\"remaining\":2,\"regrow\":{\"perDay\":1,\"cap\":5}}]}"), "s1", Obj("{\"day\":\"x\",\"maxChars\":null,\"prefix\":5}")),
            FieldCore.FormatFieldLine(lineState, "s1", Obj("{\"maxChars\":0}")),
            FieldCore.FormatFieldLine(lineState, "s1", Obj("{\"maxChars\":30}")),
            FieldCore.FormatFieldLine(lineState, "s1", Obj("{\"maxChars\":1}")),
            FieldCore.FormatFieldLine(lineState, "s1", Obj("{\"maxChars\":25,\"prefix\":\"FIELD: \"}")),
            FieldCore.FormatFieldLine(Obj("{\"sources\":[{\"id\":\"s\",\"site\":\"s1\",\"remaining\":2,\"regrow\":{\"perDay\":1,\"cap\":5}}],\"plots\":[{\"id\":\"p\",\"site\":\"s1\",\"crop\":\"wheat\",\"plantedDay\":2,\"growDays\":5.5,\"stages\":2,\"waterPerDay\":1,\"seasons\":[],\"products\":[],\"status\":\"growing\"}]}"), "s1", Obj("{\"day\":0}")),
        };
        for (var i = 0; i < LineExpected.Length; i++) Assert.Equal(LineExpected[i], lineCases[i]);
    }
}
