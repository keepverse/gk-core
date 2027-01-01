using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;

namespace FusionRpg.Core.Tests.Battle;

/// <summary>species-progression module 6 (`species-layer-delivery`) step 6.2 (SP6.7) — mirrors
/// `SpeciesTermReachesComposeTests`' own shape exactly (the 2b/`Aptitude` sibling proof), for 1a/1b
/// `ActorDefinition` instead.</summary>
public class SpeciesLayersReachComposeTests
{
    static readonly ProjectedLayerRow BaseRow = new(
        "resource.max.hp", DerivedModifierOp.Flat, new LayerValue.Fixed(500), "species-base:melon-pult");
    static readonly ProjectedLayerRow ModRow = new(
        "combat.power.omni", DerivedModifierOp.Flat, new LayerValue.Fixed(40), "species-player:melon-pult:fusion-pick");

    static GameActor Hero(int level, params ProjectedLayerRow[] layers) =>
        TestActors.Saved("squad:0", "squad", TestActors.Hero("hero", level) with { SpeciesLayers = layers }).Actor;

    [Fact]
    public void SpeciesLayers_reaching_the_compose_changes_what_it_composes()
    {
        var without = Hero(6).Derived;
        var with = Hero(6, BaseRow, ModRow).Derived;

        Assert.Equal(500.0, with.Get(DerivedStatChannels.ResourceMax("hp")) - without.Get(DerivedStatChannels.ResourceMax("hp")), 6);
        Assert.Equal(40.0, with.Get(DerivedStatChannels.CombatPowerOmni) - without.Get(DerivedStatChannels.CombatPowerOmni), 6);
    }

    [Fact]
    public void SpeciesLayers_composesAtTheSameThetaEveryOtherHubInputUses()
    {
        var row = new ProjectedLayerRow("resource.max.hp", DerivedModifierOp.Flat, new LayerValue.LadderMicro(2_200_000), "species-base:x");

        Assert.True(Hero(74, row).MaxHp > Hero(1, row).MaxHp);
    }

    [Fact]
    public void The_species_layer_rows_arrive_through_ActorHub_carrying_their_own_GG49_grammar_ids()
    {
        var bag = DerivedContributionBag.From(Hero(6, BaseRow, ModRow).Resolved);

        Assert.Contains("species-base:melon-pult", bag.ContributionsFor(DerivedStatChannels.ResourceMax("hp")).Select(c => c.SourceId));
        Assert.Contains("species-player:melon-pult:fusion-pick", bag.ContributionsFor(DerivedStatChannels.CombatPowerOmni).Select(c => c.SourceId));
    }
}
