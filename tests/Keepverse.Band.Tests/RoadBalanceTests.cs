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
        public RunState Run;

        public Tale(ulong seed, string preset, params (string Species, int Bodies)[] stacks)
        {
            _game = new(Content, () => seed, t => new LegionGamePart(Parts.Legion, t), LandPart.With(World), t => new BandGamePart(Parts.Band, t), t => new RoadPart(Parts.Band, t));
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
        public StoresView Stores => Road.Stores;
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
    }
}
