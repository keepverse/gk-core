using FusionRpg.Contracts;

namespace FusionRpg.Core.Cultivation;

/// <summary>
/// Track registry (blueprint `registry.ts`): the one door data enters through.
/// Validates a whole track definition before registering anything (a refused
/// track leaves the registry untouched) and owns the shared channel price
/// vocabulary. Adding a cultivation system is registering data here.
/// </summary>
public sealed class TrackRegistry
{
    readonly Dictionary<string, TrackDef> _tracks = new(StringComparer.Ordinal);
    readonly Dictionary<string, double> _prices = new(StringComparer.Ordinal);

    public ReadResult<TrackDef> Register(TrackDef def)
    {
        if (string.IsNullOrEmpty(def.Id)) return CultivationResults.Refuse<TrackDef>("track_unnamed");
        if (_tracks.ContainsKey(def.Id)) return CultivationResults.Refuse<TrackDef>("track_already_registered", def.Id);
        if (def.Channels.Count == 0) return CultivationResults.Refuse<TrackDef>("track_no_channels", def.Id);

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var channel in def.Channels)
        {
            if (string.IsNullOrEmpty(channel.Name)) return CultivationResults.Refuse<TrackDef>("channel_unnamed", def.Id);
            if (!names.Add(channel.Name)) return CultivationResults.Refuse<TrackDef>("channel_duplicate", channel.Name);
            if (!(channel.PowerPoint > 0)) return CultivationResults.Refuse<TrackDef>("channel_unpriced", channel.Name);
            var magnitude = def.Magnitudes.GetValueOrDefault(channel.Name);
            if (!(magnitude > 0)) return CultivationResults.Refuse<TrackDef>("magnitude_missing", channel.Name);
            if (_prices.TryGetValue(channel.Name, out var existing) && existing != channel.PowerPoint)
                return CultivationResults.Refuse<TrackDef>("channel_price_conflict", channel.Name);
        }
        if (def.Stages.Count == 0) return CultivationResults.Refuse<TrackDef>("track_no_stages", def.Id);

        var stageIds = new HashSet<string>(StringComparer.Ordinal);
        var prevTo = double.NegativeInfinity;
        foreach (var stage in def.Stages)
        {
            var bad = CheckStage(def, stage, names, prevTo);
            if (bad is not null) return bad;
            if (!stageIds.Add(stage.Id)) return CultivationResults.Refuse<TrackDef>("stage_duplicate", stage.Id);
            prevTo = stage.ToStep;
        }

        var badRealm = CheckRealms(def);
        if (badRealm is not null) return badRealm;

        var activityIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var activity in def.Activities)
        {
            if (!activityIds.Add(activity.Id)) return CultivationResults.Refuse<TrackDef>("activity_duplicate", activity.Id);
            if (activity.TrackId != def.Id) return CultivationResults.Refuse<TrackDef>("activity_track_mismatch", activity.Id);
            if (!(activity.YieldLabour > 0)) return CultivationResults.Refuse<TrackDef>("activity_bad_yield", activity.Id);
            if (!(activity.TimeCost >= 0)) return CultivationResults.Refuse<TrackDef>("activity_bad_time_cost", activity.Id);
            foreach (var gate in activity.Requires)
            {
                var bad = CheckGate(def, gate, names);
                if (bad is not null) return bad;
            }
        }

        foreach (var channel in def.Channels) _prices[channel.Name] = channel.PowerPoint;
        _tracks[def.Id] = def;
        return CultivationResults.Ok(def);
    }

    public TrackDef? GetTrack(string trackId) => _tracks.GetValueOrDefault(trackId);

    public StageDef? GetStage(string trackId, string stageId) =>
        _tracks.TryGetValue(trackId, out var def) ? def.Stages.FirstOrDefault(s => s.Id == stageId) : null;

    public RealmDef? GetRealm(string trackId, string realmId) =>
        _tracks.TryGetValue(trackId, out var def) ? def.Realms.FirstOrDefault(r => r.Id == realmId) : null;

    public RealmDef? RealmOfStage(string trackId, string stageId)
    {
        var stage = GetStage(trackId, stageId);
        return stage is null ? null : GetRealm(trackId, stage.RealmId);
    }

    static ReadResult<TrackDef>? CheckRealms(TrackDef def)
    {
        if (def.Realms is null || def.Realms.Count == 0)
            return CultivationResults.Refuse<TrackDef>("track_no_realms", def.Id);
        var realmIds = new HashSet<string>(StringComparer.Ordinal);
        var orders = new HashSet<int>();
        foreach (var realm in def.Realms)
        {
            if (string.IsNullOrEmpty(realm.Id)) return CultivationResults.Refuse<TrackDef>("realm_unnamed", def.Id);
            if (!realmIds.Add(realm.Id)) return CultivationResults.Refuse<TrackDef>("realm_duplicate", realm.Id);
            if (realm.Order < 0) return CultivationResults.Refuse<TrackDef>("realm_bad_order", realm.Id);
            if (!orders.Add(realm.Order)) return CultivationResults.Refuse<TrackDef>("realm_duplicate_order", realm.Id);
            if (realm.StageIds is null || realm.StageIds.Count == 0)
                return CultivationResults.Refuse<TrackDef>("realm_empty", realm.Id);
        }
        for (var i = 0; i < def.Realms.Count; i++)
        {
            if (!orders.Contains(i)) return CultivationResults.Refuse<TrackDef>("realm_order_gap", $"{def.Id}:{i}");
        }
        var ordered = def.Realms.OrderBy(r => r.Order).ToArray();
        var realmOf = new Dictionary<string, string>(StringComparer.Ordinal);
        var cursor = 0;
        foreach (var realm in ordered)
        {
            foreach (var stageId in realm.StageIds)
            {
                var stage = cursor < def.Stages.Count ? def.Stages[cursor] : null;
                if (stage is null || stage.Id != stageId)
                    return CultivationResults.Refuse<TrackDef>("realm_partition_mismatch", realm.Id);
                realmOf[stageId] = realm.Id;
                cursor++;
            }
        }
        if (cursor != def.Stages.Count) return CultivationResults.Refuse<TrackDef>("realm_partition_mismatch", def.Id);
        foreach (var stage in def.Stages)
        {
            if (!realmOf.TryGetValue(stage.Id, out var owner) || stage.RealmId != owner)
                return CultivationResults.Refuse<TrackDef>("stage_realm_mismatch", stage.Id);
        }
        return null;
    }

    ReadResult<TrackDef>? CheckStage(
        TrackDef def, StageDef st, HashSet<string> names, double prevTo)
    {
        if (string.IsNullOrEmpty(st.Id)) return CultivationResults.Refuse<TrackDef>("stage_unnamed", def.Id);
        if (!(st.ToStep > st.FromStep) || st.FromStep < prevTo)
            return CultivationResults.Refuse<TrackDef>("stage_bad_step_range", st.Id);
        if (!(st.Labour > 0)) return CultivationResults.Refuse<TrackDef>("stage_bad_labour", st.Id);
        if (!(st.Breakthrough.Chance >= 0 && st.Breakthrough.Chance <= 1))
            return CultivationResults.Refuse<TrackDef>("stage_bad_breakthrough_chance", st.Id);
        var pct = st.Breakthrough.FailureLabourLossPct;
        if (!(pct >= 0 && pct <= 1)) return CultivationResults.Refuse<TrackDef>("stage_bad_failure_loss", st.Id);
        foreach (var channel in def.Channels)
        {
            if (!st.Grant.TryGetValue(channel.Name, out var band))
                return CultivationResults.Refuse<TrackDef>("stage_missing_grant", $"{st.Id}:{channel.Name}");
            if (!st.Perfect.TryGetValue(channel.Name, out var perfect))
                return CultivationResults.Refuse<TrackDef>("stage_missing_perfect", $"{st.Id}:{channel.Name}");
            if (!(band.Min > 0) || !(band.Max >= band.Min))
                return CultivationResults.Refuse<TrackDef>("grant_bad_band", $"{st.Id}:{channel.Name}");
            if (!(perfect >= band.Max))
                return CultivationResults.Refuse<TrackDef>("perfect_below_max", $"{st.Id}:{channel.Name}");
        }
        foreach (var gate in st.Requires)
        {
            var bad = CheckGate(def, gate, names);
            if (bad is not null) return bad;
        }
        return null;
    }

    ReadResult<TrackDef>? CheckGate(TrackDef def, CultivationGate gate, HashSet<string> names)
    {
        switch (gate)
        {
            case ChannelGate channel:
                if (!names.Contains(channel.Channel) && !_prices.ContainsKey(channel.Channel))
                    return CultivationResults.Refuse<TrackDef>("gate_unknown_channel", channel.Channel);
                if (!(channel.Amount > 0)) return CultivationResults.Refuse<TrackDef>("gate_bad_amount", channel.Channel);
                return null;
            case ChannelPowerGate power:
                if (!names.Contains(power.Channel) && !_prices.ContainsKey(power.Channel))
                    return CultivationResults.Refuse<TrackDef>("gate_unknown_channel", power.Channel);
                if (!(power.Amount > 0)) return CultivationResults.Refuse<TrackDef>("gate_bad_amount", power.Channel);
                return null;
            case TrackStepGate step:
                if (step.TrackId != def.Id && !_tracks.ContainsKey(step.TrackId))
                    return CultivationResults.Refuse<TrackDef>("gate_unknown_track", step.TrackId);
                if (!(step.Amount > 0)) return CultivationResults.Refuse<TrackDef>("gate_bad_amount", step.TrackId);
                return null;
            case TagGate tag:
                if (string.IsNullOrEmpty(tag.Tag)) return CultivationResults.Refuse<TrackDef>("gate_unnamed_tag", def.Id);
                if (!(tag.Amount > 0)) return CultivationResults.Refuse<TrackDef>("gate_bad_amount", tag.Tag);
                return null;
            default:
                return CultivationResults.Refuse<TrackDef>("gate_unnamed_tag", def.Id);
        }
    }

    public int StageIndex(string trackId, string stageId)
    {
        if (!_tracks.TryGetValue(trackId, out var def)) return -1;
        for (var i = 0; i < def.Stages.Count; i++)
            if (def.Stages[i].Id == stageId) return i;
        return -1;
    }

    public double PriceOf(string channel) => _prices.GetValueOrDefault(channel);

    public IReadOnlyList<string> RegisteredChannels() => _prices.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
}

public sealed record RealmProjection(
    RealmDef Realm,
    int StageIndexInRealm,
    int StageCount,
    bool IsFirstStageInRealm,
    bool IsLastStageInRealm,
    bool NextIsRealmCrossing);

/// <summary>Realm projection/crossing reads over validated track data (blueprint `realm-progress.ts`).</summary>
public static class CultivationRealmProgress
{
    public static RealmProjection? ProjectRealm(TrackDef def, string stageId)
    {
        var stageIndex = -1;
        for (var i = 0; i < def.Stages.Count; i++)
            if (def.Stages[i].Id == stageId) { stageIndex = i; break; }
        if (stageIndex < 0) return null;
        var stage = def.Stages[stageIndex];
        var realm = def.Realms.FirstOrDefault(r => r.Id == stage.RealmId);
        if (realm is null) return null;
        var indexInRealm = -1;
        for (var i = 0; i < realm.StageIds.Count; i++)
            if (realm.StageIds[i] == stageId) { indexInRealm = i; break; }
        if (indexInRealm < 0) return null;
        var next = stageIndex + 1 < def.Stages.Count ? def.Stages[stageIndex + 1] : null;
        return new RealmProjection(
            realm,
            indexInRealm,
            realm.StageIds.Count,
            indexInRealm == 0,
            indexInRealm == realm.StageIds.Count - 1,
            next is not null && next.RealmId != realm.Id);
    }

    public static string? CrossingKind(TrackDef def, string fromStageId, string toStageId)
    {
        var from = def.Stages.FirstOrDefault(s => s.Id == fromStageId);
        var to = def.Stages.FirstOrDefault(s => s.Id == toStageId);
        if (from is null || to is null) return null;
        return from.RealmId == to.RealmId ? TechniqueValues.CrossingMinor : TechniqueValues.CrossingMajor;
    }
}
