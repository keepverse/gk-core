using FusionRpg.Contracts;

namespace FusionRpg.Core.Cultivation;

public sealed record TechniqueRequirementState(
    bool RealmMet,
    RequirementState State)
{
    public bool AffinityMet => State.AffinityMet;
    public bool TagMet => State.TagMet;
    public bool ElementMet => State.ElementMet;
    public bool ComprehensionMet => State.ComprehensionMet;
    public bool ItemMet => State.ItemMet;
    public bool EnvironmentMet => State.EnvironmentMet;
    public bool Met => RealmMet && State.Met;
    public TechniqueRequirement? Unmet => State.Unmet;
    public IReadOnlyList<TechniqueRequirementCheck> Checks => State.Checks;
}

public sealed record EquippedTechniqueEffects(
    double YieldMultiplier,
    double BankMultiplier,
    double PolishMultiplier,
    double StockMultiplier,
    double GateMultiplier,
    string? GateChannelId,
    double DamageMultiplier,
    double WardMultiplier);

public sealed record TransformDeltaInput(
    string SourceActorId,
    string TargetActorId,
    double RawAmount,
    string? TrackId = null);

public sealed record CultivationEngineOptions(
    DicePort? Dice = null,
    EnvironmentPort? Environment = null,
    ResourcePort? Resources = null,
    double PowerK = 5000,
    CultivationProgressStore? Store = null);

/// <summary>
/// Public cultivation facade ported 1:1 from blueprint `engine.ts`. Hosts talk
/// only to this class; services, registry, ruler and store stay internal
/// composition. All commands validate before mutating and return named
/// refusals.
/// </summary>
public sealed class CultivationEngine
{
    public const double DefaultPowerK = 5000;
    public const double DefaultSwitchCostPct = 0.25;
    public const double DefaultBankLossPct = 0.15;

    readonly TrackRegistry _registry;
    readonly TechniqueRegistry _techniques;
    readonly CultivationProgressStore _store;
    readonly ActivityService _activities;
    readonly BreakthroughService _breakthroughs;
    readonly double _powerK;
    readonly EnvironmentPort _env;
    readonly ResourcePort? _resources;
    readonly DicePort _dice;

    public CultivationEngine(CultivationEngineOptions? options = null)
    {
        options ??= new CultivationEngineOptions();
        _registry = new TrackRegistry();
        _techniques = new TechniqueRegistry();
        _store = options.Store ?? new InMemoryCultivationStore();
        _powerK = options.PowerK;
        _dice = options.Dice ?? SeededDice.Instance;
        _env = options.Environment ?? NoEnvironment.Instance;
        _resources = options.Resources;
        _activities = new ActivityService(_registry, _store, _dice, _env, _resources);
        _breakthroughs = new BreakthroughService(_registry, _store, _dice, _env, _techniques);
    }

    public TrackRegistry Registry => _registry;
    public TechniqueRegistry Techniques => _techniques;
    public CultivationProgressStore Store => _store;
    public double PowerK => _powerK;

    public ReadResult<TrackDef> RegisterTrack(TrackDef def) => _registry.Register(def);

    public ReadResult<IReadOnlyList<TechniqueDef>> RegisterTechniques(IReadOnlyList<TechniqueDef> defs) =>
        _techniques.RegisterCatalog(defs);

    public ReadResult<IReadOnlyList<TechniqueFamilyDef>> RegisterTechniqueFamilies(IReadOnlyList<TechniqueFamilyDef> defs) =>
        _techniques.RegisterFamilies(defs);

    public ReadResult<IReadOnlyList<TechniqueAffixDef>> RegisterTechniqueAffixes(IReadOnlyList<TechniqueAffixDef> defs) =>
        _techniques.RegisterAffixes(defs);

    public ReadResult<CultivationProgress> Adopt(string actorId, string trackId)
    {
        var def = _registry.GetTrack(trackId);
        if (def is null) return CultivationResults.Refuse<CultivationProgress>("unknown_track", trackId);
        if (_store.Get(actorId, trackId) is not null)
            return CultivationResults.Refuse<CultivationProgress>("track_already_adopted", trackId);
        var first = def.Stages[0];
        var baseState = CultivationProgress.At(first.Id, trackId).ToState();
        var progress = new CultivationProgress(baseState with
        {
            Affinities = CultivationRolls.RollAffinities(actorId, trackId, def.Channels.Select(c => c.Name).ToArray()),
            ElementAffinity = CultivationRolls.RollElementAffinity(actorId, trackId),
        });
        _store.Set(actorId, trackId, progress);
        return CultivationResults.Ok(progress);
    }

    public TechniqueRequirementState? TechniqueRequirementState(
        string actorId, string trackId, string techniqueId, StandingContext? standing = null)
    {
        var def = _registry.GetTrack(trackId);
        var progress = _store.Get(actorId, trackId);
        var technique = _techniques.Get(techniqueId);
        if (def is null || progress is null || technique is null || technique.TrackId != trackId) return null;
        var projection = CultivationRealmProgress.ProjectRealm(def, progress.StageId);
        var realmMet = projection is not null && projection.Realm.Order >= technique.MinRealmOrder;
        var tags = _env.Tags(actorId);
        var req = CultivationTechniques.EvaluateTechniqueRequirements(technique, new RequirementContext(
            progress.Affinities,
            tags,
            progress.ElementAffinity,
            tags.GetValueOrDefault("comprehension"),
            standing));
        return new TechniqueRequirementState(realmMet, req);
    }

    string? SpendLearnItems(string actorId, TechniqueDef technique)
    {
        var consumed = CultivationTechniques.ConsumedItemIds(technique);
        if (consumed.Count == 0) return null;
        if (_resources is null) return "resource_port_not_configured";
        _resources.Spend(actorId, consumed);
        return null;
    }

    ReadResult<CultivationProgress>? CheckTechniqueState(
        string actorId, string trackId, TechniqueDef technique, StandingContext? standing)
    {
        var state = TechniqueRequirementState(actorId, trackId, technique.Id, standing);
        if (state is null) return CultivationResults.Refuse<CultivationProgress>("unknown_technique", technique.Id);
        if (!state.RealmMet) return CultivationResults.Refuse<CultivationProgress>("technique_realm_locked", technique.Id);
        if (!state.AffinityMet) return CultivationResults.Refuse<CultivationProgress>("technique_affinity_unmet", technique.Id);
        if (!state.TagMet) return CultivationResults.Refuse<CultivationProgress>("technique_tag_unmet", technique.Id);
        if (!state.ElementMet) return CultivationResults.Refuse<CultivationProgress>("technique_element_unmet", technique.Id);
        if (!state.ComprehensionMet) return CultivationResults.Refuse<CultivationProgress>("technique_comprehension_unmet", technique.Id);
        if (!state.ItemMet) return CultivationResults.Refuse<CultivationProgress>("technique_item_unmet", technique.Id);
        if (!state.EnvironmentMet) return CultivationResults.Refuse<CultivationProgress>("technique_environment_unmet", technique.Id);
        return null;
    }

    public ReadResult<CultivationProgress> ClaimTechniqueDrop(
        string actorId, string trackId, string seedText, double sourceQuality = 0, StandingContext? standing = null)
    {
        var def = _registry.GetTrack(trackId);
        if (def is null) return CultivationResults.Refuse<CultivationProgress>("unknown_track", trackId);
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return CultivationResults.Refuse<CultivationProgress>("track_not_adopted", trackId);
        if (string.IsNullOrWhiteSpace(seedText)) return CultivationResults.Refuse<CultivationProgress>("bad_drop_seed", trackId);
        var catalog = _techniques.ForTrack(trackId);
        var drop = CultivationTechniques.RollTechniqueDrop(seedText, catalog, sourceQuality);
        if (drop is null) return CultivationResults.Refuse<CultivationProgress>("technique_catalog_empty", trackId);
        if (progress.DissolvedTechniques.Contains(drop.TechniqueId))
            return CultivationResults.Refuse<CultivationProgress>("technique_dissolved", drop.TechniqueId);
        if (progress.LearnedTechniques.Contains(drop.TechniqueId))
            return CultivationResults.Refuse<CultivationProgress>("technique_already_learned", drop.TechniqueId);
        var dropTechnique = _techniques.Get(drop.TechniqueId);
        if (dropTechnique is null) return CultivationResults.Refuse<CultivationProgress>("unknown_technique", drop.TechniqueId);
        var bad = CheckTechniqueState(actorId, trackId, dropTechnique, standing);
        if (bad is not null) return bad;
        var spendRefusal = SpendLearnItems(actorId, dropTechnique);
        if (spendRefusal is not null) return CultivationResults.Refuse<CultivationProgress>(spendRefusal, drop.TechniqueId);
        var (affixIds, affixRolls) = CultivationTechniques.RollTechniqueAffixes(actorId, trackId, dropTechnique, _techniques);
        var next = progress.WithLearned(dropTechnique.Id, drop.Rolls, affixIds, affixRolls);
        _store.Set(actorId, trackId, next);
        return CultivationResults.Ok(next);
    }

    public ReadResult<CultivationProgress> LearnTechnique(
        string actorId, string trackId, string techniqueId, StandingContext? standing = null)
    {
        var def = _registry.GetTrack(trackId);
        if (def is null) return CultivationResults.Refuse<CultivationProgress>("unknown_track", trackId);
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return CultivationResults.Refuse<CultivationProgress>("track_not_adopted", trackId);
        var technique = _techniques.Get(techniqueId);
        if (technique is null || technique.TrackId != trackId)
            return CultivationResults.Refuse<CultivationProgress>("unknown_technique", techniqueId);
        if (progress.DissolvedTechniques.Contains(techniqueId))
            return CultivationResults.Refuse<CultivationProgress>("technique_dissolved", techniqueId);
        if (progress.LearnedTechniques.Contains(techniqueId))
            return CultivationResults.Refuse<CultivationProgress>("technique_already_learned", techniqueId);
        var bad = CheckTechniqueState(actorId, trackId, technique, standing);
        if (bad is not null) return bad;
        var learnCost = technique.LearnCostLabour ?? 0;
        if (learnCost > 0 && progress.Labour < learnCost)
            return CultivationResults.Refuse<CultivationProgress>("technique_learn_cost_unmet", techniqueId);
        var comprehension = _env.Tags(actorId).GetValueOrDefault("comprehension");
        var rolls = CultivationTechniques.RollTechniqueInstance(actorId, trackId, technique, comprehension * 0.03);
        var spendRefusal = SpendLearnItems(actorId, technique);
        if (spendRefusal is not null) return CultivationResults.Refuse<CultivationProgress>(spendRefusal, techniqueId);
        var paid = learnCost > 0 ? progress.WithLabourSpent(learnCost) : progress;
        var (affixIds, affixRolls) = CultivationTechniques.RollTechniqueAffixes(actorId, trackId, technique, _techniques);
        var next = paid.WithLearned(techniqueId, rolls, affixIds, affixRolls);
        _store.Set(actorId, trackId, next);
        return CultivationResults.Ok(next);
    }

    public EquippedTechniqueEffects EquippedTechniqueEffects(string actorId, string trackId)
    {
        var progress = _store.Get(actorId, trackId);
        double yield = 1, bank = 1, polish = 1, stock = 1, damage = 1, ward = 1, gateMultiplier = 1;
        string? gateChannelId = null;
        if (progress is null || progress.EquippedTechniques.Count == 0)
            return new EquippedTechniqueEffects(yield, bank, polish, stock, 1, null, damage, ward);
        foreach (var techId in progress.EquippedTechniques)
        {
            var def = _techniques.Get(techId);
            if (def is null) continue;
            var resolved = CultivationTechniques.ResolveTechniqueEffects(
                def,
                progress.TechniqueRolls.TryGetValue(techId, out var r) ? r : null,
                progress.ElementAffinity,
                TechniqueAffixesOf(actorId, trackId, techId));
            yield *= resolved.GetValueOrDefault(TechniqueValues.EffectYield, 1);
            bank *= resolved.GetValueOrDefault(TechniqueValues.EffectBank, 1);
            polish *= resolved.GetValueOrDefault(TechniqueValues.EffectPolish, 1);
            stock *= resolved.GetValueOrDefault(TechniqueValues.EffectStock, 1);
            damage *= resolved.GetValueOrDefault(TechniqueValues.EffectDamage, 1);
            ward *= resolved.GetValueOrDefault(TechniqueValues.EffectWard, 1);
            if (def.TrendChannelId is not null && resolved.TryGetValue(TechniqueValues.EffectGate, out var gate))
            {
                gateMultiplier *= gate;
                gateChannelId = def.TrendChannelId;
            }
        }
        return new EquippedTechniqueEffects(yield, bank, polish, stock, gateMultiplier, gateChannelId, damage, ward);
    }

    public IReadOnlyDictionary<string, double> EquippedGateMultipliers(string actorId, string trackId)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return result;
        foreach (var techId in progress.EquippedTechniques)
        {
            var def = _techniques.Get(techId);
            if (def?.TrendChannelId is null) continue;
            var resolved = CultivationTechniques.ResolveTechniqueEffects(
                def,
                progress.TechniqueRolls.TryGetValue(techId, out var r) ? r : null,
                progress.ElementAffinity);
            if (resolved.TryGetValue(TechniqueValues.EffectGate, out var gate))
                result[def.TrendChannelId] = result.GetValueOrDefault(def.TrendChannelId, 1) * gate;
        }
        return result;
    }

    public IReadOnlyDictionary<string, double> ActorTags(string actorId) =>
        new Dictionary<string, double>(_env.Tags(actorId), StringComparer.Ordinal);

    public string? TechniqueRarityOf(string actorId, string trackId, string techniqueId)
    {
        var progress = _store.Get(actorId, trackId);
        var def = _techniques.Get(techniqueId);
        if (progress is null || def is null || !progress.LearnedTechniques.Contains(techniqueId)) return null;
        return CultivationTechniques.TechniqueRarity(def,
            progress.TechniqueRolls.TryGetValue(techniqueId, out var rolls) ? rolls : null);
    }

    public IReadOnlyList<ResolvedAffix> TechniqueAffixesOf(string actorId, string trackId, string techniqueId)
    {
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return Array.Empty<ResolvedAffix>();
        if (!progress.TechniqueAffixes.TryGetValue(techniqueId, out var affixIds)) return Array.Empty<ResolvedAffix>();
        var result = new List<ResolvedAffix>();
        foreach (var affixId in affixIds)
        {
            var def = _techniques.Affix(affixId);
            if (def is null) continue;
            IReadOnlyDictionary<string, double>? rolls = null;
            if (progress.TechniqueAffixRolls.TryGetValue(techniqueId, out var perTech)
                && perTech.TryGetValue(affixId, out var values))
                rolls = values;
            result.Add(new ResolvedAffix(def, rolls));
        }
        return result;
    }

    public ReadResult<CultivationProgress> EquipTechnique(string actorId, string trackId, string techniqueId)
    {
        var def = _registry.GetTrack(trackId);
        if (def is null) return CultivationResults.Refuse<CultivationProgress>("unknown_track", trackId);
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return CultivationResults.Refuse<CultivationProgress>("track_not_adopted", trackId);
        var technique = _techniques.Get(techniqueId);
        if (technique is null || technique.TrackId != trackId)
            return CultivationResults.Refuse<CultivationProgress>("unknown_technique", techniqueId);
        if (!progress.LearnedTechniques.Contains(techniqueId))
            return CultivationResults.Refuse<CultivationProgress>("technique_not_learned", techniqueId);
        if (progress.EquippedTechniques.Contains(techniqueId))
            return CultivationResults.Refuse<CultivationProgress>("technique_already_equipped", techniqueId);
        var slot = technique.Slot ?? "internal";
        var capacity = SharedSlotCapacity(actorId, slot);
        var inSlot = EquippedCountAcrossTracks(actorId, slot);
        if (inSlot >= capacity) return CultivationResults.Refuse<CultivationProgress>("technique_slots_full", techniqueId);
        var incomingFamily = technique.Family;
        var lastFamily = progress.LastFamilyId;
        var crossFamily = incomingFamily is not null && lastFamily is not null && incomingFamily != lastFamily;
        var costPct = 0.0;
        if (crossFamily)
        {
            if (_techniques.BlocksFamily(lastFamily, incomingFamily) && technique.SwitchCostPct is null)
                return CultivationResults.Refuse<CultivationProgress>("technique_family_blocked", techniqueId);
            costPct = technique.SwitchCostPct ?? DefaultSwitchCostPct;
        }
        var next = progress.WithEquippedAdded(techniqueId, incomingFamily);
        if (costPct > 0)
        {
            next = next.WithSwitchCost(costPct);
            var bankLossPct = technique.BankLossPct ?? DefaultBankLossPct;
            if (bankLossPct > 0) next = next.WithBankLoss(bankLossPct);
        }
        _store.Set(actorId, trackId, next);
        return CultivationResults.Ok(next);
    }

    public ReadResult<CultivationProgress> UnequipTechnique(string actorId, string trackId, string techniqueId)
    {
        if (_registry.GetTrack(trackId) is null) return CultivationResults.Refuse<CultivationProgress>("unknown_track", trackId);
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return CultivationResults.Refuse<CultivationProgress>("track_not_adopted", trackId);
        if (!progress.EquippedTechniques.Contains(techniqueId))
            return CultivationResults.Refuse<CultivationProgress>("technique_not_equipped", techniqueId);
        var def = _techniques.Get(techniqueId);
        var next = progress.WithEquippedRemoved(techniqueId);
        if (def?.Category == TechniqueValues.CategoryInternal) next = next.WithSwitchCost(0.1);
        _store.Set(actorId, trackId, next);
        return CultivationResults.Ok(next);
    }

    public ReadResult<CultivationProgress> DissolveTechnique(string actorId, string trackId, string techniqueId)
    {
        if (_registry.GetTrack(trackId) is null) return CultivationResults.Refuse<CultivationProgress>("unknown_track", trackId);
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return CultivationResults.Refuse<CultivationProgress>("track_not_adopted", trackId);
        if (progress.DissolvedTechniques.Contains(techniqueId))
            return CultivationResults.Refuse<CultivationProgress>("technique_already_dissolved", techniqueId);
        var technique = _techniques.Get(techniqueId);
        if (technique is null || technique.TrackId != trackId)
            return CultivationResults.Refuse<CultivationProgress>("unknown_technique", techniqueId);
        if (!progress.LearnedTechniques.Contains(techniqueId))
            return CultivationResults.Refuse<CultivationProgress>("technique_not_learned", techniqueId);
        var next = progress.WithDissolved(techniqueId);
        _store.Set(actorId, trackId, next);
        return CultivationResults.Ok(next);
    }

    public ReadResult<CultivationProgress> Abandon(string actorId, string trackId)
    {
        var progress = _store.Get(actorId, trackId);
        if (progress is null) return CultivationResults.Refuse<CultivationProgress>("track_not_adopted", trackId);
        _store.Delete(actorId, trackId);
        return CultivationResults.Ok(progress);
    }

    public ReadResult<ActivityOutcome> PerformActivity(
        string actorId, string trackId, string activityId, double yieldMultiplier = 1, double polishMultiplier = 1) =>
        _activities.Perform(actorId, trackId, activityId, yieldMultiplier, polishMultiplier);

    public ReadResult<BreakthroughOutcome> AttemptBreakthrough(string actorId, string trackId) =>
        _breakthroughs.Attempt(actorId, trackId);

    public CultivationProgress? Progress(string actorId, string trackId) => _store.Get(actorId, trackId);

    public double FactorForPower(double power) => CultivationRuler.FactorFromPower(power, _powerK);

    public RealmProjection? RealmProjection(string actorId, string trackId)
    {
        var progress = _store.Get(actorId, trackId);
        var def = _registry.GetTrack(trackId);
        if (progress is null || def is null) return null;
        return CultivationRealmProgress.ProjectRealm(def, progress.StageId);
    }

    public double TrackFactor(string actorId, string trackId)
    {
        var progress = _store.Get(actorId, trackId);
        var def = _registry.GetTrack(trackId);
        if (progress is null || def is null) return 1;
        var stage = _registry.GetStage(trackId, progress.StageId);
        if (stage is null) return 1;
        return CultivationRuler.FactorFromPower(CultivationRuler.TrackPower(progress, def, stage), _powerK);
    }

    public double CombinedFactor(string actorId)
    {
        var powers = new List<double>();
        foreach (var (trackId, progress) in _store.TracksOf(actorId))
        {
            var def = _registry.GetTrack(trackId);
            if (def is null) continue;
            var stage = _registry.GetStage(trackId, progress.StageId);
            if (stage is null) continue;
            powers.Add(CultivationRuler.TrackPower(progress, def, stage));
        }
        return CultivationRuler.FactorFromPower(CultivationRuler.CombinedPower(powers), _powerK);
    }

    public int SharedSlotCapacity(string actorId, string slot)
    {
        if (slot != "internal") return 1;
        var maxOrder = 0;
        foreach (var (trackId, progress) in _store.TracksOf(actorId))
        {
            var def = _registry.GetTrack(trackId);
            if (def is null) continue;
            var projection = CultivationRealmProgress.ProjectRealm(def, progress.StageId);
            if (projection is not null && projection.Realm.Order > maxOrder) maxOrder = projection.Realm.Order;
        }
        return CultivationTechniques.InternalSlotCapacity(maxOrder);
    }

    public int EquippedCountAcrossTracks(string actorId, string slot)
    {
        var count = 0;
        foreach (var (_, progress) in _store.TracksOf(actorId))
        {
            foreach (var techId in progress.EquippedTechniques)
            {
                if ((_techniques.Get(techId)?.Slot ?? "internal") == slot) count++;
            }
        }
        return count;
    }

    public double TransformDelta(TransformDeltaInput input)
    {
        var sourceFactor = input.TrackId is not null
            ? TrackFactor(input.SourceActorId, input.TrackId)
            : CombinedFactor(input.SourceActorId);
        var targetFactor = CombinedFactor(input.TargetActorId);
        IReadOnlyList<string> TrackIdsOf(string actorId) =>
            input.TrackId is not null ? new[] { input.TrackId } : _store.TracksOf(actorId).Keys.ToArray();
        var damageMult = 1.0;
        foreach (var tid in TrackIdsOf(input.SourceActorId))
            damageMult *= EquippedTechniqueEffects(input.SourceActorId, tid).DamageMultiplier;
        var wardMult = 1.0;
        foreach (var tid in TrackIdsOf(input.TargetActorId))
            wardMult *= EquippedTechniqueEffects(input.TargetActorId, tid).WardMultiplier;
        sourceFactor *= damageMult;
        return CultivationBridge.ScaleHpDelta(new ScaleHpDeltaInput(
            input.RawAmount, sourceFactor, targetFactor * wardMult));
    }

    public ProfileState Snapshot(string actorId)
    {
        if (_store is InMemoryCultivationStore memory) return memory.Snapshot(actorId);
        var tracks = new Dictionary<string, CultivationProgressState>(StringComparer.Ordinal);
        foreach (var (trackId, progress) in _store.TracksOf(actorId)) tracks[trackId] = progress.ToState();
        return new ProfileState(1, tracks);
    }

    public ReadResult<ProfileState> ImportProfile(string actorId, ProfileState profile)
    {
        if (profile.Version != 1)
            return CultivationResults.Refuse<ProfileState>("profile_bad_version", profile.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var staged = new List<(string TrackId, CultivationProgress Progress)>();
        foreach (var (trackId, state) in profile.Tracks)
        {
            var def = _registry.GetTrack(trackId);
            if (def is null) return CultivationResults.Refuse<ProfileState>("unknown_track", trackId);
            if (_registry.GetStage(trackId, state.StageId) is null)
                return CultivationResults.Refuse<ProfileState>("unknown_stage", state.StageId);
            if (!(state.Labour >= 0) || !(state.PolishLabour >= 0))
                return CultivationResults.Refuse<ProfileState>("profile_bad_labour", trackId);
            var known = new HashSet<string>(def.Channels.Select(c => c.Name), StringComparer.Ordinal);
            foreach (var ch in state.Banked.Keys)
            {
                if (!known.Contains(ch))
                    return CultivationResults.Refuse<ProfileState>("profile_unknown_channel", ch);
            }
            if (state.History is not null)
            {
                foreach (var entry in state.History)
                {
                    if (entry is null || string.IsNullOrEmpty(entry.StageId) || entry.Grade is null || entry.Crossing is null)
                        return CultivationResults.Refuse<ProfileState>("profile_bad_history", trackId);
                }
            }
            if (state.LearnedTechniques is not null && state.LearnedTechniques.Any(string.IsNullOrEmpty))
                return CultivationResults.Refuse<ProfileState>("profile_bad_techniques", trackId);
            if (state.DissolvedTechniques is not null && state.DissolvedTechniques.Any(string.IsNullOrEmpty))
                return CultivationResults.Refuse<ProfileState>("profile_bad_techniques", trackId);
            if (state.TechniqueId is not null && string.IsNullOrEmpty(state.TechniqueId))
                return CultivationResults.Refuse<ProfileState>("profile_bad_techniques", trackId);
            if (state.TechniqueRolls is not null)
            {
                foreach (var (techId, values) in state.TechniqueRolls)
                {
                    if (values is null) return CultivationResults.Refuse<ProfileState>("profile_bad_techniques", trackId);
                    foreach (var value in values.Values)
                    {
                        if (!double.IsFinite(value) || !(value > 0))
                            return CultivationResults.Refuse<ProfileState>("profile_bad_techniques", trackId);
                    }
                }
            }
            if (state.LastFamilyId is not null && string.IsNullOrEmpty(state.LastFamilyId))
                return CultivationResults.Refuse<ProfileState>("profile_bad_techniques", trackId);
            if (state.ElementAffinity is not null && !TechniqueValues.IsElement(state.ElementAffinity))
                return CultivationResults.Refuse<ProfileState>("profile_bad_techniques", trackId);
            if (state.Affinities is not null)
            {
                foreach (var (ch, value) in state.Affinities)
                {
                    if (!known.Contains(ch) || !double.IsFinite(value) || !(value > 0))
                        return CultivationResults.Refuse<ProfileState>("profile_bad_affinities", $"{trackId}:{ch}");
                }
            }
            staged.Add((trackId, new CultivationProgress(state)));
        }
        foreach (var (trackId, progress) in staged) _store.Set(actorId, trackId, progress);
        return CultivationResults.Ok(Snapshot(actorId));
    }
}
