namespace Keepverse.Rpg;

/// <summary>A legion of wild creatures as it goes into a fight.</summary>
/// <param name="Fortune">The trait one of them came by, which makes that one unique.</param>
public sealed record Herd(string Id, string Species, int Level, int Bodies, string? Fortune);

/// <summary>Draws wild legions and the fights with them. How many there are comes from the strength of the place, never
/// from the legion that comes.</summary>
internal static class WildMaker
{
    /// <summary>Body points of a place of this strength and level.</summary>
    static decimal Budget(RpgContent c, OfferRule rule, int level) => (c.Tuning.Wild, rule.Wild) is var (t, w)
        ? t.Budget + t.BudgetPerLevel * (level - 1) + c.Tuning.StartWorth * w.Share / 100 + (level >= rule.EliteFrom ? w.Budget + w.BudgetPerLevel * (level - 1) : 0) : 0;

    /// <summary>How many of a species there are where it is that strong, and of what level, for a hero of this one. Who comes
    /// with that hero is not asked.</summary>
    public static (int Level, int Bodies) Census(RpgContent c, SpeciesEntry species, OfferRule rule, int hero, RandomStream draw)
    {
        var level = Math.Max(1, hero + rule.Levels);
        return (level, Math.Clamp((int)(Budget(c, rule, level) * rule.Wild.Worth * (100 + draw.Between((-25, 25))) / 10000 / species.Cost), species.Wild!.Least, species.Wild.Most));
    }

    /// <summary>What an ordinary wild legion of this level is worth. All of it pays what a contract does, and a part of it a part:
    /// few pay little, whatever their strength is called.</summary>
    public static decimal Plain(RpgContent c, int level) => c.Tuning.Offers.OrderBy(o => Math.Abs(o.Levels)).First() is var rule ? Budget(c, rule, level) * rule.Wild.Worth / 100 : 1;

    /// <summary>A fight with wild legions on some ground, the one that was met first. One count becomes several stacks: the weaker of
    /// the two comes from fewer sides.</summary>
    public static Fight Make(RpgContent c, RandomStream draw, IReadOnlyList<(Herd Herd, int Most)> herds, OpeningEntry opening, Func<IReadOnlyList<Foe>, IReadOnlyList<GroundAt>> ground, int nearer = 0)
    {
        var foes = Array.Empty<Foe>();
        foreach (var (herd, most) in herds)
        {
            Hex[] Free(IEnumerable<Hex> of) => of.Where(h => foes.All(f => f.At != h)).ToArray();
            var (places, many) = (Free(opening.StartsOf(c.Species[herd.Species])), herd.Fortune is null ? herd.Bodies : herd.Bodies - 1);
            if (places.Length == 0) places = Free(opening.Melee.Concat(opening.Ranged));
            var stacks = Math.Min(Math.Min(most, many), places.Length);
            var starts = draw.Pick(places, stacks);
            foes = foes.Concat(Enumerable.Range(0, stacks).Select(i => new Foe(herd.Species, many / stacks + (i < many % stacks ? 1 : 0), false, null, starts[i]))).ToArray();
            // The one that is not like them stands behind them.
            if (herd.Fortune is { } trait) foes = foes.Append(new Foe(herd.Species, 1, true, NameOf(c, herd.Id), draw.Pick(Free(opening.Melee.Concat(opening.Ranged).Except(places))), Trait: trait)).ToArray();
        }
        // Whoever crept up on them stands closer when it begins.
        var hero = c.Tuning.Starts.Hero;
        for (var step = 0; step < nearer; step++)
            for (var i = 0; i < foes.Length; i++)
                if (Hex.Directions.Select(d => foes[i].At + d).Where(h => h.DistanceTo(hero) is >= 3 and var far && far < foes[i].At.DistanceTo(hero) && foes.All(f => f.At != h)).OrderBy(h => h.DistanceTo(hero)).Cast<Hex?>().FirstOrDefault() is { } there)
                    foes[i] = foes[i] with { At = there };
        var board = ground(foes);
        Scatter(c, draw, foes, board);
        return new("", "", herds[0].Herd.Level, c.Tuning.Board.Radius, foes, null, Array.Empty<string>(), board, opening.Id, herds[0].Herd.Id);
    }

    /// <summary>What people call the one in a legion that is not like the others. It is always the same one.</summary>
    public static string NameOf(RpgContent c, string legion) => RandomStream.Of(0, $"name/{legion}").Pick(c.Tuning.WildNames);

    /// <summary>What a fight with wild creatures brings the run: parts, and what it taught.</summary>
    public static (RunState Run, IReadOnlyDictionary<string, int> Parts) Paid(RpgContent c, RunState run, FightStory story)
    {
        var (parts, (after, lessons)) = (PartsOf(c, story.Fallen), Learning.Shared(c, run, run.Live!, story));
        return (after.Carrying(parts) with { Battle = null, Live = null, News = News.Of(c, run, after, story.Won, lessons) }, parts);
    }

    /// <summary>The one of them with a name did not come back.</summary>
    public static bool Felled(Remains r) => r.Side == Side.Enemy && r.Unique && r.Bodies == 0;

    /// <summary>Creatures keep no ranks: each stands on its place or one step from it, never nearer to the player than that.</summary>
    static void Scatter(RpgContent c, RandomStream draw, Foe[] foes, IReadOnlyList<GroundAt> board)
    {
        var (field, hero) = (Grid.Hexagon(c.Tuning.Board.Radius), c.Tuning.Starts.Hero);
        var taken = board.Where(g => c.Grounds[g.Ground].BlocksMove).Select(g => g.At).Concat(foes.Select(f => f.At)).ToHashSet();
        for (var i = 0; i < foes.Length; i++)
        {
            var from = foes[i].At;
            var to = draw.Pick(Hex.Directions.Select(d => from + d).Where(h => field.IndexOf(h) >= 0 && h.DistanceTo(hero) >= from.DistanceTo(hero) && !taken.Contains(h)).Prepend(from).ToArray());
            taken.Add(to);
            foes[i] = foes[i] with { At = to };
        }
    }

    /// <summary>What the fallen of one species give: each body its units of every part its last blow did not spoil.</summary>
    public static IReadOnlyDictionary<string, int> PartsOf(RpgContent c, IEnumerable<Fallen> fallen) => fallen.Where(f => f.Side == Side.Enemy)
        .SelectMany(f => c.Goods.All.Select(g => (g.Id, N: g.LeftBy(f))).Where(g => g.N > 0))
        .GroupBy(g => g.Id).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(x => x.N), StringComparer.Ordinal);
}
