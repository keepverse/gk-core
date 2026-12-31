using FusionRpg.Core.Cultivation;
using Xunit;

namespace FusionRpg.Core.Tests.Cultivation;

/// <summary>
/// T7.3 parity with blueprint `cultivation-engine/test/{techniques,
/// technique-affixes}.test.ts` module-level behaviours: catalog shape,
/// deterministic instance/affix rolls, rarity percentiles, requirement
/// evaluation, effect resolution + resonance, registry validation, drop roll
/// and slot capacity. Engine-driven cases (learn/equip/families/combat seam)
/// live with T7.4.
/// </summary>
public class CultivationTechniquesTests
{
    static TrackDef Qi() => CultivationQiPack.QiTrack();

    static TechniqueDef Tech(string id) => CultivationTechniquePack.Techniques().First(t => t.Id == id);

    static TechniqueEffectDef Effect(string key, double min, double max) => new(key, min, max);

    static TechniqueDef Minimal(
        string id = "technique.qi.ok",
        string category = "internal",
        IReadOnlyList<TechniqueEffectDef>? effects = null,
        IReadOnlyList<TechniqueEffectDef>? drawbacks = null,
        string? slot = null,
        int minRealmOrder = 0,
        string? trackId = "cultivation.qi",
        IReadOnlyList<TechniqueRequirement>? requirements = null,
        double? switchCostPct = null,
        double? bankLossPct = null,
        double? learnCostLabour = null,
        string? element = null,
        string? family = null) => new(
            id,
            trackId ?? "",
            "test.label",
            category,
            minRealmOrder,
            effects ?? new[] { Effect("yield", 1.1, 1.2) },
            Slot: slot,
            Requirements: requirements,
            Family: family,
            SwitchCostPct: switchCostPct,
            BankLossPct: bankLossPct,
            Drawbacks: drawbacks,
            LearnCostLabour: learnCostLabour,
            Element: element);

    [Fact]
    public void Affinities_are_deterministic_per_actor_one_dominant_and_one_weak()
    {
        var channels = Qi().Channels.Select(c => c.Name).ToArray();
        var a = CultivationRolls.RollAffinities("hero-1", "cultivation.qi", channels);
        var b = CultivationRolls.RollAffinities("hero-1", "cultivation.qi", channels);
        Assert.Equal(a.OrderBy(k => k.Key).Select(k => k.Value), b.OrderBy(k => k.Key).Select(k => k.Value));
        Assert.Equal(new[] { 0.8, 1, 1, 1, 1.25 }, a.Values.OrderBy(v => v).ToArray());
    }

    [Fact]
    public void Combinatorial_catalog_is_44_bases_by_5_trends_equals_220_deterministic_templates()
    {
        var techniques = CultivationTechniquePack.Techniques();
        Assert.Equal(220, techniques.Count);
        Assert.Equal(5, CultivationTechniquePack.Trends().Count);
        Assert.Equal(3, CultivationTechniquePack.Schools().Count);
        Assert.Equal(220, techniques.Select(t => t.Id).Distinct().Count());
        // Re-parsing the fixture yields the same catalog (deterministic extraction).
        Assert.Equal(
            techniques.Select(t => t.Id).ToArray(),
            CultivationTechniquePack.Techniques().Select(t => t.Id).ToArray());

        foreach (var tech in techniques)
        {
            Assert.NotNull(tech.TrendId);
            foreach (var effect in tech.Effects)
            {
                var discount = effect.Key is "stock" or "gate";
                Assert.True(
                    discount
                        ? effect.Min >= 0.5 && effect.Max <= 1 && effect.Max > effect.Min
                        : effect.Min >= 1 && effect.Max > effect.Min,
                    $"{tech.Id}:{effect.Key} range sane");
            }
        }

        // Trend scaling is real: output trend yields more than reservoir trend on the same base.
        TechniqueDef ByTrend(string prefix, string trend) =>
            techniques.First(t => t.Id == $"technique.qi.{prefix}_{trend}");
        var outYield = ByTrend("breathing", "output").Effects.First(e => e.Key == "yield");
        var resYield = ByTrend("breathing", "reservoir").Effects.First(e => e.Key == "yield");
        Assert.True(outYield.Min > resYield.Min);
        Assert.Contains(ByTrend("breathing", "reservoir").Effects, e => e.Key == "stock");
        Assert.Contains(ByTrend("breathing", "output").Effects, e => e.Key == "gate");
        Assert.DoesNotContain(ByTrend("breathing", "flow").Effects, e => e.Key == "bank");
        var signatures = techniques
            .Select(t => string.Join("+", t.Effects.Select(e => e.Key).OrderBy(k => k)))
            .Distinct()
            .Count();
        Assert.True(signatures >= 6, $"distinct effect compositions: {signatures}");
    }

    [Fact]
    public void Template_registry_rejects_bad_ranges_and_categories_atomically()
    {
        var reg = new TechniqueRegistry();
        var bad = reg.RegisterCatalog(new[]
        {
            Minimal("technique.qi.ok", effects: new[] { Effect("yield", 1.1, 1.2) }),
            Minimal("technique.qi.bad", effects: new[] { Effect("yield", 1.3, 1.2) }),
        });
        Assert.False(bad.Ok);
        Assert.Equal("technique_bad_effect_range", bad.Refusal!.Code);
        Assert.Null(reg.Get("technique.qi.ok"));

        var badCat = reg.Register(Minimal("technique.qi.z", category: "nope"));
        Assert.False(badCat.Ok);
        Assert.Equal("technique_bad_category", badCat.Refusal!.Code);

        Assert.True(reg.Register(Minimal("technique.qi.future_art", category: "arts", slot: "arts",
            effects: new[] { Effect("yield", 1, 2) })).Ok);

        var full = new TechniqueRegistry();
        Assert.True(full.RegisterCatalog(CultivationTechniquePack.Techniques()).Ok);
        Assert.Equal(220, full.ForTrack("cultivation.qi").Count);
    }

    [Fact]
    public void Registry_rejects_effect_drawback_overlap_and_wrong_direction_drawbacks()
    {
        var reg = new TechniqueRegistry();
        var overlap = reg.Register(Minimal("technique.qi.bad_combo",
            effects: new[] { Effect("yield", 1.1, 1.2) },
            drawbacks: new[] { Effect("yield", 0.8, 0.9) }));
        Assert.False(overlap.Ok);
        Assert.Equal("technique_effect_overlap", overlap.Refusal!.Code);

        var badDrawback = reg.Register(Minimal("technique.qi.bad_drawback",
            effects: new[] { Effect("bank", 1.1, 1.2) },
            drawbacks: new[] { Effect("yield", 1.05, 1.15) }));
        Assert.False(badDrawback.Ok);
        Assert.Equal("technique_bad_drawback", badDrawback.Refusal!.Code);

        Assert.True(reg.Register(Minimal("technique.qi.good_drawback",
            effects: new[] { Effect("bank", 1.1, 1.2) },
            drawbacks: new[] { Effect("stock", 1.05, 1.15) })).Ok);
    }

    [Fact]
    public void Instance_rolls_are_deterministic_per_actor_and_rarity_follows_percentiles()
    {
        var def = CultivationTechniquePack.Techniques()[0];
        var a = CultivationTechniques.RollTechniqueInstance("hero-1", "cultivation.qi", def);
        var b = CultivationTechniques.RollTechniqueInstance("hero-1", "cultivation.qi", def);
        Assert.Equal(a.OrderBy(k => k.Key).Select(k => k.Value), b.OrderBy(k => k.Key).Select(k => k.Value));
        var effect = def.Effects[0];
        Assert.InRange(a[effect.Key], effect.Min, effect.Max);

        var atMin = def.Effects.ToDictionary(e => e.Key, e => e.Min);
        var atMax = def.Effects.ToDictionary(e => e.Key, e => e.Max);
        Assert.Equal("common", CultivationTechniques.TechniqueRarity(def, atMin));
        Assert.Equal("legendary", CultivationTechniques.TechniqueRarity(def, atMax));
    }

    [Fact]
    public void Drop_roll_is_deterministic_and_in_catalog()
    {
        var catalog = CultivationTechniquePack.Techniques();
        var a = CultivationTechniques.RollTechniqueDrop("seed-1", catalog, 0.5)!;
        var b = CultivationTechniques.RollTechniqueDrop("seed-1", catalog, 0.5)!;
        Assert.Equal(a.TechniqueId, b.TechniqueId);
        Assert.Equal(a.Rolls.OrderBy(k => k.Key).Select(k => k.Value), b.Rolls.OrderBy(k => k.Key).Select(k => k.Value));
        Assert.Equal(a.Rarity, b.Rarity);
        Assert.Contains(catalog, t => t.Id == a.TechniqueId);
        Assert.Null(CultivationTechniques.RollTechniqueDrop("seed-1", Array.Empty<TechniqueDef>()));
    }

    [Fact]
    public void Requirement_evaluation_covers_affinity_tag_element_comprehension_item_environment()
    {
        var def = new TechniqueDef(
            "technique.qi.req_probe", "cultivation.qi", "test.req", "internal", 0,
            new[] { Effect("yield", 1.1, 1.2) },
            Requirements: new[]
            {
                new TechniqueRequirement("affinityMin", ChannelId: "stat.qi_reservoir", Min: 1.1),
                new TechniqueRequirement("tag", Tag: "ancestry:human"),
                new TechniqueRequirement("elementMatch", Element: "thunder"),
                new TechniqueRequirement("comprehensionMin", Min: 3),
                new TechniqueRequirement("itemHeld", ItemId: "elixir"),
                new TechniqueRequirement("environment", TerrainTag: "volcanic"),
            });
        var affinities = new Dictionary<string, double> { ["stat.qi_reservoir"] = 1.25 };
        var tags = new Dictionary<string, double>
        {
            ["ancestry:human"] = 1,
            ["item:elixir"] = 1,
            ["comprehension"] = 4,
        };
        var standing = new StandingContext(TerrainTags: new[] { "volcanic" });

        var full = CultivationTechniques.EvaluateTechniqueRequirements(def, new RequirementContext(
            affinities, tags, "thunder", 4, standing));
        Assert.True(full.Met);
        Assert.All(full.Checks, c => Assert.True(c.Met));

        var missingItem = new Dictionary<string, double>(tags);
        missingItem.Remove("item:elixir");
        var itemFail = CultivationTechniques.EvaluateTechniqueRequirements(def, new RequirementContext(
            affinities, missingItem, "thunder", 4, standing));
        Assert.False(itemFail.ItemMet);
        Assert.Equal("itemHeld", itemFail.Unmet!.Kind);

        var offGround = CultivationTechniques.EvaluateTechniqueRequirements(def, new RequirementContext(
            affinities, tags, "thunder", 4, null));
        Assert.False(offGround.EnvironmentMet);

        var wrongElement = CultivationTechniques.EvaluateTechniqueRequirements(def, new RequirementContext(
            affinities, tags, "fire", 4, standing));
        Assert.False(wrongElement.ElementMet);

        var lonely = CultivationTechniques.EvaluateTechniqueRequirements(def, new RequirementContext(
            new Dictionary<string, double>(), new Dictionary<string, double>(), null, 0, null));
        Assert.False(lonely.Met);
        Assert.False(lonely.AffinityMet);
        Assert.False(lonely.TagMet);
        Assert.False(lonely.ComprehensionMet);
        Assert.False(lonely.ItemMet);
    }

    [Fact]
    public void Consumed_item_ids_and_environment_site_tag()
    {
        var consumed = new TechniqueDef(
            "technique.qi.consumed", "cultivation.qi", "test.consumed", "internal", 0,
            new[] { Effect("yield", 1.1, 1.2) },
            Requirements: new[]
            {
                new TechniqueRequirement("itemConsumed", ItemId: "healing-potion-minor"),
                new TechniqueRequirement("environment", SiteTag: "spirit_spring"),
            });
        Assert.Equal(new[] { "healing-potion-minor" }, CultivationTechniques.ConsumedItemIds(consumed));
        var tags = new Dictionary<string, double> { ["item:healing-potion-minor"] = 1 };
        var standing = new StandingContext(SiteTags: new Dictionary<string, double> { ["site:spirit_spring"] = 1 });
        var state = CultivationTechniques.EvaluateTechniqueRequirements(consumed, new RequirementContext(
            new Dictionary<string, double>(), tags, Standing: standing));
        Assert.True(state.Met);
    }

    [Fact]
    public void Family_registry_validates_and_blocks_family_pairs()
    {
        var reg = new TechniqueRegistry();
        Assert.True(reg.RegisterFamilies(CultivationTechniquePack.Families()).Ok);
        Assert.True(reg.BlocksFamily("buddhist", "demonic"));
        Assert.False(reg.BlocksFamily("buddhist", "buddhist"));
        Assert.True(reg.BlocksFamily("demonic", "buddhist"));
        Assert.False(reg.BlocksFamily(null, "demonic"));

        var dup = reg.RegisterFamilies(new[] { new TechniqueFamilyDef("buddhist", "x", Array.Empty<string>()) });
        Assert.False(dup.Ok);
        Assert.Equal("family_already_registered", dup.Refusal!.Code);

        var unknownBlock = reg.RegisterFamilies(new[]
        {
            new TechniqueFamilyDef("rogue", "x", new[] { "missing-family" }),
        });
        Assert.False(unknownBlock.Ok);
        Assert.Equal("family_block_unknown", unknownBlock.Refusal!.Code);
        Assert.Null(reg.Family("rogue"));
    }

    [Fact]
    public void Affix_registry_validation_rejects_bad_rows_atomically()
    {
        var reg = new TechniqueRegistry();
        var good = CultivationTechniquePack.Affixes()[0];
        Assert.True(reg.RegisterAffixes(new[] { good }).Ok);
        var dup = reg.RegisterAffixes(new[] { good });
        Assert.False(dup.Ok);
        Assert.Equal("affix_already_registered", dup.Refusal!.Code);

        var mixed = reg.RegisterAffixes(new[]
        {
            new TechniqueAffixDef("affix.bad_mixed", "cultivation.affix.bad", "prefix", null, null, null, null,
                new[]
                {
                    new TechniqueAffixTier(0, Effect("yield", 1.05, 1.1)),
                    new TechniqueAffixTier(9, Effect("bank", 1.05, 1.1)),
                }),
        });
        Assert.False(mixed.Ok);
        Assert.Equal("affix_mixed_effect_keys", mixed.Refusal!.Code);

        var badRange = reg.RegisterAffixes(new[]
        {
            new TechniqueAffixDef("affix.bad_range", "cultivation.affix.bad", "suffix", null, null, null, null,
                new[] { new TechniqueAffixTier(0, Effect("yield", 0.9, 1.1)) }),
        });
        Assert.False(badRange.Ok);
        Assert.Equal("affix_bad_effect_range", badRange.Refusal!.Code);

        var badOrder = reg.RegisterAffixes(new[]
        {
            new TechniqueAffixDef("affix.bad_order", "cultivation.affix.bad", "prefix", null, null, null, null,
                new[]
                {
                    new TechniqueAffixTier(9, Effect("yield", 1.05, 1.1)),
                    new TechniqueAffixTier(0, Effect("yield", 1.05, 1.1)),
                }),
        });
        Assert.False(badOrder.Ok);
        Assert.Equal("affix_bad_tier_order", badOrder.Refusal!.Code);
        Assert.Null(reg.Affix("affix.bad_range"));
    }

    [Fact]
    public void Affix_tier_eligible_set_and_deterministic_inscription_resolve_into_effects()
    {
        var reg = new TechniqueRegistry();
        Assert.True(reg.RegisterCatalog(CultivationTechniquePack.Techniques()).Ok);
        Assert.True(reg.RegisterAffixes(CultivationTechniquePack.Affixes()).Ok);

        var breathing = reg.Get("technique.qi.breathing_flow")!;
        var tier0 = CultivationTechniques.AffixTierFor(reg.Affix("affix.potency")!, 0)!;
        Assert.Equal(0, tier0.MinRealmOrder);
        var tierLate = CultivationTechniques.AffixTierFor(reg.Affix("affix.potency")!, 20)!;
        Assert.Equal(18, tierLate.MinRealmOrder);

        // Earth technique: the only eligible earth suffix is stoneguard.
        var prefixes = reg.EligibleAffixes(breathing, "prefix");
        var suffixes = reg.EligibleAffixes(breathing, "suffix");
        Assert.NotEmpty(prefixes);
        Assert.Equal(new[] { "affix.stoneguard" }, suffixes.Select(s => s.Id).ToArray());

        var inscription = CultivationTechniques.RollTechniqueAffixes("carrier", "cultivation.qi", breathing, reg);
        Assert.Equal(2, inscription.AffixIds.Count);
        var slots = inscription.AffixIds.Select(id => reg.Affix(id)!.Slot).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "prefix", "suffix" }, slots);
        Assert.Contains("affix.stoneguard", inscription.AffixIds);
        foreach (var affixId in inscription.AffixIds)
        {
            var affix = reg.Affix(affixId)!;
            var tier = CultivationTechniques.AffixTierFor(affix, 0)!;
            var rolled = inscription.Rolls[affixId][tier.Effect.Key];
            Assert.InRange(rolled, tier.Effect.Min, tier.Effect.Max);
        }
        var again = CultivationTechniques.RollTechniqueAffixes("carrier", "cultivation.qi", breathing, reg);
        Assert.Equal(inscription.AffixIds, again.AffixIds);
        Assert.Equal(
            inscription.Rolls.OrderBy(k => k.Key).Select(k => k.Value.OrderBy(v => v.Key).Select(v => v.Value)),
            again.Rolls.OrderBy(k => k.Key).Select(k => k.Value.OrderBy(v => v.Key).Select(v => v.Value)));

        // Affix lines multiply into the shared effect resolver.
        var rolls = new Dictionary<string, double> { ["yield"] = 1.2, ["stock"] = 0.9 };
        var affixes = inscription.AffixIds.Select(id => new ResolvedAffix(reg.Affix(id)!, inscription.Rolls[id])).ToArray();
        var withAffix = CultivationTechniques.ResolveTechniqueEffects(breathing, rolls, "earth", affixes);
        var withoutAffix = CultivationTechniques.ResolveTechniqueEffects(breathing, rolls, "earth");
        Assert.True(withAffix["yield"] > withoutAffix["yield"]);
    }

    [Fact]
    public void Element_resonance_boosts_effects_ten_percent_and_discounts_five()
    {
        var tech = Tech("technique.qi.breathing_reservoir"); // earth, yield boost + stock discount
        var rolls = new Dictionary<string, double> { ["yield"] = 1.1, ["stock"] = 0.9 };
        var plain = CultivationTechniques.ResolveTechniqueEffects(tech, rolls, "fire");
        var resonant = CultivationTechniques.ResolveTechniqueEffects(tech, rolls, "earth");
        Assert.Equal(1.1, plain["yield"]);
        Assert.Equal(1.21, resonant["yield"], 3);
        Assert.Equal(0.9, plain["stock"]);
        Assert.Equal(0.855, resonant["stock"], 3);
        Assert.True(CultivationTechniques.IsElementResonant(tech, "earth"));
        Assert.False(CultivationTechniques.IsElementResonant(tech, "fire"));
    }

    [Fact]
    public void Internal_slot_capacity_grows_by_realm_order_tier()
    {
        Assert.Equal(1, CultivationTechniques.InternalSlotCapacity(0));
        Assert.Equal(1, CultivationTechniques.InternalSlotCapacity(8));
        Assert.Equal(2, CultivationTechniques.InternalSlotCapacity(9));
        Assert.Equal(2, CultivationTechniques.InternalSlotCapacity(17));
        Assert.Equal(3, CultivationTechniques.InternalSlotCapacity(18));
        Assert.Equal(3, CultivationTechniques.InternalSlotCapacity(23));
        Assert.Equal(4, CultivationTechniques.InternalSlotCapacity(24));
    }

    [Fact]
    public void Generator_rebuilds_the_embedded_catalog_exactly()
    {
        static string Sig(TechniqueDef t) => string.Join("|", new[]
        {
            t.Id, t.TrackId, t.LabelKey, t.Category, t.Slot ?? "", t.EnhancesRef ?? "", t.MinRealmOrder.ToString(),
            string.Join(";", t.Effects.Select(e => $"{e.Key}:{e.Min:R}:{e.Max:R}")),
            string.Join(";", (t.Requirements ?? Array.Empty<TechniqueRequirement>())
                .Select(r => $"{r.Kind}:{r.ChannelId}:{r.Min:R}:{r.Tag}:{r.Element}:{r.ItemId}:{r.TerrainTag}:{r.Band}:{r.SiteTag}")),
            t.TrendId ?? "", t.TrendChannelId ?? "", t.Family ?? "",
            t.SwitchCostPct?.ToString("R") ?? "", t.BankLossPct?.ToString("R") ?? "",
            t.LearnCostLabour?.ToString("R") ?? "", t.Element ?? "",
            string.Join(";", (t.Drawbacks ?? Array.Empty<TechniqueEffectDef>()).Select(e => $"{e.Key}:{e.Min:R}:{e.Max:R}")),
        });
        var embedded = CultivationTechniquePack.Techniques();
        var generated = CultivationTechniquePack.GenerateQiTechniques();
        Assert.Equal(220, embedded.Count);
        Assert.Equal(embedded.Count, generated.Count);
        Assert.Equal(
            embedded.Select(Sig).ToArray(),
            generated.Select(Sig).ToArray());
    }

    [Fact]
    public void Site_tag_prefers_prefixed_key_and_falls_back_to_bare_key_like_js_nullish()
    {
        var def = new TechniqueDef(
            "technique.qi.site_probe", "cultivation.qi", "test.site", "internal", 0,
            new[] { Effect("yield", 1.1, 1.2) },
            Requirements: new[] { new TechniqueRequirement("environment", SiteTag: "spirit_spring") });
        RequirementState Eval(IReadOnlyDictionary<string, double> siteTags) =>
            CultivationTechniques.EvaluateTechniqueRequirements(def, new RequirementContext(
                new Dictionary<string, double>(), new Dictionary<string, double>(),
                Standing: new StandingContext(SiteTags: siteTags)));

        Assert.True(Eval(new Dictionary<string, double> { ["site:spirit_spring"] = 1 }).EnvironmentMet);
        Assert.True(Eval(new Dictionary<string, double> { ["spirit_spring"] = 1 }).EnvironmentMet);
        // Present prefixed zero blocks the bare-key fallback (JS `??` only falls on absent).
        Assert.False(Eval(new Dictionary<string, double>
        {
            ["site:spirit_spring"] = 0,
            ["spirit_spring"] = 1,
        }).EnvironmentMet);
    }

    [Fact]
    public void Resolve_effect_value_falls_back_to_midpoint_for_legacy_saves()
    {
        var tech = Tech("technique.qi.breathing_flow");
        var effect = tech.Effects.First(e => e.Key == "yield");
        Assert.Equal((effect.Min + effect.Max) / 2, CultivationTechniques.ResolveEffectValue(tech, null, "yield"));
        Assert.Equal(1.25, CultivationTechniques.ResolveEffectValue(tech, new Dictionary<string, double> { ["yield"] = 1.25 }, "yield"));
        Assert.Equal(1, CultivationTechniques.ResolveEffectValue(tech, null, "unknown"));
    }
}
