using System.Diagnostics;
using System.Globalization;
using Keepverse.Legion;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Keepverse.World;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Band.Tests;

/// <summary>What a road asks of a band, on the real content. KEEPVERSE_RUNS sets how many webs are walked.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class RoadBalanceTests
{
    readonly ITestOutputHelper _out;
    public RoadBalanceTests(ITestOutputHelper output) => _out = output;
    void Say(FormattableString line) => _out.WriteLine(FormattableString.Invariant(line));
    static int Runs(int otherwise) => int.TryParse(Environment.GetEnvironmentVariable("KEEPVERSE_RUNS"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : otherwise;

    /// <summary>A game with everything that has a say on the road.</summary>
    sealed class Tale
    {
        static readonly WorldContent World = WorldContent.Load(Path.Combine(Pack.Folder, "..", "world"));
        static readonly (LegionPart Legion, BandPart Band) Parts = (new(), new());
        static readonly RpgContent Content = RpgContent.Load(Pack.Folder, Parts.Legion, Parts.Band);
        readonly Game _game;
        IGamePart _land = null!;
        public RunState Run;

        public Tale(ulong seed, string preset, params (string Species, int Bodies)[] stacks)
        {
            _game = new(Content, () => seed, t => new LegionGamePart(Parts.Legion, t), t => _land = LandPart.With(World)(t), t => new BandGamePart(Parts.Band, t), t => new RoadPart(Parts.Band, t));
            var p = Content.Presets.All.Single(x => x.Name == preset);
            Run = null!;
            Do("hero.create", new { name = preset, species = p.Species, weapon = p.Weapon, stack = p.Stack, attributes = p.Scores });
            if (stacks.Length > 0) Run = _game.Load(_game.Save(stacks.Aggregate(Run with { Stacks = Array.Empty<Stack>() }, (r, s) => r.WithStack(s.Species, s.Bodies, xp: r.Hero.Xp))));
        }

        public object? Do(string command, object? give = null) => Try(command, give, out var said) is { } why ? throw new InvalidOperationException($"{command}: {why}") : said;
        public string? Try(string command, object? give, out object? said)
        {
            var reply = _game.Send(Run, command, Camp.Give(give ?? new { }));
            (said, Run) = (reply.Result, reply.Run!);
            return reply.Refusal;
        }
        public void Carry(params (string Good, int N)[] goods) => Run = _game.Load(_game.Save(Run with { Goods = goods.Where(g => g.N > 0).ToDictionary(g => g.Good, g => g.N) }));
        public T Read<T>(string page) => (T)_game.Read(Run, page).Value!;
        public RoadsView Road => Read<RoadsView>("road");
        public StoresView Stores => Read<BurdenView>("burden").Stores;
        IWeb Web => ((LandPart)_land).Web(Run);
        /// <summary>Roads that leave from here and that they know of.</summary>
        public IReadOnlyList<RoadKnown> Ways => Web.RoadsFrom(Run.At!).Select(Web.Road).Where(r => Web.Place(r.Other(Run.At!)).Closed is null).ToArray();
        /// <summary>Half of them have nothing left.</summary>
        public bool Worn => Run.People.Select(p => (p.Id, Bodies: 1)).Concat(Run.Stacks.Select(s => (s.Id, s.Bodies))).Select(x => (x.Bodies, Empty: PoolState.Of(Run, x.Id)!.By["stamina"].Left == 0)).ToArray() is var all && all.Where(x => x.Empty).Sum(x => x.Bodies) * 2 >= all.Sum(x => x.Bodies);
        public void At(string place) => Run = _game.Load(_game.Save(Run with { At = place, Offers = Array.Empty<Offer>() }));
    }

    [Fact]
    public void The_page_is_there_at_once()
    {
        foreach (var stacks in new[] { 1, 4, 8 })
        {
            var tale = new Tale(7, "Captain", new[] { "spearman", "bowman", "swordsman", "lancer", "reed-witch", "cleric", "gryphon", "spearman" }.Take(stacks).Select(s => ($"species.{s}", 8)).ToArray());
            tale.Carry(("good.grain", 8 * stacks), ("good.water", 8 * stacks), ("good.ore", 3 * stacks), ("good.salt", 3 * stacks));
            _ = tale.Road;
            var (clock, before) = (Stopwatch.StartNew(), Process.GetCurrentProcess().TotalProcessorTime);
            for (var n = 0; n < 10; n++) _ = tale.Road;
            Say($"{stacks} stacks: the page takes {clock.ElapsedMilliseconds / 10.0:0} ms, {(Process.GetCurrentProcess().TotalProcessorTime - before).TotalMilliseconds / 10:0} of them at work, for {tale.Road.Choices.Count} roads of {string.Join(" and ", tale.Road.Choices.Select(c => c.Days))} days");
        }
        // Who comes to a land late finds that it has lived all that time.
        var late = new Tale(7, "Captain");
        late.Run = late.Run with { Day = 60 };
        var enters = Stopwatch.StartNew();
        late.Do("land.enter");
        Say($"to go out to a land for the first time on day 60 takes {enters.ElapsedMilliseconds} ms");
    }

    /// <summary>Walks a road to an end of it, and says every evening what is left.</summary>
    /// <param name="Turned">The day on which they had to turn round; none when they arrived.</param>
    sealed record Walk(int Days, int? Turned, IReadOnlyList<string> Evenings, StoresView Left);

    static Walk Along(Tale tale, string road)
    {
        var (from, set, evenings, turned) = (tale.Run.At, tale.Run.Day, new List<string>(), (int?)null);
        void Evening() => evenings.Add(tale.Read<BurdenView>("burden") is var b && b.Stores is var s ? FormattableString.Invariant($"{s.Fresh}% fresh, {s.Fed}% fed, food for {s.Food}, water for {s.Water}, {b.Line.MaxBy(l => l.Share)!.Level.Name}") : "");
        tale.Do("road.take", new { road });
        Evening();
        while (tale.Run.Out is not null)
        {
            if (tale.Try("road.on", null, out _) is not null)
            {
                turned ??= tale.Run.Day - set;
                tale.Do("road.back");
            }
            else Evening();
        }
        return new(tale.Run.Day - set, tale.Run.At == from ? turned : null, evenings, tale.Stores);
    }

    static (Tale Tale, RoadKnown Road) At(Func<RoadKnown, bool> which, ulong from, string preset, params (string, int)[] stacks)
    {
        for (var seed = from; ; seed++)
        {
            // Whoever stands where that road begins may have found out about its other end.
            var tale = new Tale(seed, preset, stacks);
            foreach (var place in tale.Road.Places.Select(p => p.Id))
            {
                tale.At(place);
                if (tale.Road.Roads.FirstOrDefault(r => which(r) && (r.From == place || r.To == place)) is { } road) return (tale, road);
            }
        }
    }

    const string Great = "road.cinder";
    static readonly (string, int)[] Swordsmen = { ("species.swordsman", 12) };

    /// <summary>The fourth proof of the goal: who they are and what they carried decides whether they arrive.</summary>
    [Fact]
    public void Two_bands_take_the_great_dry_road_and_one_of_them_is_turned_back()
    {
        var results = new Dictionary<string, Walk>();
        foreach (var (name, stacks, goods) in new (string, (string, int)[], (string, int)[])[]
        {
            ("12 Swordsmen with 20 sacks of grain and 7 skins of water", Swordsmen, new[] { ("good.grain", 20), ("good.water", 7) }),
            ("8 Gryphons and 4 Reed Witches with the same", new[] { ("species.gryphon", 8), ("species.reed-witch", 4) }, new[] { ("good.grain", 20), ("good.water", 7) }),
            ("12 Lancers with the same", new[] { ("species.lancer", 12) }, new[] { ("good.grain", 20), ("good.water", 7) }),
            ("8 Gryphons and 4 Reed Witches with 20 sacks of grain and one skin of water", new[] { ("species.gryphon", 8), ("species.reed-witch", 4) }, new[] { ("good.grain", 20), ("good.water", 1) }),
            ("12 Lancers with that one skin", new[] { ("species.lancer", 12) }, new[] { ("good.grain", 20), ("good.water", 1) }),
            ("12 Swordsmen with 7 skins and 20 ore", Swordsmen, new[] { ("good.grain", 20), ("good.water", 7), ("good.ore", 20) }),
            ("12 Swordsmen with 17 skins and no ore", Swordsmen, new[] { ("good.grain", 20), ("good.water", 17) }),
            ("12 Swordsmen with no water at all", Swordsmen, new[] { ("good.grain", 20) }),
        })
        {
            var (tale, road) = At(r => r.Kind == Great && r.Days == 5, 1, "Captain", stacks);
            tale.Carry(goods);
            var ahead = tale.Road.Choices.Single(c => c.Road == road.Id).Ahead!;
            var walk = results[name] = Along(tale, road.Id);
            Assert.Equal((walk.Turned is null, walk.Days, walk.Turned), (ahead.Arrives, ahead.Days, ahead.Turned));
            Say($"{name}: {(walk.Turned is { } day ? FormattableString.Invariant($"TURNED BACK on day {day}, home after {walk.Days}") : FormattableString.Invariant($"there after {walk.Days} days"))}");
            foreach (var (evening, n) in walk.Evenings.Select((e, n) => (e, n + 1))) Say($"    day {n}: {evening}");
        }
        Assert.Contains(results.Values, w => w.Turned is null);
        Assert.Contains(results.Values, w => w.Turned is not null);
    }

    [Fact]
    public void A_careful_band_arrives_fit_on_every_kind_of_road()
    {
        foreach (var kind in new[] { "road.drove", "road.coppice", "road.causeway", Great })
            foreach (var (name, stacks) in new (string, (string, int)[])[] { ("12 Swordsmen", new[] { ("species.swordsman", 12) }), ("6 Lancers, 6 Bowmen", new[] { ("species.lancer", 6), ("species.bowman", 6) }), ("30 of three kinds", new[] { ("species.spearman", 10), ("species.bowman", 10), ("species.swordsman", 10) }) })
            {
                var (tale, road) = At(r => r.Kind == kind, 1, "Captain", stacks);
                var s = tale.Stores;
                // Food for the way and two days more, and water when there is none.
                tale.Carry(("good.grain", (int)Math.Ceiling(s.Eats * (road.Days + 2) / 4)), ("good.water", road.Water ? 0 : (int)Math.Ceiling(s.Drinks * road.Days / 4)));
                var began = tale.Read<BurdenView>("burden").Line.MaxBy(l => l.Share)!;
                var walk = Along(tale, road.Id);
                Say($"{kind}, {road.Days} days, {name}: sets out {began.Level.Name} ({began.Share}%), {(walk.Turned is null ? "arrives" : "IS TURNED BACK")} after {walk.Days} days {walk.Left.Fresh}% fresh, {walk.Left.Fed}% fed, with food for {walk.Left.Food} days");
                Assert.Null(walk.Turned);
                Assert.True(walk.Left.Fresh > 0 && walk.Left.Fed == 100);
            }
    }

    /// <summary>Whoever packs and walks without a thought is never stuck: whatever is refused, something else is not.</summary>
    [Fact]
    public void A_careless_band_can_always_do_something()
    {
        var tales = new System.Collections.Concurrent.ConcurrentBag<(int Worn, int Roads, int Turned, int Great, int GreatTurned, int Refused, int Fights)>();
        Parallel.ForEach(Enumerable.Range(1, Runs(20)), new ParallelOptions { MaxDegreeOfParallelism = 6 }, seed =>
        {
            var draw = RandomStream.Of((ulong)seed, "careless");
            var kinds = new[] { "species.spearman", "species.bowman", "species.swordsman", "species.lancer", "species.reed-witch", "species.gryphon" };
            var tale = new Tale((ulong)seed * 7919, draw.Pick(new[] { "Ram", "Kiln", "Captain" }), draw.Pick(kinds, draw.Between((1, 3))).Select(k => (k, draw.Between((2, 12)))).ToArray());
            var (worn, longest, roads, turned, great, greatTurned, refused, fights, forced, kind) = (0, 0, 0, 0, 0, 0, 0, 0, false, "");
            void Pack() => tale.Carry(("good.grain", draw.Between((0, 20))), ("good.water", draw.Between((0, 15))), ("good.ore", draw.Between((0, 30))), ("good.hides", draw.Between((0, 30))));
            // Some of them begin where others first have to find the way to.
            tale.At(draw.Pick(tale.Road.Places).Id);
            Pack();
            while (tale.Run.Day <= 60)
            {
                var (day, from) = (tale.Run.Day, tale.Run.At);
                if (tale.Run.Out is null)
                {
                    var road = draw.Pick(tale.Ways);
                    kind = road.Kind;
                    if (tale.Try("road.take", new { road = road.Id }, out _) is null) { roads++; great += kind == Great ? 1 : 0; forced = false; }
                    else { refused++; tale.Do("camp.rest"); }
                }
                else if (tale.Run.Battle is not null)
                {
                    // They walk off at once, and leave behind what an enemy gets at.
                    fights++;
                    tale.Do("battle.leave");
                }
                else
                {
                    var orders = new[] { "road.on", "road.on", "road.on", "road.on", "road.go", "road.go", "road.rest", "road.back", "road.slip", "road.fight" };
                    if (tale.Try(draw.Pick(orders), null, out _) is not null)
                    {
                        refused++;
                        // Whoever stands in the way is walked past or fought; otherwise one of two directions is open.
                        if (Way.Of(tale.Run)!.Met) { if (tale.Try("road.slip", null, out _) is not null) tale.Do("road.fight"); }
                        else if (tale.Try("road.on", null, out _) is not null) { tale.Do("road.back"); tale.Do("road.on"); forced = true; }
                    }
                    if (tale.Run.Out is null && forced && tale.Run.At == from) { turned++; greatTurned += kind == Great ? 1 : 0; }
                }
                longest = Math.Max(longest, worn = tale.Worn ? worn + tale.Run.Day - day : 0);
                if (tale.Run.Out is null && draw.Chance(60)) Pack();
            }
            tales.Add((longest, roads, turned, great, greatTurned, refused, fights));
        });
        Say($"{tales.Count} webs of 60 days: {tales.Sum(t => t.Roads)} roads taken, turned back on {100m * tales.Sum(t => t.Turned) / tales.Sum(t => t.Roads):0.0}%, of {tales.Sum(t => t.Great)} times on the great one {100m * tales.Sum(t => t.GreatTurned) / Math.Max(1, tales.Sum(t => t.Great)):0}%; {tales.Average(t => t.Refused):0.0} orders refused a tale and always another open, {tales.Average(t => t.Fights):0.0} fights; worn out for {tales.Max(t => t.Worn)} days at the longest, {tales.Average(t => t.Worn):0.0} on the average");
    }
}
