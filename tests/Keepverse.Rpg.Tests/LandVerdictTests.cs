using System.Diagnostics;
using System.Text.Json;
using Keepverse.World;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Rpg.Tests;

/// <summary>The lands of the real pack.</summary>
[Trait("Category", "ContentVerdict")]
public class LandVerdictTests
{
    static readonly WorldContent World = WorldContent.Load(Path.Combine(Path.GetDirectoryName(Pack.Folder)!, "world"));
    static readonly Herds Herds = new(Pack.Rules, World);
    static readonly Land Land = new(World, Herds, new Moods(Pack.Rules, World));
    static readonly Forge Forge = new(World, (what, strength, draw) => Herds.Census(what, strength, 3, draw));
    static World.World Enter(World.World w) => Land.Enter(w, new("us", Kinds.Legion, "us", 0, new Dictionary<string, int> { [Marching.Effort] = 16, [Marching.Day] = 16, [Marching.Bodies] = 4, [Herds.Level] = 3 }), "enter");
    readonly ITestOutputHelper _out;
    public LandVerdictTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Lands => World.Lands.All.Select(l => new object[] { l.Id });

    [Theory, MemberData(nameof(Lands))]
    public void Every_seed_gives_a_land_worth_walking(string land)
    {
        var (first, clock, gate) = (0, Stopwatch.StartNew(), new object());
        var bad = new List<string>();
        // KEEPVERSE_SEEDS=1000 is the full check; two hundred tell a weak forge as well.
        var seeds = int.TryParse(Environment.GetEnvironmentVariable("KEEPVERSE_SEEDS"), out var n) ? n : 200;
        Parallel.For(1, seeds + 1, seed =>
        {
            var forged = Forge.Make(land, (ulong)seed);
            var w = Enter(forged.World);
            // Some steps into it, ten days at once and one by one.
            var draw = RandomStream.Of((ulong)seed, "test");
            for (var i = 0; i < 4; i++) w = Land.Send(w, new($"k{i}", "go", "us", draw.Below(w.Page.Grid.Count))).World;
            var (ten, one) = (Land.Days(w, 10).World, w);
            for (var i = 0; i < 10; i++) one = Land.Days(one, 1).World;
            lock (gate)
            {
                if (forged.Failed.Count == 0) first++;
                if (forged.Failed.Count == Forge.Most) bad.Add($"{seed}: {forged.Failed[^1]}");
                if (JsonSerializer.Serialize(ten) != JsonSerializer.Serialize(one)) bad.Add($"{seed}: ten days at once are not ten times one");
            }
        });
        _out.WriteLine($"{land}: {100.0 * first / seeds:0.0}% of {seeds} passed the first time, {clock.Elapsed.TotalSeconds:0} s");
        Assert.Empty(bad);
        Assert.True(first * 100 >= seeds * 80, $"only {first} of {seeds} passed the first time: the forge is weak, whatever its second tries hide");
    }

    [Theory, MemberData(nameof(Lands))]
    public void Who_knows_their_habits_knows_where_they_are_and_an_empty_place_fills_again(string land)
    {
        var (days, right, came) = (0, 0, 0);
        for (var seed = 1UL; seed <= 10; seed++)
        {
            var w = Enter(Forge.Make(land, seed).World);
            for (var d = 0; d < 15; d++)
            {
                w = Land.Days(w, 1).World;
                foreach (var p in w.Of(Kinds.Wild))
                {
                    var wild = Pack.Content.Species[p.What].Wild!;
                    string At(int h) => Keepverse.World.Land.GroundAt(World, w, h).Id;
                    var haunt = Herds.Today(wild, p, w.Day);
                    if (haunt is not (Haunt.Drink or Haunt.Sleep)) continue;
                    days++;
                    if (haunt == Haunt.Drink ? Enumerable.Range(0, 6).Select(x => w.Page.Grid.Neighbour(p.At, x)).Any(n => n >= 0 && At(n) == wild.DrinksAt) : At(p.At) == wild.SleepsIn) right++;
                }
            }
            // Somebody empties the land, and waits.
            foreach (var p in w.Of(Kinds.Wild).ToArray()) w = Land.Fought(w, "test", "us", 4, new[] { (p.Id, 0) }, won: true);
            if (Land.Days(w, 20).World.Of(Kinds.Wild).Any()) came++;
        }
        _out.WriteLine($"{land}: {100 * right / days}% of days where their habit has them; newcomers in {came} of 10 emptied lands within 20 days");
        Assert.True(right * 100 >= days * 60);
        Assert.True(came >= 9);
    }

    [Fact]
    public void Who_was_fought_and_goes_on_in_the_night_the_herds_grow_is_simply_gone()
    {
        var w = Enter(Forge.Make("land.birch-hollow", 1).World) with { Day = 6 };
        var at = Enumerable.Range(0, w.Page.Grid.Count).Last(h => Keepverse.World.Land.GroundAt(World, w, h).Cost is not null && w.Pieces.All(p => p.At != h));
        var door = new Door(World, w);
        // Nothing has burnt here, so there is no ash for them to stay for.
        door.Through(Hand.Sim, "test", new World.Change.Put(new("wild-4.1", Kinds.Wild, "species.ash-hart", at, new Dictionary<string, int> { [Marching.Bodies] = 3, [Herds.Full] = 9, [Herds.Level] = 3, [Herds.Stacks] = 2 })));
        Assert.Null(Land.Days(door.World, 1).World.Find("wild-4.1"));
    }
}
