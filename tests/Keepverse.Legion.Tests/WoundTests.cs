using System.Text.Json;
using Keepverse.Roster;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>Wounds in the game: they weaken, heal with rest or souls, and kill whoever is left with one too long.</summary>
public class WoundTests
{
    static readonly (LegionPart Legion, WoundPart Wounds) Parts = (new(), new());
    static readonly RpgContent C = RpgContent.Load(Path.Combine(AppContext.BaseDirectory, "Fixture"), Parts.Legion, Parts.Wounds);
    static readonly Game G = new(C, () => 1, t => new LegionGamePart(Parts.Legion, t), t => new WoundPart(Parts.Wounds, t));

    static Person Someone(string id, Wound? wound) => new(id, id, "kin.plain")
    {
        Scores = new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, Worn = new[] { new Item("club-" + id, "item.club", Rarity.Plain, 1, Array.Empty<string>()) },
        Kept = wound is null ? Kept.Nothing : Kept.Nothing.With(WoundPart.Name, wound),
    };

    static RunState Start(Wound? hero, Wound? ada) => Do(Purse.Gains(new RunState { Seed = 5, People = new[] { Someone(RunState.HeroId, hero), Someone("ada", ada) } }.WithStack("foe.walker", 3), 500)
        with { Spoils = new Spoils(new[] { new Item("spare", "item.club", Rarity.Plain, 1, Array.Empty<string>()) }) }, "drop.take", new { item = "spare" });

    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, Give(give));
        Assert.Null(reply.Refusal);
        return G.Load(G.Save(reply.Run!));
    }
    static RunState FightAndLeave(RunState run) => Do(Do(run, "contract.take", new { contract = run.Offers[0].Id }), "battle.leave", new { });
    static WoundsView View(RunState run) => (WoundsView)G.Read(run, "wounds").Value!;

    [Fact]
    public void A_wound_takes_health_and_heals_with_rest_or_souls()
    {
        var run = Start(new Wound(2, 0), null);
        Assert.Equal((70, 100), (G.Rules.Stats(run.HeroBuild(G.Rules)).MaxHp, G.Rules.Stats(run.BuildOf(G.Rules, run.People[1])).MaxHp));
        Assert.Equal((RunState.HeroId, 2, 3, false, 100), View(run).Hurt.Select(w => (w.Who, w.Tier, w.Until, w.Deadly, w.Price)).Single());
        // Two rests make it a light one, a third heals it; the board is another one each time.
        var rested = Do(Do(run, "camp.rest", new { }), "camp.rest", new { });
        Assert.Equal((1, 1, run.Contract + 2), (View(rested).Hurt.Single().Tier, View(rested).Hurt.Single().Until, rested.Contract));
        Assert.Empty(View(Do(rested, "camp.rest", new { })).Hurt);
        // Or at once, for a price.
        var tended = Do(run, "wound.tend", new { who = RunState.HeroId });
        Assert.Equal((1, 400), (View(tended).Hurt.Single().Tier, Purse.Of(tended)));
        Assert.Contains("is well", G.Send(run, "wound.tend", Give(new { who = "ada" })).Refusal);
    }

    [Fact]
    public void Whoever_marches_on_with_a_mortal_wound_dies_and_what_they_wore_stays_on_the_field()
    {
        var run = FightAndLeave(Start(null, new Wound(3, 2) { Marching = true }));
        var grave = Assert.Single(View(run).Graves);
        Assert.Equal(("ada", (string?)null, 1), (grave.Name, grave.By, run.People.Count));
        Assert.Equal(("club-ada", "ada"), run.Lost.Select(i => (i.Id, i.Once!)).Single());
        // The page knows who is newly dead, and where their things are.
        Assert.Equal((LeftView.Field, "club-ada"), grave.Left.Select(l => (l.Where, l.Item.Id)).Single());
        Assert.Equal(new[] { "ada" }, View(run).New);
        run = Do(run, "camp.rest", new { });
        Assert.Empty(View(run).New);
        Assert.Single(View(run).Graves);
    }

    /// <summary>A day on the land heals who stayed in camp and wears down who walks with a wound.</summary>
    [Fact]
    public void Days_heal_in_camp_and_hurt_on_the_way()
    {
        var run = Start(new Wound(2, 0), new Wound(2, 0)).With("ada", p => p with { Legion = Person.Resting });
        var part = new WoundPart(Parts.Wounds, new GameTable(G.Rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => Array.Empty<IGamePart>()));
        for (var day = 0; day < 3; day++) run = part.Passed(run, camped: false);
        Assert.Equal((RunState.HeroId, 3), View(run).Hurt.Select(w => (w.Who, w.Tier)).Single());
        for (var day = 0; day < 3; day++) run = part.Passed(run, camped: false);
        Assert.Equal(("hero is dead. This tale is over.", ""), (run.Over, View(run).Graves.Single().Where));
    }

    [Fact]
    public void The_tale_ends_with_the_hero_and_can_still_be_read()
    {
        var run = FightAndLeave(Start(new Wound(3, 2) { Marching = true }, null));
        Assert.Equal("hero is dead. This tale is over.", G.Send(run, "camp.rest", Give(new { })).Refusal);
        Assert.Equal("hero", Assert.Single(View(run).Graves).Name);
        Assert.NotNull(G.Read(run, "legion").Value);
    }
}
