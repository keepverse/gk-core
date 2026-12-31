using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>
/// W8 T8.5-2b parity with snapshot <c>pack-extensions.service.ts</c> pure merge/setup-save
/// helpers and <c>world-brief-writer.ts</c> lore batches/repair prompt. Golden vectors from
/// snapshot TS under Node 25.
/// </summary>
public class PackBriefCoreTests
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

    static readonly bool[] ActiveExpected = { false, true, true, false, false, true };
    static readonly string[] MergeByKeyExpected = { "[]", "[]", "[{\"id\":\"a\",\"v\":1},{\"id\":\"a\",\"v\":2},{\"id\":\"b\",\"v\":3},{\"v\":9},{\"id\":\"c\",\"v\":4},{\"v\":8}]", "[{\"id\":\"a\",\"v\":10},{\"id\":\"b\",\"v\":5},{\"id\":\"c\",\"v\":4}]", "[{\"regionId\":\"r1\",\"v\":9},{\"regionId\":\"r2\",\"v\":2},{\"regionId\":\"\"},{\"v\":3},{\"regionId\":\"r3\",\"v\":4}]", "[{\"id\":\"a\",\"v\":1},{\"id\":\"a\",\"v\":2},{\"id\":\"b\",\"v\":3}]" };
    static readonly string[] MergeUniqueExpected = { "[]", "[{\"a\":1}]", "[{\"a\":1,\"b\":{\"c\":2}},{\"a\":1,\"b\":{\"c\":2}},{\"a\":2},{\"a\":3},{\"b\":{\"c\":2},\"a\":1}]" };
    static readonly string[] SetupExpected = { "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},{\"id\":\"n3\",\"name\":\"SeedN3\"},{\"name\":\"noid\"}],\"gameBlueprint\":{\"campaignPlan\":\"seed\",\"director\":\"seedDir\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"},{\"id\":\"t3\",\"name\":\"Seed3\"},{\"name\":\"noid\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"seed\",\"extra\":1},{\"regionId\":\"r2\",\"biome\":\"new\"},{\"regionId\":\"r3\",\"biome\":\"seed3\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"},{\"id\":\"f3\",\"name\":\"seed3\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"},{\"id\":\"s2\"}],\"other\":2,\"newKey\":\"y\"},\"packExtensions\":{\"N1\":{\"seed\":true}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"N1\":{\"seed\":true}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":\"bad\",\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"N1\":{\"seed\":true}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"N1\":{\"seed\":true}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"ecology\":{\"only\":5},\"other\":2,\"campaignPlan\":\"seed\",\"director\":\"seedDir\",\"threads\":[{\"id\":\"t1\",\"name\":\"Seed\"},{\"id\":\"t3\",\"name\":\"Seed3\"},{\"name\":\"noid\"}],\"packExtensions\":{\"N1\":{\"seed\":true}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"seed\",\"director\":\"seedDir\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"},{\"id\":\"t3\",\"name\":\"Seed3\"},{\"name\":\"noid\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"N1\":{\"seed\":true}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":[],\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}},\"other\":1}}", "{\"ok\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null],\"gameBlueprint\":{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}},\"other\":1}}" };
    static readonly string[] BatchesExpected = { "[[{\"id\":\"e1\",\"name\":\"A\",\"content\":\"12345\"},{\"id\":\"e2\",\"name\":\"Long\",\"content\":\"abcdefghij\"},{\"id\":\"e3\",\"name\":\"B\",\"content\":\"xy\"},{\"id\":\"e4\",\"name\":\"Empty\",\"content\":\"\"}]]", "[[{\"id\":\"e1\",\"name\":\"A\",\"content\":\"12345\"}],[{\"id\":\"e2\",\"name\":\"Long\",\"content\":\"abcde\"}],[{\"id\":\"e3\",\"name\":\"B\",\"content\":\"xy\"}],[{\"id\":\"e4\",\"name\":\"Empty\",\"content\":\"\"}]]", "[[{\"id\":\"e1\",\"name\":\"A\",\"content\":\"12345\"}],[{\"id\":\"e2\",\"name\":\"Long\",\"content\":\"abcdefgh\"}],[{\"id\":\"e3\",\"name\":\"B\",\"content\":\"xy\"},{\"id\":\"e4\",\"name\":\"Empty\",\"content\":\"\"}]]", "[[{\"id\":\"e1\",\"name\":\"A\",\"content\":\"123\"}],[{\"id\":\"e2\",\"name\":\"Long\",\"content\":\"abc\"}],[{\"id\":\"e3\",\"name\":\"B\",\"content\":\"xy\"}],[{\"id\":\"e4\",\"name\":\"Empty\",\"content\":\"\"}]]", "[[{\"id\":\"e1\",\"name\":\"A\",\"content\":\"\"}],[{\"id\":\"e2\",\"name\":\"Long\",\"content\":\"\"}],[{\"id\":\"e3\",\"name\":\"B\",\"content\":\"\"}],[{\"id\":\"e4\",\"name\":\"Empty\",\"content\":\"\"}]]", "[[{\"id\":\"e1\",\"name\":\"A\",\"content\":\"1234\"}],[{\"id\":\"e2\",\"name\":\"Long\",\"content\":\"abcdefghi\"}],[{\"id\":\"e3\",\"name\":\"B\",\"content\":\"x\"}],[{\"id\":\"e4\",\"name\":\"Empty\",\"content\":\"\"}]]", "[]", "[[{\"id\":\"e1\",\"name\":\"A\",\"content\":\"12\"}],[{\"id\":\"e2\",\"name\":\"Long\",\"content\":\"ab\"}],[{\"id\":\"e3\",\"name\":\"B\",\"content\":\"xy\"}],[{\"id\":\"e4\",\"name\":\"Empty\",\"content\":\"\"}]]", "[[{\"id\":\"z\",\"name\":\"\",\"content\":\"ab\"}],[{\"id\":\"y\",\"name\":\"abcd\",\"content\":\"ef\"}]]" };
    static readonly string[] RepairExpected = { "That brief was refused for these reasons:\nReturn the whole corrected brief as one JSON object.", "That brief was refused for these reasons:\n- one\n- two\nReturn the whole corrected brief as one JSON object.", "That brief was refused for these reasons:\n- i0\n- i1\n- i2\n- i3\n- i4\n- i5\n- i6\n- i7\n- i8\n- i9\n- i10\n- i11\n- i12\n- i13\n- i14\n- i15\n- i16\n- i17\n- i18\n- i19\nReturn the whole corrected brief as one JSON object." };

    static string BpJson() => "{\"campaignPlan\":\"new\",\"director\":\"gen\",\"threads\":[{\"id\":\"t1\",\"name\":\"Gen\"},{\"id\":\"t2\",\"name\":\"Gen2\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"gen\"},{\"regionId\":\"r2\",\"biome\":\"new\"}],\"families\":[{\"id\":\"f1\",\"name\":\"gen\"},{\"id\":\"f2\",\"name\":\"new\"}],\"species\":[{\"id\":\"s1\",\"name\":\"gen\"}],\"other\":1},\"packExtensions\":{\"P1\":{\"x\":1}}}";

    static JsonObject Seed(string? variant = null)
    {
        var seed = Obj("{\"campaignPlan\":\"seed\",\"director\":\"seedDir\",\"threads\":[{\"id\":\"t1\",\"name\":\"Seed\"},{\"id\":\"t3\",\"name\":\"Seed3\"},null,{\"name\":\"noid\"}],\"ecology\":{\"regions\":[{\"regionId\":\"r1\",\"biome\":\"seed\",\"extra\":1},{\"regionId\":\"r3\",\"biome\":\"seed3\"}],\"families\":[{\"id\":\"f1\",\"name\":\"seed\"},{\"id\":\"f3\",\"name\":\"seed3\"},\"bad\"],\"species\":[{\"id\":\"s1\",\"name\":\"seed\"},{\"id\":\"s2\"}],\"other\":2,\"newKey\":\"y\"},\"packExtensions\":{\"N1\":{\"seed\":true}}}");
        if (variant == "no-n1-c4")
        {
            seed.Remove("campaignPlan"); seed.Remove("director"); seed.Remove("threads"); seed.Remove("ecology");
        }
        else if (variant == "only-ecology")
            seed["ecology"] = Obj("{\"only\":5}");
        else if (variant == "ecology-array")
            seed["ecology"] = Arr("[]");
        return seed;
    }

    static JsonObject Gen(string? gameNpcsJson = null, string? blueprintJson = null)
    {
        var gen = new JsonObject
        {
            ["gameNpcs"] = gameNpcsJson is null
                ? Arr("[{\"id\":\"n1\",\"name\":\"Gen\"},{\"id\":\"n2\",\"name\":\"Gen2\"},null]")
                : JsonNode.Parse(gameNpcsJson),
            ["gameBlueprint"] = blueprintJson is null ? Obj(BpJson()) : JsonNode.Parse(blueprintJson),
            ["other"] = 1,
        };
        return gen;
    }

    static JsonObject MetaBase(string sessionFields, string extensions = "{\"N2\":{\"enabled\":true},\"S2\":true,\"N1\":true,\"C4\":true}", string extraFields = "")
    {
        var meta = new JsonObject { ["gameExtensions"] = Obj(extensions) };
        foreach (var pair in Obj("{" + sessionFields.TrimStart(',') + "}"))
            meta[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
        if (extraFields.Length > 0)
            foreach (var pair in Obj("{" + extraFields.TrimStart(',') + "}"))
                meta[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
        return meta;
    }

    static string RunSetup(JsonObject meta, JsonObject generated) =>
        new JsonObject { ["ok"] = PackExtensionCore.PackSetupSave(meta, generated) }.ToJsonString();

    [Fact]
    public void Pack_merges_setup_save_batches_and_repair_prompt_match_golden()
    {
        Assert.Equal(ActiveExpected, new[]
        {
            PackExtensionCore.PackExtensionRuntimeActive(new JsonObject()),
            PackExtensionCore.PackExtensionRuntimeActive(Obj("{\"gameExtensions\":{\"N2\":true}}")),
            PackExtensionCore.PackExtensionRuntimeActive(Obj("{\"gameExtensions\":{\"N2\":{\"enabled\":true}}}")),
            PackExtensionCore.PackExtensionRuntimeActive(Obj("{\"gameExtensions\":{\"N2\":{\"enabled\":true,\"config\":{\"deep\":false}}}}")),
            PackExtensionCore.PackExtensionRuntimeActive(Obj("{\"gameExtensions\":{\"N2\":{\"enabled\":true,\"config\":{\"coreOnly\":true}}}}")),
            PackExtensionCore.PackExtensionRuntimeActive(Obj("{\"gameExtensions\":{\"N2\":{\"enabled\":true,\"config\":{}}}}")),
        });

        var mergeInputs = new (string? Existing, string? Incoming, string Key, bool Wins)[]
        {
            (null, null, "id", false),
            ("\"x\"", "[]", "id", false),
            ("[{\"id\":\"a\",\"v\":1},null,{\"id\":\"a\",\"v\":2},{\"id\":\"b\",\"v\":3},{\"v\":9}]", "[{\"id\":\"a\",\"v\":10},{\"id\":\"c\",\"v\":4},{\"id\":\"b\",\"v\":5},null,{\"v\":8},\"x\"]", "id", false),
            ("[{\"id\":\"a\",\"v\":1},{\"id\":\"b\",\"v\":2}]", "[{\"id\":\"a\",\"v\":10},{\"id\":\"c\",\"v\":4},{\"id\":\"b\",\"v\":5}]", "id", true),
            ("[{\"regionId\":\"r1\",\"v\":1},{\"regionId\":\"r2\",\"v\":2},{\"regionId\":\"\"},{\"v\":3}]", "[{\"regionId\":\"r1\",\"v\":9},{\"regionId\":\"r3\",\"v\":4}]", "regionId", true),
            ("[{\"id\":\"a\",\"v\":1},{\"id\":\"a\",\"v\":2},{\"id\":\"b\",\"v\":3}]", "[{\"id\":\"a\",\"v\":9}]", "id", false),
        };
        for (var i = 0; i < MergeByKeyExpected.Length; i++)
            Assert.Equal(MergeByKeyExpected[i], PackExtensionCore.MergeByKey(
                mergeInputs[i].Existing is null ? null : JsonNode.Parse(mergeInputs[i].Existing),
                mergeInputs[i].Incoming is null ? null : JsonNode.Parse(mergeInputs[i].Incoming),
                mergeInputs[i].Key, mergeInputs[i].Wins).ToJsonString());

        var uniqueInputs = new (string? Existing, string? Incoming)[]
        {
            (null, null), ("\"x\"", "[{\"a\":1}]"),
            ("[{\"a\":1,\"b\":{\"c\":2}},{\"a\":1,\"b\":{\"c\":2}},null,{\"a\":2}]", "[{\"a\":1,\"b\":{\"c\":2}},{\"a\":3},{\"b\":{\"c\":2},\"a\":1}]"),
        };
        for (var i = 0; i < MergeUniqueExpected.Length; i++)
            Assert.Equal(MergeUniqueExpected[i], PackExtensionCore.MergeUnique(
                uniqueInputs[i].Existing is null ? null : JsonNode.Parse(uniqueInputs[i].Existing),
                uniqueInputs[i].Incoming is null ? null : JsonNode.Parse(uniqueInputs[i].Incoming)).ToJsonString());

        var noExt = "{\"N2\":{\"enabled\":true},\"N1\":false,\"C4\":false}";
        var setupActual = new[]
        {
            RunSetup(new JsonObject(), Gen()),
            RunSetup(Obj("{\"gameSessionStatus\":\"setup\"}"), Gen()),
            RunSetup(Obj("{\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\"}"), Gen()),
            RunSetup(Obj("{\"gameSessionStatus\":\"setup\",\"gameExperienceId\":\"exp\"}"), Gen()),
            RunSetup(Obj("{\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"\",\"gameExperienceId\":\"exp\",\"gameExtensions\":{\"N2\":{\"enabled\":false}}}"), Gen()),
            RunSetup(Obj("{\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\",\"gameExtensions\":{\"N2\":{\"enabled\":true}}}"), Gen()),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\""), Gen()),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameExperienceId\":\"exp\",\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"SeedN1\"},{\"id\":\"n3\",\"name\":\"SeedN3\"},{\"name\":\"noid\"}]", extraFields: ",\"gameBlueprint\":" + Seed().ToJsonString()),
                Gen()),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\"", noExt, ",\"gameBlueprint\":" + Seed().ToJsonString()), Gen()),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\",\"gameNpcs\":\"bad\"", noExt, ",\"gameBlueprint\":" + Seed().ToJsonString()),
                Gen("\"bad\"")),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\"", extraFields: ",\"gameBlueprint\":" + Seed("no-n1-c4").ToJsonString()), Gen()),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\"", extraFields: ",\"gameBlueprint\":" + Seed("only-ecology").ToJsonString()),
                Gen(null, "{\"ecology\":\"bad\",\"other\":2}")),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\"", extraFields: ",\"gameBlueprint\":" + Seed("ecology-array").ToJsonString()), Gen()),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\"", noExt, ",\"gameBlueprint\":" + Seed().ToJsonString()), Gen(null, "[]")),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\"", noExt), Gen()),
            RunSetup(MetaBase(",\"gameSessionStatus\":\"setup\",\"gameMapPack\":\"pack\"", "{\"N2\":{\"enabled\":true,\"config\":{\"coreOnly\":true}},\"N1\":true}", ",\"gameBlueprint\":" + Seed().ToJsonString()), Gen()),
        };
        for (var i = 0; i < SetupExpected.Length; i++)
            Assert.True(SetupExpected[i] == setupActual[i], $"setup idx {i}: expected {SetupExpected[i]} actual {setupActual[i]}");

        var lore = Arr("[{\"id\":\"e1\",\"name\":\"A\",\"content\":\"12345\"},{\"id\":\"e2\",\"name\":\"Long\",\"content\":\"abcdefghij\"},{\"id\":\"e3\",\"name\":\"B\",\"content\":\"xy\"},{\"id\":\"e4\",\"name\":\"Empty\",\"content\":\"\"}]");
        var batches = new[]
        {
            WorldBriefCore.LoreBatches(lore),
            WorldBriefCore.LoreBatches(lore, 5),
            WorldBriefCore.LoreBatches(lore, 8),
            WorldBriefCore.LoreBatches(lore, 3),
            WorldBriefCore.LoreBatches(lore, 0),
            WorldBriefCore.LoreBatches(lore, -1),
            WorldBriefCore.LoreBatches(new JsonArray(), 10),
            WorldBriefCore.LoreBatches(lore, 2.9),
            WorldBriefCore.LoreBatches(Arr("[{\"id\":\"z\",\"name\":\"\",\"content\":\"abc\"},{\"id\":\"y\",\"name\":\"abcd\",\"content\":\"ef\"}]"), 2),
        };
        for (var i = 0; i < BatchesExpected.Length; i++)
            Assert.Equal(BatchesExpected[i], batches[i].ToJsonString());

        var issues25 = new JsonArray(Enumerable.Range(0, 25).Select(i => (JsonNode)JsonValue.Create("i" + i)!).ToArray());
        var repairs = new[]
        {
            WorldBriefCore.WorldBriefRepairPrompt(new JsonArray()),
            WorldBriefCore.WorldBriefRepairPrompt(Arr("[\"one\",\"two\"]")),
            WorldBriefCore.WorldBriefRepairPrompt(issues25),
        };
        for (var i = 0; i < RepairExpected.Length; i++) Assert.Equal(RepairExpected[i], repairs[i]);
    }
}
