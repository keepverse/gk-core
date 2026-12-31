using System.Text.Json.Nodes;
using FusionRpg.Core.Emotion;
using Xunit;

namespace FusionRpg.Core.Tests.Emotion;

/// <summary>
/// W8 T8.2c-1 parity with snapshot affect core (<c>packages/shared/src/features/affect/
/// {taxonomy,presets,derive,project,goals,candidates,appraise(structured),sources}.ts</c>).
/// Golden vectors produced by executing the snapshot TypeScript under Node 25;
/// the snapshot ships no tests (U3). D11: prose tag parsing is not ported.
/// </summary>
public class AffectCoreTests
{
    static AffectEvent Tag(string holder, string kind, AffectAbout about, long at,
        string? rel = null, string? unexp = null, string? agency = null, double? k = null,
        double? birth = null, string? id = null, AffectCause? cause = null) =>
        AffectDerive.CreateEvent(holder, kind, about, at,
            cause: cause, rel: rel, unexp: unexp, agency: agency, k: k, birth: birth, id: id, source: "tag");

    static void Approx(double[] expected, IEnumerable<double> actual)
    {
        var values = actual.ToArray();
        Assert.Equal(expected.Length, values.Length);
        for (var i = 0; i < expected.Length; i++) Assert.Equal(expected[i], values[i], 9);
    }

    static IReadOnlyList<AffectEvent> SampleEvents() => new[]
    {
        Tag("npc:kuen", "anger", new AffectAbout("person", "player", "You", "insult"), 2, "hi", "yes", "other", 1.25),
        Tag("npc:kuen", "gratitude", new AffectAbout("person", "player", "You"), 4, "mid", "no", "other",
            cause: new AffectCause("act", "deed:e1")),
        Tag("npc:kuen", "liking", new AffectAbout("person", "player", "You"), 1, "mid", "maybe", "self", 0.9),
    };

    [Fact]
    public void Taxonomy_and_temperament_tables_match_the_blueprint()
    {
        Assert.Equal(27, AffectTaxonomy.Emotions.Count);
        Assert.Equal("joy", AffectTaxonomy.Emotions[0].Key);
        Assert.Equal("gratitude", AffectTaxonomy.Emotions[26].Key);
        Assert.Equal(6, AffectTaxonomy.Spec("anger").HalfLife);
        Assert.Equal(40, AffectTaxonomy.Spec("liking").HalfLife);
        Assert.Equal(80, AffectTaxonomy.Spec("love").HalfLife);
        Assert.Equal(8, AffectTaxonomy.TemperamentMap.Count);
        Assert.Equal(1.25, AffectDerive.TemperamentOf("nervous").K);
        Assert.Equal(0.9, AffectDerive.TemperamentOf(null).K); // guarded default
        Assert.Equal(0.9, AffectDerive.TemperamentOf("unknown").K);
    }

    [Fact]
    public void Birth_intensity_and_day_conversion_match_golden_values()
    {
        Assert.Equal(1, AffectDerive.BirthIntensity("anger", "hi", "yes", "other", 1.25), 12);
        Assert.Equal(0.059535000000000005, AffectDerive.BirthIntensity("liking", "lo", "no", "self", 0.9, 1.2), 12);
        Assert.Equal(0.41470000000000007, AffectDerive.BirthIntensity("pride", norm: 2), 12);
        Assert.Equal(27, AffectDerive.DayToTurn(2.25));
        Assert.Equal(0, AffectDerive.DayToTurn(-0.04));
        Assert.Equal(AffectDerive.MaxTagsPerTurn, 6);
        Assert.Equal(AffectDerive.TurnsPerDay, 12);
    }

    [Fact]
    public void Create_event_ids_cause_and_buckets_follow_blueprint_rules()
    {
        var standing = AffectDerive.CreateEvent("npc:k", "worry", new AffectAbout("place", "gate", "Gate"), 5,
            standing: true, rel: "hi");
        Assert.Equal("sim:npc:k:worry:gate:-", standing.Id);
        Assert.True(standing.Standing);
        Assert.Equal("tag:npc:kuen:2:anger:player:insult", SampleEvents()[0].Id);
        Assert.Equal("state", SampleEvents()[0].Cause.Kind);
        Assert.Null(SampleEvents()[0].Cause.Ref);
        Assert.Equal("hi", SampleEvents()[0].Rel);
        Assert.Equal("yes", SampleEvents()[0].Unexp);
        Assert.Equal("other", SampleEvents()[0].Agency);
        Assert.Equal(6, SampleEvents()[0].HalfLife);
        Assert.Equal("mid", SampleEvents()[1].Rel);
    }

    [Fact]
    public void Derive_decays_filters_and_sorts_like_the_blueprint()
    {
        var state = AffectDerive.Derive("npc:kuen", 6, ledger: SampleEvents());
        Assert.Equal(0, state.Malformed);
        Assert.Equal(new[] { "anger", "gratitude", "liking" }, state.Emotions.Select(e => e.Event.Kind).ToArray());
        Assert.Equal(0.6299605249474366, state.Emotions[0].I, 12);
        Assert.Equal(0.1769035833590002, state.Emotions[1].I, 12);
        Assert.Equal(0.16125401474248746, state.Emotions[2].I, 12);

        var slow = AffectDerive.Derive("npc:kuen", 6, ledger: SampleEvents(), decayScale: 2.5);
        Assert.Equal(0.8312378961427878, slow.Emotions[0].I, 12);
        Assert.Equal(0.19628681559455585, slow.Emotions[1].I, 12);
        Assert.Equal(0.16985869602102296, slow.Emotions[2].I, 12);

        var floored = AffectDerive.Derive("npc:kuen", 6, ledger: SampleEvents(), sumFloor: 0.17);
        Assert.Equal(new[] { "tag:npc:kuen:2:anger:player:insult", "tag:npc:kuen:4:gratitude:player:-" },
            floored.Emotions.Select(e => e.Event.Id).ToArray());

        Assert.Empty(AffectDerive.Derive("npc:z", 5, ledger: SampleEvents()).Emotions);
        Assert.Empty(AffectDerive.Derive("npc:kuen", 0, ledger: SampleEvents()).Emotions); // future rows ignored
    }

    [Fact]
    public void Derive_dedupes_ids_keeps_first_order_and_skips_echo_tags()
    {
        var dup = new[]
        {
            AffectDerive.CreateEvent("npc:k", "anger", new AffectAbout("person", "p", "P"), 2, birth: 0.5, id: "x"),
            AffectDerive.CreateEvent("npc:k", "anger", new AffectAbout("person", "p", "P"), 2, birth: 0.8, id: "x"),
            AffectDerive.CreateEvent("npc:k", "anger", new AffectAbout("person", "p", "P"), 1, birth: 0.9, id: "x"),
        };
        var state = AffectDerive.Derive("npc:k", 2, ledger: dup);
        var only = Assert.Single(state.Emotions);
        Assert.Equal("x", only.Event.Id);
        Assert.Equal(0.8, only.Event.Birth, 12);
        Assert.Equal(2, only.Event.At);

        var through = AffectDerive.LedgerThrough(dup, 1);
        Assert.Equal(0.9, Assert.Single(through).Birth, 12);

        var ledger = new[]
        {
            AffectDerive.CreateEvent("npc:k", "anger", new AffectAbout("person", "p", "P"), 1, id: "x"),
        };
        var delta = new[]
        {
            AffectDerive.CreateEvent("npc:k", "anger", new AffectAbout("person", "p", "P"), 1, id: "x"),
            AffectDerive.CreateEvent("npc:k", "worry", new AffectAbout("place", "g", "G"), 1, id: "y"),
        };
        var appended = AffectDerive.AppendDelta(ledger, delta);
        Assert.Equal(new[] { "x", "y" }, appended.Select(e => e.Id).ToArray());
        Assert.Equal(2, AffectDerive.AppendDelta(appended, delta).Count); // re-applying is a no-op

        // Standing rule row and a tag echo without aspect: the tag is hidden while both stay in history.
        var echo = new[]
        {
            AffectDerive.CreateEvent("npc:k", "worry", new AffectAbout("place", "gate", "Gate"), 5,
                standing: true, rel: "hi"),
            Tag("npc:k", "worry", new AffectAbout("place", "gate", "Gate"), 5, "lo", "no", "world"),
        };
        var echoState = AffectDerive.Derive("npc:k", 5, ledger: echo);
        var kept = Assert.Single(echoState.Emotions);
        Assert.Equal("sim:npc:k:worry:gate:-", kept.Event.Id);
        Assert.Equal(0.554625, kept.I, 12);

        // A tag with an explicit aspect is not an echo and survives.
        var aspectTag = Tag("npc:k", "worry", new AffectAbout("place", "gate", "Gate", "prices"), 5, "lo", "no", "world");
        Assert.Equal(2, AffectDerive.Derive("npc:k", 5, ledger: echo.Append(aspectTag).ToArray()).Emotions.Count);
    }

    [Fact]
    public void Mood_projection_tiers_and_rendering_match_golden_output()
    {
        var state = AffectDerive.Derive("npc:kuen", 6, ledger: SampleEvents());
        var nervous = AffectProject.MoodOf(state, "nervous");
        Assert.Equal((-0.32, 0.66, -0.07, "anxious", "slightly"), (nervous.PadP, nervous.PadA, nervous.PadD, nervous.Octant, nervous.Strength));
        var calm = AffectProject.MoodOf(state, "calm");
        Assert.Equal((-0.18, 0.33, 0.18, "hostile", "moderate"), (calm.PadP, calm.PadA, calm.PadD, calm.Octant, calm.Strength));
        var flat = AffectProject.MoodOf(AffectDerive.Derive("npc:a", 1), "guarded");
        Assert.Equal((-0.1, -0.05, 0.05, "flat", "flat"), (flat.PadP, flat.PadA, flat.PadD, flat.Octant, flat.Strength));

        Assert.Equal(new[] { "none", "none", "clear", "clear", "strong", "clear", "overwhelming" },
            new[] { 0, 0.05, 0.1, 0.34, 0.35, 0.32, 0.7 }.Select(i => AffectProject.TierOf(i)).ToArray());
        Assert.Equal("strong", AffectProject.TierOf(0.33, "strong"));
        Assert.Equal("clear", AffectProject.TierOf(0.33, "clear"));
        Assert.Equal("overwhelming", AffectProject.TierOf(0.8, "strong"));

        Assert.Equal(new[] { "exuberant", "dependent", "relaxed", "docile", "bored", "disdainful", "anxious", "hostile" },
            new[]
            {
                (0.1, 0.1, 0.1), (0.1, 0.1, -0.1), (0.1, -0.1, 0.1), (0.1, -0.1, -0.1),
                (-0.1, -0.1, -0.1), (-0.1, -0.1, 0.1), (-0.1, 0.1, -0.1), (-0.1, 0.1, 0.1),
            }.Select(p => AffectProject.OctantOf(p.Item1, p.Item2, p.Item3)).ToArray());

        var candidates = new[] { "anger@You · insult", "worry@the gate · granary" };
        var packet = AffectProject.Project(state, "Kuen", "nervous", "guarded", 3, candidates);
        Assert.Equal("Kuen", packet.Who);
        Assert.Equal("guarded", packet.Guard);
        Assert.Equal(0, packet.Dropped);
        Assert.Equal(new[] { "deed:e1" }, packet.CauseRefs.ToArray());
        Assert.Equal(new[] { "anger", "gratitude", "liking" }, packet.Emotions.Select(e => e.Kind).ToArray());
        Assert.Equal(new[] { "strong", "clear", "clear" }, packet.Emotions.Select(e => e.Tier).ToArray());
        Assert.Equal(new[] { "strong", "clear", "clear" }, packet.Emotions.Select(e => e.ShownTier).ToArray());
        Approx(new[] { 0.63, 0.18, 0.16 }, packet.Emotions.Select(e => e.I));
        Assert.Equal("deed:e1", packet.Emotions[1].CauseRef);

        const string Terse = "<affect who=\"Kuen\">\nmood: anxious, slightly  guard: guarded\nfeels: anger/strong @You · insult; gratitude/clear @You; liking/clear @You\ntag kinds (exact spelling): anger, worry\nexample: [feel:anger who=\"@Kuen\" about=\"@You\"]\n</affect>";
        Assert.Equal(Terse, AffectProject.RenderAffect(packet));
        const string Layered = "<affect who=\"Kuen\">\nstate: anxious (slightly)  guard: guarded\non the surface: anger toward You · insult, strong\nunderneath: gratitude toward You, clear but held back; liking toward You, clear but held back\ntag kinds (exact spelling): anger, worry\nexample: [feel:anger who=\"@Kuen\" about=\"@You\"]\n</affect>";
        Assert.Equal(Layered, AffectProject.RenderLayered(packet));

        var flatPacket = AffectProject.Project(AffectDerive.Derive("npc:a", 1), "A", "guarded");
        Assert.Equal("<affect who=\"A\">\nmood: flat  guard: guarded\n</affect>", AffectProject.RenderAffect(flatPacket));
        Assert.Equal("", AffectProject.RenderAffectOrEmpty(flatPacket, false));

        var masked = AffectProject.Project(state, "Kuen", guard: "masked", max: 1);
        var shown = Assert.Single(masked.Emotions);
        Assert.Equal("strong", shown.Tier);
        Assert.Equal("clear", shown.ShownTier);
        Assert.Equal(2, masked.Dropped);
    }

    [Fact]
    public void Preset_resolution_overrides_known_fields_and_null_when_disabled()
    {
        Assert.Null(AffectPresets.Resolve(null));
        Assert.Null(AffectPresets.Resolve(JsonNode.Parse("{\"enabled\":false}")));
        Assert.Null(AffectPresets.Resolve(JsonNode.Parse("[]")));

        var wide = AffectPresets.Resolve(JsonNode.Parse("{\"enabled\":true,\"preset\":\"wide\",\"maxShown\":2,\"guard\":\"masked\",\"bogus\":1}"))!;
        Assert.Equal(("wide", "terse", 2L, 6L, "masked", true, "candidates"),
            (wide.Id, wide.Block, wide.MaxShown, wide.MaxCharacters, wide.Guard, wide.Witness, wide.Tags));
        Assert.Equal(0.02, wide.SumFloor);
        Assert.Equal("wide/terse/show2/chars6/sum0.02/decay×1", AffectPresets.Describe(wide));

        Assert.Equal("nope", AffectPresets.Resolve(JsonNode.Parse("{\"preset\":\"nope\"}"))!.Id);
        Assert.Equal(2.5, AffectPresets.Resolve(JsonNode.Parse("{\"preset\":\"slow\"}"))!.DecayScale);
        Assert.Equal("classic", AffectPresets.Resolve(JsonNode.Parse("{}"))!.Id);

        var built = AffectPresets.BuildDefaultGameAffect();
        Assert.Equal("{\"enabled\":true,\"preset\":\"classic\",\"witness\":true}", built.ToJsonString());
        Assert.Equal(4, AffectPresets.All.Count);
        Assert.Equal(3, AffectPresets.AliveCount(AffectDerive.Derive("npc:kuen", 6, ledger: SampleEvents())));
    }

    [Fact]
    public void Profiles_match_blueprint_role_description_and_hash_vectors()
    {
        static void Check(PersonProfile p, string temperament, string source, string goalKey, double goalValue)
        {
            Assert.Equal(temperament, p.Temperament);
            Assert.Equal(source, p.Source);
            Assert.Equal(goalValue, p.Goals[goalKey], 12);
        }

        Check(AffectProfiles.ProfileFor("Ahmed", "merchant", ""), "calm", "role", "wealth", 1);
        Check(AffectProfiles.ProfileFor("Kuen", "", "calm grim"), "calm", "hash", "food", 0.6);
        Check(AffectProfiles.ProfileFor("Linh", null, null), "guarded", "hash", "safety", 0.6);
        Check(AffectProfiles.ProfileFor("Bao", "town_guard", null), "cheerful", "role", "safety", 1);
        Check(AffectProfiles.ProfileFor("Mai", "nông dân", null), "warm", "role", "food", 1);
        Check(AffectProfiles.ProfileFor("Zed", "", "weary"), "weary", "hash", "wealth", 0.6);
        Check(AffectProfiles.ProfileFor("X", "thief", ""), "weary", "role", "wealth", 0.9);
        Check(AffectProfiles.ProfileFor("Y", "", "kind but guarded"), "warm", "hash", "food", 0.6);
        Check(AffectProfiles.ProfileFor("Vệ binh", "vệ binh", null), "cheerful", "role", "safety", 1);
        Check(AffectProfiles.ProfileFor("Bà Tư", "ngư dân", null), "cheerful", "role", "food", 0.9);
        Check(AffectProfiles.ProfileFor("Con", "chủ quán trọ", null), "grim", "role", "home", 1);
        Check(AffectProfiles.ProfileFor("A", "thợ rèn", null), "nervous", "role", "craft", 0.9);
        Assert.Equal(0.6, AffectProfiles.PlayerGoals["food"]);
        Assert.Equal(3, AffectProfiles.ProfileFor("Bao", "town_guard").Goals.Count);
    }

    [Fact]
    public void Candidates_rank_dedupe_and_cap_per_kind_like_blueprint()
    {
        var sim = SampleEvents().Concat(new[]
        {
            AffectDerive.CreateEvent("npc:kuen", "anger", new AffectAbout("person", "player", "You", "insult"), 2, rel: "lo", unexp: "no", agency: "other"),
            AffectDerive.CreateEvent("npc:kuen", "anger", new AffectAbout("person", "other", "Other"), 2, rel: "lo", unexp: "no", agency: "other"),
            AffectDerive.CreateEvent("npc:kuen", "anger", new AffectAbout("person", "third", "Third"), 2, rel: "lo", unexp: "no", agency: "other"),
            AffectDerive.CreateEvent("npc:kuen", "worry", new AffectAbout("place", "gate", "the gate", "granary"), 2, rel: "hi", k: 1.1),
        }).ToArray();

        var capped = AffectCandidates.Build(sim, limit: 3, maxPerKind: 1);
        Assert.Equal(new[] { "anger", "worry", "gratitude" }, capped.Select(c => c.Kind).ToArray());
        Assert.Equal(new[] { "player", "gate", "player" }, capped.Select(c => c.About.Id).ToArray());
        Assert.Equal(1, capped[0].Score, 12);
        Assert.Equal(0.6100875000000001, capped[1].Score, 12);
        Assert.Equal(0.210375, capped[2].Score, 12);
        Assert.Equal("deed:e1", capped[2].CauseRef);
        Assert.Equal("anger@You · insult, worry@the gate · granary, gratitude@You", AffectCandidates.Line(capped));

        var defaults = AffectCandidates.Build(sim);
        Assert.Equal(new[] { "player", "gate", "player", "player", "other" }, defaults.Select(c => c.About.Id).ToArray());
        Assert.Equal(0.17584875000000003, defaults[3].Score, 12);
        Assert.Equal(0.10125, defaults[4].Score, 12);
        Assert.Equal("anger@the gate · granary",
            AffectCandidates.Label(new AffectCandidate("anger", new AffectAbout("place", "gate", "the gate", "granary"), null, 1)));
    }

    [Fact]
    public void Repair_kind_and_cause_ref_are_the_structured_appraise_surface()
    {
        Assert.Equal("worry", AffectAppraise.RepairKind("Anxious", new[] { "worry", "anger" }));
        Assert.Null(AffectAppraise.RepairKind("anxious", new[] { "fear" }));
        Assert.Equal("jealousy", AffectAppraise.RepairKind("Jealous"));
        Assert.Null(AffectAppraise.RepairKind("nonsense"));
        Assert.Equal("pride", AffectAppraise.RepairKind("Pride"));

        Assert.Equal("deed:abc-1", AffectAppraise.CauseRefOf(" deed:abc-1 ", 5));
        Assert.Equal("msg:5", AffectAppraise.CauseRefOf("free text", 5));
        Assert.Equal("msg:3", AffectAppraise.CauseRefOf("msg:3", 5));
        Assert.Equal("msg:5", AffectAppraise.CauseRefOf(null, 5));
        Assert.Equal("ev:x", AffectAppraise.CauseRefOf("ev:x", 5));
    }

    [Fact]
    public void Press_appraisals_are_standing_goal_gated_and_absent_holders_get_nothing()
    {
        var goals = new Dictionary<string, double>
        {
            ["food"] = 0.7, ["safety"] = 0.8, ["health"] = 0.5, ["order"] = 0.4,
            ["travel"] = 0.6, ["home"] = 0.5, ["wealth"] = 0.7,
        };
        var press = new PressProfile(Food: 400, Violence: 350, Ruin: 500, Trade: 650, Extraction: 310, Passage: 299);
        var events = AffectSources.PressAppraisals("npc:kuen", 5, "gate", "The Gate", press, goals,
            ("temple", "Temple"), present: true, temperament: "nervous");
        Assert.Equal(new[] { "worry", "fear", "distress", "hope", "resentment" }, events.Select(e => e.Kind).ToArray());
        Assert.Equal(new[] { "granary", "blades", "rubble", "prices", "tithe" }, events.Select(e => e.About.Aspect).ToArray());
        Assert.Equal(new[] { "press:gate:food", "press:gate:violence", "press:gate:ruin", "press:gate:trade", "press:gate:extraction" },
            events.Select(e => e.Cause.Ref).ToArray());
        Approx(new[] { 0.5892890625, 0.623953125, 0.3813046875000001, 0.5199609375, 0.405 },
            events.Select(e => e.Birth));
        Assert.All(events, e => Assert.True(e.Standing));
        Assert.Equal("temple", events[4].About.Id);
        Assert.Equal("group", events[4].About.Kind);
        Assert.Equal(new[] { "hi", "hi", "mid", "hi", "hi" }, events.Select(e => e.Rel).ToArray());
        Assert.Equal("sim:npc:kuen:worry:gate:granary", events[0].Id);

        var cheap = AffectSources.PressAppraisals("npc:kuen", 5, "gate", "The Gate",
            new PressProfile(Trade: 400, Extraction: 500, Food: 500),
            new Dictionary<string, double> { ["wealth"] = 1 }, present: true, temperament: "calm");
        var only = Assert.Single(cheap);
        Assert.Equal("worry", only.Kind);
        Assert.Equal(0.35357343750000003, only.Birth, 12);
        Assert.Equal("press:gate:trade", only.Cause.Ref);

        Assert.Empty(AffectSources.PressAppraisals("npc:kuen", 5, "gate", "The Gate", press, goals, present: false));
    }

    [Fact]
    public void Deed_appraisals_cover_received_self_witness_visibility_and_rumor()
    {
        var labels = new Dictionary<string, string> { ["npc:an"] = "An", ["npc:bo"] = "Bo" };
        var deeds = new[]
        {
            new DeedLike("e1", "betrayal", "npc:an", "npc:kuen", -20, Day: 0.5),
            new DeedLike("e2", "gift", "npc:kuen", "npc:an", 10, Day: 0.5),
            new DeedLike("e3", "gift", "npc:bo", "npc:kuen", 15, Day: 0.2, AtMinute: 20),
            new DeedLike("e4", "crime", "npc:bo", "npc:other", -5, Day: 0.1, Visibility: "public", WitnessIds: new[] { "npc:kuen" }),
            new DeedLike("e5", "crime", "npc:bo", "npc:other", -5, Day: 0.1, Visibility: "gm", WitnessIds: new[] { "npc:kuen" }),
            new DeedLike("e6", "heroism", "npc:bo", "npc:other", 30, Day: 0.2, Visibility: "public", Report: new DeedReport("s", "f")),
        };

        var events = AffectSources.DeedAppraisals("npc:kuen", 10, deeds, labels: labels, includeWitness: true, temperament: "nervous");
        Assert.Equal(new[] { "anger", "gratitude", "disliking" }, events.Select(e => e.Kind).ToArray());
        Approx(new[] { 0.455625, 0.26296875000000003, 0.084375 }, events.Select(e => e.Birth));
        Assert.Equal(new[] { 6L, 0L, 1L }, events.Select(e => e.At).ToArray());
        Assert.Equal(new[] { "deed:e1", "deed:e3", "deed:e4" }, events.Select(e => e.Cause.Ref).ToArray());
        Assert.Equal("npc:an", events[0].About.Id);
        Assert.Equal("An", events[0].About.Label);
        Assert.Equal("conduct", events[2].About.Aspect);

        var noWitness = AffectSources.DeedAppraisals("npc:kuen", 10, deeds, labels: labels, includeWitness: false);
        Assert.Equal(new[] { "anger", "gratitude" }, noWitness.Select(e => e.Kind).ToArray()); // direct recipient always reacts; witness rows drop
        Assert.Equal(0.32805000000000006, noWitness[0].Birth, 12);
        Assert.Equal(0.18933750000000005, noWitness[1].Birth, 12);

        var gmWitness = AffectSources.DeedAppraisals("npc:kuen", 10, deeds, labels: labels, includeWitness: true, publicOnly: false, temperament: "nervous");
        Assert.Equal(new[] { "anger", "gratitude", "disliking", "disliking" }, gmWitness.Select(e => e.Kind).ToArray());
        Assert.Equal("deed:e5", gmWitness[3].Cause.Ref);
        Assert.Equal(0.084375, gmWitness[3].Birth, 12); // same temperament-scaled birth as the public witness row

        var reportDeed = deeds.Where(d => d.EventId == "e6").ToArray();
        Assert.Empty(AffectSources.DeedAppraisals("npc:kuen", 10, reportDeed, labels: labels)); // report unheard

        var definitions = new[] { new KnowledgeFactLike("f", "s", null, null), new KnowledgeFactLike("g", "s", null, null) };
        var entries = new[]
        {
            new KnowledgeEntryLike("npc:kuen", "f", "s", "believes", ToldAtMinute: 250, Via: "reported", FromHolderId: "npc:an"),
            new KnowledgeEntryLike("npc:kuen", "g", "s", "denies", ToldAtMinute: 5, Via: "reported", FromHolderId: "npc:an"),
        };
        var rumor = AffectSources.DeedAppraisals("npc:kuen", 10, reportDeed, labels: labels,
            knowledgeEntries: entries, knowledgeDefinitions: definitions, nowMinute: 400);
        var hope = Assert.Single(rumor);
        Assert.Equal("hope", hope.Kind);
        Assert.Equal("rumor", hope.About.Aspect);
        Assert.Equal("thought", hope.Cause.Kind);
        Assert.Equal("deed:report:e6", hope.Cause.Ref);
        Assert.Equal(2, hope.At);
        Assert.Equal(0.0759375, hope.Birth, 12);

        // A settled fact (denies) blocks the rumor even if another entry believed it.
        var settled = new[]
        {
            new KnowledgeEntryLike("npc:kuen", "f", "s", "believes", ToldAtMinute: 250, Via: "reported", FromHolderId: "npc:an"),
            new KnowledgeEntryLike("npc:kuen", "f", "s", "denies", ToldAtMinute: 5, Via: "reported", FromHolderId: "npc:an"),
        };
        Assert.Empty(AffectSources.DeedAppraisals("npc:kuen", 10, reportDeed, labels: labels,
            knowledgeEntries: settled, knowledgeDefinitions: definitions, nowMinute: 400));
    }

    [Fact]
    public void Obligation_appraisals_treat_late_open_or_expired_promises_at_next_day_turn()
    {
        var labels = new Dictionary<string, string> { ["npc:an"] = "An", ["npc:bo"] = "Bo" };
        var obligations = new[]
        {
            new ObligationLike("o1", "debt", "npc:kuen", "npc:an", "expired", 3),
            new ObligationLike("o2", "debt", "npc:bo", "npc:kuen", "open", 2),
            new ObligationLike("o3", "pledge", "npc:kuen", "npc:bo", "open", 6),
            new ObligationLike("o4", "debt", "npc:kuen", "npc:an", "done", 1),
        };
        var events = AffectSources.ObligationAppraisals("npc:kuen", 10, 5, obligations, labels: labels);
        Assert.Equal(new[] { "worry", "disappointment" }, events.Select(e => e.Kind).ToArray());
        Assert.Equal(new[] { "npc:an", "npc:bo" }, events.Select(e => e.About.Id).ToArray());
        Assert.Equal(new[] { "promise", "promise" }, events.Select(e => e.About.Aspect).ToArray());
        Assert.Equal(new[] { 48L, 36L }, events.Select(e => e.At).ToArray());
        Assert.Equal(new[] { "state", "event" }, events.Select(e => e.Cause.Kind).ToArray());
        Approx(new[] { 0.13253625000000002, 0.17820000000000003 }, events.Select(e => e.Birth));
        Assert.Equal(new[] { "self", "other" }, events.Select(e => e.Agency).ToArray());
        Assert.Empty(AffectSources.ObligationAppraisals("npc:kuen", 10, 3, obligations.Take(1).ToArray(), labels: labels));
    }

    [Fact]
    public void Body_weather_bond_and_knowledge_appraisals_match_golden_vectors()
    {
        var body = AffectSources.BodyAppraisals("npc:kuen", 7, new[]
        {
            new StatBarLike("HP", 20, 100), new StatBarLike("hunger", 80, 100), new StatBarLike("Thirst", 1, 100),
            new StatBarLike("hp", 5, 100), new StatBarLike("sanity", 30), new StatBarLike("broken", 50, 0),
            new StatBarLike("bad", double.NaN, 100),
        }, new[] { "Hunger" }, temperament: "nervous");
        Assert.Equal(new[] { "worry", "worry", "distress" }, body.Select(e => e.Kind).ToArray());
        Assert.Equal(new[] { "sim:npc:kuen:stat:hp", "sim:npc:kuen:stat:hunger", "sim:npc:kuen:stat:thirst" },
            body.Select(e => e.Id).ToArray());
        Assert.Equal(new[] { "stat:HP", "stat:hunger", "stat:Thirst" }, body.Select(e => e.Cause.Ref).ToArray());
        Approx(new[] { 0.2235234375, 0.2235234375, 0.38728125 }, body.Select(e => e.Birth));
        Assert.Equal("body", body[0].About.Aspect);
        Assert.Equal("hunger", AffectSources.AffectStatKey("  HUNGER "));
        Assert.Equal("báo", AffectSources.AffectStatKey("Báo"));
        Assert.Equal("", AffectSources.AffectStatKey(null));
        Assert.Equal(new[] { "Hunger", "Báo" },
            AffectSources.AffectStatNames(JsonNode.Parse("[\" Hunger \",\"hunger\",\"Báo\",5,\"\",\"BÁO\"]")).ToArray());

        var storm = Assert.Single(AffectSources.WeatherAppraisals("npc:kuen", 7, "storm", "calm"));
        Assert.Equal(("distress", "weather:storm", "hi"), (storm.Kind, storm.Cause.Ref, storm.Rel));
        Assert.Equal(0.23236875, storm.Birth, 9);
        var rain = Assert.Single(AffectSources.WeatherAppraisals("npc:kuen", 7, "heavy_rain", "calm"));
        Assert.Equal(("worry", "weather:heavy_rain", "lo"), (rain.Kind, rain.Cause.Ref, rain.Rel));
        Assert.Equal(0.0609609375, rain.Birth, 9);
        Assert.Empty(AffectSources.WeatherAppraisals("npc:kuen", 7, "sunny", "calm"));
        Assert.Empty(AffectSources.WeatherAppraisals("npc:kuen", 7, null, "calm"));

        var bonds = AffectSources.BondAppraisals("npc:kuen", 7, new[]
        {
            new BondLike("npc:kuen", "npc:an", 55, 0, 0),
            new BondLike("npc:bo", "npc:kuen", 25, -25, 0),
            new BondLike("npc:cu", "npc:kuen", -55, 0, 0),
            new BondLike("npc:du", "npc:kuen", -85, 0, 0),
            new BondLike("npc:kuen", "npc:em", 10, -30, 45),
            new BondLike("npc:other", "npc:other2", 80, 0, 0),
        }, labels: new Dictionary<string, string> { ["npc:an"] = "An", ["npc:bo"] = "Bo" }, temperament: "cheerful");
        Assert.Equal(7, bonds.Count);
        Assert.Equal(new[] { "love", "liking", "disliking", "resentment", "hate", "resentment", "disliking" },
            bonds.Select(e => e.Kind).ToArray());
        Approx(new[] { 0.240975, 0.12127500000000001, 0.14850000000000002, 0.32400000000000007, 0.32400000000000007 },
            bonds.Take(5).Select(e => e.Birth));
        Assert.Equal("An", bonds[0].About.Label);
        Assert.Equal("bond:npc:an", bonds[0].Cause.Ref);
        Assert.Equal("trust:npc:bo", bonds[2].Cause.Ref);
        Assert.Equal("bond:npc:em", bonds[5].Cause.Ref); // grudge drives resentment, then trust drives disliking
        Assert.Equal("trust:npc:em", bonds[6].Cause.Ref);

        var definitions = new[]
        {
            new KnowledgeFactLike("f1", "s", true, "npc:an"),
            new KnowledgeFactLike("f2", "s", true, null),
            new KnowledgeFactLike("f3", "s", false, null),
            new KnowledgeFactLike("f4", null, true, null),
            new KnowledgeFactLike("f4", "other", true, null),
            new KnowledgeFactLike("f5", "s", true, "npc:an"),
        };
        var entries = new[]
        {
            new KnowledgeEntryLike("npc:kuen", "f1", "s", "knows", AtMinute: 10),
            new KnowledgeEntryLike("npc:kuen", "f2", "s", "believes", AtMinute: 10),
            new KnowledgeEntryLike("npc:kuen", "f3", "s", "knows", AtMinute: 10),
            new KnowledgeEntryLike("npc:kuen", "f4", null, "knows", AtMinute: 10),
            new KnowledgeEntryLike("npc:kuen", "f5", "s", "suspects", Ripening: true, AtMinute: 10),
            new KnowledgeEntryLike("npc:kuen", "f1", "s", "denies", AtMinute: 10),
            new KnowledgeEntryLike("npc:kuen", "f2", "s", "knows", AtMinute: 99999),
        };
        var knowledge = AffectSources.KnowledgeAppraisals("npc:kuen", 7, entries, definitions,
            labels: new Dictionary<string, string> { ["npc:an"] = "An" }, temperament: "calm", nowMinute: 100, limit: 2);
        Assert.Equal(new[] { "npc:an", "npc:kuen" }, knowledge.Select(e => e.About.Id).ToArray());
        Assert.Equal(new[] { "An", "a secret" }, knowledge.Select(e => e.About.Label).ToArray());
        Assert.Equal(new[] { "fact:s:f1", "fact:s:f2" }, knowledge.Select(e => e.Cause.Ref).ToArray());
        Approx(new[] { 0.050203125, 0.050203125 }, knowledge.Select(e => e.Birth));
        Assert.Equal("thought", knowledge[0].Cause.Kind);

        var one = AffectSources.KnowledgeAppraisals("npc:kuen", 7, new[] { entries[1] }, definitions, nowMinute: 100);
        Assert.Equal(0.06024375, Assert.Single(one).Birth, 9);
    }
}
