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
        var people = c.Species.All.Where(s => s.Wild is null).ToArray();
        var best = c.Goods.All.ToDictionary(g => g.Id, g =>
        {
            var holds = people.Select(s => (s.Id, Each: camp.BackOf(s.Id, Build.Stack(c, s.Id, 5, 1, Side.Warband), new[] { Burdens.WareOf(g) }).Each(g.Id))).OrderByDescending(x => x.Each).ToArray();
            Say($"{g.Name,-12} {string.Join(", ", holds.Take(3).Select(h => FormattableString.Invariant($"{c.Species[h.Id].Name} {h.Each / 1000m:0.0}")))}");
            return holds[0].Id;
        });
        Assert.Equal(("species.swordsman", "species.spearman", "species.reed-witch"), (best["good.ore"], best["good.cloth"], best["good.oil"]));
    }

    /// <summary>The same fights, with everybody of the player's side at one level of burden.</summary>
    [Fact]
    public void Laden_costs_a_little_and_heavy_much()
    {
        var (fights, first) = (Setting("KEEPVERSE_BATTLES", 12), Setting("KEEPVERSE_SEED", 1));
        var (run, levels) = (new Run(Pack.Rules), new[] { "burden.light", "burden.laden", "burden.heavy" });
        var results = new ConcurrentBag<(string Level, int Times, string Path, int At, bool Won, decimal Lost)>();
        Parallel.ForEach(from seed in Enumerable.Range(first, fights) from path in Presets from at in new[] { 3, 5, 8 } from times in new[] { 1, 4 } from level in levels select (seed, path, at, times, level), x =>
        {
            var hero = GrownHero.Of(x.path, x.at);
            var own = hero.Run((ulong)x.seed * 7919);
            // The larger one has other kinds too, and the contract is written for as many as they are.
            if (x.times > 1) own = run.TakeDrop(new[] { "species.spearman", "species.bowman", "species.swordsman" }.Aggregate(own with { Stacks = Array.Empty<Stack>() }, (r, kind) => r.WithStack(kind, x.times)) with { Spoils = new Spoils(new[] { hero.Gear[0] with { Id = "spare" } }) }, "spare").Run;
            own = (BandState.New with { Backs = own.Stacks.Select(s => s.Id).Append(RunState.HeroId).ToDictionary(id => id, _ => new Burden(x.level, 0, Packs.Empty)) }).In(own);
            var s = Battle.Start(Pack.Rules, own.Meet(Pack.Rules, own.Offers.Single(o => o.Kind == "Even").Fight)).State;
            while (s.Outcome == Outcome.None) s = Battle.Apply(s, Greedy.Choose(s)).State;
            var stacks = s.Fighters.Where(f => f.Build.Id is not null and not RunState.HeroId).ToArray();
            results.Add((x.level, x.times, x.path, x.at, s.Outcome == Outcome.Won, 100m * stacks.Sum(f => f.StartBodies - (f.Fell ? 0 : f.Bodies)) / stacks.Sum(f => f.StartBodies)));
        });
        decimal Won(Func<(string Level, int Times, string Path, int At, bool Won, decimal Lost), bool> of) => results.Where(of).ToArray() is var all ? 100m * all.Count(r => r.Won) / all.Length : 0;
        foreach (var level in levels)
            foreach (var times in new[] { 1, 4 })
                Say($"{level,-13} {(times == 1 ? "one stack " : "three of 4")} {Won(r => r.Level == level && r.Times == times):0.0}% of {results.Count(r => r.Level == level && r.Times == times)}, lost {results.Where(r => r.Level == level && r.Times == times).Average(r => r.Lost):0}% of its bodies; by level {string.Join(" ", new[] { 3, 5, 8 }.Select(at => $"{Won(r => r.Level == level && r.Times == times && r.At == at):0}"))}");
        decimal Cost(string level) => Won(r => r.Level == "burden.light") - Won(r => r.Level == level);
        Say($"Laden costs {Cost("burden.laden"):0.0} points, Heavy {Cost("burden.heavy"):0.0}");
        var noise = 100 / (decimal)Math.Sqrt(results.Count / 3);
        Assert.InRange(Cost("burden.laden"), 1 - noise, 8 + noise);
        Assert.InRange(Cost("burden.heavy"), 12 - noise, 28 + noise);
    }

    /// <summary>What one market day was.</summary>
    /// <param name="Brought">Worth of all goods carried there, at the prices of whoever came.</param>
    /// <param name="Kinds">Of people who came along.</param>
    sealed record Day(decimal Brought, decimal Spare, int Gear, int Kinds, int Bodies, int Share, int Level, int Marching)
    {
        public int Things => Gear + Kinds;
    }
    sealed record Season(string Path, IReadOnlyList<Day> Days, IReadOnlyList<string> Entered, int Won, int Laid);

    /// <summary>Thirty contracts in a row by someone who takes the even one, or after a defeat the safe one, lets the game pack, and on a
    /// market day buys what makes them better and then people, goods first.</summary>
    [Fact]
    public void A_market_day_buys_one_good_thing()
    {
        var (runs, first) = (Setting("KEEPVERSE_RUNS", 4), Setting("KEEPVERSE_SEED", 1));
        var seasons = new ConcurrentBag<Season>();
        Parallel.ForEach(from path in Presets from seed in Enumerable.Range(first, runs) select (path, seed), x => seasons.Add(Play(x.path, (ulong)x.seed * 7919)));
        var days = seasons.SelectMany(s => s.Days).ToArray();
        foreach (var g in seasons.GroupBy(s => s.Path).Append(seasons.GroupBy(_ => "all").Single()))
        {
            var d = g.SelectMany(s => s.Days).ToArray();
            Say($"{g.Key,-8} won {100m * g.Sum(s => s.Won) / g.Sum(s => s.Entered.Count):0}%; a market day: {d.Average(x => x.Marching):0.0} bodies, backs {d.Average(x => x.Share):0}% full, goods {d.Average(x => x.Brought):0}, spare gear {d.Average(x => x.Spare):0}, bought {d.Average(x => x.Gear):0.00} gear and {d.Average(x => x.Bodies):0.0} bodies; left on the ground {g.Average(s => s.Laid):0} things a season");
        }
        Say($"things bought: {string.Join(", ", days.GroupBy(d => d.Things).OrderBy(g => g.Key).Select(g => FormattableString.Invariant($"{g.Key} on {100m * g.Count() / days.Length:0}%")))}, {days.Average(d => d.Things):0.00} a day");
        foreach (var g in days.GroupBy(d => d.Level).OrderBy(g => g.Key)) Say($"level {g.Key,-2} {g.Count()} days: {g.Average(x => x.Marching):0} bodies, goods {g.Average(x => x.Brought):0}, spare gear {g.Average(x => x.Spare):0}, bought {g.Average(x => x.Gear):0.00} gear and {g.Average(x => x.Bodies):0.0} bodies, nothing {100m * g.Count(x => x.Things == 0) / g.Count():0}%");
        var entered = seasons.SelectMany(s => s.Entered).ToArray();
        foreach (var g in entered.GroupBy(e => e).OrderBy(g => g.Key)) Say($"entered with somebody {g.Key}: {100m * g.Count() / entered.Length:0}% of fights");
        Assert.InRange(days.Average(d => (decimal)d.Things), 0.7m, 2m);
    }

    static Season Play(string path, ulong seed)
    {
        var (legion, band) = (new LegionPart(), new BandPart());
        GameTable table = null!;
        var game = new Game(RpgContent.Load(Pack.Folder, legion, band), () => seed, t => new LegionGamePart(legion, t), t => new BandGamePart(band, table = t));
        var (c, preset) = (game.Rules.Content, game.Rules.Content.Presets.All.Single(p => p.Name == path));
        var run = Send(null, "hero.create", new { name = path, species = preset.Species, weapon = preset.Weapon, stack = preset.Stack, attributes = preset.Scores });
        var (days, entered, won, laid) = (new List<Day>(), new List<string>(), 0, 0);
        for (var contract = 0; contract < 30; contract++)
        {
            Grow();
            if (((MarketView)Read("market")).Here) days.Add(Market());
            laid += BandState.Of(run)!.Ground.Sum(h => h.N);
            entered.Add(c.Parts.OfType<BandPart>().Single().Tuning.Levels.All.Last(l => BandState.Of(run)!.Backs.Values.Any(b => b.Level == l.Id)).Name);
            run = Send(run, "contract.take", new { contract = run.Offers.Single(o => o.Kind == (run.News is { Won: false } ? "Safe" : "Even")).Id });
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
        }
        return new(path, days, entered, won, laid);

        RunState Send(RunState? at, string command, object give) => game.Send(at, command, Camp.Give(give)) is { Refusal: null } reply ? reply.Run! : throw new InvalidOperationException($"{command}: {game.Send(at, command, Camp.Give(give)).Refusal}");
        object Read(string page) => game.Read(run, page).Value!;
        static int Gain(IReadOnlyList<ChangeView> changes) => changes.Count(x => x.Better == true) - changes.Count(x => x.Better == false);

        void Grow()
        {
            var scores = preset.Scores.OrderByDescending(s => s.Value).Take(2).Select(s => s.Key).ToArray();
            for (var i = 0; run.PointsLeft(c) > 0; i++) run = Send(run, "attribute.raise", new { attribute = scores[i % 2] });
            while (run.NodesLeft(c) > 0 && ((TreeView)Read("tree")).Nodes.FirstOrDefault(n => n.State == "open") is { } node) run = Send(run, "tree.open", new { node = node.Id });
        }

        Day Market()
        {
            var m = (MarketView)Read("market");
            var (peddlers, p) = (new Peddlers(band, table), BandState.Of(run)!.Peddler!);
            var state = BandState.Of(run)!;
            var (brought, spare) = (run.Goods.Sum(g => peddlers.Worth(p, g.Key, g.Value)) / 1000m, run.Bag.Sum(i => peddlers.Worth(i)) / 1000m);
            var (share, level, marching, gear, kinds, bodies) = ((int)state.Backs.Values.Average(b => b.Share), run.Level(c), run.Stacks.Sum(s => s.Bodies), 0, 0, 0);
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
            return new(brought, spare, gear, kinds, bodies, share, level, marching);
        }

        bool Buy(string[] items, Dictionary<string, int> people)
        {
            var take = new { items, bodies = people };
            if (game.Preview(run, "market.barter", Camp.Give(new { take })).Value is not BarterView { Scale.Even: { } even }) return false;
            var give = new { goods = even.Add.Where(a => a.Id.StartsWith("good.")).ToDictionary(a => a.Id, a => a.N), items = even.Add.Where(a => !a.Id.StartsWith("good.")).Select(a => a.Id).ToArray() };
            var reply = game.Send(run, "market.barter", Camp.Give(new { give, take }));
            run = reply.Run!;
            return reply.Refusal is null;
        }
    }
}
