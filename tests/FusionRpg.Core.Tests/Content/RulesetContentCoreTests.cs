using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class RulesetContentCoreTests
{
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static JsonNode N(string raw) => JsonNode.Parse(raw)!;

    [Fact]
    public void Definition_envelope_item_book_starting_gear_and_condition_helpers()
    {
        var def = O("""
        {"id":"local/dss-test","schemaVersion":1,"version":1,"name":"Test",
         "coverage":{"checks":true},"resolution":{"kind":"dice-sum"},
         "sheet":{"version":1,"abilities":[],"skills":[]},"gm":{},
         "items":{"currencies":[{"id":"coin","units":[{"id":"gp","label":"Gold","value":100,"one":"gold"}]}],
           "startingGear":[
             {"id":"kit1","label":"Kit One","lines":[
               {"item":"sword","count":2,"equip":true},
               {"oneOf":["potion","hidden"],"count":1},
               {"name":"Rope","count":2},
               {"coins":"gp","count":3}
             ],"choices":[{"id":"c1","label":"Weapon","options":[
               {"id":"opt1","label":"Sword option","lines":[{"item":"shield","count":1}]},
               {"id":"opt2","label":"Other","lines":[{"name":"Torch","count":3}]}
             ]}]},
             {"id":"kit2","label":"Kit Two","lines":[{"item":"ghost"}]},
             {"id":"kit3","label":"Kit Three","lines":[{"item":"hidden"}]}
           ]}}
        """);
        Assert.Empty(RulesetContentCore.ValidateDefinition(def));
        Assert.Contains(RulesetContentCore.ValidateDefinition(O("{}")).AsArray(), n => n!.GetValue<string>() == "definition.id is required");
        var env = RulesetContentCore.CreateSheetEnvelope(def, O("""{"abilities":{"a":1},"skills":{},"bonuses":{},"fields":{}}"""))!;
        Assert.Equal("""{"v":1,"build":{"abilities":{"a":1},"skills":{},"bonuses":{},"fields":{}}}""", env.ToJsonString());
        Assert.NotNull(RulesetContentCore.ReadSheetEnvelope(def, env));
        Assert.Null(RulesetContentCore.ReadSheetEnvelope(def, O("""{"v":2,"build":{}}""")));
        var book = RulesetContentCore.BuildItemBook(O("""{"entries":[{"item":"sword","name":"Sword","category":"weapon","slots":{"hand":1}},{"item":"shield","name":"Shield"},{"item":"potion","name":"Potion"},{"item":"hidden","name":"Hidden","service":true}]}"""));
        var resolved = RulesetContentCore.ResolveStartingGear(def, book, O("""{"gear":"kit1","choices":[0],"picks":{"1":"potion"}}"""));
        Assert.True(resolved["ok"]!.GetValue<bool>());
        Assert.Equal(5, resolved["adds"]!.AsArray().Count);
        Assert.Contains(resolved["adds"]!.AsArray().OfType<JsonObject>(), a => a["item"]?.GetValue<string>() == "sword" && a["count"]!.GetValue<double>() == 2 && a["equip"]!.GetValue<bool>());
        Assert.Contains(resolved["adds"]!.AsArray().OfType<JsonObject>(), a => a["item"]?.GetValue<string>() == "potion");
        Assert.Contains(resolved["adds"]!.AsArray().OfType<JsonObject>(), a => a["name"]?.GetValue<string>() == "Gold" && a["count"]!.GetValue<double>() == 3);
        Assert.Equal("unknown-item", RulesetContentCore.ResolveStartingGear(def, book, O("""{"gear":"kit2","choices":[],"picks":{}}"""))["reason"]!.GetValue<string>());
        var hidden = RulesetContentCore.ResolveStartingGear(def, book, O("""{"gear":"kit3","choices":[],"picks":{}}"""));
        Assert.Equal("empty", hidden["reason"]!.GetValue<string>());
        var badPick = RulesetContentCore.ResolveStartingGear(def, book, O("""{"gear":"kit1","choices":[0],"picks":{}}"""));
        Assert.Equal("pick", badPick["reason"]!.GetValue<string>());
        var worn = RulesetContentCore.ApplyItemCondition(O("""{"name":"Sword","condition":5,"conditionMax":10}"""), wearDelta: 6);
        Assert.Equal(0, worn["condition"]!.GetValue<double>());
        Assert.True(worn["broken"]!.GetValue<bool>());
        var repaired = RulesetContentCore.ApplyItemCondition(worn, repairAmount: 7);
        Assert.Equal(7, repaired["condition"]!.GetValue<double>());
        Assert.Null(repaired["broken"]);
    }
}
