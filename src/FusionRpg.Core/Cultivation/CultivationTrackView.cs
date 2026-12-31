using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Cultivation;

public sealed record TrackChannelView(
    string Id,
    double Total,
    double Banked,
    double Segment,
    double Perfect);

public sealed record LadderStageView(string Id, string LabelKey, string State);

public sealed record LadderRealmView(
    string Id,
    string LabelKey,
    int Order,
    string State,
    IReadOnlyList<LadderStageView> Stages,
    double LabourTotal,
    IReadOnlyList<string?> GatesSequence,
    IReadOnlyList<ChannelPerfectTotal> PerfectTotals,
    double EntryFactor);

public sealed record ChannelPerfectTotal(string ChannelId, double Value);

public sealed record NextStageGateView(string ChannelId, bool Met);

public sealed record NextStageView(
    string StageId,
    string StageLabelKey,
    string RealmLabelKey,
    string Crossing,
    IReadOnlyList<NextStageGateView> Gates,
    double SeclusionYears);

public sealed record ChannelAffinityView(string ChannelId, double Multiplier);

public sealed record ActorSchoolView(string Id, string? NameVi, string? NameEn);

public sealed record TechniqueEffectView(
    string Key,
    double Min,
    double Max,
    double? Rolled,
    bool Drawback);

public sealed record TechniqueAffixEffectView(string Key, double Min, double Max, double? Rolled);

public sealed record TechniqueAffixView(
    string Id,
    string LabelKey,
    string Slot,
    IReadOnlyList<TechniqueAffixEffectView> Effects);

public sealed record TechniqueRequirementView(
    string Kind,
    bool Met,
    string? ChannelId,
    string? Tag,
    string? Element,
    double? Min,
    string? ItemId,
    string? TerrainTag,
    string? Band,
    string? SiteTag);

public sealed record TechniqueCatalogView(
    string Id,
    string LabelKey,
    string Category,
    int MinRealmOrder,
    string MinRealmLabelKey,
    IReadOnlyList<TechniqueEffectView> Effects,
    string? Family,
    double EquipCostPct,
    double EquipBankLossPct,
    bool FamilyBlocked,
    string? TrendChannelId,
    string? Element,
    bool Resonant,
    string? EnhancesRef,
    double LearnCostLabour,
    string? CachedNameVi,
    string? CachedNameEn,
    string? CachedLoreVi,
    string? CachedLoreEn,
    string? Rarity,
    bool RequirementsMet,
    IReadOnlyList<TechniqueRequirementView> Requirements,
    string? UnmetKind,
    string? UnmetTag,
    string? UnmetItemId,
    bool Learned,
    bool Equipped,
    bool Dissolved,
    IReadOnlyList<TechniqueAffixView> Affixes);

/// <summary>Player-facing track view DTO (blueprint `host/track-view.ts`).</summary>
public sealed record TrackView(
    string TrackId,
    string StageId,
    string StageLabelKey,
    string RealmId,
    string RealmLabelKey,
    int RealmOrder,
    int StageIndexInRealm,
    int StageCountInRealm,
    bool IsLastStageInRealm,
    bool NextIsRealmCrossing,
    double Labour,
    double PolishLabour,
    double StageLabour,
    double LabourFraction,
    double PolishFraction,
    IReadOnlyDictionary<string, double> Banked,
    IReadOnlyList<TrackChannelView> Channels,
    double Factor,
    string PredictedGrade,
    IReadOnlyList<BreakthroughHistoryEntry> History,
    IReadOnlyList<ChannelAffinityView> Affinities,
    string? EquippedTechniqueId,
    IReadOnlyList<string> EquippedTechniqueIds,
    int SlotCapacity,
    int SharedEquippedCount,
    string? ElementAffinity,
    ActorSchoolView? ActorSchool,
    IReadOnlyList<TechniqueCatalogView> Techniques,
    NextStageView? NextStage,
    LifespanView? Lifespan,
    IReadOnlyList<LadderRealmView> Ladder);

/// <summary>Cached localized technique/school names (embedded `technique-names-cache.json`).</summary>
public static class CultivationTechniqueNames
{
    public sealed record Entry(string Vi, string En, string LoreVi, string LoreEn);

    static readonly Lazy<Dictionary<string, Entry>> Cache = new(Load);

    static Dictionary<string, Entry> Load()
    {
        var text = CultivationTechniquePack.NamesCacheJson();
        var root = JsonNode.Parse(text)!.AsObject();
        var result = new Dictionary<string, Entry>(StringComparer.Ordinal);
        if (root["entries"] is not JsonObject entries) return result;
        foreach (var (key, node) in entries)
        {
            if (node is not JsonObject entry) continue;
            result[key] = new Entry(
                Str(entry, "vi"),
                Str(entry, "en"),
                Str(entry, "loreVi"),
                Str(entry, "loreEn"));
        }
        return result;
    }

    static string Str(JsonObject obj, string field) =>
        obj[field] is JsonValue value && value.TryGetValue<string>(out var s) ? s : "";

    public static Entry? Get(string id) => Cache.Value.GetValueOrDefault(id);
}

/// <summary>Pure track-view builder (blueprint `buildTrackView`).</summary>
public static class CultivationTrackViewBuilder
{
    public static TrackView? Build(
        CultivationEngine engine, string actorId, string trackId,
        LifespanView? lifespan = null, StandingContext? standing = null)
    {
        var def = engine.Registry.GetTrack(trackId);
        var progress = engine.Progress(actorId, trackId);
        if (def is null || progress is null) return null;
        var stage = engine.Registry.GetStage(trackId, progress.StageId);
        var projection = CultivationRealmProgress.ProjectRealm(def, progress.StageId);
        if (stage is null || projection is null) return null;
        var clamp01 = (double x) => x < 0 ? 0 : x > 1 ? 1 : x;
        var trends = CultivationTechniquePack.Trends();
        return new TrackView(
            trackId,
            stage.Id,
            stage.LabelKey,
            projection.Realm.Id,
            projection.Realm.LabelKey,
            projection.Realm.Order,
            projection.StageIndexInRealm,
            projection.StageCount,
            projection.IsLastStageInRealm,
            projection.NextIsRealmCrossing,
            progress.Labour,
            progress.PolishLabour,
            stage.Labour,
            stage.Labour > 0 ? clamp01(progress.Labour / stage.Labour) : 1,
            progress.Labour >= stage.Labour && stage.Labour > 0 ? clamp01(progress.PolishLabour / stage.Labour) : 0,
            new Dictionary<string, double>(progress.Banked, StringComparer.Ordinal),
            def.Channels.Select(ch =>
            {
                var segment = progress.SegmentValue(ch.Name, stage);
                var banked = progress.Banked.GetValueOrDefault(ch.Name);
                return new TrackChannelView(
                    ch.Name,
                    banked + segment,
                    banked,
                    segment,
                    stage.Perfect.GetValueOrDefault(ch.Name));
            }).ToArray(),
            engine.CombinedFactor(actorId),
            BreakthroughService.GradeForPolish(progress.PolishProgress(stage)).Grade,
            progress.History.Select(e => e with { }).ToArray(),
            def.Channels.Select(ch => new ChannelAffinityView(
                ch.Name, progress.Affinities.GetValueOrDefault(ch.Name, 1))).ToArray(),
            progress.EquippedTechniques.Count > 0 ? progress.EquippedTechniques[0] : null,
            progress.EquippedTechniques.ToArray(),
            engine.SharedSlotCapacity(actorId, "internal"),
            engine.EquippedCountAcrossTracks(actorId, "internal"),
            progress.ElementAffinity,
            ActorSchoolOf(engine, actorId),
            engine.Techniques.ForTrack(trackId).Select(tech =>
            {
                progress.TechniqueRolls.TryGetValue(tech.Id, out var rolls);
                var reqState = engine.TechniqueRequirementState(actorId, trackId, tech.Id, standing);
                var effects = new List<TechniqueEffectView>();
                foreach (var effect in tech.Effects)
                {
                    double? rolled = rolls is not null && rolls.TryGetValue(effect.Key, out var value) ? value : null;
                    effects.Add(new TechniqueEffectView(effect.Key, effect.Min, effect.Max, rolled, false));
                }
                foreach (var effect in tech.Drawbacks ?? Array.Empty<TechniqueEffectDef>())
                {
                    double? rolled = rolls is not null && rolls.TryGetValue(effect.Key, out var value) ? value : null;
                    effects.Add(new TechniqueEffectView(effect.Key, effect.Min, effect.Max, rolled, true));
                }
                var last = progress.LastFamilyId;
                var incoming = tech.Family;
                var cross = !string.IsNullOrEmpty(last) && !string.IsNullOrEmpty(incoming) && incoming != last;
                var equipCostPct = cross ? (tech.SwitchCostPct ?? 0.25) : 0;
                var equipBankLossPct = cross ? (tech.BankLossPct ?? 0.15) : 0;
                var familyBlocked = false;
                if (!string.IsNullOrEmpty(incoming) && tech.SwitchCostPct is null)
                {
                    var blockers = new HashSet<string>(StringComparer.Ordinal);
                    if (!string.IsNullOrEmpty(progress.LastFamilyId)) blockers.Add(progress.LastFamilyId);
                    foreach (var eqId in progress.EquippedTechniques)
                    {
                        var fam = engine.Techniques.Get(eqId)?.Family;
                        if (!string.IsNullOrEmpty(fam)) blockers.Add(fam);
                    }
                    familyBlocked = blockers.Any(b => b != incoming && engine.Techniques.BlocksFamily(b, incoming));
                }
                var trendChannelId = tech.TrendId is null
                    ? null
                    : trends.FirstOrDefault(t => t.Id == tech.TrendId)?.ChannelId;
                var cached = CultivationTechniqueNames.Get(tech.Id);
                var requirements = new List<TechniqueRequirementView>();
                if (reqState is not null)
                {
                    requirements.Add(new TechniqueRequirementView(
                        "realm", reqState.RealmMet, null, null, null, tech.MinRealmOrder, null, null, null, null));
                    foreach (var check in reqState.Checks)
                    {
                        var r = check.Requirement;
                        requirements.Add(new TechniqueRequirementView(
                            r.Kind,
                            check.Met,
                            r.Kind is "affinityMin" or "affinityDominant" ? r.ChannelId : null,
                            r.Kind == "tag" ? r.Tag : null,
                            r.Kind == "elementMatch" ? r.Element : null,
                            r.Kind is "affinityMin" or "comprehensionMin" ? r.Min : null,
                            r.Kind is "itemHeld" or "itemConsumed" ? r.ItemId : null,
                            r.Kind == "environment" ? r.TerrainTag : null,
                            r.Kind == "environment" ? r.Band : null,
                            r.Kind == "environment" ? r.SiteTag : null));
                    }
                }
                string? unmetKind = null;
                if (reqState is not null)
                {
                    if (!reqState.RealmMet) unmetKind = "realm";
                    else if (reqState.Unmet is null) unmetKind = null;
                    else unmetKind = reqState.Unmet.Kind switch
                    {
                        "tag" => "tag",
                        "elementMatch" => "element",
                        "comprehensionMin" => "comprehension",
                        "itemHeld" or "itemConsumed" => "item",
                        "environment" => "environment",
                        _ => "affinity",
                    };
                }
                var affixes = new List<TechniqueAffixView>();
                if (progress.TechniqueAffixes.TryGetValue(tech.Id, out var affixIds))
                {
                    foreach (var affixId in affixIds)
                    {
                        var affixDef = engine.Techniques.Affix(affixId);
                        var tier = affixDef is null ? null : CultivationTechniques.AffixTierFor(affixDef, tech.MinRealmOrder);
                        if (affixDef is null || tier is null) continue;
                        double? rolled = null;
                        if (progress.TechniqueAffixRolls.TryGetValue(tech.Id, out var perTech)
                            && perTech.TryGetValue(affixId, out var values)
                            && values.TryGetValue(tier.Effect.Key, out var value))
                            rolled = value;
                        affixes.Add(new TechniqueAffixView(affixDef.Id, affixDef.LabelKey, affixDef.Slot,
                            new[] { new TechniqueAffixEffectView(tier.Effect.Key, tier.Effect.Min, tier.Effect.Max, rolled) }));
                    }
                }
                return new TechniqueCatalogView(
                    tech.Id,
                    tech.LabelKey,
                    tech.Category,
                    tech.MinRealmOrder,
                    def.Realms.FirstOrDefault(r => r.Order == tech.MinRealmOrder)?.LabelKey ?? "",
                    effects,
                    tech.Family,
                    equipCostPct,
                    equipBankLossPct,
                    familyBlocked,
                    trendChannelId,
                    tech.Element,
                    tech.Element is not null && progress.ElementAffinity == tech.Element,
                    tech.EnhancesRef,
                    tech.LearnCostLabour ?? 0,
                    cached?.Vi,
                    cached?.En,
                    cached?.LoreVi,
                    cached?.LoreEn,
                    engine.TechniqueRarityOf(actorId, trackId, tech.Id),
                    reqState?.Met ?? false,
                    requirements,
                    unmetKind,
                    reqState?.Unmet?.Kind == "tag" ? reqState.Unmet.Tag : null,
                    reqState?.Unmet?.Kind is "itemHeld" or "itemConsumed" ? reqState.Unmet.ItemId : null,
                    progress.LearnedTechniques.Contains(tech.Id),
                    progress.EquippedTechniques.Contains(tech.Id),
                    progress.DissolvedTechniques.Contains(tech.Id),
                    affixes);
            }).ToArray(),
            BuildNextStage(def, progress, stage),
            lifespan,
            BuildLadder(engine, def, progress.StageId));
    }

    static ActorSchoolView? ActorSchoolOf(CultivationEngine engine, string actorId)
    {
        var tags = engine.ActorTags(actorId);
        foreach (var (key, value) in tags)
        {
            if (key.StartsWith("school:", StringComparison.Ordinal) && value > 0)
            {
                var schoolId = key["school:".Length..];
                var cached = CultivationTechniqueNames.Get($"school:{schoolId}");
                return new ActorSchoolView(schoolId, cached?.Vi, cached?.En);
            }
        }
        return null;
    }

    static IReadOnlyList<LadderRealmView> BuildLadder(CultivationEngine engine, TrackDef def, string currentStageId)
    {
        var currentIdx = def.Stages.ToList().FindIndex(s => s.Id == currentStageId);
        var priceOf = def.Channels.ToDictionary(c => c.Name, c => c.PowerPoint, StringComparer.Ordinal);
        var cumulativePerfectPower = 0.0;
        var result = new List<LadderRealmView>();
        foreach (var realm in def.Realms.OrderBy(r => r.Order))
        {
            var stageDefs = realm.StageIds.Select(sid => def.Stages.First(s => s.Id == sid)).ToArray();
            var stages = stageDefs.Select(stage =>
            {
                var idx = def.Stages.ToList().FindIndex(s => s.Id == stage.Id);
                return new LadderStageView(stage.Id, stage.LabelKey,
                    idx < currentIdx ? "done" : idx == currentIdx ? "current" : "future");
            }).ToArray();
            var state = stages.All(s => s.State == "done")
                ? "done"
                : stages.Any(s => s.State == "current") ? "current" : "future";
            var first = stageDefs.Length > 0 ? stageDefs[0] : null;
            var entryPower = cumulativePerfectPower;
            if (first is not null)
            {
                foreach (var ch in def.Channels)
                    entryPower += (first.Grant.TryGetValue(ch.Name, out var band) ? band.Min : 0) * ch.PowerPoint;
            }
            var perfectTotals = def.Channels.Select(ch => new ChannelPerfectTotal(
                ch.Name, stageDefs.Sum(s => s.Perfect.GetValueOrDefault(ch.Name)))).ToArray();
            var labourTotal = stageDefs.Sum(s => s.Labour);
            var gatesSequence = stageDefs.Select(s =>
            {
                var gate = s.Requires.OfType<ChannelGate>().FirstOrDefault();
                return gate?.Channel;
            }).ToArray();
            foreach (var s in stageDefs)
            {
                foreach (var ch in def.Channels)
                    cumulativePerfectPower += s.Perfect.GetValueOrDefault(ch.Name) * priceOf.GetValueOrDefault(ch.Name);
            }
            result.Add(new LadderRealmView(
                realm.Id, realm.LabelKey, realm.Order, state, stages, labourTotal, gatesSequence,
                perfectTotals, engine.FactorForPower(entryPower)));
        }
        return result;
    }

    static NextStageView? BuildNextStage(TrackDef def, CultivationProgress progress, StageDef stage)
    {
        var idx = def.Stages.ToList().FindIndex(s => s.Id == stage.Id);
        var next = idx + 1 < def.Stages.Count ? def.Stages[idx + 1] : null;
        if (next is null) return null;
        var nextRealm = def.Realms.FirstOrDefault(r => r.Id == next.RealmId);
        var gates = new List<NextStageGateView>();
        foreach (var gate in next.Requires.OfType<ChannelGate>())
            gates.Add(new NextStageGateView(gate.Channel, progress.ChannelTotal(gate.Channel, stage) >= gate.Amount));
        var crossing = next.RealmId == stage.RealmId ? "minor" : "major";
        return new NextStageView(
            next.Id,
            next.LabelKey,
            nextRealm?.LabelKey ?? "",
            crossing,
            gates,
            crossing == "major" && nextRealm is not null
                ? CultivationLifespan.SeclusionMinutes(nextRealm.Order) / CultivationLifespan.LifespanYearMinutes
                : 0);
    }
}
