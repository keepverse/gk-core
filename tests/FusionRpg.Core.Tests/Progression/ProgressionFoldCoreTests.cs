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
    [Fact]
    public void Requirements_cover_all_normalized_kinds_and_career_tiers_gate_one_stage_per_fold()
    {
        var config = O("""
        {"practice":[{"trackId":"job1","source":"check","amount":1}],
         "achievements":[
           {"id":"a-all","when":{"kind":"event","ref":"e1"},
            "requires":{
              "minProgress":3,"trackId":"job1",
              "facts":[{"id":"f1","source":"story","holderId":"pc"}],
              "obligations":[{"id":"o1","kind":"quest","status":"open","partyInvolved":true}],
              "reputation":[{"npcId":"npc:smith","min":2,"max":5}],
              "presence":["npc:smith"],
              "contracts":[{"kind":"delivery","status":"active","count":2}],
              "body":[{"figureId":"fig1","partId":"arm","statuses":["wounded","bandaged"]}],
              "items":[{"ref":"item:x","count":2}],
              "achievements":["pre"],
              "events":["e1"]
            }},
           {"id":"a-missing","when":{"kind":"event","ref":"e1"},"requires":{"minProgress":99,"trackId":"job1"}},
           {"id":"a-min","when":{"kind":"event","ref":"e1"},"requires":{"minProgress":3,"trackId":"job1"}},
           {"id":"a-fact","when":{"kind":"event","ref":"e1"},"requires":{"facts":[{"id":"f1","source":"story","holderId":"pc"}]}},
           {"id":"a-obligation","when":{"kind":"event","ref":"e1"},"requires":{"obligations":[{"id":"o1","kind":"quest","status":"open","partyInvolved":true}]}},
           {"id":"a-reputation","when":{"kind":"event","ref":"e1"},"requires":{"reputation":[{"npcId":"npc:smith","min":2,"max":5}]}},
           {"id":"a-presence","when":{"kind":"event","ref":"e1"},"requires":{"presence":["npc:smith"]}},
           {"id":"a-contracts","when":{"kind":"event","ref":"e1"},"requires":{"contracts":[{"kind":"delivery","status":"active","count":2}]}},
           {"id":"a-body","when":{"kind":"event","ref":"e1"},"requires":{"body":[{"figureId":"fig1","partId":"arm","statuses":["wounded","bandaged"]}]}},
           {"id":"a-items","when":{"kind":"event","ref":"e1"},"requires":{"items":[{"ref":"item:x","count":2}]}},
           {"id":"a-achievements","when":{"kind":"event","ref":"e1"},"requires":{"achievements":["pre"]}},
           {"id":"a-events","when":{"kind":"event","ref":"e1"},"requires":{"events":["e1"]}}
         ],
         "careers":[{"id":"c1","skillId":"job1","tiers":[
           {"id":"t1","skillId":"job1","requires":{"events":["e1"]}},
           {"id":"t2","skillId":"job1","requires":{"minProgress":3,"trackId":"job1"}}
         ]}]}
        """);
        var events = A("""[{"eventId":"e1","trackId":"job1","source":"check","amount":3,"atMinute":10,"turnRef":"t1","outcome":"success"}]""");
        var context = O("""
        {"attainments":[],"achievements":["pre"],
         "facts":[{"id":"f1","source":"story","holderId":"pc"}],
         "obligations":[{"id":"o1","kind":"quest","status":"open","fromId":"pc","toId":"npc:smith"}],
         "reputation":[{"npcId":"npc:smith","value":3}],
         "presence":["smith"],
         "contracts":[{"kind":"delivery","status":"active"},{"kind":"delivery","status":"active"}],
         "body":[{"figureId":"fig1","partId":"arm","statuses":["wounded","bandaged"]}],
         "items":[{"item":"item:x","quantity":1},{"name":"item:x","quantity":1},{"item":"item:y","quantity":5,"holder":"warehouse:1"}]}
        """);
        var first = ProgressionFoldCore.Fold(config, events, O("{}"), O("{}"), A("""["e1"]"""), context, "t1", 10);
        var unlockedSet = first["unlocked"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.True(unlockedSet.Contains("a-all"), string.Join(",", unlockedSet));
        Assert.DoesNotContain("a-missing", first["unlocked"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal("[\"c1:t1\"]", first["careerUnlocks"]!.ToJsonString());

        // Second fold unlocks only the next career tier (no same-fold chaining), with persisted meta progress.
        var second = ProgressionFoldCore.Fold(config, A("""[]"""), first["meta"] as JsonObject, O("{}"), A("""[]"""), context, "t2", 20);
        Assert.Equal("[\"c1:t2\"]", second["careerUnlocks"]!.ToJsonString());
    }

}
