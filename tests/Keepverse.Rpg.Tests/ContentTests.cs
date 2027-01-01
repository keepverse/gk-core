using System.Text.Json;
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
        5 => Hero(5, Pack.Scores(9, 1, 1, 5, 2), "heavy-hands thick-blood", Pack.Item("base.hook-axe", 5, "affix.keen"), Pack.Item("base.coat", 5)),
        _ => Hero(10, Pack.Scores(12, 1, 1, 6, 8), "heavy-hands thick-blood", Pack.Item("base.hook-axe", 10, "affix.keen"), Pack.Item("base.coat", 10, "affix.stout")),
    };

    static Build Hero(int level, IReadOnlyDictionary<string, int> scores, string nodes, params Item[] gear) => Build.Hero(Pack.Content, "H", "species.ashling", level, scores,
        nodes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => "node." + n).ToArray(), gear);

    static BattleState Duel(Build hero, int level)
    {
        var troop = Build.Troop(Pack.Content, hero) with { Bodies = 0 };
        return Battle.Start(Pack.Rules, new BattleSetup(new Placed[] { new(hero, new(0, 0)), new(troop, new(-1, 0)) }, new Placed[] { new(Build.Foe(Pack.Content, "unit.spearman", level, 1), new(1, 0)) },
            new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
    }

    [Theory]
    [InlineData(1, 18.6, 32, 2, 17, 2, 68, 10, 7, 14, 20)]
    [InlineData(5, 51.0, 82, 5.1, 46, 2, 148, 20, 8, 30, 44)]
    [InlineData(10, 90.9, 188, 11.7, 79, 3, 287, 38, 8, 57, 86)]
    public void The_worked_numbers_hold(int level, double strike, int bodyHp, double armour, int total, int toKill, int heroHp, int bodyHit, int toDie, int ward, int thread)
    {
        var s = Duel(Worked(level), level);
        // The Spearman is faster only at level 1, where Finesse 1 ties and the warband goes first.
        var (hero, foe) = (s.Fighters[0], s.Fighters[2]);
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
    [InlineData(1, 4, "", 6)]
    [InlineData(5, 9, "kindling-mind", 20)]
    [InlineData(10, 12, "kindling-mind", 37)]
    public void The_worked_burns_hold(int level, int wits, string nodes, int tick)
    {
        var affixes = level == 1 ? Array.Empty<string>() : new[] { "affix.smouldering" };
        var hero = Hero(level, Pack.Scores(1, 1, wits, 1, 1), nodes, Pack.Item("base.ember-staff", level, affixes), Pack.Item("base.coat", level));
        var s = Battle.Apply(Duel(hero, level), BattleCommand.Use("skill.strike", new(1, 0))).State;
        Assert.Equal(tick, Battle.Apply(s, BattleCommand.End).Events.OfType<Tick>().First().Amount);
    }

    [Fact]
    public void Levels_take_the_experience_they_should()
    {
        int Level(int xp) => new RunState { Xp = xp }.Level(Pack.Content);
        Assert.Equal((1, 2, 2, 3, 9, 10, 10), (Level(99), Level(100), Level(274), Level(275), Level(3599), Level(3600), Level(99999)));
    }

    [Fact]
    public void Every_record_plays_a_part_in_a_battle()
    {
        var c = Pack.Content;
        var used = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var wanted = new Entry[][]
        {
            c.Species.All.ToArray(), c.Skills.All.ToArray(), c.Statuses.All.ToArray(), c.Grounds.All.ToArray(), c.Units.All.ToArray(), c.Bases.All.ToArray(),
            c.Affixes.All.ToArray(), c.Fabled.All.ToArray(), c.Nodes.All.ToArray(), c.Twists.All.ToArray(),
        }.SelectMany(x => x).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        // A record with a trigger counts when the trigger fires; the others when they are in force on someone fighting.
        var firing = c.Rules.Values.Select(r => r.Key[..r.Key.LastIndexOf('/')]).ToHashSet(StringComparer.Ordinal);

        for (var seed = 1; seed <= 400 && used.Count < wanted.Count; seed++)
        {
            var random = new Random(seed);
            var run = RandomHero(random, (ulong)seed);
            var offer = run.Offers[random.Next(3)];
            var label = $"battle {seed}: {run.Species[8..]} against {offer.Kind} C{offer.Level}, {offer.Title}";
            void Use(string id) { if (wanted.Contains(id)) used.TryAdd(id, label); }

            var step = Battle.Start(Pack.Rules, offer.Setup(c, run.Hero(c)));
            foreach (var g in offer.Ground) Use(g.Ground);
            Use("ground.open");
            foreach (var t in offer.Twists) Use(t);
            foreach (var f in step.State.Fighters.Where(f => f.Alive))
            {
                Use(f.Build.Body);
                foreach (var source in f.Stats.Actor.Applied.Select(g => g.Source).Where(x => !firing.Contains(x))) Use(source);
            }
            while (true)
            {
                foreach (var e in step.Events)
                {
                    if (e is Acted or Triggered or Hit or Impact or Healed or Ground or StatusChanged or WardChanged or Tick) Use(e.Source);
                    if (e is StatusChanged s) Use(s.Status.Id);
                    if (e is WardChanged) Use("status.ward");
                }
                if (step.State.Outcome != Outcome.None) break;
                var legal = Battle.Legal(step.State).Where(x => x.Do == "skill").ToArray();
                step = Battle.Apply(step.State, legal.Length > 0 && random.Next(3) == 0 ? legal[random.Next(legal.Length)] : Greedy.Choose(step.State));
            }
        }
        foreach (var (id, where) in used) _out.WriteLine($"{id,-26} {where}");
        Assert.Empty(wanted.Except(used.Keys));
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
            Seed = seed, Name = "R", Species = c.Species.All[random.Next(3)].Id, Scores = scores, Worn = gear, Xp = 3600, Best = random.Next(3, 11), Won = 5,
        };
        for (var tries = 0; tries < 200 && run.NodesLeft(c) > 0; tries++) run = rules.OpenNode(run, c.Nodes.All[random.Next(20)].Id).Run;
        return rules.TakeDrop(run with { Spoils = new Spoils(new[] { gear[0] with { Id = "spare" } }) }, "spare").Run;
    }
}
