using System.Text.Json;
using Keepverse.World;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Wild legions between fights: how many they are, what is left of them, what they give, and what it makes.</summary>
public class WildTests
{
    static readonly RpgContent C = Small.Rules.Content;
    static readonly Game G = new(C, () => 1, LandPart.With(LandPartTests.World));
    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Start(int red = 1) => new()
    {
        Seed = 5, Stacks = new[] { new Stack("stack-1", "foe.post", 3) }, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = red, ["blue"] = 1 }, Worn = new[] { Small.Item("club") } } }, };
    static CompendiumView Book(RunState run) => (CompendiumView)G.Read(run, "compendium").Value!;
    static RunState Do(RunState run, string command, object give) { var r = G.Send(run, command, Give(give)); Assert.Null(r.Refusal); return r.Run!; }

    /// <summary>Out on the land, right beside the only herd there is, and at it.</summary>
    static RunState Meet(RunState run, int? bodies = null)
    {
        run = Do(run, "land.enter", new { });
        var w = run.Kept.Of<LandPart.Kept>("map")!.World;
        var (herd, door) = (w.Of(Kinds.Wild).First(), new Door(LandPartTests.World, w));
        door.Through(Hand.Player, "test", new World.Change.Move("legion-1", Enumerable.Range(0, 6).Select(d => w.Page.Grid.Neighbour(herd.At, d)).First(h => h >= 0 && Land.GroundAt(LandPartTests.World, w, h).Cost is not null)));
        if (bodies is { } n) door.Through(Hand.Sim, "test", new World.Change.Count(herd.Id, Marching.Bodies, n));
        door.See(Sight.Of(LandPartTests.World, door.World));
        run = Do(run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) }, "land.meet", new { whom = herd.Id });
        // On bare ground, so that nothing but the blows decides.
        var bare = run.Battle!.Fight with { Ground = Array.Empty<GroundAt>() };
        return run with { Battle = run.Battle with { Fight = bare }, Live = Battle.Start(Small.Rules, run.Meet(Small.Rules, bare)).State };
    }

    static RunState FightOn(RunState run, Func<BattleState, BattleCommand> how, int most = 400)
    {
        for (var i = 0; i < most && run.Live!.Outcome == Outcome.None; i++) run = Do(run, "battle.act", how(run.Live));
        return run;
    }

    static RunState UntilOneFalls(RunState run, Func<BattleState, BattleCommand> how)
    {
        for (var i = 0; i < 400; i++)
        {
            if (run.Live!.Fighters.Any(f => f.Side == Side.Enemy && f.Bodies < f.StartBodies)) return run;
            Assert.Equal(Outcome.None, run.Live.Outcome);
            run = FightOn(run, how, 1);
        }
        throw new InvalidOperationException("nobody fell in 400 commands");
    }

    [Fact]
    public void The_book_holds_who_was_seen_and_tells_their_days_once_they_were_watched()
    {
        Assert.Equal((0, 1), (Book(Start()).Creatures.Count, Book(Start()).Unknown));
        var run = Do(Meet(Start()), "battle.leave", new { });
        var boar = Assert.Single(Book(run).Creatures);
        Assert.Equal((null, "foe.boar", 0), (boar.Habit, boar.Kind, Assert.Single(boar.Where).Ago));
        // Seen on two days, which is what it takes here.
        var saw = run.Kept.Of<Chronicle>("chronicle")!;
        foreach (var day in new[] { 7, 7, 8 })
            saw = saw.Write(new FactKind("saw", new[] { "bodies" }, new[] { "what", "trait" }), $"test/{day}/{saw.Facts.Count}", day, "A", new[] { "legion-1", "wild-1" }, new Dictionary<string, int> { ["bodies"] = 3 }, new Dictionary<string, string> { ["what"] = "foe.boar", ["trait"] = "" }, new[] { Chronicle.Everyone });
        Assert.Equal((C.Species["foe.boar"].Wild!.Habit, new Watched(2, 2)), (Book(run with { Kept = run.Kept.With("chronicle", saw) }).Creatures[0].Habit, Book(run with { Kept = run.Kept.With("chronicle", saw) }).Creatures[0].Watched));
    }

    [Fact]
    public void A_legion_the_hero_has_outgrown_moves_on_and_another_takes_its_place()
    {
        var herds = new Herds(Small.Rules, LandPartTests.World);
        var land = new Land(LandPartTests.World, herds);
        var w = Do(Start(), "land.enter", new { }).Kept.Of<LandPart.Kept>("map")!.World;
        World.World After(int level)
        {
            var door = new Door(LandPartTests.World, w);
            door.Through(Hand.Player, "test", new World.Change.Count("legion-1", Herds.Level, level));
            return land.Days(door.World, 60).World;
        }
        var first = w.Of(Kinds.Wild).Single();
        Assert.Equal((first.Id, 1), (After(2).Of(Kinds.Wild).Single().Id, first[Herds.Level]));
        var next = After(5).Of(Kinds.Wild).Single();
        Assert.Equal((false, 5), (next.Id == first.Id, next[Herds.Level]));
    }

    [Fact]
    public void The_chronicle_can_be_read_and_names_whoever_is_in_it()
    {
        var page = (ChronicleView)G.Read(Do(Meet(Start()), "battle.leave", new { }), "chronicle").Value!;
        Assert.Equal(new[] { "went", "fight" }, page.Facts.Select(f => f.Kind).Where(k => k != "saw"));
        Assert.Equal(C.Species["foe.boar"].Name, page.Names["foe.boar"]);
    }

    [Fact]
    public void A_recipe_goes_on_with_what_an_earlier_one_made_and_takes_its_place()
    {
        string Shown(RunState r) => Assert.Single(Assert.Single(Book(r).Creatures).Recipes).Id;
        var run = Start() with { Goods = new Dictionary<string, int> { ["good.tusk"] = 4, ["good.shard"] = 9 } };
        Assert.Equal(("recipe.ram", "It is made of a ram. Make that first."), (Shown(run), G.Send(run, "good.make", Give(new { recipe = "recipe.gore" })).Refusal));
        run = Do(run, "good.make", new { recipe = "recipe.ram" });
        run = Do(run, "gear.wear", new { item = run.Bag[0].Id });
        Assert.Equal(("recipe.gore", "ram"), (Shown(run), Book(run).Creatures[0].Recipes[0].From));
        run = Do(run, "good.make", new { recipe = "recipe.gore" });
        Assert.Equal((0, 1, 8), (run.Bag.Count, run.Hero.Worn.Count(i => i.Base == "item.gore"), run.Goods["good.shard"]));
        Assert.Equal(("recipe.gore", "You have one already, or something better made of it."), (Shown(run), G.Send(run, "good.make", Give(new { recipe = "recipe.ram" })).Refusal));
        // This one has a number that grows with the hands that make it.
        Assert.Equal("Yours is as good as you can make it.", G.Send(run, "good.make", Give(new { recipe = "recipe.gore" })).Refusal);
        run = Do(run.With(RunState.HeroId, x => x with { Xp = 100000 }), "good.make", new { recipe = "recipe.gore" });
        Assert.Equal((run.Hero.Level(C), 7), (run.Hero.Worn.Single(i => i.Base == "item.gore").Level, run.Goods["good.shard"]));
    }

    [Theory]
    [InlineData(new[] { "Iron" }, 1, 0)]
    [InlineData(new[] { "Impact" }, 0, 1)]
    public void A_part_may_ask_for_one_way_to_fall(string[] tags, int tusks, int shards)
    {
        var fell = new Fallen("foe-1", "foe.boar", Side.Enemy, tags);
        int Gives(string good) => C.Goods[good].LeftBy(fell) ? 1 : 0;
        Assert.Equal((1, tusks, shards), (Gives("good.hide"), Gives("good.tusk"), Gives("good.shard")));
    }

    [Theory]
    [InlineData("skill.fire", 0, 1)]
    [InlineData("skill.storm", 1, 1)]
    public void How_a_body_falls_decides_what_it_gives(string with, int hides, int tusks)
    {
        var run = Meet(Start(red: 9), bodies: 1);
        run = UntilOneFalls(run, s => Battle.Legal(s).FirstOrDefault(c => c.Skill == with && s.At(s.Field.IndexOf(c.At!.Value))!.Side == Side.Enemy)
            ?? (Greedy.Choose(s) is var c && (c.Do == "move" || s.Fighters.Where(f => f.Side == Side.Enemy).All(f => f.Hp > 40)) ? c : BattleCommand.End));
        run = Do(run, "battle.leave", new { });
        Assert.Equal((hides, tusks), (run.Goods.GetValueOrDefault("good.hide"), run.Goods.GetValueOrDefault("good.tusk")));
    }

    [Fact]
    public void Parts_make_one_item_that_is_never_found_and_teaches_its_skill()
    {
        var run = Start() with { Goods = new Dictionary<string, int> { ["good.tusk"] = 1 } };
        Assert.Equal("Needs 1 more tusk.", G.Send(run, "good.make", Give(new { recipe = "recipe.ram" })).Refusal);
        run = Do(run with { Goods = new Dictionary<string, int> { ["good.tusk"] = 3 } }, "good.make", new { recipe = "recipe.ram" });
        Assert.Equal((1, "item.ram"), (run.Goods["good.tusk"], run.Bag.Single().Base));
        run = Do(run, "gear.wear", new { item = run.Bag[0].Id });
        Assert.Contains("skill.charge", C.SkillsOf(run.HeroBuild(Small.Rules)));
        Assert.Contains("skill.charge", Small.Rules.Stats(run.HeroBuild(Small.Rules)).Actor.Actions);
        for (var seed = 1UL; seed < 200; seed++)
            Assert.All(new Run(Small.Rules).TakeDrop(Start() with { Seed = seed, Spoils = new Spoils(new[] { Small.Item("club") }) }, "club").Run.Offers, o => Assert.NotEqual("item.ram", o.Promised.Base));
    }

    [Fact]
    public void Every_fight_is_written_down_once_and_read_back_from_the_save()
    {
        var run = Start(red: 9);
        run = FightOn(Meet(run), Greedy.Choose);
        var (won, rounds) = (run.Live!.Outcome == Outcome.Won, run.Live.Round);
        run = G.Load(G.Save(Do(run, "battle.leave", new { })));
        var fact = Assert.Single(run.Kept.Of<Chronicle>("chronicle")!.Facts, f => f.Kind == "fight");
        Assert.Equal((won ? "won" : "lost", "map", "foe.boar", rounds), (fact.Words["result"], fact.Words["from"], fact.Words["foe"], fact.Numbers["rounds"]));
        Assert.Contains("first", fact.Notable);
        // A contract is a fight like any other.
        var camp = new Run(Small.Rules).TakeDrop(Start() with { Spoils = new Spoils(new[] { Small.Item("club") }) }, "club").Run;
        camp = Do(Do(camp, "contract.take", new { contract = camp.Offers[0].Id }), "battle.leave", new { });
        Assert.Equal("contract", Assert.Single(camp.Kept.Of<Chronicle>("chronicle")!.Facts).Words["from"]);
    }
}
