using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class MarinaraClassTreeCoreTests
{
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static readonly JsonObject Catalog = O("""
    {"classes":{
      "warrior":{"label":"Warrior","archetype":"fighter","skills":[{"id":"slash","label":"Slash"},{"id":"guard","label":"Guard","trait":true}]},
      "mage":{"label":"Mage","archetype":"caster","skills":[{"id":"fire","label":"Fire"},{"id":"ward","label":"Ward","trait":true}]},
      "witch":{"label":"Witch","archetype":"caster","skills":[{"id":"rot","label":"Rot"}]}
    }}
    """);

    [Fact]
    public void Primary_lock_class_switch_carried_and_refusals()
    {
        var created = MarinaraClassTreeCore.ChangeClassTree(null, O("""{"primary":"warrior","chatId":"chat-1"}"""), Catalog);
        Assert.Null(created["refusal"]?.GetValue<string>());
        Assert.Equal("warrior", created["progression"]!["activeClass"]!.GetValue<string>());
        var locked = MarinaraClassTreeCore.ChangeClassTree(
            O("""{"primary":"warrior","activeClass":"warrior","level":2,"xp":10,"classLevels":{"warrior":1}}"""),
            O("""{"primary":"mage"}"""), Catalog);
        Assert.Equal("Their main tree is set once they have gained experience in it.", locked["refusal"]!.GetValue<string>());
        var missing = MarinaraClassTreeCore.ChangeClassTree(null, O("""{"classId":"mage"}"""), Catalog);
        Assert.Contains("no MRPG class yet", missing["refusal"]!.GetValue<string>());
        var fallen = MarinaraClassTreeCore.ChangeClassTree(O("""{"fallen":true}"""), O("""{}"""), Catalog);
        Assert.Equal("This party member has fallen.", fallen["refusal"]!.GetValue<string>());
        var switched = MarinaraClassTreeCore.ChangeClassTree(
            O("""{"primary":"warrior","activeClass":"warrior","level":1,"xp":0,"classLevels":{"warrior":1,"witch":2},"carried":["rot","slash"],"equipment":{"hand":"sword"}}"""),
            O("""{"classId":"mage","carried":["rot","fire","guard"],"equipment":{"hand":"staff"}}"""), Catalog);
        Assert.Null(switched["refusal"]?.GetValue<string>());
        Assert.Equal("mage", switched["progression"]!["activeClass"]!.GetValue<string>());
        Assert.Equal("""["rot"]""", switched["progression"]!["carried"]!.ToJsonString());
        Assert.Equal("staff", switched["progression"]!["equipment"]!["hand"]!.GetValue<string>());
        Assert.Contains("Slash", switched["dropped"]!.AsArray().Select(n => n!.GetValue<string>()));
        var companions = MarinaraClassTreeCore.ChangeClassTree(
            O("""{"primary":"mage","activeClass":"mage","classLevels":{"mage":1},"companions":["wolf"],"activeState":"combat"}"""),
            O("""{"activeCompanion":"wolf"}"""), Catalog);
        Assert.Equal("Companions are swapped outside battle.", companions["refusal"]!.GetValue<string>());
    }
}
