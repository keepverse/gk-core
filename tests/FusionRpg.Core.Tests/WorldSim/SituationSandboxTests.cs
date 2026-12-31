using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-4a parity with snapshot <c>shared/features/ext/situation.ts</c> (six profiles,
/// validation, sustenance/decks/routes/montage/price) and the pure sandbox helpers
/// (<c>overlaysFromMeta</c>, <c>modeViewForMeta</c>, <c>canTravel</c>). Golden vectors
/// executed from snapshot TS under Node 25 (U3).
/// </summary>
public class SituationSandboxTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static SituationProfile P(string kind) => Situation.FindProfile(kind)!;
    static SituationGoal G(string kind) => new(kind);
    static JsonArray Arr(IEnumerable<string> values)
    {
        var a = new JsonArray();
        foreach (var v in values) a.Add(v);
        return a;
    }

    [Fact]
    public void Builtin_profiles_validation_sustenance_and_decks_match_golden()
    {
        Assert.Equal(new[] { "imprisoned", "enslaved", "furnace", "hostage", "indentured", "restrained" },
            Situation.BuiltinProfiles.Select(p => p.Kind).ToArray());
        Assert.Empty(Situation.ValidateProfiles());
        Assert.Equal(new[] { 7, 7, 7, 6, 7, 6 }, Situation.BuiltinProfiles.Select(p => p.Decisions.Count).ToArray());
        Assert.Equal(new[] { 6, 6, 6, 6, 6, 6 }, Situation.BuiltinProfiles.Select(p => p.Routes.Count).ToArray());
        Assert.Equal(new[] { 6, 6, 6, 6, 6, 6 }, Situation.BuiltinProfiles.Select(p => p.DefaultDeck.Count).ToArray());
        Assert.All(Situation.BuiltinProfiles, p =>
        {
            Assert.Equal("byCaptorGoal", p.SustenanceRule);
            Assert.Equal(new[] { "comply", "resist", "observe", "halt" }, p.AllowedVerbs!.ToArray());
            Assert.Equal(6, p.MaxScenes);
            Assert.All(p.Routes, r => Assert.True(r.Evidence.Count > 0 && r.Threshold > 0));
        });
        var imp = P("imprisoned");
        Assert.Equal(new[] { ("escape", "escape", "plan_escape", 7.0, 4.0), ("release", "release", "bargain", 6.0, 3.0), ("ransom", "ransom", "bargain", 6.0, 3.0), ("rescue", "rescue", "call_out", 6.0, 3.0), ("bargain", "bargain", "bargain", 5.0, 3.0), ("revolt", "revolt", "resist", 8.0, 5.0) },
            imp.Routes.Select(r => (r.Id, r.Kind, r.Verb, r.Difficulty, r.Threshold)).ToArray());
        Assert.Equal(new[] { "escape", "release", "ransom", "rescue", "bargain", "revolt" }, imp.Routes.Select(r => r.Id).ToArray());
        Assert.Equal(new[] { "guard:schedule" }, imp.Routes[0].Evidence.ToArray());
        var hostage = P("hostage");
        Assert.Equal(new[] { "release", "ransom", "rescue", "escape", "bargain", "revolt" }, hostage.Routes.Select(r => r.Id).ToArray());
        Assert.Equal(new[] { "trade", "earn" }, hostage.DeckByGoal.Keys.ToArray());
        Assert.Equal(6, hostage.DeckByGoal["trade"].Count);
        var indentured = P("indentured");
        Assert.Equal(new[] { "earn", "trade" }, indentured.DeckByGoal.Keys.ToArray());
        Assert.Equal(new[] { "comply", "resist", "endure", "call_out", "hide", "plan_escape" }, P("restrained").Decisions.ToArray());
        Assert.Equal("rope:knot", P("restrained").Routes[0].Evidence[0]);

        SituationProfile Bad(string kind = "x", string[]? decisions = null, SituationRoute[]? routes = null,
            string[]? defaultDeck = null, string[]? allowedVerbs = null, IReadOnlyDictionary<string, IReadOnlyList<string>>? decks = null) => new()
        {
            Kind = kind, Decisions = decisions ?? new[] { "a", "b" }, Routes = routes ?? Array.Empty<SituationRoute>(),
            SustenanceRule = "byCaptorGoal", DeckByGoal = decks ?? new Dictionary<string, IReadOnlyList<string>>(),
            DefaultDeck = defaultDeck ?? new[] { "1", "2" }, AllowedVerbs = allowedVerbs ?? new[] { "comply" },
        };
        Assert.Equal(new[]
        {
            "x: needs >=3 distinct decisions, has 2", "x: routes must not be empty",
            "x: defaultDeck must be 6-8 cards", "x: allowedVerbs must keep `halt`",
        }, Situation.ProfileIssues(Bad()).ToArray());
        var routeBad = new SituationRoute("r", "escape", "", Array.Empty<string>(), 5, 1.5);
        var deckSmall = new Dictionary<string, IReadOnlyList<string>>
        {
            ["earn"] = new[] { "1" }, ["ok"] = new[] { "1", "2", "3", "4", "5", "6" },
        };
        var issues2 = Situation.ProfileIssues(Bad(decisions: new[] { "a", "b", "b" }, routes: new[] { routeBad },
            defaultDeck: new[] { "1", "2", "3", "4", "5", "6" }, allowedVerbs: new[] { "halt", "x" }, decks: deckSmall));
        Assert.Equal(new[] { "x: needs >=3 distinct decisions, has 2", "x: goal decks must have 6-8 cards", "x: every route needs a `verb`" }, issues2.ToArray());
        Assert.Equal(new[] { "x: every route needs a `verb`" },
            Situation.ProfileIssues(Bad(decisions: new[] { "a", "b", "c" },
                routes: new[] { new SituationRoute("r", "escape", "go", Array.Empty<string>(), 5, 0) },
                defaultDeck: new[] { "1", "2", "3", "4", "5", "6" }, allowedVerbs: new[] { "halt" })).ToArray());
        Assert.Equal(new[] { "x: defaultDeck must be 6-8 cards" },
            Situation.ProfileIssues(new SituationProfile
            {
                Kind = "x", Decisions = new[] { "a", "b", "c" },
                Routes = new[] { new SituationRoute("r", "escape", "go", Array.Empty<string>(), 5, 2) },
                DefaultDeck = new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9" }, AllowedVerbs = null,
            }).ToArray());

        Assert.Equal(new[] { "fed", "starved", "half", "half", "starved", "starved", "half", "half", "half" },
            new[]
            {
                Situation.SustenanceFor("fed", new[] { G("earn") }),
                Situation.SustenanceFor("starved", Array.Empty<SituationGoal>()),
                Situation.SustenanceFor("byCaptorGoal", new[] { G("earn") }),
                Situation.SustenanceFor("byCaptorGoal", new[] { G("trade") }),
                Situation.SustenanceFor("byCaptorGoal", new[] { G("train") }),
                Situation.SustenanceFor("byCaptorGoal", new[] { G("seek") }),
                Situation.SustenanceFor("byCaptorGoal", new[] { G("other") }),
                Situation.SustenanceFor("byCaptorGoal", Array.Empty<SituationGoal>()),
                Situation.SustenanceFor("half", new[] { G("earn") }),
            }.ToArray());

        Assert.Equal(new[] { "interrogation", "transfer-order", "courtyard-walk", "cell-politics", "guard-bribe", "sick-cellmate" },
            Situation.DeckForGoal(imp, new[] { G("seek") }).ToArray());
        Assert.Equal(new[] { "interrogation", "cell-politics", "guard-bribe", "courtyard-walk", "transfer-order", "sick-cellmate" },
            Situation.DeckForGoal(imp, new[] { G("earn") }).ToArray());
        Assert.Equal(imp.DefaultDeck.ToArray(), Situation.DeckForGoal(imp, Array.Empty<SituationGoal>()).ToArray());
        Assert.Equal(new[] { "labor-quota", "owner-visit", "hidden-strength", "camp-bond", "sabotage-tools", "escape-window" },
            Situation.DeckForGoal(P("enslaved"), new[] { G("trade"), G("seek") }).ToArray());

        Assert.Empty(Situation.LearnableRoutes(imp, Array.Empty<string>(), "pc"));
        Assert.Equal(new[] { "escape" }, Situation.LearnableRoutes(imp, new[] { "guard:schedule@pc" }, "pc").Select(r => r.Id).ToArray());
        Assert.Equal(new[] { "escape" }, Situation.LearnableRoutes(imp, new[] { "guard:schedule" }, "pc").Select(r => r.Id).ToArray());
        Assert.Equal(new[] { "escape", "bargain" }, Situation.LearnableRoutes(imp, new[] { "guard:schedule", "captor:need" }, "pc").Select(r => r.Id).ToArray());
        Assert.Empty(Situation.LearnableRoutes(imp, new[] { "guard:schedule@pc", "captor:need@pc" }));
        Assert.Equal(new[] { "escape", "bargain" }, Situation.LearnableRoutes(imp, new[] { "guard:schedule@pc", "captor:need" }, "pc").Select(r => r.Id).ToArray());
        Assert.Equal(new[] { "release", "ransom", "rescue", "bargain", "revolt" },
            Situation.HiddenRoutes(imp, new[] { "guard:schedule@pc" }, "pc").Select(r => r.Id).ToArray());
        Assert.Null(Situation.FindProfile("bogus"));
    }

    [Fact]
    public void Montage_segments_and_price_match_golden()
    {
        var earn = new[] { G("earn") };
        var seek = new[] { G("seek") };
        var trade = new[] { G("trade") };
        var train = new[] { G("train") };

        MontageSegmentsResult Seg(double days, string? rule, params CaptorGoalsDay[] daysGoals) =>
            Situation.MontageSegments(days, rule, daysGoals);

        (bool Ok, string? Code, string? Message, string? Segments) Summ(MontageSegmentsResult r) =>
            (r.Ok, r.Code, r.Message, r.Segments is null ? null : string.Join(",", r.Segments.Select(s => $"{Js(s.Days)}:{s.Sustenance}")));
        static string Js(double v) => v.ToString("0.###");

        Assert.Equal((true, null, null, "3:half"), Summ(Seg(3, "byCaptorGoal", new CaptorGoalsDay(0, earn))));
        Assert.Equal((false, "bad_proposal", "days must be positive", null), Summ(Seg(0, "byCaptorGoal")));
        Assert.Equal((true, null, null, "3:fed"), Summ(Seg(2.6, "fed")));
        Assert.Equal((false, "sustenance_changed", "montage crosses a captor-goal change; split it", null),
            Summ(Seg(5, "byCaptorGoal", new CaptorGoalsDay(0, earn), new CaptorGoalsDay(2, seek))));
        Assert.Equal((true, null, null, "5:half"),
            Summ(Seg(5, "byCaptorGoal", new CaptorGoalsDay(0, earn), new CaptorGoalsDay(2, trade))));
        Assert.Equal((false, "sustenance_changed", "montage crosses a captor-goal change; split it", null),
            Summ(Seg(5, "byCaptorGoal", new CaptorGoalsDay(1.9, seek), new CaptorGoalsDay(0, earn))));
        Assert.Equal((false, "sustenance_changed", "montage crosses a captor-goal change; split it", null),
            Summ(Seg(10, "byCaptorGoal", new CaptorGoalsDay(0, train), new CaptorGoalsDay(2, seek), new CaptorGoalsDay(6, trade))));
        Assert.Equal((true, null, null, "4:starved"),
            Summ(Seg(4, "byCaptorGoal", new CaptorGoalsDay(0, train), new CaptorGoalsDay(2, seek))));
        Assert.Equal((true, null, null, "4:half"), Summ(Seg(4, "byCaptorGoal", new CaptorGoalsDay(3, trade))));
        Assert.Equal((true, null, null, "5:half"), Summ(Seg(5, "byCaptorGoal")));
        Assert.Equal((true, null, null, "4:half"),
            Summ(Situation.MontageSegments(4, null, new[] { new CaptorGoalsDay(0, trade), new CaptorGoalsDay(1, train) }, "half")));

        var priced = Situation.PriceMontage(new MontageQuote(new MontageQuoteAction(30, new[] { new MontageSpend("ration", 2), new MontageSpend("water", 1) })), 3);
        Assert.True(priced.Ok);
        Assert.Equal(90, priced.Minutes);
        Assert.Equal(new[] { ("ration", 6.0), ("water", 3.0) }, priced.Spends!.Select(s => (s.Name, s.Count)).ToArray());
        var fraction = Situation.PriceMontage(new MontageQuote(new MontageQuoteAction(30)), 2.9);
        Assert.Equal((true, 60.0), (fraction.Ok, fraction.Minutes));
        Assert.Empty(fraction.Spends!);
        var noMinutes = Situation.PriceMontage(new MontageQuote(new MontageQuoteAction(0, Array.Empty<MontageSpend>())), 2);
        Assert.Equal((false, "bad_proposal", "montage action has no minutes"), (noMinutes.Ok, noMinutes.Code, noMinutes.Message));
        Assert.Equal(0, Situation.PriceMontage(new MontageQuote(new MontageQuoteAction(15)), -1).Minutes);
        Assert.Equal(0, Situation.PriceMontage(new MontageQuote(new MontageQuoteAction(15)), double.NaN).Minutes);
    }

    static string ModeReadyJson(string extra = "") =>
        "{\"gameExtensions\":{\"MODE\":true,\"SIM2\":true,\"F1\":true,\"SANDBOX\":true,\"MODE2\":false}" + extra + "}";

    [Fact]
    public void Sandbox_overlays_views_and_travel_match_golden()
    {
        static string Ids(IReadOnlyList<ModeOverlay> overlays) => string.Join(",", overlays.Select(o => o.Id));
        Assert.Empty(Sandbox.OverlaysFromMeta(Obj("{\"gameExtensions\":{\"MODE\":true},\"gameOverlays\":[\"captive\"]}")));
        Assert.Empty(Sandbox.OverlaysFromMeta(Obj("{\"gameExtensions\":{}}")));
        var woundedCaptive = Sandbox.OverlaysFromMeta(Obj(ModeReadyJson(",\"gameOverlays\":[\"wounded\",\"captive\",\"bogus\"]")));
        Assert.Equal("captive,wounded", Ids(woundedCaptive));
        Assert.Equal(new[] { "comply", "resist", "bargain", "plan_escape" }, woundedCaptive[0].Allows.ToArray());
        var situationMeta = Obj("{\"gameExtensions\":{\"MODE\":true,\"SIM2\":true,\"F1\":true,\"SITUATION\":true,\"DEFEAT\":true,\"FACT\":true,\"S3\":true,\"P1\":true},\"gameOverlays\":[\"captive\",\"secluded\"],\"gameSituation\":{\"kind\":\"imprisoned\"}}");
        Assert.Equal("captive,secluded", Ids(Sandbox.OverlaysFromMeta(situationMeta)));
        Assert.Equal(new[] { "comply", "resist", "bargain", "plan_escape" }, Sandbox.OverlaysFromMeta(situationMeta)[0].Allows.ToArray()); // S1 missing → SITUATION not ready
        Assert.Empty(Sandbox.OverlaysFromMeta(Obj("{\"gameExtensions\":{\"MODE\":true,\"SIM2\":true,\"F1\":true},\"gameOverlays\":\"captive\"}")));

        var fullSituation = Obj("{\"gameExtensions\":{\"MODE\":true,\"SIM2\":true,\"F1\":true,\"SITUATION\":true,\"DEFEAT\":true,\"FACT\":true,\"S1\":true,\"S3\":true,\"P1\":true},\"gameOverlays\":[\"captive\",\"secluded\"],\"gameSituation\":{\"kind\":\"imprisoned\"}}");
        var merged = Sandbox.OverlaysFromMeta(fullSituation);
        Assert.Equal(new[] { "comply", "refuse", "bargain", "bribe", "observe", "plan_escape", "bond", "call_out", "resist" }, merged[0].Allows.ToArray());
        Assert.Equal(new[] { "move", "travel", "leave", "flee", "halt" }, merged[0].Forbids.ToArray());
        Assert.Equal(new[] { "halt", "demand_release" }, merged[0].Exits.ToArray());

        var view1 = Sandbox.ModeViewForMeta(Obj(ModeReadyJson(",\"gameOverlays\":[\"captive\"]")), "gate");
        Assert.Equal(new[] { "bargain", "comply", "demand_release", "halt", "look", "open", "plan_escape", "resist", "rest", "take", "talk", "use", "wait" }, view1.Allowed.ToArray());
        Assert.Equal(new[] { new BlockedVerb("move", "captive") }, view1.Blocked.ToArray());
        Assert.Equal(new[] { "demand_release", "halt" }, view1.Exits.ToArray());
        Assert.Equal(("exploration", "every-action"), (view1.Base, view1.Cadence));
        Assert.Equal(new[] { "captive" }, view1.Overlays.ToArray());

        var view2 = Sandbox.ModeViewForMeta(Obj(ModeReadyJson(",\"gameActiveState\":\"combat\",\"gameOverlays\":[\"wounded\"]")));
        Assert.Equal(new[] { "bind_wound", "defend", "endure", "halt", "yield" }, view2.Allowed.ToArray());
        Assert.Equal(new[] { new BlockedVerb("attack", "wounded"), new BlockedVerb("flee", "wounded"), new BlockedVerb("move", "wounded") }, view2.Blocked.ToArray());
        Assert.Equal("combat", view2.Base);

        var view3 = Sandbox.ModeViewForMeta(Obj(ModeReadyJson(",\"gameActiveState\":\"bogus\",\"gameCadence\":\"on-trigger\"")));
        Assert.Empty(view3.Allowed);
        Assert.Equal(("bogus", "on-trigger"), (view3.Base, view3.Cadence));

        var view4 = Sandbox.ModeViewForMeta(new JsonObject(), "x");
        Assert.Equal(new[] { "look", "move", "open", "rest", "take", "talk", "use", "wait" }, view4.Allowed.ToArray());
        Assert.Equal("exploration", view4.Base);

        Assert.Equal(new[] { true, false, true, false, false, false, false, true, false, false, false },
            new[]
            {
                Sandbox.CanTravel(Obj(ModeReadyJson())),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameTransitStop\":true"))),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameTransitStop\":true")), true),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameSituation\":{\"kind\":\"x\"}"))),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameDefeat\":true"))),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameDead\":true"))),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameActiveState\":\"combat\""))),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameActiveState\":\"travel_rest\""))),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameActiveState\":\"dialogue\""))),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameOverlays\":[\"captive\"]")), true),
                Sandbox.CanTravel(Obj(ModeReadyJson(",\"gameOverlays\":[\"secluded\"]")), true),
            }.ToArray());
    }
}
