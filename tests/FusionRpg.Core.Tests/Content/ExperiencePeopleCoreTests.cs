using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

public class ExperiencePeopleCoreTests
{
    static readonly string FixtureJson = "{\"inputs\":{\"game\":{\"frozen\":{\"casts\":{\"p1\":[{\"id\":\"p1-1\",\"name\":\"Lan\",\"named\":true},{\"id\":\"p1-2\",\"name\":\"Binh\",\"named\":false},{\"id\":\"p1-3\",\"name\":\"Mai\",\"named\":true}]}},\"world\":{\"places\":[{\"id\":\"p1\",\"name\":\"Bến\"},{\"id\":\"p2\",\"name\":\"Chợ\"}]}},\"people\":{\"peopleVersion\":1,\"people\":[{\"person\":\"p1-1\",\"portrait\":\"a.png\",\"expressions\":{\"neutral\":\"b.png\",\"happy\":\"c.png\"},\"description\":\"Mô tả\",\"voice\":\"Giọng\",\"lore\":[{\"keys\":[\"k1\"],\"content\":\"nội dung\"},{\"keys\":[\"k2\",\"k3\"],\"content\":\"khác\",\"name\":\"Tên\"}],\"companion\":{\"role\":\"Healer\",\"sheets\":{\"game/rules-1\":{\"v\":1,\"level\":[\"level\",\"rank\"],\"builds\":[{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":3,\"build\":{\"fields\":{\"level\":\"3\",\"rank\":1}}}]},\"rules-1\":{\"v\":2,\"level\":[\"lv\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"lv\":4}}}]}}}},{\"person\":\"p1-2\",\"companion\":{\"noncombatant\":true,\"sheets\":{\"r\":{\"v\":1,\"level\":[\"x\"],\"builds\":[{\"at\":1,\"build\":{\"fields\":{}}}]}}}},{\"person\":\"p1-3\",\"companion\":{\"sheets\":{\"game/rules-1\":{\"v\":1,\"level\":[\"rank\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"rank\":2}}}]}}},\"description\":\"Mai desc\"},{\"person\":\"p2-1\"}],\"lore\":[{\"keys\":[\"lk\"],\"content\":\"lore\"},{\"name\":\"Tên lore\",\"keys\":[\"k\"],\"content\":\"c\"}]},\"peopleNoComp\":{\"peopleVersion\":1,\"people\":[{\"person\":\"p1-1\",\"portrait\":\"a.png\"}],\"lore\":[]},\"npc\":{\"description\":\"gốc\",\"worldId\":\"p1-1\"},\"npc2\":{\"description\":\"gốc\",\"worldId\":\"p1-1\",\"avatarUrl\":\"old.png\"},\"comp\":{\"role\":\"Healer\",\"sheets\":{\"game/rules-1\":{\"v\":1,\"level\":[\"level\",\"rank\"],\"builds\":[{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":3,\"build\":{\"fields\":{\"level\":\"3\",\"rank\":1}}}]},\"rules-1\":{\"v\":2,\"level\":[\"lv\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"lv\":4}}}]}}},\"sheet\":{\"v\":1,\"level\":[\"level\",\"rank\"],\"builds\":[{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":3,\"build\":{\"fields\":{\"level\":\"3\",\"rank\":1}}}]}},\"outputs\":{\"images\":[[\"a.png\",\"b.png\",\"c.png\"],[\"a.png\"],[]],\"inList\":[{\"entry\":{\"person\":\"p1-1\",\"portrait\":\"a.png\",\"expressions\":{\"neutral\":\"b.png\",\"happy\":\"c.png\"},\"description\":\"Mô tả\",\"voice\":\"Giọng\",\"lore\":[{\"keys\":[\"k1\"],\"content\":\"nội dung\"},{\"keys\":[\"k2\",\"k3\"],\"content\":\"khác\",\"name\":\"Tên\"}],\"companion\":{\"role\":\"Healer\",\"sheets\":{\"game/rules-1\":{\"v\":1,\"level\":[\"level\",\"rank\"],\"builds\":[{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":3,\"build\":{\"fields\":{\"level\":\"3\",\"rank\":1}}}]},\"rules-1\":{\"v\":2,\"level\":[\"lv\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"lv\":4}}}]}}}},\"name\":\"Lan\"},{\"entry\":{\"person\":\"p1-3\",\"companion\":{\"sheets\":{\"game/rules-1\":{\"v\":1,\"level\":[\"rank\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"rank\":2}}}]}}},\"description\":\"Mai desc\"},\"name\":\"Mai\"}],\"lore\":[[{\"name\":\"Lan\",\"keys\":[\"Lan\"],\"content\":\"Lan: Mô tả\\nHow Lan speaks: Giọng\"},{\"name\":\"Lan (1)\",\"keys\":[\"k1\"],\"content\":\"nội dung\"},{\"name\":\"Tên\",\"keys\":[\"k2\",\"k3\"],\"content\":\"khác\"},{\"name\":\"Mai\",\"keys\":[\"Mai\"],\"content\":\"Mai: Mai desc\"},{\"name\":\"Lore 1\",\"keys\":[\"lk\"],\"content\":\"lore\"},{\"name\":\"Tên lore\",\"keys\":[\"k\"],\"content\":\"c\"}],[]],\"minor\":[360,346,347],\"levels\":[0,6,0,0],\"sheets\":[{\"v\":1,\"level\":[\"level\",\"rank\"],\"builds\":[{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":3,\"build\":{\"fields\":{\"level\":\"3\",\"rank\":1}}}]},{\"v\":2,\"level\":[\"lv\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"lv\":4}}}]},{\"v\":2,\"level\":[\"lv\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"lv\":4}}}]},null,null,null],\"builds\":[{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":3,\"build\":{\"fields\":{\"level\":\"3\",\"rank\":1}}},{\"at\":3,\"build\":{\"fields\":{\"level\":\"3\",\"rank\":1}}}],\"sheetSingle\":[{\"at\":2,\"build\":{\"fields\":{\"lv\":4}}},{\"at\":2,\"build\":{\"fields\":{\"lv\":4}}}],\"named\":[{\"entry\":{\"person\":\"p1-1\",\"portrait\":\"a.png\",\"expressions\":{\"neutral\":\"b.png\",\"happy\":\"c.png\"},\"description\":\"Mô tả\",\"voice\":\"Giọng\",\"lore\":[{\"keys\":[\"k1\"],\"content\":\"nội dung\"},{\"keys\":[\"k2\",\"k3\"],\"content\":\"khác\",\"name\":\"Tên\"}],\"companion\":{\"role\":\"Healer\",\"sheets\":{\"game/rules-1\":{\"v\":1,\"level\":[\"level\",\"rank\"],\"builds\":[{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":3,\"build\":{\"fields\":{\"level\":\"3\",\"rank\":1}}}]},\"rules-1\":{\"v\":2,\"level\":[\"lv\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"lv\":4}}}]}}}},\"name\":\"Lan\"},{\"entry\":{\"person\":\"p1-1\",\"portrait\":\"a.png\",\"expressions\":{\"neutral\":\"b.png\",\"happy\":\"c.png\"},\"description\":\"Mô tả\",\"voice\":\"Giọng\",\"lore\":[{\"keys\":[\"k1\"],\"content\":\"nội dung\"},{\"keys\":[\"k2\",\"k3\"],\"content\":\"khác\",\"name\":\"Tên\"}],\"companion\":{\"role\":\"Healer\",\"sheets\":{\"game/rules-1\":{\"v\":1,\"level\":[\"level\",\"rank\"],\"builds\":[{\"at\":1,\"build\":{\"fields\":{\"level\":2}}},{\"at\":3,\"build\":{\"fields\":{\"level\":\"3\",\"rank\":1}}}]},\"rules-1\":{\"v\":2,\"level\":[\"lv\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"lv\":4}}}]}}}},\"name\":\"Lan\"},null,{\"entry\":{\"person\":\"p1-3\",\"companion\":{\"sheets\":{\"game/rules-1\":{\"v\":1,\"level\":[\"rank\"],\"builds\":[{\"at\":2,\"build\":{\"fields\":{\"rank\":2}}}]}}},\"description\":\"Mai desc\"},\"name\":\"Mai\"},null,null],\"dressed\":[{\"description\":\"Mô tả\\n\\ngốc\",\"worldId\":\"p1-1\",\"avatarUrl\":\"url-a\"},{\"description\":\"Mô tả\\n\\ngốc\",\"worldId\":\"p1-1\",\"avatarUrl\":\"old.png\"},{\"description\":\"gốc\"},{\"description\":\"Mai desc\\n\\ngốc\",\"worldId\":\"p1-3\"},{\"description\":\"gốc\",\"worldId\":\"p1-1\"},{\"description\":\"gốc\",\"worldId\":\"nope\"}],\"prompt\":[\"Companions this Experience offers. Only they may join the party: take one in with [party_change: character=\\\"Name\\\" change=\\\"add\\\"] once they agree to come, and let one go with change=\\\"remove\\\".\\n- Lan (travelling with the party): Healer\\n- Mai (at Bến)\",\"Companions this Experience offers. Only they may join the party: take one in with [party_change: character=\\\"Name\\\" change=\\\"add\\\"] once they agree to come, and let one go with change=\\\"remove\\\".\\n- Lan (travelling with the party): Healer\\n- Mai (at Bến)\",\"Companions this Experience offers. Only they may join the party: take one in with [party_change: character=\\\"Name\\\" change=\\\"add\\\"] once they agree to come, and let one go with change=\\\"remove\\\".\\n- Lan (at Bến): Healer\\n- Mai (at Bến)\",\"\",\"Companions this Experience offers. Only they may join the party: take one in with [party_change: character=\\\"Name\\\" change=\\\"add\\\"] once they agree to come, and let one go with change=\\\"remove\\\".\\n- Lan: Healer\\n- Mai\"],\"promptNoComp\":\"\"}}\n";
    static JsonObject O(string raw) => (JsonObject)JsonNode.Parse(raw)!;
    static JsonArray A(string raw) => (JsonArray)JsonNode.Parse(raw)!;
    static JsonNode N(string raw) => JsonNode.Parse(raw)!;
    static JsonObject Fixture() => O(FixtureJson);
    static void Same(JsonNode expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"{actual?.ToJsonString()}");

    [Fact]
    public void ExperiencePeopleAndCompanionHelpersMatchNodeGolden()
    {
        var fixture = Fixture();
        var inputs = (JsonObject)fixture["inputs"]!;
        var outputs = (JsonObject)fixture["outputs"]!;
        var game = (JsonObject)inputs["game"]!;
        var people = (JsonObject)inputs["people"]!;
        var noComp = (JsonObject)inputs["peopleNoComp"]!;

        var images = new JsonArray
        {
            ExperiencePeopleCore.ExperiencePeopleImages(people),
            ExperiencePeopleCore.ExperiencePeopleImages(noComp),
            ExperiencePeopleCore.ExperiencePeopleImages(O("""{"peopleVersion":1,"people":[],"lore":[]}""")),
        };
        Same(outputs["images"]!, images);
        Same(outputs["inList"]!, ExperiencePeopleCore.ExperiencePeopleIn(game, people));
        var lore = new JsonArray
        {
            ExperiencePeopleCore.ExperiencePeopleLore(game, people),
            ExperiencePeopleCore.ExperiencePeopleLore(game, noComp),
        };
        Same(outputs["lore"]!, lore);
        var minor = new JsonArray
        {
            ExperiencePeopleCore.ExperiencePeopleMinor(people),
            ExperiencePeopleCore.ExperiencePeopleMinor(noComp),
            ExperiencePeopleCore.ExperiencePeopleMinor(O("""{"peopleVersion":1,"people":[{"person":"p1-1","companion":{"role":"x","sheets":{}}}],"lore":[]}""")),
        };
        Same(outputs["minor"]!, minor);

        var levels = new JsonArray
        {
            ExperiencePeopleCore.ExperienceSheetLevel(null, A("""["a","b"]""")),
            ExperiencePeopleCore.ExperienceSheetLevel(O("""{"fields":{"level":2,"rank":"3","bad":"x","neg":-1,"zero":0,"flag":true,"nil":null}}"""), A("""["level","rank","bad","neg","zero","flag","nil","missing"]""")),
            ExperiencePeopleCore.ExperienceSheetLevel(O("""{"fields":{}}"""), A("[]")),
            ExperiencePeopleCore.ExperienceSheetLevel(null, A("""["x"]""")),
        };
        Same(outputs["levels"]!, levels);

        var comp = (JsonObject)inputs["comp"]!;
        var sheets = new JsonArray
        {
            ExperiencePeopleCore.ExperienceCompanionSheet(comp, "game/rules-1"),
            ExperiencePeopleCore.ExperienceCompanionSheet(comp, "other/rules-1"),
            ExperiencePeopleCore.ExperienceCompanionSheet(comp, "rules-1"),
            ExperiencePeopleCore.ExperienceCompanionSheet(comp, "no/such"),
            ExperiencePeopleCore.ExperienceCompanionSheet(comp, "no-slash-missing"),
            ExperiencePeopleCore.ExperienceCompanionSheet(O("""{"sheets":{}}"""), "x"),
        };
        Same(outputs["sheets"]!, sheets);
        var sheet = (JsonObject)inputs["sheet"]!;
        var builds = new JsonArray();
        foreach (var lv in new[] { -1, 0, 1, 2, 3, 5 })
            builds.Add(ExperiencePeopleCore.ExperienceCompanionBuild(sheet, lv));
        Same(outputs["builds"]!, builds);
        var single = ((JsonObject)comp["sheets"]!)["rules-1"] as JsonObject;
        var singleBuilds = new JsonArray
        {
            ExperiencePeopleCore.ExperienceCompanionBuild(single, 0),
            ExperiencePeopleCore.ExperienceCompanionBuild(single, 5),
        };
        Same(outputs["sheetSingle"]!, singleBuilds);

        var named = new JsonArray
        {
            ExperiencePeopleCore.ExperienceCompanionNamed(game, people, "Lan"),
            ExperiencePeopleCore.ExperienceCompanionNamed(game, people, "  lan  "),
            ExperiencePeopleCore.ExperienceCompanionNamed(game, people, "Binh"),
            ExperiencePeopleCore.ExperienceCompanionNamed(game, people, "Mai"),
            ExperiencePeopleCore.ExperienceCompanionNamed(game, people, "Nobody"),
            ExperiencePeopleCore.ExperienceCompanionNamed(game, O("""{"peopleVersion":1,"people":[],"lore":[]}"""), "Lan"),
        };
        Same(outputs["named"]!, named);

        var peopleUrls = (JsonObject)people.DeepClone();
        peopleUrls["urls"] = O("""{"a.png":"url-a"}""");
        var dressed = new JsonArray
        {
            ExperiencePeopleCore.ExperienceDressedNpc((JsonObject)inputs["npc"]!.DeepClone(), peopleUrls),
            ExperiencePeopleCore.ExperienceDressedNpc((JsonObject)inputs["npc2"]!.DeepClone(), peopleUrls),
            ExperiencePeopleCore.ExperienceDressedNpc(O("""{"description":"gốc"}"""), peopleUrls),
            ExperiencePeopleCore.ExperienceDressedNpc(O("""{"description":"gốc","worldId":"p1-3"}"""), peopleUrls),
            ExperiencePeopleCore.ExperienceDressedNpc(O("""{"description":"gốc","worldId":"p1-1"}"""), null),
            ExperiencePeopleCore.ExperienceDressedNpc(O("""{"description":"gốc","worldId":"nope"}"""), O("""{"people":[],"urls":{}}""")),
        };
        Same(outputs["dressed"]!, dressed);

        var gameNoPlaces = (JsonObject)game.DeepClone();
        gameNoPlaces["world"] = O("""{"places":[]}""");
        var prompt = new JsonArray
        {
            ExperiencePeopleCore.ExperienceCompanionsPromptText(game, people, A("""["Lan"]""")),
            ExperiencePeopleCore.ExperienceCompanionsPromptText(game, people, A("""[" lan ","Linh"]""")),
            ExperiencePeopleCore.ExperienceCompanionsPromptText(game, people, A("[]")),
            ExperiencePeopleCore.ExperienceCompanionsPromptText(game, noComp, A("[]")),
            ExperiencePeopleCore.ExperienceCompanionsPromptText(gameNoPlaces, people, A("[]")),
        };
        Same(outputs["prompt"]!, prompt);
        Same(outputs["promptNoComp"]!, JsonValue.Create(ExperiencePeopleCore.ExperienceCompanionsPromptText(
            O("""{"frozen":{"casts":{"p1":[{"id":"p1-1","name":"Lan","named":true}]}},"world":{"places":[{"id":"p1","name":"Bến"}]}}"""),
            O("""{"peopleVersion":1,"people":[{"person":"p1-1"}],"lore":[]}"""), A("[]"))));
    }
}
