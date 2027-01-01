using System.Text.Json.Nodes;
using FusionRpg.Core.Characters;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

/// <summary>
/// W10 T10.2d parity with snapshot party roster/cards/companions pure helpers.
/// Golden vectors from snapshot TS under Node 25.
/// </summary>
public class PartyRosterTests
{
    static readonly string LikelyExpected = "[true,true,true,false,true,false,false,true,false,false,true,false,false,true,true]";
    static readonly string NpcIdExpected = "[\"npc:alice\",\"npc:bob-smith\",\"npc:nguy-n-v-n-a\",\"npc:ng-t-o\",\"npc:unknown\",\"npc:a-b-c\",\"npc:lodie\",\"npc:181-182-180-0-0-0-0\",\"npc:unknown\"]";
    static readonly string FindIdxExpected = "[0,0,1,0,2,-1,1,-1,2]";
    static readonly string StoredExpected = "[[\"a\",\" a \",\"b\"],[\"lib1\",\"npc:bob\",\"chat1\",\"chat2\"],[\"lib1\",\"npc:bob\"],[]]";
    static readonly string ReconcileExpected = "[[\"chat1\",\"chat2\",\"npc:x\",\"npc:y\"],[\"lib1\",\"npc:x\",\"npc:y\"],[\"libB\",\"npc:n\"]]";
    static readonly string SyncSetupExpected = "{\"a\":1,\"partyCharacterIds\":[\"new1\",\"npc:x\"],\"b\":2}";
    static readonly string Merge1Expected = "{\"patch\":{\"gameSetupConfig\":{\"base\":true,\"partyCharacterIds\":[\"lib1\",\"npc:old\",\"lib2\"]},\"gamePartyCharacterIds\":[\"lib1\",\"npc:old\",\"lib2\"],\"gameCharacterCards\":[{\"name\":\"Alice\",\"hp\":5}]},\"mergedChatCharacterIds\":[\"lib1\",\"lib2\"],\"added\":true}";
    static readonly string Merge2Expected = "{\"patch\":{\"gameSetupConfig\":{\"base\":true,\"partyCharacterIds\":[\"lib1\",\"npc:old\"]},\"gamePartyCharacterIds\":[\"lib1\",\"npc:old\"],\"gameCharacterCards\":[{\"name\":\"Alice\",\"hp\":7}]},\"mergedChatCharacterIds\":[\"lib1\"],\"added\":false}";
    static readonly string MergeNewExpected = "{\"patch\":{\"gameSetupConfig\":{\"base\":true,\"partyCharacterIds\":[\"lib1\",\"npc:old\",\"lib3\"]},\"gamePartyCharacterIds\":[\"lib1\",\"npc:old\",\"lib3\"],\"gameCharacterCards\":[{\"name\":\"Alice\",\"hp\":5},{\"name\":\"New Member\"}],\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Old Grish\"},{\"id\":\"npc-new\",\"name\":\"New Member\"}]},\"mergedChatCharacterIds\":[\"lib1\",\"lib3\"],\"added\":true}";
    static readonly string MergeNpcDupExpected = "{\"patch\":{\"gameSetupConfig\":{\"base\":true,\"partyCharacterIds\":[\"lib1\",\"npc:old\",\"npc:oldgrish\"]},\"gamePartyCharacterIds\":[\"lib1\",\"npc:old\",\"npc:oldgrish\"],\"gameCharacterCards\":[{\"name\":\"Alice\",\"hp\":5},{\"name\":\"Old Grish\"}]},\"mergedChatCharacterIds\":[\"lib1\"],\"added\":true}";
    static readonly string MergeNoSetupExpected = "{\"patch\":{\"gameSetupConfig\":{\"fallback\":true,\"partyCharacterIds\":[\"p1\",\"p2\"]},\"gamePartyCharacterIds\":[\"p1\",\"p2\"],\"gameCharacterCards\":[{\"name\":\"Alice\"}]},\"mergedChatCharacterIds\":[\"p1\",\"p2\"],\"added\":true}";
    static readonly string RemoveExpected = "[{\"patch\":{\"gameSetupConfig\":{\"base\":true,\"partyCharacterIds\":[\"npc:old\",\"npc:x\"]},\"gamePartyCharacterIds\":[\"npc:old\",\"npc:x\"]},\"mergedChatCharacterIds\":[]},{\"patch\":{\"gameSetupConfig\":{\"fallback\":true,\"partyCharacterIds\":[\"lib1\"]},\"gamePartyCharacterIds\":[\"lib1\"]},\"mergedChatCharacterIds\":[\"lib1\"]},{\"patch\":{\"gameSetupConfig\":{\"partyCharacterIds\":[\"a\"]},\"gamePartyCharacterIds\":[\"a\"]},\"mergedChatCharacterIds\":[\"a\"]}]";
    static readonly string FallbackCardExpected = "[{\"name\":\"Alice\",\"shortDescription\":\"desc\",\"class\":\"Companion\",\"abilities\":[],\"strengths\":[],\"weaknesses\":[],\"extra\":{\"appearance\":\"app\",\"backstory\":\"back\"}},{\"name\":\"Bob\",\"shortDescription\":\"pers\",\"class\":\"Companion\",\"abilities\":[],\"strengths\":[],\"weaknesses\":[],\"extra\":{\"appearance\":\"app2\",\"backstory\":\"back2\"}},{\"name\":\"Charlie\",\"shortDescription\":\"Charlie joins the party.\",\"class\":\"Companion\",\"abilities\":[],\"strengths\":[],\"weaknesses\":[],\"extra\":{}},{\"name\":\"Dee\",\"shortDescription\":\"Dee joins the party.\",\"class\":\"Companion\",\"abilities\":[],\"strengths\":[],\"weaknesses\":[],\"extra\":{}},{\"name\":\"Eve\",\"shortDescription\":\"d\",\"class\":\"Companion\",\"abilities\":[],\"strengths\":[],\"weaknesses\":[],\"extra\":{\"appearance\":\"a\",\"backstory\":\"b\"}}]";
    static readonly string PartyNamesExpected = "[[\"Alice\",\"Bob\"],[],[]]";
    static readonly string PartySizeExpected = "[5,4,1,4,1]";

    static JsonObject O(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonArray A(string json) => JsonNode.Parse(json)!.AsArray();
    static JsonArray StrArr(IEnumerable<string> xs) => new(xs.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
    static bool Matches(string expected, JsonNode? actual) => JsonNode.Parse(expected)!.ToJsonString() == actual!.ToJsonString();
    static string Ser(JsonNode? n) => n is null ? "null" : n.ToJsonString();
    static JsonNode MergeJson(MergeRecruitResult r) => new JsonObject { ["patch"] = r.Patch, ["mergedChatCharacterIds"] = StrArr(r.MergedChatCharacterIds), ["added"] = r.Added };
    static JsonNode RemoveJson(RemoveMemberResult r) => new JsonObject { ["patch"] = r.Patch, ["mergedChatCharacterIds"] = StrArr(r.MergedChatCharacterIds) };

    [Fact]
    public void Party_roster_cards_and_companion_helpers_match_golden()
    {
        var pairs = new[] { ("Alice","Alice"),("Alice","alice"),("Alice","Alice Smith"),("Alice Smith","Alice Jones"),("Dr. Smith","Smith"),("Old Grish","Young Grish"),("Đặng Văn Tèo","Dang Van Teo"),("Строков Иван","Иван"),("","Alice"),("Al","Alice"),("Li Wei","Wei"),("Alice Bob","Bob Charlie"),("A B C","C B A"),("Jan 2","Jan"),("Mr. Tanaka","Mrs. Tanaka") };
        var likely = new JsonArray(pairs.Select(p => (JsonNode?)JsonValue.Create(PartyRosterCore.CharacterNamesLikelyMatch(p.Item1, p.Item2))).ToArray());
        Assert.True(Matches(LikelyExpected, likely), "likely: " + Ser(likely));
        var npcIds = new JsonArray(new[] { "Alice", " Bob  Smith ", "Nguyễn Văn A", "Đặng Tèo", "!!", "a-b c", "Élodie", " Строка ", "" }
            .Select(n => (JsonNode?)JsonValue.Create(PartyRosterCore.BuildPartyNpcId(n))).ToArray());
        Assert.True(Matches(NpcIdExpected, npcIds), "npcId: " + Ser(npcIds));

        var cards = A("[{\"name\":\"Alice\",\"id\":\"a\"},{\"name\":\"Alice Smith\",\"id\":\"as\"},{\"name\":\"Bob\",\"id\":\"b\"},{\"name\":\"Alice Jones\",\"id\":\"aj\"},{\"id\":\"noname\"}]");
        var findIdx = new JsonArray(new[] { "Alice","alice","Alice Smith","Alice Alice","Bob","Nobody","Smith","Alice Smith Jr","Bob B" }
            .Select(n => (JsonNode?)JsonValue.Create(PartyRosterCore.FindExistingGameCharacterCardIndex(cards, n))).ToArray());
        Assert.True(Matches(FindIdxExpected, findIdx), "findIdx: " + Ser(findIdx));

        var setup = O("{\"partyCharacterIds\":[\"lib1\",\"npc:bob\"],\"other\":1}");
        var stored = new JsonArray(
            StrArr(PartyRosterCore.GetStoredPartyCharacterIds(O("{\"gamePartyCharacterIds\":[\"a\",\" a \",\"\",3,\"b\",\"a\"]}"), setup, new[] { "chat1" })),
            StrArr(PartyRosterCore.GetStoredPartyCharacterIds(new JsonObject(), setup, new[] { "chat1", "chat1", "chat2" })),
            StrArr(PartyRosterCore.GetStoredPartyCharacterIds(O("{\"gamePartyCharacterIds\":\"bad\"}"), setup, Array.Empty<string>())),
            StrArr(PartyRosterCore.GetStoredPartyCharacterIds(new JsonObject(), new JsonObject(), Array.Empty<string>())));
        Assert.True(Matches(StoredExpected, stored), "stored: " + Ser(stored));

        var reconcile = new JsonArray(
            StrArr(PartyRosterCore.ReconcileGamePartyCharacterIds(O("{\"gamePartyCharacterIds\":[\"npc:x\",\"lib1\",\"npc:y\"]}"), O("{\"partyCharacterIds\":[]}"), new[] { "chat1", "chat2" })),
            StrArr(PartyRosterCore.ReconcileGamePartyCharacterIds(O("{\"gamePartyCharacterIds\":[\"npc:x\",\"lib1\",\"npc:y\"]}"), O("{\"partyCharacterIds\":[]}"), Array.Empty<string>())),
            StrArr(PartyRosterCore.ReconcileGamePartyCharacterIds(new JsonObject(), O("{\"partyCharacterIds\":[\"libA\",\"npc:n\"]}"), new[] { "libB" })));
        Assert.True(Matches(ReconcileExpected, reconcile), "reconcile: " + Ser(reconcile));

        var syncSetup = PartyRosterCore.SyncSetupConfigPartyIds(O("{\"a\":1,\"partyCharacterIds\":[\"old\"],\"b\":2}"), new[] { "new1", "npc:x" });
        Assert.True(Matches(SyncSetupExpected, syncSetup), "syncSetup: " + Ser(syncSetup));

        JsonObject BaseInput() => O("{\"current\":{\"gameSetupConfig\":{\"base\":true,\"partyCharacterIds\":[\"lib1\"]},\"gamePartyCharacterIds\":[\"lib1\",\"npc:old\"],\"gameCharacterCards\":[{\"name\":\"Alice\",\"hp\":5}],\"gameNpcs\":[{\"id\":\"n1\",\"name\":\"Old Grish\"}]},\"recruitId\":\"lib2\",\"recruitName\":\"Alice Smith\",\"nextCard\":{\"name\":\"Alice Smith\",\"hp\":9},\"existingCardIndex\":0,\"fallbackSetupConfig\":{\"fallback\":true},\"chatCharacterIds\":[\"lib9\"],\"npcToTrack\":null}");
        var merge1 = MergeJson(PartyRosterCore.MergeRecruitIntoGameMetadata(BaseInput()));
        Assert.True(Matches(Merge1Expected, merge1), "merge1: " + Ser(merge1));
        var input2 = BaseInput();
        input2["current"]!["gameCharacterCards"] = A("[{\"name\":\"Alice\",\"hp\":7}]");
        input2["recruitId"] = "lib1";
        var merge2 = MergeJson(PartyRosterCore.MergeRecruitIntoGameMetadata(input2));
        Assert.True(Matches(Merge2Expected, merge2), "merge2: " + Ser(merge2));
        var inputNew = BaseInput();
        inputNew["existingCardIndex"] = -1; inputNew["nextCard"] = O("{\"name\":\"New Member\"}");
        inputNew["recruitId"] = "lib3"; inputNew["recruitName"] = "New Member";
        inputNew["npcToTrack"] = O("{\"id\":\"npc-new\",\"name\":\"New Member\"}");
        var mergeNew = MergeJson(PartyRosterCore.MergeRecruitIntoGameMetadata(inputNew));
        Assert.True(Matches(MergeNewExpected, mergeNew), "mergeNew: " + Ser(mergeNew));
        var inputDup = BaseInput();
        inputDup["existingCardIndex"] = -1; inputDup["nextCard"] = O("{\"name\":\"Old Grish\"}");
        inputDup["recruitId"] = "npc:oldgrish"; inputDup["recruitName"] = "Old Grish";
        inputDup["npcToTrack"] = O("{\"id\":\"n1b\",\"name\":\"old grish\"}");
        var mergeDup = MergeJson(PartyRosterCore.MergeRecruitIntoGameMetadata(inputDup));
        Assert.True(Matches(MergeNpcDupExpected, mergeDup), "mergeNpcDup: " + Ser(mergeDup));
        var inputNoSetup = O("{\"current\":{\"gamePartyCharacterIds\":[\"p1\"],\"gameCharacterCards\":[]},\"recruitId\":\"p2\",\"recruitName\":\"Alice\",\"nextCard\":{\"name\":\"Alice\"},\"existingCardIndex\":-1,\"fallbackSetupConfig\":{\"fallback\":true},\"chatCharacterIds\":[]}");
        var mergeNoSetup = MergeJson(PartyRosterCore.MergeRecruitIntoGameMetadata(inputNoSetup));
        Assert.True(Matches(MergeNoSetupExpected, mergeNoSetup), "mergeNoSetup: " + Ser(mergeNoSetup));

        var removes = new JsonArray(
            RemoveJson(PartyRosterCore.RemoveMemberFromGameMetadata(O("{\"current\":{\"gameSetupConfig\":{\"base\":true,\"partyCharacterIds\":[\"lib1\",\"npc:old\"]},\"gamePartyCharacterIds\":[\"lib1\",\"npc:old\",\"npc:x\"]},\"removedId\":\"lib1\",\"fallbackSetupConfig\":{\"fallback\":true},\"chatCharacterIds\":[]}"))),
            RemoveJson(PartyRosterCore.RemoveMemberFromGameMetadata(O("{\"current\":{\"gamePartyCharacterIds\":[\"npc:x\",\"lib1\"]},\"removedId\":\"npc:x\",\"fallbackSetupConfig\":{\"fallback\":true},\"chatCharacterIds\":[\"chat\"]}"))),
            RemoveJson(PartyRosterCore.RemoveMemberFromGameMetadata(O("{\"current\":{},\"removedId\":\"none\",\"fallbackSetupConfig\":{\"partyCharacterIds\":[\"a\"]},\"chatCharacterIds\":[]}"))));
        Assert.True(Matches(RemoveExpected, removes), "remove: " + Ser(removes));

        var fallbackCards = new JsonArray(
            PartyRosterCore.BuildFallbackGameCharacterCard(O("{\"description\":\"  desc  \",\"extensions\":{\"appearance\":\"  app  \",\"backstory\":\"  back  \"},\"appearance\":\"x\",\"backstory\":\"y\"}"), "Alice"),
            PartyRosterCore.BuildFallbackGameCharacterCard(O("{\"description\":\"\",\"personality\":\"  pers  \",\"appearance\":\" app2 \",\"backstory\":\" back2 \"}"), "Bob"),
            PartyRosterCore.BuildFallbackGameCharacterCard(new JsonObject(), "Charlie"),
            PartyRosterCore.BuildFallbackGameCharacterCard(O("{\"description\":\" \",\"personality\":\"  \"}"), "Dee"),
            PartyRosterCore.BuildFallbackGameCharacterCard(O("{\"description\":\"d\",\"extensions\":{\"appearance\":\" \",\"backstory\":\"\"},\"appearance\":\" a \",\"backstory\":\" b \"}"), "Eve"));
        Assert.True(Matches(FallbackCardExpected, fallbackCards), "fallbackCard: " + Ser(fallbackCards));

        var meta = O("{\"gamePartyCharacterIds\":[\"npc:alice\",\"lib1\",\"npc:bob\",\"npc:missing\"],\"gameNpcs\":[{\"name\":\"Alice\"},{\"name\":\"Bob\"},{\"name\":\"Charlie\"},{\"name\":3}]}");
        var partyNames = new JsonArray(
            PartyRosterCore.StoryPartyNames(meta),
            PartyRosterCore.StoryPartyNames(new JsonObject()),
            PartyRosterCore.StoryPartyNames(O("{\"gamePartyCharacterIds\":\"x\",\"gameNpcs\":[]}")));
        Assert.True(Matches(PartyNamesExpected, partyNames), "partyNames: " + Ser(partyNames));
        var partySize = new JsonArray(
            PartyRosterCore.GamePartySize(meta),
            PartyRosterCore.GamePartySize(meta, new HashSet<string> { "lib1" }),
            PartyRosterCore.GamePartySize(new JsonObject()),
            PartyRosterCore.GamePartySize(O("{\"gamePartyCharacterIds\":[\"a\",\"a\",\"b\",\"\",3]}")),
            PartyRosterCore.GamePartySize(O("{\"gamePartyCharacterIds\":[\"a\",\"b\"]}"), new HashSet<string> { "a", "b" }));
        Assert.True(Matches(PartySizeExpected, partySize), "partySize: " + Ser(partySize));
    }
}
