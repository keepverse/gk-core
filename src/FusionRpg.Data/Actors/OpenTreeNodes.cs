using System.Text.RegularExpressions;
using FusionRpg.Core.PassiveTree;
using FusionRpg.Core.PassiveTree.Catalog;
using FusionRpg.Core.PassiveTree.Resolve;
using FusionRpg.Core.PassiveTree.State;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Aptitudes;

namespace FusionRpg.Data;

/// <summary>The lines of every open node in a player's shared trees. They reach each actor of that player; the
/// lawn reads the same lines over HTTP.</summary>
public static class OpenTreeNodes
{
    static readonly Regex AptitudeGatePattern =
        new(@"^aptitude\.(?<id>[A-Za-z]+)@Commander$", RegexOptions.Compiled);

    public static IReadOnlyList<TreeLine> Of(RpgStore store, long playerId)
    {
        PassiveTreeTuning tuning;
        try { tuning = PassiveTreeTuningHub.Tuning; }
        catch (InvalidOperationException) { return Array.Empty<TreeLine>(); }

        var scopeKey = RpgStore.CommanderScopeKey(playerId);
        var sharedTreeIds = store.ListTreeCatalogTrees()
            .Where(t => t.Category != TreeCategory.Species)
            .Select(t => t.TreeId)
            .ToList();
        if (sharedTreeIds.Count == 0) return Array.Empty<TreeLine>();

        var trees = store.LoadTreeCatalog(sharedTreeIds);
        var classified = store.LoadAndClassifyTreeState(AllocationScope.Commander, scopeKey);
        var owned = TreeStateReconciler.LiveOnly(classified);
        var allocation = store.LoadAllocation(AllocationScope.Commander, scopeKey);

        var baseByTree = new Dictionary<string, long>(StringComparer.Ordinal);
        var stanceGroupByTree = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var tree in trees)
        {
            if (!TryParseAptitudeGate(tree.Tree.GateQuantity, out var aptitudeId)) continue;
            baseByTree[tree.Tree.TreeId] = allocation.PointsAt(AllocationScope.Commander, aptitudeId);
            stanceGroupByTree[tree.Tree.TreeId] = AptitudeCatalog.Get(aptitudeId).Posture.ToString();
        }

        var selfSpent = TreeNodeSet.SelfSpent(owned);
        var hNodesMilli = Concentration.HerfindahlMilli(selfSpent.Values.Select(s => s.NodeCount).ToList());
        var hSoulsMilli = Concentration.HerfindahlMilli(selfSpent.Values.Select(s => s.SoulLevels).ToList());
        var hMilli = Concentration.BlendMilli(hNodesMilli, hSoulsMilli, tuning.Concentration.WMilli);
        var focusMilli = Concentration.FmaxAppliedMilli(hMilli, tuning.Concentration.FmaxMilli);

        var theta = (long)PowerIndexComposer.ActorExplain(PowerTuningHub.Tuning,
            new ActorLadderSnapshot(checked((int)(store.GetRpgProgressionSummary(playerId)?.Player?.Level ?? 0)), RealmsAdvanced: 0, PvzRuns: 0)).Total;
        var powerTuning = PowerTuningHub.Tuning;
        var result = new List<TreeLine>();

        foreach (var tree in trees)
        {
            var gatePoints = CrossUnlock.Gate(tree.Tree.TreeId, baseByTree, stanceGroupByTree);
            var tierReached = TierGate.Reached(gatePoints, tree.Tree.Tiers, tuning.TierLadder.ReqScalePoints);
            var ownedInThisTree = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in tree.Nodes)
                if (owned.ContainsKey(node.NodeId))
                    ownedInThisTree.Add(node.NodeId);

            result.AddRange(TreeAtomSource.LinesFor(
                tree, ownedInThisTree, tierReached, theta, powerTuning, focusMilli));
        }

        return result;
    }

    static bool TryParseAptitudeGate(string gateQuantity, out string aptitudeId)
    {
        var match = AptitudeGatePattern.Match(gateQuantity ?? "");
        if (match.Success && AptitudeCatalog.IsAptitudeId(match.Groups["id"].Value))
        {
            aptitudeId = match.Groups["id"].Value;
            return true;
        }
        aptitudeId = "";
        return false;
    }
}
