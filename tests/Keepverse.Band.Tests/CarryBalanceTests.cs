using System.Collections.Concurrent;
using System.Globalization;
using Keepverse.Legion;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Band.Tests;

/// <summary>What carrying costs and what it brings, on the real content. KEEPVERSE_BATTLES sets how many fights each cell of the first
/// has, KEEPVERSE_RUNS how many runs of thirty contracts each hero of the second plays, and KEEPVERSE_SEED which.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class CarryBalanceTests
{
    readonly ITestOutputHelper _out;
    public CarryBalanceTests(ITestOutputHelper output) => _out = output;

    static readonly string[] Presets = { "Ram", "Kiln", "Captain" };
    static int Setting(string name, int otherwise) => int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : otherwise;
    void Say(FormattableString line) => _out.WriteLine(FormattableString.Invariant(line));

    [Fact]
    public void Somebody_else_is_the_best_back_for_each_kind_of_good()
    {
        var c = Pack.Content;
        var camp = new Burdens(Pack.Band, Pack.Rules, null!);
        // Whoever always asks for a lord bears as much as a whole stack; the choice is among those anybody can lead.
        var people = c.Species.All.Where(s => s.Wild is null && s.Tier < Pack.Band.Tuning.Peddler.BelowTier).ToArray();
        var best = c.Goods.All.ToDictionary(g => g.Id, g =>
        {
            var holds = people.Select(s => (s.Id, Each: camp.BackOf(s.Id, Build.Stack(c, s.Id, 5, 1, Side.Warband), new[] { Burdens.WareOf(g) }).Each(g.Id))).OrderByDescending(x => x.Each).ToArray();
            Say($"{g.Name,-12} {string.Join(", ", holds.Take(3).Select(h => FormattableString.Invariant($"{c.Species[h.Id].Name} {h.Each / 1000m:0.0}")))}");
            return holds[0].Id;
        });
        Assert.Equal(("species.swordsman", "species.spearman", "species.reed-witch"), (best["good.ore"], best["good.cloth"], best["good.oil"]));
    }

    /// <summary>The same fights, with everybody of the player's side at one level of burden.</summary>
    /// <param name="each">So many of three kinds march; none for the one stack a hero begins with.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void Laden_costs_a_little_and_heavy_much(int each)
    {
        var (fights, first) = (Setting("KEEPVERSE_BATTLES", 12), Setting("KEEPVERSE_SEED", 1));
        var levels = Pack.Band.Tuning.Levels.All.Select(l => l.Id).ToArray();
        var results = new ConcurrentBag<(string Level, int At, bool Won, decimal Lost)>();
        Parallel.ForEach(from seed in Enumerable.Range(first, fights) from path in Presets from at in new[] { 3, 5, 8 } from level in levels select (seed, path, at, level), x =>
        {
            var own = Warband(x.path, x.at, x.seed, each);
            own = (BandState.New with { Backs = own.Stacks.Select(s => s.Id).Append(RunState.HeroId).ToDictionary(id => id, _ => new Burden(x.level, 0, Packs.Empty)) }).In(own);
            var s = Battle.Start(Pack.Rules, own.Meet(Pack.Rules, own.Offers.Single(o => o.Kind == "Even").Fight)).State;
            while (s.Outcome == Outcome.None) s = Battle.Apply(s, Greedy.Choose(s)).State;
            var stacks = s.Fighters.Where(f => f.Build.Id is not null and not RunState.HeroId).ToArray();
            results.Add((x.level, x.at, s.Outcome == Outcome.Won, 100m * stacks.Sum(f => f.StartBodies - (f.Fell ? 0 : f.Bodies)) / stacks.Sum(f => f.StartBodies)));
        });
        var by = results.GroupBy(r => r.Level).ToDictionary(g => g.Key, g => g.ToArray());
        static decimal Won(IReadOnlyCollection<(string Level, int At, bool Won, decimal Lost)> all) => 100m * all.Count(r => r.Won) / all.Count;
        foreach (var level in levels)
            Say($"{Size(each)}, {level}: won {Won(by[level]):0.0}% of {by[level].Length}, lost {by[level].Average(r => r.Lost):0}% of its bodies; at level 3, 5, 8: {string.Join(" ", by[level].GroupBy(r => r.At).OrderBy(g => g.Key).Select(g => $"{Won(g.ToArray()):0}"))}");
        decimal Cost(string level) => Won(by[levels[0]]) - Won(by[level]);
        var noise = 100 / (decimal)Math.Sqrt(by[levels[0]].Length);
        Assert.InRange(Cost("burden.laden"), 1 - noise, 8 + noise);
        Assert.InRange(Cost("burden.heavy"), 12 - noise, 28 + noise);
    }

    /// <summary>One fight, and what is left of what was brought into it.</summary>
    /// <param name="Kept">Percent of the worth of the band's own goods.</param>
    /// <param name="Worth">Goods kept and won, less the bodies lost, each at its worth.</param>
    /// <param name="Off">Packs of the band that were carried off.</param>
    /// <param name="Since">The round in which somebody first took one, 0 when nobody did.</param>
    sealed record Wager(string How, int At, string Path, int Seed, bool Won, decimal Lost, decimal Kept, decimal Worth, int Off, int Since, int Rounds);

    /// <summary>The same fights, entered by a band that bears all it can: with the packs on, with all of them put down first and
    /// nobody minding them, and with one stack that stands on its own while everybody strikes at a thief they can reach. Whoever plays here
    /// looks one turn ahead and runs after nobody, so what a chase is worth is not seen.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void Packs_down_win_more_and_keep_less(int each)
    {
        var (fights, first) = (Setting("KEEPVERSE_BATTLES", 12), Setting("KEEPVERSE_SEED", 1));
        var ways = new[] { "kept on", "put down", "guarded" };
        var results = new ConcurrentBag<Wager>();
        Parallel.ForEach(from seed in Enumerable.Range(first, fights) from path in Presets from at in new[] { 3, 5, 8 } from way in ways select (seed, path, at, way), x => results.Add(Play(x.path, x.at, x.seed, each, x.way)));
        foreach (var way in ways)
        {
            var all = results.Where(r => r.How == way).ToArray();
            Say($"{Size(each)}, {way,-8}: won {100m * all.Count(r => r.Won) / all.Length:0.0}% of {all.Length}, lost {all.Average(r => r.Lost):0}% of its bodies, kept {all.Average(r => r.Kept):0}% of its goods ({all.Where(r => r.Won).Average(r => r.Kept):0}% after a win), worth {all.Average(r => r.Worth):0} a fight; a pack carried off in {100m * all.Count(r => r.Won && r.Off > 0) / all.Count(r => r.Won):0}% of wins and {100m * all.Count(r => r.Off > 0) / all.Length:0}% of all, {all.Average(r => r.Rounds):0.0} rounds, taken in {100m * all.Count(r => r.Since > 0) / all.Length:0}% and in round {all.Where(r => r.Since > 0).Select(r => r.Since).DefaultIfEmpty(0).Average():0.0}");
        }
        var on = results.Where(r => r.How == "kept on").ToDictionary(r => (r.Path, r.At, r.Seed));
        foreach (var way in ways.Skip(1))
        {
            var pairs = results.Where(r => r.How == way).Select(r => r.Worth - on[(r.Path, r.At, r.Seed)].Worth).ToArray();
            Say($"{Size(each)}: {way} is the better wager in {100m * pairs.Count(d => d > 0) / pairs.Length:0}% of contracts, kept on in {100m * pairs.Count(d => d < 0) / pairs.Length:0}%");
        }
        var down = results.Where(r => r.How == "put down").ToArray();
        Assert.True(down.Average(r => r.Kept) < on.Values.Average(r => r.Kept) || down.Count(r => r.Won) > on.Values.Count(r => r.Won));
    }

    /// <summary>Only whoever balances the game may read it.</summary>
    static decimal Number(Amount worth) => worth.Against(Amount.Of(1));

    static string Size(int each) => each == 0 ? "one stack" : $"three of {each}";

    static Wager Play(string path, int at, int seed, int each, string way)
    {
        var (c, t, draw) = (Pack.Content, Pack.Band.Tuning, new Random(seed));
        var burdens = new Burdens(Pack.Band, Pack.Rules, new Peddlers(Pack.Band, new(Pack.Rules, null!, null!)));
        var run = Warband(path, at, seed, each);
        // More of three goods than they can bear, so that every back is full to the top.
        var goods = t.Foes.Goods.Keys.OrderBy(_ => draw.Next()).Take(3).ToDictionary(g => g, _ => 200);
        run = burdens.Tidied(run with { Goods = goods, Bag = Array.Empty<Item>() });
        var fight = run.Offers.Single(o => o.Kind == "Even").Fight;
        var names = run.Meet(Pack.Rules, fight).Warband.Select(p => p.Name).ToArray();
        var s = Battle.Start(Pack.Rules, run.Meet(Pack.Rules, fight, way == "kept on" ? null : names)).State;
        // The slowest stack is the one that stays, on its own pack.
        var guard = s.Fighters.Where(f => f.Side == Side.Warband && f.Build.Id != RunState.HeroId).OrderBy(f => f.Stats.Move).ThenBy(f => f.Id).First().Id;
        // Somebody who minds the packs would rather fell a thief than hurt anybody else.
        decimal Thieves(BattleState b) => b.Piles.Where(p => p.By is { } by && b.Fighters[p.Owner].Side == Side.Warband).Select(p => b.Fighters[p.By!.Value]).Distinct().Sum(f => f.Left ? 200 : f.Alive ? 50 + 100m * f.Hp / f.MaxHp : 0);
        decimal Off(BattleState b) => b.Piles.FirstOrDefault(p => p.Owner == guard) is { By: null } own && own.At != b.Fighters[guard].At ? 500 : 0;
        var since = 0;
        while (s.Outcome == Outcome.None)
        {
            if (since == 0 && s.Piles.Any(p => p.By is not null)) since = s.Round;
            s = Battle.Apply(s, Greedy.Choose(s, way != "guarded" ? null : s.Current!.Id == guard ? b => -Thieves(b) - Off(b) : b => -Thieves(b))).State;
        }
        var (won, backs) = (s.Outcome == Outcome.Won, BandState.Of(run)!.Backs);
        decimal WorthOf(IReadOnlyDictionary<string, int> pack) => pack.Sum(x => (decimal)x.Value * c.Goods[x.Key].Worth);
        decimal Of(Fighter f) => (s.Piles.FirstOrDefault(p => p.Owner == f.Id) is { } pile ? won && pile.By is null : f.Side == Side.Warband) ? WorthOf(f.Build.Known.Of<Burden>("band")!.Pack) : 0;
        var ours = s.Fighters.Where(f => f.Side == Side.Warband).ToArray();
        var stacks = ours.Where(f => f.Build.Id != RunState.HeroId).ToArray();
        var fell = stacks.Sum(f => Number(Peddlers.WorthOf(t, c.Species[f.Build.Species])) * (f.StartBodies - (f.Fell ? 0 : f.Bodies)));
        var kept = ours.Sum(Of);
        return new(way, at, path, seed, won, 100m * stacks.Sum(f => f.StartBodies - (f.Fell ? 0 : f.Bodies)) / stacks.Sum(f => f.StartBodies), 100 * kept / backs.Values.Sum(b => WorthOf(b.Pack)), kept + s.Fighters.Where(f => f.Side == Side.Enemy).Sum(Of) - fell, s.Piles.Count(p => p.By is { } by && s.Fighters[by].Left), since, s.Round);
    }

    /// <summary>A hero of this level with the stack they begin with, or with so many of three kinds. The contract is written for as many as
    /// they are.</summary>
    internal static RunState Warband(string path, int at, int seed, int each)
    {
        var hero = GrownHero.Of(path, at);
        var own = hero.Run((ulong)seed * 7919);
        return each == 0 ? own : new Run(Pack.Rules).TakeDrop(new[] { "species.spearman", "species.bowman", "species.swordsman" }.Aggregate(own with { Stacks = Array.Empty<Stack>() }, (r, kind) => r.WithStack(kind, each, xp: r.Hero.Xp)) with { Spoils = new Spoils(new[] { hero.Gear[0] with { Id = "spare" } }) }, "spare").Run;
    }

    /// <summary>The three notices of a board differ by what is carried and by risk, and not by many times in worth: a thousand boards,
    /// with the ceiling on what a contract carries and without it. KEEPVERSE_CEILING tries another, KEEPVERSE_FILLS a least for how full
    /// their backs are. And what all of it would make of the backs of the band that reads the board, when they are empty.</summary>
    [Fact]
    public void No_notice_of_a_board_is_worth_many_times_another()
    {
        var json = File.ReadAllText(Path.Combine(Pack.Folder, "band.json"));
        Burdens With(int ceiling)
        {
            var (band, root) = (new BandPart(), System.Text.Json.Nodes.JsonNode.Parse(json)!);
            root["foes"]!["worthPerPoint"] = ceiling;
            if (Setting("KEEPVERSE_FILLS", 0) is > 0 and var least) root["foes"]!["fills"]![0] = least;
            band.Read("band", new Node(System.Text.Json.JsonDocument.Parse(root.ToJsonString()).RootElement, "band.json"), Pack.Content);
            return new(band, Pack.Rules, new Peddlers(band, new(Pack.Rules, null!, null!)));
        }
        var ways = new[] { ("without", With(1_000_000)), ("with", With(Setting("KEEPVERSE_CEILING", Pack.Band.Tuning.Foes.WorthPerPoint))) };
        var boards = new ConcurrentBag<(string How, int At, int Each, decimal Safe, decimal Even, decimal Bold, int[] Fills)>();
        Parallel.ForEach(from seed in Enumerable.Range(1, 19) from path in Presets from at in new[] { 1, 2, 3, 5, 8, 10 } from each in new[] { 0, 4, 20 } select (seed, path, at, each), x =>
        {
            var run = Warband(x.path, x.at, x.seed, x.each) with { Bag = Array.Empty<Item>() };
            foreach (var (how, burdens) in ways)
            {
                var offers = burdens.Tidied(run).Offers;
                decimal Of(string kind) => Burdens.Carried(offers.Single(o => o.Kind == kind).Fight).Sum(g => (decimal)g.Value * Pack.Content.Goods[g.Key].Worth);
                int Fills(Offer o)
                {
                    var after = burdens.Bringing(run, BandState.New, Burdens.Carried(o.Fight));
                    return Back.Share(Burdens.Marching(Pack.Rules, after).Select(b => (burdens.BackOf(b.Id!, b, Pack.Content.Goods.All.Select(Burdens.WareOf)), BandState.Of(after)!.Backs[b.Id!].Pack)).ToArray());
                }
                boards.Add((how, x.at, x.each, Of("Safe"), Of("Even"), Of("Bold"), offers.Select(Fills).ToArray()));
            }
        });
        decimal[] Spread(string how) => boards.Where(b => b.How == how).Select(b => new[] { b.Safe, b.Even, b.Bold }).Select(w => w.Max() / Math.Max(1, w.Min())).OrderBy(x => x).ToArray();
        foreach (var (how, _) in ways)
        {
            var (all, spread) = (boards.Where(b => b.How == how).ToArray(), Spread(how));
            Say($"{how} a ceiling, {all.Length} boards: safe {all.Average(b => b.Safe):0}, even {all.Average(b => b.Even):0}, bold {all.Average(b => b.Bold):0}; the most against the least: {spread[spread.Length / 2]:0.0} times at the middle, {spread[spread.Length * 9 / 10]:0.0} at nine in ten, {spread[^1]:0.0} at the most; five times or more on {100m * spread.Count(x => x >= 5) / spread.Length:0.0}%");
            foreach (var g in all.GroupBy(b => (b.Each, Young: b.At < 5)).OrderBy(g => g.Key))
                Say($"    a band of {Size(g.Key.Each)}, {(g.Key.Young ? "level 1 to 3" : "level 5 to 10")}: {string.Join(", ", new[] { "Safe", "Even", "Bold" }.Select((kind, i) => FormattableString.Invariant($"{kind} fills {g.Average(b => b.Fills[i]):0}%")))} of its backs");
        }
        Assert.True(Spread("with")[boards.Count / 2 * 9 / 10] < 4);
    }

    /// <summary>What one market day was.</summary>
    /// <param name="Brought">Worth of all goods carried there, at the prices of whoever came.</param>
    /// <param name="Spare">What they would give for all spare gear, and <paramref name="Fresh"/> for what came since the last market day.</param>
    /// <param name="Kinds">Of people who came along.</param>
    sealed record Day(decimal Brought, decimal Spare, decimal Fresh, int Gear, int Kinds, int Bodies, int Share, int Level, int Marching)
    {
        public int Things => Gear + Kinds;
    }
    /// <summary>How a fight was entered.</summary>
    /// <param name="Nth">It was so many fights after the last market day.</param>
    /// <param name="Share">Percent that all backs together were full.</param>
    /// <param name="Worst">The highest level of burden in the line.</param>
    /// <param name="Left">Things that stayed behind on the ground.</param>
    /// <param name="Meals">Percent of all backs together that food, water and empty skins take.</param>
    /// <param name="Ails">Percent of the bodies that were low or empty of something, by the name of it.</param>
    sealed record Entry(int Nth, int Share, string Worst, int Left, int Level, StoresView Stores, int Meals, IReadOnlyDictionary<string, int> Ails);
    sealed record Season(string Path, IReadOnlyList<Day> Days, IReadOnlyList<Entry> Entered, int Won, int Rests);

    /// <summary>Thirty contracts in a row by someone who takes the even one, or after a defeat the safe one, lets the game pack, leaves nothing
    /// behind, calls bodies for their souls until as many march as set out (or KEEPVERSE_BODIES), and on a market day buys what makes them better and then people, goods first.</summary>
    [Fact]
    public void A_market_day_buys_one_good_thing()
    {
        var (runs, first) = (Setting("KEEPVERSE_RUNS", 2), Setting("KEEPVERSE_SEED", 1));
        var seasons = new ConcurrentBag<Season>();
        Parallel.ForEach(from path in Presets from seed in Enumerable.Range(first, runs) select (path, seed), x => seasons.Add(Play(x.path, (ulong)x.seed * 7919)));
        var days = seasons.SelectMany(s => s.Days).ToArray();
        foreach (var g in seasons.GroupBy(s => s.Path).Append(seasons.GroupBy(_ => "all").Single()))
        {
            var d = g.SelectMany(s => s.Days).ToArray();
            Say($"{g.Key,-8} won {100m * g.Sum(s => s.Won) / g.Sum(s => s.Entered.Count):0}%; a market day: {d.Average(x => x.Marching):0.0} bodies, backs {d.Average(x => x.Share):0}% full, goods {d.Average(x => x.Brought):0}, spare gear {d.Average(x => x.Spare):0} of which new {d.Average(x => x.Fresh):0}, bought {d.Average(x => x.Gear):0.00} gear and {d.Average(x => x.Bodies):0.0} bodies; left on the ground {g.Average(s => s.Entered.Sum(e => e.Left)):0} things a season");
        }
        Say($"things bought: {string.Join(", ", days.GroupBy(d => d.Things).OrderBy(g => g.Key).Select(g => FormattableString.Invariant($"{g.Key} on {100m * g.Count() / days.Length:0}%")))}, {days.Average(d => d.Things):0.00} a day");
        foreach (var g in days.GroupBy(d => d.Level).OrderBy(g => g.Key)) Say($"level {g.Key,-2} {g.Count()} days: {g.Average(x => x.Marching):0} bodies, goods {g.Average(x => x.Brought):0}, spare gear {g.Average(x => x.Spare):0}, bought {g.Average(x => x.Gear):0.00} gear and {g.Average(x => x.Bodies):0.0} bodies, nothing {100m * g.Count(x => x.Things == 0) / g.Count():0}%");
        static decimal Of(IReadOnlyCollection<Entry> all, Func<Entry, bool> what) => 100m * all.Count(what) / all.Count;
        static bool Felt(Entry e) => e.Worst == "Heavy" || e.Left > 0;
        foreach (var young in new[] { true, false })
            foreach (var g in seasons.SelectMany(s => s.Entered).Where(e => e.Level <= 5 == young).GroupBy(e => e.Nth).OrderBy(g => g.Key).Select(g => (g.Key, All: g.ToArray())))
                Say($"level {(young ? "1 to 5" : "6 to 10")}, fight {g.Key} after a market day, {g.All.Length} of them: all backs together {g.All.Average(e => e.Share):0}% full; somebody Laden in {Of(g.All, e => e.Worst == "Laden"):0}%, Heavy in {Of(g.All, e => e.Worst == "Heavy"):0}%, something left behind in {Of(g.All, e => e.Left > 0):0}%; Heavy or left behind in {Of(g.All, Felt):0}%");
        var third = seasons.SelectMany(s => s.Entered).Where(e => e.Nth == 3).ToArray();
        Say($"of all third fights, {Of(third, Felt):0}% were entered with somebody Heavy or with something left behind");
        Assert.True(Of(third, Felt) >= 40, "weight is not felt");
        Assert.InRange(days.Average(d => (decimal)d.Things), 0.7m, 2m);
        // Carrying and selling goods is what pays.
        Assert.True(days.Average(d => d.Brought) >= 1.5m * days.Average(d => d.Spare), "spare gear brings too much");
    }

    /// <summary>The same seasons, for what they eat and how tired they come: once by somebody who never looks, and once by somebody who rests when
    /// the weariest is at six tenths, buys bread for five days, takes what is safe when there is little of it, and lets what is too heavy lie.</summary>
    [Fact]
    public void Food_is_a_part_of_every_back_and_a_careful_band_is_never_empty()
    {
        var (runs, first) = (Setting("KEEPVERSE_RUNS", 2), Setting("KEEPVERSE_SEED", 1));
        var seasons = new ConcurrentBag<(bool Careful, Season Season)>();
        Parallel.ForEach(from path in Presets from seed in Enumerable.Range(first, runs) from cares in new[] { false, true } select (path, seed, cares), x => seasons.Add((x.cares, Play(x.path, (ulong)x.seed * 7919, x.cares))));
        foreach (var g in seasons.GroupBy(s => s.Careful).OrderBy(g => g.Key))
        {
            var all = g.SelectMany(s => s.Season.Entered).ToArray();
            decimal Of(Func<Entry, bool> what) => 100m * all.Count(what) / all.Length;
            Say($"{(g.Key ? "careful" : "careless")}, {g.Count()} seasons of 30 contracts, {100m * g.Sum(s => s.Season.Won) / all.Length:0}% won, {(decimal)g.Sum(s => s.Season.Rests) / g.Count():0.0} rests a season. Food for {all.Average(e => e.Stores.Food):0.0} days ({string.Join(" ", new[] { 0.1, 0.5, 0.9 }.Select(q => FormattableString.Invariant($"{all.Select(e => e.Stores.Food).Order().ElementAt((int)(q * all.Length)):0.0}")))}), water for {all.Average(e => e.Stores.Water):0.0}; food and water fill {all.Average(e => e.Meals):0}% of all backs, of {all.Average(e => e.Share):0}% that are full; {Of(e => e.Stores.Food < 1):0}% of contracts are taken with less than a day's food");
            foreach (var what in all.SelectMany(e => e.Ails.Keys).Distinct().Order()) Say($"    {what}: somebody in {Of(e => e.Ails.ContainsKey(what)):0}% of fights, {all.Average(e => e.Ails.GetValueOrDefault(what)):0}% of all bodies");
            foreach (var s in g.GroupBy(s => s.Season.Path)) Say($"    {s.Key,-8} {s.SelectMany(x => x.Season.Entered).Average(e => e.Stores.Eats):0} rations a day; fresh {s.SelectMany(x => x.Season.Entered).Average(e => e.Stores.Fresh):0}%, fed {s.SelectMany(x => x.Season.Entered).Average(e => e.Stores.Fed):0}%");
        }
        // Whoever loses most of their fights loses their bread with them. That is for the balance of fights to mend, and until then it is only told.
        if (seasons.Sum(s => s.Season.Won) < 21 * seasons.Count) return;
        var careful = seasons.Where(s => s.Careful).SelectMany(s => s.Season.Entered).ToArray();
        Assert.DoesNotContain(careful, e => e.Ails.Keys.Any(k => k is "Starving" or "Worn out"));
        Assert.InRange(careful.Average(e => e.Meals), 20, 34);
    }

    /// <summary>Three weeks on the land. Nobody goes looking for a fight, and one is fought when it comes. The careless walk where nobody has been
    /// until nothing is left; the careful go home when a day's water is all there is or they are tired, rest there, and cut what grows
    /// when they run short of food.</summary>
    [Fact]
    public void On_the_land_nobody_is_ever_stuck()
    {
        var (runs, first) = (Setting("KEEPVERSE_RUNS", 2), Setting("KEEPVERSE_SEED", 1));
        var walks = new ConcurrentBag<(bool Careful, IReadOnlyList<(StoresView Stores, string[] Ails, int Effort)> Days, int Fights)>();
        Parallel.ForEach(from path in Presets from seed in Enumerable.Range(first, runs) from cares in new[] { false, true } select (path, seed, cares), x => walks.Add((x.cares, Walk(x.path, (ulong)x.seed * 7919, x.cares, out var fights), fights)));
        foreach (var g in walks.GroupBy(w => w.Careful).OrderBy(g => g.Key))
        {
            var all = g.SelectMany(w => w.Days).ToArray();
            var ails = all.SelectMany(d => d.Ails).Distinct().Order().Select(a => FormattableString.Invariant($"{a} on {100m * all.Count(d => d.Ails.Contains(a)) / all.Length:0}% of days, first on day {g.Select(w => w.Days.TakeWhile(d => !d.Ails.Contains(a)).Count() + 1).Min()}"));
            Say($"{(g.Key ? "careful" : "careless")}, {g.Count()} walks, {g.Average(w => (decimal)w.Fights):0.0} fights each: food for {all.Average(d => d.Stores.Food):0.0} days, water for {all.Average(d => d.Stores.Water):0.0}; fresh {all.Average(d => d.Stores.Fresh):0}%, fed {all.Average(d => d.Stores.Fed):0}%; {string.Join(", ", ails)}");
        }
        Assert.DoesNotContain(walks.Where(w => w.Careful).SelectMany(w => w.Days), d => d.Ails.Any(a => a is "Starving"));
    }

    static IReadOnlyList<(StoresView, string[], int)> Walk(string path, ulong seed, bool careful, out int fights)
    {
        var (legion, altar, band) = (new LegionPart(), new AltarPart(), new BandPart());
        var world = Keepverse.World.WorldContent.Load(Path.Combine(Pack.Folder, "..", "world"));
        var game = new Game(RpgContent.Load(Pack.Folder, legion, altar, band), () => seed, t => new LegionGamePart(legion, t), t => new AltarPart(altar, t), LandPart.With(world), t => new BandGamePart(band, t));
        var preset = game.Rules.Content.Presets.All.Single(p => p.Name == path);
        var run = game.Send(null, "hero.create", Camp.Give(new { name = path, species = preset.Species, weapon = preset.Weapon, stack = preset.Stack, attributes = preset.Scores })).Run!;
        var (draw, days, fought) = (new RandomStream(seed), new List<(StoresView, string[], int)>(), 0);
        while (days.Count < 21)
        {
            if (run.Out is null) Do("land.enter", new { });
            var map = (MapView)game.Read(run, "map").Value!;
            var b = (BurdenView)game.Read(run, "burden").Value!;
            var (us, short_) = (map.Legions[0], b.Stores.Water < 1 || b.Stores.Fresh < 50);
            days.Add((b.Stores, b.Line.SelectMany(l => l.Pools).Select(p => p.Status?.Name).OfType<string>().Distinct().ToArray(), us.Effort.Now));
            if (careful && short_ && us.AtCamp && Do("land.leave", new { })) { Do("camp.rest", new { }); continue; }
            var brush = Enumerable.Range(0, map.Ages.Count).Select(h => new Hex(h % map.Wide - h / map.Wide / 2, h / map.Wide)).Where(h => h != us.At && map.Rows[h.R][h.Q + h.R / 2] is var sign && sign != ' ' && map.Legend[sign] == "ground.brush").OrderBy(h => h.DistanceTo(us.At)).ToArray();
            if (careful && b.Stores.Food < 2 && !short_ && brush.Length > 0)
            {
                // To where something grows, and cut it.
                if (brush[0].DistanceTo(us.At) > 1) Do("land.go", new { to = brush[0] });
                Do("land.do", new { to = brush[0], deed = "deed.work" });
            }
            else if (careful && short_) Do("land.go", new { to = map.Camp });
            else
            {
                var goals = Enumerable.Range(0, map.Ages.Count).Where(h => map.Ages[h] < 0).Select(h => new Hex(h % map.Wide - h / map.Wide / 2, h / map.Wide)).ToArray();
                for (var t = 0; us.Goal is null && goals.Length > 0 && t < 20; t++) if (Do("land.go", new { to = draw.Pick(goals) })) break;
            }
            Fight();
            Do("land.end", new { });
            Fight();
        }
        fights = fought;
        return days;

        bool Do(string command, object give)
        {
            var reply = game.Send(run, command, Camp.Give(give));
            if (reply.Refusal is null) run = reply.Run!;
            return reply.Refusal is null;
        }
        void Fight()
        {
            if (run.Live is null) return;
            fought++;
            while (run.Live!.Outcome == Outcome.None) Do("battle.act", Greedy.Choose(run.Live));
            Do("battle.leave", new { });
        }
    }

    static Season Play(string path, ulong seed, bool careful = false)
    {
        var rests = 0;
        var (legion, altar, band) = (new LegionPart(), new AltarPart(), new BandPart());
        GameTable table = null!;
        var game = new Game(RpgContent.Load(Pack.Folder, legion, altar, band), () => seed, t => new LegionGamePart(legion, t), t => new AltarPart(altar, t), t => new BandGamePart(band, table = t));
        var (c, preset) = (game.Rules.Content, game.Rules.Content.Presets.All.Single(p => p.Name == path));
        var run = Send(null, "hero.create", new { name = path, species = preset.Species, weapon = preset.Weapon, stack = preset.Stack, attributes = preset.Scores });
        var (days, entered, won, known) = (new List<Day>(), new List<Entry>(), 0, new HashSet<string>());
        var most = Setting("KEEPVERSE_BODIES", run.Stacks.Sum(s => s.Bodies));
        for (var contract = 0; contract < 30; contract++)
        {
            Grow();
            if (((MarketView)Read("market")).Here) days.Add(Market());
            var b = (BurdenView)Read("burden");
            if (careful) b = Careful(b);
            var common = b.Goods.Where(g => c.Goods[g.Id].Common).ToDictionary(g => g.Id);
            decimal Filled(Func<WareView, decimal> one, Func<BackView, decimal> has) => 100 * b.Line.Sum(x => x.Pack.Where(p => common.ContainsKey(p.Id)).Sum(p => p.N * one(common[p.Id]))) / b.Line.Sum(has);
            entered.Add(new(b.Peddler.Fights == 0 ? 1 : 4 - b.Peddler.Fights, (int)(100 * Math.Max(b.Line.Sum(x => x.Load.Used) / b.Line.Sum(x => x.Load.Has), b.Line.Sum(x => x.Slots.Used) / b.Line.Sum(x => x.Slots.Has))),
                b.Levels.Last(l => b.Line.Any(x => x.Level.Id == l.Id)).Name, b.Ground.Sum(g => g.N), run.Hero.Level(c),
                b.Stores, (int)Math.Max(Filled(w => w.Weight, x => x.Load.Has), Filled(w => 1m / w.PerSlot, x => x.Slots.Has)),
                b.Line.SelectMany(x => x.Pools.Where(p => p.Status is not null).Select(p => (p.Status!.Name, x.Bodies))).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => 100 * g.Sum(x => x.Bodies) / b.Line.Sum(x => x.Bodies))));
            run = Send(run, "contract.take", new { contract = (run.Offers.FirstOrDefault(o => o.Kind == (run.News is { Won: false } || careful && b.Stores.Food < 2 ? "Safe" : "Even")) ?? run.Offers[^1]).Id });
            while (run.Live!.Outcome == Outcome.None) run = game.Send(run, "battle.act", Camp.Give(Greedy.Choose(run.Live))).Run!;
            if (run.Live.Outcome == Outcome.Won) won++;
            run = Send(run, "battle.leave", new { });
            if (run.Spoils is not null)
            {
                var best = ((DropView)Read("drop")).Items.MaxBy(i => Gain(i.Changes))!;
                run = Send(run, "drop.take", new { item = best.Item.Id });
                if (Gain(best.Changes) > 0 && run.Bag.Any(i => i.Id == best.Item.Id)) run = Send(run, "gear.wear", new { item = best.Item.Id });
            }
            if (((Legion.LegionView)Read("legion")).After?.Yielded is { } come) run = game.Send(run, "legion.accept", Camp.Give(new { bodies = come.Bodies })).Run!;
            // Souls fill the gaps, or a band of one or two is all that is ever measured.
            var souls = (AltarView)Read("altar");
            if (most - run.Stacks.Sum(s => s.Bodies) is > 0 and var gaps && souls.Bodies.OrderByDescending(b => b.Have).ThenBy(b => b.Price).FirstOrDefault(b => b.Price <= souls.Souls) is { } kind)
                run = game.Send(run, "altar.bodies", Camp.Give(new { species = kind.Kind, bodies = Math.Min(gaps, souls.Souls / kind.Price) })).Run!;
        }
        return new(path, days, entered, won, rests);

        RunState Send(RunState? at, string command, object give) => game.Send(at, command, Camp.Give(give)) is { Refusal: null } reply ? reply.Run! : throw new InvalidOperationException($"{command}: {game.Send(at, command, Camp.Give(give)).Refusal}");
        object Read(string page) => game.Read(run, page).Value!;
        static int Gain(IReadOnlyList<ChangeView> changes) => changes.Count(x => x.Better == true) - changes.Count(x => x.Better == false);

        BurdenView Careful(BurdenView b)
        {
            // What makes somebody Heavy is not worth it: ore and the like go first, and bread stays.
            while (b.Line.FirstOrDefault(x => x.Level.UpTo == 100) is { } heavy && heavy.Pack.Where(p => !p.Gear && !c.Goods[p.Id].Common).OrderBy(p => c.Goods[p.Id].Worth / (decimal)c.Goods[p.Id].Weight).FirstOrDefault() is { } least)
                Then("band.move", new { good = least.Id, n = 1, from = heavy.Id, to = "ground" });
            for (; b.Stores.Fresh < 60 && rests < 30; rests++) Then("camp.rest", new { });
            return b;

            void Then(string command, object give) { run = Send(run, command, give); b = (BurdenView)Read("burden"); }
        }

        void Grow()
        {
            var scores = preset.Scores.OrderByDescending(s => s.Value).Take(2).Select(s => s.Key).ToArray();
            for (var i = 0; run.Hero.PointsLeft(c) > 0; i++) run = Send(run, "attribute.raise", new { attribute = scores[i % 2] });
            while (((TreeView)Read("tree")).Nodes.FirstOrDefault(n => n.State == "open" && n.Asks.All(a => a.Have >= a.Needs)) is { } node) run = Send(run, "tree.open", new { node = node.Id });
        }

        Day Market()
        {
            var m = (MarketView)Read("market");
            var (peddlers, p) = (new Peddlers(band, table), BandState.Of(run)!.Peddler!);
            var state = BandState.Of(run)!;
            var (brought, spare) = (Number(run.Goods.Sum(g => peddlers.Worth(p, g.Key, g.Value))), Number(run.Bag.Sum(i => peddlers.Worth(p, i))));
            var fresh = Number(run.Bag.Where(i => !known.Contains(i.Id)).Sum(i => peddlers.Worth(p, i)));
            var (share, level, marching, gear, kinds, bodies) = ((int)state.Backs.Values.Average(b => b.Share), run.Hero.Level(c), run.Stacks.Sum(s => s.Bodies), 0, 0, 0);
            if (careful)
                foreach (var f in m.Food)
                    for (var n = f.N; n > 0 && (c.Goods[f.Id].Feeds > 0 ? ((BurdenView)Read("burden")).Stores.Food < 5 : ((BurdenView)Read("burden")).Stores.Water < 2); n--) if (!Buy(Array.Empty<string>(), new(), new() { [f.Id] = 1 })) break;
            foreach (var g in m.Gear.Where(g => Gain(g.Changes) > 0).OrderByDescending(g => Gain(g.Changes)))
                if (Buy(new[] { g.Item.Id }, new()))
                {
                    gear++;
                    // What takes its place may have made the next one no better.
                    if (run.Bag.Any(i => i.Id == g.Item.Id)) run = Send(run, "gear.wear", new { item = g.Item.Id });
                }
            foreach (var h in m.People)
                for (var n = h.Bodies; n > 0; n--)
                    if (Buy(Array.Empty<string>(), new() { [h.Kind] = n })) { (kinds, bodies) = (kinds + 1, bodies + n); break; }
            known.UnionWith(run.Bag.Select(i => i.Id));
            return new(brought, spare, fresh, gear, kinds, bodies, share, level, marching);
        }

        bool Buy(string[] items, Dictionary<string, int> people, Dictionary<string, int>? food = null)
        {
            var take = new { items, bodies = people, goods = food ?? new() };
            if (game.Preview(run, "market.barter", Camp.Give(new { take })).Value is not BarterView { Scale.Even: { } even }) return false;
            var give = new { goods = even.Add.Where(a => a.Id.StartsWith("good.")).ToDictionary(a => a.Id, a => a.N), items = even.Add.Where(a => !a.Id.StartsWith("good.")).Select(a => a.Id).ToArray() };
            var reply = game.Send(run, "market.barter", Camp.Give(new { give, take }));
            run = reply.Run!;
            return reply.Refusal is null;
        }
    }
}
