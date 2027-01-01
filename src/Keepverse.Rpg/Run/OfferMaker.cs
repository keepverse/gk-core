namespace Keepverse.Rpg;

/// <summary>Draws the three contracts on the board at camp.</summary>
internal static class OfferMaker
{
    public static IReadOnlyList<Offer> Draw(RpgContent c, RunState run) => c.Tuning.Offers.Select(rule => Draw(c, run, rule)).ToArray();

    static Offer Draw(RpgContent c, RunState run, OfferRule rule)
    {
        var (t, level) = (c.Tuning.Contract, LevelOf(c, run, rule));
        var draw = RandomStream.Of(run.Seed, "contract", run.Contract, rule.Id);
        var elite = level >= t.EliteFrom && (rule.EliteSure || draw.Chance(t.EliteChance));
        var twists = Twists(c, rule, level, elite, draw);
        var foes = Roster(c, level, elite, draw);
        LateFoe? late = null;
        if (twists.Select(id => c.Twists[id].Late).FirstOrDefault(l => l is not null) is { } bell)
        {
            var unit = draw.Pick(c.Units.All.Where(u => !u.Champion && u.From <= level && u.Cost <= bell.Budget).ToArray());
            var spots = unit.Melee ? c.Tuning.Starts.Melee : c.Tuning.Starts.Ranged;
            var at = spots.FirstOrDefault(s => foes.All(f => f.At != s), spots[^1]);
            late = new LateFoe(bell.Round, new Foe(unit.Id, (int)(bell.Budget / unit.Cost), false, null, at));
        }
        var title = draw.Pick(c.Words.TitleFirst) + " " + draw.Pick(c.Words.TitleSecond);
        var promised = DropMaker.Make(c, run, draw.Pick(Enum.GetValues<GearSlot>()), level, rule.Least, $"i{run.Contract}-{rule.Id}", draw, Array.Empty<string>());
        var xp = (t.Xp + t.XpPerLevel * level) * (100 + t.XpPerTwist * twists.Count) / 100;
        return new Offer($"c{run.Contract}-{rule.Id}", rule.Name, level, title, foes, late, twists, BoardMaker.Draw(c, run, rule.Id, foes), promised, xp);
    }

    static int LevelOf(RpgContent c, RunState run, OfferRule rule)
    {
        var level = Math.Max(1, run.Level(c) + rule.Levels);
        return rule.Climbs && run.Level(c) >= c.Tuning.LevelCap ? Math.Max(level, run.Best + 1) : level;
    }

    static IReadOnlyList<string> Twists(RpgContent c, OfferRule rule, int level, bool elite, RandomStream draw)
    {
        var count = rule.Twists.Count(from => level >= from);
        var open = c.Twists.All.Where(t => elite || !t.Mirror).ToList();
        var twists = new List<TwistEntry>();
        if (count > 0 && rule.Mirrors && level >= c.Tuning.Contract.MirrorFrom) twists.AddRange(open.Where(t => t.Mirror).Take(1));
        twists.AddRange(draw.Pick(open.Except(twists).ToArray(), count - twists.Count));
        return twists.Select(t => t.Id).ToArray();
    }

    static IReadOnlyList<Foe> Roster(RpgContent c, int level, bool elite, RandomStream draw)
    {
        var t = c.Tuning.Contract;
        var open = c.Units.All.Where(u => !u.Champion && u.From <= level).ToArray();
        var count = t.Actors.Last(a => level >= a.From).Count;
        IReadOnlyList<UnitEntry> units;
        do units = draw.Pick(open, count);
        while (units.All(u => !u.Melee) || units.Count(u => u.Support) > 1);

        var budget = t.Budget + t.BudgetPerLevel * (level - 1);
        string? name = null;
        if (elite)
        {
            if (level >= t.ChampionFrom && draw.Chance(t.ChampionChance) && c.Units.All.Where(u => u.Champion && u.From <= level).ToArray() is { Length: > 0 } champions)
                units = units.Skip(1).Prepend(draw.Pick(champions)).ToArray();
            name = draw.Pick(c.Tuning.EliteNames);
            budget -= c.Tuning.EliteCost;
        }

        var bodies = units.Select(_ => 1).ToArray();
        var first = elite ? 1 : 0;
        budget -= units.Skip(first).Sum(u => u.Cost);
        for (var added = true; added;)
        {
            added = false;
            for (var i = first; i < units.Count; i++)
                if (bodies[i] < t.MaxBodies && units[i].Cost <= budget)
                {
                    bodies[i]++;
                    budget -= units[i].Cost;
                    added = true;
                }
        }

        var (melee, ranged) = (new Queue<Hex>(c.Tuning.Starts.Melee), new Queue<Hex>(c.Tuning.Starts.Ranged));
        return units.Select((u, i) => new Foe(u.Id, bodies[i], elite && i == 0, elite && i == 0 ? name : null, (u.Melee ? melee : ranged).Dequeue())).ToArray();
    }
}
