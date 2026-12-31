using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.4-1 parity with snapshot <c>shared/features/ext/society.ts</c> (deeds, regard,
/// triad, honour/renown/bands, grudge/grip/offer, betrayal pressure/step, faction state).
/// Golden vectors from snapshot TS under Node 25.
/// </summary>
public class SocietyCoreTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonArray Arr(string json) => JsonNode.Parse(json)!.AsArray();

    const string DeedsJson = """
    [
      {"eventId":"d1","ordinal":0,"kind":"helped","by":"a","toward":"b","weight":15,"day":1,"visibility":"public"},
      {"eventId":"d2","ordinal":1,"kind":"threatened","by":"b","toward":"a","weight":-20,"day":2,"visibility":"public"},
      {"eventId":"d3","ordinal":2,"kind":"betrayed","by":"a","toward":"b","weight":0,"day":10,"visibility":"gm"},
      {"eventId":"d4","ordinal":3,"kind":"promise_kept","by":"a","toward":"c","weight":12,"day":4,"visibility":"public"},
      {"eventId":"d5","ordinal":4,"kind":"ignored","by":"c","toward":"b","weight":-5,"day":5,"visibility":"public"},
      {"eventId":"d6","ordinal":5,"kind":"met","by":"a","toward":"b","weight":3,"day":30,"visibility":"public"}
    ]
    """;

    static JsonObject State(string extra = "{}")
    {
        var state = Obj("{\"seed\":42,\"day\":20,\"deeds\":" + DeedsJson + ",\"obligations\":[],\"bindings\":[]}");
        foreach (var pair in Obj(extra))
            state[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
        return state;
    }

    [Fact]
    public void Deed_weights_creation_regard_triad_tables_match_golden()
    {
        Assert.Equal(new (string, double)[]
        {
            ("helped", 15), ("killed_ally", -50), ("promise_broken", -20), ("spurned", -15), ("married", 30),
            ("unknown", 0), ("toString", 0), ("constructor", 0), ("__proto__", 0), ("", 0),
        }, new[] { "helped", "killed_ally", "promise_broken", "spurned", "married", "unknown", "toString", "constructor", "__proto__", "" }
            .Select(k => (k, SocietyCore.DeedWeight(k))).ToArray());
        Assert.Equal(15, SocietyCore.DeedWeightFor("helped"));
        Assert.Equal(0, SocietyCore.DeedWeightFor(null));

        var c0 = SocietyCore.CreateDeedEntry(Obj("{\"eventId\":\"e1\",\"kind\":\"helped\",\"by\":\"pc\",\"toward\":\"n1\",\"day\":2,\"visibility\":\"public\"}"));
        Assert.Equal("{\"eventId\":\"e1\",\"kind\":\"helped\",\"by\":\"pc\",\"toward\":\"n1\",\"day\":2,\"visibility\":\"public\",\"ordinal\":0,\"weight\":15}", c0.ToJsonString());
        var c1 = SocietyCore.CreateDeedEntry(Obj("{\"eventId\":\"e2\",\"kind\":\"spurned\",\"by\":\"n1\",\"toward\":\"pc\",\"day\":3,\"visibility\":\"gm\",\"ordinal\":7}"));
        Assert.Equal("{\"eventId\":\"e2\",\"kind\":\"spurned\",\"by\":\"n1\",\"toward\":\"pc\",\"day\":3,\"visibility\":\"gm\",\"ordinal\":7,\"weight\":-15}", c1.ToJsonString());
        var c2 = SocietyCore.CreateDeedEntry(Obj("{\"eventId\":\"e3\",\"kind\":\"unknown\",\"by\":\"a\",\"toward\":\"b\",\"day\":0,\"visibility\":\"public\",\"weight\":99}"));
        Assert.Equal("{\"eventId\":\"e3\",\"kind\":\"unknown\",\"by\":\"a\",\"toward\":\"b\",\"day\":0,\"visibility\":\"public\",\"weight\":0,\"ordinal\":0}", c2.ToJsonString());

        Assert.Equal(5.477817268110812, SocietyCore.BaseRegard(42, "pc", "n1"));
        Assert.Equal(5.477817268110812, SocietyCore.BaseRegard(42, "n1", "pc"));
        Assert.Equal(-3.415391016751528, SocietyCore.BaseRegard(7, "a", "b"));
        Assert.Equal(12.15268720407039, SocietyCore.BaseRegard(-5, "b", "a"));
        Assert.Equal(9.569046986289322, SocietyCore.BaseRegard(double.NaN, "x", "y"));

        var deeds = Arr(DeedsJson);
        Assert.Equal(-25.396766318738948, SocietyCore.RegardCore(deeds, 42, 20, "a", "b"));
        Assert.Equal(-22.56886682458574, SocietyCore.RegardCore(deeds, 42, 40, "a", "b"));
        Assert.Equal(-18.918007564092697, SocietyCore.RegardCore(deeds, 42, 20, "b", "a"));
        Assert.Equal(7.1405186961924905, SocietyCore.RegardCore(deeds, 42, 20, "a", "c"));
        Assert.Equal(2.9704882047316987, SocietyCore.RegardCore(deeds, 42, 20, "c", "b"));
        Assert.Equal(0.4098929185420275, SocietyCore.RegardCore(deeds, 42, 0, "a", "b"));
        var oddDeed = Arr("[{\"eventId\":\"x\",\"ordinal\":0,\"kind\":\"helped\",\"by\":\"a\",\"toward\":\"b\",\"weight\":-1,\"day\":5,\"visibility\":\"public\"}]");
        Assert.Equal(-0.5620234677346237, SocietyCore.RegardCore(oddDeed, 42, 20, "a", "b"));

        Assert.Equal(new[] { "c", "c", "c", "b", null, null, "x" }, new[]
        {
            SocietyCore.TopNeighbour(deeds, 42, 20, "a"),
            SocietyCore.TopNeighbour(deeds, 42, 40, "a"),
            SocietyCore.TopNeighbour(deeds, 42, 20, "b"),
            SocietyCore.TopNeighbour(deeds, 42, 20, "c"),
            SocietyCore.TopNeighbour(deeds, 42, 20, "z"),
            SocietyCore.TopNeighbour(new JsonArray(), 42, 20, "a"),
            SocietyCore.TopNeighbour(Arr("[{\"eventId\":\"t1\",\"ordinal\":0,\"kind\":\"met\",\"by\":\"a\",\"toward\":\"x\",\"weight\":0,\"day\":1,\"visibility\":\"public\"},{\"eventId\":\"t2\",\"ordinal\":0,\"kind\":\"met\",\"by\":\"a\",\"toward\":\"y\",\"weight\":0,\"day\":1,\"visibility\":\"public\"}]"), 42, 20, "a"),
        }.ToArray());

        Assert.Equal(new[] { 0.053027066406764904, 0, 0, -0.07438862540395479, 0, 0, 0 }, new[]
        {
            SocietyCore.Triad(deeds, 42, 20, "a", "b"), SocietyCore.Triad(deeds, 42, 20, "a", "a"),
            SocietyCore.Triad(deeds, 42, 20, "a", "c"), SocietyCore.Triad(deeds, 42, 20, "b", "a"),
            SocietyCore.Triad(deeds, 42, 20, "b", "c"), SocietyCore.Triad(deeds, 42, 20, "z", "b"),
            SocietyCore.Triad(deeds, 42, 20, "c", "c"),
        }.ToArray());
    }

    [Fact]
    public void Regard_honour_renown_bands_grudge_grip_offer_pressure_step_match_golden()
    {
        Assert.Equal(new[] { 35.0, 35.0, 35.0, 0.0, -25.34373925233218, -25.35700593746442, 0.0 }, new[]
        {
            SocietyCore.Regard(State("{\"pcRegard\":{\"n1\":35}}"), "pc", "n1"),
            SocietyCore.Regard(State("{\"pcRegard\":{\"n1\":35}}"), "n1", "pc"),
            SocietyCore.Regard(State("{\"pcRegard\":{\"n1\":35}}"), "party", "n1"),
            SocietyCore.Regard(State(), "pc", "n1"),
            SocietyCore.Regard(State(), "a", "b"),
            SocietyCore.Regard(State("{\"day\":25}"), "a", "b"),
            SocietyCore.Regard(State("{\"pcRegard\":{\"n1\":null}}"), "pc", "n1"),
        }.ToArray());

        Assert.Equal(10.0757313426584, SocietyCore.HonourBase(42, "a"));
        Assert.Equal(99.58695222157985, SocietyCore.HonourBase(7, "pc"));
        Assert.Equal(85.96250277478248, SocietyCore.HonourBase(-3, ""));
        var honourDeeds = DeedsJson.TrimEnd(']') + ",{\"eventId\":\"h1\",\"ordinal\":6,\"kind\":\"betrayed\",\"by\":\"a\",\"toward\":\"b\",\"weight\":-40,\"day\":3,\"visibility\":\"public\"},{\"eventId\":\"h2\",\"ordinal\":7,\"kind\":\"abandoned\",\"by\":\"a\",\"toward\":\"b\",\"weight\":-30,\"day\":4,\"visibility\":\"gm\"},{\"eventId\":\"h3\",\"ordinal\":8,\"kind\":\"promise_broken\",\"by\":\"a\",\"toward\":\"b\",\"weight\":-20,\"day\":5,\"visibility\":\"public\"}]";
        Assert.Equal(0, SocietyCore.Honour(Obj("{\"seed\":42,\"day\":40,\"deeds\":" + honourDeeds + ",\"obligations\":[],\"bindings\":[]}"), "a"));
        Assert.Equal(10.0757313426584, SocietyCore.Honour(State("{\"day\":2}"), "a"));
        Assert.Equal(100, SocietyCore.Honour(State("{\"day\":40,\"authorHonour\":{\"a\":150}}"), "a"));

        Assert.Equal(8, SocietyCore.RenownFromMilestones(Arr("[{\"kind\":\"realm\"},{\"kind\":\"mastery\"},{},{\"kind\":\"x\",\"weight\":5},{\"weight\":0},{\"kind\":\"mastery\",\"weight\":-2}]")));
        Assert.Equal(0, SocietyCore.RenownFromMilestones(new JsonArray()));

        Assert.Equal(new[] { "devoted", "devoted", "allied", "allied", "friendly", "neutral", "neutral", "unfriendly", "unfriendly", "hostile", "enemy", "enemy" },
            new[] { 100.0, 80, 79.9, 50, 20, 19, -20, -20.1, -50, -80, -80.1, -100 }.Select(SocietyCore.BandOf).ToArray());
        Assert.Equal(new[] { 0.0, 0, 0, 0.016666666666666666, 0.5, 1, 1, 1 },
            new[] { 100.0, 0, -20, -21, -50, -80, -100, -120 }.Select(SocietyCore.Grudge01).ToArray());

        var obligations = "[{\"id\":\"o1\",\"kind\":\"debt\",\"fromId\":\"a\",\"toId\":\"b\",\"status\":\"open\"},{\"id\":\"o2\",\"kind\":\"favor\",\"fromId\":\"a\",\"toId\":\"b\",\"status\":\"open\"},{\"id\":\"o3\",\"kind\":\"debt\",\"fromId\":\"a\",\"toId\":\"b\",\"status\":\"closed\"},{\"id\":\"o4\",\"kind\":\"debt\",\"fromId\":\"c\",\"toId\":\"d\",\"status\":\"open\"},{\"id\":\"o5\",\"kind\":\"favor\",\"fromId\":\"b\",\"toId\":\"d\",\"status\":\"open\"}]";
        var withObligations = State("{\"obligations\":" + obligations + "}");
        Assert.Equal(0.6000000000000001, SocietyCore.Grip01(withObligations, "a", "b"));
        Assert.Equal(0, SocietyCore.Grip01(withObligations, "a", "c"));
        Assert.Equal(0.4, SocietyCore.Grip01(withObligations, "c", "d"));
        Assert.Equal(0, SocietyCore.Grip01(State(), "pc", "n1"));

        Assert.Equal(0.07140518696192491, SocietyCore.Offer01(State(), "a"));
        Assert.Equal(0.07830070136114956, SocietyCore.Offer01(State(), "b"));
        Assert.Equal(0.029704882047316986, SocietyCore.Offer01(State(), "c"));
        Assert.Equal(0, SocietyCore.Offer01(State(), "z"));
        Assert.Equal(0.07140518696192491, SocietyCore.Offer01(State("{\"factions\":{\"a\":\"f1\",\"b\":\"f1\",\"c\":\"f2\"}}"), "a"));
        Assert.Equal(0, SocietyCore.Offer01(State("{\"factions\":{\"a\":\"f1\",\"b\":\"f1\",\"c\":\"f1\"}}"), "a"));
        Assert.Equal(0.07140518696192491, SocietyCore.Offer01(State("{\"factions\":{\"a\":\"\",\"b\":\"\",\"c\":\"\"}}"), "a"));

        Assert.Equal(new[] { 9.0, 4.0, 4.0, 11.0 }, new[]
        {
            SocietyCore.BetrayalPressure(State(), "a", "b"),
            SocietyCore.BetrayalPressure(withObligations, "a", "b"),
            SocietyCore.BetrayalPressure(State("{\"obligations\":" + obligations + ",\"authorHonour\":{\"a\":0}}"), "a", "b"),
            SocietyCore.BetrayalPressure(State("{\"day\":40,\"deeds\":[{\"eventId\":\"p\",\"ordinal\":0,\"kind\":\"betrayed\",\"by\":\"a\",\"toward\":\"b\",\"weight\":-40,\"day\":1,\"visibility\":\"public\"},{\"eventId\":\"q\",\"ordinal\":1,\"kind\":\"killed_ally\",\"by\":\"b\",\"toward\":\"a\",\"weight\":-50,\"day\":1,\"visibility\":\"public\"}],\"obligations\":" + obligations + ",\"authorHonour\":{\"a\":10}}"), "a", "b"),
        }.ToArray());

        foreach (var pressure in new[] { 0.0, 14, 15, 25, 44, 45, 59, 60, 100 })
        foreach (var days in new[] { 0.0, 20, 21, 30 })
        foreach (var witness in new[] { false, true })
        {
            string expected;
            if (pressure >= 60 && days >= 21) expected = "betray";
            else if (pressure >= 45 && days >= 21 && witness) expected = "expose";
            else if (pressure >= 25) expected = "brew";
            else if (pressure < 15 && days >= 30) expected = "fade";
            else expected = "none";
            Assert.Equal(expected, SocietyCore.BetrayalStep(pressure, days, witness));
        }
    }

    [Fact]
    public void Faction_state_rules_match_golden()
    {
        var empty = SocietyCore.CreateFactionState();
        Assert.Equal("{\"claims\":[],\"wars\":[],\"truces\":[],\"grudges\":[],\"ranks\":{},\"purses\":{},\"goals\":{}}", empty.ToJsonString());

        var factionBase = SocietyCore.CreateFactionState();
        factionBase["claims"] = Arr("[{\"faction\":\"f1\",\"placeId\":\"p1\",\"sinceDay\":1,\"causeRef\":\"c1\"},{\"faction\":\"f2\",\"placeId\":\"p1\",\"sinceDay\":2,\"causeRef\":\"c2\"}]");
        factionBase["wars"] = Arr("[{\"a\":\"f1\",\"b\":\"f2\",\"fromDay\":3,\"causeRef\":\"w\"},{\"a\":\"f2\",\"b\":\"f3\",\"fromDay\":1,\"toDay\":5,\"causeRef\":\"w2\"}]");
        factionBase["truces"] = Arr("[{\"a\":\"f1\",\"b\":\"f2\",\"fromDay\":4,\"causeRef\":\"t\"},{\"a\":\"f2\",\"b\":\"f3\",\"fromDay\":2,\"untilDay\":10,\"causeRef\":\"t2\"}]");
        var atWar = new[]
        {
            SocietyCore.FactionAtWar(factionBase, "f1", "f2", 4),
            SocietyCore.FactionAtWar(factionBase, "f1", "f2", 3),
            SocietyCore.FactionAtWar(factionBase, "f2", "f3", 10),
            SocietyCore.FactionAtWar(factionBase, "f2", "f3", 11),
            SocietyCore.FactionAtWar(factionBase, "f2", "f3", 6),
            SocietyCore.FactionAtWar(factionBase, "f1", "f1", 5),
            SocietyCore.FactionAtWar(factionBase, "", "f2", 5),
        };
        Assert.Equal(new[] { false, true, false, false, false, false, false }, atWar);

        Assert.Equal(factionBase.ToJsonString(), SocietyCore.ClaimPlace(factionBase, "f1", "p1", 9, "c").ToJsonString());
        Assert.Equal("claim limit", Assert.Throws<InvalidOperationException>(() => SocietyCore.ClaimPlace(factionBase, "f3", "p1", 9, "c")).Message);
        Assert.Equal("claim requires causeRef", Assert.Throws<InvalidOperationException>(() => SocietyCore.ClaimPlace(factionBase, "f3", "p2", 9, "   ")).Message);
        Assert.Equal("{\"claims\":[{\"faction\":\"f1\",\"placeId\":\"p1\",\"sinceDay\":5,\"causeRef\":\"cause\"}],\"wars\":[],\"truces\":[],\"grudges\":[],\"ranks\":{},\"purses\":{},\"goals\":{}}",
            SocietyCore.ClaimPlace(SocietyCore.CreateFactionState(), "f1", "p1", 5, "cause").ToJsonString());

        Assert.Equal("{\"claims\":[],\"wars\":[{\"a\":\"f1\",\"b\":\"f2\",\"fromDay\":5,\"causeRef\":\"w\"}],\"truces\":[],\"grudges\":[],\"ranks\":{},\"purses\":{},\"goals\":{}}",
            SocietyCore.SetFactionRelation(SocietyCore.CreateFactionState(), Obj("{\"a\":\"f1\",\"b\":\"f2\",\"relation\":\"war\",\"day\":5,\"causeRef\":\"w\"}")).ToJsonString());
        var truce = SocietyCore.SetFactionRelation(factionBase, Obj("{\"a\":\"f1\",\"b\":\"f2\",\"relation\":\"truce\",\"day\":6,\"causeRef\":\"t\",\"untilDay\":9}"));
        Assert.Equal("[{\"a\":\"f1\",\"b\":\"f2\",\"fromDay\":4,\"causeRef\":\"t\"},{\"a\":\"f2\",\"b\":\"f3\",\"fromDay\":2,\"untilDay\":10,\"causeRef\":\"t2\"},{\"a\":\"f1\",\"b\":\"f2\",\"fromDay\":6,\"untilDay\":9,\"causeRef\":\"t\"}]",
            truce["truces"]!.ToJsonString());
        Assert.Equal("{\"claims\":[],\"wars\":[],\"truces\":[{\"a\":\"a\",\"b\":\"b\",\"fromDay\":1,\"causeRef\":\"t\"}],\"grudges\":[],\"ranks\":{},\"purses\":{},\"goals\":{}}",
            SocietyCore.SetFactionRelation(SocietyCore.CreateFactionState(), Obj("{\"a\":\"a\",\"b\":\"b\",\"relation\":\"truce\",\"day\":1,\"causeRef\":\"t\"}")).ToJsonString());
        Assert.Equal("relation change requires causeRef", Assert.Throws<InvalidOperationException>(() => SocietyCore.SetFactionRelation(SocietyCore.CreateFactionState(), Obj("{\"a\":\"a\",\"b\":\"a\",\"relation\":\"war\",\"day\":1,\"causeRef\":\"w\"}"))).Message);
        Assert.Equal("relation change requires causeRef", Assert.Throws<InvalidOperationException>(() => SocietyCore.SetFactionRelation(SocietyCore.CreateFactionState(), Obj("{\"a\":\"a\",\"b\":\"b\",\"relation\":\"war\",\"day\":1,\"causeRef\":\"  \"}"))).Message);

        var claims2 = Arr("[{\"faction\":\"a\",\"placeId\":\"p\",\"sinceDay\":1,\"causeRef\":\"c\"},{\"faction\":\"b\",\"placeId\":\"p\",\"sinceDay\":1,\"causeRef\":\"c\"}]");
        var warsDup = Arr("[{\"a\":\"x\",\"b\":\"y\",\"fromDay\":1,\"causeRef\":\"c\"},{\"a\":\"y\",\"b\":\"x\",\"fromDay\":2,\"causeRef\":\"c\"}]");
        var limitState = SocietyCore.CreateFactionState();
        limitState["claims"] = claims2;
        limitState["wars"] = warsDup;
        Assert.Equal(new[] { "claims 2 > 1" }, SocietyCore.SocialLimitIssues(limitState, 1, 1).ToArray());

        var relationState = SocietyCore.CreateFactionState();
        relationState["wars"] = Arr("[{\"a\":\"x\",\"b\":\"y\",\"fromDay\":1,\"toDay\":5,\"causeRef\":\"c\"}]");
        relationState["truces"] = Arr("[{\"a\":\"x\",\"b\":\"y\",\"fromDay\":1,\"causeRef\":\"c\"}]");
        Assert.Empty(SocietyCore.SocialLimitIssues(relationState, 5, 1));
        Assert.Empty(SocietyCore.SocialLimitIssues(relationState, 5, 1, 4));
        Assert.Empty(SocietyCore.SocialLimitIssues(relationState, 5, 1, 5));
        Assert.Empty(SocietyCore.SocialLimitIssues(relationState, 5, 1, 6));
        var limitBreach = SocietyCore.CreateFactionState();
        limitBreach["wars"] = Arr("[{\"a\":\"x\",\"b\":\"y\",\"fromDay\":1,\"causeRef\":\"c\"}]");
        var relations2 = SocietyCore.CreateFactionState();
        relations2["wars"] = Arr("[{\"a\":\"x\",\"b\":\"y\",\"fromDay\":1,\"causeRef\":\"c\"}]");
        relations2["truces"] = Arr("[{\"a\":\"x\",\"b\":\"y\",\"fromDay\":1,\"causeRef\":\"c\"}]");
        Assert.Equal(new[] { "faction pairs 1 > 0" }, SocietyCore.SocialLimitIssues(relations2, 5, 0).ToArray());
        Assert.Empty(SocietyCore.SocialLimitIssues(limitBreach, 5, 1));
    }
}
