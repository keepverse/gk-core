using System.Linq;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using FusionRpg.Data;
using FusionRpg.Data.Tests;
using Xunit;

namespace FusionRpg.Server.Tests;

/// <summary>Q2 / AE-2B.3: active aura delivery is the one ActorHub bound-atom path — source
/// <c>aura:{id}</c>, same value on sheet and battle, side-wide Ally propagation for teammates in a
/// squad — with the old ActiveCommanderAura/BattleDerivedModifierLedger aura loop retired.</summary>
public class WebMatchAuraDeliveryTests : IDisposable
{
    readonly DataTestStore _testStore;
    readonly RpgStore _store;

    public WebMatchAuraDeliveryTests()
    {
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
    }

    public void Dispose() => _testStore.Dispose();

    string CreateActor(string side = "plant", int typeId = 1) =>
        _store.CreateUniqueActor(_store.GetCurrentPlayerId(), side, typeId).InstanceId;

    [Fact]
    public void Actor_with_no_active_aura_has_no_aura_atoms()
    {
        var actorId = CreateActor();
        Assert.Empty(ActorAuraContributions.BoundAtomsFor(_store, actorId));
    }

    [Fact]
    public void Active_aura_projects_aura_source_and_same_value_on_sheet_and_battle()
    {
        var actorId = CreateActor();
        var actor = _store.GetUniqueActor(actorId)!;
        var row = AuraContentCatalog.Resolve("Might");
        var before = ActorSheetProjection.ProjectSheet(_store, actor);
        var beforeOmni = before.Derived.Single(c => c.ChannelId == DerivedStatChannels.CombatPowerOmni).Value;
        var beforeOffense = before.Standing.Offense;

        Assert.True(_store.SaveUniqueActorAuraState(actorId, new[] { "Might" }).Ok);
        var attributes = _store.GetUniqueActorAttributes(actorId)!;
        var expected = AuraMagnitude.ComputeForAura(row, (int)actor.Level, attributes, AuraTuningHub.Tuning);
        Assert.True(expected > 0);

        var atoms = ActorAuraContributions.BoundAtomsFor(_store, actorId);
        var atom = Assert.Single(atoms);
        Assert.Equal(DerivedStatChannels.CombatPowerOmni, atom.Channel);
        Assert.Equal(ContributionSourceIds.Aura("Might"), atom.SourceId);
        Assert.Equal("aura:Might", atom.SourceId);
        Assert.Equal(expected, atom.Amount);

        var after = ActorSheetProjection.ProjectSheet(_store, actor);
        var afterOmni = after.Derived.Single(c => c.ChannelId == DerivedStatChannels.CombatPowerOmni);
        var contrib = Assert.Single(afterOmni.Contributions, c => c.SourceId == "aura:Might");
        Assert.Equal("Aura · Might", contrib.Label);
        Assert.Equal(expected, contrib.Value);
        Assert.True(afterOmni.Value > beforeOmni);
        Assert.True(after.Standing.Offense > beforeOffense);

        // Same bound atoms in the battle compose change the battle number by the same value.
        var bareSetup = new BattleActorSetup
        {
            Key = "squad:0", Side = "squad", SpeciesId = "aura-test", TypeId = 1, Level = (int)actor.Level,
            MaxHp = 100, Atk = 20, Defense = 5,
        };
        var buffedSetup = bareSetup with
        {
            HubInputs = new BattleHubInputs
            {
                BoundAtoms = EquippedBoundAtoms.DerivedFromStore(_store, actorId),
            },
        };
        var bare = BattleHubCompose.Compose(bareSetup);
        var buffed = BattleHubCompose.Compose(buffedSetup);
        Assert.Equal(bare.Get(DerivedStatChannels.CombatPowerOmni, 0) + expected,
            buffed.Get(DerivedStatChannels.CombatPowerOmni, 0), 6);
    }

    [Fact]
    public void SideWide_Ally_aura_reaches_teammate_atoms_but_never_its_own_duplicate()
    {
        var a = CreateActor();
        var b = CreateActor("zombie", 2);
        Assert.True(_store.SaveUniqueActorAuraState(a, new[] { "Might" }).Ok);
        Assert.True(_store.SaveUniqueActorAuraState(b, new[] { "Fortitude" }).Ok);

        // B (teammate) gets A's Ally aura; A gets B's; own aura arrives through DerivedFromStore.
        var allyForB = ActorAuraContributions.SideWideAllyAtomsFor(_store, b, new[] { a, b });
        Assert.Contains(allyForB, x => x.SourceId == "aura:Might");
        Assert.DoesNotContain(allyForB, x => x.SourceId == "aura:Fortitude");

        var allyForA = ActorAuraContributions.SideWideAllyAtomsFor(_store, a, new[] { a, b });
        Assert.Contains(allyForA, x => x.SourceId == "aura:Fortitude");
        Assert.DoesNotContain(allyForA, x => x.SourceId == "aura:Might");

        // Outside the same-side squad list, no propagation.
        Assert.Empty(ActorAuraContributions.SideWideAllyAtomsFor(_store, a, new[] { a }));
    }
}
