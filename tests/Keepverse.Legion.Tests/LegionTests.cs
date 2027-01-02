using System.Text.Json;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>The legion in the game: what a player does with stacks, what a fight leaves of them, and that it all goes through
/// pages, commands and saves.</summary>
public class LegionTests
{
    static readonly LegionPart Part = new();
    static readonly RpgContent C = RpgContent.Load(Path.Combine(AppContext.BaseDirectory, "Fixture"), Part);
    static readonly Game G = new(C, () => 1, t => new LegionGamePart(Part, t), t => new Listener());

    /// <summary>Keeps a pack for every stack, the way a later system would: it moves with the bodies.</summary>
    sealed class Listener : IGamePart
    {
        public sealed record Packs(Dictionary<string, int> By);
        public string Id => "packs";
        public RunState Heard(RunState run, StackChange c)
        {
            var by = new Dictionary<string, int>((run.Kept.Of<Packs>(Id) ?? new(new())).By);
            int Moved() => by.GetValueOrDefault(c.Stack) * c.Bodies / c.Of;
            if (c.Kind is StackChange.Split or StackChange.Joined) { var n = Moved(); by[c.Stack] = by.GetValueOrDefault(c.Stack) - n; by[c.To!] = by.GetValueOrDefault(c.To!) + n; }
            if (c.Kind is StackChange.Fell or StackChange.Left) by[c.Stack] = by.GetValueOrDefault(c.Stack) - Moved();
            if (c.Kind is StackChange.Came) by[c.Stack] = by.GetValueOrDefault(c.Stack) + c.Bodies * 10;
            return run with { Kept = run.Kept.With(Id, new Packs(by)) };
        }
    }

    static RunState Start(params (string Species, int Bodies)[] stacks) => stacks.Aggregate(new RunState
    {
        Seed = 5, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 2, ["blue"] = 1 }, Worn = new[] { new Item("club", "item.club", Rarity.Plain, 1, Array.Empty<string>()) } } }, }, (run, s) => run.WithStack(s.Species, s.Bodies));

    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, Give(give));
        Assert.Null(reply.Refusal);
        return G.Load(G.Save(reply.Run!));
    }
    static string No(RunState run, string command, object give) => G.Send(run, command, Give(give)).Refusal!;
    static LegionView View(RunState run) => (LegionView)G.Read(run, "legion").Value!;
    static Dictionary<string, int> Bodies(RunState run) => run.Stacks.GroupBy(s => s.Species).ToDictionary(g => g.Key, g => g.Sum(s => s.Bodies));

    [Fact]
    public void Stacks_split_join_and_go_to_other_legions()
    {
        var run = Do(Start(("foe.post", 10)), "legion.split", new { stack = "stack-1", bodies = 4 });
        Assert.Equal(new[] { 6, 4 }, View(run).Stacks.Select(s => s.Bodies));
        Assert.Equal("Take from 1 to 5.", No(run, "legion.split", new { stack = "stack-1", bodies = 6 }));
        run = Do(run, "legion.order", new { stacks = new[] { "stack-2", "stack-1" } });
        Assert.Equal(new[] { "stack-2", "stack-1" }, View(run).Stacks.Select(s => s.Id));
        Assert.Contains("one place", No(run, "legion.order", new { stacks = new[] { "stack-2" } }));

        run = Do(run, "legion.send", new { stack = "stack-1", bodies = 2, legion = "new" });
        var other = Assert.Single(View(run).Others);
        Assert.Equal((2, 6, 8), (other.Stacks.Single().Bodies, run.Stacks.Count(s => s.Legion is null) * 3, View(run).Stacks.Sum(s => s.Bodies)));
        run = Do(run, "legion.name", new { legion = other.Id, name = "The Rest" });
        Assert.Equal("The Rest", View(run).Others.Single().Name);
        // Back again: they fall in with their own kind, and a legion nobody stands in is gone.
        run = Do(run, "legion.send", new { stack = other.Stacks[0].Id, bodies = 2 });
        Assert.Empty(View(run).Others);
        run = Do(run, "legion.join", new { stack = "stack-2", into = "stack-1" });
        Assert.Equal(("stack-1", 10), (run.Stacks.Single().Id, run.Stacks.Single().Bodies));
        Assert.Equal("It cannot join itself.", No(run, "legion.join", new { stack = "stack-1", into = "stack-1" }));
    }

    [Fact]
    public void A_legion_has_eight_places_and_ten_can_be_split_off()
    {
        var run = Start(("foe.post", 30));
        for (var i = 0; i < 7; i++) run = Do(run, "legion.split", new { stack = "stack-1", bodies = 1 });
        Assert.Contains("8 places", No(run, "legion.split", new { stack = "stack-1", bodies = 1 }));
        for (var i = 0; i < 10; i++) run = Do(run, "legion.send", new { stack = "stack-1", bodies = 1, legion = "new" });
        Assert.Contains("At most 10", No(run, "legion.send", new { stack = "stack-1", bodies = 1, legion = "new" }));
    }

    /// <summary>Whatever a player does, in any order: nobody is lost, nobody appears, and what is kept by stack moves along.</summary>
    [Fact]
    public void Nothing_is_lost_or_doubled_over_random_orders()
    {
        var draw = new Random(3);
        for (var game = 0; game < 40; game++)
        {
            var run = Start(("foe.post", 60), ("foe.walker", 40), ("foe.bird", 7));
            run = run with { Kept = run.Kept.With("packs", new Listener.Packs(run.Stacks.ToDictionary(s => s.Id, s => s.Bodies * 10))) };
            var had = Bodies(run);
            for (var i = 0; i < 60; i++)
            {
                string Any() => run.Stacks[draw.Next(run.Stacks.Count)].Id;
                var others = View(run).Others;
                var reply = draw.Next(3) switch
                {
                    0 => G.Send(run, "legion.split", Give(new { stack = Any(), bodies = draw.Next(0, 30) })),
                    1 => G.Send(run, "legion.join", Give(new { stack = Any(), into = Any() })),
                    _ => G.Send(run, "legion.send", Give(new { stack = Any(), bodies = draw.Next(0, 30), legion = draw.Next(3) switch { 0 => "new", 1 when others.Count > 0 => others[draw.Next(others.Count)].Id, _ => null } })),
                };
                run = reply.Run!;
                Assert.Equal(had.OrderBy(x => x.Key), Bodies(run).OrderBy(x => x.Key));
                Assert.Equal(run.Stacks.Count, run.Stacks.Select(s => s.Id).Distinct().Count());
                Assert.All(run.Stacks, s => Assert.True(s.Bodies > 0));
                Assert.True(run.Stacks.GroupBy(s => s.Legion ?? "").All(g => g.Count() <= 8));
            }
            Assert.Equal(1070, run.Kept.Of<Listener.Packs>("packs")!.By.Values.Sum());
            Assert.Equal(G.Save(run), G.Save(G.Load(G.Save(run))));
        }
    }

    [Fact]
    public void Too_many_to_lead_obey_less_in_the_fight_and_the_page_said_so()
    {
        // Red 2 leads 200: the 80 free and 10 more at 20 each. 90 of 120 obey.
        var run = Start(("foe.post", 120));
        var told = View(run).Stacks.Single();
        Assert.Equal((80, 10, 30, 75m, 4m), (told.Covered, told.Led, told.Short, told.Control, told.Astray));
        Assert.Equal((200m, 200m), (View(run).Leaders[0].Leadership[0].Has, View(run).Leaders[0].Leadership[0].Used));
        Assert.Equal(75m, Fight(run).Live!.Fighters.Single(f => f.Build.Id == "stack-1").Stats.Control);
        // A point of the attribute its kind answers to leads five more; the preview of a command shows the same page.
        Assert.Equal(25, View(run.With(RunState.HeroId, x => x with { Scores = new Dictionary<string, int> { ["red"] = 3, ["blue"] = 1 } })).Stacks.Single().Short);
        Assert.Equal(20, ((LegionView)G.Preview(run, "legion.send", Give(new { stack = "stack-1", bodies = 10, legion = "new" })).Value!).Stacks.Single().Short);
        // No level and no gear make a body ask for more.
        Assert.Equal(told.Asks, View(run.With(RunState.HeroId, x => x with { Xp = 100_000, Worn = new[] { new Item("m", "item.mail", Rarity.Plain, 30, Array.Empty<string>()) } })).Stacks.Single().Asks);
    }

    static Person Someone(string id, int red) => new(id, id, "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = red, ["blue"] = 1 }, Worn = new[] { new Item("club", "item.club", Rarity.Plain, 1, Array.Empty<string>()) } };

    /// <summary>A commander pays for the two stacks they lead, gives only those what they give to troops, and when they fall only
    /// those waver.</summary>
    [Fact]
    public void Commanders_stand_in_the_fight_and_lead_two_stacks_each()
    {
        var run = Start(("foe.post", 40), ("foe.post", 40), ("foe.post", 60), ("foe.post", 10));
        run = run with { People = run.People.Append(Someone("ada", 12)).Append(Someone("bo", 1) with { Legion = Person.Resting }).ToArray() };
        // 80 are free and the hero leads 10 of the 70 others.
        Assert.Equal(60, View(run).Stacks.Sum(s => s.Short));
        Assert.Equal(("red", 0m, 20m), View(run).Stacks.First(s => s.Short > 0).Lacks.Select(l => (l.Id, l.Left, l.Asks)).Single());
        run = Do(run, "legion.lead", new { stack = "stack-3", who = "ada" });
        Assert.Equal(new[] { "stack-3" }, View(run).Leaders.Single(l => l.Id == "ada").Leads);
        // Ada's 1200 lead 60: nobody is left over.
        Assert.Equal((0, 1200m), (View(run).Stacks.Sum(s => s.Short), View(run).Leaders.Single(l => l.Id == "ada").Leadership[0].Used));
        run = Do(run, "legion.lead", new { stack = "stack-4", who = "ada" });
        Assert.Contains("nobody but the hero", No(run, "legion.lead", new { stack = "stack-1", who = "ada" }));
        Assert.Contains("who marches", No(run, "legion.lead", new { stack = "stack-1", who = "bo" }));
        run = Do(run, "legion.station", new { who = "bo", marches = true });
        Assert.Equal("The hero always marches.", No(run, "legion.station", new { who = "hero", marches = false }));

        var field = Fight(run).Live!;
        Fighter Of(string id) => field.Fighters.Single(f => f.Build.Id == id);
        Assert.Equal(new[] { "hero", "commander", "commander-2" }, field.Fighters.Take(3).Select(f => f.Name));
        Assert.True(Of("stack-3").IsManagedBy(Of("ada")) && Of("stack-1").IsManagedBy(Of("hero")) && !Of("stack-1").IsManagedBy(Of("ada")));
        // Ada goes to rest: her stacks are the hero's again.
        run = Do(run, "legion.station", new { who = "ada", marches = false });
        Assert.Equal((4, 60), (View(run).Leaders[0].Leads.Count, View(run).Stacks.Sum(s => s.Short)));
    }

    /// <summary>A commander who fell lives, rests in camp while two fights are fought, and then can march again.</summary>
    [Fact]
    public void A_commander_who_fell_misses_two_fights()
    {
        var run = Fight(Start(("foe.walker", 3)));
        run = Do(run with { People = run.People.Append(Someone("ada", 12) with { Legion = Person.Resting, Kept = Kept.Nothing.With(LegionPart.Name, new Recovering(run.Contract + 3, 2)) }).ToArray() }, "battle.leave", new { });
        for (var left = 2; left > 0; left--)
        {
            Assert.Equal(left, View(run).Leaders.Single(l => l.Id == "ada").Rests);
            Assert.Contains($"rests for {left} more", No(run, "legion.station", new { who = "ada", marches = true }));
            run = Do(Do(run, "contract.take", new { contract = run.Offers[0].Id }), "battle.leave", new { });
        }
        Assert.True(View(Do(run, "legion.station", new { who = "ada", marches = true })).Leaders.Single(l => l.Id == "ada").Marches);
    }

    /// <summary>A stack learns by fighting, whoever is behind the hero learns faster, and new ones water down what it knows.</summary>
    [Fact]
    public void Stacks_learn_and_newcomers_know_nothing()
    {
        var run = Start(("foe.post", 4)).With(RunState.HeroId, p => p with { Xp = 250 });
        Assert.Equal((1, 3), (View(run).Stacks[0].Level, run.Hero.Level(C)));
        run = Fight(run);
        while (run.Live!.Outcome == Outcome.None) run = G.Send(run, "battle.act", Give(Greedy.Choose(run.Live))).Run!;
        run = Do(run, "battle.leave", new { });
        // Two levels behind, at a quarter more for each.
        Assert.Equal(run.News!.Xp * 3 / 2, run.Stacks[0].Xp);
        var (bodies, xp) = (run.Stacks[0].Bodies, run.Stacks[0].Xp);
        // Those who split off know the same, and all of them together as well.
        run = Do(run, "legion.split", new { stack = "stack-1", bodies = 1 });
        Assert.All(run.Stacks, s => Assert.Equal(xp, s.Xp));
        run = Do(run, "legion.join", new { stack = run.Stacks[1].Id, into = "stack-1" });
        Assert.Equal((bodies, xp), (run.Stacks.Single().Bodies, run.Stacks.Single().Xp));
        Assert.Equal(new Stack("s", "foe.post", 6) { Xp = xp * bodies / 6 }, new Stack("s", "foe.post", bodies) { Xp = xp }.Joined(6 - bodies, 0));
        // Beaten enemies come as they were.
        var offer = View(run).After!.Yielded!;
        Assert.Equal(3, offer.Level);
    }

    static RunState Fight(RunState run) => Do(Do(run with { Spoils = new Spoils(new[] { run.Hero.Worn[0] with { Id = "spare" } }) }, "drop.take", new { item = "spare" }) is var camp ? camp : run, "contract.take", new { contract = camp.Offers[0].Id });

    [Fact]
    public void The_dead_stay_dead_and_beaten_enemies_ask_to_come_along()
    {
        var run = Fight(Start(("foe.walker", 3)));
        while (run.Live!.Outcome == Outcome.None) run = G.Send(run, "battle.act", Give(Greedy.Choose(run.Live))).Run!;
        Assert.Equal(Outcome.Won, run.Live.Outcome);
        var (left, beaten) = (run.Live.Fighters.Single(f => f.Build.Id == "stack-1").Bodies, run.Live.Fighters.Where(f => f.Side == Side.Enemy).MaxBy(f => f.StartBodies)!);
        run = Do(run, "battle.leave", new { });
        Assert.Equal(left, run.Stacks.Sum(s => s.Bodies));
        var after = View(run).After!;
        Assert.Equal(3 - left, after.Fell.Sum(f => f.Bodies));
        Assert.Equal((beaten.Build.Species, 1), (after.Yielded!.Kind, after.Yielded.Bodies));
        run = Do(run, "legion.accept", new { bodies = 1 });
        Assert.Equal(left + 1, run.Stacks.Sum(s => s.Bodies));
        Assert.Equal("Nobody asks to march with you.", No(run, "legion.accept", new { bodies = 1 }));
    }

    /// <summary>A stack that is hardly led may walk away, as often as the page said, and a loaded save changes nothing.</summary>
    [Fact]
    public void Whoever_is_hardly_led_leaves_as_often_as_it_was_told()
    {
        var gone = 0;
        const int Fights = 400;
        for (var seed = 1UL; seed <= Fights; seed++)
        {
            // Nothing free and little led: control at its least, a quarter.
            var run = Fight(Start(("foe.post", 1000)) with { Seed = seed });
            Assert.Equal(50, View(Start(("foe.post", 1000))).Stacks.Single().Leaves);
            var (once, again) = (Do(run, "battle.leave", new { }), Do(G.Load(G.Save(run)), "battle.leave", new { }));
            Assert.Equal(G.Save(once), G.Save(again));
            if (once.Stacks.Count == 0) gone++;
        }
        Assert.InRange(gone, Fights * 42 / 100, Fights * 58 / 100);
    }
}
