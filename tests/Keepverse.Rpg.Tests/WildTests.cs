using System.Text.Json;
using Keepverse.World;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Wild legions between fights: how many they are, what is left of them, what they give, and what it makes.</summary>
public class WildTests
{
    static readonly RpgContent C = Small.Rules.Content;
    static readonly Game G = new(C, () => 1);
    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Start(int red = 1) => new()
    {
        Seed = 5, Stacks = new[] { new Stack("stack-1", "foe.post", 3) }, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = red, ["blue"] = 1 }, Worn = new[] { Small.Item("club") } } }, };
    static CompendiumView Book(RunState run) => (CompendiumView)G.Read(run, "compendium").Value!;
    static HerdView Herd(RunState run) => Assert.Single(Assert.Single(Book(run).Creatures).Herds);
    static RunState Do(RunState run, string command, object give) { var r = G.Send(run, command, Give(give)); Assert.Null(r.Refusal); return r.Run!; }
    static RunState Meet(RunState run) => Do(run, "wild.meet", new { herd = Herd(run).Id });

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
    public void The_same_legion_is_found_by_looking_twice_and_split_into_stacks_that_count_as_many()
    {
        var run = Start();
        Assert.Equal(Herd(run), Herd(run) with { Grounds = Herd(run).Grounds }, new SameHerd());
        var fight = Meet(run).Battle!.Fight;
        Assert.Equal((Herd(run).Bodies, "compendium", Herd(run).Id), (fight.Foes.Sum(f => f.Bodies), fight.From, fight.About));
        Assert.InRange(fight.Foes.Count, 1, C.Tuning.Offers[0].Wild.Stacks);
        Assert.All(fight.Foes, f => Assert.Equal("foe.boar", f.Species));
    }

    sealed class SameHerd : IEqualityComparer<HerdView>
    {
        public bool Equals(HerdView? a, HerdView? b) => (a!.Id, a.Bodies, a.Level) == (b!.Id, b.Bodies, b.Level);
        public int GetHashCode(HerdView h) => h.Bodies;
    }

    [Fact]
    public void Who_is_left_is_there_again_in_the_same_number_and_only_the_dead_give_parts()
    {
        var run = Start();
        var before = Herd(run);
        run = Meet(run);
        run = UntilOneFalls(run, Greedy.Choose);
        var left = run.Live.Fighters.Where(f => f.Side == Side.Enemy).Sum(f => f.Bodies);
        Assert.Equal(("compendium", left), (((NowAt)G.Send(run, "battle.leave", Give(new { })).Result!).Place, before.Bodies - 1));
        run = G.Load(G.Save(Do(run, "battle.leave", new { })));
        Assert.Equal((before.Id, left, 1, "camp"), (Herd(run).Id, Herd(run).Bodies, Herd(run).Met, run.Place));
        Assert.InRange(run.Goods.Values.Sum(), 1, 2);
        // Left alone for a fight elsewhere they have young, up to as many as they were.
        var camp = new Run(Small.Rules).TakeDrop(run with { Spoils = new Spoils(new[] { Small.Item("club") }) }, "club").Run;
        camp = Do(Do(camp, "contract.take", new { contract = camp.Offers[0].Id }), "battle.leave", new { });
        Assert.Equal((before.Id, before.Bodies), (Herd(camp).Id, Herd(camp).Bodies));
        var tale = Book(run).Last!;
        Assert.Equal((false, 1, left), (tale.Won, tale.Fell, tale.Escaped));
    }

    [Fact]
    public void A_legion_the_hero_has_outgrown_moves_on_and_another_takes_its_place()
    {
        var run = Do(Meet(Start()), "battle.leave", new { });
        var (before, next) = (Herd(run), Herd(run.With(RunState.HeroId, p => p with { Xp = 200 })));
        Assert.Equal((1, before.Id), (before.Level, Herd(run.With(RunState.HeroId, p => p with { Xp = 100 })).Id));
        Assert.NotEqual(before.Id, next.Id);
        Assert.Equal(3, next.Level);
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
        var run = Meet(Start());
        run = UntilOneFalls(run, s => Battle.Legal(s).FirstOrDefault(c => c.Skill == with && s.At(s.Field.IndexOf(c.At!.Value))!.Side == Side.Enemy)
            ?? (Greedy.Choose(s) is { Do: "move" } walk ? walk : BattleCommand.End));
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
        var fact = Assert.Single(run.Kept.Of<Chronicle>("chronicle")!.Facts);
        Assert.Equal((won ? "won" : "lost", "compendium", "foe.boar", rounds), (fact.Words["result"], fact.Words["from"], fact.Words["foe"], fact.Numbers["rounds"]));
        Assert.Contains("first", fact.Notable);
        // A contract is a fight like any other.
        var camp = new Run(Small.Rules).TakeDrop(Start() with { Spoils = new Spoils(new[] { Small.Item("club") }) }, "club").Run;
        camp = Do(Do(camp, "contract.take", new { contract = camp.Offers[0].Id }), "battle.leave", new { });
        Assert.Equal("contract", Assert.Single(camp.Kept.Of<Chronicle>("chronicle")!.Facts).Words["from"]);
    }
}
