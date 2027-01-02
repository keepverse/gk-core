using System.Text.Json;
using Keepverse.Roster;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>A stack raised as a whole: a path and gear by number, a name, what it has done, and the one who steps out of it.</summary>
public class OutfitTests
{
    static readonly (LegionPart Legion, AltarPart Altar, OutfitPart Outfits, CompanyPart Companies) Parts = (new(), new(), new(), new());
    static readonly RpgContent C = RpgContent.Load(Path.Combine(AppContext.BaseDirectory, "Fixture"), Parts.Legion, Parts.Altar, Parts.Outfits, Parts.Companies);
    static readonly Game G = new(C, () => 1, t => new LegionGamePart(Parts.Legion, t), t => new AltarPart(Parts.Altar, t), t => new OutfitPart(Parts.Outfits, t), t => new CompanyPart(Parts.Companies, t));

    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, Give(give));
        Assert.Null(reply.Refusal);
        return G.Load(G.Save(reply.Run!));
    }
    static string No(RunState run, string command, object give) => G.Send(run, command, Give(give)).Refusal!;
    static OutfitStackView Of(RunState run, string stack) => ((OutfitsView)G.Read(run, "outfits").Value!).Stacks.Single(s => s.Stack == stack);
    static FitView Coats(RunState run, string stack) => Of(run, stack).Places.Single(p => p.Id == "coats").Offers.Single(o => o.Id == "outfit.coats");
    static CompaniesView Companies(RunState run) => (CompaniesView)G.Read(run, "companies").Value!;
    static Build BuildOf(RunState run, string stack) => run.Meet(G.Rules, run.Offers[0].Fight).Warband.Select(p => p.Build).Single(b => b.Id == stack);
    static Stats Stats(RunState run, string stack) => G.Rules.Stats(BuildOf(run, stack));

    /// <param name="xp">What the walkers have learned.</param>
    static RunState Camp(int walkers, int xp = 0) => Do(Purse.Gains(new RunState
    {
        Seed = 5, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 2, ["blue"] = 1 } } },
        Goods = new SortedDictionary<string, int> { ["good.hide"] = 9, ["good.tusk"] = 3 },
    }.WithStack("foe.walker", walkers, xp: xp), 500) with { Spoils = new Spoils(new[] { new Item("spare", "item.club", Rarity.Plain, 1, Array.Empty<string>()) }) }, "drop.take", new { item = "spare" });

    [Fact]
    public void Gear_counts_by_number_and_works_only_when_everybody_has_it()
    {
        var run = Camp(5);
        var (id, hp) = (run.Stacks[0].Id, Stats(run, run.Stacks[0].Id).BodyHp);
        // Every two of them ask for one hide, and the odd one too.
        Assert.Equal((0, 5, false, 3), (Coats(run, id).Bodies, Coats(run, id).Of, Coats(run, id).Works, Coats(run, id).Needs.Single().Needs));
        run = Do(run, "outfit.give", new { stack = id, id = "outfit.coats" });
        Assert.Equal((6, hp * 3 / 2), (run.Goods["good.hide"], Stats(run, id).BodyHp));
        Assert.Contains("Everybody has it", No(run, "outfit.give", new { stack = id, id = "outfit.coats" }));

        // Somebody new among them has none, and then it is of no use to anybody.
        var more = run with { Stacks = run.Stacks.Select(s => s with { Bodies = 6 }).ToArray() };
        Assert.Equal((5, 6, false, hp), (Coats(more, id).Bodies, Coats(more, id).Of, Coats(more, id).Works, Stats(more, id).BodyHp));
        more = Do(more, "outfit.fill", new { stack = id });
        Assert.Equal((true, 5), (Coats(more, id).Works, more.Goods["good.hide"]));

        // Other gear puts the old into store, and from there it comes back for nothing.
        run = Do(run, "outfit.give", new { stack = id, id = "outfit.rags" });
        Assert.Equal((5, hp, 0), (Coats(run, id).InStore, Stats(run, id).BodyHp, Coats(run, id).Needs.Count));
        run = Do(run, "outfit.give", new { stack = id, id = "outfit.coats" });
        Assert.Equal((3, 0), (run.Goods["good.hide"], Coats(run, id).InStore));
        run = Do(run, "outfit.take", new { stack = id, place = "coats" });
        Assert.Equal(5, Coats(run, id).InStore);
    }

    [Fact]
    public void What_a_stack_has_goes_where_its_bodies_go()
    {
        var run = Do(Camp(6), "outfit.give", new { stack = "stack-1", id = "outfit.coats" });
        run = Do(run, "legion.split", new { stack = "stack-1", bodies = 2 });
        var other = run.Stacks.Single(s => s.Id != "stack-1").Id;
        Assert.True(Coats(run, "stack-1").Works && Coats(run, other).Works);
        // The others wear rags: whoever joins them hands in their coats, and some have no rags.
        run = Do(run, "outfit.give", new { stack = "stack-1", id = "outfit.rags" });
        run = Do(run, "legion.join", new { stack = other, into = "stack-1" });
        var rags = Of(run, "stack-1").Places.Single(p => p.Id == "coats").Offers.Single(o => o.Id == "outfit.rags");
        Assert.Equal((4, 6, false, 6), (rags.Bodies, rags.Of, rags.Works, Coats(run, "stack-1").InStore));
        // Who joins a stack that has nothing there brings what they have, and who joins one of another path takes up theirs.
        var bare = Do(Do(Do(Camp(6, xp: 200), "legion.split", new { stack = "stack-1", bodies = 2 }), "outfit.give", new { stack = "stack-1", id = "path.wall" }), "legion.join", new { stack = "stack-1", into = "stack-2" });
        Assert.Equal((4, 6), Of(bare, "stack-2").Places.Single(p => p.Id == "path").Offers.Where(o => o.Id == "path.wall").Select(o => (o.Bodies, o.Of)).Single());
        // Newcomers do not spoil what a stack has in common: they stand apart.
        var raised = Do(Camp(4), "outfit.give", new { stack = "stack-1", id = "outfit.coats" });
        var table = new GameTable(G.Rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => new IGamePart[] { new OutfitPart(Parts.Outfits, new GameTable(G.Rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => Array.Empty<IGamePart>())) });
        Assert.Equal(new[] { 4, 2 }, Come(raised));
        Assert.Equal(new[] { 6 }, Come(Camp(4)));
        int[] Come(RunState r) => new LegionGamePart(Parts.Legion, table).Welcome(r, "foe.walker", 2)!.Run.Stacks.Select(s => s.Bodies).ToArray();
        // Whoever falls takes theirs along.
        Assert.Equal(new Fit("x", 3), new Fit("x", 5).Left(3));
        Assert.Equal((new Fit("x", 2), new Fit("x", 1)), new Fit("x", 3).Part(4, 6));
    }

    [Fact]
    public void A_path_is_one_of_two_and_leaving_it_is_dearer_each_time()
    {
        const string id = "stack-1";
        Assert.Contains("level 2", No(Camp(5), "outfit.give", new { stack = id, id = "path.wall" }));
        var run = Camp(5, xp: 200);
        var armour = Stats(run, id).Armour;
        run = Do(run, "outfit.give", new { stack = id, id = "path.wall" });
        Assert.Equal(armour + 3, Stats(run, id).Armour);
        Assert.Contains("cannot be taken off", No(run, "outfit.take", new { stack = id, place = "path" }));
        var souls = Purse.Of(run);
        run = Do(run, "outfit.give", new { stack = id, id = "path.rush" });
        Assert.Equal((armour, souls - C.Tuning.AgainPrice), (Stats(run, id).Armour, Purse.Of(run)));
        Assert.Equal(2 * C.Tuning.AgainPrice, Of(run, id).Places.Single(p => p.Id == "path").Offers.Single(o => o.Id == "path.wall").Souls);
        // What a path teaches can be done in a fight.
        Assert.Contains("skill.charge", C.SkillsOf(BuildOf(run, id)));
        Assert.Contains("skill.charge", Stats(run, id).Actor.Actions);
    }

    /// <summary>Nobody fights here; the stack is cut down by hand and the fight told as won.</summary>
    [Fact]
    public void The_last_of_a_stack_may_step_forward_and_a_stack_that_fell_is_remembered()
    {
        const string id = "stack-1";
        var run = Do(Camp(8), "company.name", new { stack = id, name = "The Old Eight" });
        Assert.Equal(("The Old Eight", 2), (Companies(run).Companies[0].Called, Companies(run).Companies[0].Steps));
        run = Do(run, "contract.take", new { contract = run.Offers[0].Id });
        var part = new CompanyPart(Parts.Companies, new GameTable(G.Rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => new IGamePart[] { new AltarPart(Parts.Altar, new GameTable(G.Rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => Array.Empty<IGamePart>())) }));
        FightStory Story(Outcome how) => new(run.Battle!.Fight, how, 3, 50, 0, 0, Array.Empty<Fallen>(), Array.Empty<Remains>());
        RunState Left(int bodies) => run with { Stacks = run.Stacks.Select(s => s with { Bodies = bodies }).Where(s => s.Bodies > 0).ToArray() };

        var after = part.Ended(run, Story(Outcome.Won), Left(2));
        var ada = after.People[^1];
        Assert.Equal((2, 1, $"the last 2 of The Old Eight, {run.Battle!.Fight.Title}", 1), (after.People.Count, after.Stacks[0].Bodies, ada.Origin!.From, ada.Level(C)));
        // They have been in every fight of the stack, and this is how they came through the last.
        Assert.Equal((1, 1, Memory.Last), (RenownPart.Of(ada).Fights, RenownPart.Of(ada).Won, RenownPart.Of(ada).Memories.Single().Kind));
        Assert.Equal((ada.Id, 2, 8), Companies(after).Stepped.Select(s => (s.Who, s.Left, s.Of)).Single());
        Assert.Equal((1, 1, new Narrow(2, 8, run.Battle.Fight.Title)), Companies(after).Companies.Select(c => (c.Fights, c.Won, c.Narrow)).Single());
        // Not when more came back, and not out of a fight that was lost.
        Assert.Single(part.Ended(run, Story(Outcome.Won), Left(3)).People);
        Assert.Single(part.Ended(run, Story(Outcome.Lost), Left(2)).People);
        // The very last one leaves no stack behind.
        Assert.Empty(part.Ended(run, Story(Outcome.Won), Left(1)).Stacks);

        foreach (var f in run.Live!.Fighters.Where(f => f.Build.Id == id)) typeof(Fighter).GetProperty(nameof(Fighter.Hp))!.SetValue(f, 0);
        var gone = Companies(part.Ended(run, Story(Outcome.Lost), Left(0))).Lost.Single();
        Assert.Equal(("The Old Eight", 1, run.Battle.Fight.Title), (gone.Called, gone.Fights, gone.Where));
    }
}
