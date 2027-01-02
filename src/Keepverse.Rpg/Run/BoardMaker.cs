namespace Keepverse.Rpg;

/// <summary>Draws the ground of a contract.</summary>
internal static class BoardMaker
{
    public static IReadOnlyList<GroundAt> Draw(RpgContent c, RunState run, string offer, IReadOnlyList<Foe> foes, OpeningEntry opening) => Draw(c, run.Draw("board", offer), foes, opening, c.Tuning.Board.Grounds);

    /// <param name="grounds">Two of these lie on it, beside stone.</param>
    public static IReadOnlyList<GroundAt> Draw(RpgContent c, RandomStream draw, IReadOnlyList<Foe> foes, OpeningEntry opening, IReadOnlyList<string> grounds)
    {
        var (t, field) = (c.Tuning.Board, Grid.Hexagon(c.Tuning.Board.Radius));
        for (var tries = 1; ; tries++)
        {
            var board = Once(c, draw, opening, grounds, withStone: tries <= t.Tries);
            if (tries <= t.Tries && !Connected(c, board, foes)) continue;
            if (opening.Cover is { } cover)
                foreach (var f in foes.Where(f => !c.Species[f.Species].Melee)) board[field.IndexOf(f.At)] = cover;
            return board.OrderBy(g => g.Key).Select(g => new GroundAt(field.Hexes[g.Key], g.Value)).ToArray();
        }
    }

    static Dictionary<int, string> Once(RpgContent c, RandomStream draw, OpeningEntry opening, IReadOnlyList<string> of, bool withStone)
    {
        var (t, starts, field) = (c.Tuning.Board, c.Tuning.Starts, Grid.Hexagon(c.Tuning.Board.Radius));
        var board = new Dictionary<int, string>();
        var kept = opening.Melee.Concat(opening.Ranged).Concat(starts.Leaders).Concat(starts.Stacks).ToHashSet();
        bool Free(Hex h, string ground) => field.IndexOf(h) is var i and >= 0 && !board.ContainsKey(i) && !kept.Contains(h)
            && (c.Grounds[ground].Grants is null || kept.All(k => k.DistanceTo(h) > 1));
        bool FreeTwice(Hex h, string ground) => Free(h, ground) && Free(-h, ground);
        void Twice(Hex h, string ground) => board[field.IndexOf(h)] = board[field.IndexOf(-h)] = ground;

        var grounds = draw.Pick(of, 2);
        if (withStone)
            for (var n = draw.Between(t.Stones); n > 0; n--)
                if (field.Hexes.Where(h => Math.Abs(h.Q) <= t.StoneWithin && FreeTwice(h, t.Stone)).ToArray() is { Length: > 0 } spots) Twice(draw.Pick(spots), t.Stone);

        foreach (var h in Patch(field, draw, draw.Between(t.First), h => h.Q <= 0 && FreeTwice(h, grounds[0]), _ => true)) Twice(h, grounds[0]);
        foreach (var h in Patch(field, draw, draw.Between(t.Second), h => Free(h, grounds[1]), h => Math.Abs(h.Q) <= t.SecondWithin)) board[field.IndexOf(h)] = grounds[1];
        return board;
    }

    /// <summary>A start hex, then random free neighbours until it is large enough or boxed in.</summary>
    static IReadOnlyList<Hex> Patch(Grid field, RandomStream draw, int size, Func<Hex, bool> free, Func<Hex, bool> start)
    {
        var patch = new List<Hex>();
        var next = field.Hexes.Where(h => free(h) && start(h)).ToArray();
        while (patch.Count < size && next.Length > 0)
        {
            patch.Add(draw.Pick(next));
            next = field.Hexes.Where(h => free(h) && !patch.Contains(h) && patch.Any(p => p.DistanceTo(h) == 1)).ToArray();
        }
        return patch;
    }

    internal static bool Connected(RpgContent c, Dictionary<int, string> board, IReadOnlyList<Foe> foes)
    {
        var field = Grid.Hexagon(c.Tuning.Board.Radius);
        var seen = new HashSet<Hex> { c.Tuning.Starts.Hero };
        var queue = new Queue<Hex>(seen);
        while (queue.TryDequeue(out var h))
            foreach (var n in Hex.Directions.Select(d => h + d))
                if (field.IndexOf(n) is var i and >= 0 && !(board.TryGetValue(i, out var g) && c.Grounds[g].BlocksMove) && seen.Add(n)) queue.Enqueue(n);
        return foes.All(f => seen.Contains(f.At));
    }
}
