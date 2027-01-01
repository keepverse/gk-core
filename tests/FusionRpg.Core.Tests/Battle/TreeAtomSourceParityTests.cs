using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using System.IO;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.PassiveTree.Catalog;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;
using FusionRpg.Core.PassiveTree.Resolve;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Core.Tests.Battle;

/// <summary>Task D6 — battle-ops-parity (T7) deleted the dead <c>Battle.TreeAtomSource.ModsFor</c>
/// adapter (zero production callers -- <c>ActorHost</c>, the only thing that could have
/// consumed a "third producer slot," was itself deleted in battle-hub-fuse T6). Tree contributions
/// reach battle the same way equip does now: <c>TreeAtomSource</c> already
/// returns <see cref="BoundDerivedAtom"/> -- the exact type <c>ActorDefinition</c>
/// wants -- so there is no adapter left to write; the lawn's own resolve feeds
/// <c>ActorHost</c> directly. This file now proves that capability, not a deleted
/// static's own arithmetic.</summary>
public class TreeAtomSourceParityTests
{
    static string RepoRoot()
    {
        return KeepverseRoots.Core();
    }

    static PowerTuning RealPowerTuning() =>
        PowerTuningLoader.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "data", "tuning", "power-scale.v2.json")));

    // FlatPermille is a straight kMicro/1e6 division with no P(Theta)/Theta scaling at all -- picking
    // a kMicro that is an exact multiple of 1,000,000 makes the lawn's own double Amount an EXACT
    // whole number, so the lawn<->battle double->long rounding step introduces no ambiguity and the
    // parity claim is a genuine equality, not a "close enough" one.
    static LoadedTree FlatTree(long kMicro, string channelId) =>
        new(new TreeRecord("might", TreeCategory.Primary, "aptitude.Might@Commander",
                "broad-and-flat", 10, 2, new[] { 2, 2, 2, 2, 2, 2, 2, 2, 2, 2 }, 1, true),
            new[]
            {
                new NodeRecord("skill.might-off-t3-n0", "might", TreeBranch.Off, 3, "n0",
                    Array.Empty<string>(), NodeClass.Magnitude, new[] { "affix.a" }, 45,
                    new[]
                    {
                        new NodeAtom("stat.derived", AttachPoint.Stat, channelId, NodeAtomOp.Flat,
                            null, null, kMicro, ScaleAxis.FlatPermille, UnitClass.PerMilleRatio),
                    },
                    Array.Empty<string>(), ExclusionForm.None, null, true, null),
            });

    static GameActor Hero(IReadOnlyList<TreeLine> tree) => TestActors.Saved("s1", "squad", TestActors.Hero("s1", 5) with { Tree = tree }).Actor;
    static double Power(IReadOnlyList<TreeLine> tree) => Hero(tree).Derived.Get(DerivedStatChannels.CombatPowerOmni);
    static readonly TreeLine[] NoTree = Array.Empty<TreeLine>();

    [Fact]
    public void Lawn_and_battle_hub_resolve_to_the_same_total_for_one_actor()
    {
        var tree = FlatTree(kMicro: 7_000_000, channelId: DerivedStatChannels.CombatPowerOmni);
        var lines = TreeAtomSource.LinesFor(tree, new HashSet<string> { "skill.might-off-t3-n0" }, tierReached: 10, thetaNode: 100, RealPowerTuning(), fMilli: 1000);

        Assert.Equal(7.0, lines.Sum(l => l.Amount));
        Assert.Equal(7.0, Power(lines) - Power(NoTree));
    }

    [Fact]
    public void Attribution_reaches_the_lawn_contribution_bag_unchanged_via_the_shared_fan_in()
    {
        var tree = FlatTree(kMicro: 3_000_000, channelId: DerivedStatChannels.CombatDefenseOmni);
        var lines = TreeAtomSource.LinesFor(tree, new HashSet<string> { "skill.might-off-t3-n0" }, tierReached: 10, thetaNode: 100, RealPowerTuning(), fMilli: 1000);

        var one = Assert.Single(DerivedContributionBag.From(Hero(lines).Resolved).ContributionsFor(DerivedStatChannels.CombatDefenseOmni), c => c.SourceId.StartsWith("tree."));
        Assert.Equal("tree.might.skill.might-off-t3-n0", one.SourceId); // one row per node
        Assert.Equal(3.0, one.Value);
    }

    [Fact]
    public void An_unowned_node_contributes_nothing_to_battle_hub()
    {
        var tree = FlatTree(kMicro: 5_000_000, channelId: DerivedStatChannels.CombatPowerOmni);
        var lines = TreeAtomSource.LinesFor(tree, new HashSet<string>(), tierReached: 10, thetaNode: 100, RealPowerTuning(), fMilli: 1000);

        Assert.Empty(lines);
        Assert.Equal("owns no open node", Hero(lines).Resolved.Nothing["tree"]);
    }

    /// <summary>Task D7, bullet 3: "`F` multiplies every tree-derived contribution... IN BOTH READ
    /// MODES." Battle no longer runs its own rounding step at all (the deleted
    /// <c>Battle.TreeAtomSource.ModsFor</c> used to be the one place that did) -- the lawn's own
    /// <c>BoundAtomsFor</c> amount reaches <c>ActorHost</c> exactly, F-scaled once.</summary>
    [Fact]
    public void F_reaches_battle_hub_the_same_way_it_reaches_the_lawn_amount()
    {
        var tree = FlatTree(kMicro: 5_000_000, channelId: DerivedStatChannels.CombatPowerOmni);
        IReadOnlyList<TreeLine> At(long f) => TreeAtomSource.LinesFor(tree, new HashSet<string> { "skill.might-off-t3-n0" }, 10, 100, RealPowerTuning(), fMilli: f);

        Assert.Equal(5.0, Power(At(1000)) - Power(NoTree));
        Assert.Equal(6.0, Power(At(1200)) - Power(NoTree), 9);
    }

    [Fact]
    public void A_stat_modify_node_reaches_the_number_a_fight_reads()
    {
        TreeLine Line(NodeAtomOp op, string channel) => TreeAtomSource.LinesFor(
            new LoadedTree(FlatTree(0, "x").Tree, new[]
            {
                FlatTree(0, "x").Nodes[0] with { Atoms = new[] { new NodeAtom("stat.modify", AttachPoint.Stat, channel, op, null, null, 2_000, ScaleAxis.PTheta, UnitClass.GameUnits) } },
            }), new HashSet<string> { "skill.might-off-t3-n0" }, 10, 20, RealPowerTuning(), 1000)[0];

        var flat = Line(NodeAtomOp.Flat, "atk");
        Assert.Equal(flat.Amount, Power(new[] { flat }) - Power(NoTree), 9);

        // The same line as an increase is its share of the level's attack, in percent.
        var increased = Line(NodeAtomOp.Increased, "atk");
        Assert.Equal(100 * flat.Amount / BattleRuleset.BaseAtk(20), increased.Amount, 9);
        Assert.Equal(Power(NoTree) * (1 + increased.Amount / 100), Power(new[] { increased }), 9);

        var refused = Hero(new[] { Line(NodeAtomOp.Flat, "zombieSpeed") }).Resolved.Applied.Select(c => c.Gives).OfType<Keepverse.Actor.Gift.Refused>();
        Assert.Equal("only the external PvZ board has this number", Assert.Single(refused).Because);
    }
}
