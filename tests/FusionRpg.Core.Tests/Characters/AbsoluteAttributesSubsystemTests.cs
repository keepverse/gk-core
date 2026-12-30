using FusionRpg.Core.Characters;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

public class AbsoluteAttributesSubsystemTests
{
    static CharacterAttributeRules Rules() =>
        new(1, 1, 1, 12, 3, 20, 2, 20, 11, 220, 250);

    static CharacterAttributeState State(int score, string instanceId = "hero") => new()
    {
        InstanceId = instanceId,
        Scores = CharacterAttributeIds.All.ToDictionary(id => id, _ => score, StringComparer.Ordinal),
        UnspentPoints = 0,
        HpCurrent = 22,
        HpMax = 22,
        Revision = 1,
    };

    [Fact]
    public void Every_one_of_the_twelve_attributes_has_a_registered_channel_mapping()
    {
        var registry = DerivedStatRegistry.CreateDefault();
        Assert.Equal(12, AbsoluteAttributesSubsystem.ChannelMap.Count);
        foreach (var id in CharacterAttributeIds.All)
        {
            Assert.True(AbsoluteAttributesSubsystem.ChannelMap.ContainsKey(id), $"{id} missing from mapping");
            var channels = AbsoluteAttributesSubsystem.ChannelMap[id];
            Assert.NotEmpty(channels);
            foreach (var channel in channels)
                Assert.True(registry.TryResolveChannel(channel, out _), $"unregistered channel {channel} for {id}");
        }
    }

    [Fact]
    public void Subsystem_composes_absolute_scores_and_all_twelve_attributes_move_a_channel()
    {
        var rules = Rules();
        var state = State(score: 3);
        var hub = new ActorHub(StatSystemBootstrap.CreateDefault());
        hub.Register(new AbsoluteAttributesSubsystem(_ => state, _ => 4, rules));
        var ctx = new StatContextFactory().ForPlant("hero", new EntityBaseline { MaxHp = 22, Atk = 3 });
        var (snapshot, contributions) = hub.ResolveDerivedWithContributions(ctx);
        var contestLevel = AbsoluteAttributesSubsystem.ContestLevel(4);

        Assert.Equal(3, snapshot.Get(DerivedStatChannels.CombatPowerOmni, 0));
        Assert.Equal(3, snapshot.Get(DerivedStatChannels.CombatDefenseOmni, 0));
        Assert.Equal(rules.MaxHp(3), snapshot.Get(DerivedStatChannels.ResourceMax("hp"), 0));
        Assert.Equal(rules.AccuracyParity + rules.HitSlope * contestLevel + 3,
            snapshot.Get(DerivedStatChannels.CombatAccuracyOmni, 0));
        Assert.Equal(rules.HitSlope * contestLevel + 3,
            snapshot.Get(DerivedStatChannels.CombatDodgeOmni, 0));
        Assert.Equal(rules.HitSlope * contestLevel + 3,
            snapshot.Get(DerivedStatChannels.CombatCritRateOmni, 0));
        Assert.Equal(rules.HitSlope * contestLevel + rules.CritResistParity + 3,
            snapshot.Get(DerivedStatChannels.CombatCritResistOmni, 0));
        Assert.Equal(3, snapshot.Get(DerivedStatChannels.CombatBlockBreakOmni, 0));
        Assert.Equal(3, snapshot.Get(DerivedStatChannels.CombatShieldPenOmni, 0));
        Assert.Equal(3, snapshot.Get(DerivedStatChannels.CombatParryRateOmni, 0));
        Assert.Equal(3, snapshot.Get(DerivedStatChannels.CombatReflectDamageOmni, 0));
        Assert.Equal(3, snapshot.Get(DerivedStatChannels.ResourceMax("qi"), 0));

        foreach (var id in CharacterAttributeIds.All)
            Assert.Contains(contributions.ContributionsFor(DerivedStatChannels.CombatPowerOmni)
                .Concat(FindAnyChannelContribution(contributions, id)),
                c => c.SourceId == ContributionSourceIds.Attribute(id));
        Assert.Equal("Attribute · Might", ContributionSourceIds.FictionLabel(ContributionSourceIds.Attribute("Might")));
    }

    static IEnumerable<DerivedContribution> FindAnyChannelContribution(
        DerivedContributionBag bag, string attributeId)
    {
        var source = ContributionSourceIds.Attribute(attributeId);
        foreach (var channel in bag.Channels)
            foreach (var c in bag.ContributionsFor(channel))
                if (c.SourceId == source) yield return c;
    }
}
