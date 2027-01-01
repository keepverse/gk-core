namespace Keepverse.Rpg;

/// <summary>Which nodes can be opened. A link counts from both ends.</summary>
internal static class Tree
{
    public static bool Linked(RpgContent c, IReadOnlyList<string> owned, NodeEntry node) =>
        node.Links.Any(l => l == NodeEntry.Centre || owned.Contains(l)) || owned.Any(o => c.Nodes[o].Links.Contains(node.Id));

    /// <summary>The nodes that stay open with these scores, in the order they were opened.</summary>
    public static IReadOnlyList<string> Standing(RpgContent c, IReadOnlyList<string> owned, IReadOnlyDictionary<string, int> scores)
    {
        var earned = owned.Where(id => Earned(scores, c.Nodes[id])).ToArray();
        var standing = new List<string>();
        for (var added = true; added;)
        {
            var next = earned.Where(id => !standing.Contains(id) && Linked(c, standing, c.Nodes[id])).ToArray();
            standing.AddRange(next);
            added = next.Length > 0;
        }
        return earned.Where(standing.Contains).ToArray();
    }

    /// <summary>The nodes of someone who opens one at a time along what it is best at, as far as its scores reach.</summary>
    public static IReadOnlyList<string> Grown(RpgContent c, IReadOnlyDictionary<string, int> scores, int count)
    {
        var owned = new List<string>();
        int Liking(NodeEntry n) => n.Arm is { } arm ? scores[arm] : n.Need.Scores.Keys.Select(s => scores.GetValueOrDefault(s)).DefaultIfEmpty(0).Min();
        while (owned.Count < count && c.Nodes.All.Where(n => !owned.Contains(n.Id) && Linked(c, owned, n) && Earned(scores, n)).MaxBy(Liking) is { } next) owned.Add(next.Id);
        return owned;
    }

    public static bool Earned(IReadOnlyDictionary<string, int> scores, NodeEntry node) => node.Need.Scores.All(n => scores.GetValueOrDefault(n.Key) >= n.Value);
}
