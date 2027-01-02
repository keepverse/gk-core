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
    /// <summary>A fight against archers in which the player does nothing, and so loses everybody.</summary>
    static RunState LostFight(RunState run)
    {
        run = run with { Offers = run.Offers.Select(o => o with { Fight = o.Fight with { Late = null, Foes = o.Fight.Foes.Take(1).Select(f => f with { Species = "foe.archer", Bodies = 60, At = new(0, 0) }).ToArray() } }).ToArray() };
        run = Do(run, "contract.take", new { contract = run.Offers[0].Id });
        while (run.Live!.Outcome == Outcome.None) run = G.Send(run, "battle.act", Give(BattleCommand.End)).Run!;
        return Do(run, "battle.leave", new { });
    }
    static WoundsView View(RunState run) => (WoundsView)G.Read(run, "wounds").Value!;

    [Fact]
    public void A_wound_takes_health_and_heals_with_rest_or_souls()
    {
        var run = Start(new Wound(2, 0), null);
        Assert.Equal((70, 100), (G.Rules.Stats(run.HeroBuild(G.Rules)).MaxHp, G.Rules.Stats(run.BuildOf(G.Rules, run.People[1])).MaxHp));
        Assert.Equal((RunState.HeroId, 2, 9, false, 100), View(run).Hurt.Select(w => (w.Who, w.Tier, w.Until, w.Deadly, w.Price)).Single());
        // Two rests of three nights make it a light one, a third heals it. Meanwhile others take the best of the board, and always leave one.
        var rested = Do(Do(run, "camp.rest", new { }), "camp.rest", new { });
        Assert.Equal((1, 3, run.Contract), (View(rested).Hurt.Single().Tier, View(rested).Hurt.Single().Until, rested.Contract));
        Assert.Equal(run.Offers.Take(Math.Max(1, run.Offers.Count - 2)).Select(o => o.Id), rested.Offers.Select(o => o.Id));
        Assert.Empty(View(Do(rested, "camp.rest", new { })).Hurt);
        // Or at once, for a price.
        var tended = Do(run, "wound.tend", new { who = RunState.HeroId });
        Assert.Equal((1, 400), (View(tended).Hurt.Single().Tier, Purse.Of(tended)));
        Assert.Contains("is well", G.Send(run, "wound.tend", Give(new { who = "ada" })).Refusal);
    }

    [Fact]
    public void Whoever_falls_with_a_mortal_wound_dies_and_what_they_wore_stays_on_the_field()
    {
        var run = LostFight(Start(null, new Wound(3, 0)));
        var grave = Assert.Single(View(run).Graves);
        Assert.Equal(("ada", true, 1), (grave.Name, grave.By is not null, run.People.Count));
        Assert.Equal(2, View(run).Hurt.Single().Tier);
        Assert.Equal(("club-ada", "ada"), run.Lost.Select(i => (i.Id, i.Once!)).Single());
        // The page knows whom to bid farewell, and where their things are.
        Assert.Equal((LeftView.Field, "club-ada"), grave.Left.Select(l => (l.Where, l.Item.Id)).Single());
        Assert.Equal(new[] { "ada" }, View(run).New);
        run = Do(run, "camp.rest", new { });
        Assert.Equal(new[] { "ada" }, View(run).New);
        run = Do(run, "wound.farewell", new { });
        Assert.Empty(View(run).New);
        Assert.Single(View(run).Graves);
    }

    /// <summary>The press would be a cure otherwise.</summary>
    [Fact]
    public void Nobody_who_is_hurt_is_given_away()
    {
        var part = new WoundPart(Parts.Wounds, new GameTable(G.Rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => Array.Empty<IGamePart>()));
        Assert.Contains("is hurt", part.Keeps(Start(null, new Wound(1, 0)), "ada"));
        Assert.Null(part.Keeps(Start(new Wound(1, 0), null), "ada"));
    }

    /// <summary>A night on the land heals who was left in camp and wears down who walks with a wound.</summary>
    [Fact]
    public void Nights_heal_in_camp_and_hurt_on_the_way()
    {
        var run = Start(new Wound(2, 0), new Wound(2, 0)).With("ada", p => p with { Legion = Person.Resting });
        var part = new WoundPart(Parts.Wounds, new GameTable(G.Rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => Array.Empty<IGamePart>()));
        // Whoever would not live through the nights of a contract is told so before it is taken.
        Assert.Equal(new[] { true, false }, new[] { 6, 5 }.Select(since => View(Start(new Wound(3, since) { Marching = true }, null)).Hurt.Single().Doomed));
        RunState Nights(int from) => Enumerable.Range(from, 9).Aggregate(run, (now, day) => part.Night(now, new(day, NightSpent.Land, Water: true, Rested: false)));
        run = Nights(1);
        Assert.Equal((RunState.HeroId, 3), View(run).Hurt.Select(w => (w.Who, w.Tier)).Single());
        run = Nights(10);
        Assert.Equal(("hero, who you were, is dead. The tale waits here.", ""), (run.Over, View(run).Graves.Single().Where));
    }

    [Fact]
    public void The_tale_stops_when_the_player_dies_and_can_still_be_read()
    {
        var run = LostFight(Start(new Wound(3, 0), null));
        Assert.Equal("hero, who you were, is dead. The tale waits here.", G.Send(run, "camp.rest", Give(new { })).Refusal);
        Assert.Null(G.Send(run, "save.open", Give(new { })).Refusal);
        Assert.Equal("hero", Assert.Single(View(run).Graves).Name);
        Assert.NotNull(G.Read(run, "legion").Value);
    }
}
