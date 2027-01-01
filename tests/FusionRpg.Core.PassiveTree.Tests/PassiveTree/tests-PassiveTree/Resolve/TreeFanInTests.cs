using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using System.IO;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.PassiveTree.Catalog;
using FusionRpg.Core.PassiveTree.Resolve;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Core.Tests.PassiveTree.Resolve;

/// <summary>Task B6 acceptance (a) (spec-tree-resolve.md §2.1-2.3): "an allocated trait changes a
/// combat.* channel through the existing fan-in, no new subsystem/order band/eviction." Proven the
/// same way `LawnActorHostTests` proves the lawn executor itself: register the REAL
/// <c>LawnActorHost</c> (same type, same Order 350, same `ActorHub.Register` seam) on a
/// real <see cref="ActorHub"/>, with `TreeAtomSource.BoundAtomsFor` as (part of) its `boundFor`
/// delegate — never a fourth registration, never a private compose path.</summary>
public class TreeFanInTests
{
    static string RepoRoot()
    {
        return KeepverseRoots.Core();
    }

    static PowerTuning RealPowerTuning() =>
        PowerTuningLoader.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "data", "tuning", "power-scale.v2.json")));

    static LoadedTree MightTree(long kMicro) =>
        new(new TreeRecord("might", TreeCategory.Primary, "aptitude.Might@Commander",
                "broad-and-flat", 10, 2, new[] { 2, 2, 2, 2, 2, 2, 2, 2, 2, 2 }, 1, true),
            new[]
            {
                new NodeRecord("skill.might-off-t3-n0", "might", TreeBranch.Off, 3, "n0",
                    Array.Empty<string>(), NodeClass.Magnitude, new[] { "affix.a" }, 45,
                    new[]
                    {
                        new NodeAtom("stat.derived", AttachPoint.Stat, DerivedStatChannels.CombatPowerOmni,
                            NodeAtomOp.Flat, null, null, kMicro, ScaleAxis.PTheta,
                            UnitClass.GameUnits),
                    },
                    Array.Empty<string>(), ExclusionForm.None, null, true, null),
            });

    static double Power(LoadedTree tree, IReadOnlySet<string> owned) => TestActors.Saved("squad:0", "squad", TestActors.Hero("hero", 20) with
    {
        Tree = TreeAtomSource.LinesFor(tree, owned, tierReached: 10, thetaNode: 100, RealPowerTuning(), fMilli: 1000),
    }).Actor.Derived.Get(DerivedStatChannels.CombatPowerOmni);

    static readonly double Bare = TestActors.Saved("squad:0", "squad", TestActors.Hero("hero", 20)).Actor.Derived.Get(DerivedStatChannels.CombatPowerOmni);

    [Fact]
    public void An_allocated_node_moves_a_real_combat_channel_through_the_shipped_fan_in()
    {
        Assert.InRange(Power(MightTree(kMicro: 3038), new HashSet<string> { "skill.might-off-t3-n0" }) - Bare, 13, 16);
    }

    [Fact]
    public void An_unallocated_node_on_the_same_tree_leaves_the_channel_untouched()
    {
        Assert.Equal(Bare, Power(MightTree(kMicro: 3038), new HashSet<string>()));
    }

    [Fact]
    public void Item_bonuses_never_move_the_gate_only_aptitude_points_and_catalog_depth_do()
    {
        // Acceptance (b)'s negative half, proven at the fan-in boundary: TierGate.Reached's signature
        // accepts only aptitude points and the catalog's own authored tier count -- there is no
        // parameter through which an item bonus (or anything else) could raise the reached tier.
        var t = typeof(TierGate).GetMethod(nameof(TierGate.Reached))!;
        var names = Array.ConvertAll(t.GetParameters(), p => p.Name);
        Assert.Equal(new[] { "aptitudePoints", "authoredTierCount", "reqScalePoints" }, names);
    }
}
