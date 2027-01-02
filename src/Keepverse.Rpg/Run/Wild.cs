namespace Keepverse.Rpg;

/// <summary>A legion of wild creatures that is somewhere now. It is what is left of it after every fight.</summary>
/// <param name="Strength">The word that set its count when it was drawn: an id of tuning's offers.</param>
/// <param name="Met">How often it was fought and lived.</param>
/// <param name="Full">How many it was at first, and will be again if it is left alone.</param>
/// <param name="Fortune">The trait one of them came by, which makes that one unique.</param>
public sealed record Herd(string Id, string Species, string Strength, int Level, int Bodies, int Met, int Full, string? Fortune = null);

/// <summary>The wild legions a run knows of.</summary>
public sealed record Wild(IReadOnlyList<Herd> Herds, int Drawn)
{
    public static readonly Wild Nobody = new(Array.Empty<Herd>(), 0);
}

/// <summary>Draws wild legions and the fights with them. How many there are comes from the strength of the place, never
/// from the legion that comes. Until there is a land to stand on, the words of the contract board are the places.</summary>
internal static class WildMaker
{
    /// <summary>So many levels behind, a legion no longer is what its word promises, and moves on. One that has met the player
    /// stays around a little longer.</summary>
    static int Outgrown(Herd h) => h.Met == 0 ? 1 : 2;

    /// <summary>One legion for every strength; those who are still out there stay as they are.</summary>
    public static Wild Filled(RpgContent c, RunState run, Wild wild)
    {
        var (herds, drawn) = (wild.Herds.Where(h => c.Tuning.Offers.FirstOrDefault(o => o.Id == h.Strength) is { } o && h.Level + Outgrown(h) > run.Hero.Level(c) + o.Levels).ToList(), wild.Drawn);
        foreach (var rule in c.Tuning.Offers.Where(o => herds.All(h => h.Strength != o.Id)))
        {
            var draw = RandomStream.Of(run.Seed, FormattableString.Invariant($"wild/{++drawn}"));
            var species = draw.Pick(c.Species.All.Where(s => s.Wild is not null).ToArray());
            var (level, bodies) = Census(c, species, rule, run.Hero.Level(c), draw);
            herds.Add(new($"herd-{drawn}", species.Id, rule.Id, level, bodies, 0, bodies));
        }
        return new(c.Tuning.Offers.Select(o => herds.First(h => h.Strength == o.Id)).ToArray(), drawn);
    }

    /// <summary>How many of a species there are where it is that strong, and of what level, for a hero of this one. Who comes
    /// with that hero is not asked.</summary>
    public static (int Level, int Bodies) Census(RpgContent c, SpeciesEntry species, OfferRule rule, int hero, RandomStream draw)
    {
        var level = Math.Max(1, hero + rule.Levels);
        return (level, Math.Max(species.Wild!.Least, (int)(OfferMaker.Budget(c, rule, level) * rule.Wild.Worth * (100 + draw.Between((-15, 15))) / 10000 / species.Cost)));
    }

    /// <summary>What an ordinary wild legion of this level is worth. All of it pays what a contract does, and a part of it a part:
    /// few pay little, whatever their strength is called.</summary>
    public static decimal Plain(RpgContent c, int level) => c.Tuning.Offers.OrderBy(o => Math.Abs(o.Levels)).First() is var rule ? OfferMaker.Budget(c, rule, level) * rule.Wild.Worth / 100 : 1;

    /// <summary>Time has passed elsewhere, as much as one fight takes: those who lost some have young.</summary>
    public static Wild Bred(Wild wild, string? except) => wild with { Herds = wild.Herds.Select(h => h.Id == except || h.Bodies >= h.Full ? h : h with { Bodies = Math.Min(h.Full, h.Bodies + Math.Max(1, h.Full / 5)) }).ToArray() };

    /// <summary>The fight with one of them, on ground like theirs. The same legion is always found on the same ground.</summary>
    public static Fight Meet(RpgContent c, RunState run, Herd herd)
    {
        var (species, rule) = (c.Species[herd.Species], c.Tuning.Offers.First(o => o.Id == herd.Strength));
        var draw = RandomStream.Of(run.Seed, FormattableString.Invariant($"meet/{herd.Id}/{herd.Met}"));
        var opening = draw.Pick(c.Openings.All.Where(o => o.From <= herd.Level).ToArray());
        return Make(c, draw, herd, rule.Wild.Stacks, opening, foes => BoardMaker.Draw(c, draw, foes, opening, species.Wild!.Grounds)) with
        { From = CompendiumPart.Name, Title = FormattableString.Invariant($"{species.Name} {draw.Pick(c.Words.TitleSecond)}") };
    }

    /// <summary>A fight with a wild legion on some ground. One count becomes several stacks: the weaker of the two comes from fewer sides.</summary>
    public static Fight Make(RpgContent c, RandomStream draw, Herd herd, int most, OpeningEntry opening, Func<IReadOnlyList<Foe>, IReadOnlyList<GroundAt>> ground)
    {
        var (places, many) = (opening.StartsOf(c.Species[herd.Species]), herd.Fortune is null ? herd.Bodies : herd.Bodies - 1);
        var stacks = Math.Min(Math.Min(most, many), places.Count);
        var starts = draw.Pick(places, stacks);
        var foes = Enumerable.Range(0, stacks).Select(i => new Foe(herd.Species, many / stacks + (i < many % stacks ? 1 : 0), false, null, starts[i])).ToArray();
        // The one that is not like them stands behind them.
        if (herd.Fortune is { } trait) foes = foes.Append(new Foe(herd.Species, 1, true, NameOf(c, herd.Id), draw.Pick(opening.Melee.Concat(opening.Ranged).Except(places).ToArray()), Trait: trait)).ToArray();
        var board = ground(foes);
        Scatter(c, draw, foes, board);
        return new("", "", herd.Level, c.Tuning.Board.Radius, foes, null, Array.Empty<string>(), board, opening.Id, herd.Id);
    }

    /// <summary>What people call the one in a legion that is not like the others. It is always the same one.</summary>
    public static string NameOf(RpgContent c, string legion) => RandomStream.Of(0, $"name/{legion}").Pick(c.Tuning.WildNames);

    /// <summary>What a fight with wild creatures brings the run: parts, and experience by the worth of those who fell.</summary>
    public static (RunState Run, IReadOnlyDictionary<string, int> Parts) Paid(RpgContent c, RunState run, FightStory story)
    {
        var (parts, t, level) = (PartsOf(c, story.Fallen), c.Tuning.Contract, story.Fight.Level);
        var worth = (story.Fallen.Where(f => f.Side == Side.Enemy).Sum(f => c.Species[f.Species].Cost) + story.Remains.Count(Felled) * c.Tuning.EliteCost) / Plain(c, level);
        var xp = Rounding.HalfUp((t.Xp + t.XpPerLevel * level) * worth);
        var after = Rpg.Run.Earned(run.Carrying(parts), run.Live!, xp) with { Battle = null, Live = null };
        return (after with { News = new News(story.Won, xp, after.Hero.Level(c) > run.Hero.Level(c)) }, parts);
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

    /// <summary>What the fallen of one species give: each body one unit of every part its last blow did not spoil.</summary>
    public static IReadOnlyDictionary<string, int> PartsOf(RpgContent c, IEnumerable<Fallen> fallen) => fallen.Where(f => f.Side == Side.Enemy)
        .SelectMany(f => c.Goods.All.Where(g => g.LeftBy(f)))
        .GroupBy(g => g.Id).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
}
