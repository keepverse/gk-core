using FusionRpg.Tests.Shared;
using FusionRpg.Core.Commanders;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;

namespace FusionRpg.Core.Tests.Stats.Derived;

/// <summary>species-progression module 6 (`species-layer-delivery`) step 6.2 — SpeciesGiver,
/// the registered `rpg.species-layer` seam, and its wiring through ActorHost.
/// Mirrors AptitudeSubsystemTests' own shape, adjusted for this subsystem's memo key (the
/// ProjectedLayerRow LIST REFERENCE, never an actor identity) — see the type's own doc comment.</summary>
public class SpeciesLayerSubsystemTests
{
    static readonly IReadOnlyList<ProjectedLayerRow> OneFixedRow = new[]
    {
        new ProjectedLayerRow("combat.power.omni", DerivedModifierOp.Flat, new LayerValue.Fixed(50.0), ContributionSourceIds.SpeciesBase("melon-pult")),
    };

    static IReadOnlyList<ProjectedLayerRow> OneLadderRow(long kMicro) => new[]
    {
        new ProjectedLayerRow("resource.max.qi", DerivedModifierOp.Flat, new LayerValue.LadderMicro(kMicro),
            ContributionSourceIds.SpeciesEmpire(EmpireId.Dave, "melon-pult", "Fortitude")),
    };

    static double Read(LawnActorHost host, string channel, StatSide side = StatSide.Plant) =>
        host.ResolveDerived(new StatContext { Side = side, EntityKey = "E1" }).Get(channel);

    [Fact]
    public void A_row_moves_its_channel_on_either_side()
    {
        var host = new TestLawnBoard { Layers = _ => OneFixedRow }.Host();

        Assert.Equal(50.0, Read(host, "combat.power.omni"));
        Assert.Equal(50.0, Read(host, "combat.power.omni", StatSide.Zombie));
        Assert.Equal(0, Read(new TestLawnBoard().Host(), "combat.power.omni"));
    }

    [Fact]
    public void A_ladder_row_follows_the_power_index_and_a_change_of_rows()
    {
        var index = 10;
        var rows = OneLadderRow(2_200_000);
        double Gift() => Read(new TestLawnBoard { Index = _ => index, Layers = _ => rows }.Host(), "resource.max.qi")
            - Read(new TestLawnBoard { Index = _ => index }.Host(), "resource.max.qi");

        var low = Gift();
        index = 1000;
        var high = Gift();
        Assert.True(high > low);
        rows = OneLadderRow(9_000_000);
        Assert.True(Gift() > high);
    }
}
