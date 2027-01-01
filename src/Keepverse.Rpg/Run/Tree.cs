namespace Keepverse.Rpg;

/// <summary>Which nodes can be opened. A link counts from both ends.</summary>
internal static class Tree
{
    public static bool Linked(RpgContent c, IReadOnlyList<string> owned, NodeEntry node) =>
        node.Links.Any(l => l == NodeEntry.Centre || owned.Contains(l)) || owned.Any(o => c.Nodes[o].Links.Contains(node.Id));

    public static bool Earned(IReadOnlyDictionary<string, int> scores, NodeEntry node) => node.Need.Scores.All(n => scores.GetValueOrDefault(n.Key) >= n.Value);
}
