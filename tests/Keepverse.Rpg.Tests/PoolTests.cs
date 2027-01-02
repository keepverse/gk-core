using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>What a body can spend, what it does to it to have little left, and that no record can make that last for ever.</summary>
public class PoolTests
{
    static RpgContent With(Action<string, JsonNode>? change = null) => RpgContent.Parse(RpgContent.Files.ToDictionary(f => f, f =>
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(Small.Folder, f + ".json")))!;
        change?.Invoke(f, json);
        return json.ToJsonString();
    }));

    static JsonNode Of(JsonNode list, string id) => list.AsArray().First(x => x!["id"]!.GetValue<string>() == id)!;

    static RunState Start(Game g, int red = 3) => g.Load(g.Save(new RunState
    {
        Seed = 1, Offers = Array.Empty<Offer>(), Spoils = new Spoils(new[] { Small.Item("coin") }), People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = red, ["blue"] = 1 }, Worn = new[] { Small.Item("club") } } },
    }.WithStack("foe.post", 4)));

    static RunState Less(RunState run, string who, string pool, int by) => PoolState.Of(run).With(who, PoolState.Of(run, who)!.Moved(pool, -by)).In(run);
    static (int Left, int Most) Left(RunState run, string who, string pool) => PoolState.Of(run, who)!.By[pool] is var f ? (f.Left, f.Most) : default;
    static HeroView Hero(Game g, RunState run) => (HeroView)g.Read(run, "hero").Value!;

    [Fact]
    public void A_seventh_pool_is_a_record_and_no_code()
    {
        var content = With((file, json) =>
        {
            if (file == "pools") json.AsArray().Add(JsonNode.Parse("""{ "id": "wonder", "tag": "Wonder", "name": "Wonder", "text": "-", "only": "-", "most": 20, "back": 7, "inFight": 2, "low": { "below": 50, "status": "status.dull" }, "empty": { "status": "status.blank" } }"""));
            if (file == "attributes") Of(json, "red")["perPoint"]!.AsArray().Add(JsonNode.Parse("""{ "number": "most", "op": "flat", "amount": 10, "for": ["Wonder"] }"""));
            if (file != "statuses") return;
            json.AsArray().Add(JsonNode.Parse("""{ "id": "status.dull", "only": "-", "name": "Dull", "text": "-", "bad": true, "max": 1, "stacking": "stronger", "gifts": [{ "number": "speed", "op": "flat", "amount": -3 }] }"""));
            json.AsArray().Add(JsonNode.Parse("""{ "id": "status.blank", "only": "-", "name": "Blank", "text": "-", "bad": true, "max": 1, "stacking": "stronger", "gifts": [{ "number": "speed", "op": "flat", "amount": -9 }, { "number": "back", "op": "flat", "amount": -1, "for": ["Breath"] }] }"""));
        });
        var game = new Game(content, () => 1);
        var run = Start(game);
        // Who has an attribute that feeds it can have more, with a name or without, and everybody comes full.
        Assert.Equal(((50, 50), (50, 50)), (Left(run, "hero", "wonder"), Left(run, "stack-1", "wonder")));
        var (stats, wonder) = (game.Rules.Stats(run.HeroBuild(game.Rules)), content.Pools["wonder"]);
        Assert.Equal((50, 7, 2), (stats.Most(wonder), stats.Back(wonder), stats.InFight(wonder)));
        Assert.Contains(Hero(game, run).Pools, p => p is { Id: "wonder", Left: 50, Most: 50, Status: null });

        // At half there is enough; one less is little.
        run = Less(run, "hero", "wonder", 25);
        Assert.Equal(10, game.Rules.Stats(run.HeroBuild(game.Rules)).Speed);
        run = Less(run, "hero", "wonder", 1);
        var view = Hero(game, run);
        Assert.Contains(view.Pools, p => p is { Id: "wonder", Status.Name: "Dull", Takes: ["-3 speed"] });
        Assert.Contains(view.Numbers.Single(n => n.Id == "hero/speed").Gifts, g => g is { Source: "Dull", Text: "-3 speed" });
        run = Less(run, "hero", "wonder", 999);
        Assert.Equal(1, game.Rules.Stats(run.HeroBuild(game.Rules)).Speed);

        // Into the fight they go as they are, and a save in the middle of it changes nothing.
        run = Less(game.Send(run, "drop.take", JsonSerializer.SerializeToElement(new { item = "coin" })).Run!, "stack-1", "wonder", 26);
        // A night gives back seven, and a rest in camp is three of them.
        Assert.Equal(21, Left(game.Send(run, "camp.rest", JsonSerializer.SerializeToElement(new { })).Run!, "hero", "wonder").Left);
        run = game.Send(run, "contract.take", JsonSerializer.SerializeToElement(new { contract = run.Offers[0].Id })).Run!;
        foreach (var at in new[] { run, game.Load(game.Save(run)) })
        {
            Assert.Equal((1, -2), (at.Live!.Fighters[0].Stats.Speed, at.Live.Fighters[1].Stats.Speed));
            Assert.Contains(((BattleView)game.Read(at, "battle").Value!).Actors[1].Facts, f => f is { Name: "Dull", Kind: "status.dull" });
        }
        Assert.Equal(game.Save(run), game.Save(game.Load(game.Save(run))));
    }

    [Fact]
    public void What_is_left_is_cut_when_there_can_be_less_and_is_not_given_when_there_can_be_more()
    {
        var game = new Game(With((file, json) => { if (file == "attributes") Of(json, "red")["perPoint"]!.AsArray().Add(JsonNode.Parse("""{ "number": "most", "op": "flat", "amount": 10, "for": ["Breath"] }""")); }), () => 1);
        RunState Red(RunState run, int red) => game.Load(game.Save(run.With("hero", p => p with { Scores = new Dictionary<string, int> { ["red"] = red, ["blue"] = 1 } })));
        var run = Start(game);
        Assert.Equal((130, 130), Left(run, "hero", "breath"));
        run = Red(run, 1);
        Assert.Equal((110, 110), Left(run, "hero", "breath"));
        run = Red(run, 3);
        Assert.Equal((110, 130), Left(run, "hero", "breath"));
    }

    [Theory]
    [InlineData("back", "\"Breath\"", "pools.json, breath: to have little of it changes what comes back")]
    [InlineData("inFight", "\"Breath\"", "pools.json, breath: to have little of it changes what comes back")]
    [InlineData("troop:back", "\"Breath\"", "pools.json, breath: to have little of it changes what comes back")]
    [InlineData("back", "", "pools.json, breath: to have little of it changes what comes back")]
    [InlineData("most", "\"Belly\"", "pools.json, breath: 'status.weary' cannot change 'most'")]
    [InlineData("most", "", "pools.json, breath: 'status.weary' cannot change 'most'")]
    [InlineData("back", "\"Fire\"", "statuses.json, status.weary: 'back' for Fire reaches no pool")]
    [InlineData("most", "\"Health\"", "statuses.json, status.weary: 'most' for Health reaches no pool")]
    [InlineData("red", "", "red")]
    public void A_record_that_might_never_end_or_does_nothing_is_refused(string channel, string scope, string why)
    {
        void Weary(string file, JsonNode json) { if (file == "statuses") Of(json, "status.weary")["gifts"]!.AsArray().Add(JsonNode.Parse($$"""{ "number": "{{channel}}", "op": "flat", "amount": -1, "for": [{{scope}}] }""")); }
        Assert.Contains(why, Assert.Throws<ContentException>(() => With(Weary)).Message);
    }

    [Fact]
    public void A_gift_that_does_not_say_which_pool_it_is_for_is_for_all_but_health()
    {
        var content = With((file, json) => { if (file == "attributes") Of(json, "red")["perPoint"]!.AsArray().Add(JsonNode.Parse("""{ "number": "most", "op": "increased", "amount": 10 }""")); });
        var stats = new RpgRules(content).Stats(Small.Hero(red: 5));
        Assert.Equal(new[] { 100, 150, 150, 90 }, content.Pools.All.Select(stats.Most));
        Assert.Contains("is given twice", Assert.Throws<ContentException>(() => With((file, json) => { if (file == "pools") Of(json, "breath")["tag"] = "Fire"; })).Message);
    }

    [Fact]
    public void Two_pools_may_not_keep_each_other_low_and_a_status_of_one_has_gifts_only()
    {
        // To be out of breath may keep the belly from filling, as long as an empty belly does not take the breath.
        void One(string file, JsonNode json) { if (file == "statuses") Of(json, "status.weary")["gifts"]!.AsArray().Add(JsonNode.Parse("""{ "number": "back", "op": "flat", "amount": -1, "for": ["Belly"] }""")); }
        void Both(string file, JsonNode json) { One(file, json); if (file == "statuses") Of(json, "status.hollow")["gifts"]!.AsArray().Add(JsonNode.Parse("""{ "number": "back", "op": "flat", "amount": -1, "for": ["Breath"] }""")); }
        Assert.NotNull(With(One));
        Assert.Contains("it might never end", Assert.Throws<ContentException>(() => With(Both)).Message);
        Assert.Contains("gifts and nothing else", Assert.Throws<ContentException>(() => With((file, json) => { if (file == "pools") Of(json, "breath")["empty"]!["status"] = "status.burn"; })).Message);
        Assert.Contains("numbers and tags only", Assert.Throws<ContentException>(() => With((file, json) => { if (file == "statuses") Of(json, "status.spent")["gifts"]!.AsArray().Add(JsonNode.Parse("""{ "action": "skill.hit" }""")); })).Message);
        Assert.Contains("'status.nothing' is not in statuses.json", Assert.Throws<ContentException>(() => With((file, json) => { if (file == "pools") Of(json, "breath")["empty"]!["status"] = "status.nothing"; })).Message);
        Assert.Contains("unknown channel 'health'", Assert.Throws<ContentException>(() => With((file, json) => { if (file == "pools") Of(json, "hp")["most"] = "health"; })).Message);
    }
}
