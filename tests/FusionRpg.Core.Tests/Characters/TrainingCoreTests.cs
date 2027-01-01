using System.Text.Json.Nodes;
using FusionRpg.Core.Characters;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

/// <summary>W10 T10.2b parity with snapshot training.ts availableTraining.</summary>
public class TrainingCoreTests
{
    static readonly string BaseExpected = "{\"traits\":[{\"name\":\"Scout\",\"effect\":\"Track\",\"source\":\"background\",\"unless\":[\"m1\"]}],\"locked\":[\"career1\",\"career2\",\"career3\",\"career4\"],\"careers\":[{\"id\":\"career1\",\"job\":{\"name\":\"Smith\",\"trait\":\"Tough\",\"material\":\"Iron\",\"source\":\"class\",\"body\":\"human\",\"driver\":\"will\"},\"unlocked\":false,\"trained\":false,\"supplied\":true},{\"id\":\"career2\",\"job\":{\"name\":\"Mage\",\"trait\":\"Elven\",\"tool\":\"Staff\",\"source\":\"class\",\"body\":\"human\"},\"unlocked\":false,\"trained\":false,\"supplied\":false},{\"id\":\"career3\",\"job\":{\"name\":\"Guide\",\"tool\":\"Compass\",\"material\":\"Map\",\"source\":\"background\"},\"unlocked\":true,\"trained\":false,\"supplied\":false},{\"id\":\"career4\",\"job\":{\"name\":\"Baker\",\"source\":\"nowhere\"},\"unlocked\":false,\"trained\":false,\"supplied\":true}],\"allows\":[],\"guidance\":[]}";
    static readonly string ActorExpected = "{\"traits\":[{\"name\":\"Tough\",\"effect\":\"More HP\",\"source\":\"class\",\"body\":\"human\"}],\"locked\":[\"career2\",\"career3\",\"career4\"],\"careers\":[{\"id\":\"career1\",\"job\":{\"name\":\"Smith\",\"trait\":\"Tough\",\"material\":\"Iron\",\"source\":\"class\",\"body\":\"human\",\"driver\":\"will\"},\"unlocked\":true,\"trained\":true,\"supplied\":true},{\"id\":\"career2\",\"job\":{\"name\":\"Mage\",\"trait\":\"Elven\",\"tool\":\"Staff\",\"source\":\"class\",\"body\":\"human\"},\"unlocked\":false,\"trained\":true,\"supplied\":false},{\"id\":\"career3\",\"job\":{\"name\":\"Guide\",\"tool\":\"Compass\",\"material\":\"Map\",\"source\":\"background\"},\"unlocked\":true,\"trained\":false,\"supplied\":false},{\"id\":\"career4\",\"job\":{\"name\":\"Baker\",\"source\":\"nowhere\"},\"unlocked\":false,\"trained\":false,\"supplied\":true}],\"allows\":[],\"guidance\":[]}";
    static readonly string ElfExpected = "{\"traits\":[{\"name\":\"Elven\",\"effect\":\"Keen\",\"source\":\"class\",\"body\":\"elf\"},{\"name\":\"Scout\",\"effect\":\"Track\",\"source\":\"background\",\"unless\":[\"m1\"]}],\"locked\":[\"career1\",\"career2\",\"career3\",\"career4\"],\"careers\":[{\"id\":\"career1\",\"job\":{\"name\":\"Smith\",\"trait\":\"Tough\",\"material\":\"Iron\",\"source\":\"class\",\"body\":\"human\",\"driver\":\"will\"},\"unlocked\":false,\"trained\":true,\"supplied\":true},{\"id\":\"career2\",\"job\":{\"name\":\"Mage\",\"trait\":\"Elven\",\"tool\":\"Staff\",\"source\":\"class\",\"body\":\"human\"},\"unlocked\":false,\"trained\":true,\"supplied\":true},{\"id\":\"career3\",\"job\":{\"name\":\"Guide\",\"tool\":\"Compass\",\"material\":\"Map\",\"source\":\"background\"},\"unlocked\":true,\"trained\":true,\"supplied\":false},{\"id\":\"career4\",\"job\":{\"name\":\"Baker\",\"source\":\"nowhere\"},\"unlocked\":false,\"trained\":false,\"supplied\":true}],\"allows\":[],\"guidance\":[]}";
    static readonly string LockedFlagsExpected = "{\"traits\":[],\"locked\":[\"career1\",\"career2\",\"career3\",\"career4\"],\"careers\":[{\"id\":\"career1\",\"job\":{\"name\":\"Smith\",\"trait\":\"Tough\",\"material\":\"Iron\",\"source\":\"class\",\"body\":\"human\",\"driver\":\"will\"},\"unlocked\":false,\"trained\":false,\"supplied\":true},{\"id\":\"career2\",\"job\":{\"name\":\"Mage\",\"trait\":\"Elven\",\"tool\":\"Staff\",\"source\":\"class\",\"body\":\"human\"},\"unlocked\":false,\"trained\":false,\"supplied\":false},{\"id\":\"career3\",\"job\":{\"name\":\"Guide\",\"tool\":\"Compass\",\"material\":\"Map\",\"source\":\"background\"},\"unlocked\":true,\"trained\":false,\"supplied\":false},{\"id\":\"career4\",\"job\":{\"name\":\"Baker\",\"source\":\"nowhere\"},\"unlocked\":false,\"trained\":false,\"supplied\":true}],\"allows\":[],\"guidance\":[]}";
    static readonly string OpsExpected = "[false,false,false,false,true,false,false,false,true,false,true,true]";
    static readonly string GuidanceExpected = "[[\"Active trait: Scout — Track\",\"{\\\"career\\\":\\\"Guide\\\",\\\"trained\\\":false,\\\"tool\\\":\\\"Compass\\\",\\\"material\\\":\\\"Map\\\",\\\"supplied\\\":false}\"],[\"Active trait: Scout — Track\",\"{\\\"career\\\":\\\"Guide\\\",\\\"trained\\\":false,\\\"tool\\\":\\\"Compass\\\",\\\"material\\\":\\\"Map\\\",\\\"supplied\\\":false}\"],[\"Active trait: Scout — Track\",\"{\\\"career\\\":\\\"Guide\\\",\\\"trained\\\":false,\\\"tool\\\":\\\"Compass\\\",\\\"material\\\":\\\"Map\\\",\\\"supplied\\\":false}\"],[\"Active trait: Scout — Track\",\"{\\\"career\\\":\\\"Guide\\\",\\\"trained\\\":false,\\\"tool\\\":\\\"Compass\\\",\\\"material\\\":\\\"Map\\\",\\\"supplied\\\":false}\"],[\"Active trait: Scout — Track\",\"{\\\"career\\\":\\\"Guide\\\",\\\"trained\\\":false,\\\"tool\\\":\\\"Compass\\\",\\\"material\\\":\\\"Map\\\",\\\"supplied\\\":false}\"]]";
    static readonly string EdgeExpected = "[[],[{\"id\":\"career1\",\"unlocked\":false,\"trained\":false,\"supplied\":true,\"allows\":[false]}]]";
    static readonly string ActorOpsExpected = "[false,true,false,true,true,false]";
    static readonly string ActorGuidanceExpected = "[[\"Active trait: Tough — More HP\",\"{\\\"career\\\":\\\"Smith\\\",\\\"trained\\\":true,\\\"material\\\":\\\"Iron\\\",\\\"supplied\\\":true}\",\"{\\\"career\\\":\\\"Guide\\\",\\\"trained\\\":false,\\\"tool\\\":\\\"Compass\\\",\\\"material\\\":\\\"Map\\\",\\\"supplied\\\":false}\"],[\"Active trait: Tough — More HP\",\"Only if the scene establishes actual mastery of shield, record [sheet: op=\\\"advance\\\" field=\\\"attainments\\\" to=\\\"m1,m3\\\"]. A wish or attempt alone grants nothing.\",\"{\\\"career\\\":\\\"Smith\\\",\\\"trained\\\":true,\\\"material\\\":\\\"Iron\\\",\\\"supplied\\\":true}\",\"{\\\"career\\\":\\\"Guide\\\",\\\"trained\\\":false,\\\"tool\\\":\\\"Compass\\\",\\\"material\\\":\\\"Map\\\",\\\"supplied\\\":false}\"],[\"Active trait: Tough — More HP\",\"{\\\"career\\\":\\\"Smith\\\",\\\"trained\\\":true,\\\"material\\\":\\\"Iron\\\",\\\"supplied\\\":true}\",\"{\\\"career\\\":\\\"Guide\\\",\\\"trained\\\":false,\\\"tool\\\":\\\"Compass\\\",\\\"material\\\":\\\"Map\\\",\\\"supplied\\\":false}\"]]";
    static readonly string AcqExpected = "[false,false,false]";
    static readonly string RulesJson = "{\"player\":\"Rook\",\"start\":[\"base\"],\"body\":\"human\",\"driver\":\"will\",\"sources\":[\"class\",\"background\"],\"milestones\":[{\"id\":\"m1\",\"term\":\"sword\",\"source\":\"class\",\"body\":\"human\",\"driver\":\"will\",\"need\":[\"base\"],\"effect\":\"M1\"},{\"id\":\"m2\",\"term\":\"Mana\",\"source\":\"class\",\"body\":\"elf\",\"need\":[\"base\"]},{\"id\":\"m3\",\"term\":\"shield\",\"source\":\"background\",\"need\":[\"m1\"]}],\"traits\":[{\"name\":\"Tough\",\"effect\":\"More HP\",\"source\":\"class\",\"body\":\"human\"},{\"name\":\"Elven\",\"effect\":\"Keen\",\"source\":\"class\",\"body\":\"elf\"},{\"name\":\"Scout\",\"effect\":\"Track\",\"source\":\"background\",\"unless\":[\"m1\"]}],\"jobs\":[{\"name\":\"Smith\",\"trait\":\"Tough\",\"material\":\"Iron\",\"source\":\"class\",\"body\":\"human\",\"driver\":\"will\"},{\"name\":\"Mage\",\"trait\":\"Elven\",\"tool\":\"Staff\",\"source\":\"class\",\"body\":\"human\"},{\"name\":\"Guide\",\"tool\":\"Compass\",\"material\":\"Map\",\"source\":\"background\"},{\"name\":\"Baker\",\"source\":\"nowhere\"}]}";
    static readonly string InvJson = "[{\"name\":\"Iron\",\"quantity\":2},{\"name\":\"Iron\",\"quantity\":1,\"broken\":true},{\"name\":\"Iron\",\"quantity\":1,\"holder\":\"Alice\"},{\"name\":\"Compass\",\"quantity\":1,\"condition\":1},{\"name\":\"Map\",\"quantity\":1,\"condition\":0}]";
    static readonly string ActorBuildJson = "{\"fields\":{\"body\":\"human\",\"driver\":\"will\",\"attainments\":\"m1\"},\"skills\":{\"career1\":\"trained\",\"career3\":\"untrained\",\"career2\":\"expert\"}}";
    static readonly string ElfBuildJson = "{\"fields\":{\"body\":\"elf\",\"driver\":\"will\",\"attainments\":\"m1,m2\"},\"skills\":{\"career1\":\"trained\",\"career2\":\"trained\",\"career3\":\"trained\"}}";
    static readonly string ElfInvJson = "[{\"name\":\"Iron\",\"quantity\":1},{\"name\":\"Staff\",\"quantity\":1},{\"name\":\"Compass\",\"quantity\":1}]";

    static JsonObject O(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonArray A(string json) => JsonNode.Parse(json)!.AsArray();
    static JsonObject Clone(JsonObject o) => O(o.ToJsonString());
    static bool Matches(string expected, JsonNode? actual) => JsonNode.Parse(expected)!.ToJsonString() == actual!.ToJsonString();
    static string Ser(JsonNode? n) => n is null ? "null" : n.ToJsonString();

    static JsonObject Show(TrainingEligibility r)
    {
        var locked = new JsonArray(r.Locked.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
        return new JsonObject {
            ["traits"] = r.Traits,
            ["locked"] = locked,
            ["careers"] = r.Careers,
            ["allows"] = new JsonArray(),
            ["guidance"] = new JsonArray(),
        };
    }

    [Fact]
    public void Available_training_eligibility_allows_and_guidance_match_golden()
    {
        var rules = O(RulesJson);
        var inv = A(InvJson);
        var baseBuild = O("{\"fields\":{\"body\":\"Rook\",\"driver\":\"will\",\"attainments\":\"\"},\"skills\":{}}");
        var actorBuild = O(ActorBuildJson);
        var elfBuild = O(ElfBuildJson);
        var elfInv = A(ElfInvJson);

        var baseRes = TrainingCore.AvailableTraining(rules, baseBuild, inv);
        var baseShown = Show(baseRes);
        Assert.True(Matches(BaseExpected, baseShown), "base: " + Ser(baseShown));
        Assert.True(Matches(ActorExpected, Show(TrainingCore.AvailableTraining(rules, actorBuild, inv))), "actor");
        Assert.True(Matches(ElfExpected, Show(TrainingCore.AvailableTraining(rules, elfBuild, elfInv))), "elf");
        var lockedRules = Clone(rules);
        lockedRules["start"] = A("[\"m1\"]");
        Assert.True(Matches(LockedFlagsExpected, Show(TrainingCore.AvailableTraining(lockedRules, baseBuild, inv))), "lockedFlags");

        var ops = A("[{\"field\":\"attainments\",\"to\":\"m1\"},{\"field\":\"Thành tựu\",\"to\":\"m1\"},{\"field\":\"attainments\",\"to\":\"m1,m3\"},{\"field\":\"attainments\",\"to\":\"m3\"},{\"field\":\"fields\",\"to\":\"x\"},{\"field\":\"attainments\",\"to\":\"m2\"},{\"skill\":\"Smith\",\"tier\":\"trained\"},{\"skill\":\"career1\",\"tier\":\"untrained\"},{\"skill\":\"Guide\",\"tier\":\"Đã học\"},{\"skill\":\"Mage\",\"tier\":\"trained\"},{\"skill\":\"Other\",\"tier\":\"x\"},{\"op\":\"add\",\"amount\":1}]");
        var allows = new JsonArray(ops.OfType<JsonObject>().Select(op => (JsonNode?)JsonValue.Create(baseRes.Allows(op))).ToArray());
        Assert.True(Matches(OpsExpected, allows), "ops: " + Ser(allows));
        var msgs1 = new[] { "I swing my sword", "I try to learn shield", "nothing", "SWORD and SHIELD", "" };
        var guidance = new JsonArray(msgs1.Select(m => (JsonNode?)baseRes.Guidance(m)).ToArray());
        Assert.True(Matches(GuidanceExpected, guidance), "guidance: " + Ser(guidance));

        var edge1 = TrainingCore.AvailableTraining(O("{\"sources\":[],\"body\":\"b\",\"driver\":\"d\"}"), new JsonObject(), new JsonArray());
        var edgeJobsRules = O("{\"sources\":[],\"jobs\":[{\"name\":\"Bare\"}]}");
        var edgeRes = TrainingCore.AvailableTraining(edgeJobsRules, new JsonObject(), new JsonArray());
        var edge2 = new JsonArray(edgeRes.Careers.OfType<JsonObject>().Select(c => (JsonNode?)new JsonObject {
            ["id"] = c["id"]!.GetValue<string>(), ["unlocked"] = c["unlocked"]!.GetValue<bool>(),
            ["trained"] = c["trained"]!.GetValue<bool>(), ["supplied"] = c["supplied"]!.GetValue<bool>(),
            ["allows"] = new JsonArray(edgeRes.Allows(O("{\"skill\":\"Bare\",\"tier\":\"trained\"}"))),
        }).ToArray());
        var edge = new JsonArray(edge1.Traits, edge2);
        Assert.True(Matches(EdgeExpected, edge), "edge");

        var resActual = TrainingCore.AvailableTraining(rules, actorBuild, inv);
        var actorOps = A("[{\"field\":\"attainments\",\"to\":\"m3\"},{\"field\":\"attainments\",\"to\":\"m1,m3\"},{\"field\":\"attainments\",\"to\":\"m1,m2\"},{\"skill\":\"Smith\",\"tier\":\"trained\"},{\"skill\":\"Guide\",\"tier\":\"Đã học\"},{\"skill\":\"Guide\",\"tier\":\"untrained\"}]");
        var actorAllows = new JsonArray(actorOps.OfType<JsonObject>().Select(op => (JsonNode?)JsonValue.Create(resActual.Allows(op))).ToArray());
        Assert.True(Matches(ActorOpsExpected, actorAllows), "actorOps: " + Ser(actorAllows));
        var actorMsgs = new[] { "I swing my sword", "Mana and shield", "nothing" };
        var actorGuidance = new JsonArray(actorMsgs.Select(m => (JsonNode?)resActual.Guidance(m)).ToArray());
        Assert.True(Matches(ActorGuidanceExpected, actorGuidance), "actorGuidance: " + Ser(actorGuidance));

        var acqRules = Clone(rules);
        acqRules["start"] = new JsonArray();
        var acqRes = TrainingCore.AvailableTraining(acqRules, actorBuild, inv);
        var acqAllows = new JsonArray(
            acqRes.Allows(O("{\"field\":\"attainments\",\"to\":\"m1\"}")),
            acqRes.Allows(O("{\"field\":\"attainments\",\"to\":\"\"}")),
            acqRes.Allows(O("{\"skill\":\"Mage\",\"tier\":\"trained\"}")));
        Assert.True(Matches(AcqExpected, acqAllows), "acq: " + Ser(acqAllows));
    }
}
