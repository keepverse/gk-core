using System.Text.Json;
using Keepverse.Roster;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>The altar in the game: souls come from the fallen and from nowhere else, and call people and bodies.</summary>
public class AltarTests
{
    static readonly (LegionPart Legion, AltarPart Altar) Parts = (new(), new());
    static readonly RpgContent C = RpgContent.Load(Path.Combine(AppContext.BaseDirectory, "Fixture"), Parts.Legion, Parts.Altar);
    static readonly Game G = new(C, () => 1, t => new LegionGamePart(Parts.Legion, t), t => new AltarPart(Parts.Altar, t));

    static RunState Start(int souls, int bodies = 3) => (new RunState
    {
        Seed = 5,
        People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 2, ["blue"] = 1 }, Worn = new[] { new Item("club", "item.club", Rarity.Plain, 1, Array.Empty<string>()) } } },
    }.WithStack("foe.walker", bodies)) is var run ? Purse.Gains(run, souls) : null!;

    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, Give(give));
        Assert.Null(reply.Refusal);
        return G.Load(G.Save(reply.Run!));
    }
    static string No(RunState run, string command, object give) => G.Send(run, command, Give(give)).Refusal!;
    static AltarView View(RunState run) => (AltarView)G.Read(run, "altar").Value!;
    static IReadOnlyList<PersonView> People(RunState run) => (IReadOnlyList<PersonView>)G.Read(run, "people").Value!;

    [Fact]
    public void Whoever_falls_leaves_a_soul_and_it_calls_bodies_of_its_kind()
    {
        var run = Start(0) with { Spoils = new Spoils(new[] { new Item("spare", "item.club", Rarity.Plain, 1, Array.Empty<string>()) }) };
        run = Do(run, "drop.take", new { item = "spare" });
        Assert.Contains("no soul of that kind", No(run, "altar.bodies", new { species = "foe.walker", bodies = 1 }));
        run = Do(run, "contract.take", new { contract = run.Offers[0].Id });
        while (run.Live!.Outcome == Outcome.None) run = G.Send(run, "battle.act", Give(Greedy.Choose(run.Live))).Run!;
        var fallen = run.Live.Fighters.Where(f => f.Side == Side.Enemy).ToArray();
        var bodies = fallen.Sum(f => f.StartBodies - (f.Fell ? 0 : f.Bodies));
        run = Do(run, "battle.leave", new { });
        // Whoever only went down and asks to come along left no soul.
        bodies -= ((LegionView)G.Read(run, "legion").Value!).After!.Yielded!.Bodies;
        Assert.Equal(20 * bodies, View(run).Souls);
        Assert.Equal((bodies, 20 * bodies), (View(run).Last.Sum(x => x.Bodies), View(run).Last.Sum(x => x.Souls)));

        // One costs twice its own souls.
        run = Purse.Gains(run, 100);
        var offer = View(run).Bodies[0];
        Assert.Equal(40, offer.Price);
        var had = run.Stacks.Sum(s => s.Bodies);
        // What one more would do to the legion can be seen before it is paid.
        var then = (LegionView)G.Preview(run, "altar.bodies", Give(new { species = offer.Kind, bodies = 1 }), "legion").Value!;
        Assert.Equal(had + 1, then.Stacks.Sum(s => s.Bodies));
        run = Do(run, "altar.bodies", new { species = offer.Kind, bodies = 1 });
        Assert.Equal((had + 1, 20 * bodies + 60), (run.Stacks.Sum(s => s.Bodies), View(run).Souls));
        Assert.Contains("you have", No(run, "altar.bodies", new { species = offer.Kind, bodies = 50 }));
    }

    [Fact]
    public void A_call_brings_people_who_rest_in_camp_at_level_one()
    {
        var run = Do(Start(1000), "altar.call", new { rite = "open", count = 10 });
        Assert.Equal((910, 11), (View(run).Souls, run.People.Count));
        var came = run.People.Skip(1).ToArray();
        Assert.All(came, p => Assert.Equal((1, Person.Resting, 0), (p.Level(C), p.Legion, p.PointsLeft(C))));
        Assert.Equal(10, came.Select(p => p.Id).Distinct().Count());
        Assert.Equal(11, run.People.Select(p => p.Name).Distinct().Count());
        Assert.All(People(run).Skip(1), p => Assert.Equal("open", p.From));
        Assert.Contains(came, p => C.Species[p.Species].Rarity >= Rung.Cultivated);
        // One of them marches, leads, is named, held fast, and has a page of their own like the hero.
        var who = came[0].Id;
        run = Do(run, "legion.station", new { who, marches = true });
        run = Do(run, "legion.lead", new { stack = "stack-1", who });
        run = Do(run, "person.name", new { who, name = "Old Friend" });
        run = Do(run, "person.lock", new { who });
        Assert.Equal(("Old Friend", true, true), People(run).Where(p => p.Id == who).Select(p => (p.Name, p.Locked, p.Marches)).Single());
        Assert.Equal("Old Friend", ((HeroView)G.Read(run, "hero/" + who).Value!).Hero.Name);
        Assert.Equal("There is nobody of that name.", G.Read(run, "hero/nobody").Refusal);
    }

    [Fact]
    public void The_counters_are_shown_and_kept_and_a_loaded_save_calls_the_same()
    {
        var run = Start(1_000_000);
        for (var i = 0; i < 200; i++)
        {
            var sure = View(run).Rungs.Where(r => r.SureIn is not null).ToDictionary(r => r.Id, r => r.SureIn!.Value);
            Assert.All(sure.Values, n => Assert.True(n >= 1));
            var (once, again) = (Do(run, "altar.call", new { rite = "leaning", count = 1 }), Do(G.Load(G.Save(run)), "altar.call", new { rite = "leaning", count = 1 }));
            Assert.Equal(G.Save(once), G.Save(again));
            if (sure[nameof(Rung.Heirloom)] == 1) Assert.True(C.Species[once.People[^1].Species].Rarity >= Rung.Heirloom);
            if (sure[nameof(Rung.Sunwoven)] == 1) Assert.True(C.Species[once.People[^1].Species].Rarity >= Rung.Sunwoven);
            // Names run out in so small a pack, so nobody stays.
            run = once with { People = once.People.Take(1).ToArray() };
        }
        Assert.InRange(View(run).Rungs.Sum(r => r.Each), 99.9m, 100.1m);
    }

    /// <summary>The very first who answers is somebody to be glad of; after that the chances are what the page says.</summary>
    [Fact]
    public void The_first_who_answers_is_never_of_the_commonest()
    {
        Assert.Equal("cultivated", View(Start(100)).First);
        // It asks for half, and it says so before.
        var called = Do(Start(100), "altar.call", new { rite = "open", count = 1 });
        Assert.Equal((View(Start(100)).Rites[0].One, 2 * View(Start(100)).Rites[0].One), (100 - View(called).Souls, View(called).Rites[0].One));
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var run = Do(Start(100) with { Seed = seed }, "altar.call", new { rite = "open", count = 1 });
            Assert.True(run.People[^1].Origin!.Rarity >= Rung.Cultivated);
            Assert.Null(View(run).First);
        }
    }

    [Fact]
    public void A_body_becomes_somebody()
    {
        var run = Do(Start(100), "altar.promote", new { stack = "stack-1" });
        Assert.Equal((2, 40, "foe.walker", 1), (run.Stacks.Single().Bodies, View(run).Souls, run.People[1].Species, run.People[1].Level(C)));
        Assert.Contains("one of your", People(run)[1].From);
        Assert.Contains("you have 40", No(run, "altar.promote", new { stack = "stack-1" }));
    }
}
