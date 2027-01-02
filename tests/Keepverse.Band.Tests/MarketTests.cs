using System.Text.Json;
using System.Text.Json.Nodes;
using Keepverse.Rpg;
using Xunit;

namespace Keepverse.Band.Tests;

/// <summary>The peddler: when they come, what a thing is worth to them, and that bartering back and forth never pays.</summary>
public sealed class MarketTests
{
    static readonly Camp Camp = Camp.Small;

    static object Deal(Dictionary<string, int>? goods = null, string[]? items = null, string[]? buys = null, Dictionary<string, int>? bodies = null) => new { give = new { goods, items }, take = new { items = buys, bodies } };
    static BarterView Try(RunState run, object deal) => (BarterView)Camp.Game.Preview(run, "market.barter", Camp.Give(deal)).Value!;
    static Dictionary<string, int> Of(string good, int n) => new() { [good] = n };

    [Fact]
    public void A_peddler_comes_after_three_fights_and_their_wants_were_known_before()
    {
        var run = Camp.With(Camp.Start(2, ("foe.post", 9)), ("good.pole", 3));
        var known = Camp.Market(run).Peddler;
        Assert.Equal((3, false, 2, 2), (known.Fights, Camp.Market(run).Here, known.Craves.Count, known.Enough.Count));
        Assert.Equal($"Nobody is here to barter with. {known.Name} comes after 3 more fights.", Camp.No(run, "market.barter", Deal(Of("good.pole", 1), buys: new[] { "p1-1" })));
        for (var fight = 1; fight <= 3; fight++)
        {
            Assert.False(Camp.Market(run).Here);
            // Running away is no fight.
            run = Camp.Pick(Camp.Fight(run, enough: _ => true));
            Assert.Equal(4 - fight, Camp.Market(run).Peddler.Fights);
            run = Camp.Pick(Camp.Fight(run, enough: s => s.Fighters.Any(f => f.Bodies < f.StartBodies)));
        }
        var market = Camp.Market(run);
        Assert.Equal((true, 0, known.Name, 3, 2), (market.Here, market.Peddler.Fights, market.Peddler.Name, market.Gear.Count, market.People.Count));
        Assert.Equal(known.Craves.Concat(known.Enough), market.Peddler.Craves.Concat(market.Peddler.Enough));
        // Who comes after them is known from now on.
        Assert.Null(Camp.Market(Camp.Start(2, ("foe.post", 9))).After);
        var next = market.After!;
        Assert.Equal((3, next.Name, next.Name), (next.Fights, Camp.Burden(run).After!.Name, Camp.Hauls(run).Peddler.Name));
        Assert.Equal(Camp.Game.Save(run), Camp.Game.Save(Camp.Tidied(run)));
        // They stay until the next fight begins. Then somebody else is on the way.
        run = Camp.Send(run, "contract.take", new { contract = run.Offers[0].Id });
        Assert.Equal((false, 3), (Camp.Market(run).Here, Camp.Market(run).Peddler.Fights));
        Assert.NotEqual(known.Name, next.Name);
        Assert.Equal(JsonSerializer.Serialize(next), JsonSerializer.Serialize(Camp.Market(run).Peddler));
        Assert.Empty(Camp.Market(run).Gear);
    }

    [Fact]
    public void Each_step_of_a_good_is_worth_a_tenth_less_and_never_less_than_a_fifth()
    {
        var peddlers = new Peddlers(Camp.Part, Camp.Table);
        var p = new Peddler(1, "P", new[] { "good.lead" }, new[] { "good.wine" }, 4, Packs.Empty);
        // Lead is worth 10, and craved 18.
        Amount Mille(int thousandths) => Amount.Of(1).PerMille(thousandths);
        Assert.Equal(new[] { 18000, 18000, 16200, 14580, 13122, 3600 }.Select(Mille), new[] { 0, 3, 4, 8, 12, 400 }.Select(had => peddlers.Next(p, "good.lead", had)));
        Assert.Equal((Mille(4500), Mille(6000)), (peddlers.Next(p, "good.wine", 0), peddlers.Next(p, "good.pole", 3)));
        Assert.Equal(Mille(4 * 18000 + 2 * 16200), peddlers.Worth(p, "good.lead", 6));
        Assert.Equal(Mille(2 * 16200), peddlers.Worth(p with { Given = Packs.Of(new[] { ("good.lead", 4) }) }, "good.lead", 2));
    }

    [Fact]
    public void The_scale_answers_while_it_is_not_level_and_says_the_least_that_makes_it_so()
    {
        for (var seed = 1UL; seed <= 40; seed++)
        {
            var draw = new Random((int)seed);
            var run = Camp.Later(Camp.With(Camp.Start(seed, ("foe.post", 30)), ("good.lead", 12), ("good.pole", 20), ("good.wine", 9), ("good.bead", 40)), 3);
            var market = Camp.Market(run);
            var give = run.Goods.Where(_ => draw.Next(2) == 0).ToDictionary(g => g.Key, g => draw.Next(1, g.Value / 3));
            var buys = market.Gear.Take(draw.Next(1, 3)).Select(g => g.Item.Id).ToArray();
            var seen = Try(run, Deal(give, buys: buys));
            Assert.Equal(seen.Scale.Tips >= 0, seen.Scale.Level);
            Assert.Equal(buys, seen.Scale.Take.Select(t => t.Id));
            if (!seen.Scale.Level) Assert.Contains("wants more for it", Camp.No(run, "market.barter", Deal(give, buys: buys)));
            if (seen.Scale.Even is not { } even) continue;
            Assert.Equal(seen.Scale.Level, even.Add.Count == 0);
            Dictionary<string, int> With(int less, string? of = null) => give.Keys.Union(even.Add.Select(a => a.Id)).ToDictionary(id => id, id => give.GetValueOrDefault(id) + even.Add.Where(a => a.Id == id).Sum(a => a.N) - even.Back.Where(a => a.Id == id).Sum(a => a.N) - (id == of ? less : 0));
            Assert.True(Try(run, Deal(With(0), buys: buys)).Scale.Level, $"seed {seed}");
            // One unit less of anything that was added, and it is not level.
            Assert.All(even.Add, a => Assert.False(Try(run, Deal(With(1, a.Id), buys: buys)).Scale.Level, $"seed {seed}: {a.Name} is needless"));
            Assert.All(With(0).Where(x => x.Value > 0 && even.Back.Count > 0), x => Assert.False(Try(run, Deal(With(1, x.Key), buys: buys)).Scale.Level, $"seed {seed}: more {x.Key} could go back"));
            // The page in the preview is the page that comes.
            var done = Camp.Send(run, "market.barter", Deal(With(0), buys: buys));
            Assert.Equal(Try(run, Deal(With(0), buys: buys)).Burden.Line.Select(b => b.Share), Camp.Burden(done).Line.Select(b => b.Share));
            Assert.Equal(buys.Length, done.Bag.Count(i => buys.Contains(i.Id)));
        }
    }

    /// <summary>Lead is craved here and wine is not wanted much; whoever comes next craves wine and tusks.</summary>
    [Fact]
    public void To_make_it_even_goes_what_loses_least()
    {
        var peddlers = new Peddlers(Camp.Part, Camp.Table);
        Item Mail(string id) => new(id, "item.mail", Rarity.Plain, 1, Array.Empty<string>());
        var next = new Peddler(8, "Q", new[] { "good.wine", "good.tusk" }, Array.Empty<string>(), 4, Packs.Empty);
        string Even(int asks, (string, int)[] goods, string[]? bag = null, string[]? fresh = null, (string, int)[]? given = null)
        {
            // The cart holds one thing. What it asks is a quarter more than it is worth, and a mail is worth 20.
            var run = Camp.Start(1, ("foe.post", 9));
            var state = Camp.State(run) with { Fights = 3, Fresh = fresh, Peddler = new Peddler(7, "P", new[] { "good.lead" }, new[] { "good.wine" }, 4, Packs.Empty, Array.Empty<Item>(), new[] { new Hire("foe.post", 9) }) };
            run = run with { Goods = Packs.Of(goods), Bag = (bag ?? Array.Empty<string>()).Select(Mail).ToArray() };
            var even = peddlers.Even(run, state, next, new(Packs.Of(given ?? Array.Empty<(string, int)>()), Array.Empty<string>(), Array.Empty<string>(), Packs.Of(new[] { ("foe.post", asks) })));
            return even is null ? "nothing would do" : string.Join(", ", even.Value.Add.Select(x => $"{x.Value} {x.Key}").Concat(even.Value.Back.Select(x => $"-{x.Value} {x.Key}"))).Replace("good.", "");
        }
        // A post is asked 25 for: two lead at 18 are 36, and would be worth 20 elsewhere.
        Assert.Equal("2 lead", Even(1, new[] { ("good.lead", 9), ("good.pole", 9), ("good.wine", 9) }));
        // One lead and two poles at 6 are 30: they lose 22 and not 20, but there is no second lead.
        Assert.Equal("1 lead, 2 pole", Even(1, new[] { ("good.lead", 1), ("good.pole", 9), ("good.wine", 9) }));
        // Wine is had enough of here and craved next: it goes only when nothing else will do.
        Assert.Equal("5 pole", Even(1, new[] { ("good.pole", 5), ("good.wine", 9) }));
        Assert.Equal("6 wine", Even(1, new[] { ("good.wine", 9) }));
        // Tusks are worth 8 here and craved next, poles are worth 6 anywhere.
        Assert.Equal("5 pole", Even(1, new[] { ("good.pole", 9), ("good.tusk", 9) }));
        // An old mail fetches 5 anywhere, one that was just won would be 20 thrown away for 5.
        Assert.Equal("4 pole, 1 old", Even(1, new[] { ("good.pole", 4) }, new[] { "new", "old" }, new[] { "new" }));
        Assert.Equal("nothing would do", Even(1, new[] { ("good.pole", 2) }));
        // Level already: what loses most comes back first, and as much as can.
        Assert.Equal("-2 wine", Even(1, new[] { ("good.lead", 9), ("good.wine", 9) }, given: new[] { ("good.lead", 1), ("good.pole", 2), ("good.wine", 2) }));
    }

    [Fact]
    public void Who_gives_far_too_much_is_told_by_how_much()
    {
        var run = Camp.Later(Camp.With(Camp.Start(4, ("foe.post", 30)), ("good.bead", 60)), 3);
        var buys = new[] { Camp.Market(run).Gear[0].Item.Id };
        ScaleView Scale(int n) => Try(run, Deal(Of("good.bead", n), buys: buys)).Scale;
        var level = Enumerable.Range(1, 60).First(n => Scale(n).Level);
        Assert.Equal(("far", "nearly", "level", null), (Scale(1).Stand, Scale(level - 1).Stand, Scale(level).Stand, Scale(level).Even));
        var much = Scale(level + 3);
        Assert.Equal(("over", 3), (much.Stand, much.Even!.Back.Single().N));
        Assert.Equal(Enumerable.Range(1, 60).Select(n => Scale(n).Tips).OrderBy(t => t), Enumerable.Range(1, 60).Select(n => Scale(n).Tips));
    }

    /// <summary>What they ask for something is told in what the player carries, and each way that is told is a barter they agree to.</summary>
    [Fact]
    public void A_price_is_told_in_kind_and_each_way_is_just_enough()
    {
        var (told, several) = (0, 0);
        for (var seed = 1UL; seed <= 30; seed++)
        {
            var draw = new Random((int)seed);
            var run = Camp.Later(Camp.With(Camp.Start(seed, ("foe.post", 30)), ("good.lead", draw.Next(1, 9)), ("good.pole", draw.Next(1, 14)), ("good.wine", draw.Next(1, 9)), ("good.bead", draw.Next(1, 30))), 3);
            var market = Camp.Market(run);
            foreach (var (ways, buys, bodies) in market.Gear.Select(g => (g.Ways, new[] { g.Item.Id }, (Dictionary<string, int>?)null)).Concat(market.People.Select(p => (p.Ways, Array.Empty<string>(), (Dictionary<string, int>?)Of(p.Kind, 1)))))
            {
                Assert.InRange(ways.Count, 0, 3);
                Assert.Equal(ways.Count, ways.Select(w => string.Join(",", w)).Distinct().Count());
                foreach (var way in ways)
                {
                    told++;
                    if (way.Count > 1) several++;
                    Assert.All(way, x => Assert.Equal(x.All, run.Goods[x.Id] == x.N));
                    // All but one good of a way go as far as they can.
                    Assert.True(way.Count(x => !x.All) <= 1);
                    var goods = way.ToDictionary(x => x.Id, x => x.N);
                    Assert.True(Try(run, Deal(goods, buys: buys, bodies: bodies)).Scale.Level);
                    Assert.Contains(way, x => !Try(run, Deal(goods.ToDictionary(g => g.Key, g => g.Value - (g.Key == x.Id ? 1 : 0)), buys: buys, bodies: bodies)).Scale.Level);
                }
                if (ways.Count == 0) Assert.False(Try(run, Deal(run.Goods.ToDictionary(g => g.Key, g => g.Value), buys: buys, bodies: bodies)).Scale.Level);
            }
        }
        Assert.True(several > 5 && told > several, $"{told} ways, {several} of several goods");
    }

    /// <summary>The hidden number stays hidden: a pack in which everything is worth ten times as much reads the same on every page, and the
    /// only numbers there are of what can be counted, weighed or compared.</summary>
    [Fact]
    public void No_page_tells_an_amount_of_worth()
    {
        var dear = new Camp((file, json) =>
        {
            static void Ten(JsonNode at, string field) => at[field] = at[field]!.GetValue<int>() * 10;
            if (file == "goods") foreach (var g in json.AsArray()) Ten(g!, "worth");
            if (file != "band") return;
            Ten(json, "bodyWorth");
            Ten(json["foes"]!, "worthPerPoint");
            foreach (var rarity in new[] { "plain", "wrought", "fabled" }) Ten(json["spareGear"]!["worth"]!, rarity);
        });
        string[] Pages(Camp camp, ulong seed)
        {
            var run = camp.Later(camp.With(camp.Start(seed, ("foe.post", 9)), ("good.lead", 8), ("good.pole", 9), ("good.bead", 12)), 3);
            var deal = Camp.Give(Deal(Of("good.pole", 3), buys: new[] { camp.Market(run).Gear[0].Item.Id }));
            return new object[] { camp.Burden(run), camp.Market(run), camp.Hauls(run), camp.Game.Preview(run, "market.barter", deal).Value!, camp.Game.Send(run, "market.barter", deal).Refusal ?? "" }.Select(p => JsonSerializer.Serialize(p, Game.Json)).ToArray();
        }
        for (var seed = 1UL; seed <= 12; seed++) Assert.Equal(Pages(Camp, seed), Pages(dear, seed));

        var (numbers, seen) = (new SortedSet<string>(StringComparer.Ordinal), new HashSet<Type>());
        void Walk(Type t)
        {
            if (t.IsGenericType) { foreach (var a in t.GetGenericArguments()) Walk(a); return; }
            if (t.Assembly != typeof(BurdenView).Assembly || !seen.Add(t)) return;
            foreach (var p in t.GetProperties().Where(p => p.Name != "EqualityContract"))
                if ((Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType) is var of && (of == typeof(int) || of == typeof(long) || of == typeof(decimal) || of == typeof(double))) numbers.Add(p.Name); else Walk(p.PropertyType);
        }
        foreach (var page in new[] { typeof(BurdenView), typeof(MarketView), typeof(HaulsView), typeof(BarterView) }) Walk(page);
        Assert.Equal(new[] { "Bodies", "ByHand", "Days", "Drinks", "Each", "Eats", "Fed", "Fights", "Food", "Fresh", "Given", "Has", "Have", "Lent", "N", "Nights", "PerSlot", "Share", "Short", "Step", "Tips", "Until", "UpTo", "Used", "Water", "Weight" }, numbers);
    }

    [Fact]
    public void Whoever_is_hired_falls_in_with_their_kind_or_stands_as_a_stack()
    {
        var run = Camp.Later(Camp.With(Camp.Start(1, ("foe.post", 20)), ("good.lead", 30)), 3);
        // At level 1 two kinds are for hire, and one marches already.
        var people = Camp.Market(run).People.ToDictionary(p => p.Kind);
        Assert.Equal(new[] { "foe.post", "foe.walker" }, people.Keys.OrderBy(k => k));
        Assert.Equal("Only " + people["foe.post"].Bodies + " post would come.", Camp.No(run, "market.barter", Deal(Of("good.lead", 14), bodies: Of("foe.post", 9))));
        run = Camp.Send(run, "market.barter", Deal(Of("good.lead", 14), bodies: Of("foe.post", 2)));
        Assert.Equal((1, 22), (run.Stacks.Count, run.Stacks[0].Bodies));
        run = Camp.Send(run, "market.barter", Deal(Of("good.lead", 14), bodies: Of("foe.walker", 2)));
        Assert.Equal(("foe.walker", 2, true), (run.Stacks[1].Species, run.Stacks[1].Bodies, Camp.State(run).Backs.ContainsKey(run.Stacks[1].Id)));
        Assert.Equal("You take nothing for it.", Camp.No(run, "market.barter", Deal(Of("good.lead", 1))));

        var full = Camp.Later(Camp.With(Camp.Start(1, Enumerable.Repeat(("foe.post", 3), 8).ToArray()), ("good.lead", 30)), 3);
        Assert.Equal("A legion has 8 places for stacks, and all are taken.", Camp.No(full, "market.barter", Deal(Of("good.lead", 14), bodies: Of("foe.walker", 1))));
    }

    /// <summary>A spare piece fetches a quarter of its worth here, and its place beside the goods is the place of that.</summary>
    [Fact]
    public void What_is_said_of_a_spare_piece_is_what_they_give_for_it()
    {
        var club = new Item("club-2", "item.club", Rarity.Wrought, 3, Array.Empty<string>());
        var run = Camp.Later(Camp.Start(1, ("foe.post", 3)) with { Bag = new[] { club } }, 3);
        // Worth 40 at level 1 and half as much again for each level: 80, and so 20.
        var pole = Camp.With(run, ("good.pole", 1)) is var both && Camp.State(both).Peddler! is var p ? Camp.Tidied((Camp.State(both) with { Peddler = p with { Craves = new[] { "good.bead", "good.wine" }, Enough = new[] { "good.lead", "good.tusk" } } }).In(both)) : run;
        Assert.Equal((100, 30), (Camp.Market(pole).Spare.Single().Share, Camp.Market(pole).Yours.Single().Share));
    }

    /// <summary>Whoever always asks for somebody to lead them is not for hire.</summary>
    [Fact]
    public void Nobody_of_a_high_tier_rides_on_a_cart()
    {
        var camp = new Camp((file, json) => { if (file == "species") Camp.Of(json, "foe.walker")["tier"] = 5; });
        for (var seed = 1UL; seed <= 10; seed++) Assert.Equal("foe.post", camp.Market(camp.Later(camp.Start(seed, ("foe.post", 3)), 3)).People.Single().Kind);
    }

    [Fact]
    public void What_is_bought_has_to_be_carried_too()
    {
        // The hero alone is full of lead; a mail of 5 only fits where a lead was.
        var run = Camp.Later(Camp.With(Camp.Start(3), ("good.lead", 2)), 3);
        var seen = Camp.Market(run).Gear.Select(g => (g.Item, Seen: Try(run, Deal(Of("good.lead", 1), buys: new[] { g.Item.Id })))).ToArray();
        Assert.All(seen, x => Assert.Equal(x.Item.Slot == "Charm" ? 60 : x.Item.Slot == "Weapon" ? 70 : 100, x.Seen.Burden.Line[0].Share));
        Assert.All(seen, x => Assert.Empty(x.Seen.Scale.Ground));
        var two = Try(run, Deal(items: Array.Empty<string>(), buys: seen.Where(x => x.Item.Slot == "Armour").Select(x => x.Item.Id).ToArray()));
        Assert.Equal(("lead", 1, "yours"), two.Scale.Ground.Single() is var g ? (g.Name, g.N, g.From) : default);
    }

    /// <summary>Of the fixture's recipes the second goes on with the first, so its piece holds both steps.</summary>
    [Fact]
    public void A_made_piece_is_worth_what_went_into_it_and_selling_it_never_beats_its_parts()
    {
        var peddlers = new Peddlers(Camp.Part, Camp.Table);
        var recipes = Camp.Content.Recipes.All;
        Assert.NotEmpty(recipes);
        foreach (var recipe in recipes)
            for (var seed = 1; seed <= 1000; seed++)
            {
                var p = peddlers.Tidied(new RunState { Seed = (ulong)seed }, BandState.New).Peddler!;
                var piece = new Item("made", recipe.Makes, Rarity.Wrought, 1 + seed % 20, Array.Empty<string>());
                var parts = peddlers.Parts(piece)!;
                // So many of its parts lie on the scale already.
                var beside = Packs.Of(parts.Select(g => (g.Key, seed % 30)));
                var run = new RunState { Bag = new[] { piece } };
                Amount Gives(IReadOnlyDictionary<string, int> goods, params string[] items) => peddlers.Gives(run, p, new(goods, items, Array.Empty<string>(), Packs.Empty));
                Assert.True(Gives(beside, piece.Id) <= Gives(beside.Plus(parts)), $"{recipe.Id}, seed {seed}");
                Assert.True(Gives(Packs.Empty, piece.Id) > default(Amount));
                // Worth to keep is at least what was asked, however low its level.
                Assert.True(peddlers.WorthOf(piece) >= parts.Sum(g => Amount.Of(Camp.Content.Goods[g.Key].Worth) * g.Value));
            }
    }

    sealed class Waiting : IGamePart
    {
        public string Id => "waiting";
        public IEnumerable<Pledged> Awaits(RunState run) => new[] { new Pledged("good.pole", 3, 4), new Pledged("good.pole", 2, 2) };
    }

    [Fact]
    public void What_is_promised_is_marked_and_goes_onto_the_scale_only_by_hand()
    {
        var camp = new Camp(land: _ => new Waiting());
        var run = camp.Later(camp.With(camp.Start(2, ("foe.post", 30)), ("good.pole", 7)), 3);
        var market = camp.Market(run);
        Assert.Equal(new PromiseView(5, 0, 2), market.Yours.Single().Promise);
        Assert.Equal(new PromiseView(5, 0, 2), camp.Burden(run).Goods.Single(g => g.Id == "good.pole").Promise);
        Assert.Equal(new PromiseView(5, 5, 2), camp.Burden(camp.Start(2, ("foe.post", 30))).Goods.Single(g => g.Id == "good.pole").Promise);
        var buys = new[] { market.Gear[0].Item.Id };
        BarterView Give(int n) => (BarterView)camp.Game.Preview(run, "market.barter", Camp.Give(Deal(Of("good.pole", n), buys: buys))).Value!;
        // Two are to spare, and no more of them are laid on by themselves.
        Assert.All(Enumerable.Range(0, 3), n => Assert.True((Give(n).Scale.Even?.Add.Sum(a => a.N) ?? 0) <= 2 - n));
        Assert.Null(Give(2).Scale.Give.Single().Promise);
        Assert.Equal(new PromiseView(5, 1, 2), Give(3).Scale.Give.Single().Promise);
        Assert.All(market.Gear.SelectMany(g => g.Ways).Concat(market.People.SelectMany(h => h.Ways)).SelectMany(w => w), x => Assert.True(x.N <= 2));
    }

    /// <summary>All there is, by kind: units of goods, pieces of gear that are alike, bodies.</summary>
    static Dictionary<string, int> Wealth(RunState run)
    {
        var all = run.Goods.Select(g => (g.Key, g.Value)).Concat(run.Bag.Select(i => ($"{i.Base} {i.Rarity} {i.Level} {string.Join(",", i.Affixes)}", 1))).Concat(run.Stacks.Select(s => (s.Species, s.Bodies)))
            .Concat(Camp.State(run).Ground.Select(h => (h.Item is { } i ? $"{i.Base} {i.Rarity} {i.Level} {string.Join(",", i.Affixes)}" : h.Id, h.N)));
        return all.GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.Sum(x => x.Item2));
    }

    [Fact]
    public void No_round_of_barters_ends_with_as_much_of_everything_and_more_of_one()
    {
        // What the commands do, without their pages.
        var peddlers = new Peddlers(Camp.Part, Camp.Table);
        var (burdens, made) = (new Burdens(Camp.Part, Camp.Rules, peddlers), 0);
        for (var seed = 1; seed <= 1000; seed++)
        {
            var draw = new Random(seed);
            var run = burdens.Tidied(new RunState
            {
                Seed = (ulong)seed, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 2, ["blue"] = 1 }, Xp = draw.Next(300) } },
                Goods = new[] { "good.lead", "good.pole", "good.wine", "good.tusk" }.ToDictionary(g => g, _ => draw.Next(1, 12)),
            }.WithStack("foe.post", 12));
            var had = Wealth(run);
            for (var day = 0; day < 4; day++)
            {
                // Any cart will do, and a full one takes long to draw.
                Item Any(int n) => new($"d{day}-{n}", draw.Next(4) switch { 0 => "item.club", 1 => "item.mail", 2 => "item.coin", _ => "item.bow" }, (Rarity)draw.Next(3), draw.Next(1, 4), draw.Next(2) == 0 ? new[] { "affix.sharp" } : Array.Empty<string>());
                var cart = Camp.State(run).Peddler! with { Gear = Enumerable.Range(1, 4).Select(Any).ToArray(), People = new[] { new Hire("foe.post", draw.Next(1, 4)), new Hire("foe.walker", draw.Next(1, 4)) }, Food = Packs.Of(new[] { ("good.bread", draw.Next(1, 9)) }) };
                run = burdens.Tidied((Camp.State(run) with { Fights = 3, Peddler = cart }).In(run));
                for (var i = 0; i < 3; i++)
                {
                    var p = Camp.State(run).Peddler!;
                    var deal = new Deal(Packs.Of(run.Goods.Where(g => g.Key != "good.bread" && draw.Next(2) == 0).Select(g => (g.Key, draw.Next(1, g.Value + 1)))), run.Bag.Where(_ => draw.Next(2) == 0).Select(x => x.Id).ToArray(),
                        p.Gear!.Where(_ => draw.Next(3) == 0).Select(x => x.Id).ToArray(), Packs.Of(p.People!.Where(_ => draw.Next(3) == 0).Select(h => (h.Species, draw.Next(1, h.Bodies + 1))))) { Food = draw.Next(3) == 0 && p.Food!.GetValueOrDefault("good.bread") is > 0 and var loaves ? Packs.Of(new[] { ("good.bread", draw.Next(1, loaves + 1)) }) : Packs.Empty };
                    // Most players let the scale be made level.
                    if (draw.Next(4) > 0 && peddlers.Even(run, Camp.State(run), peddlers.Left(run, Camp.State(run)).Peddler!, deal) is { } even)
                        deal = deal with
                        {
                            Goods = deal.Goods.Plus(even.Add).Minus(even.Back) is var all ? Packs.Of(all.Where(x => run.Goods.ContainsKey(x.Key)).Select(x => (x.Key, x.Value))) : Packs.Empty,
                            Items = deal.Items.Concat(even.Add.Keys.Where(id => !run.Goods.ContainsKey(id))).Except(even.Back.Keys).ToArray(),
                        };
                    var step = peddlers.Barter(run, deal);
                    if (step.Refusal is null) made++;
                    run = burdens.Tidied(step.Run);
                }
                var has = Wealth(run);
                Assert.False(had.All(x => has.GetValueOrDefault(x.Key) >= x.Value) && has.Any(x => x.Value > had.GetValueOrDefault(x.Key)), $"seed {seed}, day {day}");
                run = peddlers.Left(run, Camp.State(run)).In(run);
            }
        }
        Assert.True(made > 1000, $"only {made} barters were made");
    }
}
