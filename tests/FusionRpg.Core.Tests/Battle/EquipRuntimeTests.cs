using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;

namespace FusionRpg.Core.Tests.Battle;

/// <summary>Worn items change the wearer in a fight.</summary>
public class EquipRuntimeTests
{
    static BattleActorSetup Wearing(params AtomRow[] atoms) =>
        TestActors.Geared("squad:0", "squad", 5, atoms.Select(a => new EquippedAtomInput("weapon", a.AtomId, a)).ToArray());

    static AtomRow DerivedAtom(string channel, int amount) => new()
    {
        AtomId = AtomRow.DeriveId("atom.equip-test", "", 1), KindId = "stat.derived",
        FamilyId = "atom.equip-test", Variant = "", Tier = 1, Name = "Equip Test",
        ParamsJson = $"{{\"channel\":\"{channel}\",\"op\":\"flat\",\"amount\":{amount}}}",
    };

    [Fact]
    public void An_equipped_item_changes_a_battle_number()
    {
        var geared = Wearing(DerivedAtom(DerivedStatChannels.CombatPowerFire, 30)).Actor;

        Assert.Equal(Wearing().Actor.Derived.Get(DerivedStatChannels.CombatPowerFire) + 30, geared.Derived.Get(DerivedStatChannels.CombatPowerFire));
        Assert.Contains("items", Wearing().Actor.Resolved.Nothing.Keys);
    }

    [Fact]
    public void Unequipping_removes_the_contribution()
    {
        var before = Wearing(DerivedAtom(DerivedStatChannels.CombatPowerFire, 30)).Actor.Derived;
        var after = Wearing().Actor.Derived;

        Assert.Equal(30, before.Get(DerivedStatChannels.CombatPowerFire) - after.Get(DerivedStatChannels.CombatPowerFire));
    }

    static AtomRow ValueSpecAtom(string channel) => new()
    {
        AtomId = AtomRow.DeriveId("atom.equip-valuespec", "", 1), KindId = "stat.derived",
        FamilyId = "atom.equip-valuespec", Variant = "", Tier = 1, Name = "Equip ValueSpec",
        ParamsJson = $"{{\"channel\":\"{channel}\",\"op\":\"flat\",\"amount\":{{\"externalRef\":\"patron.auraPowerMilli.fire\"}}}}",
    };

    [Fact]
    public void A_ValueSpec_amount_is_skipped_not_crashed_on_in_battle()
    {
        var geared = Wearing(ValueSpecAtom(DerivedStatChannels.CombatPowerFire), DerivedAtom(DerivedStatChannels.CombatPowerFire, 30)).Actor;

        // The unreadable line is refused by name and the readable one beside it still counts.
        Assert.Equal(Wearing().Actor.Derived.Get(DerivedStatChannels.CombatPowerFire) + 30, geared.Derived.Get(DerivedStatChannels.CombatPowerFire));
        Assert.Contains(geared.Resolved.Applied, c => c.Gives is Keepverse.Actor.Gift.Refused);
    }

    [Fact]
    public void Sim_runtime_opens_partially_and_the_spec_says_why()
    {
        // mechanism-wiring E5 (2026-09-06): SimEffectHost gained a real consumer -- ActorDerivedLookup's
        // contribution fold, reached via SimEffectHost/FoundationHarness.ContributeDerived. Opened
        // `Partial`, not `Full`, at first: the fold was a plain sum (ActorDerivedSnapshot.OverlayAdd)
        // that honoured Flat/Increased and not Replace/Flag (EffectOfflineKitTests.
        // The_four_derived_ops_decide_Full_versus_Partial). sim-hub-parity (T15, 2026-09-13) closed that
        // gap: the fold now routes through ActorHub, the SAME op-aware
        // fold every other runtime uses, so `gk-core/tools/CombatSim` (which drives FoundationHarness, not this
        // class) can now simulate ANY op an item authors, not just Flat/Increased. Method name kept
        // (renamed from "..._stays_None_..." once already; this is its second history note, not a
        // second rename) to avoid drifting two out-of-program doc references
        // (item-todo.md, spec-equip-runtime.md) that cite it by name.
        var kind = AtomKindRegistry.Get("stat.derived")!;
        Assert.Equal(RuntimeState.Full, kind.SupportIn(RuntimeId.Sim));
        Assert.Equal(RuntimeState.Full, kind.SupportIn(RuntimeId.Battle));
        Assert.Equal(RuntimeState.Full, kind.SupportIn(RuntimeId.Lawn));
    }
}
