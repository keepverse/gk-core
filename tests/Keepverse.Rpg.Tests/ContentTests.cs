using System.Globalization;
using Keepverse.Actor;
using Keepverse.Band;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Rpg.Tests;

/// <summary>Checks of the real content: the worked numbers of the design, and that nothing in it is dead.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class ContentTests
{
    readonly ITestOutputHelper _out;
    public ContentTests(ITestOutputHelper output) => _out = output;

    static Build Worked(int level) => level switch
    {
        1 => Hero(1, Pack.Scores(4, 1, 1, 3, 1), "", Pack.Item("base.hook-axe", 1), Pack.Item("base.coat", 1)),
        5 => Hero(5, Pack.Scores(9, 1, 1, 5, 2), "", Pack.Item("base.hook-axe", 5, "affix.keen"), Pack.Item("base.coat", 5)),
        _ => Hero(10, Pack.Scores(12, 1, 1, 6, 8), "", Pack.Item("base.hook-axe", 10, "affix.keen"), Pack.Item("base.coat", 10, "affix.stout")),
    };

    static Build Hero(int level, IReadOnlyDictionary<string, int> scores, string nodes, params Item[] gear) => Build.Of(Pack.Content, "H", "species.ashling", level, scores,
        nodes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => "node." + n).ToArray(), gear);

    static BattleState Duel(Build hero, int level)
    {
        return Battle.Start(Pack.Rules, new BattleSetup(4, new Placed[] { new("hero", hero, new(0, 0)) }, new Placed[] { new("foe-1", Build.Stack(Pack.Content, "species.spearman", level, 1, Side.Enemy), new(1, 0)) },
            new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
    }

    [Theory]
    [InlineData(1, 29.8, 52, 2, 28, 2, 109, 10, 11, 22, 33)]
    [InlineData(5, 69.8, 83, 3.2, 67, 2, 197, 16, 13, 39, 59)]
    [InlineData(10, 126.1, 122, 4.7, 121, 2, 398, 24, 17, 80, 119)]
    public void The_worked_numbers_hold(int level, double strike, int bodyHp, double armour, int total, int toKill, int heroHp, int bodyHit, int toDie, int ward, int thread)
    {
        var s = Duel(Worked(level), level);
        // The Spearman is faster only at level 1, where Finesse 1 ties and the warband goes first.
        var (hero, foe) = (s.Fighters[0], s.Fighters[1]);
        Assert.Equal((decimal)strike, Math.Round(hero.Stats.Ability("skill.strike").Damage, 1));
        Assert.Equal((bodyHp, (decimal)armour), (foe.Stats.BodyHp, Math.Round(foe.Stats.Armour, 1)));
        Assert.Equal(heroHp, hero.MaxHp);
        Assert.Equal((ward, thread), (Rounding.HalfUp(hero.MaxHp * 0.2m), Rounding.HalfUp(hero.MaxHp * 0.3m)));

        var hit = Battle.Apply(s, BattleCommand.Use("skill.strike", new(1, 0))).Events.OfType<Hit>().First();
        Assert.Equal(total, hit.Amount);
        Assert.Equal(toKill, (bodyHp + total - 1) / total);
        var struck = Battle.Apply(s, BattleCommand.End).Events.OfType<Hit>().First(h => h.Actor == "hero");
        Assert.Equal(bodyHit, struck.Amount);
        Assert.Equal(toDie, (heroHp + bodyHit - 1) / bodyHit);
    }

    [Theory]
    [InlineData(1, 4, 10)]
    [InlineData(5, 9, 27)]
    [InlineData(10, 12, 52)]
    public void The_worked_burns_hold(int level, int wits, int tick)
    {
        var affixes = level == 1 ? Array.Empty<string>() : new[] { "affix.smouldering" };
        var hero = Hero(level, Pack.Scores(1, 1, wits, 1, 1), "", Pack.Item("base.ember-staff", level, affixes), Pack.Item("base.coat", level));
        var s = Battle.Apply(Duel(hero, level), BattleCommand.Use("skill.strike", new(1, 0))).State;
        Assert.Equal(tick, Battle.Apply(s, BattleCommand.End).Events.OfType<Tick>().First().Amount);
    }

    [Fact]
    public void A_first_node_does_something_to_see_in_the_next_fight()
    {
        foreach (var n in Pack.Content.Nodes.All.Where(n => n.Links.Contains(NodeEntry.Centre)))
            Assert.True(n.Need.Scores.Count == 0 && n.Gifts.All(g => g.Rule is not null), n.Id);
    }

    [Fact]
    public void Levels_take_the_experience_they_should()
    {
        int Level(int xp) => new RunState { People = new[] { new Person(RunState.HeroId, "H", "") { Xp = xp } } }.Hero.Level(Pack.Content);
        Assert.Equal((1, 2, 2, 3, 9, 10, 10), (Level(99), Level(100), Level(274), Level(275), Level(3599), Level(3600), Level(99999)));
    }

    [Fact]
    public void Every_record_plays_a_part_in_a_battle()
    {
        var c = Pack.Content;
        var used = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var wanted = new Entry[][]
        {
            c.Species.All.ToArray(), c.Skills.All.ToArray(), c.Statuses.All.ToArray(), c.Grounds.All.ToArray(), c.Bases.All.ToArray(),
            c.Affixes.All.ToArray(), c.Fabled.All.ToArray(), c.Nodes.All.ToArray(), c.Twists.All.ToArray(), c.Openings.All.ToArray(),
        }.SelectMany(x => x).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        // A record with a trigger counts when the trigger fires; the others when they are in force on someone fighting.
        var firing = c.Rules.Values.Select(r => r.Key[..r.Key.LastIndexOf('/')]).ToHashSet(StringComparer.Ordinal);

        for (var seed = 1; seed <= 400 && used.Count < wanted.Count; seed++)
        {
            var random = new Random(seed);
            var run = RandomHero(random, (ulong)seed);
            var own = c.Species.All.SelectMany(s => s.Skills).Except(c.Tuning.Learn).ToHashSet();
            var offer = run.Offers[random.Next(3)];
            var label = $"battle {seed}: {run.Hero.Species[8..]} against {offer.Kind} C{offer.Fight.Level}, {offer.Fight.Title}";
            void Use(string id) { if (wanted.Contains(id)) used.TryAdd(id, label); }

            // What fire and thorns leave comes only with the land a fight is on.
            var ground = offer.Fight.Ground.Select(g => g.Ground == "ground.brush" && random.Next(2) == 0 ? g with { Ground = new[] { "ground.ash", "ground.bramble", "ground.pit" }[random.Next(3)] } : g).ToArray();
            // Everybody has a light pack, and it lies on the ground.
            run = (BandState.New with { Backs = run.Stacks.Select(s => s.Id).Append(RunState.HeroId).ToDictionary(id => id, _ => new Burden(Pack.Band.Tuning.Levels.All[0].Id, 50, new Dictionary<string, int>())) }).In(run);
            // Some fight with little left of what they spend, and some with nothing.
            var left = new Fills(c.Pools.All.ToDictionary(p => p.Id, _ => new Fill(seed % 3 * 30, 100)));
            run = new PoolState(run.Stacks.Select(s => s.Id).Append(RunState.HeroId).ToDictionary(id => id, _ => left)).In(run);
            var meet = run.Meet(Pack.Rules, offer.Fight with { Ground = ground });
            var step = Battle.Start(Pack.Rules, meet with { Down = meet.Warband.Select(p => p.Name).ToArray() });
            foreach (var g in ground) Use(g.Ground);
            Use("ground.open");
            foreach (var t in offer.Fight.Twists.Append(offer.Fight.Opening)) Use(t);
            foreach (var f in step.State.Fighters.Where(f => f.Alive))
            {
                Use(f.Build.Species);
                foreach (var source in f.Stats.Actor.Applied.Select(g => g.Source).Where(x => !firing.Contains(x))) Use(source);
            }
            while (true)
            {
                foreach (var e in step.Events)
                {
                    // What a species is born with has to be seen in the hands of a stack.
                    if (e is Acted a && own.Contains(a.Skill) && step.State.Fighters.First(f => f.Name == a.Actor).Lone) continue;
                    if (e is Acted or Triggered or Hit or Impact or Healed or Ground or StatusChanged or WardChanged or Tick) Use(e.Source);
                    if (e is StatusChanged s) Use(s.Status.Id);
                    if (e is WardChanged) Use("status.ward");
                }
                if (step.State.Outcome != Outcome.None) break;
                var legal = Battle.Legal(step.State).Where(x => x.Do == "skill").ToArray();
                step = Battle.Apply(step.State, legal.Length > 0 && random.Next(3) == 0 ? legal[random.Next(legal.Length)] : Greedy.Choose(step.State));
            }
        }
        _out.WriteLine($"{"record",-26} | {"mechanism",-52} | {"first battle",-12} | only this one...");
        foreach (var (id, where) in used) _out.WriteLine($"{id,-26} | {Mechanism(id),-52} | {where[..where.IndexOf(':')],-12} | {Record(id).Only}");
        _out.WriteLine("");
        foreach (var battle in used.Values.Distinct().OrderBy(b => int.Parse(b.Split(' ', ':')[1], CultureInfo.InvariantCulture))) _out.WriteLine(battle);
        Assert.Empty(wanted.Except(used.Keys));
    }

    static Entry Record(string id)
    {
        var c = Pack.Content;
        return new Entry?[]
        {
            c.Species.Find(id), c.Skills.Find(id), c.Statuses.Find(id), c.Grounds.Find(id), c.Bases.Find(id), c.Affixes.Find(id), c.Fabled.Find(id), c.Nodes.Find(id), c.Twists.Find(id), c.Openings.Find(id),
        }.First(e => e is not null)!;
    }

    /// <summary>The machinery of the rules a record plugs into, read from its data.</summary>
    static string Mechanism(string id) => string.Join(", ", (Record(id) switch
    {
        SkillEntry s => new[] { $"{s.Slot} skill: {s.Shape}".ToLowerInvariant(), s.Push > 0 ? "push" : "", s.Pull > 0 ? "pull" : "", s.Chains > 0 ? "chains" : "", s.Ward > 0 ? "ward" : "", s.Heal > 0 ? "heal" : "", s.Order > 0 ? "troop order" : "", s.Status is { } gives ? Pack.Content.NameOf(gives) : "", s.Makes is { } makes ? "makes " + Pack.Content.NameOf(makes) : "", s.Marks is not null ? "mark" : "",
            s.Cleanses ? "cleanse" : "", s.Swaps ? "swap" : "", s.Stands ? "no moving after" : "", s.Follows ? "after a Main" : "" },
        StatusEntry s => new[] { "status", s.StartTick > 0 ? "tick at turn start" : "", s.HexTick > 0 ? "tick per hex" : "", s.FreezeAt > 0 ? "lost turn" : "", s.HitMore > 0 ? "next hit" : "", s.Absorbs ? "absorbs" : "", s.Redirects ? "redirects hits" : "", s.UntilTurn ? "until the giver's turn" : "" }.Concat(Gifts(s.Gifts)),
        GroundEntry g => new[] { "ground", g.BlocksSight ? "sight" : "", g.BlocksMove ? "blocks" : "", g.Cover > 0 ? "cover" : "", g.Grants is not null ? "gives a status" : "", g.Cost > 1 ? "move cost" : "", g.Slides > 0 ? "push length" : "", g.SpreadsTo is not null ? "spreads" : "" },
        TwistEntry t => new[] { "twist", t.Ring is not null ? "closing ring" : "", t.Late is not null ? "late stack" : "", t.Mirror ? "mirrored nodes" : "" }.Concat(Gifts(t.Gifts)),
        OpeningEntry o => new[] { "opening", o.Cover is not null ? "ground under shooters" : "", o.Hold is not null ? "holds its ground" : "" },
        SpeciesEntry s => new[] { s.Blow is null ? "" : s.Melee ? "born with a melee blow" : $"born with a blow of range {s.Blow.Range}" }.Concat(Gifts(s.Gifts)).Concat(s.Skills.Where(x => x != "skill.strike").Select(x => Pack.Content.NameOf(x))),
        BaseEntry b => Gifts(b.Gifts),
        AffixEntry a => Gifts(a.Gifts),
        FabledEntry f => Gifts(f.Gifts),
        NodeEntry n => Gifts(n.Gifts),
        _ => Array.Empty<string>(),
    }).Where(x => x.Length > 0).Distinct());

    static IEnumerable<string> Gifts(IReadOnlyList<GiftSpec> gifts) => gifts.Select(g => g.From("x", Pack.Content.Tuning).Gives switch
    {
        Gift.Number n => n.Channel + (n.For.Equals(TagSet.Any) ? "" : $"[{n.For}]"),
        Gift.Trigger t => $"{t.When} -> {t.Effect}",
        Gift.Tag t => $"tag {t.Value}",
        var other => other.ToString(),
    });

    [Fact]
    public void A_hero_who_only_learns_Wits_has_a_Quick_skill_by_level_two()
    {
        var (c, rules) = (Pack.Content, new Run(Pack.Rules));
        // Creation allows 4 in one attribute, so two points go elsewhere; they open no Quick skill.
        var hero = rules.Create(1, "W", "species.ashling", "base.ember-staff", "species.bowman", Pack.Scores(3, 1, 4, 1, 1)).Run;
        Assert.DoesNotContain(Skills(hero), s => s.Slot == Slot.Quick);
        hero = rules.Raise(rules.Raise(hero.With(RunState.HeroId, x => x with { Xp = 100 }), "wits").Run, "wits").Run;
        Assert.Equal(6, hero.Hero.Scores["wits"]);
        Assert.Contains(Skills(hero), s => s.Slot == Slot.Quick);

        // What the species is born with does not count, nor what everybody can do.
        IEnumerable<SkillEntry> Skills(RunState run) => Pack.Rules.Stats(run.HeroBuild(Pack.Rules)).Actor.Actions.Except(c.Species[run.Hero.Species].Skills).Select(id => c.Skills[id]).Where(s => s.Need != Need.None);
    }

    [Fact]
    public void A_node_keeps_something_for_a_master()
    {
        Build Hero(int wits) => ContentTests.Hero(10, Pack.Scores(1, 1, wits, 1, 1), "flashpoint", Pack.Item("base.ember-staff", 1));
        int Wards(Build b) => Pack.Rules.Stats(b).Triggers(Moment.ActivationEnd).Count();
        Assert.Equal((0, 1), (Wards(Hero(12)), Wards(Hero(13))));
        Sheet Sheet(Build b) => new(Pack.Rules, b, Build.Stack(Pack.Content, "species.bowman", 10, 3, Side.Warband, b));
        Assert.Contains(Sheet(Hero(12)).To(Sheet(Hero(13))), c => c.Name == "Flashpoint");
    }

    static RunState RandomHero(Random random, ulong seed)
    {
        var c = Pack.Content;
        var scores = c.Attributes.All.ToDictionary(a => a.Id, _ => 1);
        for (var i = 0; i < 23; i++) scores[c.Attributes.All[random.Next(5)].Id]++;
        var gear = Enum.GetValues<GearSlot>().Select(slot =>
        {
            var fabled = c.Fabled.All.Where(f => c.Bases[f.Base].Slot == slot).OrderBy(_ => random.Next()).First();
            var plain = c.Bases.All.Where(b => b.Slot == slot).OrderBy(_ => random.Next()).First();
            var affixes = c.Affixes.All.Where(a => a.Slots.Contains(slot)).OrderBy(_ => random.Next()).Take(3).Select(a => a.Id).ToArray();
            return random.Next(3) == 0 ? new Item($"g{slot}", fabled.Base, Rarity.Fabled, 10, affixes, fabled.Id) : new Item($"g{slot}", plain.Id, Rarity.Wrought, 10, affixes);
        }).ToArray();
        var rules = new Run(Pack.Rules);
        var run = new RunState
        {
            Seed = seed, Stacks = new[] { new Stack("stack-1", c.Species.All[random.Next(c.Species.All.Count)].Id, 3) }, Best = random.Next(3, 11), Won = 5, People = new[] { new Person(RunState.HeroId, "R", c.Species.All[random.Next(c.Species.All.Count)].Id) { Scores = scores, Worn = gear, Xp = 3600 } }, };
        for (var tries = 0; tries < 200 && run.Hero.NodesLeft(c) > 0; tries++) run = rules.OpenNode(run, c.Nodes.All[random.Next(c.Nodes.All.Count)].Id).Run;
        return rules.TakeDrop(run with { Spoils = new Spoils(new[] { gear[0] with { Id = "spare" } }) }, "spare").Run;
    }
}
