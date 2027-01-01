using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Scope;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;

namespace FusionRpg.Core.Tests.Battle;

public class EquipAtomSourceIdTests
{
    static DerivedContribution[] Fire(params EquippedAtomInput[] items) => DerivedContributionBag
        .From(TestActors.Geared("squad:0", "squad", 1, items).Actor.Resolved).ContributionsFor(DerivedStatChannels.CombatPowerFire).ToArray();

    [Fact]
    public void A_worn_line_names_its_slot_and_item()
    {
        var line = Assert.Single(Fire(new EquippedAtomInput("armament-primary", "item-stem", DerivedAtom("atom.equip-test", 200))));
        Assert.Equal(ContributionSourceIds.Equip("armament-primary", "item-stem"), line.SourceId);
        Assert.Equal(200, line.Value);
    }

    [Fact]
    public void A_socketed_insert_adds_its_own_line_under_its_own_name()
    {
        var lines = Fire(
            new EquippedAtomInput("armament-primary", "item-stem", DerivedAtom("atom.host-affix", 5)),
            new EquippedAtomInput("armament-primary", "item-stem", DerivedAtom("atom.insert-test", 45), SocketIndex: 1));

        Assert.Equal(50, lines.Sum(l => l.Value));
        Assert.Equal(45, Assert.Single(lines, l => l.SourceId == "insert:armament-primary:item-stem#1").Value);
    }

    [Fact]
    public void A_combination_adds_its_own_line_under_its_own_name()
    {
        var line = Assert.Single(Fire(new EquippedAtomInput("armament-primary", "item-stem", DerivedAtom("atom.combo-test", 40),
            ComboId: "combo.strain-might-offense", Circuit: 1)));
        Assert.Equal("combo:armament-primary:item-stem:combo.strain-might-offense#c1", line.SourceId);
    }

    static AtomRow DerivedAtom(string familyId, long amount) => new()
    {
        AtomId = AtomRow.DeriveId(familyId, "", 1),
        KindId = "stat.derived",
        FamilyId = familyId,
        Variant = "",
        Tier = 1,
        Name = familyId,
        ParamsJson = $"{{\"channel\":\"{DerivedStatChannels.CombatPowerFire}\",\"op\":\"flat\",\"amount\":{amount}}}",
    };
}
