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

    static Build Hero(int level, IReadOnlyDictionary<string, int> scores, string nodes, params Item[] gear) => Build.Of(Pack.Content, "H", "species.ashling", level, scores,
        nodes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => "node." + n).ToArray(), gear);

    /// <summary>The law the whole of growth stands on: who has paid for nothing is as their kind is born, whatever their level says.</summary>
    [Fact]
    public void Nobody_grows_stronger_out_of_thin_air()
    {
        var c = Pack.Content;
        foreach (var s in c.Species.All)
        {
            string Numbers(int level) => string.Join(" ", Pack.Rules.Stats(Build.Of(c, "A", s.Id, level, Pack.Scores(), Array.Empty<string>(), Array.Empty<Item>())).Actor.Applied.Select(g => $"{g.Source} {g.Gives}"));
            Assert.Equal(Numbers(1), Numbers(50));
        }
        // And every way to get more has a price.
        Assert.All(c.Nodes.All, n => Assert.NotEmpty(n.Asks));
        Assert.All(c.Recipes.All, r => Assert.NotEmpty(r.Needs));
        // The same for the first point and the last.
        Assert.Equal(c.Tuning.PointsAt(c.Tuning.PointXp) - c.Tuning.PointsAt(0), c.Tuning.PointsAt(1001 * c.Tuning.PointXp) - c.Tuning.PointsAt(1000 * c.Tuning.PointXp));
    }

    /// <summary>Somebody with a name and a nameless body of their kind are the same at birth, and after having learned the same.</summary>
    [Fact]
    public void A_name_makes_nobody_stronger()
    {
        var c = Pack.Content;
        foreach (var s in c.Species.All)
            foreach (var xp in new[] { 0, 340, 9000 })
            {
                var (one, nameless) = (Build.Of(c, "A", s.Id, 1, Build.ScoresOf(c, s.Id, xp), Array.Empty<string>(), Array.Empty<Item>()), Build.Stack(c, s.Id, 1, 1, Side.Warband, xp: xp));
                var (a, b) = (Pack.Rules.Stats(one), Pack.Rules.Stats(nameless));
                Assert.Equal((a.MaxHp, a.Armour, a.Speed, a.Ability(a.Strike!).Damage), (b.MaxHp, b.Armour, b.Speed, b.Ability(b.Strike!).Damage));
            }
    }

    [Fact]
    public void Every_attribute_feeds_the_body_and_none_feeds_an_element()
    {
        Assert.Equal(12, Pack.Content.Attributes.All.Count);
        Assert.All(Pack.Content.Attributes.All.GroupBy(a => a.Posture), g => Assert.Equal(4, g.Count()));
        Assert.All(Pack.Content.Attributes.All, a =>
        {
            Assert.Contains(a.PerPoint, p => p.Channel == "hp" && p.Amount > 0);
            Assert.True(a.PerPoint.Count > 1, a.Id);
            Assert.DoesNotContain(a.PerPoint, p => p.For.Tags.Any(t => Words.Elements.Contains(t) || t == "Element"));
        });
        // Two to five for each kind, so that nobody is all strength or all weakness.
        Assert.All(Pack.Content.Species.All, s => Assert.InRange(s.Share.Count, 2, 5));
        // Among all kinds no attribute is rare and none is everywhere, and no more than a quarter of them leads with the same.
        var kinds = Pack.Content.Species.All;
        Assert.All(Pack.Content.Attributes.All, a =>
        {
            Assert.InRange(kinds.Sum(s => s.Share.GetValueOrDefault(a.Id)) * 100.0 / (kinds.Count * SpeciesEntry.WholeShare), 5, 20);
            Assert.InRange(kinds.Count(s => s.Share.GetValueOrDefault(a.Id) == s.Share.Values.Max()), 0, kinds.Count / 4 + 1);
        });
    }

    [Theory]
    [InlineData("kind")]
    [InlineData("even")]
    [InlineData("bastion")]
    public void Every_point_can_be_spent_at_once(string way)
    {
        var (c, rules) = (Pack.Content, new Run(Pack.Rules));
        var run = new RunState { People = new[] { new Person(RunState.HeroId, "H", "species.korrin") { Xp = 1234, Scores = Pack.Scores("focus 9") } } };
        var left = run.Hero.PointsLeft(c);
        var spent = rules.Spend(run, way).Run.Hero;
        Assert.Equal((0, left), (spent.PointsLeft(c), spent.Scores.Sum(s => s.Value - run.Hero.Scores[s.Key])));
        Assert.All(spent.Scores, s => Assert.True(s.Value >= run.Hero.Scores[s.Key]));
        if (way == "bastion") Assert.All(c.Attributes.All.Where(a => a.Posture != way), a => Assert.Equal(run.Hero.Scores[a.Id], spent.Scores[a.Id]));
        Assert.NotNull(rules.Spend(run, "nobody").Refusal);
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
        Assert.Equal((1, 2, 2, 3, 9, 10), (Level(99), Level(100), Level(274), Level(275), Level(3599), Level(3600)));
        // There is no last one, and each asks for more than the one before.
        Assert.True(Level(1_000_000) > 100 && Levels.ToNext(Pack.Content, 200) > Levels.ToNext(Pack.Content, 199));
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
    public void A_skill_that_goes_with_an_item_is_told_as_a_loss()
    {
        var (bare, rules) = (GrownHero.Of("Ram", 3).Run(7).HeroBuild(Pack.Rules) with { Gear = Array.Empty<Item>() }, Pack.Rules);
        var (with, without) = (new Sheet(rules, bare with { Gear = new[] { Pack.Item("base.tusk-ram", 3) } }, bare), new Sheet(rules, bare, bare));
        Assert.All(with.To(without).Where(c => c.Of == "skill.boars-run"), c => Assert.NotEqual(true, c.Better));
        Assert.Contains(with.To(without), c => c.Name.Contains("cooldown") && c.Better == false);
        Assert.Contains(without.To(with), c => c.Name.Contains("cooldown") && c.Better == true);
    }

    [Fact]
    public void A_node_keeps_something_for_a_master()
    {
        Build Hero(int ferocity) => ContentTests.Hero(10, Pack.Scores($"ferocity {ferocity}"), "flashpoint", Pack.Item("base.ember-staff", 1));
        int Wards(Build b) => Pack.Rules.Stats(b).Triggers(Moment.ActivationEnd).Count();
        Assert.Equal((0, 1), (Wards(Hero(39)), Wards(Hero(40))));
        Sheet Sheet(Build b) => new(Pack.Rules, b, Build.Stack(Pack.Content, "species.bowman", 10, 3, Side.Warband, b));
        Assert.Contains(Sheet(Hero(39)).To(Sheet(Hero(40))), c => c.Name == "Flashpoint");
    }

    static RunState RandomHero(Random random, ulong seed)
    {
        var c = Pack.Content;
        var scores = c.Attributes.All.ToDictionary(a => a.Id, _ => 1);
        // Nobody gets to the end of an arm who cares for everything alike.
        var loves = c.Attributes.All.OrderBy(_ => random.Next()).Take(4).Select(a => a.Id).ToArray();
        for (var i = 0; i < c.Tuning.PointsAt(3600); i++) scores[loves[random.Next(loves.Length)]]++;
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
            Seed = seed, Stacks = new[] { new Stack("stack-1", c.Species.All[random.Next(c.Species.All.Count)].Id, 3) }, Best = random.Next(3, 11), Won = 5, Goods = Pack.Plenty, People = new[] { new Person(RunState.HeroId, "R", c.Species.All[random.Next(c.Species.All.Count)].Id) { Scores = scores, Worn = gear, Xp = 3600 } }, };
        for (var tries = 0; tries < 200 && run.Hero.Nodes.Count < 9 && run.Hero.NodesLeft(c, run) > 0; tries++) run = rules.OpenNode(run, c.Nodes.All[random.Next(c.Nodes.All.Count)].Id).Run;
        return rules.TakeDrop(run with { Spoils = new Spoils(new[] { gear[0] with { Id = "spare" } }) }, "spare").Run;
    }
}
