using FusionRpg.Contracts;

namespace FusionRpg.Core.Cultivation;

public sealed record ActivityOutcome(
    CultivationProgress Progress,
    double YieldMultiplier,
    double TimeCost,
    double AppliedLabour,
    double AppliedPolish,
    double Overflow,
    bool RiskFailed);

/// <summary>
/// Activity command logic (blueprint `activities.ts`): validate everything
/// (adopted track, gates, costs) before touching CultivationProgress, spend
/// atomically, resolve the risk roll, then apply the progress transition. A
/// refusal changes nothing; costs are spent only on the success path.
/// </summary>
public sealed class ActivityService
{
    readonly TrackRegistry _registry;
    readonly CultivationProgressStore _store;
    readonly DicePort _dice;
    readonly EnvironmentPort _env;
    readonly ResourcePort? _resources;

    public ActivityService(
        TrackRegistry registry,
        CultivationProgressStore store,
        DicePort dice,
        EnvironmentPort env,
        ResourcePort? resources = null)
    {
        _registry = registry;
        _store = store;
        _dice = dice;
        _env = env;
        _resources = resources;
    }

    public ReadResult<ActivityOutcome> Perform(
        string actorId,
        string trackId,
        string activityId,
        double yieldMultiplier = 1,
        double polishMultiplier = 1)
    {
        if (!double.IsFinite(yieldMultiplier) || yieldMultiplier < 0)
            return CultivationResults.Refuse<ActivityOutcome>("bad_yield_multiplier", yieldMultiplier.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!double.IsFinite(polishMultiplier) || polishMultiplier <= 0)
            return CultivationResults.Refuse<ActivityOutcome>("bad_polish_multiplier", polishMultiplier.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var def = _registry.GetTrack(trackId);
        if (def is null) return CultivationResults.Refuse<ActivityOutcome>("unknown_track", trackId);
        var activity = def.Activities.FirstOrDefault(a => a.Id == activityId);
        if (activity is null) return CultivationResults.Refuse<ActivityOutcome>("unknown_activity", activityId);
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return CultivationResults.Refuse<ActivityOutcome>("track_not_adopted", trackId);
        var stage = _registry.GetStage(trackId, progress.StageId);
        if (stage is null) return CultivationResults.Refuse<ActivityOutcome>("unknown_stage", progress.StageId);

        var view = CultivationGates.MakeGateView(_store, _registry, _env, actorId);
        var unmet = CultivationGates.EvaluateGates(activity.Requires, view, trackId);
        if (unmet.Count > 0)
            return CultivationResults.Refuse<ActivityOutcome>("gate_unmet", unmet[0].Gate.Kind);

        var costs = activity.CostItemIds ?? Array.Empty<string>();
        if (costs.Count > 0)
        {
            if (_resources is null) return CultivationResults.Refuse<ActivityOutcome>("resource_port_not_configured", activityId);
            if (!_resources.CanAfford(actorId, costs)) return CultivationResults.Refuse<ActivityOutcome>("cannot_afford", activityId);
        }

        var riskFailed = false;
        if (activity.Risk is not null && _dice.Roll01() < activity.Risk.FailChance) riskFailed = true;

        if (costs.Count > 0) _resources!.Spend(actorId, costs);

        if (riskFailed)
        {
            var next = progress.LoseOnFailure(activity.Risk!.LabourLossPct);
            _store.Set(actorId, trackId, next);
            return CultivationResults.Ok(new ActivityOutcome(next, yieldMultiplier, activity.TimeCost, 0, 0, 0, true));
        }

        var gained = progress.Gain(activity.YieldLabour * yieldMultiplier, stage, polishMultiplier);
        _store.Set(actorId, trackId, gained.Next);
        return CultivationResults.Ok(new ActivityOutcome(
            gained.Next, yieldMultiplier, activity.TimeCost,
            gained.AppliedLabour, gained.AppliedPolish, gained.Overflow, false));
    }
}
