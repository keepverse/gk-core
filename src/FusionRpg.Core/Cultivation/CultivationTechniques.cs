using FusionRpg.Contracts;

namespace FusionRpg.Core.Cultivation;

public sealed record TechniqueDrop(
    string TechniqueId,
    IReadOnlyDictionary<string, double> Rolls,
    string Rarity);

public sealed record RequirementContext(
    IReadOnlyDictionary<string, double> Affinities,
    IReadOnlyDictionary<string, double> Tags,
    string? ElementAffinity = null,
    double? Comprehension = null,
    StandingContext? Standing = null);

public sealed record TechniqueRequirementCheck(TechniqueRequirement Requirement, bool Met);

public sealed record RequirementState(
    bool AffinityMet,
    bool TagMet,
    bool ElementMet,
    bool ComprehensionMet,
    bool ItemMet,
    bool EnvironmentMet,
    bool Met,
    TechniqueRequirement? Unmet,
    IReadOnlyList<TechniqueRequirementCheck> Checks);

public sealed record ResolvedAffix(TechniqueAffixDef Def, IReadOnlyDictionary<string, double>? Rolls);

/// <summary>
/// Technique registry + instance machinery ported 1:1 from blueprint
/// `techniques.ts` (ADR-0024/0033/0039/0041). Templates are content data;
/// per-actor instances roll deterministically and live in
/// <see cref="CultivationProgress"/>.
/// </summary>
public static class CultivationTechniques
{
    static double Round4(double value) => CultivationMath.JsRound(value * 10000) / 10000;

    public static bool IsDiscountEffect(string? key) => TechniqueValues.IsDiscountEffect(key);

    /// <summary>Roll one deterministic template instance for an actor.</summary>
    public static IReadOnlyDictionary<string, double> RollTechniqueInstance(
        string actorId, string trackId, TechniqueDef def, double comprehensionBonus = 0)
    {
        var bonus = double.IsFinite(comprehensionBonus)
            ? Math.Min(0.3, Math.Max(-0.25, comprehensionBonus))
            : 0;
        var rolls = new Dictionary<string, double>(StringComparer.Ordinal);
        var effects = def.Effects.Concat(def.Drawbacks ?? Array.Empty<TechniqueEffectDef>());
        foreach (var effect in effects)
        {
            var raw = CultivationMath.StableHash01($"{actorId}|{trackId}|{def.Id}|{effect.Key}");
            var u = Math.Min(0.95, Math.Max(0.05, raw + bonus));
            var value = effect.Min + (effect.Max - effect.Min) * u;
            rolls[effect.Key] = Round4(value);
        }
        return rolls;
    }

    public static double EffectPercentile(TechniqueDef def, string key, double value)
    {
        var effect = def.Effects.FirstOrDefault(e => e.Key == key);
        if (effect is null || effect.Max <= effect.Min) return 0.5;
        var p = (value - effect.Min) / (effect.Max - effect.Min);
        return p < 0 ? 0 : p > 1 ? 1 : p;
    }

    public static string TechniqueRarity(TechniqueDef def, IReadOnlyDictionary<string, double>? rolls)
    {
        if (def.Effects.Count == 0) return "common";
        var sum = 0.0;
        foreach (var effect in def.Effects)
        {
            var value = rolls is not null && rolls.TryGetValue(effect.Key, out var rolled)
                ? rolled : (effect.Min + effect.Max) / 2;
            sum += EffectPercentile(def, effect.Key, value);
        }
        var mean = sum / def.Effects.Count;
        if (mean >= 0.85) return "legendary";
        if (mean >= 0.65) return "epic";
        if (mean >= 0.35) return "rare";
        return "common";
    }

    public static double ResolveEffectValue(
        TechniqueDef def, IReadOnlyDictionary<string, double>? rolls, string key)
    {
        var effect = def.Effects.FirstOrDefault(e => e.Key == key)
            ?? (def.Drawbacks ?? Array.Empty<TechniqueEffectDef>()).FirstOrDefault(e => e.Key == key);
        if (effect is null) return 1;
        if (rolls is not null && rolls.TryGetValue(key, out var rolled) && double.IsFinite(rolled)) return rolled;
        return (effect.Min + effect.Max) / 2;
    }

    public static TechniqueDrop? RollTechniqueDrop(
        string seedText, IReadOnlyList<TechniqueDef> catalog, double sourceQuality = 0)
    {
        if (catalog.Count == 0) return null;
        var sorted = catalog.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        var u = CultivationMath.StableHash01($"{seedText}|drop-pick");
        var def = sorted[Math.Min(sorted.Length - 1, (int)Math.Floor(u * sorted.Length))];
        var quality = double.IsFinite(sourceQuality) ? Math.Min(1, Math.Max(0, sourceQuality)) : 0;
        var rolls = RollTechniqueInstance(seedText, def.TrackId, def, quality * 0.3);
        return new TechniqueDrop(def.Id, rolls, TechniqueRarity(def, rolls));
    }

    static bool EnvironmentMet(TechniqueRequirement req, StandingContext? standing)
    {
        if (standing is null) return false;
        if (req.TerrainTag is not null)
        {
            var wanted = req.TerrainTag.Trim().ToLowerInvariant();
            var tags = standing.TerrainTags ?? Array.Empty<string>();
            if (!tags.Any(t => t.Trim().ToLowerInvariant() == wanted)) return false;
        }
        if (req.Band is not null && standing.FieldBand != req.Band) return false;
        if (req.SiteTag is not null)
        {
            // JS `standing.siteTags?.[`site:${req.siteTag}`] ?? standing.siteTags?.[req.siteTag]`:
            // the prefixed key wins when present (a stored 0 still blocks the fallback).
            double? siteValue = null;
            if (standing.SiteTags is not null && standing.SiteTags.TryGetValue($"site:{req.SiteTag}", out var prefixed))
                siteValue = prefixed;
            else if (standing.SiteTags is not null && standing.SiteTags.TryGetValue(req.SiteTag, out var bare))
                siteValue = bare;
            if (!(siteValue is not null && siteValue > 0)) return false;
        }
        return true;
    }

    public static IReadOnlyList<string> ConsumedItemIds(TechniqueDef def) =>
        (def.Requirements ?? Array.Empty<TechniqueRequirement>())
            .Where(r => r.Kind == "itemConsumed" && r.ItemId is not null)
            .Select(r => r.ItemId!)
            .ToArray();

    public static RequirementState EvaluateTechniqueRequirements(TechniqueDef def, RequirementContext ctx)
    {
        var affinityMet = true;
        var tagMet = true;
        var elementMet = true;
        var comprehensionMet = true;
        var itemMet = true;
        var environmentOk = true;
        TechniqueRequirement? unmet = null;
        var checks = new List<TechniqueRequirementCheck>();
        foreach (var req in def.Requirements ?? Array.Empty<TechniqueRequirement>())
        {
            var met = true;
            switch (req.Kind)
            {
                case "affinityDominant":
                {
                    var mult = ctx.Affinities.GetValueOrDefault(req.ChannelId ?? "", 1);
                    met = mult > 1 && ctx.Affinities.Values.All(v => v <= mult);
                    if (!met) affinityMet = false;
                    break;
                }
                case "affinityMin":
                    met = ctx.Affinities.GetValueOrDefault(req.ChannelId ?? "", 1) >= (req.Min ?? 0);
                    if (!met) affinityMet = false;
                    break;
                case "tag":
                {
                    var tagValue = ctx.Tags.GetValueOrDefault(req.Tag ?? "");
                    met = ctx.Tags.ContainsKey(req.Tag ?? "") && tagValue > 0;
                    if (!met) tagMet = false;
                    break;
                }
                case "elementMatch":
                    met = ctx.ElementAffinity == req.Element;
                    if (!met) elementMet = false;
                    break;
                case "comprehensionMin":
                    met = (ctx.Comprehension ?? 0) >= (req.Min ?? 0);
                    if (!met) comprehensionMet = false;
                    break;
                case "itemHeld":
                case "itemConsumed":
                {
                    var held = ctx.Tags.GetValueOrDefault($"item:{req.ItemId}");
                    met = ctx.Tags.ContainsKey($"item:{req.ItemId}") && held > 0;
                    if (!met) itemMet = false;
                    break;
                }
                case "environment":
                    met = EnvironmentMet(req, ctx.Standing);
                    if (!met) environmentOk = false;
                    break;
            }
            checks.Add(new TechniqueRequirementCheck(req, met));
            if (!met && unmet is null) unmet = req;
        }
        return new RequirementState(
            affinityMet, tagMet, elementMet, comprehensionMet, itemMet, environmentOk,
            affinityMet && tagMet && elementMet && comprehensionMet && itemMet && environmentOk,
            unmet, checks);
    }

    public static TechniqueAffixTier? AffixTierFor(TechniqueAffixDef def, int techniqueMinRealmOrder)
    {
        TechniqueAffixTier? chosen = null;
        foreach (var tier in def.Tiers)
            if (tier.MinRealmOrder <= techniqueMinRealmOrder) chosen = tier;
        return chosen;
    }

    static double ApplyResonance(bool resonant, string key, double value)
    {
        if (!resonant) return value;
        var v = TechniqueValues.IsDiscountEffect(key) ? value * 0.95 : value * 1.1;
        return Round4(v);
    }

    public static IReadOnlyDictionary<string, double> ResolveTechniqueEffects(
        TechniqueDef def,
        IReadOnlyDictionary<string, double>? rolls,
        string? actorElement = null,
        IReadOnlyList<ResolvedAffix>? affixes = null)
    {
        var resonant = def.Element is not null && actorElement == def.Element;
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var effect in def.Effects.Concat(def.Drawbacks ?? Array.Empty<TechniqueEffectDef>()))
            result[effect.Key] = ApplyResonance(resonant, effect.Key, ResolveEffectValue(def, rolls, effect.Key));
        foreach (var affix in affixes ?? Array.Empty<ResolvedAffix>())
        {
            var tier = AffixTierFor(affix.Def, def.MinRealmOrder);
            if (tier is null) continue;
            var key = tier.Effect.Key;
            var rolled = affix.Rolls is not null && affix.Rolls.TryGetValue(key, out var r) ? r : (double?)null;
            var value = ApplyResonance(resonant, key,
                rolled is not null && double.IsFinite(rolled.Value) ? rolled.Value : (tier.Effect.Min + tier.Effect.Max) / 2);
            result[key] = Round4(result.GetValueOrDefault(key, 1) * value);
        }
        return result;
    }

    public static (IReadOnlyList<string> AffixIds, IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Rolls)
        RollTechniqueAffixes(string actorId, string trackId, TechniqueDef def, TechniqueRegistry registry)
    {
        var affixIds = new List<string>();
        var rolls = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
        foreach (var slot in new[] { "prefix", "suffix" })
        {
            var eligible = registry.EligibleAffixes(def, slot);
            if (eligible.Count == 0) continue;
            var chosen = eligible
                .OrderByDescending(a => CultivationMath.StableHash01($"{actorId}|{trackId}|{def.Id}|affix-{slot}|{a.Id}"))
                .First();
            var tier = AffixTierFor(chosen, def.MinRealmOrder)!;
            var key = tier.Effect.Key;
            var raw = CultivationMath.StableHash01($"{actorId}|{trackId}|{def.Id}|affix|{chosen.Id}|{key}");
            var u = Math.Min(0.95, Math.Max(0.05, raw));
            var value = Round4(tier.Effect.Min + (tier.Effect.Max - tier.Effect.Min) * u);
            affixIds.Add(chosen.Id);
            rolls[chosen.Id] = new Dictionary<string, double>(StringComparer.Ordinal) { [key] = value };
        }
        return (affixIds, rolls);
    }

    public static bool IsElementResonant(TechniqueDef def, string? actorElement) =>
        def.Element is not null && actorElement == def.Element;

    /// <summary>Internal-slot capacity by realm order tier (ADR-0033).</summary>
    public static int InternalSlotCapacity(int realmOrder)
    {
        if (realmOrder >= 24) return 4;
        if (realmOrder >= 18) return 3;
        if (realmOrder >= 9) return 2;
        return 1;
    }
}

public sealed class TechniqueRegistry
{
    readonly Dictionary<string, TechniqueDef> _techniques = new(StringComparer.Ordinal);
    readonly Dictionary<string, TechniqueFamilyDef> _families = new(StringComparer.Ordinal);
    readonly Dictionary<string, TechniqueAffixDef> _affixes = new(StringComparer.Ordinal);

    readonly record struct ValidateFailure(string Code, string? Detail);

    public ReadResult<IReadOnlyList<TechniqueAffixDef>> RegisterAffixes(IReadOnlyList<TechniqueAffixDef> defs)
    {
        var staged = new HashSet<string>(_affixes.Keys, StringComparer.Ordinal);
        foreach (var def in defs)
        {
            var invalid = ValidateAffix(def, staged);
            if (invalid is not null) return CultivationResults.Refuse<IReadOnlyList<TechniqueAffixDef>>(invalid.Value.Code, invalid.Value.Detail);
        }
        foreach (var def in defs) _affixes[def.Id] = def;
        return CultivationResults.Ok<IReadOnlyList<TechniqueAffixDef>>(defs);
    }

    public TechniqueAffixDef? Affix(string? id) => id is null ? null : _affixes.GetValueOrDefault(id);

    public IReadOnlyList<TechniqueAffixDef> AffixesList() => _affixes.Values.ToArray();

    public IReadOnlyList<TechniqueAffixDef> EligibleAffixes(TechniqueDef def, string slot)
    {
        var result = new List<TechniqueAffixDef>();
        foreach (var affix in _affixes.Values)
        {
            if (affix.Slot != slot) continue;
            if (affix.Categories is not null && !affix.Categories.Contains(def.Category)) continue;
            if (affix.Element is not null && def.Element != affix.Element) continue;
            if (affix.Family is not null && def.Family != affix.Family) continue;
            if (affix.MinRealmOrder is not null && def.MinRealmOrder < affix.MinRealmOrder) continue;
            if (CultivationTechniques.AffixTierFor(affix, def.MinRealmOrder) is null) continue;
            result.Add(affix);
        }
        return result;
    }

    public ReadResult<IReadOnlyList<TechniqueFamilyDef>> RegisterFamilies(IReadOnlyList<TechniqueFamilyDef> defs)
    {
        var staged = new HashSet<string>(_families.Keys, StringComparer.Ordinal);
        foreach (var def in defs)
        {
            if (string.IsNullOrEmpty(def.Id)) return CultivationResults.Refuse<IReadOnlyList<TechniqueFamilyDef>>("family_unnamed");
            if (!staged.Add(def.Id)) return CultivationResults.Refuse<IReadOnlyList<TechniqueFamilyDef>>("family_already_registered", def.Id);
        }
        foreach (var def in defs)
        {
            foreach (var blocked in def.BlocksFamilies ?? Array.Empty<string>())
            {
                if (!staged.Contains(blocked))
                    return CultivationResults.Refuse<IReadOnlyList<TechniqueFamilyDef>>("family_block_unknown", $"{def.Id}:{blocked}");
            }
        }
        foreach (var def in defs) _families[def.Id] = def;
        return CultivationResults.Ok<IReadOnlyList<TechniqueFamilyDef>>(defs);
    }

    public TechniqueFamilyDef? Family(string? id) => id is null ? null : _families.GetValueOrDefault(id);

    public IReadOnlyList<TechniqueFamilyDef> FamiliesList() => _families.Values.ToArray();

    public bool BlocksFamily(string? from, string? to)
    {
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || from == to) return false;
        return _families.TryGetValue(from, out var family)
            && (family.BlocksFamilies ?? Array.Empty<string>()).Contains(to);
    }

    public ReadResult<TechniqueDef> Register(TechniqueDef def)
    {
        var bad = ValidateDef(def, new HashSet<string>(_techniques.Keys, StringComparer.Ordinal));
        if (bad is not null) return CultivationResults.Refuse<TechniqueDef>(bad.Value.Code, bad.Value.Detail);
        _techniques[def.Id] = def;
        return CultivationResults.Ok(def);
    }

    public ReadResult<IReadOnlyList<TechniqueDef>> RegisterCatalog(IReadOnlyList<TechniqueDef> defs)
    {
        var seen = new HashSet<string>(_techniques.Keys, StringComparer.Ordinal);
        foreach (var def in defs)
        {
            var bad = ValidateDef(def, seen);
            if (bad is not null) return CultivationResults.Refuse<IReadOnlyList<TechniqueDef>>(bad.Value.Code, bad.Value.Detail);
        }
        foreach (var def in defs) _techniques[def.Id] = def;
        return CultivationResults.Ok<IReadOnlyList<TechniqueDef>>(defs);
    }

    public TechniqueDef? Get(string id) => _techniques.GetValueOrDefault(id);

    public IReadOnlyList<TechniqueDef> ForTrack(string trackId) =>
        _techniques.Values
            .Where(t => t.TrackId == trackId)
            .OrderBy(t => t.MinRealmOrder)
            .ThenBy(t => t.Id, StringComparer.Ordinal)
            .ToArray();

    static ValidateFailure? ValidateDef(TechniqueDef def, HashSet<string> seen)
    {
        if (string.IsNullOrEmpty(def.Id)) return new("technique_unnamed", null);
        if (!seen.Add(def.Id)) return new("technique_already_registered", def.Id);
        if (string.IsNullOrEmpty(def.TrackId)) return new("technique_track_missing", def.Id);
        if (!TechniqueValues.IsCategory(def.Category)) return new("technique_bad_category", def.Id);
        if (def.Slot is not null && string.IsNullOrWhiteSpace(def.Slot)) return new("technique_bad_slot", def.Id);
        if (def.EnhancesRef is not null && string.IsNullOrWhiteSpace(def.EnhancesRef))
            return new("technique_bad_enhances_ref", def.Id);
        if (def.MinRealmOrder < 0) return new("technique_bad_realm_order", def.Id);
        if (def.Effects is null || def.Effects.Count == 0) return new("technique_no_effects", def.Id);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var effect in def.Effects)
        {
            if (!TechniqueValues.IsEffectKey(effect.Key)) return new("technique_bad_effect_key", $"{def.Id}:{effect.Key}");
            if (!keys.Add(effect.Key)) return new("technique_duplicate_effect", $"{def.Id}:{effect.Key}");
            if (!(effect.Min > 0) || !(effect.Max > effect.Min) || !double.IsFinite(effect.Max))
                return new("technique_bad_effect_range", $"{def.Id}:{effect.Key}");
            if (TechniqueValues.IsDiscountEffect(effect.Key) && effect.Max > 1)
                return new("technique_bad_effect_range", $"{def.Id}:{effect.Key}");
            if (!TechniqueValues.IsDiscountEffect(effect.Key) && effect.Min < 1)
                return new("technique_bad_effect_range", $"{def.Id}:{effect.Key}");
        }
        if (def.SwitchCostPct is { } switchCost && !(switchCost >= 0 && switchCost <= 1))
            return new("technique_bad_switch_cost", def.Id);
        if (def.BankLossPct is { } bankLoss && !(bankLoss >= 0 && bankLoss <= 1))
            return new("technique_bad_switch_cost", def.Id);
        if (def.LearnCostLabour is { } learnCost && !(double.IsFinite(learnCost) && learnCost >= 0))
            return new("technique_bad_learn_cost", def.Id);
        var drawbackKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var effect in def.Drawbacks ?? Array.Empty<TechniqueEffectDef>())
        {
            if (!TechniqueValues.IsEffectKey(effect.Key)) return new("technique_bad_effect_key", $"{def.Id}:{effect.Key}");
            if (keys.Contains(effect.Key) || !drawbackKeys.Add(effect.Key))
                return new("technique_effect_overlap", $"{def.Id}:{effect.Key}");
            if (!(effect.Min > 0) || !(effect.Max > effect.Min) || !double.IsFinite(effect.Max))
                return new("technique_bad_effect_range", $"{def.Id}:{effect.Key}");
            if (!TechniqueValues.IsDiscountEffect(effect.Key) && effect.Max > 1)
                return new("technique_bad_drawback", $"{def.Id}:{effect.Key}");
            if (TechniqueValues.IsDiscountEffect(effect.Key) && effect.Min < 1)
                return new("technique_bad_drawback", $"{def.Id}:{effect.Key}");
        }
        if (def.Element is not null && !TechniqueValues.IsElement(def.Element))
            return new("technique_bad_element", def.Id);
        foreach (var req in def.Requirements ?? Array.Empty<TechniqueRequirement>())
        {
            var bad = ValidateRequirement(def, req);
            if (bad is not null) return bad;
        }
        return null;
    }

    static ValidateFailure? ValidateRequirement(TechniqueDef def, TechniqueRequirement req) => req.Kind switch
    {
        "affinityMin" when !(req.Min > 0) => new("technique_bad_requirement", def.Id),
        "affinityDominant" or "affinityMin" when string.IsNullOrEmpty(req.ChannelId) => new("technique_bad_requirement", def.Id),
        "tag" when string.IsNullOrEmpty(req.Tag) => new("technique_bad_requirement", def.Id),
        "elementMatch" when !TechniqueValues.IsElement(req.Element) => new("technique_bad_requirement", def.Id),
        "comprehensionMin" when req.Min is null || !double.IsFinite(req.Min.Value) => new("technique_bad_requirement", def.Id),
        "itemHeld" or "itemConsumed" when string.IsNullOrEmpty(req.ItemId) => new("technique_bad_requirement", def.Id),
        "environment" when req.TerrainTag is null && req.Band is null && req.SiteTag is null => new("technique_bad_requirement", def.Id),
        _ => null,
    };

    static ValidateFailure? ValidateAffix(TechniqueAffixDef def, HashSet<string> seen)
    {
        if (string.IsNullOrEmpty(def.Id)) return new("affix_unnamed", null);
        if (!seen.Add(def.Id)) return new("affix_already_registered", def.Id);
        if (string.IsNullOrEmpty(def.LabelKey)) return new("affix_bad_label", def.Id);
        if (def.Slot is not ("prefix" or "suffix")) return new("affix_bad_slot", def.Id);
        if (def.Tiers is null || def.Tiers.Count == 0) return new("affix_no_tiers", def.Id);
        if (def.Categories is not null && def.Categories.Any(c => !TechniqueValues.IsCategory(c)))
            return new("affix_bad_category", def.Id);
        if (def.Element is not null && !TechniqueValues.IsElement(def.Element))
            return new("affix_bad_element", def.Id);
        var lastOrder = -1;
        string? key = null;
        foreach (var tier in def.Tiers)
        {
            if (tier.MinRealmOrder < 0 || tier.MinRealmOrder <= lastOrder)
                return new("affix_bad_tier_order", def.Id);
            lastOrder = tier.MinRealmOrder;
            var effect = tier.Effect;
            if (!TechniqueValues.IsEffectKey(effect.Key)) return new("affix_bad_effect_key", $"{def.Id}:{effect.Key}");
            key ??= effect.Key;
            if (effect.Key != key) return new("affix_mixed_effect_keys", def.Id);
            if (!(effect.Min > 0) || !(effect.Max > effect.Min) || !double.IsFinite(effect.Max))
                return new("affix_bad_effect_range", $"{def.Id}:{effect.Key}");
            if (TechniqueValues.IsDiscountEffect(effect.Key) && effect.Max > 1)
                return new("affix_bad_effect_range", $"{def.Id}:{effect.Key}");
            if (!TechniqueValues.IsDiscountEffect(effect.Key) && effect.Min < 1)
                return new("affix_bad_effect_range", $"{def.Id}:{effect.Key}");
        }
        return null;
    }
}
