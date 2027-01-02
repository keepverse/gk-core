using System.Globalization;
using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Draws the three contracts on the board at camp.</summary>
internal static class OfferMaker
{
    /// <summary>A contract before anyone has a place on its field.</summary>
    sealed record Draft(OfferRule Rule, int Level, string Title, IReadOnlyList<Foe> Foes, LateFoe? Late, IReadOnlyList<string> Twists);

    public static IReadOnlyList<Offer> Draw(RpgRules rules, RunState run, DropMaker prizes)
    {
        var c = rules.Content;
        var drafts = new List<Draft>();
        foreach (var rule in c.Tuning.Offers)
            drafts.Add(Named(c, run, drafts, Write(rules, run, rule, drafts.SelectMany(d => d.Foes).Where(f => f.Elite).Select(f => f.Species).ToArray())));
        var promised = Promises(rules, run, drafts, prizes);
        return drafts.Zip(Openings(c, run, drafts), (d, o) => Place(c, run, d, o, promised[d])).ToArray();
    }

    /// <summary>Somebody who roams a road, written like a contract for whoever marches now, and fought on the ground of that road. Nobody with a
    /// name is among them, and they promise nothing.</summary>
    /// <param name="number">Of no board: whatever is drawn for them is numbered by it.</param>
    public static Fight Roaming(RpgRules rules, RunState run, string ground, int number)
    {
        var (c, drawn) = (rules.Content, run with { Contract = number });
        var d = Write(rules, drawn, drawn.Draw("roams").Pick(c.Tuning.Offers), Array.Empty<string>(), led: false);
        return FightOf(c, drawn, d, Openings(c, drawn, new[] { d })[0], null, new[] { ground, ground });
    }

    /// <summary>Everybody of a kind who leads in this tale: some with a name of their own, and then those who come after them.</summary>
    internal static IReadOnlyList<string> LeadersOf(RpgContent c, ulong seed, string species)
    {
        var (t, kinds) = (c.Tuning, c.Species.All.Where(s => s.Foe is not null).Select(s => s.Id).ToArray());
        var at = Array.IndexOf(kinds, species);
        var own = RandomStream.Of(seed, "who").Pick(t.EliteNames, t.EliteNames.Count).Where((_, n) => n % kinds.Length == at % t.EliteNames.Count).ToArray();
        return own.Concat(t.EliteHeirs.SelectMany(heir => own.Select(n => string.Format(CultureInfo.InvariantCulture, heir, n)))).ToArray();
    }

    /// <summary>The captains of a contract with their names. A name is somebody: of one kind, with one trait and one love all tale
    /// long. Nobody who has fallen comes back, and nobody leads two contracts of a board, as long as there are others.</summary>
    static Draft Named(RpgContent c, RunState run, IReadOnlyList<Draft> board, Draft draft)
    {
        var taken = board.SelectMany(d => d.Foes).Select(f => f.Title).OfType<string>().ToHashSet();
        Foe Somebody(Foe f)
        {
            var all = LeadersOf(c, run.Seed, f.Species);
            var name = all.FirstOrDefault(n => !taken.Contains(n) && !run.Fallen.Contains(n)) ?? all.FirstOrDefault(n => !taken.Contains(n)) ?? all[0];
            taken.Add(name);
            var own = RandomStream.Of(run.Seed, $"who/{name}/{f.Species}");
            return f with { Title = name, Trait = own.Pick(c.Species[f.Species].Traits), Leans = own.Pick(c.Attributes.All).Id };
        }
        return draft with { Foes = draft.Foes.Select(f => f.Elite ? Somebody(f) : f).ToArray() };
    }

    /// <param name="captains">Species that already lead a contract of this board.</param>
    /// <param name="led">Somebody with a name may lead them.</param>
    static Draft Write(RpgRules rules, RunState run, OfferRule rule, IReadOnlyList<string> captains, bool led = true)
    {
        var c = rules.Content;
        var (t, level) = (c.Tuning.Contract, Math.Max(1, run.Might(c).Level + rule.Levels));
        var draw = run.Draw("contract", rule.Id);
        // Whoever marches with far less than a beginner has lost enough: only a contract that is known for it has a captain then.
        var elite = led && level >= rule.EliteFrom && (rule.EliteSure || Followers(c, run) * 4 >= (c.Tuning.StartWorth - c.Species[run.Hero.Species].Cost) * 3 && draw.Chance(t.EliteChance));
        var twists = Twists(c, rule, level, elite, draw);
        // Whoever comes late needs a place as well.
        var places = MostStacks(c) - (twists.Any(id => c.Twists[id].Late is not null) ? 1 : 0);
        var foes = Roster(c, run, rule, level, elite, twists.Any(id => c.Twists[id].Mirror), places, captains, draw);
        LateFoe? late = null;
        if (twists.Select(id => c.Twists[id].Late).FirstOrDefault(l => l is not null) is { } bell)
        {
            var species = draw.Pick(Ranks(c, level).Where(x => x.Cost <= bell.Budget).ToArray());
            late = new LateFoe(bell.Round, new Foe(species.Id, (int)(bell.Budget / species.Cost), false, null, default));
        }
        var title = draw.Pick(c.Words.TitleFirst) + " " + draw.Pick(c.Words.TitleSecond);
        return new Draft(rule, level, title, foes, late, twists);
    }

    /// <summary>What each contract promises. The more a contract dares, the better its prize: each rolls how rare one is, and
    /// the rarest goes to the hardest. Nothing else is rarer than what the hardest pays.</summary>
    static IReadOnlyDictionary<Draft, Item> Promises(RpgRules rules, RunState run, IReadOnlyList<Draft> drafts, DropMaker prizes)
    {
        var c = rules.Content;
        var hardest = drafts.OrderByDescending(d => d.Rule.Levels).Select(d => (Draft: d, Draw: run.Draw("prize", d.Rule.Id))).ToArray();
        var rarest = hardest.Select(x => prizes.Roll(x.Draft.Level, x.Draw) is var r && r < x.Draft.Rule.Least ? x.Draft.Rule.Least : r).OrderByDescending(r => r).ToArray();
        var (promised, slots) = (new Dictionary<Draft, Item>(), Enum.GetValues<GearSlot>());
        Rarity? most = null;
        var lost = new Queue<Item>(run.Lost);
        foreach (var ((d, draw), rolled) in hardest.Zip(rarest))
        {
            // The hardest captains wear what the player's dead wore.
            if (d.Foes.Any(f => f.Elite) && lost.TryDequeue(out var carried))
            {
                promised[d] = carried;
                continue;
            }
            var wearer = d.Foes.FirstOrDefault(f => f.Elite) is { } captain ? Fight.Elite(c, captain, d.Level, d.Twists.Any(id => c.Twists[id].Mirror), run.HeroBuild(rules)) : null;
            var item = prizes.Make(draw.Pick(slots, slots.Length), d.Level, rolled < (most ?? rolled) ? rolled : most ?? rolled, _ => $"i{run.Contract}-{d.Rule.Id}", draw,
                most ?? Rarity.Wrought, wearer is null ? null : Suits(rules, wearer, d));
            promised[d] = item;
            most ??= item.Rarity;
        }
        return promised;
    }

    /// <summary>An elite wears what it promises, and chose it: the weapon it strikes hardest with, nothing that does nothing
    /// for it, and nothing that sends those it leads home.</summary>
    static Func<Entry, bool> Suits(RpgRules rules, Build wearer, Draft draft)
    {
        var level = draft.Level;
        var led = (draft.Late is { } late ? draft.Foes.Append(late.Foe) : draft.Foes).Where(f => !f.Elite).ToArray();
        var bases = rules.Content.Bases.All;
        Stats With(Item item) => rules.Stats(wearer with { Gear = new[] { item } });
        decimal Strikes(BaseEntry b) => With(Run.Plain("", b.Id)) is { Strike: { } id } s ? s.Ability(id).Damage : 0;
        // One that strikes nearly as hard does as well: it may reach further, or shove.
        const decimal Nearly = 0.85m;
        var strikes = bases.Where(b => b.Slot == GearSlot.Weapon).ToDictionary(b => b.Id, Strikes);
        var weapons = strikes.Where(x => x.Value >= strikes.Values.Max() * Nearly).Select(x => x.Key).ToHashSet();
        bool Works(string source, Item item)
        {
            var s = With(item with { Level = level });
            var leader = wearer with { Gear = new[] { item with { Level = level } } };
            if (led.Any(f => rules.Stats(Build.Stack(rules.Content, f.Species, level, f.Bodies, Side.Enemy, leader)).StartBodies == 0)) return false;
            // A gift for some blows is for nothing when it has none of them; what it suffers comes from others.
            bool Idle(Contribution g) => g.Gives is Gift.Number { Channel: not ("taken" or "stacks" or "cost") } n && !s.Actor.Actions.Select(s.Ability).Any(a => n.For.Covers(a.Tags) || a.Push > 0 && n.For.Covers(a.ImpactTags));
            return !s.Actor.Locked.Concat(s.Actor.Applied.Where(Idle)).Any(g => g.Source == source);
        }
        return e => e switch
        {
            BaseEntry b => b.Slot == GearSlot.Weapon ? weapons.Contains(b.Id) : Works(b.Id, Run.Plain("", b.Id)),
            FabledEntry f => Works(f.Id, Run.Plain("", f.Base) with { Fabled = f.Id }),
            AffixEntry a => (a.Slots.Contains(GearSlot.Weapon) ? weapons : bases.Where(b => a.Slots.Contains(b.Slot)).Take(1).Select(b => b.Id)).All(on => Works(a.Id, Run.Plain("", on) with { Affixes = new[] { a.Id } })),
            _ => true,
        };
    }

    /// <summary>One opening for each contract: as different on one board as their levels allow, and never the same
    /// captain in the same way as on the board before.</summary>
    static IReadOnlyList<OpeningEntry> Openings(RpgContent c, RunState run, IReadOnlyList<Draft> drafts)
    {
        OpeningEntry[] Open(Draft d)
        {
            var all = c.Openings.All.Where(o => o.From <= d.Level).ToArray();
            var fresh = all.Where(o => !d.Foes.Any(f => f.Elite && run.Captains.Contains(new Captain(f.Species, o.Id)))).ToArray();
            // With several captains every way may have been seen; then any of them will do.
            return fresh.Length > 0 ? fresh : all;
        }
        IEnumerable<IReadOnlyList<OpeningEntry>> ways = new[] { Array.Empty<OpeningEntry>() };
        foreach (var d in drafts) ways = ways.SelectMany(w => Open(d).Select(o => w.Append(o).ToArray())).ToArray();
        var most = ways.Max(w => w.Distinct().Count());
        return run.Draw("opening").Pick(ways.Where(w => w.Distinct().Count() == most).ToArray());
    }

    static Offer Place(RpgContent c, RunState run, Draft d, OpeningEntry opening, Item promised) => new($"c{run.Contract}-{d.Rule.Id}", d.Rule.Name, FightOf(c, run, d, opening, promised, c.Tuning.Board.Grounds), promised);

    static Fight FightOf(RpgContent c, RunState run, Draft d, OpeningEntry opening, Item? promised, IReadOnlyList<string> grounds)
    {
        var (melee, ranged) = (new Queue<Hex>(opening.Melee), new Queue<Hex>(opening.Ranged));
        Foe At(Foe f) => f with { At = (c.Species[f.Species].Melee ? melee : ranged).Dequeue(), Wears = ReferenceEquals(f, d.Foes.FirstOrDefault(x => x.Elite)) ? promised : null };
        var foes = d.Foes.Select(At).ToArray();
        return new Fight(Offer.Maker, d.Title, d.Level, c.Tuning.Board.Radius, foes, d.Late is { } l ? l with { Foe = At(l.Foe) } : null, d.Twists, BoardMaker.Draw(c, run.Draw("board", d.Rule.Id), foes, opening, grounds), opening.Id);
    }

    /// <summary>Every opening must have a place for each of them, whether it strikes near or far.</summary>
    static int MostStacks(RpgContent c) => c.Openings.All.Min(o => Math.Min(o.Melee.Count, o.Ranged.Count + 1));

    /// <summary>The species that fill the ranks of a contract of this level.</summary>
    static SpeciesEntry[] Ranks(RpgContent c, int level) => c.Species.All.Where(x => x.Foe is { Champion: false } f && f.From <= level).ToArray();

    static IReadOnlyList<string> Twists(RpgContent c, OfferRule rule, int level, bool elite, RandomStream draw)
    {
        var count = rule.Twists.Count(from => level >= from);
        var open = c.Twists.All.Where(t => elite || !t.Mirror).ToList();
        var twists = new List<TwistEntry>();
        if (count > 0 && rule.Mirrors && level >= c.Tuning.Contract.MirrorFrom) twists.AddRange(open.Where(t => t.Mirror).Take(1));
        twists.AddRange(draw.Pick(open.Except(twists).ToArray(), count - twists.Count));
        return twists.Select(t => t.Id).ToArray();
    }

    /// <summary>What marches with the hero, in the prices of their species.</summary>
    static decimal Followers(RpgContent c, RunState run) => run.Stacks.Where(s => s.Legion is null).Sum(s => s.Bodies * c.Species[s.Species].Cost)
        + run.People.Where(p => p.Legion is null && p.Id != RunState.HeroId).Sum(p => c.Species[p.Species].Cost + c.Tuning.EliteCost);

    static IReadOnlyList<Foe> Roster(RpgContent c, RunState run, OfferRule rule, int level, bool elite, bool mirror, int places, IReadOnlyList<string> captains, RandomStream draw)
    {
        var t = c.Tuning.Contract;
        var last = run.Captains.Select(x => x.Species).ToHashSet();
        // A contract is written for whoever marches, all of them together; what lives out there asks nobody who comes.
        var budget = run.Might(c).Bodies * rule.Share / 100;
        // Of a kind dearer than a whole stack, nobody brings one that would be nearly all they have.
        var open = Ranks(c, level).Where(s => (s.Cost <= t.StackWorth || s.Cost <= budget * t.DearestShare / 100) && (s.Foe!.Chance == 100 || draw.Chance(s.Foe.Chance))).ToArray();
        // A large enemy comes as many stacks, not as a few huge ones, as far as the field has places.
        // The more commanders come, the more captains wait for them.
        var elites = elite ? 1 + run.People.Count(p => p.Legion is null && p.Id != RunState.HeroId) / t.EliteEvery : 0;
        var count = Math.Min(places, Math.Max(t.Actors.Last(a => level >= a.From).Count, (int)Math.Ceiling(budget / t.StackWorth)) + Math.Max(0, elites - 1));
        // No more kinds than may stand together: a strong band of a low level would otherwise ask for more than there are.
        count = Math.Min(count, open.Length - Math.Max(0, open.Count(s => s.Foe!.Support) - 1));
        IReadOnlyList<SpeciesEntry> kinds;
        do kinds = draw.Pick(open, count);
        while (kinds.All(u => !u.Melee) || kinds.Count(u => u.Foe!.Support) > 1);

        if (elite)
        {
            // Nobody who costs more than a whole stack is somebody's captain.
            kinds = kinds.OrderBy(u => u.Cost > t.StackWorth).ThenBy(u => captains.Contains(u.Id)).ThenBy(u => last.Contains(u.Id)).ToArray();
            if (level >= t.ChampionFrom && draw.Chance(t.ChampionChance) && c.Species.All.Where(x => x.Foe is { Champion: true } f && f.From <= level && !captains.Contains(x.Id)).ToArray() is { Length: > 0 } champions)
                kinds = kinds.Skip(1).Prepend(draw.Pick(champions)).ToArray();
            // A captain grows with gear, nodes and skills as the player's own people do, and is counted alike.
            budget -= elites * (c.Tuning.EliteCost * c.Tuning.Curve(Tuning.LevelCurve, level) + (mirror ? t.MirrorCost : 0));
        }

        var bodies = kinds.Select(_ => 1).ToArray();
        budget -= kinds.Sum(u => u.Cost);
        for (var added = true; added;)
        {
            added = false;
            for (var i = elites; i < kinds.Count; i++)
                if (kinds[i].Cost <= budget)
                {
                    bodies[i]++;
                    budget -= kinds[i].Cost;
                    added = true;
                }
        }

        return kinds.Select((x, i) => i < elites ? new Foe(x.Id, 1, true, null, default) : new Foe(x.Id, bodies[i], false, null, default)).ToArray();
    }
}
