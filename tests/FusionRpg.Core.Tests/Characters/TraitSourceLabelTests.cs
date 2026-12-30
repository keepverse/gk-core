using FusionRpg.Core.Battle;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

/// <summary>AE-2.1 AC-2.1.3: battle's trait subsystem and the unified actor sheet reader use the
/// same GG-49 trait source id (`trait:{traitId}`).</summary>
public class TraitSourceLabelTests
{
    [Fact]
    public void Battle_trait_subsystem_mints_trait_source_id()
    {
        var hub = new ActorHub(StatSystemBootstrap.CreateDefault());
        hub.Register(new BattleTraitSubsystem(
            TraitAtomSource.Shipped(), _ => new[] { "critical-hunter" }));
        var ctx = new StatContextFactory().ForPlant(
            "actor", new EntityBaseline { Hp = 1, MaxHp = 1, Atk = 1 });

        var (_, contributions) = hub.ResolveDerivedWithContributions(ctx);
        var c = Assert.Single(contributions.ContributionsFor(DerivedStatChannels.CombatCritRateOmni));
        Assert.Equal(ContributionSourceIds.Trait("critical-hunter"), c.SourceId);
        Assert.Equal("trait:critical-hunter", c.SourceId);
        Assert.Equal(150, c.Value);
    }
}
