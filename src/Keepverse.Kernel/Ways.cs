namespace Keepverse.Kernel;

/// <summary>The cheapest ways from one hex to every hex within a price. Whole numbers, and ties go to the lowest
/// number, so the same question always has the same answer.</summary>
public sealed class Ways
{
    readonly int[] _from;
    readonly int[] _cost;
    readonly int _start;

    Ways(int start, int count) => (_start, _from, _cost) = (start, new int[count], new int[count]);

    /// <param name="most">What may be spent in all.</param>
    /// <param name="cost">The price of entering a hex, at least 1; null where nobody enters.</param>
    /// <param name="ends">Hexes that can be entered but not left again.</param>
    public static Ways From(Grid grid, int start, int most, Func<int, int?> cost, Func<int, bool>? ends = null)
    {
        var w = new Ways(start, grid.Count);
        Array.Fill(w._cost, -1);
        w._cost[start] = 0;
        // Who was found first goes on first, even when a cheaper way to it was found later.
        var (found, waiting) = (new int[grid.Count], new List<int>?[most + 1]);
        waiting[0] = new List<int> { start };
        var count = 0;
        for (var spent = 0; spent <= most; spent++)
            foreach (var h in waiting[spent]?.Where(h => w._cost[h] == spent).OrderBy(h => found[h]).ToArray() ?? Array.Empty<int>())
            {
                if (h != start && ends?.Invoke(h) == true) continue;
                for (var d = 0; d < 6; d++)
                {
                    var next = grid.Neighbour(h, d);
                    if (next < 0 || cost(next) is not { } price) continue;
                    var all = spent + price;
                    if (all > most || (w._cost[next] >= 0 && w._cost[next] <= all)) continue;
                    if (w._cost[next] < 0) found[next] = ++count;
                    (w._cost[next], w._from[next]) = (all, h);
                    (waiting[all] ??= new List<int>()).Add(next);
                }
            }
        return w;
    }

    public bool Reaches(int hex) => _cost[hex] >= 0;

    /// <summary>-1 when it is out of reach.</summary>
    public int CostOf(int hex) => _cost[hex];

    /// <summary>The hexes entered on the way, the last included.</summary>
    public IReadOnlyList<int> To(int hex)
    {
        if (!Reaches(hex)) throw new ArgumentOutOfRangeException(nameof(hex), hex, "no way leads there");
        var steps = new List<int>();
        for (var h = hex; h != _start; h = _from[h]) steps.Add(h);
        steps.Reverse();
        return steps;
    }
}
