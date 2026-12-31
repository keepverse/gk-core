using FusionRpg.Contracts;

namespace FusionRpg.Core.Cultivation;

public sealed record BreakthroughOutcome(
    CultivationProgress Progress,
    string StageId,
    bool Success,
    bool Exhausted,
    string? Crossing,
    string FromRealmId,
    string ToRealmId,
    string? Grade,
    double GradeMultiplier);

/// <summary>
/// Breakthrough command (blueprint `breakthrough.ts`): labour must be full,
/// next-stage gates must pass (with equipped trend-channel gate discounts),
/// then one dice roll against the stage's data chance. Success banks the
/// reached segment (grade multiplier × equipped bank product × celibacy
/// affinities); failure loses polish and a data-defined fraction of labour;
/// banked totals are never touched by failure.
/// </summary>
public sealed class BreakthroughService
{
    readonly TrackRegistry _registry;
    readonly CultivationProgressStore _store;
    readonly DicePort _dice;
    readonly EnvironmentPort _env;
    readonly TechniqueRegistry? _techniques;

    public BreakthroughService(
        TrackRegistry registry,
        CultivationProgressStore store,
        DicePort dice,
        EnvironmentPort env,
        TechniqueRegistry? techniques = null)
    {
        _registry = registry;
        _store = store;
        _dice = dice;
        _env = env;
        _techniques = techniques;
    }

    /// <summary>Outcome bands (ADR-0022): polished fraction decides the grade.</summary>
    public static (string Grade, double Multiplier) GradeForPolish(double polishFraction)
    {
        if (polishFraction >= 0.8) return (TechniqueValues.GradeHeaven, 1.3);
        if (polishFraction >= 0.4) return (TechniqueValues.GradeEarth, 1.15);
        return (TechniqueValues.GradeHuman, 1);
    }

    public ReadResult<BreakthroughOutcome> Attempt(string actorId, string trackId)
    {
        var def = _registry.GetTrack(trackId);
        if (def is null) return CultivationResults.Refuse<BreakthroughOutcome>("unknown_track", trackId);
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return CultivationResults.Refuse<BreakthroughOutcome>("track_not_adopted", trackId);
        var stage = _registry.GetStage(trackId, progress.StageId);
        if (stage is null) return CultivationResults.Refuse<BreakthroughOutcome>("unknown_stage", progress.StageId);

        var idx = def.Stages.ToList().FindIndex(s => s.Id == stage.Id);
        var next = idx + 1 < def.Stages.Count ? def.Stages[idx + 1] : null;
        if (next is null) return CultivationResults.Refuse<BreakthroughOutcome>("track_exhausted", trackId);
        if (progress.Labour < stage.Labour)
            return CultivationResults.Refuse<BreakthroughOutcome>("stage_labour_incomplete", stage.Id);

        var view = CultivationGates.MakeGateView(_store, _registry, _env, actorId);
        var gateByChannel = new Dictionary<string, double>(StringComparer.Ordinal);
        var equippedBankProduct = 1.0;
        foreach (var techId in progress.EquippedTechniques)
        {
            var techDef = _techniques?.Get(techId);
            if (techDef is null) continue;
            var inscribed = new List<ResolvedAffix>();
            if (progress.TechniqueAffixes.TryGetValue(techId, out var affixIds))
            {
                foreach (var affixId in affixIds)
                {
                    var affixDef = _techniques?.Affix(affixId);
                    if (affixDef is null) continue;
                    IReadOnlyDictionary<string, double>? perAffix = null;
                    if (progress.TechniqueAffixRolls.TryGetValue(techId, out var perTech)
                        && perTech.TryGetValue(affixId, out var rolls))
                        perAffix = rolls;
                    inscribed.Add(new ResolvedAffix(affixDef, perAffix));
                }
            }
            var techRolls = progress.TechniqueRolls.TryGetValue(techId, out var r) ? r : null;
            var resolved = CultivationTechniques.ResolveTechniqueEffects(
                techDef, techRolls, progress.ElementAffinity, inscribed);
            equippedBankProduct *= resolved.GetValueOrDefault(TechniqueValues.EffectBank, 1);
            if (techDef.TrendChannelId is not null && resolved.TryGetValue(TechniqueValues.EffectGate, out var gate))
                gateByChannel[techDef.TrendChannelId] = gateByChannel.GetValueOrDefault(techDef.TrendChannelId, 1) * gate;
        }

        var effectiveRequires = next.Requires.Select(gate =>
        {
            if (gate is ChannelGate channel && gateByChannel.TryGetValue(channel.Channel, out var multiplier))
                return (CultivationGate)new ChannelGate(channel.Channel, channel.Amount * multiplier);
            return gate;
        }).ToArray();
        var unmet = CultivationGates.EvaluateGates(effectiveRequires, view, trackId);
        if (unmet.Count > 0)
            return CultivationResults.Refuse<BreakthroughOutcome>("gate_unmet", unmet[0].Gate.Kind);

        var roll = _dice.Roll01();
        if (roll < stage.Breakthrough.Chance)
        {
            var crossing = CultivationRealmProgress.CrossingKind(def, stage.Id, next.Id) ?? TechniqueValues.CrossingMinor;
            var polishFraction = stage.Labour > 0 ? progress.PolishLabour / stage.Labour : 0;
            var (grade, multiplier) = GradeForPolish(polishFraction);
            var bankMultiplier = multiplier * equippedBankProduct;
            var historyEntry = new BreakthroughHistoryEntry(next.Id, grade, crossing);
            var advanced = progress.BankAndAdvance(
                next.Id, stage, bankMultiplier, historyEntry, progress.Affinities);
            _store.Set(actorId, trackId, advanced);
            return CultivationResults.Ok(new BreakthroughOutcome(
                advanced, next.Id, true, idx + 1 == def.Stages.Count - 1,
                crossing, stage.RealmId, next.RealmId, grade, multiplier));
        }

        var kept = progress.LoseOnFailure(stage.Breakthrough.FailureLabourLossPct);
        _store.Set(actorId, trackId, kept);
        return CultivationResults.Ok(new BreakthroughOutcome(
            kept, stage.Id, false, false,
            null, stage.RealmId, stage.RealmId, null, 1));
    }
}
