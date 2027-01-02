using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>What comes off now and then: as often as it says, never long away, and never told beforehand.</summary>
public sealed class ChanceTests
{
    const string LastStep = "{ \"id\": \"crowd\"", More = "{\"number\": \"damage\", \"op\": \"more\", \"amount\": 50, \"for\": [\"Melee\"]}", Still = "\"skills\": [\"skill.hit\"], \"gifts\": []";

    static string Step(string id, string whose, string number, string against, string leaves, string decided = "pity") =>
        $"{{ \"id\": \"{id}\", \"step\": \"chance\", \"whose\": \"{whose}\", \"number\": \"{number}\", \"against\": \"{against}\", \"most\": 50, \"half\": 50, \"decided\": \"{decided}\", \"leaves\": {leaves}, \"name\": \"{id}\", \"text\": \"-\", \"on\": [\"Hit\"] }}, ";

    static string Gives(string number, int amount) => $"{{\"number\": \"{number}\", \"op\": \"flat\", \"amount\": {amount}}}";

    /// <summary>The hero strikes home now and then; with 50 it is one in four.</summary>
    static RpgRules Home(int crit, string decided = "pity") => Small.With(Array.Empty<IActorPart>(), ("blow", LastStep, Step("home", "striker", "crit", "critResist", "300", decided) + LastStep), ("tree", More, Gives("crit", crit)));

    /// <summary>The first foe is not always there.</summary>
    static RpgRules Nimble(int dodge, int accuracy = 0) => Small.With(Array.Empty<IActorPart>(), ("blow", LastStep, Step("gone", "struck", "dodge", "accuracy", "0") + LastStep),
        ("species", Still, $"\"skills\": [\"skill.hit\"], \"gifts\": [{Gives("dodge", dodge)}]"), ("tree", More, Gives("accuracy", accuracy)));

    static BattleState Field(RpgRules rules, ulong seed, string nodes = "more", int bodies = 1)
    {
        var hero = Build.Of(rules.Content, "Hero", "kin.plain", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, nodes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => "node." + n).ToArray(), new[] { Small.Item("club") });
        return Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, default) }, new Placed[] { new("foe-1", Build.Stack(rules.Content, "foe.post", 1, bodies, Side.Enemy), new(1, 0)) },
            new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>()) { Seed = seed }).State;
    }

    static readonly BattleCommand Strike = BattleCommand.Use("skill.hit", new(1, 0));

    /// <summary>What each of the hero's blows did, for as long as both stand.</summary>
    static IReadOnlyList<Hit> Blows(BattleState s)
    {
        var all = new List<Hit>();
        while (s.Outcome == Outcome.None)
        {
            var step = Battle.Apply(s, Strike);
            all.Add(step.Events.OfType<Hit>().First(h => h.By == "hero"));
            s = step.State.Outcome == Outcome.None ? Battle.Apply(step.State, BattleCommand.End).State : step.State;
        }
        return all;
    }

    [Theory, InlineData(5), InlineData(20), InlineData(33), InlineData(50), InlineData(80)]
    public void Chance_with_pity_comes_as_often_as_it_says_and_never_stays_away_long(int percent)
    {
        var (draw, failed, came, longest) = (new RandomStream(7), 0m, 0, 0m);
        const int Tries = 200_000;
        for (var i = 0; i < Tries; i++)
            if (draw.Below(1_000_000) < Chance.Next(percent / 100m, failed) * 1_000_000) (came, failed) = (came + 1, 0);
            else longest = Math.Max(longest, ++failed);
        Assert.InRange(100m * came / Tries, percent - 0.6m, percent + 0.6m);
        Assert.True(longest <= Math.Ceiling(1 / Chance.Step(percent / 100m)), $"{longest} times in a row");
        // Ten failures at one in two would come once in a thousand tries; here they never do.
        if (percent == 50) Assert.True(longest <= 4, $"{longest} times in a row");
    }

    [Fact]
    public void The_same_fight_falls_the_same_way_and_another_one_does_not()
    {
        var rules = Home(50);
        string Told(ulong seed) => string.Join(" ", Blows(Field(rules, seed)).Select(h => h.Amount));
        Assert.Equal(Told(1), Told(1));
        Assert.True(Enumerable.Range(1, 12).Select(s => Told((ulong)s)).Distinct().Count() > 3);
        Assert.All(Blows(Field(rules, 3)), h => Assert.Equal(h.Amount > 10, h.Boosts.Contains("home")));
    }

    [Fact]
    public void A_preview_says_how_likely_it_is_and_never_how_it_falls()
    {
        var rules = Home(50);
        var fell = new HashSet<int>();
        string? said = null;
        for (var seed = 1UL; seed <= 30; seed++)
        {
            var s = Field(rules, seed);
            var thought = Battle.Imagine(s, Strike).Events.OfType<Hit>().Single();
            Assert.Equal(said ??= $"{thought.Amount} {thought.Odds.Single()}", $"{thought.Amount} {thought.Odds.Single()}");
            Assert.Contains(BattlePages.Preview(s, Battle.Imagine(s, Strike), Strike).Outcomes.Single(o => o.Actor == "foe-1").Notes, n => n.StartsWith("home ") && n.EndsWith("%"));
            var hit = Battle.Apply(s, Strike).Events.OfType<Hit>().First();
            Assert.Empty(hit.Odds);
            fell.Add(hit.Amount);
        }
        Assert.Equal(new[] { 10, 30 }, fell.Order());
    }

    [Fact]
    public void A_measure_fills_and_then_it_is_sure_and_shown_as_sure()
    {
        // 50 over 50 is half of the most, which is half: one in four.
        var s = Field(Home(50, "meter"), 1, "more");
        for (var n = 1; n <= 4; n++)
        {
            var (thought, hit) = (Battle.Imagine(s, Strike).Events.OfType<Hit>().First(), Battle.Apply(s, Strike));
            Assert.Equal((n == 4 ? 30 : 10, 0), (thought.Amount, thought.Odds.Count));
            Assert.Equal(thought.Amount, hit.Events.OfType<Hit>().First().Amount);
            s = Battle.Apply(hit.State, BattleCommand.End).State;
        }
    }

    [Fact]
    public void A_blow_that_misses_does_nothing_and_accuracy_stands_against_it()
    {
        var rules = Nimble(5000);
        var missed = Enumerable.Range(1, 20).Select(n => Battle.Apply(Field(rules, (ulong)n, ""), BattleCommand.Use("skill.shove", new(1, 0)))).First(x => x.Events.OfType<Hit>().First().Amount == 0);
        var hit = missed.Events.OfType<Hit>().Single();
        Assert.Equal((100, "gone"), (hit.Hp, hit.Boosts.Single()));
        // Nothing of it reaches the one who was not there, so nobody is thrown either.
        Assert.Equal((new Hex(1, 0), 0), (missed.State.Fighters[1].Hex, missed.State.Fighters[1].Statuses.Count));
        Assert.All(Enumerable.Range(1, 20), n => Assert.True(Battle.Apply(Field(Nimble(40, 40), (ulong)n), Strike).Events.OfType<Hit>().First().Amount > 0));
    }

    [Fact]
    public void Armour_is_worth_the_same_at_every_size_and_piercing_makes_it_thinner()
    {
        int Left(int armour, int power, int through = 0)
        {
            var rules = Small.With(Array.Empty<IActorPart>(), ("species", Still, $"\"skills\": [\"skill.hit\"], \"gifts\": [{Gives("armour", armour)}, {Gives("hp", 100000)}]"), ("tree", More, $"{Gives("power", power - 10)}, {Gives("penetration", through)}"));
            return Battle.Apply(Field(rules, 1), Strike).Events.OfType<Hit>().First().Amount;
        }
        Assert.Equal((50, 500, 5000), (Left(100, 100), Left(1000, 1000), Left(10000, 10000)));
        // At 10 it is half as thick.
        Assert.Equal((67, 100), (Left(100, 100, 10), Left(0, 100, 10)));
    }

    [Fact]
    public void A_mind_leaves_out_what_its_miss_made_impossible()
    {
        // It means to fell the one before it and step into their place, towards the hero behind. Often enough they are not where the blow
        // lands, and then they still stand there.
        const string Coward = "\"name\": \"coward\", \"text\": \"-\", \"hp\": 100", Flees = "{\"number\": \"flees\", \"op\": \"flat\", \"amount\": 50}";
        var rules = Small.With(Array.Empty<IActorPart>(), ("blow", LastStep, Step("gone", "struck", "dodge", "accuracy", "0") + LastStep), ("species", Coward, Coward.Replace("100", "5")), ("species", Flees, Gives("dodge", 5000)));
        var c = rules.Content;
        var hero = Build.Of(c, "Hero", "kin.root", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, Array.Empty<string>(), new[] { Small.Item("club") });
        var foe = Build.Stack(c, "foe.walker", 1, 1, Side.Enemy) with { Learns = new[] { "skill.step" }, Unique = true, Scores = new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 } };
        // One way leads to the hero, and that is where the first one stands.
        var rock = new Hex[] { new(0, 1), new(1, -1), new(0, -1), new(-1, 1), new(-1, 0), new(1, 1), new(2, -1) }.ToDictionary(h => h, _ => "ground.rock");
        var missed = 0;
        for (var seed = 1UL; seed <= 40; seed++)
        {
            var s = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, new(-2, 0)), new("first", Build.Stack(c, "foe.coward", 1, 1, Side.Warband, hero), default) }, new Placed[] { new("foe-1", foe, new(1, 0)) },
                rock.Where(r => r.Key != new Hex(-1, 0)).ToDictionary(r => r.Key, r => r.Value), Array.Empty<string>(), Array.Empty<Arrival>()) { Seed = seed }).State;
            for (var n = 0; n < 12 && s.Outcome == Outcome.None; n++)
            {
                var step = Battle.Apply(s, BattleCommand.End);
                missed += step.Events.OfType<Hit>().Count(h => h.By == "foe-1" && h.Amount == 0);
                s = step.State;
            }
        }
        Assert.True(missed > 10, $"only {missed} missed");
    }
}
