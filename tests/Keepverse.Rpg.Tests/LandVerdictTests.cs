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
    static readonly Land Land = new(World);
    readonly ITestOutputHelper _out;
    public LandVerdictTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Lands => World.Lands.All.Select(l => new object[] { l.Id });

    [Theory, MemberData(nameof(Lands))]
    public void A_thousand_seeds_give_a_thousand_lands_worth_walking(string land)
    {
        var forge = new Forge(World, (_, _, draw) => new Dictionary<string, int> { [Marching.Bodies] = draw.Between((3, 9)) });
        var (first, clock, gate) = (0, Stopwatch.StartNew(), new object());
        var bad = new List<string>();
        Parallel.For(1, 1001, seed =>
        {
            var forged = forge.Make(land, (ulong)seed);
            var w = Land.Enter(forged.World, new("us", Kinds.Legion, "us", 0, new Dictionary<string, int> { [Marching.Effort] = 12, [Marching.Day] = 12, [Marching.Bodies] = 4 }), "enter");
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
        _out.WriteLine($"{land}: {first / 10.0:0.0}% passed the first time, {clock.Elapsed.TotalSeconds:0} s");
        Assert.Empty(bad);
        Assert.True(first >= 700, $"only {first} of 1000 passed the first time: the forge is weak, whatever its second tries hide");
    }
}
