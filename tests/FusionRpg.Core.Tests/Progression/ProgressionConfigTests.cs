using System.Text.Json.Nodes;
using FusionRpg.Core.Progression;
using Xunit;

namespace FusionRpg.Core.Tests.Progression;

public class ProgressionConfigTests
{
    static readonly string[] RawConfigs = new[]
    {
        "null",
        "null",
        "5",
        "\"x\"",
        "[]",
        "{}",
        "{\"practice\":[{\"trackId\":\"  Blade  \",\"source\":\"check\",\"amount\":2,\"on\":\"success\",\"perDayMax\":3,\"match\":\" action:strike \"},{\"trackId\":\"blade\",\"source\":\"bad\",\"amount\":2},{\"trackId\":\"blade\",\"source\":\"fight\",\"amount\":0},{\"trackId\":\"blade\",\"source\":\"fight\",\"amount\":5,\"on\":\"sometimes\",\"perDayMax\":null},{\"trackId\":\"blade\",\"source\":\"action\",\"amount\":1,\"perDayMax\":0},{\"trackId\":\"\",\"source\":\"check\",\"amount\":1},{\"trackId\":\"blade\",\"source\":\"downtime\",\"amount\":3,\"match\":\"\"},{\"trackId\":\"blade\",\"source\":\"challenge\",\"amount\":4,\"perDayMax\":99}],\"careers\":[{\"id\":\" career1 \",\"labelKey\":\"k1\",\"jobId\":\"job1\",\"skillId\":\"s1\",\"toTier\":\"expert\",\"practiceAmount\":3,\"requires\":{\"trackId\":\"blade\",\"minProgress\":2,\"facts\":[{\"id\":\"f1\",\"source\":\"story\",\"holderId\":\"h\"},{\"id\":\"f2\",\"source\":\"bad\",\"holderId\":\"\"},{\"id\":\"\"}],\"obligations\":[{\"id\":\"o1\",\"kind\":\"bond\",\"status\":\"open\",\"partyInvolved\":true},{\"id\":\"\",\"status\":\"weird\",\"partyInvolved\":false},{\"partyInvolved\":true}],\"reputation\":[{\"npcId\":\"n1\",\"min\":-2.9,\"max\":4.1},{\"npcId\":\"\",\"min\":\"x\",\"max\":1.9},{}],\"presence\":[\" a \",\"b\",\"a\",\"bad[x]\",\"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\"],\"contracts\":[{\"kind\":\"deliver\",\"status\":\"open\",\"count\":2},{\"count\":0}],\"body\":[{\"figureId\":\"f\",\"partId\":\"p\",\"statuses\":[\"wounded\",\"wounded\",\"x[y]\"]},{}],\"items\":[{\"ref\":\"item:1\",\"count\":2},{\"ref\":\"\",\"count\":2},{\"ref\":\"x\",\"count\":1000000}],\"achievements\":[\"ach1\",\"ach1\",\" ach2 \"],\"events\":[\" ev1 \",\"\"]},\"training\":{\"minutes\":30,\"currency\":{\"unit\":\"cp\",\"amount\":15},\"items\":[{\"ref\":\"item:1\",\"count\":2},{\"ref\":\"\",\"count\":1}],\"teacherId\":\"t1\",\"hours\":{\"fromHour\":8,\"toHour\":0}},\"tiers\":[{\"id\":\"tier_1\",\"labelKey\":\"tk1\",\"toTier\":\"trained\",\"jobId\":\"job2\",\"skillId\":\"s2\",\"practiceAmount\":1,\"requires\":{\"presence\":[\"x\"]},\"training\":{\"minutes\":10}},{\"id\":\"bad tier\"},{\"id\":\"\"},{\"id\":\"tier_1\"}]},{\"id\":\"career2\",\"tiers\":[{\"id\":\"A-1:b\"}]},{\"id\":\"\"},{\"id\":\"career3\",\"requires\":{\"presence\":null,\"items\":\"notarray\",\"reputation\":[{\"npcId\":\"x\"},{}],\"facts\":\"bad\"},\"training\":{\"minutes\":100001}},{\"id\":\"career4\",\"training\":{\"minutes\":-1}},{\"id\":\"career5\",\"practiceAmount\":null}],\"achievements\":[{\"id\":\"a1\",\"labelKey\":\"ak1\",\"hidden\":true,\"when\":{\"kind\":\"skill\",\"ref\":\"s1\",\"value\":\"trained\"},\"requires\":{\"presence\":[\"x\"]},\"reward\":{\"items\":[{\"ref\":\"x\",\"count\":2},{\"ref\":\"\",\"count\":1}],\"currency\":{\"unit\":\"gp\",\"amount\":10},\"attainmentId\":\"attain1\"}},{\"id\":\"a2\",\"when\":{\"kind\":\"bad\",\"ref\":\"x\"}},{\"id\":\"a3\",\"when\":{\"kind\":\"event\",\"ref\":\"e1\",\"value\":\"\"},\"hidden\":\"true\",\"reward\":{\"items\":[],\"currency\":{\"unit\":\"\",\"amount\":1},\"attainmentId\":\"bad[\"}},{\"id\":\"\",\"when\":{\"kind\":\"event\",\"ref\":\"e\"}},{\"id\":\"a4\",\"when\":null},{\"id\":\"a5\",\"when\":{\"kind\":\"attainment\",\"ref\":\"at1\",\"value\":\" long \"},\"labelKey\":\"k\"}],\"thresholds\":[{\"trackId\":\"blade\",\"at\":2,\"label\":\"lbl\",\"toTier\":\"expert\",\"careerId\":\"c1\"},{\"trackId\":\"blade\",\"at\":0},{\"trackId\":\"\",\"at\":1}],\"autoAdvance\":false}",
        "{\"autoAdvance\":\"yes\",\"practice\":\"bad\",\"careers\":[],\"achievements\":[],\"thresholds\":[]}",
        "{\"autoAdvance\":true}",
    };
    static readonly string[] ExpectedConfigs = new[]
    {
        "{}",
        "{}",
        "{}",
        "{}",
        "{}",
        "{}",
        "{\"practice\":[{\"trackId\":\"Blade\",\"source\":\"check\",\"amount\":2,\"on\":\"success\",\"perDayMax\":3,\"match\":\"action:strike\"},{\"trackId\":\"blade\",\"source\":\"downtime\",\"amount\":3},{\"trackId\":\"blade\",\"source\":\"challenge\",\"amount\":4,\"perDayMax\":99}],\"careers\":[{\"id\":\"career1\",\"labelKey\":\"k1\",\"jobId\":\"job1\",\"skillId\":\"s1\",\"toTier\":\"expert\",\"practiceAmount\":3,\"requires\":{\"trackId\":\"blade\",\"minProgress\":2,\"facts\":[{\"id\":\"f1\",\"source\":\"story\",\"holderId\":\"h\"},{\"id\":\"f2\"}],\"obligations\":[{\"id\":\"o1\",\"kind\":\"bond\",\"status\":\"open\",\"partyInvolved\":true},{\"partyInvolved\":true}],\"reputation\":[{\"npcId\":\"n1\",\"min\":-2,\"max\":4},{\"max\":1}],\"presence\":[\"a\",\"b\"],\"contracts\":[{\"kind\":\"deliver\",\"status\":\"open\",\"count\":2}],\"body\":[{\"figureId\":\"f\",\"partId\":\"p\",\"statuses\":[\"wounded\"]}],\"items\":[{\"ref\":\"item:1\",\"count\":2}],\"achievements\":[\"ach1\",\"ach2\"],\"events\":[\"ev1\"]},\"training\":{\"minutes\":30,\"currency\":{\"unit\":\"cp\",\"amount\":15},\"items\":[{\"ref\":\"item:1\",\"count\":2}],\"teacherId\":\"t1\",\"hours\":{\"fromHour\":8,\"toHour\":0}},\"tiers\":[{\"id\":\"tier_1\",\"labelKey\":\"tk1\",\"toTier\":\"trained\",\"jobId\":\"job2\",\"skillId\":\"s2\",\"practiceAmount\":1,\"requires\":{\"presence\":[\"x\"]},\"training\":{\"minutes\":10}},{\"id\":\"tier_1\"}]},{\"id\":\"career2\",\"tiers\":[{\"id\":\"A-1:b\"}]},{\"id\":\"career3\",\"requires\":{\"reputation\":[{\"npcId\":\"x\"}]}},{\"id\":\"career4\"},{\"id\":\"career5\"}],\"achievements\":[{\"id\":\"a1\",\"when\":{\"kind\":\"skill\",\"ref\":\"s1\",\"value\":\"trained\"},\"labelKey\":\"ak1\",\"hidden\":true,\"requires\":{\"presence\":[\"x\"]},\"reward\":{\"items\":[{\"ref\":\"x\",\"count\":2}],\"currency\":{\"unit\":\"gp\",\"amount\":10},\"attainmentId\":\"attain1\"}},{\"id\":\"a3\",\"when\":{\"kind\":\"event\",\"ref\":\"e1\"}},{\"id\":\"a5\",\"when\":{\"kind\":\"attainment\",\"ref\":\"at1\",\"value\":\"long\"},\"labelKey\":\"k\"}],\"thresholds\":[{\"trackId\":\"blade\",\"at\":2,\"label\":\"lbl\",\"toTier\":\"expert\",\"careerId\":\"c1\"}],\"autoAdvance\":false}",
        "{}",
        "{\"autoAdvance\":true}",
    };
    static readonly string[] RawIssueRaws = new[]
    {
        "null",
        "null",
        "5",
        "[]",
        "{}",
        "{\"autoAdvance\":\"yes\"}",
        "{\"practice\":\"bad\"}",
        "{\"practice\":[5,{\"trackId\":\"\",\"source\":\"bad\",\"amount\":0,\"on\":\"bad\",\"perDayMax\":0},{\"trackId\":\"Missing Skill\",\"source\":\"check\",\"amount\":1,\"on\":\"any\",\"perDayMax\":2},{\"trackId\":\"Blade\",\"source\":\"check\",\"amount\":99}]}",
        "{\"careers\":\"bad\"}",
        "{\"careers\":[5,{\"id\":\"\",\"skillId\":\"\",\"jobId\":1,\"practiceAmount\":0,\"requires\":5,\"tiers\":\"bad\",\"training\":\"bad\"}]}",
        "{\"careers\":[{\"id\":\"c1\",\"requires\":{\"trackId\":\"\",\"minProgress\":10000,\"facts\":\"bad\",\"obligations\":1,\"reputation\":{},\"presence\":2,\"contracts\":null,\"body\":\"x\",\"items\":[{\"ref\":\"\",\"count\":0}],\"achievements\":3,\"events\":[5,\"\",\"x\"]}}]}",
        "{\"careers\":[{\"id\":\"c1\",\"tiers\":[5,{\"id\":\"\",\"practiceAmount\":0,\"requires\":[],\"training\":5},{\"id\":\"T\",\"training\":{\"minutes\":1}},{\"id\":\"t\",\"training\":{\"minutes\":-1,\"currency\":{\"unit\":\"\",\"amount\":0},\"items\":\"bad\",\"hours\":{\"fromHour\":25,\"toHour\":0}}},{\"id\":\"t2\",\"training\":{\"minutes\":5,\"items\":[{\"ref\":\"\",\"count\":1},{\"ref\":\"x[y]\",\"count\":1},{\"ref\":\"ok\",\"count\":0}],\"teacherId\":\" \"}}]}]}",
        "{\"careers\":[{\"id\":\"c1\",\"training\":{\"minutes\":0,\"currency\":{\"unit\":\"cp\",\"amount\":0},\"items\":[{\"ref\":\"ok\",\"count\":1}],\"hours\":{\"fromHour\":0,\"toHour\":24}}}]}",
        "{\"careers\":[{\"id\":\"c1\",\"training\":{\"minutes\":1,\"currency\":5,\"items\":[{\"ref\":\"x[y]\",\"count\":1},{\"ref\":\"bad\\u0001\",\"count\":1}],\"teacherId\":5,\"hours\":{\"fromHour\":0}}}]}",
        "{\"careers\":[{\"id\":\"c1\",\"training\":{\"minutes\":1,\"items\":5,\"hours\":5}}]}",
        "{\"achievements\":\"bad\"}",
        "{\"achievements\":[5,{\"id\":\"\",\"when\":{\"kind\":\"bad\",\"ref\":\"\"},\"requires\":\"x\",\"reward\":5},{\"id\":\"a\",\"when\":{\"kind\":\"event\",\"ref\":\"\"},\"reward\":{\"items\":\"x\"}},{\"id\":\"b\",\"when\":{\"kind\":\"skill\",\"ref\":\"x\"},\"reward\":{\"items\":[{\"ref\":\"\",\"count\":0}],\"currency\":{\"unit\":\"\",\"amount\":0},\"attainmentId\":\"\"}},{\"id\":\"c\",\"when\":{\"kind\":\"skill\",\"ref\":\"x\"},\"reward\":{\"currency\":5,\"attainmentId\":\"   \"}}]}",
        "{\"thresholds\":\"bad\"}",
        "{\"thresholds\":[5,{\"trackId\":\"\",\"at\":0,\"toTier\":\"\",\"careerId\":\"\"},{\"trackId\":\"Unknown\",\"at\":5,\"toTier\":\"x\",\"careerId\":\"c\"},{\"trackId\":\"Blade\",\"at\":1}]}",
    };
    static readonly string[] RawIssueWithSkills = new[]
    {
        "{\"practice\":\"bad\"}",
        "{\"practice\":[5,{\"trackId\":\"\",\"source\":\"bad\",\"amount\":0,\"on\":\"bad\",\"perDayMax\":0},{\"trackId\":\"Missing Skill\",\"source\":\"check\",\"amount\":1,\"on\":\"any\",\"perDayMax\":2},{\"trackId\":\"Blade\",\"source\":\"check\",\"amount\":99}]}",
        "{\"careers\":\"bad\"}",
        "{\"careers\":[5,{\"id\":\"\",\"skillId\":\"\",\"jobId\":1,\"practiceAmount\":0,\"requires\":5,\"tiers\":\"bad\",\"training\":\"bad\"}]}",
        "{\"careers\":[{\"id\":\"c1\",\"requires\":{\"trackId\":\"\",\"minProgress\":10000,\"facts\":\"bad\",\"obligations\":1,\"reputation\":{},\"presence\":2,\"contracts\":null,\"body\":\"x\",\"items\":[{\"ref\":\"\",\"count\":0}],\"achievements\":3,\"events\":[5,\"\",\"x\"]}}]}",
        "{\"careers\":[{\"id\":\"c1\",\"tiers\":[5,{\"id\":\"\",\"practiceAmount\":0,\"requires\":[],\"training\":5},{\"id\":\"T\",\"training\":{\"minutes\":1}},{\"id\":\"t\",\"training\":{\"minutes\":-1,\"currency\":{\"unit\":\"\",\"amount\":0},\"items\":\"bad\",\"hours\":{\"fromHour\":25,\"toHour\":0}}},{\"id\":\"t2\",\"training\":{\"minutes\":5,\"items\":[{\"ref\":\"\",\"count\":1},{\"ref\":\"x[y]\",\"count\":1},{\"ref\":\"ok\",\"count\":0}],\"teacherId\":\" \"}}]}]}",
        "{\"careers\":[{\"id\":\"c1\",\"training\":{\"minutes\":0,\"currency\":{\"unit\":\"cp\",\"amount\":0},\"items\":[{\"ref\":\"ok\",\"count\":1}],\"hours\":{\"fromHour\":0,\"toHour\":24}}}]}",
        "{\"careers\":[{\"id\":\"c1\",\"training\":{\"minutes\":1,\"currency\":5,\"items\":[{\"ref\":\"x[y]\",\"count\":1},{\"ref\":\"bad\\u0001\",\"count\":1}],\"teacherId\":5,\"hours\":{\"fromHour\":0}}}]}",
        "{\"careers\":[{\"id\":\"c1\",\"training\":{\"minutes\":1,\"items\":5,\"hours\":5}}]}",
        "{\"achievements\":\"bad\"}",
        "{\"achievements\":[5,{\"id\":\"\",\"when\":{\"kind\":\"bad\",\"ref\":\"\"},\"requires\":\"x\",\"reward\":5},{\"id\":\"a\",\"when\":{\"kind\":\"event\",\"ref\":\"\"},\"reward\":{\"items\":\"x\"}},{\"id\":\"b\",\"when\":{\"kind\":\"skill\",\"ref\":\"x\"},\"reward\":{\"items\":[{\"ref\":\"\",\"count\":0}],\"currency\":{\"unit\":\"\",\"amount\":0},\"attainmentId\":\"\"}},{\"id\":\"c\",\"when\":{\"kind\":\"skill\",\"ref\":\"x\"},\"reward\":{\"currency\":5,\"attainmentId\":\"   \"}}]}",
        "{\"thresholds\":\"bad\"}",
        "{\"thresholds\":[5,{\"trackId\":\"\",\"at\":0,\"toTier\":\"\",\"careerId\":\"\"},{\"trackId\":\"Unknown\",\"at\":5,\"toTier\":\"x\",\"careerId\":\"c\"},{\"trackId\":\"Blade\",\"at\":1}]}",
    };
    static readonly string[] ExpectedIssues = new[]
    {
        "[]",
        "[]",
        "[\"progression must be an object\"]",
        "[\"progression must be an object\"]",
        "[]",
        "[\"progression.autoAdvance must be boolean\"]",
        "[\"progression.practice must be an array\"]",
        "[\"progression.practice[0] must be an object\",\"progression.practice[1].trackId is required\",\"progression.practice[1].source is invalid\",\"progression.practice[1].amount must be an integer 1..99\",\"progression.practice[1].on is invalid\",\"progression.practice[1].perDayMax must be a positive integer\"]",
        "[\"progression.careers must be an array\"]",
        "[\"progression.careers[0] must be an object\",\"progression.careers[1].id is required\",\"progression.careers[1].skillId must be a string\",\"progression.careers[1].jobId must be a string\",\"progression.careers[1].practiceAmount must be an integer 1..99\",\"progression.careers[1].requires must be an object\",\"progression.careers[1].tiers must be an array\",\"progression.careers[1].training must be an object\"]",
        "[\"progression.careers[0].requires.trackId must be a string\",\"progression.careers[0].requires.minProgress must be an integer 0..9999\",\"progression.careers[0].requires.facts must be an array\",\"progression.careers[0].requires.obligations must be an array\",\"progression.careers[0].requires.reputation must be an array\",\"progression.careers[0].requires.presence must be an array\",\"progression.careers[0].requires.contracts must be an array\",\"progression.careers[0].requires.body must be an array\",\"progression.careers[0].requires.achievements must be an array\",\"progression.careers[0].requires.items[0] needs ref and positive count\",\"progression.careers[0].requires.events[0] must be a non-empty string\",\"progression.careers[0].requires.events[1] must be a non-empty string\"]",
        "[\"progression.careers[0].tiers[0] must be an object\",\"progression.careers[0].tiers[1].id is required\",\"progression.careers[0].tiers[1].practiceAmount must be an integer 1..99\",\"progression.careers[0].tiers[1].training must be an object\",\"progression.careers[0].tiers[1].requires must be an object\",\"progression.careers[0].tiers[3].id is duplicated\",\"progression.careers[0].tiers[3].training.minutes must be a non-negative integer\",\"progression.careers[0].tiers[3].training.currency needs unit and positive integer amount\",\"progression.careers[0].tiers[3].training.items must be an array\",\"progression.careers[0].tiers[3].training.hours must be 0..24\"]",
        "[\"progression.careers[0].training.currency needs unit and positive integer amount\"]",
        "[\"progression.careers[0].training.currency needs unit and positive integer amount\",\"progression.careers[0].training.items[0] needs ref and positive integer count\",\"progression.careers[0].training.items[1] needs ref and positive integer count\",\"progression.careers[0].training.teacherId must be a string\",\"progression.careers[0].training.hours must be 0..24\"]",
        "[\"progression.careers[0].training.items must be an array\",\"progression.careers[0].training.hours must be 0..24\"]",
        "[\"progression.achievements must be an array\"]",
        "[\"progression.achievements[0] needs when\",\"progression.achievements[1].id is required\",\"progression.achievements[1].when.kind is invalid\",\"progression.achievements[1].when.ref is required\",\"progression.achievements[1].requires must be an object\",\"progression.achievements[1].reward must be an object\",\"progression.achievements[2].when.ref is required\",\"progression.achievements[2].reward.items must be an array\",\"progression.achievements[3].reward.items[0] needs ref and positive count\",\"progression.achievements[3].reward.currency needs unit and positive integer amount\",\"progression.achievements[3].reward.attainmentId must be a string\",\"progression.achievements[4].reward.currency needs unit and positive integer amount\",\"progression.achievements[4].reward.attainmentId must be a string\"]",
        "[\"progression.thresholds must be an array\"]",
        "[\"progression.thresholds[0] must be an object\",\"progression.thresholds[1].trackId is required\",\"progression.thresholds[1].at must be an integer 1..99\",\"progression.thresholds[1].toTier must be a non-empty string\",\"progression.thresholds[1].careerId must be a non-empty string\"]",
        "[\"progression.practice must be an array\"]",
        "[\"progression.practice[0] must be an object\",\"progression.practice[1].trackId is required\",\"progression.practice[1].source is invalid\",\"progression.practice[1].amount must be an integer 1..99\",\"progression.practice[1].on is invalid\",\"progression.practice[1].perDayMax must be a positive integer\",\"progression.practice[2].trackId names unknown skill Missing Skill\"]",
        "[\"progression.careers must be an array\"]",
        "[\"progression.careers[0] must be an object\",\"progression.careers[1].id is required\",\"progression.careers[1].skillId must be a string\",\"progression.careers[1].jobId must be a string\",\"progression.careers[1].practiceAmount must be an integer 1..99\",\"progression.careers[1].requires must be an object\",\"progression.careers[1].tiers must be an array\",\"progression.careers[1].training must be an object\"]",
        "[\"progression.careers[0].requires.trackId must be a string\",\"progression.careers[0].requires.minProgress must be an integer 0..9999\",\"progression.careers[0].requires.facts must be an array\",\"progression.careers[0].requires.obligations must be an array\",\"progression.careers[0].requires.reputation must be an array\",\"progression.careers[0].requires.presence must be an array\",\"progression.careers[0].requires.contracts must be an array\",\"progression.careers[0].requires.body must be an array\",\"progression.careers[0].requires.achievements must be an array\",\"progression.careers[0].requires.items[0] needs ref and positive count\",\"progression.careers[0].requires.events[0] must be a non-empty string\",\"progression.careers[0].requires.events[1] must be a non-empty string\"]",
        "[\"progression.careers[0].tiers[0] must be an object\",\"progression.careers[0].tiers[1].id is required\",\"progression.careers[0].tiers[1].practiceAmount must be an integer 1..99\",\"progression.careers[0].tiers[1].training must be an object\",\"progression.careers[0].tiers[1].requires must be an object\",\"progression.careers[0].tiers[3].id is duplicated\",\"progression.careers[0].tiers[3].training.minutes must be a non-negative integer\",\"progression.careers[0].tiers[3].training.currency needs unit and positive integer amount\",\"progression.careers[0].tiers[3].training.items must be an array\",\"progression.careers[0].tiers[3].training.hours must be 0..24\"]",
        "[\"progression.careers[0].training.currency needs unit and positive integer amount\"]",
        "[\"progression.careers[0].training.currency needs unit and positive integer amount\",\"progression.careers[0].training.items[0] needs ref and positive integer count\",\"progression.careers[0].training.items[1] needs ref and positive integer count\",\"progression.careers[0].training.teacherId must be a string\",\"progression.careers[0].training.hours must be 0..24\"]",
        "[\"progression.careers[0].training.items must be an array\",\"progression.careers[0].training.hours must be 0..24\"]",
        "[\"progression.achievements must be an array\"]",
        "[\"progression.achievements[0] needs when\",\"progression.achievements[1].id is required\",\"progression.achievements[1].when.kind is invalid\",\"progression.achievements[1].when.ref is required\",\"progression.achievements[1].requires must be an object\",\"progression.achievements[1].reward must be an object\",\"progression.achievements[2].when.ref is required\",\"progression.achievements[2].reward.items must be an array\",\"progression.achievements[3].reward.items[0] needs ref and positive count\",\"progression.achievements[3].reward.currency needs unit and positive integer amount\",\"progression.achievements[3].reward.attainmentId must be a string\",\"progression.achievements[4].reward.currency needs unit and positive integer amount\",\"progression.achievements[4].reward.attainmentId must be a string\"]",
        "[\"progression.thresholds must be an array\"]",
        "[\"progression.thresholds[0] must be an object\",\"progression.thresholds[1].trackId is required\",\"progression.thresholds[1].at must be an integer 1..99\",\"progression.thresholds[1].toTier must be a non-empty string\",\"progression.thresholds[1].careerId must be a non-empty string\",\"progression.thresholds[2].trackId names unknown skill Unknown\"]",
    };

    static JsonNode? ParseOrNull(string raw) => raw == "null" ? null : JsonNode.Parse(raw);

    [Fact]
    public void ReadProgressionConfigMatchesSnapshot()
    {
        Assert.Equal(RawConfigs.Length, ExpectedConfigs.Length);
        for (var i = 0; i < RawConfigs.Length; i++)
        {
            var actual = ProgressionConfigCore.ReadProgressionConfig(ParseOrNull(RawConfigs[i]));
            var expected = JsonNode.Parse(ExpectedConfigs[i])!;
            Assert.True(JsonNode.DeepEquals(expected, actual), $"config[{i}]: expected {ExpectedConfigs[i]} actual {actual.ToJsonString()}");
        }
    }

    [Fact]
    public void ProgressionConfigIssuesMatchesSnapshot()
    {
        var expectedIndex = 0;
        foreach (var raw in RawIssueRaws)
        {
            var actual = ProgressionConfigCore.ProgressionConfigIssues(ParseOrNull(raw));
            var expected = JsonNode.Parse(ExpectedIssues[expectedIndex])!;
            Assert.True(JsonNode.DeepEquals(expected, new JsonArray(actual.Select(x => (JsonNode?)x).ToArray())),
                $"issues[{expectedIndex}]: expected {ExpectedIssues[expectedIndex]} actual {string.Join(" | ", actual)}");
            expectedIndex++;
        }
        foreach (var raw in RawIssueWithSkills)
        {
            var actual = ProgressionConfigCore.ProgressionConfigIssues(ParseOrNull(raw), new[] { " Blade ", "sk:2", "", "Đức" });
            var expected = JsonNode.Parse(ExpectedIssues[expectedIndex])!;
            Assert.True(JsonNode.DeepEquals(expected, new JsonArray(actual.Select(x => (JsonNode?)x).ToArray())),
                $"issues[{expectedIndex}]: expected {ExpectedIssues[expectedIndex]} actual {string.Join(" | ", actual)}");
            expectedIndex++;
        }
        Assert.Equal(ExpectedIssues.Length, expectedIndex);
    }
}
