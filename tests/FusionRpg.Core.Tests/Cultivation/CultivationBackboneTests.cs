using FusionRpg.Core.Cultivation;
using Xunit;

namespace FusionRpg.Core.Tests.Cultivation;

/// <summary>
/// T7.2 parity with blueprint `cultivation-engine/test/{registry,realm-progress,
/// cultivation-progress,seam-tuning}.test.ts` pure backbone behaviours:
/// track validation, realm projection, segment/polish/bank/failure math,
/// power-factor curve and combat seam clamp. Engine-dependent cases live
/// with T7.4.
/// </summary>
public class CultivationBackboneTests
{
    static TrackDef Qi() => CultivationQiPack.QiTrack();

    static TrackDef WithStage(TrackDef def, int index, Func<StageDef, StageDef> change)
    {
        var stages = def.Stages.ToArray();
        stages[index] = change(stages[index]);
        return def with { Stages = stages };
    }

    [Fact]
    public void Qi_slice_track_registers_cleanly()
    {
        var registry = new TrackRegistry();
        var result = registry.Register(Qi());
        Assert.True(result.Ok, result.Refusal?.Message);
        Assert.Equal(10, registry.PriceOf("stat.qi_reservoir"));
        Assert.Equal(5, result.Value!.Channels.Count);
        Assert.Equal(131, result.Value.Stages.Count);
        Assert.Equal(30, result.Value.Realms.Count);
    }

    [Fact]
    public void Perfect_below_grant_max_is_refused_by_name_and_registers_nothing()
    {
        var def = Qi();
        var stage0 = def.Stages[0];
        var perfect = new Dictionary<string, double>(stage0.Perfect) { ["stat.qi_reservoir"] = 59 };
        var bad = WithStage(def, 0, s => s with { Perfect = perfect });
        var registry = new TrackRegistry();
        var result = registry.Register(bad);
        Assert.False(result.Ok);
        Assert.Equal("perfect_below_max", result.Refusal!.Code);
        Assert.Null(registry.GetTrack(def.Id));
    }

    [Fact]
    public void Unpriced_channel_is_refused()
    {
        var def = Qi();
        var channels = def.Channels.ToArray();
        channels[0] = channels[0] with { PowerPoint = 0 };
        var registry = new TrackRegistry();
        var result = registry.Register(def with { Channels = channels });
        Assert.False(result.Ok);
        Assert.Equal("channel_unpriced", result.Refusal!.Code);
    }

    [Fact]
    public void Duplicate_registration_and_price_conflicts_are_refused()
    {
        var registry = new TrackRegistry();
        Assert.True(registry.Register(Qi()).Ok);
        var again = registry.Register(Qi());
        Assert.False(again.Ok);
        Assert.Equal("track_already_registered", again.Refusal!.Code);

        var conflict = Qi();
        var channels = conflict.Channels.ToArray();
        channels[0] = channels[0] with { PowerPoint = 99 };
        var result = registry.Register(conflict with { Id = "cultivation.other", Channels = channels });
        Assert.False(result.Ok);
        Assert.Equal("channel_price_conflict", result.Refusal!.Code);
    }

    [Fact]
    public void Qi_pack_has_131_stages_partitioned_contiguously_into_30_realms()
    {
        var track = Qi();
        Assert.Equal(131, track.Stages.Count);
        Assert.Equal(30, track.Realms.Count);
        var flat = track.Realms.SelectMany(r => r.StageIds).ToArray();
        Assert.Equal(track.Stages.Select(s => s.Id).ToArray(), flat);
        Assert.Equal(9, track.Realms[0].StageIds.Count);
        Assert.Equal("cultivation_realm.qi.qi_refining", track.Realms[0].Id);
        foreach (var stage in track.Stages)
        {
            var realm = track.Realms.FirstOrDefault(r => r.Id == stage.RealmId);
            Assert.NotNull(realm);
            Assert.Contains(stage.Id, realm!.StageIds);
        }
    }

    [Fact]
    public void Registry_refuses_broken_realm_partition_by_name()
    {
        var swapped = Qi();
        var realms = swapped.Realms.ToArray();
        var first = realms[0].StageIds.ToArray();
        var second = realms[1].StageIds.ToArray();
        (first[0], second[0]) = (second[0], first[0]);
        realms[0] = realms[0] with { StageIds = first };
        realms[1] = realms[1] with { StageIds = second };
        var registry = new TrackRegistry();
        var res = registry.Register(swapped with { Realms = realms });
        Assert.False(res.Ok);
        Assert.Equal("realm_partition_mismatch", res.Refusal!.Code);
        Assert.Null(registry.GetTrack(swapped.Id));

        var mismatched = WithStage(Qi(), 0, s => s with { RealmId = "cultivation_realm.qi.foundation" });
        registry = new TrackRegistry();
        res = registry.Register(mismatched);
        Assert.False(res.Ok);
        Assert.Equal("stage_realm_mismatch", res.Refusal!.Code);

        var dupOrderRealms = Qi().Realms.ToArray();
        dupOrderRealms[1] = dupOrderRealms[1] with { Order = 0 };
        registry = new TrackRegistry();
        res = registry.Register(Qi() with { Realms = dupOrderRealms });
        Assert.False(res.Ok);
        Assert.Equal("realm_duplicate_order", res.Refusal!.Code);
    }

    [Fact]
    public void Projection_derives_position_and_realm_crossing_flags_from_stage_id()
    {
        var track = Qi();
        var first = CultivationRealmProgress.ProjectRealm(track, track.Stages[0].Id)!;
        Assert.Equal("cultivation_realm.qi.qi_refining", first.Realm.Id);
        Assert.Equal(0, first.StageIndexInRealm);
        Assert.True(first.IsFirstStageInRealm);
        Assert.False(first.NextIsRealmCrossing);

        var lastOfRealm = CultivationRealmProgress.ProjectRealm(track, track.Stages[8].Id)!;
        Assert.Equal("cultivation_realm.qi.qi_refining", lastOfRealm.Realm.Id);
        Assert.True(lastOfRealm.IsLastStageInRealm);
        Assert.True(lastOfRealm.NextIsRealmCrossing);

        var firstOfNext = CultivationRealmProgress.ProjectRealm(track, track.Stages[9].Id)!;
        Assert.Equal("cultivation_realm.qi.foundation", firstOfNext.Realm.Id);
        Assert.Equal(0, firstOfNext.StageIndexInRealm);

        Assert.Equal("minor", CultivationRealmProgress.CrossingKind(track, track.Stages[0].Id, track.Stages[1].Id));
        Assert.Equal("major", CultivationRealmProgress.CrossingKind(track, track.Stages[8].Id, track.Stages[9].Id));
        Assert.Null(CultivationRealmProgress.ProjectRealm(track, "nope"));
    }

    [Fact]
    public void Segment_interpolates_grant_min_to_max_while_filling_labour()
    {
        var track = Qi();
        var stage0 = track.Stages[0];
        CultivationProgress At(double labour) => new(new CultivationProgressState(
            track.Id, stage0.Id, labour, 0, new Dictionary<string, double>()));
        Assert.Equal(20, At(0).SegmentValue("stat.qi_reservoir", stage0));
        Assert.Equal(40, At(5).SegmentValue("stat.qi_reservoir", stage0));
        Assert.Equal(60, At(10).SegmentValue("stat.qi_reservoir", stage0));
    }

    [Fact]
    public void Polish_pushes_segment_from_max_toward_declared_perfect()
    {
        var track = Qi();
        var stage0 = track.Stages[0];
        var polished = new CultivationProgress(new CultivationProgressState(
            track.Id, stage0.Id, 10, 5, new Dictionary<string, double>()));
        Assert.Equal(120, polished.SegmentValue("stat.qi_reservoir", stage0));
        var perfect = new CultivationProgress(new CultivationProgressState(
            track.Id, stage0.Id, 10, 10, new Dictionary<string, double>()));
        Assert.Equal(180, perfect.SegmentValue("stat.qi_reservoir", stage0));
    }

    [Fact]
    public void Gain_fills_labour_then_polish_then_overflows_without_storing()
    {
        var track = Qi();
        var stage0 = track.Stages[0];
        var start = CultivationProgress.At(stage0.Id, track.Id);
        var gained = start.Gain(25, stage0);
        Assert.Equal(10, gained.AppliedLabour);
        Assert.Equal(10, gained.AppliedPolish);
        Assert.Equal(5, gained.Overflow);
        Assert.Equal(10, gained.Next.Labour);
        Assert.Equal(10, gained.Next.PolishLabour);
    }

    [Fact]
    public void BankAndAdvance_freezes_reached_segment_into_banked_totals()
    {
        var track = Qi();
        var stage0 = track.Stages[0];
        var rushed = new CultivationProgress(new CultivationProgressState(
            track.Id, stage0.Id, 10, 0, new Dictionary<string, double>()));
        Assert.Equal(60, rushed.BankAndAdvance("next", stage0).Banked["stat.qi_reservoir"]);
        var polished = new CultivationProgress(new CultivationProgressState(
            track.Id, stage0.Id, 10, 10, new Dictionary<string, double>()));
        Assert.Equal(180, polished.BankAndAdvance("next", stage0).Banked["stat.qi_reservoir"]);
    }

    [Fact]
    public void LoseOnFailure_scales_labour_and_drops_polish_banked_untouched()
    {
        var track = Qi();
        var stage0 = track.Stages[0];
        var p = new CultivationProgress(new CultivationProgressState(
            track.Id, stage0.Id, 10, 4, new Dictionary<string, double> { ["stat.qi_reservoir"] = 7 }));
        var next = p.LoseOnFailure(0.25);
        Assert.Equal(7.5, next.Labour);
        Assert.Equal(0, next.PolishLabour);
        Assert.Equal(7, next.Banked["stat.qi_reservoir"]);
    }

    [Fact]
    public void Factor_curve_mortal_1_monotonic_across_realms_and_bounded_at_realm_30()
    {
        var track = Qi();
        double CheckpointPower(int realmIndex)
        {
            var banked = track.Channels.ToDictionary(c => c.Name, _ => 0.0);
            for (var r = 0; r < realmIndex; r++)
            {
                foreach (var sid in track.Realms[r].StageIds)
                {
                    var stage = track.Stages.First(x => x.Id == sid);
                    foreach (var channel in track.Channels) banked[channel.Name] += stage.Perfect[channel.Name];
                }
            }
            var target = track.Stages.First(s => s.Id == track.Realms[realmIndex].StageIds[0]);
            var progress = new CultivationProgress(new CultivationProgressState(
                track.Id, target.Id, 0, 0, banked));
            return CultivationRuler.TrackPower(progress, track, target);
        }

        Assert.Equal(1, CultivationRuler.FactorFromPower(0, 5000));
        var prev = 0.0;
        for (var r = 0; r < 30; r++)
        {
            var factor = CultivationRuler.FactorFromPower(CheckpointPower(r), 5000);
            Assert.True(double.IsFinite(factor), $"realm {r} factor finite");
            Assert.True(factor > prev, $"realm {r} factor {factor} > previous {prev}");
            prev = factor;
        }
        Assert.True(prev < 100, $"realm 30 factor bounded, got {prev}");

        Assert.Equal(160, CultivationBridge.ScaleHpDelta(new ScaleHpDeltaInput(10, 100, 1)));
        Assert.Equal(1, CultivationBridge.ScaleHpDelta(new ScaleHpDeltaInput(10, 1, 100)));
    }
}
