using System.Text.Json;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>A legion's standard: what it is cut for, who carries it, what is told on it, and how it is lost.</summary>
public class StandardTests
{
    static readonly (LegionPart Legion, StandardPart Standard) Parts = (new(), new());
    static readonly RpgContent C = RpgContent.Load(Path.Combine(AppContext.BaseDirectory, "Fixture"), Parts.Legion, Parts.Standard);
    static readonly Game G = new(C, () => 1, t => new LegionGamePart(Parts.Legion, t), t => new StandardPart(Parts.Standard, t));

    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, Give(give));
        Assert.Null(reply.Refusal);
        return G.Load(G.Save(reply.Run!));
    }
    static string No(RunState run, string command, object give) => G.Send(run, command, Give(give)).Refusal!;
    static StandardView View(RunState run) => (StandardView)G.Read(run, "standard").Value!;
    static Person Someone(string id) => new(id, id, "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 } };
    static RunState Camp() => Do(new RunState { Seed = 5, People = new[] { Someone(RunState.HeroId), Someone("ada") }, Goods = new SortedDictionary<string, int> { ["good.hide"] = 5, ["good.tusk"] = 3 } }.WithStack("foe.walker", 3)
        with { Spoils = new Spoils(new[] { new Item("spare", "item.club", Rarity.Plain, 1, Array.Empty<string>()) }) }, "drop.take", new { item = "spare" });
    static (int Hp, int Armour) Of(RunState run, string who) => G.Rules.Stats(run.Meet(G.Rules, run.Offers[0].Fight).Warband.Select(p => p.Build).Single(b => b.Id == who)) is var s ? ((int)s.BodyHp, (int)s.Armour) : default;

    static RunState Fight(RunState run, bool win, string? falls = null)
    {
        run = Do(run, "contract.take", new { contract = run.Offers[0].Id });
        foreach (var f in run.Live!.Fighters.Where(f => win ? f.Side == Side.Enemy : f.Build.Id == falls)) typeof(Fighter).GetProperty(nameof(Fighter.Hp))!.SetValue(f, 0);
        var story = new FightStory(run.Battle!.Fight, win ? Outcome.Won : Outcome.Lost, 3, 50, 0, 0, Array.Empty<Fallen>(), run.Live.Fighters.Select(f => new Remains(f.Name, f.Build.Name, f.Build.Species, f.Side, f.Build.Unique || f.Side == Side.Enemy, f.StartBodies, f.Fell ? 0 : f.Bodies, false)).ToArray());
        var after = new StandardPart(Parts.Standard, new GameTable(G.Rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => Array.Empty<IGamePart>())).Ended(run, story, run with { Battle = null, Live = null, Taken = null, Offers = new[] { run.Taken! } });
        return G.Load(G.Save(after));
    }

    [Fact]
    public void Everybody_who_marches_fights_under_it_and_what_was_done_can_be_sewn_on()
    {
        var run = Camp();
        var bare = Of(run, "stack-1");
        Assert.Contains("no standard", No(run, "standard.sew", new { ribbon = "ribbon.green" }));
        run = Do(run, "standard.raise", new { pattern = "pattern.wall", who = "ada", name = "Old Grey" });
        Assert.Equal((("Old Grey", "ada"), 3), ((View(run).Name!, View(run).Bearer!), run.Goods["good.hide"]));
        Assert.All(new[] { "stack-1", "ada", RunState.HeroId }, who => Assert.Equal(2, Of(run, who).Armour - Of(Camp(), who).Armour));
        // It flies only while whoever carries it marches.
        Assert.Equal(bare, Of(Do(run, "legion.station", new { who = "ada", marches = false }), "stack-1"));

        Assert.Contains("1 more such deeds", No(run, "standard.sew", new { ribbon = "ribbon.green" }));
        run = Do(Fight(run, win: true), "standard.sew", new { ribbon = "ribbon.green" });
        Assert.Equal((bare.Hp * 3 / 2, 2), (Of(run, "stack-1").Hp, run.Goods["good.tusk"]));
        // The second rank takes two deeds more, and twice the goods.
        Assert.Equal((1, 1, 3, 2), View(run).Ribbons.Select(r => (r.Rank, r.Done, r.For!.Value, r.Needs.Single().Needs)).Single());
        // Cut anew it keeps its ribbons.
        run = Do(run, "standard.raise", new { pattern = "pattern.hunt", who = "ada" });
        Assert.Equal((bare.Hp * 3 / 2, bare.Armour, "Old Grey"), (Of(run, "stack-1").Hp, Of(run, "stack-1").Armour, View(run).Name));
    }

    [Fact]
    public void It_is_taken_when_its_bearer_falls_in_a_lost_fight_and_the_cloth_can_be_won_back()
    {
        var run = Do(Fight(Do(Camp(), "standard.raise", new { pattern = "pattern.wall", who = "ada" }), win: true), "standard.sew", new { ribbon = "ribbon.green" });
        // Lost, but whoever carried it stood.
        Assert.Null(View(Fight(run, win: false, falls: RunState.HeroId)).Taken);
        run = Fight(run, win: false, falls: "ada");
        Assert.NotNull(View(run).Taken);
        Assert.Equal((false, 0, 0), (View(run).Flies, View(run).Ribbons.Single().Rank, View(run).Ribbons.Single().Done));
        Assert.Contains("no standard", No(run, "standard.bear", new { who = "hero" }));
        run = Fight(run, win: true);
        Assert.Equal((null, true), (View(run).Taken, View(run).Flies));
    }
}
