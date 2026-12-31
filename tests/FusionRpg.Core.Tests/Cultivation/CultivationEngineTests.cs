using FusionRpg.Core.Cultivation;
using Xunit;

namespace FusionRpg.Core.Tests.Cultivation;

/// <summary>
/// T7.4 parity with blueprint `cultivation-engine/test/{engine-qi-loop,
/// breakthrough-grades, shared-pool, learn-conditions (engine part),
/// techniques (engine part)}.test.ts`: loop → breakthrough, grade bands,
/// failure loss, combat seam, snapshot round-trip, family/slot/requirements
/// gating, resonance and switching economics.
/// </summary>
public class CultivationEngineTests
{
    const string Act = "cultivation_activity.qi.absorb_qi";
    const string Track = "cultivation.qi";

    sealed class FixedDice(double value) : DicePort
    {
        public double Roll01() => value;
    }

    sealed class DictEnvironment(IReadOnlyDictionary<string, double> tags) : EnvironmentPort
    {
        public IReadOnlyDictionary<string, double> Tags(string actorId) => tags;
    }

    static IReadOnlyDictionary<string, double> Tags(params (string Key, double Value)[] pairs)
    {
        var d = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (key, value) in pairs) d[key] = value;
        return d;
    }

    static IReadOnlyDictionary<string, double> NeutralAffinities() =>
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["stat.qi_reservoir"] = 1,
            ["stat.qi_output"] = 1,
            ["stat.qi_refine"] = 1,
            ["stat.qi_flow"] = 1,
            ["stat.qi_renewal"] = 1,
        };

    static CultivationEngine Engine(
        double dice = 0,
        IReadOnlyDictionary<string, double>? envTags = null,
        ResourcePort? resources = null,
        bool withTechniques = false,
        bool withAffixes = false,
        bool withFamilies = false)
    {
        var engine = new CultivationEngine(new CultivationEngineOptions(
            Dice: new FixedDice(dice),
            Environment: envTags is null ? null : new DictEnvironment(envTags),
            Resources: resources));
        var track = engine.RegisterTrack(CultivationQiPack.QiTrack());
        Assert.True(track.Ok, track.Refusal?.Message);
        if (withTechniques)
        {
            var tech = engine.RegisterTechniques(CultivationTechniquePack.Techniques());
            Assert.True(tech.Ok, tech.Refusal?.Message);
        }
        if (withAffixes)
        {
            var affix = engine.RegisterTechniqueAffixes(CultivationTechniquePack.Affixes());
            Assert.True(affix.Ok, affix.Refusal?.Message);
        }
        if (withFamilies)
        {
            var fam = engine.RegisterTechniqueFamilies(CultivationTechniquePack.Families());
            Assert.True(fam.Ok, fam.Refusal?.Message);
        }
        return engine;
    }

    static CultivationProgressState StateAt(
        string stageId, double labour = 0, double polish = 0,
        IReadOnlyDictionary<string, double>? banked = null,
        IReadOnlyDictionary<string, double>? affinities = null,
        string? element = null)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        if (banked is not null) foreach (var (k, v) in banked) result[k] = v;
        return new CultivationProgressState(
            Track, stageId, labour, polish, result,
            Affinities: affinities, ElementAffinity: element);
    }

    static ProfileState Profile(CultivationProgressState state) =>
        new(1, new Dictionary<string, CultivationProgressState> { [Track] = state });

    static CultivationEngine QiWithAffinities(string actorId, CultivationProgressState state)
    {
        var engine = Engine(withTechniques: true);
        var imported = engine.ImportProfile(actorId, Profile(state));
        Assert.True(imported.Ok, imported.Refusal?.Message);
        return engine;
    }

    [Fact]
    public void Full_loop_adopt_absorb_polish_breakthrough_banks_perfect_at_heaven_grade()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("a1", Track).Ok);
        for (var i = 0; i < 20; i++)
        {
            var round = engine.PerformActivity("a1", Track, Act);
            Assert.True(round.Ok, round.Refusal?.Message);
        }
        var before = engine.Progress("a1", Track)!;
        Assert.Equal(10, before.Labour);
        Assert.Equal(10, before.PolishLabour);
        var res = engine.AttemptBreakthrough("a1", Track);
        Assert.True(res.Ok, res.Refusal?.Message);
        var outcome = res.Value!;
        Assert.True(outcome.Success);
        Assert.Equal("heaven", outcome.Grade);
        Assert.Equal(1.3, outcome.GradeMultiplier);
        var affinity = before.Affinities.GetValueOrDefault("stat.qi_reservoir", 1);
        Assert.Equal(180 * 1.3 * affinity, outcome.Progress.Banked["stat.qi_reservoir"], 9);
        Assert.Equal("cultivation_stage.qi.breath_held", outcome.Progress.StageId);
        Assert.Single(outcome.Progress.History);
        Assert.Equal("heaven", outcome.Progress.History[0].Grade);
    }

    [Fact]
    public void Rushing_breakthrough_at_max_banks_less_than_polishing_to_perfect()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("a1", Track).Ok);
        for (var i = 0; i < 10; i++) Assert.True(engine.PerformActivity("a1", Track, Act).Ok);
        var res = engine.AttemptBreakthrough("a1", Track);
        Assert.True(res.Ok);
        var affinity = engine.Progress("a1", Track)!.Affinities.GetValueOrDefault("stat.qi_reservoir", 1);
        Assert.Equal(60 * affinity, res.Value!.Progress.Banked["stat.qi_reservoir"], 9);
    }

    [Fact]
    public void Breakthrough_before_labour_full_is_refused_and_changes_nothing()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("a1", Track).Ok);
        Assert.True(engine.PerformActivity("a1", Track, Act).Ok);
        var res = engine.AttemptBreakthrough("a1", Track);
        Assert.False(res.Ok);
        Assert.Equal("stage_labour_incomplete", res.Refusal!.Code);
        Assert.Equal(1, engine.Progress("a1", Track)!.Labour);
    }

    [Fact]
    public void Failed_breakthrough_loses_labour_fraction_and_polish_banked_untouched()
    {
        var track = CultivationQiPack.QiTrack();
        var stages = track.Stages.ToArray();
        stages[0] = stages[0] with
        {
            Breakthrough = stages[0].Breakthrough with { Chance = 0.5 },
        };
        track = track with { Stages = stages };
        var engine = new CultivationEngine(new CultivationEngineOptions(Dice: new FixedDice(0.99)));
        Assert.True(engine.RegisterTrack(track).Ok);
        Assert.True(engine.Adopt("a1", Track).Ok);
        for (var i = 0; i < 15; i++) Assert.True(engine.PerformActivity("a1", Track, Act).Ok);
        var res = engine.AttemptBreakthrough("a1", Track);
        Assert.True(res.Ok);
        Assert.False(res.Value!.Success);
        Assert.Equal(7.5, res.Value.Progress.Labour, 9);
        Assert.Equal(0, res.Value.Progress.PolishLabour);
        Assert.Empty(res.Value.Progress.Banked);
    }

    [Fact]
    public void Activity_before_adoption_is_refused_by_name()
    {
        var engine = Engine();
        var res = engine.PerformActivity("ghost", Track, Act);
        Assert.False(res.Ok);
        Assert.Equal("track_not_adopted", res.Refusal!.Code);
    }

    [Fact]
    public void Combat_seam_equal_factors_keep_amount_trained_hits_harder_clamp_caps()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("cultivator", Track).Ok);
        for (var i = 0; i < 20; i++) Assert.True(engine.PerformActivity("cultivator", Track, Act).Ok);
        var trained = engine.TransformDelta(new TransformDeltaInput("cultivator", "mortal", 12));
        Assert.True(trained > 12, $"expected >12, got {trained}");
        var self = engine.TransformDelta(new TransformDeltaInput("cultivator", "cultivator", 12));
        Assert.Equal(12, self);
        Assert.Equal(160, CultivationBridge.ScaleHpDelta(new ScaleHpDeltaInput(10, 100, 1)));
        Assert.Equal(-18, CultivationBridge.ScaleHpDelta(new ScaleHpDeltaInput(-9, 2, 1)));
    }

    [Fact]
    public void Yield_multiplier_from_rich_tile_speeds_labour_gain()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("a1", Track).Ok);
        var res = engine.PerformActivity("a1", Track, Act, yieldMultiplier: 1.8);
        Assert.True(res.Ok);
        Assert.Equal(1.8, res.Value!.YieldMultiplier);
        Assert.Equal(1.8, res.Value.Progress.Labour, 9);
        var bad = engine.PerformActivity("a1", Track, Act, yieldMultiplier: -1);
        Assert.False(bad.Ok);
        Assert.Equal("bad_yield_multiplier", bad.Refusal!.Code);
    }

    [Fact]
    public void Snapshot_round_trips_and_unknown_stage_refused_atomically()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("a1", Track).Ok);
        for (var i = 0; i < 3; i++) Assert.True(engine.PerformActivity("a1", Track, Act).Ok);
        var snap = engine.Snapshot("a1");
        var restored = Engine();
        Assert.True(restored.ImportProfile("a1", snap).Ok);
        Assert.Equal(3, restored.Progress("a1", Track)!.Labour);

        var badTracks = new Dictionary<string, CultivationProgressState>(snap.Tracks, StringComparer.Ordinal)
        {
            [Track] = snap.Tracks[Track] with { StageId = "nope" },
        };
        var res = restored.ImportProfile("a2", new ProfileState(1, badTracks));
        Assert.False(res.Ok);
        Assert.Null(restored.Progress("a2", Track));
    }

    [Fact]
    public void Grade_bands_by_polish_fraction()
    {
        Assert.Equal(("human", 1.0), BreakthroughService.GradeForPolish(0));
        Assert.Equal(("human", 1.0), BreakthroughService.GradeForPolish(0.39));
        Assert.Equal(("earth", 1.15), BreakthroughService.GradeForPolish(0.4));
        Assert.Equal(("earth", 1.15), BreakthroughService.GradeForPolish(0.79));
        Assert.Equal(("heaven", 1.3), BreakthroughService.GradeForPolish(0.8));
        Assert.Equal(("heaven", 1.3), BreakthroughService.GradeForPolish(1));
    }

    [Fact]
    public void Rushing_human_mid_polish_earth_history_records_successes_only()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("rusher", Track).Ok);
        for (var i = 0; i < 10; i++) Assert.True(engine.PerformActivity("rusher", Track, Act).Ok);
        var rushed = engine.AttemptBreakthrough("rusher", Track);
        Assert.True(rushed.Ok);
        Assert.Equal("human", rushed.Value!.Grade);
        var rushAffinity = rushed.Value.Progress.Affinities.GetValueOrDefault("stat.qi_reservoir", 1);
        Assert.Equal(60 * rushAffinity, rushed.Value.Progress.Banked["stat.qi_reservoir"], 9);
        Assert.Single(rushed.Value.Progress.History);
        Assert.Equal("minor", rushed.Value.Progress.History[0].Crossing);

        Assert.True(engine.Adopt("grinder", Track).Ok);
        for (var i = 0; i < 15; i++) Assert.True(engine.PerformActivity("grinder", Track, Act).Ok);
        var ground = engine.AttemptBreakthrough("grinder", Track);
        Assert.True(ground.Ok);
        Assert.Equal("earth", ground.Value!.Grade);
        var affinity = ground.Value.Progress.Affinities.GetValueOrDefault("stat.qi_reservoir", 1);
        var expected = (60 + (180 - 60) * 0.5) * 1.15 * affinity;
        Assert.Equal(expected, ground.Value.Progress.Banked["stat.qi_reservoir"], 9);
    }

    [Fact]
    public void Failed_breakthrough_records_no_grade_and_no_history_entry()
    {
        var track = CultivationQiPack.QiTrack();
        var stages = track.Stages.ToArray();
        stages[0] = stages[0] with { Breakthrough = stages[0].Breakthrough with { Chance = 0.5 } };
        track = track with { Stages = stages };
        var engine = new CultivationEngine(new CultivationEngineOptions(Dice: new FixedDice(0.99)));
        Assert.True(engine.RegisterTrack(track).Ok);
        Assert.True(engine.Adopt("unlucky", Track).Ok);
        for (var i = 0; i < 15; i++) Assert.True(engine.PerformActivity("unlucky", Track, Act).Ok);
        var res = engine.AttemptBreakthrough("unlucky", Track);
        Assert.True(res.Ok);
        Assert.False(res.Value!.Success);
        Assert.Null(res.Value.Grade);
        Assert.Empty(res.Value.Progress.History);
    }

    [Fact]
    public void History_round_trips_and_bad_history_refused_atomically()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("a1", Track).Ok);
        for (var i = 0; i < 10; i++) Assert.True(engine.PerformActivity("a1", Track, Act).Ok);
        Assert.True(engine.AttemptBreakthrough("a1", Track).Ok);
        var snap = engine.Snapshot("a1");
        Assert.Single(snap.Tracks[Track].History!);

        var restored = Engine();
        Assert.True(restored.ImportProfile("a2", snap).Ok);
        Assert.Single(restored.Progress("a2", Track)!.History);

        var badTracks = new Dictionary<string, CultivationProgressState>(snap.Tracks, StringComparer.Ordinal)
        {
            [Track] = snap.Tracks[Track] with
            {
                History = new[] { new BreakthroughHistoryEntry(null!, null!, null!) },
            },
        };
        var res = restored.ImportProfile("a3", new ProfileState(1, badTracks));
        Assert.False(res.Ok);
        Assert.Equal("profile_bad_history", res.Refusal!.Code);
        Assert.Null(restored.Progress("a3", Track));
    }

    [Fact]
    public void Combined_power_is_additive_and_specialist_wins_at_equal_time()
    {
        Assert.Equal(0, CultivationRuler.CombinedPower(Array.Empty<double>()));
        Assert.Equal(100, CultivationRuler.CombinedPower(new[] { 100.0 }));
        Assert.Equal(200, CultivationRuler.CombinedPower(new[] { 100.0, 100.0 }));
        Assert.Equal(300, CultivationRuler.CombinedPower(new[] { 100.0, 100.0, 100.0 }));
        const double specialist = 1e24;
        var dabblerSameTime = CultivationRuler.CombinedPower(new[] { 1e12, 1e12, 1e12 });
        Assert.True(CultivationRuler.FactorFromPower(specialist, 5000) > CultivationRuler.FactorFromPower(dabblerSameTime, 5000));
        var dualAt30 = CultivationRuler.CombinedPower(new[] { specialist, specialist });
        Assert.True(CultivationRuler.FactorFromPower(dualAt30, 5000) > CultivationRuler.FactorFromPower(specialist, 5000));
    }

    [Fact]
    public void Shared_slot_pool_counts_equipped_across_tracks_against_one_capacity()
    {
        var engine = Engine(envTags: Tags(("item:healing-potion-minor", 1)));
        var qi = CultivationQiPack.QiTrack();
        string Remap(string id) => id.Replace("cultivation_stage.qi.", "cultivation_stage.body.");
        var bodyStages = qi.Stages.Select(s => s with { Id = Remap(s.Id) }).ToArray();
        var bodyRealms = qi.Realms.Select(r => r with { StageIds = r.StageIds.Select(Remap).ToArray() }).ToArray();
        var bodyActivities = qi.Activities.Select(a => a with { TrackId = "cultivation.body" }).ToArray();
        var bodyTrack = qi with { Id = "cultivation.body", Stages = bodyStages, Realms = bodyRealms, Activities = bodyActivities };
        Assert.True(engine.RegisterTrack(bodyTrack).Ok);
        var bodyTechnique = new TechniqueDef(
            "technique.body.test_art", "cultivation.body", "cultivation.technique.base.breathing", "internal", 0,
            new[] { new TechniqueEffectDef("yield", 1.1, 1.2) }, Slot: "internal");
        Assert.True(engine.RegisterTechniques(CultivationTechniquePack.Techniques().Append(bodyTechnique).ToArray()).Ok);

        var neutral = NeutralAffinities();
        var bodyStage0 = bodyTrack.Stages[0];
        var multiProfile = new ProfileState(1, new Dictionary<string, CultivationProgressState>
        {
            [Track] = StateAt(qi.Stages[65].Id, 30, 0, affinities: neutral, element: "earth"),
            ["cultivation.body"] = new CultivationProgressState(
                "cultivation.body", bodyStage0.Id, 0, 0, new Dictionary<string, double>(),
                Affinities: neutral, ElementAffinity: "earth"),
        });
        Assert.True(engine.ImportProfile("multi", multiProfile).Ok);

        Assert.True(engine.LearnTechnique("multi", Track, "technique.qi.breathing_flow").Ok);
        Assert.True(engine.LearnTechnique("multi", Track, "technique.qi.reservoir_flow").Ok);
        Assert.True(engine.LearnTechnique("multi", "cultivation.body", "technique.body.test_art").Ok);
        Assert.True(engine.EquipTechnique("multi", Track, "technique.qi.breathing_flow").Ok);
        Assert.True(engine.EquipTechnique("multi", Track, "technique.qi.reservoir_flow").Ok);
        var squeezed = engine.EquipTechnique("multi", "cultivation.body", "technique.body.test_art");
        Assert.False(squeezed.Ok);
        Assert.Equal("technique_slots_full", squeezed.Refusal!.Code);
        Assert.Equal(2, engine.SharedSlotCapacity("multi", "internal"));
        Assert.Equal(2, engine.EquippedCountAcrossTracks("multi", "internal"));
        Assert.True(engine.UnequipTechnique("multi", Track, "technique.qi.reservoir_flow").Ok);
        Assert.True(engine.EquipTechnique("multi", "cultivation.body", "technique.body.test_art").Ok);
    }

    [Fact]
    public void Polish_multiplier_converts_spent_labour_into_polish_faster()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("p1", Track).Ok);
        for (var i = 0; i < 10; i++) Assert.True(engine.PerformActivity("p1", Track, Act).Ok);
        var boosted = engine.PerformActivity("p1", Track, Act, polishMultiplier: 2);
        Assert.True(boosted.Ok);
        Assert.Equal(2, boosted.Value!.AppliedPolish, 9);
        Assert.Equal(2, engine.Progress("p1", Track)!.PolishLabour, 9);
    }

    [Fact]
    public void Gate_discount_reduces_trend_channel_gate_amount_only_when_equipped()
    {
        var qi = CultivationQiPack.QiTrack();
        var stages = qi.Stages.ToArray();
        stages[1] = stages[1] with
        {
            Requires = new CultivationGate[] { new ChannelGate("stat.qi_reservoir", 70) },
        };
        var def = qi with { Stages = stages };
        var engine = new CultivationEngine(new CultivationEngineOptions(Dice: new FixedDice(0)));
        Assert.True(engine.RegisterTrack(def).Ok);
        var testGate = new TechniqueDef(
            "technique.qi.test_gate", Track, "test.gate", "internal", 0,
            new[] { new TechniqueEffectDef("gate", 0.8, 0.81) },
            TrendId: "reservoir", TrendChannelId: "stat.qi_reservoir");
        Assert.True(engine.RegisterTechniques(new[] { testGate }).Ok);
        Assert.True(engine.Adopt("g1", Track).Ok);
        for (var i = 0; i < 10; i++) Assert.True(engine.PerformActivity("g1", Track, Act).Ok);
        var blocked = engine.AttemptBreakthrough("g1", Track);
        Assert.False(blocked.Ok);
        Assert.Equal("gate_unmet", blocked.Refusal!.Code);
        Assert.True(engine.LearnTechnique("g1", Track, "technique.qi.test_gate").Ok);
        Assert.True(engine.EquipTechnique("g1", Track, "technique.qi.test_gate").Ok);
        var passed = engine.AttemptBreakthrough("g1", Track);
        Assert.True(passed.Ok, passed.Refusal?.Message);
        Assert.True(passed.Value!.Success);
    }

    [Fact]
    public void Learn_gates_by_realm_order_and_equip_requires_learned()
    {
        var engine = Engine(withTechniques: true);
        Assert.True(engine.ImportProfile("a1", Profile(StateAt(CultivationQiPack.QiTrack().Stages[0].Id, affinities: NeutralAffinities()))).Ok);

        var locked = engine.LearnTechnique("a1", Track, "technique.qi.meridian_flow");
        Assert.False(locked.Ok);
        Assert.Equal("technique_realm_locked", locked.Refusal!.Code);

        var notLearned = engine.EquipTechnique("a1", Track, "technique.qi.breathing_flow");
        Assert.False(notLearned.Ok);
        Assert.Equal("technique_not_learned", notLearned.Refusal!.Code);

        Assert.True(engine.LearnTechnique("a1", Track, "technique.qi.breathing_flow").Ok);
        var dup = engine.LearnTechnique("a1", Track, "technique.qi.breathing_flow");
        Assert.False(dup.Ok);
        Assert.Equal("technique_already_learned", dup.Refusal!.Code);

        Assert.True(engine.EquipTechnique("a1", Track, "technique.qi.breathing_flow").Ok);
        Assert.Equal("technique.qi.breathing_flow", engine.Progress("a1", Track)!.TechniqueId);
        Assert.True(engine.UnequipTechnique("a1", Track, "technique.qi.breathing_flow").Ok);
        Assert.Null(engine.Progress("a1", Track)!.TechniqueId);
    }

    [Fact]
    public void Tag_requirements_gate_learning_via_environment_tags()
    {
        var noTags = Engine(envTags: Tags(), withTechniques: true);
        Assert.True(noTags.Adopt("hero-t", Track).Ok);
        var blockedState = noTags.TechniqueRequirementState("hero-t", Track, "technique.qi.human_heritage_flow");
        Assert.NotNull(blockedState);
        Assert.False(blockedState!.TagMet);
        Assert.Equal("tag", blockedState.Unmet!.Kind);
        var refused = noTags.LearnTechnique("hero-t", Track, "technique.qi.human_heritage_flow");
        Assert.False(refused.Ok);
        Assert.Equal("technique_tag_unmet", refused.Refusal!.Code);

        var human = Engine(envTags: Tags(("ancestry:human", 1)), withTechniques: true);
        Assert.True(human.Adopt("hero-t", Track).Ok); // same actor id -> same affinities roll
        var openState = human.TechniqueRequirementState("hero-t", Track, "technique.qi.human_heritage_flow");
        Assert.True(openState!.Met);
        Assert.True(human.LearnTechnique("hero-t", Track, "technique.qi.human_heritage_flow").Ok);
    }

    [Fact]
    public void Family_rules_same_family_free_cross_costs_blocked_refused_transfer_pays_less()
    {
        var engine = Engine(envTags: Tags(("comprehension", 2)), withTechniques: true, withFamilies: true);
        var qi = CultivationQiPack.QiTrack();
        var neutral = NeutralAffinities();
        var outputDom = new Dictionary<string, double>(neutral, StringComparer.Ordinal) { ["stat.qi_output"] = 1.25 };
        void MkActor(string id, int stageIdx, double labour, IReadOnlyDictionary<string, double> affinities)
        {
            var imported = engine.ImportProfile(id, Profile(StateAt(qi.Stages[stageIdx].Id, labour, affinities: affinities)));
            Assert.True(imported.Ok, imported.Refusal?.Message);
        }

        MkActor("monk", 36, 20, neutral);
        Assert.True(engine.LearnTechnique("monk", Track, "technique.qi.refine_flow").Ok);
        Assert.True(engine.LearnTechnique("monk", Track, "technique.qi.spirit_return_flow").Ok);
        Assert.True(engine.LearnTechnique("monk", Track, "technique.qi.output_flow").Ok);
        Assert.True(engine.EquipTechnique("monk", Track, "technique.qi.refine_flow").Ok);
        Assert.True(engine.UnequipTechnique("monk", Track, "technique.qi.refine_flow").Ok);
        var labourAfterUnequip = engine.Progress("monk", Track)!.Labour;
        Assert.Equal(8.1, labourAfterUnequip, 9); // 20 - 2 - 6 - 3 = 9; unequip internal −10%
        Assert.True(engine.EquipTechnique("monk", Track, "technique.qi.spirit_return_flow").Ok);
        Assert.Equal(labourAfterUnequip, engine.Progress("monk", Track)!.Labour);

        var slotFull = engine.EquipTechnique("monk", Track, "technique.qi.output_flow");
        Assert.False(slotFull.Ok);
        Assert.Equal("technique_slots_full", slotFull.Refusal!.Code);
        Assert.True(engine.UnequipTechnique("monk", Track, "technique.qi.spirit_return_flow").Ok);
        var blocked = engine.EquipTechnique("monk", Track, "technique.qi.output_flow");
        Assert.False(blocked.Ok);
        Assert.Equal("technique_family_blocked", blocked.Refusal!.Code);

        MkActor("convert", 65, 20, outputDom);
        Assert.True(engine.LearnTechnique("convert", Track, "technique.qi.refine_flow").Ok);
        Assert.True(engine.EquipTechnique("convert", Track, "technique.qi.refine_flow").Ok);
        Assert.True(engine.LearnTechnique("convert", Track, "technique.qi.ascension_output", new StandingContext(TerrainTags: new[] { "volcanic" })).Ok);
        Assert.True(engine.EquipTechnique("convert", Track, "technique.qi.ascension_output").Ok);
        Assert.Equal(5.4, engine.Progress("convert", Track)!.Labour, 9);

        Assert.True(engine.LearnTechnique("monk", Track, "technique.qi.breathing_flow").Ok);
        Assert.True(engine.EquipTechnique("monk", Track, "technique.qi.breathing_flow").Ok);
        Assert.Equal("buddhist", engine.Progress("monk", Track)!.LastFamilyId);
    }

    [Fact]
    public void Slots_by_tier_capacity_grows_with_realm_and_equipped_effects_multiply()
    {
        var engine = Engine(envTags: Tags(("item:healing-potion-minor", 1)), withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        var neutral = NeutralAffinities();
        void Mk(string id, int stageIdx)
        {
            var imported = engine.ImportProfile(id, Profile(StateAt(qi.Stages[stageIdx].Id, 30, affinities: neutral, element: "earth")));
            Assert.True(imported.Ok, imported.Refusal?.Message);
        }

        Mk("junior", 0);
        Assert.True(engine.LearnTechnique("junior", Track, "technique.qi.breathing_flow").Ok);
        Assert.True(engine.LearnTechnique("junior", Track, "technique.qi.reservoir_flow").Ok);
        Assert.True(engine.EquipTechnique("junior", Track, "technique.qi.breathing_flow").Ok);
        var full = engine.EquipTechnique("junior", Track, "technique.qi.reservoir_flow");
        Assert.False(full.Ok);
        Assert.Equal("technique_slots_full", full.Refusal!.Code);

        Mk("senior", 65);
        foreach (var id in new[] { "technique.qi.breathing_flow", "technique.qi.reservoir_flow", "technique.qi.meridian_flow" })
            Assert.True(engine.LearnTechnique("senior", Track, id).Ok, id);
        Assert.True(engine.EquipTechnique("senior", Track, "technique.qi.breathing_flow").Ok);
        Assert.True(engine.EquipTechnique("senior", Track, "technique.qi.reservoir_flow").Ok);
        var fx = engine.EquippedTechniqueEffects("senior", Track);
        var progress = engine.Progress("senior", Track)!;
        double Single(string techId)
        {
            var def = engine.Techniques.Get(techId)!;
            var resolved = CultivationTechniques.ResolveTechniqueEffects(def,
                progress.TechniqueRolls.TryGetValue(techId, out var r) ? r : null, progress.ElementAffinity);
            return resolved.GetValueOrDefault(TechniqueValues.EffectYield, 1);
        }
        var expected = Single("technique.qi.breathing_flow") * Single("technique.qi.reservoir_flow");
        Assert.Equal(expected, fx.YieldMultiplier, 9);
        var third = engine.EquipTechnique("senior", Track, "technique.qi.meridian_flow");
        Assert.False(third.Ok);
        Assert.Equal("technique_slots_full", third.Refusal!.Code);
    }

    [Fact]
    public void Drawbacks_resolve_into_equipped_effects()
    {
        var engine = Engine(envTags: Tags(("item:healing-potion-minor", 1)), withTechniques: true);
        Assert.True(engine.ImportProfile("d1", Profile(StateAt(
            CultivationQiPack.QiTrack().Stages[0].Id, affinities: NeutralAffinities()))).Ok);
        Assert.True(engine.LearnTechnique("d1", Track, "technique.qi.reservoir_reservoir").Ok);
        Assert.True(engine.EquipTechnique("d1", Track, "technique.qi.reservoir_reservoir").Ok);
        var fx = engine.EquippedTechniqueEffects("d1", Track);
        Assert.True(fx.YieldMultiplier < 1, $"yield drawback <1, got {fx.YieldMultiplier}");
        Assert.True(fx.BankMultiplier >= 1);
    }

    [Fact]
    public void Element_resonance_boosts_effects_by_ten_percent_for_matching_element()
    {
        var engine = Engine(withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        var neutral = NeutralAffinities();
        foreach (var (id, element) in new[] { ("earth-adept", "earth"), ("fire-adept", "fire") })
        {
            Assert.True(engine.ImportProfile(id, Profile(StateAt(qi.Stages[0].Id, affinities: neutral, element: element))).Ok);
            Assert.True(engine.LearnTechnique(id, Track, "technique.qi.breathing_flow").Ok);
            Assert.True(engine.EquipTechnique(id, Track, "technique.qi.breathing_flow").Ok);
        }
        var earthFx = engine.EquippedTechniqueEffects("earth-adept", Track);
        var fireFx = engine.EquippedTechniqueEffects("fire-adept", Track);
        var earthRoll = engine.Progress("earth-adept", Track)!.TechniqueRolls["technique.qi.breathing_flow"]["yield"];
        var fireRoll = engine.Progress("fire-adept", Track)!.TechniqueRolls["technique.qi.breathing_flow"]["yield"];
        Assert.InRange(earthFx.YieldMultiplier, earthRoll * 1.1 - 1e-3, earthRoll * 1.1 + 1e-3);
        Assert.InRange(fireFx.YieldMultiplier, fireRoll - 1e-3, fireRoll + 1e-3);
    }

    [Fact]
    public void Element_match_gate_requires_thunder_dominant_cultivators()
    {
        var engine = Engine(withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        var neutral = NeutralAffinities();
        Assert.True(engine.ImportProfile("storm-adept", Profile(StateAt(qi.Stages[60].Id, 20, affinities: neutral, element: "thunder"))).Ok);
        Assert.True(engine.ImportProfile("fire-adept-2", Profile(StateAt(qi.Stages[60].Id, 20, affinities: neutral, element: "fire"))).Ok);
        Assert.True(engine.LearnTechnique("storm-adept", Track, "technique.qi.tribulation_flow").Ok);
        var blocked = engine.LearnTechnique("fire-adept-2", Track, "technique.qi.tribulation_flow");
        Assert.False(blocked.Ok);
        Assert.Equal("technique_element_unmet", blocked.Refusal!.Code);
    }

    [Fact]
    public void Comprehension_shifts_learn_rolls_upward()
    {
        double Yield(int comprehension)
        {
            var engine = Engine(envTags: Tags(("comprehension", comprehension)), withTechniques: true);
            Assert.True(engine.ImportProfile("sage", Profile(StateAt(
                CultivationQiPack.QiTrack().Stages[0].Id, affinities: NeutralAffinities(), element: "earth"))).Ok);
            Assert.True(engine.LearnTechnique("sage", Track, "technique.qi.breathing_flow").Ok);
            return engine.Progress("sage", Track)!.TechniqueRolls["technique.qi.breathing_flow"]["yield"];
        }
        var dull = Yield(0);
        var bright = Yield(5);
        Assert.True(bright > dull, $"comprehension 5 roll {bright} > comprehension 0 roll {dull}");
    }

    [Fact]
    public void Drop_claim_respects_learn_gates_and_accepts_a_claimable_seed()
    {
        var engine = Engine(withTechniques: true);
        Assert.True(engine.Adopt("dropper", Track).Ok);
        var claimed = false;
        var allowed = new HashSet<string>
        {
            "technique_realm_locked", "technique_affinity_unmet", "technique_tag_unmet",
            "technique_element_unmet", "technique_comprehension_unmet", "technique_item_unmet",
            "technique_environment_unmet", "technique_already_learned",
        };
        for (var i = 0; i < 40 && !claimed; i++)
        {
            var res = engine.ClaimTechniqueDrop("dropper", Track, $"drop-seed-{i}", 0.2);
            if (res.Ok) claimed = true;
            else Assert.True(allowed.Contains(res.Refusal!.Code), $"named refusal, got {res.Refusal.Code}");
        }
        Assert.True(claimed, "some seed yields a claimable drop at realm 0");
        Assert.NotEmpty(engine.Progress("dropper", Track)!.LearnedTechniques);
    }

    [Fact]
    public void School_axis_arts_gate_on_school_tag()
    {
        CultivationEngine MkEngine(IReadOnlyDictionary<string, double> tags)
        {
            var engine = Engine(envTags: tags, withTechniques: true);
            Assert.True(engine.ImportProfile("wanderer", Profile(StateAt(
                CultivationQiPack.QiTrack().Stages[18].Id, 10, affinities: NeutralAffinities(), element: "earth"))).Ok);
            return engine;
        }
        var outsider = MkEngine(Tags());
        var blocked = outsider.LearnTechnique("wanderer", Track, "technique.qi.righteous_path_flow");
        Assert.False(blocked.Ok);
        Assert.Equal("technique_tag_unmet", blocked.Refusal!.Code);

        var insider = MkEngine(Tags(("school:righteous", 1)));
        Assert.True(insider.LearnTechnique("wanderer", Track, "technique.qi.righteous_path_flow").Ok);
    }

    [Fact]
    public void Combat_enhancement_seam_arts_scale_outgoing_and_movement_wards_incoming()
    {
        var engine = Engine(envTags: Tags(), withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        Assert.True(engine.ImportProfile("striker", Profile(StateAt(
            qi.Stages[18].Id, 40, affinities: NeutralAffinities(), element: "earth"))).Ok);
        Assert.True(engine.LearnTechnique("striker", Track, "technique.qi.sword_art_flow").Ok);
        Assert.True(engine.LearnTechnique("striker", Track, "technique.qi.mist_step_flow").Ok);

        var plain = engine.TransformDelta(new TransformDeltaInput("striker", "mortal", 100));
        Assert.True(engine.EquipTechnique("striker", Track, "technique.qi.sword_art_flow").Ok);
        var boosted = engine.TransformDelta(new TransformDeltaInput("striker", "mortal", 100));
        Assert.True(boosted > plain, $"damage enhancement {plain} -> {boosted}");

        var exposed = engine.TransformDelta(new TransformDeltaInput("mortal", "striker", 100));
        Assert.True(engine.EquipTechnique("striker", Track, "technique.qi.mist_step_flow").Ok);
        var shielded = engine.TransformDelta(new TransformDeltaInput("mortal", "striker", 100));
        Assert.True(shielded < exposed, $"ward {exposed} -> {shielded}");
        Assert.Equal(
            new[] { "technique.qi.mist_step_flow", "technique.qi.sword_art_flow" },
            engine.Progress("striker", Track)!.EquippedTechniques.OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Power_attack_enhancement_rides_the_seam_for_a_fighter()
    {
        var engine = Engine(envTags: Tags(("class:fighter", 1)), withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        Assert.True(engine.ImportProfile("fighter-1", Profile(StateAt(
            qi.Stages[18].Id, 30, affinities: NeutralAffinities(), element: "metal"))).Ok);
        var before = engine.TransformDelta(new TransformDeltaInput("fighter-1", "mortal", 100));
        Assert.True(engine.LearnTechnique("fighter-1", Track, "technique.qi.power_attack_output").Ok);
        Assert.True(engine.EquipTechnique("fighter-1", Track, "technique.qi.power_attack_output").Ok);
        var after = engine.TransformDelta(new TransformDeltaInput("fighter-1", "mortal", 100));
        Assert.True(after > before, $"enhanced {before} -> {after}");
        var def = engine.Techniques.Get("technique.qi.power_attack_output")!;
        Assert.Equal("pf2e:feat:power-attack", def.EnhancesRef);
        Assert.Equal("arts", def.Category);
    }

    [Fact]
    public void Switching_economics_unequip_internal_scatters_transfer_crossing_burns_discounted_foundation()
    {
        var engine = Engine(envTags: Tags(("comprehension", 2)), withTechniques: true, withFamilies: true);
        var qi = CultivationQiPack.QiTrack();
        var neutral = NeutralAffinities();
        var outputDom = new Dictionary<string, double>(neutral, StringComparer.Ordinal) { ["stat.qi_output"] = 1.25 };
        var banked = new Dictionary<string, double> { ["stat.qi_reservoir"] = 1000 };
        Assert.True(engine.ImportProfile("switcher", Profile(StateAt(
            qi.Stages[65].Id, 20, 5, banked, outputDom, "earth"))).Ok);

        Assert.True(engine.LearnTechnique("switcher", Track, "technique.qi.refine_flow").Ok);
        Assert.True(engine.EquipTechnique("switcher", Track, "technique.qi.refine_flow").Ok);
        Assert.True(engine.UnequipTechnique("switcher", Track, "technique.qi.refine_flow").Ok);
        var afterUnequip = engine.Progress("switcher", Track)!;
        Assert.Equal(16.2, afterUnequip.Labour, 9);
        Assert.Equal(0, afterUnequip.PolishLabour);
        Assert.Equal(1000, afterUnequip.Banked["stat.qi_reservoir"]);

        Assert.True(engine.EquipTechnique("switcher", Track, "technique.qi.refine_flow").Ok);
        Assert.Equal(16.2, engine.Progress("switcher", Track)!.Labour, 9);

        Assert.True(engine.LearnTechnique("switcher", Track, "technique.qi.ascension_output", new StandingContext(TerrainTags: new[] { "volcanic" })).Ok);
        var labourBefore = engine.Progress("switcher", Track)!.Labour;
        Assert.True(engine.EquipTechnique("switcher", Track, "technique.qi.ascension_output").Ok);
        var afterCross = engine.Progress("switcher", Track)!;
        Assert.Equal(labourBefore * 0.9, afterCross.Labour, 9);
        Assert.Equal(950, afterCross.Banked["stat.qi_reservoir"], 9);
    }

    [Fact]
    public void Affinity_requirements_gate_learning_with_crafted_affinities()
    {
        var engine = Engine(withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        var affinities = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["stat.qi_reservoir"] = 1,
            ["stat.qi_output"] = 1.25,
            ["stat.qi_refine"] = 1,
            ["stat.qi_flow"] = 1,
            ["stat.qi_renewal"] = 0.8,
        };
        Assert.True(engine.ImportProfile("adept", Profile(StateAt(qi.Stages[18].Id, 10, affinities: affinities))).Ok);
        Assert.True(engine.LearnTechnique("adept", Track, "technique.qi.output_output").Ok);
        var blocked = engine.LearnTechnique("adept", Track, "technique.qi.breathing_renewal");
        Assert.False(blocked.Ok);
        Assert.Equal("technique_affinity_unmet", blocked.Refusal!.Code);
    }

    [Fact]
    public void Dissolve_is_permanent_and_abandon_removes_progress()
    {
        var engine = Engine(envTags: Tags(), withTechniques: true);
        Assert.True(engine.ImportProfile("d1", Profile(StateAt(
            CultivationQiPack.QiTrack().Stages[0].Id, affinities: NeutralAffinities()))).Ok);
        const string learnableId = "technique.qi.breathing_flow";
        Assert.True(engine.LearnTechnique("d1", Track, learnableId).Ok);
        Assert.True(engine.DissolveTechnique("d1", Track, learnableId).Ok);
        var progress = engine.Progress("d1", Track)!;
        Assert.Contains(learnableId, progress.DissolvedTechniques);
        Assert.DoesNotContain(learnableId, progress.LearnedTechniques);
        var again = engine.LearnTechnique("d1", Track, learnableId);
        Assert.False(again.Ok);
        Assert.Equal("technique_dissolved", again.Refusal!.Code);
        var twice = engine.DissolveTechnique("d1", Track, learnableId);
        Assert.False(twice.Ok);
        Assert.Equal("technique_already_dissolved", twice.Refusal!.Code);

        var abandoned = engine.Abandon("d1", Track);
        Assert.True(abandoned.Ok);
        Assert.Null(engine.Progress("d1", Track));
        Assert.Equal("track_not_adopted", engine.Abandon("d1", Track).Refusal!.Code);
    }

    [Fact]
    public void Equipped_gate_multipliers_read_trend_channels()
    {
        var engine = Engine(withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        Assert.True(engine.ImportProfile("gate-reader", Profile(StateAt(
            qi.Stages[0].Id, 0, affinities: NeutralAffinities(), element: "earth"))).Ok);
        Assert.True(engine.LearnTechnique("gate-reader", Track, "technique.qi.breathing_output").Ok);
        Assert.True(engine.EquipTechnique("gate-reader", Track, "technique.qi.breathing_output").Ok);
        var gate = engine.EquippedGateMultipliers("gate-reader", Track);
        Assert.True(gate.ContainsKey("stat.qi_output"));
        Assert.Equal(engine.EquippedTechniqueEffects("gate-reader", Track).GateMultiplier, gate["stat.qi_output"], 9);
        Assert.Equal("stat.qi_output", engine.EquippedTechniqueEffects("gate-reader", Track).GateChannelId);
    }

    sealed class RecordingResources : ResourcePort
    {
        public bool Affords { get; set; } = true;
        public List<IReadOnlyList<string>> Spent { get; } = new();
        public bool CanAfford(string actorId, IReadOnlyList<string> itemIds) => Affords;
        public void Spend(string actorId, IReadOnlyList<string> itemIds) => Spent.Add(itemIds.ToArray());
    }

    static IReadOnlyDictionary<string, double> OutputDominantAffinities()
    {
        var affinities = new Dictionary<string, double>(NeutralAffinities(), StringComparer.Ordinal)
        {
            ["stat.qi_output"] = 1.25,
        };
        return affinities;
    }

    [Fact]
    public void Item_held_gate_refuses_without_elixir_tag_and_learns_with_it()
    {
        var tags = new Dictionary<string, double>(StringComparer.Ordinal);
        var engine = Engine(envTags: tags, withTechniques: true);
        Assert.True(engine.ImportProfile("holder", Profile(StateAt(
            CultivationQiPack.QiTrack().Stages[0].Id, 30, affinities: NeutralAffinities()))).Ok);
        var refused = engine.LearnTechnique("holder", Track, "technique.qi.reservoir_flow");
        Assert.False(refused.Ok);
        Assert.Equal("technique_item_unmet", refused.Refusal!.Code);
        tags["item:healing-potion-minor"] = 1;
        Assert.True(engine.LearnTechnique("holder", Track, "technique.qi.reservoir_flow").Ok);
    }

    [Fact]
    public void Item_consumed_gate_spends_one_elixir_on_success_only()
    {
        var resources = new RecordingResources();
        var tags = new Dictionary<string, double>(StringComparer.Ordinal);
        var engine = Engine(envTags: tags, resources: resources, withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        Assert.True(engine.ImportProfile("burner", Profile(StateAt(
            qi.Stages[18].Id, 30, affinities: NeutralAffinities(), element: "earth"))).Ok);
        var refused = engine.LearnTechnique("burner", Track, "technique.qi.renewal_flow");
        Assert.False(refused.Ok);
        Assert.Equal("technique_item_unmet", refused.Refusal!.Code);
        Assert.Empty(resources.Spent);
        tags["item:healing-potion-minor"] = 1;
        Assert.True(engine.LearnTechnique("burner", Track, "technique.qi.renewal_flow").Ok);
        var spent = Assert.Single(resources.Spent);
        Assert.Equal(new[] { "healing-potion-minor" }, spent.ToArray());
    }

    [Fact]
    public void Item_consumed_without_resource_port_refuses_and_learns_nothing()
    {
        var engine = Engine(envTags: Tags(("item:healing-potion-minor", 1)), withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        Assert.True(engine.ImportProfile("stranded", Profile(StateAt(
            qi.Stages[18].Id, 30, affinities: NeutralAffinities(), element: "earth"))).Ok);
        var refused = engine.LearnTechnique("stranded", Track, "technique.qi.renewal_flow");
        Assert.False(refused.Ok);
        Assert.Equal("resource_port_not_configured", refused.Refusal!.Code);
        Assert.DoesNotContain("technique.qi.renewal_flow", engine.Progress("stranded", Track)!.LearnedTechniques);
    }

    [Fact]
    public void Environment_gate_ascension_refuses_off_volcanic_ground_and_learns_standing_on_it()
    {
        var engine = Engine(envTags: Tags(("comprehension", 1)), withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        Assert.True(engine.ImportProfile("firewalker", Profile(StateAt(
            qi.Stages[65].Id, 30, affinities: OutputDominantAffinities(), element: "earth"))).Ok);
        var refused = engine.LearnTechnique("firewalker", Track, "technique.qi.ascension_output");
        Assert.False(refused.Ok);
        Assert.Equal("technique_environment_unmet", refused.Refusal!.Code);
        var wrongGround = engine.LearnTechnique("firewalker", Track, "technique.qi.ascension_output",
            new StandingContext(TerrainTags: new[] { "forest" }, FieldBand: "ordinary"));
        Assert.False(wrongGround.Ok);
        var ok = engine.LearnTechnique("firewalker", Track, "technique.qi.ascension_output",
            new StandingContext(TerrainTags: new[] { "volcanic" }));
        Assert.True(ok.Ok, ok.Refusal?.Message);
    }

    [Fact]
    public void Environment_band_gate_and_checklist_verdicts()
    {
        var engine = Engine(envTags: Tags(), withTechniques: true);
        var qi = CultivationQiPack.QiTrack();
        Assert.True(engine.ImportProfile("hermit", Profile(StateAt(
            qi.Stages[65].Id, 30, affinities: NeutralAffinities(), element: "earth"))).Ok);
        // Realm order 6 starts at stage 36 (realm 4)? Use the realm-6 entry stage.
        var realm6 = qi.Realms.First(r => r.Order == 6);
        var stage6 = qi.Stages.First(st => st.Id == realm6.StageIds[0]);
        Assert.True(engine.ImportProfile("hermit", Profile(StateAt(
            stage6.Id, 30, affinities: NeutralAffinities(), element: "earth"))).Ok);
        var state = engine.TechniqueRequirementState("hermit", Track, "technique.qi.chaos_cycle_flow",
            new StandingContext(FieldBand: "barren"));
        Assert.NotNull(state);
        Assert.True(state!.EnvironmentMet);
        var envCheck = state.Checks.First(c => c.Requirement.Kind == "environment");
        Assert.True(envCheck.Met);
        var noStanding = engine.TechniqueRequirementState("hermit", Track, "technique.qi.chaos_cycle_flow");
        Assert.False(noStanding!.EnvironmentMet);
        Assert.False(noStanding.Checks.First(c => c.Requirement.Kind == "environment").Met);
    }

    [Fact]
    public void Registry_rejects_environment_requirement_with_no_fields_and_empty_item_id()
    {
        var engine = Engine(withTechniques: true);
        var first = CultivationTechniquePack.Techniques()[0];
        var badEnv = first with
        {
            Id = "technique.qi.bad_env",
            Requirements = new[] { new TechniqueRequirement("environment") },
        };
        var refusedEnv = engine.RegisterTechniques(new[] { badEnv });
        Assert.False(refusedEnv.Ok);
        Assert.Equal("technique_bad_requirement", refusedEnv.Refusal!.Code);
        var badItem = first with
        {
            Id = "technique.qi.bad_item",
            Requirements = new[] { new TechniqueRequirement("itemConsumed", ItemId: "") },
        };
        var refusedItem = engine.RegisterTechniques(new[] { badItem });
        Assert.False(refusedItem.Ok);
        Assert.Equal("technique_bad_requirement", refusedItem.Refusal!.Code);
    }

    [Fact]
    public void Breakthrough_outcome_classifies_minor_vs_major_crossings()
    {
        var engine = Engine();
        // Engine() already registers the qi track; adopt a1 then import a2/a3 at the
        // boundaries to classify the two crossing kinds.
        Assert.True(engine.Adopt("a1", Track).Ok);
        Assert.NotNull(engine.Progress("a1", Track));
        var qi = CultivationQiPack.QiTrack();
        var s0 = qi.Stages[0];
        Assert.True(engine.ImportProfile("a2", Profile(StateAt(s0.Id, s0.Labour))).Ok);
        var minor = engine.AttemptBreakthrough("a2", Track);
        Assert.True(minor.Ok, minor.Refusal?.Message);
        Assert.Equal("minor", minor.Value!.Crossing);
        Assert.Equal(minor.Value.FromRealmId, minor.Value.ToRealmId);

        var s8 = qi.Stages[8];
        var banked = qi.Channels.ToDictionary(c => c.Name, _ => 1e30, StringComparer.Ordinal);
        Assert.True(engine.ImportProfile("a3", Profile(StateAt(s8.Id, s8.Labour, 0, banked))).Ok);
        var major = engine.AttemptBreakthrough("a3", Track);
        Assert.True(major.Ok, major.Refusal?.Message);
        Assert.Equal("major", major.Value!.Crossing);
        Assert.Equal("cultivation_realm.qi.qi_refining", major.Value.FromRealmId);
        Assert.Equal("cultivation_realm.qi.foundation", major.Value.ToRealmId);
        Assert.Equal("cultivation_realm.qi.foundation", engine.RealmProjection("a3", Track)!.Realm.Id);
    }

    [Fact]
    public void Combat_smoke_same_raw_hit_scales_early_vs_late_actor_exactly_as_factors_predict()
    {
        var engine = Engine();
        Assert.True(engine.Adopt("early", Track).Ok);
        for (var i = 0; i < 20; i++) Assert.True(engine.PerformActivity("early", Track, Act).Ok);
        var qi = CultivationQiPack.QiTrack();
        var banked = qi.Channels.ToDictionary(c => c.Name, _ => 0.0, StringComparer.Ordinal);
        for (var r = 0; r < 29; r++)
        {
            foreach (var sid in qi.Realms[r].StageIds)
            {
                var stage = qi.Stages.First(x => x.Id == sid);
                foreach (var channel in qi.Channels) banked[channel.Name] += stage.Perfect[channel.Name];
            }
        }
        var lastStage = qi.Stages[^1];
        Assert.True(engine.ImportProfile("late-npc", Profile(StateAt(
            lastStage.Id, 0, 0, banked))).Ok);
        var earlyHit = engine.TransformDelta(new TransformDeltaInput("early", "mortal", 100));
        var lateHit = engine.TransformDelta(new TransformDeltaInput("late-npc", "mortal", 100));
        var lateSelf = engine.TransformDelta(new TransformDeltaInput("late-npc", "late-npc", 100));
        Assert.True(earlyHit > 100 && earlyHit < lateHit, $"early {earlyHit} < late {lateHit}");
        Assert.Equal(1600, lateHit);
        Assert.Equal(100, lateSelf);
    }

    [Fact]
    public void Learn_inscribes_prefix_and_suffix_deterministically_and_affix_lines_multiply_into_equipped_effects()
    {
        CultivationEngine Make()
        {
            var e = Engine(withTechniques: true, withAffixes: true);
            Assert.True(e.ImportProfile("carrier", Profile(StateAt(
                CultivationQiPack.QiTrack().Stages[0].Id, 30, affinities: NeutralAffinities(), element: "earth"))).Ok);
            return e;
        }
        var engine = Make();
        Assert.True(engine.LearnTechnique("carrier", Track, "technique.qi.breathing_flow").Ok);
        var progress = engine.Progress("carrier", Track)!;
        var ids = progress.TechniqueAffixes["technique.qi.breathing_flow"];
        Assert.Equal(2, ids.Count);
        Assert.Equal(new[] { "prefix", "suffix" }, ids.Select(id => engine.Techniques.Affix(id)!.Slot)
            .OrderBy(s => s, StringComparer.Ordinal).ToArray());
        Assert.Contains("affix.stoneguard", ids);
        foreach (var id in ids)
        {
            var def = engine.Techniques.Affix(id)!;
            var tier = CultivationTechniques.AffixTierFor(def, 0)!;
            var rolled = progress.TechniqueAffixRolls["technique.qi.breathing_flow"][id][tier.Effect.Key];
            Assert.InRange(rolled, tier.Effect.Min, tier.Effect.Max);
        }
        var again = Make();
        Assert.True(again.LearnTechnique("carrier", Track, "technique.qi.breathing_flow").Ok);
        Assert.Equal(ids.ToArray(), again.Progress("carrier", Track)!.TechniqueAffixes["technique.qi.breathing_flow"].ToArray());

        Assert.True(engine.EquipTechnique("carrier", Track, "technique.qi.breathing_flow").Ok);
        var fx = engine.EquippedTechniqueEffects("carrier", Track);
        var techDef = engine.Techniques.Get("technique.qi.breathing_flow")!;
        var rolls = engine.Progress("carrier", Track)!.TechniqueRolls["technique.qi.breathing_flow"];
        var resolved = CultivationTechniques.ResolveTechniqueEffects(
            techDef, rolls, "earth", engine.TechniqueAffixesOf("carrier", Track, "technique.qi.breathing_flow"));
        Assert.Equal(resolved.GetValueOrDefault("yield", 1), fx.YieldMultiplier, 9);
        Assert.Equal(resolved.GetValueOrDefault("bank", 1), fx.BankMultiplier, 9);
        Assert.Equal(2, engine.TechniqueAffixesOf("carrier", Track, "technique.qi.breathing_flow").Count);
    }

    [Fact]
    public void Factor_helpers_and_realm_projection()
    {
        var engine = Engine();
        Assert.Equal(1, engine.FactorForPower(0));
        Assert.Null(engine.RealmProjection("a1", Track));
        Assert.True(engine.Adopt("a1", Track).Ok);
        // Fresh adoption is at stage 0 labour 0: segment = grant.min > 0, so power > 0 -> factor > 1.
        // Blueprint defines trackFactor as factorFromPower(trackPower(...)); 1 only for unadopted/mortal.
        Assert.Equal(engine.FactorForPower(CultivationRuler.TrackPower(
            engine.Progress("a1", Track)!, engine.Registry.GetTrack(Track)!, engine.Registry.GetStage(Track, CultivationQiPack.QiTrack().Stages[0].Id)!)),
            engine.TrackFactor("a1", Track), 9);
        Assert.Equal(engine.TrackFactor("a1", Track), engine.CombinedFactor("a1"), 9);
        Assert.Equal(1, engine.CombinedFactor("mortal"));
        var proj = engine.RealmProjection("a1", Track);
        Assert.Equal("cultivation_realm.qi.qi_refining", proj!.Realm.Id);
    }
}
