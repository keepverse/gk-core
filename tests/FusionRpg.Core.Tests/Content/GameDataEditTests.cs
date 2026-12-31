using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>
/// W8 T8.5-5a parity with snapshot game-data-edit pure value equality,
/// party NPC id builder and buildGameDataEditPatch validators. Golden vectors
/// from snapshot TS under Node 25.
/// </summary>
public class GameDataEditTests
{
    static readonly string SameExpected = "[true,true,true,false,true,false,false,true]";
    static readonly string PartyExpected = "[\"npc:alice\",\"npc:bob\",\"npc:nguy-n-v-n-a\",\"npc:ng-t-o\",\"npc:unknown\",\"npc:a-b-c\",\"npc:lodie\",\"npc:unknown\"]";
    static readonly string CasesExpected = "{\"stale\":{\"issues\":[{\"key\":\"gamePlayerNotes\",\"reason\":\"stale\"}]},\"tooLarge\":{\"issues\":[{\"key\":\"gamePlayerNotes\",\"reason\":\"tooLarge\",\"max\":262144}]},\"notesOk\":{\"patch\":{\"gamePlayerNotes\":\"new notes\"}},\"notesType\":{\"issues\":[{\"key\":\"gamePlayerNotes\",\"reason\":\"shape\",\"path\":\"\"}]},\"notesLong\":{\"issues\":[{\"key\":\"gamePlayerNotes\",\"reason\":\"tooLong\",\"path\":\"\",\"max\":10000}]},\"overviewOk\":{\"patch\":{\"gameWorldOverview\":\"new world\"}},\"storyArcNull\":{\"patch\":{\"gameStoryArc\":null}},\"storyArcType\":{\"issues\":[{\"key\":\"gameStoryArc\",\"reason\":\"shape\",\"path\":\"\"}]},\"plotTwists\":{\"issues\":[{\"key\":\"gamePlotTwists\",\"reason\":\"shape\",\"path\":\".1\"}]},\"cardsOk\":{\"issues\":[{\"key\":\"gameCharacterCards\",\"reason\":\"stale\"}]},\"cardsBase\":{\"patch\":{\"gameCharacterCards\":[{\"name\":\"Alice\",\"shortDescription\":\"new\",\"class\":\"mage\",\"abilities\":[\"fire\"],\"extra\":{\"age\":\"20\"},\"rulesetSheet\":{\"v\":1}},{\"name\":\"Bob\"}]}},\"cardsRename\":{\"issues\":[{\"key\":\"gameCharacterCards\",\"reason\":\"rename\",\"path\":\"\",\"name\":\"Alicia\"}]},\"cardsParty\":{\"issues\":[{\"key\":\"gameCharacterCards\",\"reason\":\"partyChanged\",\"path\":\"\"}]},\"cardsBad\":[{\"issues\":[{\"key\":\"gameCharacterCards\",\"reason\":\"shape\",\"path\":\"0.name\"}]},{\"issues\":[{\"key\":\"gameCharacterCards\",\"reason\":\"shape\",\"path\":\"0.abilities.0\"}]},{\"issues\":[{\"key\":\"gameCharacterCards\",\"reason\":\"shape\",\"path\":\"0.extra.age\"}]},{\"issues\":[{\"key\":\"gameCharacterCards\",\"reason\":\"sheetRemoved\",\"path\":\"0.rulesetSheet\",\"name\":\"Alice\"}]},{\"issues\":[{\"key\":\"gameCharacterCards\",\"reason\":\"noRuleset\",\"path\":\"0.rulesetSheet\",\"name\":\"Alice\"}]},{\"issues\":[{\"key\":\"gameCharacterCards\",\"reason\":\"sheet\",\"path\":\"0.rulesetSheet\",\"name\":\"Alice\"}]},{\"patch\":{\"gameCharacterCards\":[{\"name\":\"Alice\",\"rulesetSheet\":{\"v\":2,\"valid\":true,\"normalized\":true}},{\"name\":\"Bob\"}]}}],\"npcsOk\":{\"patch\":{\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Old Grish\",\"emoji\":\"\ud83d\ude00\",\"description\":\"d\",\"location\":\"loc\",\"reputation\":100,\"notes\":[]},{\"id\":\"n3\",\"name\":\"New Guy\",\"reputation\":-12,\"notes\":[\"x\"],\"emoji\":\"\",\"description\":\"\",\"location\":\"\"},{\"id\":\"n2\",\"name\":\"Bob\",\"reputation\":-100,\"emoji\":\"\",\"description\":\"\",\"location\":\"\",\"notes\":[]}]}},\"npcsDefaults\":{\"issues\":[{\"key\":\"gameNpcs\",\"reason\":\"partyChanged\",\"path\":\"\",\"name\":\"Bob\"}]},\"npcsBad\":[{\"issues\":[{\"key\":\"gameNpcs\",\"reason\":\"duplicateId\",\"path\":\"1.id\"}]},{\"issues\":[{\"key\":\"gameNpcs\",\"reason\":\"rename\",\"path\":\"0.name\",\"name\":\"Old Grish\"}]},{\"issues\":[{\"key\":\"gameNpcs\",\"reason\":\"idChanged\",\"path\":\"0.id\",\"name\":\"old grish\"}]},{\"issues\":[{\"key\":\"gameNpcs\",\"reason\":\"shape\",\"path\":\"0.reputation\"}]},{\"issues\":[{\"key\":\"gameNpcs\",\"reason\":\"shape\",\"path\":\"0.notes\"}]},{\"issues\":[{\"key\":\"gameNpcs\",\"reason\":\"partyChanged\",\"path\":\"\",\"name\":\"Bob\"}]},{\"issues\":[{\"key\":\"gameNpcs\",\"reason\":\"shape\",\"path\":\"0.id\"}]}],\"journalOk\":{\"patch\":{\"gameJournal\":{\"entries\":[],\"quests\":[],\"locations\":[],\"npcLog\":[],\"inventoryLog\":[]}}},\"journalBase\":{\"patch\":{\"gameJournal\":{\"entries\":[{\"type\":\"note\",\"title\":\"A\",\"content\":\"B\"}],\"quests\":[{\"id\":\"q\",\"name\":\"Quest\",\"status\":\"completed\",\"description\":\"x\",\"objectives\":[\"o\"]}],\"locations\":[\"L\"],\"npcLog\":[{\"npcName\":\"N\",\"interactions\":[\"i\"]}],\"inventoryLog\":[{}]}}},\"journalBad\":[{\"issues\":[{\"key\":\"gameJournal\",\"reason\":\"shape\",\"path\":\"entries.0.type\"}]},{\"issues\":[{\"key\":\"gameJournal\",\"reason\":\"shape\",\"path\":\"entries.0.title\"}]},{\"issues\":[{\"key\":\"gameJournal\",\"reason\":\"shape\",\"path\":\"quests.0.status\"}]},{\"issues\":[{\"key\":\"gameJournal\",\"reason\":\"shape\",\"path\":\"locations\"}]},{\"issues\":[{\"key\":\"gameJournal\",\"reason\":\"shape\",\"path\":\"npcLog.0.npcName\"}]},{\"issues\":[{\"key\":\"gameJournal\",\"reason\":\"shape\",\"path\":\"inventoryLog.0\"}]}],\"arcsOk\":{\"patch\":{\"gamePartyArcs\":[{\"name\":\"Alice\",\"arc\":\"new\",\"goal\":\"\",\"resolution\":\"r\",\"completed\":true}]}},\"arcsBad\":[{\"issues\":[{\"key\":\"gamePartyArcs\",\"reason\":\"rename\",\"path\":\"\",\"name\":\"Alicia\"}]},{\"issues\":[{\"key\":\"gamePartyArcs\",\"reason\":\"shape\",\"path\":\"0.completed\"}]},{\"issues\":[{\"key\":\"gamePartyArcs\",\"reason\":\"partyChanged\",\"path\":\"\"}]},{\"issues\":[{\"key\":\"gamePartyArcs\",\"reason\":\"tooLong\",\"path\":\"0.arc\",\"max\":2000}]}],\"summOk\":{\"patch\":{\"gamePreviousSessionSummaries\":[{\"number\":1,\"summary\":\"new sum\",\"resumePoint\":\"\",\"partyDynamics\":\"p\",\"partyState\":\"s\",\"keyDiscoveries\":[\"k\"],\"characterMoments\":[],\"littleDetails\":[],\"npcUpdates\":[],\"nextSessionRequest\":null}]}},\"summBad\":[{\"issues\":[{\"key\":\"gamePreviousSessionSummaries\",\"reason\":\"sessionsChanged\",\"path\":\"0\"}]},{\"issues\":[{\"key\":\"gamePreviousSessionSummaries\",\"reason\":\"sessionsChanged\",\"path\":\"\"}]},{\"issues\":[{\"key\":\"gamePreviousSessionSummaries\",\"reason\":\"emptySummary\",\"path\":\"0.summary\"}]},{\"issues\":[{\"key\":\"gamePreviousSessionSummaries\",\"reason\":\"shape\",\"path\":\"0.resumePoint\"}]},{\"issues\":[{\"key\":\"gamePreviousSessionSummaries\",\"reason\":\"shape\",\"path\":\"0.keyDiscoveries\"}]},{\"issues\":[{\"key\":\"gamePreviousSessionSummaries\",\"reason\":\"shape\",\"path\":\"0.nextSessionRequest\"}]}],\"multiPatch\":{\"patch\":{\"gamePlayerNotes\":\"n2\",\"gameWorldOverview\":\"w2\",\"gamePlotTwists\":[\"t2\"],\"gameStoryArc\":null}},\"multiFail\":{\"issues\":[{\"key\":\"gameWorldOverview\",\"reason\":\"shape\",\"path\":\"\"}]}}";

    static JsonNode? J(string json) => JsonNode.Parse(json);
    static JsonObject O(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonArray A(string json) => JsonNode.Parse(json)!.AsArray();
    static JsonNode? Cl(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static bool Matches(string expected, JsonNode? actual) => JsonNode.Parse(expected)!.ToJsonString() == actual!.ToJsonString();
    static string Ser(JsonNode? n) => n is null ? "null" : n.ToJsonString();

    static JsonObject BaseFresh() => O("{\"gameCharacterCards\":[{\"name\":\"Alice\",\"shortDescription\":\"hero\",\"rulesetSheet\":{\"v\":1}},{\"name\":\"Bob\",\"class\":\"rogue\"}],\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Old Grish\",\"reputation\":10,\"notes\":[\"met\"]},{\"id\":\"n2\",\"name\":\"Bob\",\"emoji\":\"x\"}],\"gameJournal\":{\"entries\":[{\"type\":\"npc\",\"title\":\"t\",\"content\":\"c\"}],\"quests\":[{\"id\":\"q1\",\"name\":\"Q\",\"status\":\"active\",\"description\":\"d\"}],\"locations\":[\"A\"],\"npcLog\":[{\"npcName\":\"Bob\",\"interactions\":[\"hi\"]}],\"inventoryLog\":[{\"item\":\"Rope\"}]},\"gamePlayerNotes\":\"notes\",\"gameWorldOverview\":\"world\",\"gameStoryArc\":\"arc\",\"gamePlotTwists\":[\"twist\"],\"gamePartyArcs\":[{\"name\":\"Alice\",\"arc\":\"a\",\"goal\":\"g\",\"completed\":false}],\"gamePreviousSessionSummaries\":[{\"number\":1,\"summary\":\"sum\",\"keyDiscoveries\":[\"k\"],\"nextSessionRequest\":\"n\"}],\"gamePartyCharacterIds\":[\"npc:bob\"],\"gameTime\":{\"day\":2}}");
    static JsonObject Edit(string key, JsonNode? value, JsonNode? expected) =>
        new() { ["key"] = key, ["expected"] = Cl(expected), ["value"] = Cl(value) };
    static JsonObject EditRaw(string key, string valueJson, JsonNode? expected) =>
        new() { ["key"] = key, ["expected"] = Cl(expected), ["value"] = J(valueJson) };
    static JsonNode? Run(JsonArray edits, JsonNode? fresh = null, JsonObject? ruleset = null, Func<JsonObject, JsonNode?>? readSheet = null)
    {
        var outcome = GameDataEditCore.BuildGameDataEditPatch(fresh as JsonObject ?? BaseFresh(), edits, ruleset, readSheet);
        return outcome.Issues is not null ? new JsonObject { ["issues"] = outcome.Issues } : new JsonObject { ["patch"] = outcome.Patch };
    }
    static JsonNode? ReadSheet(JsonObject stored) =>
        stored["valid"] is JsonValue v && v.TryGetValue<bool>(out var b) && b
            ? new JsonObject { ["v"] = stored["v"]?.GetValue<int>() ?? 0, ["valid"] = true, ["normalized"] = true }
            : null;

    [Fact]
    public void Game_data_edit_validators_and_patch_match_golden()
    {
        var same = new JsonArray(
            GameDataEditCore.SameGameDataValue(null, null),
            GameDataEditCore.SameGameDataValue(null, J("null")),
            GameDataEditCore.SameGameDataValue(J("{\"a\":1,\"b\":[1,{\"c\":\"x\"}]}"), J("{\"b\":[1,{\"c\":\"x\"}],\"a\":1}")),
            GameDataEditCore.SameGameDataValue(J("{\"a\":1}"), J("{\"a\":\"1\"}")),
            GameDataEditCore.SameGameDataValue(J("1"), J("1.0")),
            GameDataEditCore.SameGameDataValue(J("[1,2]"), J("[2,1]")),
            GameDataEditCore.SameGameDataValue(J("{\"a\":1}"), J("{\"a\":1,\"b\":null}")),
            GameDataEditCore.SameGameDataValue(JsonValue.Create(double.NaN), JsonValue.Create(double.NaN)));
        Assert.True(Matches(SameExpected, same), "same: " + Ser(same));

        var partyOut = new JsonArray(new[] { "Alice", "Bob", " Nguyễn Văn A ", "Đặng Tèo", "!!", "a-b c", "Élodie", "  " }
            .Select(n => (JsonNode?)JsonValue.Create(GameDataEditCore.BuildPartyNpcId(n))).ToArray());
        Assert.True(Matches(PartyExpected, partyOut), "party: " + Ser(partyOut));

        var baseF = BaseFresh();
        var cases = new JsonObject();
        cases["stale"] = Run(A("[{\"key\":\"gamePlayerNotes\",\"expected\":\"other\",\"value\":\"new\"},{\"key\":\"gameWorldOverview\",\"expected\":\"world\",\"value\":\"new\"}]"));
        cases["tooLarge"] = Run(new JsonArray(Edit("gamePlayerNotes", JsonValue.Create(new string('é', 140000)), J("\"notes\""))));
        cases["notesOk"] = Run(new JsonArray(Edit("gamePlayerNotes", J("\"new notes\""), J("\"notes\""))));
        cases["notesType"] = Run(new JsonArray(Edit("gamePlayerNotes", J("42"), J("\"notes\""))));
        cases["notesLong"] = Run(new JsonArray(Edit("gamePlayerNotes", JsonValue.Create(new string('x', 10001)), J("\"notes\""))));
        cases["overviewOk"] = Run(new JsonArray(Edit("gameWorldOverview", J("\"new world\""), J("\"world\""))));
        cases["storyArcNull"] = Run(new JsonArray(Edit("gameStoryArc", null, J("\"arc\""))));
        cases["storyArcType"] = Run(new JsonArray(Edit("gameStoryArc", J("false"), J("\"arc\""))));
        cases["plotTwists"] = Run(new JsonArray(
            EditRaw("gamePlotTwists", "[\"a\",\"b\"]", J("[\"twist\"]")),
            EditRaw("gamePlotTwists", "[\"a\",2]", J("[\"twist\"]"))));
        cases["cardsOk"] = Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alice\",\"rulesetSheet\":{\"v\":1}},{\"name\":\"Bob\"},{\"name\":\"Bob\",\"dummy\":1}]", J("[{\"name\":\"Alice\",\"rulesetSheet\":{\"v\":1}},{\"name\":\"Bob\"},{\"name\":\"Bob\",\"dummy\":1}]"))));
        cases["cardsBase"] = Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alice\",\"shortDescription\":\"new\",\"class\":\"mage\",\"abilities\":[\"fire\"],\"extra\":{\"age\":\"20\"},\"rulesetSheet\":{\"v\":1}},{\"name\":\"Bob\"}]", baseF["gameCharacterCards"])));
        cases["cardsRename"] = Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alicia\",\"rulesetSheet\":{\"v\":1}},{\"name\":\"Bob\"}]", baseF["gameCharacterCards"])));
        cases["cardsParty"] = Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alice\",\"rulesetSheet\":{\"v\":1}}]", baseF["gameCharacterCards"])));
        cases["cardsBad"] = new JsonArray(
            Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"\",\"rulesetSheet\":{\"v\":1}},{\"name\":\"Bob\"}]", baseF["gameCharacterCards"]))),
            Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alice\",\"abilities\":[3],\"rulesetSheet\":{\"v\":1}},{\"name\":\"Bob\"}]", baseF["gameCharacterCards"]))),
            Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alice\",\"extra\":{\"age\":3},\"rulesetSheet\":{\"v\":1}},{\"name\":\"Bob\"}]", baseF["gameCharacterCards"]))),
            Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alice\",\"rulesetSheet\":null},{\"name\":\"Bob\"}]", baseF["gameCharacterCards"]))),
            Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alice\",\"rulesetSheet\":{\"v\":2,\"valid\":true}},{\"name\":\"Bob\"}]", baseF["gameCharacterCards"]))),
            Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alice\",\"rulesetSheet\":{\"v\":2,\"valid\":false}},{\"name\":\"Bob\"}]", baseF["gameCharacterCards"])), null, O("{\"sheet\":{\"version\":1}}"), ReadSheet),
            Run(new JsonArray(EditRaw("gameCharacterCards", "[{\"name\":\"Alice\",\"rulesetSheet\":{\"v\":2,\"valid\":true}},{\"name\":\"Bob\"}]", baseF["gameCharacterCards"])), null, O("{\"sheet\":{\"version\":1}}"), ReadSheet));
        cases["npcsOk"] = Run(new JsonArray(EditRaw("gameNpcs", "[{\"id\":\"n1\",\"name\":\"Old Grish\",\"emoji\":\"😀\",\"description\":\"d\",\"location\":\"loc\",\"reputation\":150.5},{\"id\":\"n3\",\"name\":\"New Guy\",\"reputation\":-12.5,\"notes\":[\"x\"]},{\"id\":\"n2\",\"name\":\"Bob\",\"reputation\":-200.7}]", baseF["gameNpcs"])));
        cases["npcsDefaults"] = Run(new JsonArray(EditRaw("gameNpcs", "[{\"id\":\"n4\",\"name\":\"Bare\"}]", baseF["gameNpcs"])));
        cases["npcsBad"] = new JsonArray(
            Run(new JsonArray(EditRaw("gameNpcs", "[{\"id\":\"n1\",\"name\":\"Old Grish\"},{\"id\":\"n1\",\"name\":\"Other\"}]", baseF["gameNpcs"]))),
            Run(new JsonArray(EditRaw("gameNpcs", "[{\"id\":\"n1\",\"name\":\"New Grish\"}]", baseF["gameNpcs"]))),
            Run(new JsonArray(EditRaw("gameNpcs", "[{\"id\":\"newid\",\"name\":\"old grish\"}]", baseF["gameNpcs"]))),
            Run(new JsonArray(EditRaw("gameNpcs", "[{\"id\":\"n1\",\"name\":\"Old Grish\",\"reputation\":\"5\"}]", baseF["gameNpcs"]))),
            Run(new JsonArray(EditRaw("gameNpcs", "[{\"id\":\"n1\",\"name\":\"Old Grish\",\"notes\":\"bad\"}]", baseF["gameNpcs"]))),
            Run(new JsonArray(EditRaw("gameNpcs", "[{\"id\":\"n1\",\"name\":\"Old Grish\"}]", baseF["gameNpcs"]))),
            Run(new JsonArray(EditRaw("gameNpcs", "[{\"id\":\"\",\"name\":\"X\"}]", baseF["gameNpcs"]))));
        cases["journalOk"] = Run(new JsonArray(EditRaw("gameJournal", "{}", baseF["gameJournal"])));
        cases["journalBase"] = Run(new JsonArray(EditRaw("gameJournal", "{\"entries\":[{\"type\":\"note\",\"title\":\"A\",\"content\":\"B\"}],\"quests\":[{\"id\":\"q\",\"name\":\"Quest\",\"status\":\"completed\",\"description\":\"x\",\"objectives\":[\"o\"]}],\"locations\":[\"L\"],\"npcLog\":[{\"npcName\":\"N\",\"interactions\":[\"i\"]}],\"inventoryLog\":[{}]}", baseF["gameJournal"])));
        cases["journalBad"] = new JsonArray(
            Run(new JsonArray(EditRaw("gameJournal", "{\"entries\":[{\"type\":\"bad\",\"title\":\"t\",\"content\":\"c\"}]}", baseF["gameJournal"]))),
            Run(new JsonArray(EditRaw("gameJournal", "{\"entries\":[{\"type\":\"note\",\"title\":5,\"content\":\"c\"}]}", baseF["gameJournal"]))),
            Run(new JsonArray(EditRaw("gameJournal", "{\"quests\":[{\"id\":\"q\",\"name\":\"Q\",\"status\":\"unknown\"}]}", baseF["gameJournal"]))),
            Run(new JsonArray(EditRaw("gameJournal", "{\"locations\":\"x\"}", baseF["gameJournal"]))),
            Run(new JsonArray(EditRaw("gameJournal", "{\"npcLog\":[{\"npcName\":3}]}", baseF["gameJournal"]))),
            Run(new JsonArray(EditRaw("gameJournal", "{\"inventoryLog\":[5]}", baseF["gameJournal"]))));
        cases["arcsOk"] = Run(new JsonArray(EditRaw("gamePartyArcs", "[{\"name\":\"Alice\",\"arc\":\"new\",\"goal\":\"\",\"resolution\":\"r\",\"completed\":true}]", baseF["gamePartyArcs"])));
        cases["arcsBad"] = new JsonArray(
            Run(new JsonArray(EditRaw("gamePartyArcs", "[{\"name\":\"Alicia\",\"arc\":\"a\",\"goal\":\"g\"}]", baseF["gamePartyArcs"]))),
            Run(new JsonArray(EditRaw("gamePartyArcs", "[{\"name\":\"Alice\",\"arc\":\"a\",\"goal\":\"g\",\"completed\":\"yes\"}]", baseF["gamePartyArcs"]))),
            Run(new JsonArray(EditRaw("gamePartyArcs", "[{\"name\":\"Alice\",\"arc\":\"a\",\"goal\":\"g\"},{\"name\":\"Bob\",\"arc\":\"b\",\"goal\":\"g\"}]", baseF["gamePartyArcs"]))),
            Run(new JsonArray(EditRaw("gamePartyArcs", "[{\"name\":\"Alice\",\"arc\":\"" + new string('x', 2001) + "\",\"goal\":\"g\"}]", baseF["gamePartyArcs"]))));
        cases["summOk"] = Run(new JsonArray(EditRaw("gamePreviousSessionSummaries", "[{\"number\":1,\"summary\":\"new sum\",\"resumePoint\":\"\",\"partyDynamics\":\"p\",\"partyState\":\"s\",\"keyDiscoveries\":[\"k\"],\"characterMoments\":[],\"littleDetails\":[],\"npcUpdates\":[],\"nextSessionRequest\":null}]", baseF["gamePreviousSessionSummaries"])));
        cases["summBad"] = new JsonArray(
            Run(new JsonArray(EditRaw("gamePreviousSessionSummaries", "[{\"number\":2,\"summary\":\"sum\"}]", baseF["gamePreviousSessionSummaries"]))),
            Run(new JsonArray(EditRaw("gamePreviousSessionSummaries", "[]", baseF["gamePreviousSessionSummaries"]))),
            Run(new JsonArray(EditRaw("gamePreviousSessionSummaries", "[{\"number\":1,\"summary\":\"  \"}]", baseF["gamePreviousSessionSummaries"]))),
            Run(new JsonArray(EditRaw("gamePreviousSessionSummaries", "[{\"number\":1,\"summary\":\"x\",\"resumePoint\":3}]", baseF["gamePreviousSessionSummaries"]))),
            Run(new JsonArray(EditRaw("gamePreviousSessionSummaries", "[{\"number\":1,\"summary\":\"x\",\"keyDiscoveries\":\"bad\"}]", baseF["gamePreviousSessionSummaries"]))),
            Run(new JsonArray(EditRaw("gamePreviousSessionSummaries", "[{\"number\":1,\"summary\":\"x\",\"nextSessionRequest\":4}]", baseF["gamePreviousSessionSummaries"]))));
        cases["multiPatch"] = Run(new JsonArray(
            EditRaw("gamePlayerNotes", "\"n2\"", J("\"notes\"")),
            EditRaw("gameWorldOverview", "\"w2\"", J("\"world\"")),
            EditRaw("gamePlotTwists", "[\"t2\"]", J("[\"twist\"]")),
            Edit("gameStoryArc", null, J("\"arc\""))));
        cases["multiFail"] = Run(new JsonArray(EditRaw("gamePlayerNotes", "\"n2\"", J("\"notes\"")), Edit("gameWorldOverview", J("4"), J("\"world\""))));

        var expCases = JsonNode.Parse(CasesExpected)!.AsObject();
        foreach (var pair in expCases)
        {
            var actual = cases[pair.Key];
            Assert.True(pair.Value?.ToJsonString() == actual?.ToJsonString(),
                $"case {pair.Key} exp {pair.Value?.ToJsonString()?.Substring(0, Math.Min(500, pair.Value?.ToJsonString()?.Length ?? 0))} act {actual?.ToJsonString()?.Substring(0, Math.Min(500, actual?.ToJsonString()?.Length ?? 0))}");
        }
    }
}
