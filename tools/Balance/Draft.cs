namespace Keepverse.Balance;

/// <summary>A hero as a player could have made them, with the troops they march with.</summary>
sealed record Draft(string Name, string Species, string Stack, int Level, IReadOnlyDictionary<string, int> Scores, IReadOnlyList<string> Nodes, IReadOnlyList<Item> Gear)
{
    /// <summary>This hero at camp, with no board yet.</summary>
    RunState AtCamp(RpgContent c, ulong seed = 1)
    {
        var xp = Levels.At(c, Level);
        return new RunState
        {
            Seed = seed, Won = 9, Best = Level,
            Stacks = new[] { new Stack("stack-1", Stack, c.StartBodies(Species, Stack)) { Xp = xp } },
            People = new[] { new Person(RunState.HeroId, Name, Species) { Xp = xp, Scores = Scores, Nodes = Nodes, Worn = Gear } },
        };
    }

    /// <summary>A run of this hero, with a board drawn from the seed.</summary>
    public RunState Run(RpgRules rules, ulong seed)
    {
        var spare = new Item("spare", rules.Content.Bases.All[0].Id, Rarity.Plain, 1, Array.Empty<string>());
        return new Run(rules).TakeDrop(AtCamp(rules.Content, seed) with { Spoils = new Spoils(new[] { spare }) }, "spare").Run;
    }

    Stats Stats(RpgRules rules) => rules.Stats(AtCamp(rules.Content).HeroBuild(rules));

    /// <summary>What shapes this hero, by the source each gift names: whatever a system adds is found here without being listed.
    /// A score counts as many times as it has points.</summary>
    public IReadOnlyDictionary<string, double> Parts(RpgRules rules)
    {
        var parts = Stats(rules).Actor.Applied.Select(a => a.Source).Distinct().ToDictionary(s => s, s => (double)Scores.GetValueOrDefault(s, 1));
        parts["with " + Stack] = 1;
        return parts;
    }

    /// <summary>Somebody at random, by the game's own commands, so that nobody impossible is made. They care for one to three
    /// attributes, and wear nothing that does nothing for them.</summary>
    public static Draft Random(RpgRules rules, int level, Random dice)
    {
        var (c, run) = (rules.Content, new Run(rules));
        T Pick<T>(IReadOnlyList<T> from) => from[dice.Next(from.Count)];
        // A tale may begin as anybody, but one worth more than a whole warband would drown what is measured.
        var species = Pick(c.Species.All.Where(s => s.Cost < c.Tuning.StartWorth).ToArray());
        var stack = Pick(c.Tuning.StartStacks);
        var loves = c.Attributes.All.Select(a => a.Id).OrderBy(_ => dice.Next()).Take(1 + dice.Next(3)).ToArray();
        var scores = c.Attributes.All.ToDictionary(a => a.Id, _ => 1);
        var hero = new Draft("somebody", species.Id, stack, level, scores, Array.Empty<string>(), Array.Empty<Item>()).AtCamp(c);
        while (hero.Hero.PointsLeft(c) > 0) hero = run.Raise(hero, Pick(loves)).Run;
        // Nodes are paid in goods; somebody who has come so far has opened about as many as people of the world have.
        hero = hero with { Goods = c.Goods.All.ToDictionary(g => g.Id, _ => 999) };
        var most = c.Tuning.NodesPerLevel * (level - 1);
        for (var tried = c.Nodes.All.OrderBy(_ => dice.Next()).ToList(); hero.Hero.Nodes.Count < most;)
        {
            // Links open more as more is open, so the same list is walked until nothing opens.
            var opened = false;
            foreach (var n in tried.ToArray())
                if (run.OpenNode(hero, n.Id) is { Refusal: null } step) { hero = step.Run; tried.Remove(n); opened = true; break; }
            if (!opened) break;
        }
        var draft = new Draft("somebody", species.Id, stack, level, hero.Hero.Scores, hero.Hero.Nodes, Array.Empty<Item>());
        var (drop, wrought) = (c.Tuning.Drop, Math.Min(90, c.Tuning.Drop.Wrought + c.Tuning.Drop.WroughtPerLevel * level));
        foreach (var slot in Enum.GetValues<GearSlot>().Where(s => s != GearSlot.Charm || level >= 3))
            for (var tries = 0; tries < 12; tries++)
            {
                var rarity = dice.Next(100) < 12 ? Rarity.Fabled : dice.Next(100) < wrought ? Rarity.Wrought : Rarity.Plain;
                var named = rarity == Rarity.Fabled ? c.Fabled.All.Where(f => c.Bases[f.Base].Slot == slot).ToArray() : Array.Empty<FabledEntry>();
                if (named.Length == 0 && rarity == Rarity.Fabled) rarity = Rarity.Wrought;
                var fabled = named.Length > 0 ? Pick(named) : null;
                var item = new Item($"{slot}", fabled?.Base ?? Pick(c.Bases.All.Where(b => b.Slot == slot).ToArray()).Id, rarity, level,
                    c.Affixes.All.Where(a => a.Slots.Contains(slot)).OrderBy(_ => dice.Next()).Take(drop.Affixes[rarity]).Select(a => a.Id).ToArray(), fabled?.Id);
                var worn = draft with { Gear = draft.Gear.Append(item).ToArray() };
                if (worn.Stats(rules).Actor.Locked.Any(l => l.Source == item.Base || l.Source == item.Fabled || item.Affixes.Contains(l.Source))) continue;
                draft = worn;
                break;
            }
        return draft;
    }
}
