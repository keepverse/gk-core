using System.Text.Json.Nodes;
using FusionRpg.Core.Characters;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

/// <summary>
/// W10 T10.2a parity with snapshot party temperament and character-name-match
/// pure helpers. Golden vectors from snapshot TS under Node 25.
/// </summary>
public class PartyTemperamentTests
{
    static readonly string ReadExpected = "[\"reckless\",\"honourable\",\"honourable\",\"honourable\",\"supportive\",null,null,null,null,null,null,null]";
    static readonly string TempsExpected = "[\"reckless\",\"cautious\",\"opportunistic\",\"protective\",\"supportive\",\"disciplined\",\"cowardly\",\"patient\",\"methodical\",\"coordinated\",\"arrogant\",\"cruel\",\"honourable\"]";
    static readonly string CardExpected = "[{\"current\":\"cautious\",\"initial\":\"arrogant\"},{\"current\":\"honourable\",\"initial\":\"honourable\"},null,null,null,null]";
    static readonly string FallbackExpected = "[\"methodical\",\"methodical\",\"methodical\",\"cautious\",\"reckless\",\"opportunistic\",\"cautious\",\"methodical\",\"protective\",\"protective\",\"protective\",\"reckless\",\"coordinated\",\"patient\",\"methodical\",\"cautious\",\"cautious\",\"cautious\",\"cautious\",\"methodical\",\"patient\",\"coordinated\",\"reckless\",\"coordinated\",\"opportunistic\",\"opportunistic\",\"opportunistic\",\"patient\",\"disciplined\",\"methodical\",\"patient\",\"opportunistic\"]";
    static readonly string WithKeptExpected = "[{\"temperament\":\"patient\",\"kept\":true},{\"category\":\"other\",\"temperament\":\"patient\",\"kept\":true},{\"kept\":true,\"mind\":\"instinct\",\"temperament\":\"cruel\"}]";
    static readonly string NamesMatchExpected = "[true,true,true,true,true,true,true,true,true,true,true,true,true,true,false,false,true,true]";
    static readonly string ShortFormExpected = "[true,true,true,true,false,true,false,true,false,false]";
    static readonly string FindNamedExpected = "[\"Alice\",\"Alice\",\"Alice Smith\",\"Alice Smith\",\"Bob\",null,null,\"Alice\"]";
    static readonly string HasExactExpected = "[true,true,true,false,true,false,false]";
    static readonly string WithCardExpected = "[{\"name\":\"Alice\",\"hp\":5},{\"name\":\"Alice\",\"hp\":5,\"temperament\":\"arrogant\",\"temperamentInitial\":\"cruel\"},{\"name\":\"Alice\",\"hp\":5,\"temperament\":\"arrogant\",\"temperamentInitial\":\"cruel\"},{\"name\":\"Alice\",\"hp\":5},{\"name\":\"Alice\"}]";
    static readonly string GameCardForExpected = "[1,null,2,3,null]";
    static readonly string KeepExpected = "{\"party\":[{\"name\":\"Alice\",\"aiHints\":{\"category\":\"other\",\"temperament\":\"patient\",\"kept\":true}},{\"name\":\"Bob\",\"aiHints\":{\"category\":\"other\",\"temperament\":\"cautious\",\"kept\":true}},{\"name\":\"Charlie\",\"aiHints\":{\"temperament\":\"coordinated\",\"kept\":true}},{\"name\":\"Dup\",\"aiHints\":{\"temperament\":\"protective\",\"kept\":true}},{\"name\":\"Stranger\"},{\"name\":\"  \"},{}],\"fresh\":[[\"bob\",\"cautious\"],[\"charlie smith\",\"coordinated\"],[\"dup\",\"protective\"]]}";
    static readonly string FreshCardsExpected = "{\"cards\":[{\"name\":\"Alice\",\"temperament\":\"patient\",\"temperamentInitial\":\"patient\",\"hp\":9},{\"name\":\"Bob\",\"temperament\":\"cautious\",\"temperamentInitial\":\"cautious\"},{\"name\":\"Charlie Smith\",\"temperament\":\"coordinated\",\"temperamentInitial\":\"coordinated\"},{\"name\":\"Dup\",\"temperament\":\"protective\",\"temperamentInitial\":\"protective\"},{\"name\":\"dup\",\"temperament\":\"protective\",\"temperamentInitial\":\"protective\"},{\"name\":\"NoTemp\",\"temperament\":\"bad\"},{}],\"changed\":true}";
    static readonly string FreshCardsManualExpected = "{\"cards\":[{\"name\":\"A\",\"temperament\":\"cautious\",\"temperamentInitial\":\"cautious\"},{\"name\":\"B\",\"temperament\":\"patient\",\"temperamentInitial\":\"patient\"},{\"name\":\"C\",\"temperament\":\"cruel\",\"temperamentInitial\":\"patient\"},{\"name\":\"D\",\"temperament\":\"rare\",\"temperamentInitial\":\"rare\"}],\"changed\":true}";
    static readonly string KeepEmptyExpected = "{\"party\":[],\"fresh\":[]}";

    sealed class Entry { public string? Name; public int Id; public Entry(string? name, int id) { Name = name; Id = id; } }
    static JsonNode? J(string json) => JsonNode.Parse(json);
    static JsonNode? Cl(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static string? S(string? value) => value;
    static JsonNode? SNode(string? value) => value is null ? null : JsonValue.Create(value);
    static bool Matches(string expected, JsonNode? actual) => JsonNode.Parse(expected)!.ToJsonString() == actual!.ToJsonString();
    static string Ser(JsonNode? n) => n is null ? "null" : n.ToJsonString();

    [Fact]
    public void Party_temperament_name_match_and_roster_helpers_match_golden()
    {
        var readInputs = new JsonNode?[] { "RECKLESS", " honourable ", "Honorable", "honorable", "Supportive", "fanatical", "eager", "", "  ", null, 3, true };
        var reads = new JsonArray(readInputs.Select(v => (JsonNode?)SNode(PartyTemperamentCore.ReadPartyTemperament(v))).ToArray());
        Assert.True(Matches(ReadExpected, reads), "read: " + Ser(reads));
        var temps = new JsonArray(PartyTemperamentCore.CombatPartyTemperaments.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
        Assert.True(Matches(TempsExpected, temps), "temps");

        JsonNode? CardJson(JsonObject? c)
        {
            if (c is null) return null;
            var t = PartyTemperamentCore.GameCardTemperament(c);
            return t is null ? null : new JsonObject { ["current"] = t.Current, ["initial"] = t.Initial };
        }
        var cards = new JsonArray(
            CardJson(JsonNode.Parse("{\"temperament\":\"Cautious\",\"temperamentInitial\":\"arrogant\"}")!.AsObject()),
            CardJson(JsonNode.Parse("{\"temperament\":\"honorable\"}")!.AsObject()),
            CardJson(JsonNode.Parse("{\"temperamentInitial\":\"cruel\"}")!.AsObject()),
            CardJson(JsonNode.Parse("{\"temperament\":\"bogus\",\"temperamentInitial\":\"rare\"}")!.AsObject()),
            CardJson(new JsonObject()),
            CardJson(null));
        Assert.True(Matches(CardExpected, cards), "card: " + Ser(cards));

        var fallback = new JsonArray();
        foreach (var gid in new[] { "game-1", "game-2", "abc/123", "" })
            foreach (var n in new[] { "Alice", "  Alice ", "alice", "Bob", "Nguyễn Văn A", "Élodie", "Строка", "" })
                fallback.Add(PartyTemperamentCore.PartyTemperamentFallback(gid, n));
        Assert.True(Matches(FallbackExpected, fallback), "fallback: " + Ser(fallback));

        var withKept = new JsonArray(
            PartyTemperamentCore.WithKeptTemperament(null, "patient"),
            PartyTemperamentCore.WithKeptTemperament(JsonNode.Parse("{\"category\":\"other\",\"temperament\":\"reckless\"}")!.AsObject(), "patient"),
            PartyTemperamentCore.WithKeptTemperament(JsonNode.Parse("{\"kept\":false,\"mind\":\"instinct\"}")!.AsObject(), "cruel"));
        Assert.True(Matches(WithKeptExpected, withKept), "withKept: " + Ser(withKept));

        var pairs = new[] { ("Alice","Alice"),("alice","ALICE"),("Dr. John Smith","John Smith"),("John Smith","Mr. Smith"),("Mr. Tanaka","Mrs. Tanaka"),("Mitsuru Kirijo","Ms. Kirijo"),("J. Smith","John Smith"),("J. Smith","Bob Smith"),("Li","Li"),("Li Wei","Wei"),("Old Grish","Grish"),("Old Grish","Young Grish"),("Đặng Văn Tèo","Dang Van Teo"),("Строков Иван","Иван"),("","Alice"),("Al","Alice"),("Alice Bob","Bob Charlie"),("Alice Bob","Bob") };
        var matches = new JsonArray(pairs.Select(p => (JsonNode?)JsonValue.Create(PartyTemperamentCore.CharacterNamesMatch(p.Item1, p.Item2))).ToArray());
        Assert.True(Matches(NamesMatchExpected, matches), "namesMatch: " + Ser(matches));
        var shortPairs = new[] { ("Alice","Alice"),("Alice","Alice Smith"),("Smith","Alice Smith"),("Mr. Smith","Alice Smith"),("Mr. Smith","Mrs. Smith"),("J. Smith","John Smith"),("J. Smith","Bob Smith"),("Li","Li Wei"),("Al","Alice"),("Dr. A. Smith","Smith") };
        var shortForm = new JsonArray(shortPairs.Select(p => (JsonNode?)JsonValue.Create(PartyTemperamentCore.IsShortFormOfCharacterName(p.Item1, p.Item2))).ToArray());
        Assert.True(Matches(ShortFormExpected, shortForm), "shortForm: " + Ser(shortForm));

        var entries = new List<Entry> { new("Alice",0), new("Alice Smith",1), new("Bob",2), new(null,3), new("",4) };
        var findNamed = new JsonArray(new[] { "alice","ALICE","Alice Smith","Smith","Bob","Nobody","","Dr. Alice Smith" }
            .Select(target =>
            {
                var found = PartyTemperamentCore.FindNamedEntry(entries, target, e => e.Name);
                return found is null ? null : (JsonNode?)JsonValue.Create(found.Name ?? "");
            }).ToArray());
        Assert.True(Matches(FindNamedExpected, findNamed), "findNamed: " + Ser(findNamed));
        var hasExact = new JsonArray(new[] { "alice","ALICE","Alice Smith","Smith","Bob","Nobody","" }.Select(t => (JsonNode?)JsonValue.Create(PartyTemperamentCore.HasExactNamedEntry(entries, t, e => e.Name))).ToArray());
        Assert.True(Matches(HasExactExpected, hasExact), "hasExact: " + Ser(hasExact));

        var withCard = new JsonArray(
            PartyTemperamentCore.WithCardTemperament(JsonNode.Parse("{\"name\":\"Alice\",\"temperament\":\"reckless\",\"hp\":5}")!.AsObject(), JsonNode.Parse("{\"temperament\":\"Cautious\"}")),
            PartyTemperamentCore.WithCardTemperament(JsonNode.Parse("{\"name\":\"Alice\",\"temperament\":\"reckless\",\"hp\":5}")!.AsObject(), JsonNode.Parse("{\"temperament\":\"Cautious\"}"), JsonNode.Parse("{\"temperament\":\"arrogant\",\"temperamentInitial\":\"cruel\"}")!.AsObject()),
            PartyTemperamentCore.WithCardTemperament(JsonNode.Parse("{\"name\":\"Alice\",\"hp\":5}")!.AsObject(), JsonNode.Parse("{\"temperament\":\"bogus\"}"), JsonNode.Parse("{\"temperament\":\"arrogant\",\"temperamentInitial\":\"cruel\"}")!.AsObject()),
            PartyTemperamentCore.WithCardTemperament(JsonNode.Parse("{\"name\":\"Alice\",\"hp\":5}")!.AsObject(), JsonNode.Parse("{\"temperament\":\"bogus\"}"), JsonNode.Parse("{\"temperament\":\"bogus\"}")!.AsObject()),
            PartyTemperamentCore.WithCardTemperament(JsonNode.Parse("{\"name\":\"Alice\",\"temperamentInitial\":\"patient\"}")!.AsObject(), null, null));
        Assert.True(Matches(WithCardExpected, withCard), "withCard: " + Ser(withCard));

        JsonObject Card(string json) => JsonNode.Parse(json)!.AsObject();
        var gcf = new JsonArray(
            PartyTemperamentCore.GameCardFor(new[] { Card("{\"name\":\"Alice\",\"id\":1}"), Card("{\"name\":\"Alice Smith\",\"id\":2}") }, "Alice")?["id"]?.GetValue<int>() is int v0 ? JsonValue.Create(v0) : null,
            PartyTemperamentCore.GameCardFor(new[] { Card("{\"name\":\"Alice Smith\",\"id\":2}"), Card("{\"name\":\"Alice Jones\",\"id\":1}") }, "Alice")?["id"]?.GetValue<int>() is int v1 ? JsonValue.Create(v1) : null,
            PartyTemperamentCore.GameCardFor(new[] { Card("{\"name\":\"Alice Smith\",\"id\":2}") }, "Alice")?["id"]?.GetValue<int>() is int v2 ? JsonValue.Create(v2) : null,
            PartyTemperamentCore.GameCardFor(new[] { Card("{\"name\":\"Alice-Jane\",\"id\":3}") }, "Alice Jane")?["id"]?.GetValue<int>() is int v3 ? JsonValue.Create(v3) : null,
            PartyTemperamentCore.GameCardFor(new[] { Card("{\"name\":\"Bob\",\"id\":4}") }, "Alice")?["id"]?.GetValue<int>() is int v4 ? JsonValue.Create(v4) : null);
        Assert.True(Matches(GameCardForExpected, gcf), "gcf: " + Ser(gcf));

        var cardsArr = JsonNode.Parse("[{\"name\":\"Alice\",\"temperament\":\"patient\",\"temperamentInitial\":\"patient\",\"hp\":9},{\"name\":\"Bob\"},{\"name\":\"Charlie Smith\"},{\"name\":\"Dup\"},{\"name\":\"dup\"},{\"name\":\"NoTemp\",\"temperament\":\"bad\"},{}]")!.AsArray();
        var partyArr = JsonNode.Parse("[{\"name\":\"Alice\",\"aiHints\":{\"category\":\"other\",\"temperament\":\"reckless\"}},{\"name\":\"Bob\",\"aiHints\":{\"category\":\"other\"}},{\"name\":\"Charlie\"},{\"name\":\"Dup\"},{\"name\":\"Stranger\"},{\"name\":\"  \"},{}]")!.AsArray();
        var kept = PartyTemperamentCore.KeepPartyTemperaments(partyArr, cardsArr, "game-9");
        var freshArr = new JsonArray(kept.FreshOrder.Select(k => (JsonNode?)new JsonArray(JsonValue.Create(k), JsonValue.Create(kept.Fresh[k]))).ToArray());
        var keepJson = new JsonObject { ["party"] = kept.Party, ["fresh"] = freshArr };
        Assert.True(Matches(KeepExpected, keepJson), "keep: " + Ser(keepJson));

        var freshCards = PartyTemperamentCore.CardsWithFreshTemperaments(cardsArr, kept.Fresh);
        var freshJson = new JsonObject { ["cards"] = freshCards.Cards, ["changed"] = freshCards.Changed };
        Assert.True(Matches(FreshCardsExpected, freshJson), "freshCards: " + Ser(freshJson));
        var manualFresh = new Dictionary<string, string> { ["a"]="cautious", ["b"]="patient", ["c"]="reckless", ["d"]="rare" };
        var manual = PartyTemperamentCore.CardsWithFreshTemperaments(JsonNode.Parse("[{\"name\":\"A\"},{\"name\":\"B\",\"temperament\":\"bogus\"},{\"name\":\"C\",\"temperament\":\"cruel\",\"temperamentInitial\":\"patient\"},{\"name\":\"D\"}]")!.AsArray(), manualFresh);
        var manualJson = new JsonObject { ["cards"] = manual.Cards, ["changed"] = manual.Changed };
        Assert.True(Matches(FreshCardsManualExpected, manualJson), "manual: " + Ser(manualJson));
        var emptyKept = PartyTemperamentCore.KeepPartyTemperaments(new JsonArray(), new JsonArray(), "g");
        var emptyJson = new JsonObject { ["party"] = emptyKept.Party, ["fresh"] = new JsonArray(emptyKept.FreshOrder.Select(k => (JsonNode?)new JsonArray(JsonValue.Create(k), JsonValue.Create(emptyKept.Fresh[k]))).ToArray()) };
        Assert.True(Matches(KeepEmptyExpected, emptyJson), "keepEmpty");
    }
}
