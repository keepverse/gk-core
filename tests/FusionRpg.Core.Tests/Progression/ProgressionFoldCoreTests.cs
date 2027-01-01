using System.Text.Json.Nodes;
using FusionRpg.Core.Progression;
using Xunit;

namespace FusionRpg.Core.Tests.Progression;

public class ProgressionFoldCoreTests
{
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static JsonArray A(string raw) => (JsonArray)JsonNode.Parse(raw)!;

    [Fact]
    public void Structured_fold_awards_practice_thresholds_careers_achievements_and_rewards()
    {
        var config = O("""
        {"practice":[{"trackId":"job1","source":"check","amount":2}],
         "thresholds":[{"trackId":"job1","at":4,"toTier":"expert","careerId":"c1"}],
         "careers":[{"id":"c1","jobId":"job1","skillId":"job1","toTier":"expert"}],
         "achievements":[
           {"id":"a-event","when":{"kind":"event","ref":"e1"},"reward":{"currency":{"unit":"gp","amount":2},"items":[{"ref":"item:x","count":1}],"attainmentId":"at1"}},
           {"id":"a-skill","when":{"kind":"skill","ref":"job1","value":"5"},"requires":{"events":["e1"]}}
         ],
         "autoAdvance":true}
        """);
        var meta = O("""{"appliedEventIds":["old"],"daily":{"0:job1:check":1},"unlocked":{"threshold:job1:2":true},"manualAdjustmentPreserved":["m1"],"progress":{"job1":1}}""");
        var events = A("""
        [
          {"eventId":"e1","trackId":"job1","source":"check","amount":3,"atMinute":10,"turnRef":"t1","outcome":"success"},
          {"eventId":"e1","trackId":"job1","source":"check","amount":3,"atMinute":10,"turnRef":"t1"},
          {"eventId":"e2","trackId":"job1","source":"check","amount":2,"atMinute":20,"turnRef":"t2"},
          {"eventId":"e3","trackId":"job1","source":"downtime","amount":-1,"atMinute":30,"turnRef":"t3"},
          {"eventId":"m2","trackId":"other","source":"check","amount":9,"atMinute":40,"turnRef":"t4"}
        ]
        """);
        var result = ProgressionFoldCore.Fold(config, events, meta, O("""{"v":1,"fields":{"job1":"2"}}"""),
            A("""["e1"]"""), O("""{"attainments":["at1"],"events":["e1"],"facts":[{"id":"f1"}]}"""),
            "t4:0", 50, A("""["other"]"""), O("""{"messageId":"m1","swipeIndex":0}"""));
        Assert.True(result["changed"]!.GetValue<bool>());
        Assert.Equal(6, result["live"]!["progress"]!["job1"]!.GetValue<double>());
        Assert.Contains("e1", result["applied"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal(2, result["skipped"]!.AsArray().Count);
        Assert.Contains("threshold:job1:4", result["thresholds"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Contains("c1", result["careerUnlocks"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Contains("a-event", result["unlocked"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Contains("a-skill", result["unlocked"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Single(result["rewards"]!.AsArray());
        Assert.Contains(result["events"]!.AsArray().OfType<JsonObject>(), e => e["kind"]!.GetValue<string>() == "progress.threshold_reached");
        Assert.Contains(result["events"]!.AsArray().OfType<JsonObject>(), e => e["kind"]!.GetValue<string>() == "achievement.unlocked");
        Assert.Equal(6, result["meta"]!["progress"]!["job1"]!.GetValue<double>());
        Assert.Equal(true, result["meta"]!["dirty"]!.GetValue<bool>());
    }
}
