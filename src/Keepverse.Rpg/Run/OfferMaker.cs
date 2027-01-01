namespace Keepverse.Rpg;

/// <summary>Draws the three contracts on the board at camp.</summary>
internal static class OfferMaker
{
    /// <summary>A contract before anyone has a place on its field.</summary>
    sealed record Draft(OfferRule Rule, int Level, string Title, IReadOnlyList<Foe> Foes, LateFoe? Late, IReadOnlyList<string> Twists, Item Promised, int Xp);

    public static IReadOnlyList<Offer> Draw(RpgContent c, RunState run)
    {
        var drafts = new List<Draft>();
        foreach (var rule in c.Tuning.Offers)
            drafts.Add(Write(c, run, rule, drafts.SelectMany(d => d.Foes).Where(f => f.Elite).Select(f => f.Unit).ToArray()));
        return drafts.Zip(Openings(c, run, drafts), (d, o) => Place(c, run, d, o)).ToArray();
    }

    /// <param name="captains">Units that already lead a contract of this board.</param>
    static Draft Write(RpgContent c, RunState run, OfferRule rule, IReadOnlyList<string> captains)
    {
        var (t, level) = (c.Tuning.Contract, LevelOf(c, run, rule));
        var draw = RandomStream.Of(run.Seed, "contract", run.Contract, rule.Id);
        var elite = level >= t.EliteFrom && (rule.EliteSure || draw.Chance(t.EliteChance));
        var twists = Twists(c, rule, level, elite, draw);
        var foes = Roster(c, rule, level, elite, twists.Any(id => c.Twists[id].Mirror), captains, draw);
        LateFoe? late = null;
        if (twists.Select(id => c.Twists[id].Late).FirstOrDefault(l => l is not null) is { } bell)
        {
            var unit = draw.Pick(c.Units.All.Where(u => !u.Champion && u.From <= level && u.Cost <= bell.Budget).ToArray());
            late = new LateFoe(bell.Round, new Foe(unit.Id, (int)(bell.Budget / unit.Cost), false, null, default));
        }
        var title = draw.Pick(c.Words.TitleFirst) + " " + draw.Pick(c.Words.TitleSecond);
        var promised = DropMaker.Make(c, run, draw.Pick(Enum.GetValues<GearSlot>()), level, rule.Least, $"i{run.Contract}-{rule.Id}", draw, Array.Empty<string>());
        var xp = (t.Xp + t.XpPerLevel * level) * (100 + t.XpPerTwist * twists.Count) / 100;
        return new Draft(rule, level, title, foes, late, twists, promised, xp);
    }

    /// <summary>One opening for each contract: as different on one board as their levels allow, and never the same
    /// captain in the same way as on the board before.</summary>
    static IReadOnlyList<OpeningEntry> Openings(RpgContent c, RunState run, IReadOnlyList<Draft> drafts)
    {
        IEnumerable<OpeningEntry> Open(Draft d) => c.Openings.All.Where(o => o.From <= d.Level
            && !d.Foes.Any(f => f.Elite && run.Captains.Contains(new Captain(f.Unit, o.Id))));
        IEnumerable<IReadOnlyList<OpeningEntry>> ways = new[] { Array.Empty<OpeningEntry>() };
        foreach (var d in drafts) ways = ways.SelectMany(w => Open(d).Select(o => w.Append(o).ToArray())).ToArray();
        var most = ways.Max(w => w.Distinct().Count());
        return RandomStream.Of(run.Seed, "opening", run.Contract).Pick(ways.Where(w => w.Distinct().Count() == most).ToArray());
    }

    static Offer Place(RpgContent c, RunState run, Draft d, OpeningEntry opening)
    {
        var (melee, ranged) = (new Queue<Hex>(opening.Melee), new Queue<Hex>(opening.Ranged));
        Foe At(Foe f) => f with { At = (c.Units[f.Unit].Melee ? melee : ranged).Dequeue() };
        var foes = d.Foes.Select(At).ToArray();
        return new Offer($"c{run.Contract}-{d.Rule.Id}", d.Rule.Name, d.Level, d.Title, foes, d.Late is { } l ? l with { Foe = At(l.Foe) } : null, d.Twists,
            BoardMaker.Draw(c, run, d.Rule.Id, foes, opening), d.Promised, d.Xp, opening.Id);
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

    static IReadOnlyList<Foe> Roster(RpgContent c, OfferRule rule, int level, bool elite, bool mirror, IReadOnlyList<string> captains, RandomStream draw)
    {
        var t = c.Tuning.Contract;
        var open = c.Units.All.Where(u => !u.Champion && u.From <= level).ToArray();
        var count = t.Actors.Last(a => level >= a.From).Count;
        IReadOnlyList<UnitEntry> units;
        do units = draw.Pick(open, count);
        while (units.All(u => !u.Melee) || units.Count(u => u.Support) > 1);

        var budget = t.Budget + t.BudgetPerLevel * (level - 1) + (level >= t.EliteFrom ? rule.Budget : 0);
        string? name = null;
        if (elite)
        {
            units = units.OrderBy(u => captains.Contains(u.Id)).ToArray();
            if (level >= t.ChampionFrom && draw.Chance(t.ChampionChance) && c.Units.All.Where(u => u.Champion && u.From <= level && !captains.Contains(u.Id)).ToArray() is { Length: > 0 } champions)
                units = units.Skip(1).Prepend(draw.Pick(champions)).ToArray();
            name = draw.Pick(c.Tuning.EliteNames);
            budget -= c.Tuning.EliteCost + units[0].Cost + (mirror ? t.MirrorCost : 0);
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

        return units.Select((u, i) => new Foe(u.Id, bodies[i], elite && i == 0, elite && i == 0 ? name : null, default)).ToArray();
    }
}
