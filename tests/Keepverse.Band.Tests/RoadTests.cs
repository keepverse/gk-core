using System.Text.Json.Nodes;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Band.Tests;

/// <summary>The roads of the small world: a dale is two or three days through grass with water, the waste is four days without, and joins two
/// of the three places. A march takes 30 and a night gives back 40, or takes 15 where there is nothing to drink.</summary>
public sealed class RoadTests
{
    static void Hungry(string file, JsonNode json)
    {
        if (file == "band") foreach (var need in new[] { "food", "water" }) json[need]!["finds"] = JsonNode.Parse("""{ "camp": 20, "land": 20 }""");
        if (file == "band") json["water"]!["finds"]!["camp"] = 100;
        if (file == "band") foreach (var (level, more) in new[] { (1, 50), (2, 100) }) json["levels"]![level]!["gifts"]!.AsArray().Add(JsonNode.Parse($$"""{ "number": "tires", "op": "more", "amount": {{more}} }"""));
        if (file == "tuning") json["base"]!["tires"] = 30;
        if (file == "grounds") Camp.Of(json, "ground.grass")["tag"] = "Grass";
        if (file == "species") Camp.Of(json, "foe.walker")["gifts"] = JsonNode.Parse("""[{ "number": "eats", "op": "more", "amount": -100, "for": ["Grass"] }]""");
    }

    static readonly Camp Camp = new(Hungry, land: LandPart.With(SmallLand.World));
    static readonly (string Good, int N)[] Plenty = { ("good.bread", 12), ("good.drink", 12) };

    static RoadsView Roads(RunState run) => (RoadsView)Camp.Game.Read(run, "road").Value!;
    static RoadReport Send(ref RunState run, string command, object? give = null)
    {
        var reply = Camp.Game.Send(run, command, Camp.Give(give ?? new { }));
        Assert.Null(reply.Refusal);
        var saved = Camp.Game.Save(reply.Run!);
        run = Camp.Game.Load(saved);
        Assert.Equal(saved, Camp.Game.Save(run));
        return (RoadReport)reply.Result!;
    }
    static RunState Strength(RunState run, int left, params string[] who) => (who.Length > 0 ? who : run.People.Select(p => p.Id).Concat(run.Stacks.Select(s => s.Id))).Aggregate(run, (now, id) => PoolState.Of(now).With(id, PoolState.Of(now, id)!.Moved("breath", left - PoolState.Of(now, id)!.By["breath"].Left)).In(now));

    /// <summary>A band at one end of such a road.</summary>
    static (RunState Run, RoadKnown Road) At(string kind, (string, int)[] stacks, params (string, int)[] goods)
    {
        for (var seed = 1ul; ; seed++)
        {
            var run = Camp.With(Camp.Start(seed, stacks), goods);
            if (Roads(run).Roads.FirstOrDefault(r => r.Kind == kind && (r.From == run.At || r.To == run.At)) is { } road) return (run, road);
        }
    }

    [Fact]
    public void A_road_is_walked_day_by_day_out_of_the_packs_and_the_camp_stands_at_its_end()
    {
        var (run, road) = At("road.dale", new[] { ("foe.post", 9) }, Plenty);
        Assert.Equal("place.small", run.At);
        var (before, to) = (run, road.Other(run.At!));
        Assert.Equal("No such road leaves from here.", Camp.No(run, "road.take", new { road = "road-9" }));
        Assert.StartsWith("The camp stands at small.", Camp.No(run, "road.on"));
        var first = Send(ref run, "road.take", new { road = road.Id });
        Assert.Equal(("road", 1, "day", 2, "road"), (run.Place, first.Days, first.Why, run.Day, first.Place));
        Assert.Equal((1m, road.Days - 1m, false), (first.Road.Way!.Gone, first.Road.Way.Left, first.Road.Way.Worn));
        Assert.Empty(run.Offers);
        Assert.Equal("You are on the road, and there is no camp before you arrive.", Camp.No(run, "contract.take", new { contract = before.Offers[0].Id }));
        Assert.Equal("You are on the road, and there is no camp before you arrive.", Camp.No(run, "camp.rest"));
        Assert.Equal("You are on a road already. Turn round, or go on to the end of it.", Camp.No(run, "road.take", new { road = road.Id }));
        // Ten eat ten rations and half of it grows beside the road. They drink from the brook, and the flasks stay full.
        Assert.Equal(12, run.Goods["good.drink"]);
        var there = Send(ref run, "road.go");
        Assert.Equal(("arrived", road.Days - 1, to, road.Days + 1, null), (there.Why, there.Days, run.At, run.Day, run.Out));
        Assert.Equal((48 - 5 * road.Days) / 4, run.Goods["good.bread"]);
        var fact = Assert.Single(run.Kept.Of<World.Chronicle>("chronicle")!.Read(kinds: new[] { "arrived" }));
        Assert.Equal((1, road.Days, "place.small", "road.dale", to), (fact.Numbers["first"], fact.Numbers["days"], fact.Words["from"], fact.Words["road"], fact.Who[1]));
        // Back again is not the first time.
        Send(ref run, "road.take", new { road = road.Id });
        Send(ref run, "road.go");
        Assert.Equal((0, before.Offers.Count), (run.Kept.Of<World.Chronicle>("chronicle")!.Facts[^1].Numbers["first"], run.Offers.Count));
        Assert.DoesNotContain(run.Offers[0].Id, before.Offers.Select(o => o.Id));
    }

    [Fact]
    public void To_walk_on_until_something_happens_is_the_same_as_day_by_day()
    {
        for (var seed = 1ul; seed <= 40; seed++)
        {
            var draw = RandomStream.Of(seed, "roads");
            var run = Camp.With(Camp.Start(seed, ("foe.post", draw.Between((1, 12))), ("foe.bird", draw.Between((1, 5)))), ("good.bread", draw.Between((1, 20))), ("good.fish", draw.Between((1, 9))), ("good.drink", draw.Between((1, 9))), ("good.lead", draw.Between((1, 40))));
            var road = draw.Pick(Roads(run).Choices).Road;
            var (once, each, days) = (run, run, 1);
            Send(ref once, "road.take", new { road });
            Send(ref each, "road.take", new { road });
            while (once.Out is not null)
            {
                var order = Roads(once).Choices.First(c => c.No is null).Order;
                var report = Send(ref once, order == "road.on" ? "road.go" : order);
                for (var n = 0; n < Math.Max(1, report.Days); n++) Send(ref each, order);
                // What went bad is told of all those nights together.
                Assert.Equal(Plain(each), Plain(once));
                Assert.True((days += report.Days) < 30);
            }
        }
        static string Plain(RunState run) => Camp.Game.Save(Camp.State(run) is var s ? (s with { Larder = s.Larder! with { Spoilt = Packs.Empty } }).In(run) : run);
    }

    /// <summary>The page is the real way on a copy.</summary>
    [Fact]
    public void What_they_will_have_left_is_told_before_they_set_out()
    {
        for (var seed = 1ul; seed <= 40; seed++)
        {
            var draw = RandomStream.Of(seed, "ahead");
            var run = Strength(Camp.With(Camp.Start(seed, ("foe.post", draw.Between((1, 12)))), ("good.bread", draw.Between((1, 20))), ("good.drink", draw.Between((1, 9))), ("good.lead", draw.Between((1, 60)))), draw.Between((20, 100)));
            foreach (var choice in Roads(run).Choices)
            {
                var (now, ahead, tired, worn) = (run, choice.Ahead!, (int?)null, (int?)null);
                var then = (BurdenView)Camp.Game.Preview(run, "road.take", Camp.Give(new { road = choice.Road }), "burden").Value!;
                var order = "road.take";
                for (var day = 0; ; order = Roads(now).Choices.First(c => c.No is null).Order)
                {
                    var report = Send(ref now, order, new { road = choice.Road });
                    day += report.Days;
                    if (PoolState.Of(now).Who.Values.Any(f => f.By["breath"].Left < 50)) tired ??= day;
                    if (report.Road.Way is { Worn: true } way && way.Gone < way.Left && order != "road.back") worn ??= day;
                    if (now.Out is null) break;
                }
                Assert.Equal((now.Day - run.Day, now.At == choice.To, tired, worn), (ahead.Days, ahead.Arrives, ahead.Tired, ahead.Turned));
                static string Said(StoresView s) => System.Text.Json.JsonSerializer.Serialize(s with { Spoilt = Array.Empty<ThingView>() });
                Assert.Equal(Said(Camp.Burden(now).Stores), Said(ahead.Stores));
                Assert.Equal(Said(Camp.Burden(now).Stores), Said(then.Stores));
            }
        }
    }

    [Fact]
    public void Whoever_drags_somebody_along_goes_half_as_far_and_half_of_them_worn_out_go_where_it_is_nearest()
    {
        var (run, road) = At("road.dale", new[] { ("foe.post", 2), ("foe.bird", 9) }, ("good.bread", 5), ("good.drink", 2));
        Send(ref run, "road.take", new { road = road.Id });
        // Two of twelve have nothing left: everybody waits for them, and may still choose.
        run = Strength(run, 0, "stack-1");
        var choices = Roads(run).Choices;
        Assert.True(Roads(run).Way is { Limps: true, Worn: false });
        Assert.All(choices, c => Assert.Null(c.No));
        var slow = run;
        Assert.Equal(1.5m, Send(ref slow, "road.on").Road.Way!.Gone);
        // Half a day's march takes fifteen, and with water forty come back.
        Assert.Equal(25, PoolState.Of(slow, "stack-1")!.By["breath"].Left);
        // With the birds it is most of them. Behind them is a day, and ahead one or two.
        run = Strength(run, 0);
        var (back, on) = (Camp.No(run, "road.on"), Camp.No(run, "road.back"));
        if (road.Days == 2) Assert.Equal(("it was done", $"Half of you have nothing left, and can only go where it is nearest: on to {Roads(run).Places.First(p => p.Id == road.Other("place.small")).Name}, a day ahead. Walk on."), (back, on));
        else Assert.Equal(("Half of you have nothing left, and can only go where it is nearest: back to small, a day behind you. Turn round.", "it was done"), (back, on));
        Assert.StartsWith("Half of you have nothing left", Camp.No(run, "road.rest"));
        Assert.Single(Roads(run).Choices, c => c.No is null);
        // In camp they rest before they set out again.
        run = Strength(Camp.With(Camp.Start(1, ("foe.post", 9)), Plenty), 0);
        Assert.Equal("Half of you have nothing left. Rest in camp before you set out.", Camp.No(run, "road.take", new { road = Roads(run).Choices[0].Road }));
        run = Camp.Send(run, "camp.rest");
        Assert.Null(Camp.Game.Preview(run, "road.take", Camp.Give(new { road = Roads(run).Choices[0].Road })).Refusal);
    }

    [Fact]
    public void Whoever_grazes_eats_nothing_on_grass_and_everybody_walks_where_there_is_no_camp()
    {
        var (run, road) = At("road.dale", new[] { ("foe.walker", 7) }, Plenty);
        run = Camp.Tidied(run with { People = run.People.Append(new Person("p-1", "B", "kin.plain") { Scores = run.Hero.Scores, Legion = Person.Resting }).ToArray() });
        Assert.Equal(8m, Camp.Burden(run).Stores.Eats);
        Send(ref run, "road.take", new { road = road.Id });
        // The hero, and the one who had stayed in the tents.
        Assert.Equal(2m, Camp.Burden(run).Stores.Eats);
    }

    [Fact]
    public void In_the_keep_somebody_barters_on_any_day_and_whoever_has_nothing_is_fed_up_to_a_third()
    {
        RunState Keep(params (string, int)[] goods) => Camp.Tidied(Camp.With(Camp.Start(1, ("foe.post", 9)), goods) with { At = "place.keep", Offers = Array.Empty<Offer>() });
        static int Belly(RunState run, string who = "stack-1") => PoolState.Of(run, who)!.By["belly"].Left;
        var run = Keep(("good.bead", 3));
        Assert.True(Camp.Market(run) is { Here: true, After: not null, Peddler.Fights: 0, Gear.Count: > 0 });
        var name = Camp.Market(run).Peddler.Name;
        // They stay as long as the camp does, and when it is struck the next one is somebody else.
        Assert.Equal(name, Camp.Market(Camp.Send(run, "camp.rest")).Peddler.Name);
        Send(ref run, "road.take", new { road = Roads(run).Choices[0].Road });
        Assert.True(Camp.Market(run) is { Here: false } m && m.Peddler.Name != name && m.Peddler.Fights == 3);
        // Who has something to give is fed by nobody.
        var (rich, poor) = (Keep(("good.bead", 3)), Keep());
        for (var n = 0; n < 2; n++) (rich, poor) = (Camp.Send(rich, "camp.rest"), Camp.Send(poor, "camp.rest"));
        Assert.Equal((0, 30), (Belly(rich), Belly(poor)));
    }

    static readonly Camp Roamed = new((file, json) => { Hungry(file, json); if (file == "band") json["roams"]!["chance"] = 100; }, land: LandPart.With(SmallLand.World));

    /// <summary>Whoever roams a road is known at both of its ends, stands there on one day of the way, and lets those pass who are Light.</summary>
    [Fact]
    public void Somebody_on_the_road_is_heard_of_before_and_met_on_that_day()
    {
        RoadsView See(RunState run) => (RoadsView)Roamed.Game.Read(run, "road").Value!;
        RoadReport Do(ref RunState run, string command, object? give = null)
        {
            var reply = Roamed.Game.Send(run, command, Camp.Give(give ?? new { }));
            Assert.Null(reply.Refusal);
            var saved = Roamed.Game.Save(reply.Run!);
            run = Roamed.Game.Load(saved);
            Assert.Equal(saved, Roamed.Game.Save(run));
            return (RoadReport)reply.Result!;
        }
        var days = new HashSet<int?>();
        for (var seed = 1ul; seed <= 12; seed++)
        {
            var run = Roamed.With(Roamed.Start(seed, ("foe.post", 9)), ("good.bread", 6), ("good.drink", 5));
            var choice = See(run).Choices[0];
            var (road, them) = (See(run).Roads.Single(r => r.Id == choice.Road), choice.Roamers!);
            Assert.Equal((10, true), (them.Until, them.Who.Count > 0 && them.Carry.Count > 0));
            days.Add(them.Day);
            // At the other end they say the same of the same people.
            var other = See(Roamed.Tidied(run with { At = choice.To })).Choices.Single(c => c.Road == road.Id).Roamers!;
            Assert.Equal((Said(them), road.Days + 1), (Said(other), them.Day + other.Day));

            // Everybody is Light, so those on the road hear nobody.
            var light = run;
            var report = Do(ref light, "road.take", new { road = road.Id });
            for (var day = 2; day < them.Day; day++) report = Do(ref light, "road.on");
            if (them.Day > 1) { Assert.Null(report.Road!.Way!.Met); report = Do(ref light, "road.on"); }
            Assert.Equal(("met", 0, them.Day), (report.Why, report.Days, light.Day));
            Assert.Equal(new[] { "road.slip", "road.fight" }, report.Road!.Choices.Select(c => c.Order));
            Assert.Equal("Somebody stands in your way. Slip past them, or fight.", Roamed.No(light, "road.on"));
            var past = light;
            Do(ref past, "road.slip");
            Assert.Equal(them.Day + 1, past.Day);
            if (past.Out is not null) Assert.Equal("Nobody stands in your way.", Roamed.No(past, "road.slip"));

            // With lead on their backs they are heard, and it is a fight on the ground of that road, with those who were told of.
            var loud = Roamed.With(run, ("good.bread", 6), ("good.drink", 5), ("good.lead", 12));
            Assert.NotEqual("Light", Roamed.Burden(loud).Line.MaxBy(b => b.Share)!.Level.Name);
            report = Do(ref loud, "road.take", new { road = road.Id });
            while (loud.Battle is null) report = Do(ref loud, "road.on");
            Assert.Equal(("fight", "battle", true, them.Day), (report.Why, report.Place, report.Road is null, loud.Day));
            var fight = loud.Battle!.Fight;
            Assert.Equal(("road", them.Who.Sum(w => w.Bodies), road.Name), (fight.From, fight.Foes.Sum(f => f.Bodies) + (fight.Late?.Foe.Bodies ?? 0), fight.Where));
            Assert.Equal("Finish the battle first.", Roamed.No(loud, "road.go"));
            loud = Roamed.Send(loud, "battle.leave");
            Assert.Equal(("road", them.Day), (loud.Place, loud.Day));
            // From then on the road is free, for whoever comes back this way too.
            while (loud.Out is not null) { var next = See(loud).Choices.First(c => c.No is null); Assert.Null(next.Roamers); Do(ref loud, next.Order); }
            if (loud.Day <= 10) Assert.Null(See(loud).Choices.Single(c => c.Road == road.Id).Roamers);
        }
        Assert.True(days.Count > 1);
        static string Said(RoamersView r) => System.Text.Json.JsonSerializer.Serialize(r with { Day = null });
    }
}
