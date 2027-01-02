using System.Text.Json;
using Keepverse.World;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Quests read the land and the chronicle, and change neither.</summary>
public class QuestTests
{
    static readonly JsonElement Records = JsonDocument.Parse("""
        [ { "id": "quest.fell", "name": "fell", "text": "-", "only": "-", "asks": "fell", "share": 50, "days": 5, "pays": [{ "good": "good.charm", "count": 2 }] },
          { "id": "quest.bring", "name": "bring", "text": "-", "only": "-", "asks": "bring", "share": 50, "days": 5, "pays": [{ "joins": "foe.post", "count": 4 }] } ]
        """).RootElement;
    static GameTable _table = null!;
    static readonly Game G = new(Small.Rules.Content, () => 1, LandPart.With(LandPartTests.World), t => QuestPart.With(LandPartTests.World, Records)(_table = t));
    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Do(RunState run, string command, object? give = null) { var r = G.Send(run, command, Give(give ?? new { })); Assert.Null(r.Refusal); return r.Run!; }
    static QuestsView Quests(RunState run) => (QuestsView)G.Read(run, "quests").Value!;
    static RunState Start() => new() { Seed = 5, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 9, ["blue"] = 1 }, Worn = new[] { Small.Item("club") } } } };

    static Chronicle Told(RunState run) => run.Kept.Of<Chronicle>("chronicle") ?? new Chronicle();
    static readonly FactKind Fight = new("fight", new[] { "rounds", "spared", "fell", "lost", "escaped", "dodged", "walled" }, new[] { "result", "from", "title", "foe", "opening", "captain" });

    /// <summary>A fight on the land in which so many boars fell, as the chronicle has it.</summary>
    static RunState Felled(RunState run, int fell) => run with
    {
        Kept = run.Kept.With("chronicle", Told(run).Write(Fight, $"fight/{fell}", 2, "A", new[] { "hero", "foe.boar" },
            Fight.Numbers.ToDictionary(n => n, n => n == "fell" ? fell : 0), new Dictionary<string, string> { ["result"] = "won", ["from"] = "map", ["title"] = "-", ["foe"] = "foe.boar", ["opening"] = "", ["captain"] = "" }, new[] { Chronicle.Everyone })),
    };

    [Fact]
    public void They_ask_for_what_the_land_can_give_count_from_the_day_it_was_taken_and_pay_once()
    {
        Assert.Equal((0, "Nobody asks for anything yet. Go out and see the land first."), (Quests(Start()).Quests.Count, Quests(Start()).Nothing));
        var run = Do(Do(Start(), "land.enter"), "land.leave");
        var bodies = run.Kept.Of<LandPart.Kept>("map")!.World.Of(Kinds.Wild).Sum(p => p[Marching.Bodies]);
        var fell = Quests(run).Quests.Single(q => q.Asks == "fell");
        Assert.Equal(("offered", 0, (bodies + 1) / 2), (fell.State, fell.Have, fell.Need));
        // Those who fell before anybody asked count for nothing.
        run = Do(Felled(run, fell.Need + 1), "quest.take", new { quest = fell.Id });
        Assert.Equal("open", Quests(run).Quests.Single(q => q.Id == fell.Id).State);
        Assert.Equal($"Not yet: 0 of {fell.Need}.", G.Send(run, "quest.close", Give(new { quest = fell.Id })).Refusal);
        run = G.Load(G.Save(Felled(run, fell.Need)));
        Assert.Equal("ready", Quests(run).Quests.Single(q => q.Id == fell.Id).State);
        run = Do(run, "quest.close", new { quest = fell.Id });
        Assert.Equal(2, run.Goods["good.charm"]);
        Assert.DoesNotContain(Quests(run).Quests, q => q.Id == fell.Id);
        Assert.Equal("You have promised nobody that.", G.Send(run, "quest.close", Give(new { quest = fell.Id })).Refusal);
        Assert.Equal(new[] { "given", "kept" }, Told(run).Facts.Where(f => f.Kind == "quest").Select(f => f.Words["result"]));
    }

    [Fact]
    public void What_is_brought_is_given_away_and_who_was_won_over_comes_along()
    {
        var run = Do(Do(Start(), "land.enter"), "land.leave");
        var bring = Quests(run).Quests.Single(q => q.Asks == "bring");
        var of = Small.Rules.Content.Goods.All.Single(g => g.Name == bring.Of).Id;
        // Nobody waits for it before a word is given.
        Assert.Empty(_table.Awaited(run));
        run = Do(run, "quest.take", new { quest = bring.Id });
        Assert.Equal(new Pledged(of, bring.Need, 5), Assert.Single(_table.Awaited(run)));
        run = Do(run with { Goods = new Dictionary<string, int> { [of] = bring.Need + 1 } }, "quest.close", new { quest = bring.Id });
        Assert.Equal((1, 4), (run.Goods[of], run.Stacks.Single(s => s.Species == "foe.post").Bodies));
    }

    static RunState Later(RunState run, int days)
    {
        var kept = run.Kept.Of<LandPart.Kept>("map")!;
        return run with { Kept = run.Kept.With("map", kept with { World = kept.World with { Day = kept.World.Day + days } }) };
    }

    [Fact]
    public void A_lapsed_promise_still_tells_what_one_has()
    {
        var run = Do(Do(Start(), "land.enter"), "land.leave");
        var bring = Quests(run).Quests.Single(q => q.Asks == "bring");
        run = Do(run, "quest.take", new { quest = bring.Id });
        var of = Small.Rules.Content.Goods.All.Single(g => g.Name == bring.Of).Id;
        var late = Quests(Later(run with { Goods = new Dictionary<string, int> { [of] = 1 } }, 6)).Quests.Single(q => q.Id == bring.Id);
        Assert.Equal(("over", 1), (late.State, late.Have));
        // Crossing it off takes nothing of it.
        Assert.Equal(1, Do(Later(run with { Goods = new Dictionary<string, int> { [of] = 1 } }, 6), "quest.close", new { quest = bring.Id }).Goods[of]);
    }

    [Fact]
    public void Who_sets_out_is_told_how_long_it_takes_and_which_word_would_break()
    {
        var run = Do(Do(Start(), "land.enter"), "land.leave");
        var bring = Quests(run).Quests.Single(q => q.Asks == "bring");
        run = Do(run, "quest.take", new { quest = bring.Id });
        var takes = LandPartTests.World.Tuning.Away;
        Assert.Equal((takes, 7), (Quests(run).Takes, Quests(run).Shuns));
        IReadOnlyList<string> Warned(int left) => ((CampView)G.Read(Later(run, 5 - left), "camp").Value!).Warnings;
        Assert.Empty(Warned(2 * takes));
        Assert.EndsWith($"they wait {takes} more days.", Assert.Single(Warned(takes)));
        Assert.EndsWith($"a contract takes {takes}. Take one now and it is broken.", Assert.Single(Warned(takes - 1)));
        Assert.Empty(Warned(-1));
    }

    [Fact]
    public void Whoever_is_late_can_only_cross_it_off()
    {
        var run = Do(Do(Start(), "land.enter"), "land.leave");
        var fell = Quests(run).Quests.Single(q => q.Asks == "fell");
        run = Do(run, "quest.take", new { quest = fell.Id });
        var kept = run.Kept.Of<LandPart.Kept>("map")!;
        run = run with { Kept = run.Kept.With("map", kept with { World = kept.World with { Day = kept.World.Day + 6 } }) };
        // Done in time and told late is done.
        Assert.Equal("ready", Quests(Felled(run, fell.Need)).Quests.Single(q => q.Id == fell.Id).State);
        Assert.Equal("over", Quests(run).Quests.Single(q => q.Id == fell.Id).State);
        run = Do(run, "quest.close", new { quest = fell.Id });
        Assert.Equal((false, "broken"), (run.Goods.ContainsKey("good.charm"), Told(run).Facts[^1].Words["result"]));
        Assert.Equal((0, "You broke your word. Nobody asks you for anything for 7 days."), (Quests(run).Quests.Count, Quests(run).Nothing));
    }
}
