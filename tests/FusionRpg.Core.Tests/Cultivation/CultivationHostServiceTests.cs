using FusionRpg.Core.Cultivation;
using Xunit;

namespace FusionRpg.Core.Tests.Cultivation;

/// <summary>
/// T7.5 parity with blueprint `cultivation-engine/test/{host-service,
/// qi-field-host, lifespan, track-view}.test.ts` and the host parts of
/// `{learn-conditions, techniques, technique-affixes}.test.ts`: tile/absorb,
/// zone stock/refill, local time scale, lifespan budget/seclusion,
/// track view ladder/checklist/affix/name cache, site-resolved standing,
/// host persistence and school name cache.
/// </summary>
public class CultivationHostServiceTests
{
    const string Track = "cultivation.qi";

    sealed class FixedDice(double value) : DicePort
    {
        public double Roll01() => value;
    }

    sealed class DictEnvironment(IReadOnlyDictionary<string, double> tags) : EnvironmentPort
    {
        public IReadOnlyDictionary<string, double> Tags(string actorId) => tags;
    }

    sealed class MemoryPersistence : ICultivationProfilePersistence
    {
        readonly Dictionary<string, ProfileState> _store = new(StringComparer.Ordinal);
        public bool Has(string actorId) => _store.ContainsKey(actorId);
        public ProfileState? Load(string actorId) =>
            _store.TryGetValue(actorId, out var saved) ? Clone(saved) : null;
        public void Save(string actorId, ProfileState profile) => _store[actorId] = Clone(profile);

        static ProfileState Clone(ProfileState profile)
        {
            var tracks = new Dictionary<string, CultivationProgressState>(StringComparer.Ordinal);
            foreach (var (trackId, state) in profile.Tracks)
            {
                var banked = new Dictionary<string, double>(state.Banked, StringComparer.Ordinal);
                var affinities = state.Affinities is null
                    ? null
                    : new Dictionary<string, double>(state.Affinities, StringComparer.Ordinal);
                tracks[trackId] = state with { Banked = banked, Affinities = affinities };
            }
            return new ProfileState(profile.Version, tracks);
        }
    }

    static CultivationHostService Host(
        double dice = 0,
        IReadOnlyDictionary<string, double>? envTags = null,
        ResourcePort? resources = null,
        ICultivationProfilePersistence? persistence = null) =>
        new(new CultivationHostOptions(
            Dice: new FixedDice(dice),
            Environment: envTags is null ? null : new DictEnvironment(envTags),
            Resources: resources,
            Persistence: persistence));

    static IReadOnlyDictionary<string, double> NeutralAffinities() =>
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["stat.qi_reservoir"] = 1,
            ["stat.qi_output"] = 1,
            ["stat.qi_refine"] = 1,
            ["stat.qi_flow"] = 1,
            ["stat.qi_renewal"] = 1,
        };

    static CultivationProgressState StateAt(
        string stageId, double labour = 0, double polish = 0,
        IReadOnlyDictionary<string, double>? banked = null,
        IReadOnlyDictionary<string, double>? affinities = null,
        string? element = null)
    {
        var result = banked is null
            ? new Dictionary<string, double>(StringComparer.Ordinal)
            : new Dictionary<string, double>(banked, StringComparer.Ordinal);
        return new CultivationProgressState(Track, stageId, labour, polish, result,
            Affinities: affinities, ElementAffinity: element);
    }

    static ProfileState Profile(CultivationProgressState state) =>
        new(1, new Dictionary<string, CultivationProgressState> { [Track] = state });

    static string YearMinutes(double years) => (years * CultivationLifespan.LifespanYearMinutes).ToString(System.Globalization.CultureInfo.InvariantCulture);

    static double Years(double years) => years * CultivationLifespan.LifespanYearMinutes;

    static void ImportAtRealmBoundary(CultivationHostService host, string actorId)
    {
        var qi = CultivationQiPack.QiTrack();
        var realm0 = qi.Realms.First(r => r.Order == 0);
        var lastStage = qi.Stages.First(s => s.Id == realm0.StageIds[^1]);
        var banked = qi.Channels.ToDictionary(c => c.Name, _ => 100.0, StringComparer.Ordinal);
        var imported = host.Engine.ImportProfile(actorId, Profile(StateAt(
            lastStage.Id, lastStage.Labour, 0, banked, NeutralAffinities(), "earth")));
        Assert.True(imported.Ok, imported.Refusal?.Message);
    }

    // ------------------------------------------------------- host-service

    [Fact]
    public void E2e_prose_preset_absorb_rounds_on_rich_tile_breakthrough_banks_segment()
    {
        var svc = Host();
        Assert.True(svc.Adopt("hero").Ok);

        var tile = svc.TileInfo(new TileInput(ZoneId: "grove", Description: "mảnh đất trù phú, linh khí dồi dào"));
        Assert.True(tile.Ok, tile.RefusalCode);
        Assert.Equal("rich", tile.Value!.PresetId);
        Assert.Equal(1.8, tile.Value.YieldMultiplier);
        Assert.Equal(240, tile.Value.Stock);

        var absorbed = svc.Absorb("hero", 4, new TileInput(ZoneId: "grove", Description: "mảnh đất trù phú, linh khí dồi dào"));
        Assert.True(absorbed.Ok, absorbed.RefusalCode);
        Assert.Equal(7.2, absorbed.Value!.Progress.Labour, 9);
        Assert.InRange(absorbed.Value.StockAfter, 240 - 7.2 - 1e-9, 240 - 7.2 + 1e-9);
        Assert.InRange(absorbed.Value.Tile.Stock, absorbed.Value.StockAfter - 1e-9, absorbed.Value.StockAfter + 1e-9);
        Assert.Equal((long)Math.Floor(absorbed.Value.StockAfter / 1.8), absorbed.Value.Tile.RoundsAvailable);

        var more = svc.Absorb("hero", 3, new TileInput(ZoneId: "grove", PresetId: "rich"));
        Assert.True(more.Ok, more.RefusalCode);
        var bt = svc.Breakthrough("hero");
        Assert.True(bt.Ok, bt.Refusal?.Message);
        Assert.True(bt.Value!.Success);
        Assert.True(bt.Value.Progress.Banked["stat.qi_reservoir"] >= 60);
    }

    [Fact]
    public void Absorb_beyond_zone_stock_refuses_with_available_rounds_and_changes_nothing()
    {
        var svc = Host();
        svc.Adopt("hero");
        var res = svc.Absorb("hero", 999, new TileInput(ZoneId: "poor", PresetId: "barren"));
        Assert.False(res.Ok);
        Assert.Equal("qi_insufficient", res.RefusalCode);
        Assert.Equal(100, res.AvailableRounds);
        Assert.Equal(20, svc.ZoneStock("poor"));
        Assert.Equal(0, svc.Profile("hero").Tracks[Track].Labour);
    }

    [Fact]
    public void AdvanceClock_refills_zone_stock_on_week_boundary_only()
    {
        var svc = Host();
        svc.Adopt("hero");
        var absorbed = svc.Absorb("hero", 10, new TileInput(ZoneId: "grove", PresetId: "ordinary"));
        Assert.True(absorbed.Ok, absorbed.RefusalCode);
        Assert.Equal(110, svc.ZoneStock("grove"));

        var withinWeek = svc.AdvanceClock(60 * 24 * 3);
        Assert.True(withinWeek.Ok, withinWeek.RefusalCode);
        Assert.Equal(110, svc.ZoneStock("grove"));

        var nextWeek = svc.AdvanceClock(7 * 24 * 60 + 60);
        Assert.True(nextWeek.Ok, nextWeek.RefusalCode);
        Assert.Equal(new[] { "grove" }, nextWeek.Value!.RefilledZones.ToArray());
        Assert.Equal(120, svc.ZoneStock("grove"));
    }

    [Fact]
    public void Map_time_scale_round_costs_one_hour_of_local_day_and_swift_map_refills_at_local_week()
    {
        var svc = Host();
        svc.Adopt("hero");
        var res = svc.Absorb("hero", 2, new TileInput(ZoneId: "swift-grove", PresetId: "ordinary", MinutesPerDay: 720));
        Assert.True(res.Ok, res.RefusalCode);
        Assert.Equal(720, res.Value!.Tile.MinutesPerDay);
        Assert.Equal(30, res.Value.Tile.MinutesPerRound);
        Assert.Equal(60, res.Value.TimeCostMinutes);
        Assert.Equal(118, svc.ZoneStock("swift-grove"));

        var bad = svc.Absorb("hero", 1, new TileInput(ZoneId: "swift-grove", MinutesPerDay: 1000));
        Assert.False(bad.Ok);

        var refilled = svc.AdvanceClock(7 * 720 + 60);
        Assert.True(refilled.Ok, refilled.RefusalCode);
        Assert.Equal(120, svc.ZoneStock("swift-grove"));
    }

    [Fact]
    public void Absorb_without_adoption_is_refused_and_profile_snapshot_round_trips()
    {
        var svc = Host();
        var res = svc.Absorb("ghost", 1);
        Assert.False(res.Ok);
        Assert.Equal("track_not_adopted", res.RefusalCode);

        svc.Adopt("hero");
        svc.Absorb("hero", 2, new TileInput(PresetId: "ordinary"));
        var snap = svc.Profile("hero");
        Assert.Equal(2, snap.Tracks[Track].Labour);
        Assert.True(svc.Engine.ImportProfile("hero2", snap).Ok);
        Assert.Equal(2, svc.Engine.Progress("hero2", Track)!.Labour);
    }

    // -------------------------------------------------------- qi-field host

    [Fact]
    public void Effective_band_is_field_band_tempered_by_stock_fraction()
    {
        Assert.Equal("blessed", QiAvailability.EffectiveQiBand("blessed", 120, 120));
        Assert.Equal("blessed", QiAvailability.EffectiveQiBand("blessed", 80, 120));
        Assert.Equal("rich", QiAvailability.EffectiveQiBand("blessed", 79, 120));
        Assert.Equal("rich", QiAvailability.EffectiveQiBand("blessed", 40, 120));
        Assert.Equal("ordinary", QiAvailability.EffectiveQiBand("blessed", 39, 120));
        Assert.Equal("absent", QiAvailability.EffectiveQiBand("rich", 0, 120));
        Assert.Equal("absent", QiAvailability.EffectiveQiBand("absent", 120, 120));
        Assert.Equal("absent", QiAvailability.EffectiveQiBand("barren", 10, 120));
    }

    [Fact]
    public void Host_tile_info_composes_field_band_with_zone_stock()
    {
        var host = Host();
        var rich = host.TileInfo(new TileInput(PresetId: "ordinary", FieldBand: "rich"));
        Assert.True(rich.Ok, rich.RefusalCode);
        Assert.Equal("rich", rich.Value!.Level);
        Assert.Equal(1.8, rich.Value.YieldMultiplier);
        Assert.Equal((long)Math.Floor(120 / 1.8), rich.Value.RoundsAvailable);

        var absent = host.TileInfo(new TileInput(PresetId: "ordinary", FieldBand: "absent"));
        Assert.True(absent.Ok, absent.RefusalCode);
        Assert.Equal("absent", absent.Value!.Level);
        Assert.Equal(0, absent.Value.YieldMultiplier);
        Assert.Equal(0, absent.Value.RoundsAvailable);
    }

    [Fact]
    public void Absorb_on_absent_field_tile_refuses_with_zero_available_rounds_and_changes_nothing()
    {
        var host = Host();
        Assert.True(host.Adopt("a1").Ok);
        var res = host.Absorb("a1", 1, new TileInput(PresetId: "ordinary", FieldBand: "absent"));
        Assert.False(res.Ok);
        Assert.Equal("qi_insufficient", res.RefusalCode);
        Assert.Equal(0, res.AvailableRounds);
        Assert.Equal(0, host.Engine.Progress("a1", Track)!.Labour);
    }

    [Fact]
    public void Absorb_spends_time_host_clock_advances_and_depleted_zones_refill_on_week_boundaries()
    {
        var host = Host();
        host.Adopt("timer");
        var drained = host.Absorb("timer", 100, new TileInput(ZoneId: "barren-zone", PresetId: "barren"));
        Assert.True(drained.Ok, drained.RefusalCode);
        var empty = host.TileInfo(new TileInput(ZoneId: "barren-zone", PresetId: "barren"));
        Assert.True(empty.Ok, empty.RefusalCode);
        Assert.Equal(0, empty.Value!.Stock);
        for (var i = 0; i < 3; i++)
        {
            var spent = host.Absorb("timer", 60, new TileInput(ZoneId: "ordinary-zone", PresetId: "ordinary"));
            Assert.True(spent.Ok, $"ordinary absorb chunk {i}: {spent.RefusalCode}");
        }
        var refilled = host.TileInfo(new TileInput(ZoneId: "barren-zone", PresetId: "barren"));
        Assert.True(refilled.Ok, refilled.RefusalCode);
        Assert.True(refilled.Value!.Stock > 0, $"barren zone refilled to {refilled.Value.Stock}");
    }

    [Fact]
    public void Depletion_lowers_effective_band_and_weekly_refill_restores_it()
    {
        var host = Host();
        host.Adopt("a1");
        var drained = host.Absorb("a1", 60, new TileInput(PresetId: "ordinary", FieldBand: "rich"));
        Assert.True(drained.Ok, drained.RefusalCode);
        var after = host.TileInfo(new TileInput(PresetId: "ordinary", FieldBand: "rich"));
        Assert.True(after.Ok, after.RefusalCode);
        Assert.True(after.Value!.Stock < 120.0 / 3.0, $"stock drained low, got {after.Value.Stock}");
        Assert.Equal("thin", after.Value.Level);

        var refill = host.AdvanceClock(8 * 1440);
        Assert.True(refill.Ok, refill.RefusalCode);
        var restored = host.TileInfo(new TileInput(PresetId: "ordinary", FieldBand: "rich"));
        Assert.True(restored.Ok, restored.RefusalCode);
        Assert.True(restored.Value!.Level is "rich" or "ordinary", $"restored band {restored.Value.Level}");
    }

    // ------------------------------------------------------------ lifespan

    [Fact]
    public void Lifespan_budget_specialist_seclusion_always_fits_dabbling_across_two_systems_runs_out()
    {
        Assert.Equal(Years(60), CultivationLifespan.LifespanBudgetMinutes(0));
        Assert.Equal(Years(1), CultivationLifespan.SeclusionMinutes(1));
        Assert.Equal(Years(30), CultivationLifespan.SeclusionMinutes(30));
        for (var n = 1; n <= 30; n++)
        {
            var spent = 0.0;
            for (var k = 1; k <= n; k++) spent += CultivationLifespan.SeclusionMinutes(k);
            Assert.True(spent <= CultivationLifespan.LifespanBudgetMinutes(n), $"specialist N={n}");
            Assert.True(2 * spent > CultivationLifespan.LifespanBudgetMinutes(20) || n < 20, $"dabbler check N={n}");
        }
        var spentTo20 = 0.0;
        for (var k = 1; k <= 20; k++) spentTo20 += CultivationLifespan.SeclusionMinutes(k);
        Assert.True(2 * spentTo20 > CultivationLifespan.LifespanBudgetMinutes(20));
    }

    [Fact]
    public void Major_breakthrough_success_charges_seclusion_and_extends_budget_by_entered_realm()
    {
        var host = Host(dice: 0);
        ImportAtRealmBoundary(host, "secluder");
        var before = host.TrackView("secluder");
        Assert.NotNull(before);
        Assert.Equal("major", before!.NextStage!.Crossing);
        Assert.Equal(1, before.NextStage.SeclusionYears);
        Assert.Equal(60, before.Lifespan!.BudgetYears);
        Assert.Equal(0, before.Lifespan.AgeYears);

        var attempted = host.Breakthrough("secluder");
        Assert.True(attempted.Ok, attempted.Refusal?.Message);
        Assert.True(attempted.Value!.Success);
        Assert.Equal("major", attempted.Value.Crossing);

        var after = host.TrackView("secluder");
        Assert.NotNull(after);
        Assert.Equal(1, after!.RealmOrder);
        Assert.Equal(1, after.Lifespan!.AgeYears);
        Assert.Equal(65, after.Lifespan.BudgetYears);
        Assert.Equal(64, after.Lifespan.RemainingYears);
        Assert.Equal(1, after.Lifespan.HighestRealmOrder);
        Assert.Equal(0, after.NextStage!.SeclusionYears);
    }

    [Fact]
    public void Failed_major_breakthrough_roll_still_spends_seclusion_years()
    {
        var host = Host(dice: 1);
        ImportAtRealmBoundary(host, "wastrel");
        var attempted = host.Breakthrough("wastrel");
        Assert.True(attempted.Ok, attempted.Refusal?.Message);
        Assert.False(attempted.Value!.Success);
        var view = host.LifespanView("wastrel");
        Assert.NotNull(view);
        Assert.Equal(1, view!.AgeYears);
        Assert.Equal(0, view.HighestRealmOrder);
    }

    [Fact]
    public void Seclusion_that_does_not_fit_current_lifespan_refuses_as_lifespan_insufficient()
    {
        var host = Host(dice: 0);
        ImportAtRealmBoundary(host, "old");
        Assert.Equal(0, host.LifespanView("old")!.AgeYears);
        Assert.True(host.AdvanceClock(Math.Floor(Years(59.5))).Ok);
        var attempted = host.Breakthrough("old");
        Assert.False(attempted.Ok);
        Assert.Equal("lifespan_insufficient", attempted.Refusal!.Code);
        Assert.Equal(59.5, host.LifespanView("old")!.AgeYears, 9);
        Assert.Equal(0, host.TrackView("old")!.RealmOrder);
    }

    [Fact]
    public void Exhausting_lifespan_budget_gates_every_cultivation_action_as_actor_deceased()
    {
        var host = Host();
        Assert.True(host.Adopt("mortal").Ok);
        Assert.True(host.AdvanceClock(Years(60)).Ok);
        var view = host.LifespanView("mortal");
        Assert.NotNull(view);
        Assert.True(view!.Deceased);
        Assert.Equal(0, view.RemainingYears);
        Assert.True(host.TrackView("mortal")!.Lifespan!.Deceased);

        var absorb = host.Absorb("mortal", 1, new TileInput(PresetId: "ordinary"));
        Assert.False(absorb.Ok);
        Assert.Equal("actor_deceased", absorb.RefusalCode);
        Assert.Equal("actor_deceased", host.Breakthrough("mortal").Refusal!.Code);
        Assert.Equal("actor_deceased", host.LearnTechnique("mortal", "technique.qi.breathing_flow").Refusal!.Code);
        Assert.Equal("actor_deceased", host.EquipTechnique("mortal", "technique.qi.breathing_flow").Refusal!.Code);
        Assert.Equal("actor_deceased", host.UnequipTechnique("mortal", "technique.qi.breathing_flow").Refusal!.Code);
        Assert.Equal("actor_deceased", host.ClaimTechniqueDrop("mortal", "seed").Refusal!.Code);
    }

    [Fact]
    public void Control_living_actor_is_not_gated_and_absorb_ages_them_on_host_clock()
    {
        var host = Host();
        Assert.True(host.Adopt("young").Ok);
        var view = host.LifespanView("young");
        Assert.NotNull(view);
        Assert.False(view!.Deceased);
        Assert.Equal(0, view.AgeYears);
        var trained = host.Absorb("young", 1, new TileInput(PresetId: "ordinary"));
        Assert.True(trained.Ok, trained.RefusalCode);
        var after = host.LifespanView("young");
        Assert.True(after!.AgeYears > 0);
    }

    // ---------------------------------------------------------- track view

    [Fact]
    public void Track_view_ladder_is_30_realms_131_stages_with_derived_states()
    {
        var host = Host();
        Assert.Null(host.TrackView("ghost"));
        host.Adopt("a1");
        var view = host.TrackView("a1")!;
        Assert.Equal(30, view.Ladder.Count);
        Assert.Equal(131, view.Ladder.Sum(r => r.Stages.Count));
        Assert.Equal("current", view.Ladder[0].State);
        Assert.Equal("current", view.Ladder[0].Stages[0].State);
        Assert.Equal("future", view.Ladder[0].Stages[1].State);
        Assert.Equal("future", view.Ladder[1].State);
        Assert.True(view.Factor >= 1);
        var r0 = view.Ladder[0];
        Assert.InRange(r0.LabourTotal, 90, 110);
        Assert.Equal(9, r0.GatesSequence.Count);
        Assert.Null(r0.GatesSequence[0]);
        Assert.Equal("stat.qi_reservoir", r0.GatesSequence[1]);
        Assert.Equal(5, r0.PerfectTotals.Count);
        Assert.All(r0.PerfectTotals, t => Assert.True(t.Value > 0));
        var prev = 0.0;
        foreach (var realm in view.Ladder)
        {
            Assert.True(realm.EntryFactor > prev, $"entryFactor monotonic at {realm.LabelKey}");
            prev = realm.EntryFactor;
        }
    }

    [Fact]
    public void Track_view_next_stage_is_minor_at_stage_0_and_gates_evaluated_live()
    {
        var host = Host();
        host.Adopt("a1");
        var before = host.TrackView("a1")!;
        var qi = CultivationQiPack.QiTrack();
        Assert.Equal("minor", before.NextStage!.Crossing);
        Assert.Equal(qi.Stages[1].Id, before.NextStage.StageId);
        Assert.Single(before.NextStage.Gates);

        var s8 = qi.Stages[8];
        var banked = qi.Channels.ToDictionary(c => c.Name, _ => 1e30, StringComparer.Ordinal);
        Assert.True(host.Engine.ImportProfile("a2", Profile(StateAt(
            s8.Id, s8.Labour, 0, banked, NeutralAffinities(), "earth"))).Ok);
        var late = host.TrackView("a2")!;
        Assert.Equal("major", late.NextStage!.Crossing);
        Assert.Equal("current", late.Ladder[0].State);
        Assert.Equal("current", late.Ladder[0].Stages[8].State);
        Assert.Equal("done", late.Ladder[0].Stages[0].State);
        Assert.True(late.Factor > before.Factor);
    }

    // -------------------------------------------------- learn conditions (host)

    [Fact]
    public void Host_persistence_new_instance_restores_saved_profile()
    {
        var persistence = new MemoryPersistence();
        var first = Host(persistence: persistence);
        Assert.True(first.Adopt("keeper").Ok);
        Assert.True(first.Absorb("keeper", 4, new TileInput(PresetId: "ordinary")).Ok);
        Assert.True(first.LearnTechnique("keeper", "technique.qi.breathing_flow").Ok);
        Assert.True(persistence.Has("keeper"));

        var second = Host(persistence: persistence);
        var view = second.TrackView("keeper");
        Assert.NotNull(view);
        Assert.True(view!.Techniques.First(t => t.Id == "technique.qi.breathing_flow").Learned);
        Assert.True(view.Labour > 0);
        Assert.False(second.LifespanView("keeper")!.Deceased);
    }

    static ProfileState RealmEntryProfile(string actorId, int realmOrder, double labour, IReadOnlyDictionary<string, double> affinities)
    {
        var qi = CultivationQiPack.QiTrack();
        var realm = qi.Realms.First(r => r.Order == realmOrder);
        return Profile(StateAt(realm.StageIds[0], labour, 0, affinities: affinities, element: "earth"));
    }

    [Fact]
    public void Registered_site_resolves_standing_environment_for_learn()
    {
        var host = Host();
        var badKind = host.RegisterQiSite(new CultivationQiSite("x1", "made_up_place"));
        Assert.False(badKind.Ok);
        Assert.Equal("unknown_site_kind", badKind.Refusal!.Code);
        Assert.True(host.RegisterQiSite(new CultivationQiSite("yin-1", "extremeyin_hollow", X: 5, Y: 5, Z: 1)).Ok);

        Assert.True(host.Engine.ImportProfile("hermit", RealmEntryProfile("hermit", 6, 30, NeutralAffinities())).Ok);
        var offSite = host.LearnTechnique("hermit", "technique.qi.chaos_cycle_flow",
            new StandingContext(HeroTile: new CultivationStandingHeroTile(X: 9, Y: 9, Z: 1)));
        Assert.False(offSite.Ok);
        Assert.Equal("technique_environment_unmet", offSite.Refusal!.Code);
        var onSite = host.LearnTechnique("hermit", "technique.qi.chaos_cycle_flow",
            new StandingContext(HeroTile: new CultivationStandingHeroTile(X: 5, Y: 5, Z: 1)));
        Assert.True(onSite.Ok, onSite.Refusal?.Message);
        var view = host.TrackView("hermit", new StandingContext(HeroTile: new CultivationStandingHeroTile(X: 5, Y: 5, Z: 1)));
        var tech = view!.Techniques.First(t => t.Id == "technique.qi.chaos_cycle_flow");
        Assert.True(tech.Requirements.First(r => r.Kind == "environment").Met);
    }

    sealed class RecordingResources : ResourcePort
    {
        public List<IReadOnlyList<string>> Spent { get; } = new();
        public bool CanAfford(string actorId, IReadOnlyList<string> itemIds) => true;
        public void Spend(string actorId, IReadOnlyList<string> itemIds) => Spent.Add(itemIds.ToArray());
    }

    [Fact]
    public void Host_learn_honors_standing_context_and_item_tags_end_to_end()
    {
        var resources = new RecordingResources();
        var tags = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["item:healing-potion-minor"] = 1,
            ["comprehension"] = 1,
        };
        var host = Host(envTags: tags, resources: resources);
        var outputDominant = new Dictionary<string, double>(NeutralAffinities(), StringComparer.Ordinal)
        {
            ["stat.qi_output"] = 1.25,
        };
        Assert.True(host.Engine.ImportProfile("adept", RealmEntryProfile("adept", 9, 30, outputDominant)).Ok);
        var refused = host.LearnTechnique("adept", "technique.qi.ascension_output");
        Assert.False(refused.Ok);
        Assert.Equal("technique_environment_unmet", refused.Refusal!.Code);
        Assert.True(host.LearnTechnique("adept", "technique.qi.ascension_output",
            new StandingContext(TerrainTags: new[] { "volcanic" })).Ok);
        Assert.Empty(resources.Spent);
        var view = host.TrackView("adept", new StandingContext(TerrainTags: new[] { "volcanic" }));
        var ascension = view!.Techniques.First(t => t.Id == "technique.qi.ascension_output");
        Assert.True(ascension.Requirements.First(r => r.Kind == "environment").Met);
        Assert.Equal("realm", ascension.Requirements[0].Kind);
    }

    // ------------------------------------------------- techniques host parts

    [Fact]
    public void Stock_efficiency_equipped_stock_technique_debits_less_zone_stock_per_absorb()
    {
        var host = Host();
        host.Adopt("hero-s");
        var view = host.TrackView("hero-s")!;
        var pick = view.Techniques.First(
            t => t.MinRealmOrder == 0 && t.RequirementsMet && !t.Learned
                && t.Effects.Any(e => e.Key == "stock" && !e.Drawback));
        Assert.True(host.LearnTechnique("hero-s", pick.Id).Ok);
        Assert.True(host.EquipTechnique("hero-s", pick.Id).Ok);
        var rolledStock = host.Engine.Progress("hero-s", Track)!.TechniqueRolls[pick.Id]["stock"];
        Assert.True(rolledStock < 1);
        var fx = host.Engine.EquippedTechniqueEffects("hero-s", Track);
        Assert.True(fx.StockMultiplier < 1);
        var absorbed = host.Absorb("hero-s", 4, new TileInput(PresetId: "ordinary"));
        Assert.True(absorbed.Ok, absorbed.RefusalCode);
        Assert.InRange(absorbed.Value!.StockAfter, 120 - 4 * fx.StockMultiplier - 1e-9, 120 - 4 * fx.StockMultiplier + 1e-9);
    }

    [Fact]
    public void Host_absorb_yield_composes_equipped_technique_roll_and_track_view_exposes_catalog()
    {
        var host = Host();
        host.Adopt("hero-x");
        var view0 = host.TrackView("hero-x")!;
        Assert.Equal(220, view0.Techniques.Count);
        Assert.Equal(5, view0.Affinities.Count);
        Assert.Contains(view0.Affinities, a => a.Multiplier == 1.25);

        var pick = view0.Techniques.First(
            t => t.MinRealmOrder == 0 && t.RequirementsMet && !t.Learned
                && t.Effects.Any(e => e.Key == "yield"));
        Assert.True(host.LearnTechnique("hero-x", pick.Id).Ok);
        Assert.True(host.EquipTechnique("hero-x", pick.Id).Ok);
        var progress = host.Engine.Progress("hero-x", Track)!;
        var rolledYield = progress.TechniqueRolls[pick.Id]["yield"];
        var range = pick.Effects.First(e => e.Key == "yield");
        Assert.InRange(rolledYield, range.Min, range.Max);
        var fx = host.Engine.EquippedTechniqueEffects("hero-x", Track);
        var absorbed = host.Absorb("hero-x", 10, new TileInput(PresetId: "ordinary"));
        Assert.True(absorbed.Ok, absorbed.RefusalCode);
        progress = host.Engine.Progress("hero-x", Track)!;
        Assert.Equal(10, progress.Labour, 9);
        var expectedPolish = Math.Min(10, Math.Max(0, fx.YieldMultiplier * 10 - 10) * fx.PolishMultiplier);
        Assert.InRange(progress.PolishLabour, expectedPolish - 1e-9, expectedPolish + 1e-9);

        var view1 = host.TrackView("hero-x")!;
        var tech = view1.Techniques.First(t => t.Id == pick.Id);
        Assert.True(!string.IsNullOrEmpty(tech.CachedNameVi), "LLM name cache covers the catalog");
        Assert.True(tech.Learned);
        Assert.True(tech.Equipped);
        Assert.Equal(rolledYield, tech.Effects.First(e => e.Key == "yield").Rolled!.Value);
        Assert.NotNull(tech.Rarity);
        Assert.Equal(pick.Id, view1.EquippedTechniqueId);
    }

    [Fact]
    public void School_axis_actor_school_surfaces_llm_cached_proper_name()
    {
        var host = Host(envTags: new Dictionary<string, double>(StringComparer.Ordinal) { ["school:righteous"] = 1 });
        host.Adopt("wanderer");
        var school = host.TrackView("wanderer")!.ActorSchool;
        Assert.NotNull(school);
        Assert.Equal("righteous", school!.Id);
        Assert.True(!string.IsNullOrEmpty(school.NameVi), "cached proper school name present");
    }

    // -------------------------------------------------- affix host parts

    [Fact]
    public void Host_track_view_exposes_inscribed_affixes_with_rolled_values()
    {
        var host = Host();
        Assert.True(host.Adopt("viewer").Ok);
        Assert.True(host.LearnTechnique("viewer", "technique.qi.breathing_flow").Ok);
        var view = host.TrackView("viewer")!;
        var tech = view.Techniques.First(t => t.Id == "technique.qi.breathing_flow");
        Assert.Equal(2, tech.Affixes.Count);
        foreach (var affix in tech.Affixes)
            Assert.NotNull(affix.Effects[0].Rolled);
        var locked = view.Techniques.First(t => t.Id == "technique.qi.output_flow");
        Assert.Empty(locked.Affixes);
    }

    [Fact]
    public void Affixes_survive_snapshot_import()
    {
        var host = Host();
        Assert.True(host.Adopt("keeper").Ok);
        Assert.True(host.LearnTechnique("keeper", "technique.qi.breathing_flow").Ok);
        Assert.True(host.EquipTechnique("keeper", "technique.qi.breathing_flow").Ok);
        var snapshot = host.Engine.Snapshot("keeper");
        var restored = new CultivationEngine(new CultivationEngineOptions(Dice: new FixedDice(0)));
        Assert.True(restored.RegisterTrack(CultivationQiPack.QiTrack()).Ok);
        Assert.True(restored.RegisterTechniques(CultivationTechniquePack.Techniques()).Ok);
        Assert.True(restored.RegisterTechniqueAffixes(CultivationTechniquePack.Affixes()).Ok);
        Assert.True(restored.ImportProfile("keeper", snapshot).Ok);
        var original = host.Engine.Progress("keeper", Track)!;
        var after = restored.Progress("keeper", Track)!;
        Assert.Equal(original.TechniqueAffixes.Keys.OrderBy(k => k), after.TechniqueAffixes.Keys.OrderBy(k => k));
        Assert.Equal(
            original.TechniqueAffixes["technique.qi.breathing_flow"].ToArray(),
            after.TechniqueAffixes["technique.qi.breathing_flow"].ToArray());
        Assert.Equal(
            host.Engine.EquippedTechniqueEffects("keeper", Track).YieldMultiplier,
            restored.EquippedTechniqueEffects("keeper", Track).YieldMultiplier, 9);
    }

    [Fact]
    public void Advance_clock_refuses_infinity_nan_and_negative_rewind()
    {
        var host = Host();
        host.Adopt("hero");
        foreach (var bad in new[] { double.PositiveInfinity, double.NaN, -1.0 })
        {
            var res = host.AdvanceClock(bad);
            Assert.False(res.Ok, $"toMinute {bad} must refuse");
            Assert.Equal("clock_rewind", res.RefusalCode);
        }
        // Control: a finite forward advance still succeeds and the clock was not corrupted.
        var ok = host.AdvanceClock(60);
        Assert.True(ok.Ok, ok.RefusalCode);
    }

    [Fact]
    public void Track_view_unmet_kind_names_realm_tag_and_item_blockers()
    {
        var host = Host();
        host.Adopt("probe");
        var view = host.TrackView("probe")!;
        var human = view.Techniques.First(t => t.Id == "technique.qi.human_heritage_flow");
        Assert.False(human.RequirementsMet);
        Assert.Equal("tag", human.UnmetKind);
        Assert.Equal("ancestry:human", human.UnmetTag);
        var reservoir = view.Techniques.First(t => t.Id == "technique.qi.reservoir_flow");
        Assert.Equal("item", reservoir.UnmetKind);
        Assert.Equal("healing-potion-minor", reservoir.UnmetItemId);
        var locked = view.Techniques.First(t => t.Id == "technique.qi.output_flow");
        Assert.Equal("realm", locked.UnmetKind);
    }

    [Fact]
    public void Technique_info_reads_catalog_and_name_cache()
    {
        var host = Host();
        var info = host.TechniqueInfo("technique.qi.breathing_flow");
        Assert.NotNull(info);
        Assert.Equal("technique.qi.breathing_flow", info!.Id);
        Assert.True(!string.IsNullOrEmpty(info.NameVi));
        Assert.True(!string.IsNullOrEmpty(info.NameEn));
        Assert.Null(host.TechniqueInfo("technique.qi.missing"));
    }
}
