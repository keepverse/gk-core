using System.Text.Json.Nodes;
using Keepverse.Actor;
using Keepverse.Rpg;
using Xunit;

namespace Keepverse.Band.Tests;

/// <summary>The band in the game: what its packs do to people, and where each pack goes when something happens to a stack.</summary>
public sealed class BurdenTests
{
    static readonly Camp Camp = Camp.Small;
    static (string, int)[] Stacks(params (string, int)[] stacks) => stacks;

    static Dictionary<string, int> All(RunState run)
    {
        var all = run.Goods.ToDictionary(g => g.Key, g => g.Value);
        foreach (var h in Camp.State(run).Ground.Where(h => h.Item is null)) all[h.Id] = all.GetValueOrDefault(h.Id) + h.N;
        return all.Where(x => x.Value > 0).OrderBy(x => x.Key).ToDictionary(x => x.Key, x => x.Value);
    }

    /// <summary>Everything that is there lies on a back, once.</summary>
    static void Whole(RunState run, string[]? line = null)
    {
        var state = Camp.State(run);
        Assert.Equal(run.Goods.Where(g => g.Value > 0).OrderBy(g => g.Key), state.Backs.Values.SelectMany(b => b.Pack).Where(x => x.Key.StartsWith("good.")).GroupBy(x => x.Key).Select(g => KeyValuePair.Create(g.Key, g.Sum(x => x.Value))).OrderBy(g => g.Key));
        Assert.Equal(run.Bag.Select(i => i.Id).OrderBy(i => i), state.Backs.Values.SelectMany(b => b.Pack).Where(x => !x.Key.StartsWith("good.")).Select(x => x.Key).OrderBy(i => i));
        Assert.All(state.Backs.Values, b => Assert.InRange(b.Share, 0, 100));
        Assert.Equal((line ?? run.Stacks.Where(s => s.Legion is null).Select(s => s.Id).Append("hero")).OrderBy(x => x), state.Backs.Keys.OrderBy(x => x));
    }

    [Fact]
    public void A_full_back_costs_what_its_level_says_and_the_sheet_names_it()
    {
        // The hero holds 10: two lead are all of it.
        var run = Camp.With(Camp.Start(1), ("good.lead", 2));
        var heavy = Camp.Burden(run).Line.Single();
        Assert.Equal((100, "burden.heavy", null), (heavy.Share, heavy.Level.Id, heavy.Next?.Id));
        Assert.Equal(new[] { "-2 speed", "20% less damage" }, heavy.Level.Takes);
        var (hero, bare) = (Camp.Rules.Stats(run.HeroBuild(Camp.Rules)), Camp.Rules.StatsWithout(run.HeroBuild(Camp.Rules), "band"));
        Assert.Equal((bare.Speed - 2, bare.Ability("skill.hit").Damage * 0.8m), (hero.Speed, hero.Ability("skill.hit").Damage));
        Assert.Contains(Sheet.Of(Camp.Rules, run).Numbers.Single(n => n.Id == "hero/speed").Gifts, g => (g.From, g.Source) == ("burden.heavy", "Heavy"));
        Assert.Equal("10", Sheet.Of(Camp.Rules, run).Numbers.Single(n => n.Id == "hero/load").Value);

        // One of them is half, and Light costs nothing. On the field it is what it was when the fight began.
        Assert.Equal((50, "burden.light"), Camp.Burden(Camp.With(run, ("good.lead", 1))).Line.Single() is var light ? (light.Share, light.Level.Id) : default);
        run = Camp.Send(run, "contract.take", new { contract = run.Offers[0].Id });
        Assert.Equal(bare.Speed - 2, run.Live!.Fighters[0].Stats.Speed);
        Assert.Contains("Finish the battle first.", Camp.No(run, "band.auto"));
    }

    [Fact]
    public void Who_has_a_run_up_is_told_that_it_goes_and_bears_the_last_of_it()
    {
        var run = Camp.With(Camp.Start(1, ("foe.walker", 2), ("foe.post", 2)), ("good.lead", 9));
        var line = Camp.Burden(run).Line.ToDictionary(b => b.Kind);
        // 50 in all and 45 to bear: the walkers stop at 80 while the others fill up.
        Assert.Equal((100, 75, 100), (line["foe.post"].Share, line["foe.walker"].Share, line["kin.plain"].Share));
        Assert.Contains("no momentum", line["foe.walker"].Next!.Takes);
        Assert.DoesNotContain("no momentum", line["foe.post"].Level.Takes);
    }

    /// <summary>Loaded to the top, wings and a run-up are no use.</summary>
    [Fact]
    public void Heavy_keeps_a_flier_on_the_ground_and_takes_the_run_up()
    {
        static Hex Rock(int n) => Hex.Directions[n];
        BattleState Field(string level, string species) => Battle.Start(Camp.Rules, new BattleSetup(4, new Placed[] { new("hero", Build.Stack(Camp.Content, species, 1, 1, Side.Warband) with { Known = Kept.Nothing.With("band", new Burden(level, 100, Packs.Empty)) }, default) },
            new Placed[] { new("foe-1", Build.Stack(Camp.Content, "foe.post", 1, 1, Side.Enemy), new(3, 0)) }, Enumerable.Range(1, 5).ToDictionary(Rock, _ => "ground.rock"), Array.Empty<string>(), Array.Empty<Arrival>())).State;
        // Rock on five sides: over it for one who flies, out by the sixth for one who walks.
        Assert.Equal((true, 36 - 5 - 1), (Field("burden.laden", "foe.bird").Current!.Flies, Battle.Moves(Field("burden.laden", "foe.bird")).Count));
        var heavy = Field("burden.heavy", "foe.bird");
        Assert.Equal((false, true), (heavy.Current!.Flies, Battle.Moves(heavy).Count < 20));
        int Hits(string level) => Battle.Apply(Battle.Apply(Field(level, "foe.walker"), BattleCommand.Move(new(2, 0))).State, BattleCommand.Use("skill.hit", new(3, 0))).Events.OfType<Hit>().First().Amount;
        // 15% for each of two hexes, or a fifth less and no run-up.
        Assert.Equal((13, 8), (Hits("burden.light"), Hits("burden.heavy")));

        // Eighty in a hundred each, so Heavy comes next, and only one of them has wings to lose.
        var line = Camp.Burden(Camp.With(Camp.Start(1, ("foe.bird", 1)), ("good.bead", 16))).Line;
        Assert.Equal(new[] { false, true }, line.Select(b => b.Next!.Takes.Contains("cannot fly")));
    }

    [Fact]
    public void What_is_moved_by_hand_stays_and_what_lies_on_the_ground_waits_for_the_next_fight()
    {
        var run = Camp.With(Camp.Start(1, ("foe.archer", 2)), ("good.wine", 2), ("good.pole", 3));
        Assert.Equal((2, "stack-1"), (Camp.On(run, "stack-1", "good.wine"), Camp.Burden(run).Goods.Single(g => g.Id == "good.wine").Best[0].Back));
        // The preview is the page as it will be.
        var seen = (BurdenView)Camp.Game.Preview(run, "band.move", Camp.Give(new { good = "good.wine", n = 1, from = "stack-1", to = "hero" })).Value!;
        run = Camp.Send(run, "band.move", new { good = "good.wine", n = 1, from = "stack-1", to = "hero" });
        Assert.Equal((1, 1, 1), (Camp.On(run, "hero", "good.wine"), Camp.On(run, "stack-1", "good.wine"), seen.Line[0].Pack.Single(p => p.Id == "good.wine").ByHand));
        // It stays there whatever else comes, as far as it fits.
        run = Camp.With(run, ("good.wine", 5), ("good.lead", 1));
        Assert.Equal(1, Camp.On(run, "hero", "good.wine"));

        run = Camp.Send(run, "band.move", new { good = "good.wine", n = 1, from = "hero", to = "ground" });
        Assert.Equal((1, 4, 0), (Camp.Lying(run, "good.wine"), run.Goods["good.wine"], Camp.On(run, "hero", "good.wine")));
        Assert.Equal(new LyingView("good.wine", "wine", 1, "yours", true, false), Camp.Burden(run).Ground.Single());
        Assert.Equal("There is none of it there.", Camp.No(run, "band.move", new { good = "good.lead", n = 1, from = "ground", to = "hero" }));
        Assert.Equal("Only 1 more of it fits there.", Camp.No(Camp.With(run, ("good.lead", 4)), "band.move", new { good = "good.lead", n = 2, from = "stack-1", to = "hero" }));
        Assert.Equal("There is nobody of that name in the line.", Camp.No(run, "band.move", new { good = "good.wine", n = 1, from = "hero", to = "nobody" }));
        var auto = Camp.Send(run, "band.auto");
        Assert.Equal((0, 5, 0), (Camp.Lying(auto, "good.wine"), Camp.On(auto, "stack-1", "good.wine"), Camp.State(auto).ByHand.Count));

        run = Camp.Send(run, "contract.take", new { contract = run.Offers[0].Id });
        Assert.Equal((0, 4), (Camp.Lying(run, "good.wine"), run.Goods["good.wine"]));
    }

    [Fact]
    public void What_did_not_fit_is_picked_up_when_there_is_room_and_what_was_put_down_is_not()
    {
        // 20 is all they hold: three poles too many, and nothing else can be worth less.
        var run = Camp.With(Camp.Start(1, ("foe.post", 2)), ("good.pole", 15));
        Assert.Equal((12, 3), (run.Goods["good.pole"], Camp.Lying(run, "good.pole")));
        // Two of them are put down, so all the poles that lie there lie there for a reason.
        var down = Camp.Send(run, "band.move", new { good = "good.pole", n = 2, from = "hero", to = "ground" });
        Assert.Equal((10, 5, true), (down.Goods["good.pole"], Camp.Lying(down, "good.pole"), Camp.Burden(down).Ground.Single().ByHand));
        // Somebody else comes along, and with them room for four.
        var more = Camp.Tidied(run.WithStack("foe.post", 1));
        Assert.Equal((15, 0), (more.Goods["good.pole"], Camp.Lying(more, "good.pole")));
        Assert.Equal(5, Camp.Lying(Camp.Tidied(down.WithStack("foe.post", 1)), "good.pole"));
        Whole(more);
    }

    /// <summary>A commander is one of those who march, and has a back like anybody.</summary>
    [Fact]
    public void Somebody_with_a_name_carries_by_the_same_rule()
    {
        var run = Camp.Start(1, ("foe.post", 1));
        var ann = new Person("person-1", "Ann", "foe.archer") { Scores = run.Hero.Scores };
        run = Camp.With(run with { People = run.People.Append(ann).ToArray() }, ("good.wine", 2), ("good.lead", 2));
        var line = Camp.Burden(run).Line;
        Assert.Equal(new[] { ("hero", true), ("person-1", true), ("stack-1", false) }, line.Select(b => (b.Id, b.Named)));
        Assert.Equal(("Ann", 2), (line[1].Name, Camp.On(run, "person-1", "good.wine")));
        // Whoever rests in camp carries nothing.
        run = Camp.Send(run, "legion.station", new { who = "person-1", marches = false });
        Assert.Equal(new[] { "hero", "stack-1" }, Camp.Burden(run).Line.Select(b => b.Id));
        Whole(run, new[] { "hero", "stack-1" });
    }

    [Fact]
    public void Who_is_sent_home_by_what_the_hero_wears_carries_nothing()
    {
        var camp = new Camp((file, json) => { if (file == "bases") Camp.Of(json, "item.coin")["gifts"] = JsonNode.Parse("""[{ "number": "troop:bodies", "op": "more", "amount": -100 }]"""); });
        var run = camp.With(camp.Start(1, ("foe.post", 5)), ("good.pole", 6));
        var coin = run with { Bag = new[] { new Item("coin", "item.coin", Rarity.Plain, 1, Array.Empty<string>()) } };
        run = camp.Send(camp.Tidied(coin), "gear.wear", new { item = "coin" });
        Assert.Equal((5, -5, 4, 2), (camp.Burden(run).Line[1].Bodies, camp.Burden(run).Line[1].Lent, Camp.On(run, "hero", "good.pole"), Camp.Lying(run, "good.pole")));
    }

    /// <summary>Two pages tell of the same stack, so they say the same of it.</summary>
    [Fact]
    public void Who_is_lent_for_a_fight_carries_and_is_told_apart()
    {
        var camp = new Camp((file, json) => { if (file == "bases") Camp.Of(json, "item.coin")["gifts"] = JsonNode.Parse("""[{ "number": "troop:bodies", "op": "more", "amount": 20 }]"""); });
        var run = camp.Start(1, ("foe.post", 10)) with { Bag = new[] { new Item("coin", "item.coin", Rarity.Plain, 1, Array.Empty<string>()) } };
        run = camp.Send(camp.Tidied(run), "gear.wear", new { item = "coin" });
        var (back, stack) = (camp.Burden(run).Line[1], ((Legion.LegionView)camp.Game.Read(run, "legion").Value!).Stacks[0]);
        Assert.Equal((10, 2, 120m), (back.Bodies, back.Lent, back.Load.Has));
        Assert.Equal((stack.Bodies, stack.Lent), (back.Bodies, back.Lent));
    }

    [Fact]
    public void What_was_won_last_stays_on_a_back_until_the_next_fight_and_then_it_gives_way_to_goods()
    {
        for (var seed = 1UL; ; seed++)
        {
            Assert.True(seed < 40, "nothing was won");
            var run = Camp.Fight(Camp.Start(seed, ("foe.post", 9)));
            if (run.Spoils?.Items.FirstOrDefault(i => i.Base == "item.mail") is not { } mail) continue;
            var (won, old) = (mail.Id, new Item("old", "item.mail", Rarity.Plain, 1, Array.Empty<string>()));
            run = Camp.Send(run, "drop.take", new { item = won });
            // More lead than they can bear. A mail weighs as much as one and is worth twice that, but nobody gives more than half for it.
            run = Camp.With(run with { Bag = run.Bag.Append(old).ToArray() }, ("good.lead", 100));
            Assert.Equal(new[] { won }, run.Bag.Select(i => i.Id));
            Assert.Equal("old", Camp.State(run).Ground.Single(h => h.Item is not null).Id);
            // After the next fight it is old gear as well.
            run = Camp.Fight(run, enough: _ => true);
            Assert.Equal(won, Camp.With(run, ("good.lead", 100)) is var full ? Camp.State(full).Ground.Single(h => h.Item is not null).Id : "");
            return;
        }
    }

    [Fact]
    public void One_of_a_good_is_called_by_its_own_name()
    {
        var camp = new Camp((file, json) => { if (file == "goods") (Camp.Of(json, "good.pole")["name"], Camp.Of(json, "good.pole")["one"]) = ("poles", "pole"); });
        Assert.Equal(("pole", "poles"), (camp.Burden(camp.With(camp.Start(1), ("good.pole", 1))).Line[0].Pack[0].Name, camp.Burden(camp.With(camp.Start(1), ("good.pole", 2))).Line[0].Pack[0].Name));
    }

    /// <summary>What the board says of a contract is what is on the backs when it was won, when nobody fell and nothing was spoiled.</summary>
    [Fact]
    public void The_board_tells_what_a_contract_would_fetch_and_how_full_it_makes_everyone()
    {
        var met = 0;
        for (var seed = 1UL; seed <= 30; seed++)
        {
            var run = Camp.With(Camp.Start(seed, ("foe.post", 6), ("foe.archer", 3)), ("good.pole", 9), ("good.lead", 3));
            // Something lies on the ground, and it will not be there any more.
            run = Camp.Send(run, "band.move", new { good = "good.lead", n = 1, from = Camp.State(run).Backs.First(b => b.Value.Pack.ContainsKey("good.lead")).Key, to = "ground" });
            if (seed % 2 == 0) run = Camp.Later(run, 3);
            var before = Camp.Game.Save(run);
            var board = Camp.Hauls(run);
            Assert.Equal(before, Camp.Game.Save(run));
            Assert.Equal(run.Offers.Select(o => o.Id), board.Contracts.Select(c => c.Contract));
            var (offer, haul) = (run.Offers[0], board.Contracts[0]);
            Assert.Equal(Burdens.Carried(offer.Fight), haul.Goods.ToDictionary(g => g.Id, g => g.N));
            // On top of what they carry: the same peddler gives as much more for both together as for the old alone.
            var (peddlers, p) = (new Peddlers(Camp.Part, Camp.Table), BandState.Of(new Burdens(Camp.Part, Camp.Rules, new(Camp.Part, Camp.Table)).Bringing(run, Camp.State(run), Packs.Empty))!.Peddler!);
            Amount All(IReadOnlyDictionary<string, int> goods) => goods.Sum(g => peddlers.Worth(p, g.Key, g.Value));
            var brings = run.Offers.Select(o => All(Packs.Of(run.Goods.Select(g => (g.Key, g.Value))).Plus(Burdens.Carried(o.Fight))) - All(run.Goods)).ToArray();
            Assert.Equal(brings.Select(b => b.Share(brings.Max())), board.Contracts.Select(c => c.Share));

            var taken = Camp.Send(run, "contract.take", new { contract = offer.Id });
            Assert.Equal((board.Peddler.Name, board.Peddler.Fights), (Camp.Burden(taken).Peddler.Name, Camp.Burden(taken).Peddler.Fights));
            var won = Camp.Fight(run);
            if (won.Spoils is null || won.Stacks.Sum(s => s.Bodies) < 9) continue;
            met++;
            Assert.Equal(Camp.Burden(won).Line.Select(b => (b.Id, b.Share, b.Level.Id)), haul.Line.Select(b => (b.Id, b.Share, b.Level.Id)));
            Assert.Equal(Camp.Burden(won).Ground.Select(g => (g.Id, g.N)), haul.Left.Select(g => (g.Id, g.N)));
            // One back may be full of weight and another of things that take room, so all of them together are never fuller than the fullest,
            // and may be less full than the emptiest.
            Assert.InRange(haul.Band.Share, 1, haul.Line.Max(b => b.Share));
        }
        Assert.True(met > 2, $"only {met} fights cost nobody");
    }

    [Fact]
    public void Spare_gear_weighs_and_worn_gear_does_not()
    {
        var run = Camp.Start(1);
        Assert.Equal(0, Camp.Burden(run).Line[0].Share);
        run = Camp.Send(run, "gear.remove", new { slot = "Weapon" });
        // A club weighs 2 and fills a slot of four.
        Assert.Equal((25, 2m, "club"), Camp.Burden(run).Line[0] is var back ? (back.Share, back.Load.Used, back.Pack.Single().Name) : default);
        run = Camp.Send(run, "band.move", new { item = "club", from = "hero", to = "ground" });
        Assert.Equal((0, "club"), (run.Bag.Count, Camp.State(run).Ground.Single().Item!.Id));
        run = Camp.Send(run, "band.move", new { item = "club", from = "ground", to = "hero" });
        Assert.Equal((1, 1), (run.Bag.Count, Camp.Burden(run).Line[0].Pack.Single().ByHand));
    }

    /// <summary>Stacks come, go, split and join in any order: what the band has is on a back or on the ground, never twice.</summary>
    [Fact]
    public void Nothing_is_lost_or_doubled_over_random_orders()
    {
        var draw = new Random(5);
        string[] goods = { "good.lead", "good.pole", "good.wine", "good.bead", "good.tusk" };
        for (var band = 0; band < 25; band++)
        {
            var run = Camp.With(Camp.Start((ulong)band + 1, ("foe.post", 9), ("foe.archer", 5), ("foe.walker", 4)), goods.Select(g => (g, draw.Next(0, 30))).ToArray());
            var all = All(run);
            for (var i = 0; i < 40; i++)
            {
                string Any() => run.Stacks[draw.Next(run.Stacks.Count)].Id;
                string Place() => draw.Next(4) == 0 ? "ground" : draw.Next(4) == 0 ? "hero" : Any();
                var reply = draw.Next(6) switch
                {
                    0 => Camp.Game.Send(run, "legion.split", Camp.Give(new { stack = Any(), bodies = draw.Next(1, 4) })),
                    1 => Camp.Game.Send(run, "legion.join", Camp.Give(new { stack = Any(), into = Any() })),
                    2 => Camp.Game.Send(run, "legion.send", Camp.Give(new { stack = Any(), bodies = draw.Next(1, 4), legion = draw.Next(2) == 0 ? "new" : null })),
                    3 when draw.Next(5) == 0 => Camp.Game.Send(run, "band.auto", Camp.Give(new { })),
                    _ => Camp.Game.Send(run, "band.move", Camp.Give(new { good = goods[draw.Next(goods.Length)], n = draw.Next(1, 4), from = Place(), to = Place() })),
                };
                run = reply.Run!;
                Assert.Equal(all, All(run));
                Whole(run);
            }
            Assert.Equal(Camp.Game.Save(run), Camp.Game.Save(Camp.Tidied(run)));
        }
    }

    [Fact]
    public void A_pack_put_there_by_hand_goes_with_the_bodies()
    {
        var run = Camp.With(Camp.Start(1, ("foe.post", 4), ("foe.walker", 4)), ("good.pole", 8));
        foreach (var from in new[] { "hero", "stack-2" }.Where(b => Camp.On(run, b, "good.pole") > 0).ToArray())
            run = Camp.Send(run, "band.move", new { good = "good.pole", n = Camp.On(run, from, "good.pole"), from, to = "stack-1" });
        Assert.Equal(8, Camp.On(run, "stack-1", "good.pole"));
        run = Camp.Send(run, "legion.split", new { stack = "stack-1", bodies = 1 });
        Assert.Equal((6, 2), (Camp.On(run, "stack-1", "good.pole"), Camp.On(run, "stack-3", "good.pole")));
        run = Camp.Send(run, "legion.join", new { stack = "stack-3", into = "stack-1" });
        Assert.Equal((8, 8), (Camp.On(run, "stack-1", "good.pole"), Camp.State(run).ByHand["stack-1"]["good.pole"]));
        // Whoever goes to a legion of their own carries nothing: the others take it over.
        run = Camp.Send(run, "legion.send", new { stack = "stack-1", bodies = 4, legion = "new" });
        Assert.Equal((8, false), (run.Goods["good.pole"] + Camp.Lying(run, "good.pole"), Camp.State(run).Backs.ContainsKey("stack-1")));
        Whole(run);
    }

    [Fact]
    public void A_won_fight_brings_what_the_enemy_carried_and_the_dead_leave_their_packs_to_the_living()
    {
        // Who has one point of health falls to the first blow.
        var camp = new Camp((file, json) => { if (file == "species") (Camp.Of(json, "foe.hare")["hp"], Camp.Of(json, "foe.hare")["speed"]) = (1, 10); });
        for (var seed = 1UL; ; seed++)
        {
            Assert.True(seed < 40, "no fight was won in which the weak ones fell");
            var start = camp.With(camp.Start(seed, ("foe.post", 9), ("foe.hare", 1)), ("good.bead", 9));
            start = Camp.On(start, "stack-2", "good.bead") is 0 ? camp.Send(start, "band.move", new { good = "good.bead", n = 2, from = "stack-1", to = "stack-2" }) : start;
            var carried = start.Offers[0].Fight.Foes.Select(f => f.Kept!.Of<Burden>("band")!.Pack).Aggregate(Packs.Empty, Packs.Plus);
            var run = camp.Fight(start);
            if (run.Spoils is null || run.Stacks.Any(s => s.Id == "stack-2")) continue;
            Assert.NotEmpty(carried);
            Assert.Equal(carried.Plus(Packs.Of(new[] { ("good.bead", 9) })), All(run));
            var last = camp.Burden(run).Last!;
            Assert.Equal((true, 0, 0), (last.Won, last.Lost.Count, last.Gone.Count));
            Assert.Equal(carried, last.Taken.ToDictionary(t => t.Id, t => t.N));
            Whole(run);
            return;
        }
    }

    [Fact]
    public void In_a_lost_fight_the_fallen_lose_their_packs_and_nobody_else_does()
    {
        var camp = new Camp((file, json) => { if (file == "species") (Camp.Of(json, "foe.hare")["hp"], Camp.Of(json, "foe.hare")["speed"]) = (1, 10); });
        for (var seed = 1UL; ; seed++)
        {
            Assert.True(seed < 40, "nobody fell");
            var start = camp.With(camp.Start(seed, ("foe.post", 2), ("foe.hare", 4)), ("good.bead", 30));
            var had = Camp.On(start, "stack-2", "good.bead");
            Assert.True(had > 0);
            var run = camp.Fight(start, enough: s => s.Fighters[2].Fell);
            if (run.Spoils is not null || run.Stacks.Any(s => s.Id == "stack-2")) continue;
            Assert.Equal(new Dictionary<string, int> { ["good.bead"] = 30 - had }, All(run));
            Assert.Equal((false, had), (camp.Burden(run).Last!.Won, camp.Burden(run).Last!.Lost.Single().N));
            return;
        }
    }

    /// <summary>A stack that is hardly led walks away with its pack, and it does not matter which part hears of it first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_leaves_takes_the_pack_along(bool last)
    {
        var camp = new Camp(last: last);
        var (stayed, left) = (0, 0);
        for (var seed = 1UL; stayed * left == 0; seed++)
        {
            Assert.True(seed < 40);
            var start = camp.With(camp.Start(seed, ("foe.post", 1000)), ("good.bead", 500), ("good.lead", 2));
            var (hero, run) = (Camp.State(start).Backs["hero"].Pack, camp.Fight(start, enough: _ => true));
            if (run.Stacks.Count > 0) { stayed++; Assert.Equal((500, 2), (run.Goods["good.bead"], run.Goods["good.lead"])); continue; }
            left++;
            Assert.Equal(hero, All(run));
            Assert.Equal(502 - hero.Values.Sum(), camp.Burden(run).Last!.Gone.Sum(g => g.N));
        }
    }

    [Fact]
    public void Enemies_carry_by_the_seed_and_are_light()
    {
        for (var seed = 1UL; seed <= 60; seed++)
        {
            var (run, again) = (Camp.Start(seed, ("foe.post", 30)), Camp.Start(seed, ("foe.post", 30)));
            var burdens = run.Offers.SelectMany(o => o.Fight.Foes).Select(f => f.Kept!.Of<Burden>("band")!).ToArray();
            Assert.Equal(Camp.Game.Save(run), Camp.Game.Save(again));
            Assert.All(burdens, b => { Assert.InRange(b.Share, 25, 50); Assert.Equal("burden.light", b.Level); Assert.InRange(b.Pack.Count, 1, 2); });
            var board = (IReadOnlyList<ContractView>)Camp.Game.Read(run, "contracts").Value!;
            Assert.Equal(burdens[0].Pack.Select(g => (g.Key, $"{g.Value}")), board[0].Foes[0].Facts.Where(f => f.Kind!.StartsWith("good.")).Select(f => (f.Kind!, f.Value)));
        }
    }

    [Fact]
    public void All_that_a_contract_carries_is_worth_no_more_than_goes_with_its_strength()
    {
        var camp = new Camp((file, json) =>
        {
            if (file == "band") json["foes"]!["worthPerPoint"] = 4;
            if (file == "tuning") json["offers"]![0]!["share"] = 500;
        });
        for (var seed = 1UL; seed <= 30; seed++)
        {
            var foes = camp.Start(seed, ("foe.post", 3)).Offers[0].Fight.Foes;
            var worth = foes.SelectMany(f => f.Kept!.Of<Burden>("band")!.Pack).Sum(x => x.Value * camp.Content.Goods[x.Key].Worth);
            // Everybody costs 1 in this pack. What is left under the ceiling is less than one more of anything.
            Assert.InRange(worth, foes.Sum(f => f.Bodies) * 4 - 10, foes.Sum(f => f.Bodies) * 4);
        }
    }

    /// <summary>What a piece was is kept when it is lost, so that a page can name and draw it.</summary>
    [Fact]
    public void Gear_lost_with_a_pack_is_told_as_what_it_was()
    {
        var run = Camp.Tidied(Camp.Start(1) with { Bag = new[] { new Item("i7", "item.mail", Rarity.Wrought, 2, new[] { "affix.sharp" }) } });
        run = Camp.Send(run, "contract.take", new { contract = run.Offers[0].Id });
        run = Camp.Send(Camp.Send(run, "battle.down", new { who = new[] { "hero" } }), "battle.leave");
        var lost = Camp.Burden(run).Last!.Lost.Single();
        Assert.Equal(("i7", "Sharp mail", "item.mail", "wrought"), (lost.Id, lost.Name, lost.Item!.Base, lost.Item.Rarity));
        Assert.Empty(run.Bag);
    }

    [Fact]
    public void An_old_save_opens_and_what_does_not_fit_lies_on_the_ground()
    {
        var run = Camp.Start(1, ("foe.post", 1));
        var old = (JsonObject)JsonNode.Parse(Camp.Game.Save(run with { Goods = new Dictionary<string, int> { ["good.tusk"] = 40 } }))!;
        old.Remove("kept");
        // In version 4 the save was the hero's.
        var hero = (JsonObject)old["people"]![0]!;
        old.Remove("people");
        foreach (var (name, value) in hero.Where(f => f.Key is not ("id" or "kept")).ToArray()) { hero.Remove(name); old[name] = value; }
        old["version"] = 4;
        foreach (var foe in old["offers"]!.AsArray().SelectMany(o => o!["fight"]!["foes"]!.AsArray())) ((JsonObject)foe!).Remove("kept");
        run = Camp.Game.Load(old.ToJsonString());
        // Two bodies hold 10 each, and a tusk weighs 2.
        Assert.Equal((10, 30), (run.Goods["good.tusk"], Camp.Lying(run, "good.tusk")));
        Assert.All(run.Offers.SelectMany(o => o.Fight.Foes), f => Assert.NotNull(f.Kept?.Of<Burden>("band")));
        Assert.Equal(Camp.Game.Save(run), Camp.Game.Save(Camp.Tidied(run)));
        // Where nothing is wrong it is the very same run.
        Assert.Same(run, Tidy(run));
    }

    static RunState Tidy(RunState run) => new BandGamePart(Camp.Part, Camp.Table).Tidied(run);

    [Fact]
    public void Levels_goods_and_ways_of_carrying_are_records_only()
    {
        var camp = new Camp((file, json) =>
        {
            if (file == "band")
            {
                json["levels"]!.AsArray().Insert(1, JsonNode.Parse("""{ "id": "burden.brisk", "name": "Brisk", "text": "-", "only": "-", "upTo": 60, "gifts": [{ "number": "move", "op": "flat", "amount": 1 }] }"""));
                json["foes"]!["goods"]!["good.feather"] = 5;
            }
            if (file == "goods") json.AsArray().Add(JsonNode.Parse("""{ "id": "good.feather", "only": "-", "name": "feather", "text": "-", "weight": 1, "perSlot": 2, "worth": 2, "tags": ["Fine"] }"""));
            if (file == "species") Camp.Of(json, "foe.bird")["gifts"]!.AsArray().Add(JsonNode.Parse("""{ "number": "fits", "op": "more", "amount": 200, "for": ["Fine"] }"""));
        });
        var run = camp.With(camp.Start(1, ("foe.post", 2), ("foe.bird", 2)), ("good.feather", 20));
        Assert.Equal(("stack-2", 10m), camp.Burden(run).Goods.Single(g => g.Id == "good.feather").Best[0] is var best ? (best.Back, best.Each) : default);
        run = camp.With(camp.Start(1), ("good.lead", 1), ("good.bead", 1));
        Assert.Equal(("burden.brisk", 60, 5), (camp.Burden(run).Line[0].Level.Id, camp.Burden(run).Line[0].Share, camp.Rules.Stats(run.HeroBuild(camp.Rules)).Move));
    }

    [Theory]
    [InlineData("load")]
    [InlineData("troop:load")]
    [InlineData("slots")]
    [InlineData("troop:heft")]
    [InlineData("fits")]
    public void A_level_that_changes_what_it_comes_from_is_refused(string channel) => Assert.Contains($"band.json, levels 2, gifts 1: a level of burden cannot change '{channel}'",
        Camp.Refusal((file, json) => { if (file == "band") json["levels"]![1]!["gifts"]![0]!["number"] = channel; }));

    [Fact]
    public void A_good_that_comes_from_nowhere_or_from_the_wrong_body_is_refused()
    {
        Assert.Contains("goods.json, good.wine: it has no source", Camp.Refusal((file, json) => { if (file == "band") json["foes"]!["goods"]!.AsObject().Remove("good.wine"); }));
        Assert.Contains("'good.tusk' is a part of 'foe.boar'", Camp.Refusal((file, json) => { if (file == "band") json["foes"]!["goods"]!["good.tusk"] = 1; }));
        Assert.Contains("goods.json, good.wine: field 'weight' must be at least 1", Camp.Refusal((file, json) => { if (file == "goods") Camp.Of(json, "good.wine")["weight"] = 0; }));
        Assert.Contains("goods.json, good.wine: field 'tags' is missing", Camp.Refusal((file, json) => { if (file == "goods") Camp.Of(json, "good.wine").AsObject().Remove("tags"); }));
        Assert.Contains("an enemy is never more than Light", Camp.Refusal((file, json) => { if (file == "band") json["foes"]!["fills"] = JsonNode.Parse("[25, 60]"); }));
    }
}
