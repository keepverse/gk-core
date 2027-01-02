using System.Text.Json.Nodes;
using Keepverse.Legion;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Band.Tests;

/// <summary>What days and nights do to a band: what it eats and drinks, what goes bad, what the march takes and what comes back. Bread is four
/// rations and keeps, a fish is two and keeps three nights, a drink is two and comes in a flask. Where they sleep they find a fifth of
/// what they need.</summary>
public sealed class NightTests
{
    static void Hungry(string file, JsonNode json)
    {
        if (file == "band") foreach (var need in new[] { "food", "water" }) json[need]!["finds"] = JsonNode.Parse("""{ "camp": 20, "land": 20, "contract": 20 }""");
        if (file == "band") foreach (var (level, more) in new[] { (1, 50), (2, 100) }) json["levels"]![level]!["gifts"]!.AsArray().Add(JsonNode.Parse($$"""{ "number": "tires", "op": "more", "amount": {{more}} }"""));
        if (file == "tuning") json["base"]!["tires"] = 30;
        if (file == "species") Camp.Of(json, "foe.bird")["gifts"] = JsonNode.Parse("""[{ "number": "eats", "op": "flat", "amount": 100 }, { "number": "drinks", "op": "flat", "amount": -50 }]""");
        if (file == "statuses") Camp.Of(json, "status.hollow")["gifts"]!.AsArray().Add(JsonNode.Parse("""{ "number": "load", "op": "more", "amount": -50 }"""));
    }

    static readonly Camp Camp = new(Hungry);
    static readonly NightSpent Dry = new(1, NightSpent.Land, Water: false, Rested: true), Wet = Dry with { Water = true };

    static RunState Night(RunState run, NightSpent night, int times = 1) => Camp.Tidied(Enumerable.Range(0, times).Aggregate(run, (now, _) => Camp.Table.Night(now, night)));
    static int Left(RunState run, string who, string pool) => PoolState.Of(run, who)!.By[pool].Left;
    static RunState To(RunState run, string pool, int left) => run.People.Select(p => p.Id).Concat(run.Stacks.Select(s => s.Id)).Aggregate(run, (now, who) => PoolState.Of(now).With(who, PoolState.Of(now, who)!.Moved(pool, left - Left(now, who, pool))).In(now));
    static string Goods(RunState run) => string.Join(" ", run.Goods.Where(g => Camp.Content.Goods[g.Key].Common).Select(g => $"{g.Value} {g.Key[5..]}"));
    static StoresView Stores(RunState run) => Camp.Burden(run).Stores;

    [Fact]
    public void They_eat_every_night_what_was_begun_then_what_goes_bad_then_the_rest()
    {
        // Nine posts and the hero need ten rations and find two.
        var run = Camp.With(Camp.Start(1, ("foe.post", 9)), ("good.bread", 9), ("good.fish", 5));
        run = Night(run, Wet);
        // Four fish are the eight rations that are missing, and the fifth has two nights left.
        Assert.Equal("9 bread 1 fish", Goods(run));
        Assert.Equal(new SpoilsView("good.fish", "fish", 1, 2), Assert.Single(Stores(run).Soon));
        // The fifth, and two loaves for the six rations more: two rations of the second loaf are left and eaten next.
        run = Night(run, Wet);
        Assert.Equal("7 bread", Goods(run));
        run = Night(run, Wet);
        Assert.Equal("5 bread", Goods(run));
        Assert.All(new[] { "hero", "stack-1" }, who => Assert.Equal(100, Left(run, who, "belly")));
        // Of fish that nobody gets to in time nothing is left.
        run = Night(Camp.With(run, ("good.bread", 5), ("good.fish", 40)), Wet, 2);
        Assert.Equal("5 bread 33 fish", Goods(run));
        run = Night(run, Wet);
        Assert.Equal(("5 bread", 29), (Goods(run), Assert.Single(Stores(run).Spoilt).N));
    }

    [Fact]
    public void Who_goes_without_hungers_all_alike_and_makes_up_for_it_later()
    {
        // The bird needs twice as much as the hero, so four birds and he need nine rations and find 1.8 of them.
        var run = Camp.With(Camp.Start(1, ("foe.bird", 4)), ("good.bread", 1));
        Assert.Equal((9m, 3m), (Stores(run).Eats, Stores(run).Drinks));
        run = Night(run, Wet);
        // Four rations and 1.8 are 64 in a hundred of what they need: of 25 they lose 9.
        Assert.Equal((91, 91, ""), (Left(run, "hero", "belly"), Left(run, "stack-1", "belly"), Goods(run)));
        // With nothing but what they find a day takes 20.
        run = Night(run, Wet, 3);
        Assert.Equal(31, Left(run, "stack-1", "belly"));
        Assert.Contains(Camp.Burden(run).Line, b => b.Id == "stack-1" && b.Pools.Any(p => p.Status?.Name == "Hollow") && b.Load.Has == 20);
        // They lack 69, which is 2.76 days' worth at a ration for each 25, beside the day's own: 32 rations and a crumb of the ninth loaf.
        run = Night(Camp.With(run, ("good.bread", 20)), Wet);
        Assert.Equal((100, 100), (Left(run, "hero", "belly"), Left(run, "stack-1", "belly")));
        Assert.Equal("11 bread", Goods(run));
        // Half of what is missing fills half of it, and then nothing is left.
        run = Night(Camp.With(To(run, "belly", 0), ("good.bread", 6)), Wet);
        Assert.InRange(Left(run, "stack-1", "belly"), 40, 60);
        Assert.Equal(Left(run, "hero", "belly"), Left(run, "stack-1", "belly"));
    }

    [Fact]
    public void Without_water_nothing_comes_back_and_where_there_is_some_every_flask_is_filled()
    {
        var run = To(Camp.With(Camp.Start(1, ("foe.post", 9)), ("good.bread", 20), ("good.drink", 6), ("good.flask", 2)), "breath", 30);
        // Ten need ten and find two: four drinks are the rest.
        run = Night(run, Dry);
        Assert.Equal("18 bread 2 drink 6 flask", Goods(run));
        // Forty come back in a night, and half as many again for who did not march.
        Assert.Equal(90, Left(run, "stack-1", "breath"));
        // Four and two are six tenths of it: 36 come back and six are lost.
        run = Night(To(run, "breath", 30), Dry);
        Assert.Equal((60, "16 bread 8 flask"), (Left(run, "stack-1", "breath"), Goods(run)));
        // A fifth of it: twelve, and twelve are lost.
        run = Night(To(run, "breath", 30), Dry);
        Assert.Equal(30, Left(run, "stack-1", "breath"));
        run = Night(run, Wet);
        Assert.Equal((90, "12 bread 8 drink"), (Left(run, "stack-1", "breath"), Goods(run)));
        // Marching at the same time is worse than that.
        run = Night(To(Camp.With(run), "breath", 50), Dry with { Rested = false, Marched = 100 });
        Assert.Equal(50 + 8 - 12 - 30, Left(run, "stack-1", "breath"));
    }

    [Fact]
    public void A_march_takes_more_under_a_heavy_pack_and_a_contract_is_two_of_them()
    {
        RunState Full(int lead) => To(Camp.With(Camp.Start(1, ("foe.post", 9)), ("good.lead", lead)), "breath", 60);
        int After(int lead, int marched) => Left(Night(Full(lead), Wet with { Rested = false, Marched = marched }), "stack-1", "breath");
        // Ten bodies hold a hundred: nothing, twelve lead and eighteen of it are Light, Laden and Heavy. A night gives back 40.
        Assert.Equal((70, 55, 40), (After(0, 100), After(12, 100), After(18, 100)));
        Assert.Equal((100, 85), (After(0, 0), After(0, 50)));
        // There and back with a day between. Heavy each of two marches takes twenty more than comes back.
        var run = Camp.With(Camp.Start(1, ("foe.post", 9)), ("good.lead", 18), ("good.bread", 1));
        run = Camp.Send(Camp.Send(run, "contract.take", new { contract = run.Offers[0].Id }), "battle.leave");
        Assert.Equal(80, Left(run, "stack-1", "breath"));
    }

    /// <summary>Everybody the nights are told to hears of each, and of everybody who had nothing.</summary>
    sealed class Bell : IGamePart
    {
        public sealed record Rung(IReadOnlyList<string> Starved);
        public string Id => "bell";
        public RunState Starved(RunState run, string who) => run with { Kept = run.Kept.With(Id, new Rung((run.Kept.Of<Rung>(Id)?.Starved ?? Array.Empty<string>()).Append(who).ToArray())) };
    }

    [Fact]
    public void Whoever_has_a_name_is_told_of_once_for_each_day_without_food()
    {
        var camp = new Camp(Hungry, land: _ => new Bell());
        var run = camp.With(camp.Start(1, ("foe.post", 3)), ("good.bread", 2));
        run = run with { People = run.People.Append(new Person("p-1", "B", "kin.plain") { Scores = run.Hero.Scores }).Append(new Person("p-2", "C", "kin.plain") { Scores = run.Hero.Scores, Legion = Person.Resting }).ToArray() };
        // Five need five and find one: two loaves are two days.
        for (var n = 0; n < 5; n++) run = camp.Table.Night(run, Wet);
        Assert.Equal(new[] { "hero", "p-1", "hero", "p-1", "hero", "p-1" }, run.Kept.Of<Bell.Rung>("bell")!.Starved);
        // Who stays in camp finds their own, and no more than that.
        Assert.Equal((100, 40), (Left(run, "p-2", "belly"), Left(run, "p-1", "belly")));
    }

    [Fact]
    public void Ten_nights_at_once_are_ten_nights_one_by_one()
    {
        for (var seed = 1ul; seed <= 60; seed++)
        {
            var draw = RandomStream.Of(seed, "nights");
            var run = Camp.With(Camp.Start(seed, ("foe.post", draw.Between((1, 12))), ("foe.bird", draw.Between((1, 5)))), ("good.bread", draw.Between((1, 20))), ("good.fish", draw.Between((1, 20))), ("good.drink", draw.Between((1, 9))), ("good.flask", draw.Between((1, 4))), ("good.lead", draw.Between((1, 40))));
            run = To(run, "breath", draw.Between((0, 100)));
            var nights = Enumerable.Range(1, 10).Select(day => new NightSpent(day, NightSpent.Land, draw.Chance(30), draw.Chance(30)) { Marched = draw.Between((0, 100)) }).ToArray();
            Assert.Equal(Camp.Game.Save(nights.Aggregate(run, (now, n) => Night(now, n))), Camp.Game.Save(Camp.Tidied(nights.Aggregate(run, Camp.Table.Night))));
        }
    }

    [Fact]
    public void What_lies_on_the_ground_is_eaten_by_nobody_and_goes_bad_with_the_rest()
    {
        var run = Camp.With(Camp.Start(1, ("foe.post", 4)), ("good.fish", 10));
        run = Night(run, Wet);
        run = Camp.Send(run, "band.move", new { good = "good.fish", n = 3, from = "stack-1", to = "ground" });
        run = Camp.Send(run, "band.move", new { good = "good.fish", n = 1, from = "ground", to = "stack-1" });
        // Put down and picked up again it is as old as it was.
        Assert.All(Stores(run).Soon, s => Assert.Equal(2, s.Nights));
        run = Night(run, Wet, 2);
        Assert.Equal(("", 0), (Goods(run), Camp.Lying(run, "good.fish")));
    }

    /// <summary>What everybody needs is nobody's money: it is neither craved nor taken, and can be bought.</summary>
    [Fact]
    public void Bread_is_for_sale_and_buys_nothing()
    {
        var camp = new Camp((file, json) => { Hungry(file, json); if (file == "band") json["peddler"]!["sells"] = JsonNode.Parse("""{ "good.bread": [4, 4], "good.flask": [2, 2] }"""); });
        for (var seed = 1ul; seed <= 50; seed++) Assert.DoesNotContain(camp.Market(camp.Start(seed, ("foe.post", 9))).Peddler is var p ? p.Craves.Concat(p.Enough) : null!, g => camp.Content.Goods[g.Id].Common);
        var run = camp.Later(camp.With(camp.Start(1, ("foe.post", 9)), ("good.bread", 20), ("good.drink", 2), ("good.lead", 5)), 3);
        var market = camp.Market(run);
        // Four days for ten are forty rations, and two days' water are twenty.
        Assert.Equal(new[] { ("good.bread", 10, 4m), ("good.flask", 10, 2m) }, market.Food.Select(f => (f.Id, f.N, f.Days)));
        Assert.Equal("good.lead", Assert.Single(market.Yours).Id);
        Assert.All(market.Food.SelectMany(f => f.Ways).SelectMany(w => w), x => Assert.Equal("good.lead", x.Id));
        Assert.Contains("takes no food", camp.No(run, "market.barter", new { give = new { goods = new Dictionary<string, int> { ["good.bread"] = 20 } }, take = new { bodies = new Dictionary<string, int> { ["foe.post"] = 1 } } }));
        Assert.Contains("has only 10 bread", camp.No(run, "market.barter", new { give = new { goods = new Dictionary<string, int> { ["good.lead"] = 5 } }, take = new { goods = new Dictionary<string, int> { ["good.bread"] = 11 } } }));
        run = camp.Send(run, "market.barter", new { give = new { goods = new Dictionary<string, int> { ["good.lead"] = 1 } }, take = new { goods = new Dictionary<string, int> { ["good.bread"] = 2 } } });
        Assert.Equal((22, 4, 8), (run.Goods["good.bread"], run.Goods["good.lead"], camp.Market(run).Food[0].N));
    }

    /// <summary>A preview is the real thing on a copy. What the fight itself does nobody can know, and it is not told.</summary>
    [Fact]
    public void What_days_to_come_will_take_is_told_before()
    {
        var run = Camp.With(Camp.Start(3, ("foe.post", 9)), ("good.lead", 16), ("good.bread", 4), ("good.fish", 3));
        BurdenView Then(string command, object give) => (BurdenView)Camp.Game.Preview(run, command, Camp.Give(give), "burden").Value!;
        static string Said(BurdenView b) => System.Text.Json.JsonSerializer.Serialize(new { b.Line, b.Stores }, Game.Json);
        Assert.Equal(Said(Camp.Burden(Camp.Send(run, "camp.rest"))), Said(Then("camp.rest", new { })));
        var fight = new { contract = run.Offers[0].Id };
        // Nobody falls when everybody walks off at once, and nothing is won.
        Assert.Equal(Said(Camp.Burden(Camp.Send(Camp.Send(run, "contract.take", fight), "battle.leave"))), Said(Then("contract.take", fight)));
        Assert.Equal("That contract is not on the board.", Camp.Game.Preview(run, "contract.take", Camp.Give(new { contract = "none" }), "burden").Refusal);
        // What a contract brings is told on the board, with the days there and back.
        Assert.All(Camp.Hauls(run).Contracts, h => Assert.True(h.Home.Fresh < 100));
    }

    [Fact]
    public void When_not_everything_fits_food_for_the_next_days_stays_and_lead_does_not()
    {
        // Two days of food for five are ten rations, and three loaves are twelve. All the lead would leave room for two.
        var run = Camp.With(Camp.Start(1, ("foe.post", 4)), ("good.lead", 9), ("good.bread", 20));
        Assert.True(run.Goods["good.bread"] >= 3, Goods(run));
        Assert.True(Camp.Lying(run, "good.bread") > 0 && run.Goods["good.lead"] > 4);
    }

    /// <summary>Heavy tires, so to be tired may not make anybody's pack heavier. To be hungry may: food is what ends it.</summary>
    [Fact]
    public void A_band_cannot_be_written_that_never_gets_up_again()
    {
        Action<string, JsonNode> And(string status, string gift) => (file, json) => { Hungry(file, json); if (file == "statuses") Camp.Of(json, status)["gifts"]!.AsArray().Add(JsonNode.Parse(gift)); };
        foreach (var channel in new[] { "load", "slots", "heft", "fits", "tires", "drinks", "troop:load" })
            Assert.Contains("pools.json, breath: to have little of it changes what comes back", Camp.Refusal(And("status.spent", $$"""{ "number": "{{channel}}", "op": "more", "amount": -10 }""")));
        Assert.Contains("pools.json, belly: to have little of it changes what comes back", Camp.Refusal(And("status.hollow", """{ "number": "eats", "op": "more", "amount": 10 }""")));
        // Whoever is tired eats more, and whoever is hungry bears less: together they would go round.
        Assert.Contains("it might never end", Camp.Refusal(And("status.weary", """{ "number": "eats", "op": "more", "amount": 10 }""")));
        Assert.Contains("a little is always found", Camp.Refusal((file, json) => { if (file == "band") json["food"]!["finds"] = new JsonObject(); }));
    }

    /// <summary>Nobody is ever stuck: a band that never thinks of food, never rests and loses every fight is weak, and may still do whatever it
    /// could before. On every board there is a contract whose people have food with them.</summary>
    [Fact]
    public void However_careless_they_are_there_is_always_a_way_on()
    {
        var camp = new Camp((file, json) => { Hungry(file, json); if (file == "band") json["foes"]!["rations"] = JsonNode.Parse("""{ "goods": { "good.bread": 1, "good.fish": 1 }, "days": [1, 3] }"""); });
        Parallel.For(1, 1001, seed =>
        {
            var run = camp.Start((ulong)seed, ("foe.post", seed % 11 + 1));
            for (var n = 0; n < 2; n++)
            {
                Assert.All(run.Offers, o => Assert.Contains(Burdens.Carried(o.Fight).Keys, g => camp.Content.Goods[g].Feeds > 0));
                run = camp.Game.Send(run, "contract.take", Camp.Give(new { contract = run.Offers[^1].Id })).Run!;
                var reply = camp.Game.Send(run, "battle.leave", Camp.Give(new { }));
                Assert.Null(reply.Refusal);
                run = reply.Run!;
            }
            Assert.All(run.People.Select(p => p.Id).Concat(run.Stacks.Select(s => s.Id)), who => Assert.Equal(0, Left(run, who, "belly")));
            Assert.All(camp.Rules.Stats(run.HeroBuild(camp.Rules)) is var s ? new[] { s.Move, s.Speed } : null!, n => Assert.True(n > 0));
        });
    }
}
