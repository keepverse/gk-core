using FusionRpg.Core.Battle;
using FusionRpg.Core.PassiveTree.Catalog;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Derived;
using Keepverse.Actor;

namespace FusionRpg.Core.PassiveTree.Resolve;

/// <summary>One line of an open node, at the owner's power index. An increase in <c>stat.modify</c> is percent;
/// a <c>stat.derived</c> amount is in the channel's own unit. <paramref name="DerivedOp"/> is null on every
/// other kind.</summary>
public sealed record TreeLine(string Source, string KindId, string Channel, Op Op, DerivedModifierOp? DerivedOp, double Amount);

/// <summary>Turns owned nodes into lines: which nodes are live, and what each is worth at this power index.
/// Whether a line means anything to an actor is the tree contributor's decision.</summary>
public static class TreeAtomSource
{
    /// <param name="fMilli">The concentration multiplier, computed once over the actor's whole allocation. It
    /// scales every line of the tree and nothing else, and is never below 1000.</param>
    public static IReadOnlyList<TreeLine> LinesFor(
        LoadedTree tree, IReadOnlySet<string> ownedNodeIds, int tierReached, long thetaNode, PowerTuning powerTuning, long fMilli)
    {
        if (fMilli < 1000)
            throw new ArgumentOutOfRangeException(nameof(fMilli), fMilli, "the concentration multiplier is bounded below by 1000 per-mille");
        var ladder = new PowerLadder(powerTuning);
        return tree.Nodes
            .Where(n => n.Enabled && ownedNodeIds.Contains(n.NodeId) && n.Tier <= tierReached
                && ExclusionResolver.Resolve(tree, n, ownedNodeIds) is null)
            .SelectMany(n => n.Atoms.Select(a => Line(ContributionSourceIds.Tree(tree.Tree.TreeId, n.NodeId), a, ladder, thetaNode, fMilli / 1000.0)))
            .ToList();
    }

    /// <summary>True when the node changes at least one number of the actor.</summary>
    internal static bool HasReadableAtom(NodeRecord node) =>
        node.Atoms.Any(a => a.KindId == "stat.derived" ? DerivedOpOf(a.Op) is not null : a.KindId == "stat.modify" && BaseOf(a.ChannelId, 1) is not null);

    static TreeLine Line(string source, NodeAtom atom, PowerLadder ladder, long theta, double f)
    {
        var amount = atom.KMicro / 1_000_000.0 * f * atom.ScaleAxis switch
        {
            // Magnitudes read P(theta) and contests read theta. Mixing them up raises the number either way.
            ScaleAxis.PTheta => ladder.Value(checked((int)theta)),
            ScaleAxis.Theta => theta,
            ScaleAxis.FlatPermille => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(atom), atom.ScaleAxis, "unknown scaleAxis"),
        };
        var op = atom.Op switch { NodeAtomOp.Increased => Op.Increased, NodeAtomOp.More => Op.More, _ => Op.Flat };
        // The corpus prices every stat.modify line in points of its number, whatever the operation. An
        // increase worth N points of the reference number is N / reference, so it stays the same share at
        // every level instead of growing with the ladder twice.
        if (atom.KindId == "stat.modify" && op != Op.Flat)
            amount = atom.ScaleAxis == ScaleAxis.PTheta ? 100 * amount / (BaseOf(atom.ChannelId, (int)theta) ?? 1) : 100 * amount;
        return new TreeLine(source, atom.KindId, atom.ChannelId, op, atom.KindId == "stat.derived" ? DerivedOpOf(atom.Op) : null, amount);
    }

    static long? BaseOf(string channel, int theta) => channel switch
    {
        StatChannels.Atk => BattleRuleset.BaseAtk(theta),
        StatChannels.Defense => BattleRuleset.BaseDefense(theta),
        StatChannels.MaxHp => BattleRuleset.BaseHp(theta),
        _ => null,
    };

    static DerivedModifierOp? DerivedOpOf(NodeAtomOp op) => op switch
    {
        NodeAtomOp.Flat => DerivedModifierOp.Flat,
        NodeAtomOp.Increased => DerivedModifierOp.Increased,
        NodeAtomOp.Replace => DerivedModifierOp.Replace,
        NodeAtomOp.Flag => DerivedModifierOp.Flag,
        _ => null,
    };
}
