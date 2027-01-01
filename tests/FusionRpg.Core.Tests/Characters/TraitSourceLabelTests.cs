using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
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
        var contributions = DerivedContributionBag.From(TestActors.Saved("a", "squad", TestActors.Hero("hero") with { TraitIds = new[] { "critical-hunter" } }).Actor.Resolved);
        var c = Assert.Single(contributions.ContributionsFor(DerivedStatChannels.CombatCritRateOmni), c => c.SourceId.StartsWith("trait:"));
        Assert.Equal(ContributionSourceIds.Trait("critical-hunter"), c.SourceId);
        Assert.Equal("trait:critical-hunter", c.SourceId);
        Assert.Equal(150, c.Value);
    }
}
