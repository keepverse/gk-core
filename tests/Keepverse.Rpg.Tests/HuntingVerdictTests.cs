using System.Text.Json;
using Keepverse.World;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Rpg.Tests;

/// <summary>One that lives on the others, on the lands and with the creatures of the real pack.</summary>
[Trait("Category", "ContentVerdict")]
public class HuntingVerdictTests
{
    const string Wyrm = "species.quarry-wyrm", Hollow = "land.birch-hollow";
    static readonly WorldContent World = WorldContent.Load(Path.Combine(Path.GetDirectoryName(Pack.Folder)!, "world"));
    static readonly Herds Herds = new(Pack.Rules, World);
    static readonly Land Land = new(World, Herds, new Moods(Pack.Rules, World));
    readonly ITestOutputHelper _out;
    public HuntingVerdictTests(ITestOutputHelper output) => _out = output;

    static World.World Enter(ulong seed, int level) => Land.Enter(new Forge(World, (what, strength, draw) => Herds.Census(what, strength, level, draw)).Make(Hollow, seed).World,
        new("us", Kinds.Legion, "us", 0, new Dictionary<string, int> { [Marching.Effort] = 16, [Marching.Day] = 16, [Marching.Bodies] = 4, [Herds.Level] = level }), "enter");
    static int Stone(World.World w) => Enumerable.Range(0, w.Page.Grid.Count).Count(h => Land.GroundAt(World, w, h).Id == "ground.stone");

    [Fact]
    public void It_comes_when_the_hero_has_grown_eats_from_the_herds_and_leaves_most_of_the_stone()
    {
        Parallel.For(1, 13, seed =>
        {
            Assert.DoesNotContain(Land.Days(Enter((ulong)seed, 4), 20).World.Pieces, p => p.What == Wyrm);
            var w = Enter((ulong)seed, 5);
            var stone = Stone(w);
            var ten = Land.Days(w, 40);
            for (var i = 0; i < 40; i++) w = Land.Days(w, 1).World;
            Assert.Equal(JsonSerializer.Serialize(ten.World), JsonSerializer.Serialize(w));
            var (shook, meals) = (ten.Told.Where(t => t.What == "shook").Select(t => t.Day).ToArray(), ten.Told.Where(t => t.What == "eaten").ToArray());
            _out.WriteLine($"seed {seed}: came on day {string.Join(", ", shook)}, ate {meals.Sum(t => t.Numbers[Marching.Bodies])} bodies in {meals.Length} nights, broke {ten.Told.Count(t => t.What == "broke")} of {stone} stone, {Stone(w)} left");
            Assert.True(shook.Length > 0 && meals.Length > 0, $"seed {seed}: nobody noticed it");
            Assert.True(Stone(w) * 2 > stone, $"seed {seed}: it has eaten the land");
            Assert.All(w.Of(Kinds.Wild), p => Assert.True(p[Marching.Bodies] > 0));
        });
    }

    /// <summary>The two strongest things of one place, met by the same bands.</summary>
    [Fact]
    public void Alone_it_is_about_as_hard_as_a_herd_of_its_place()
    {
        foreach (var level in new[] { 5, 8 })
            foreach (var what in new[] { Wyrm, "species.gryphon" })
            {
                var (won, left, all) = (0, 0m, 0);
                foreach (var path in new[] { "Ram", "Kiln", "Captain" })
                    Parallel.For(0, 12, i =>
                    {
                        var (run, draw) = (GrownHero.Of(path, level).Run((ulong)(i + 1) * 7919), RandomStream.Of((ulong)i, what));
                        var (at, opening) = (Herds.Census(what, "bold", level, draw), Pack.Content.Openings.All[0]);
                        var stacks = Math.Min(at[Herds.Stacks], at[Marching.Bodies]);
                        var foes = draw.Pick(opening.Melee, stacks).Select((h, n) => new Foe(what, at[Marching.Bodies] / stacks + (n < at[Marching.Bodies] % stacks ? 1 : 0), false, null, h)).ToArray();
                        var fight = new Fight("test", "", at[Herds.Level], Pack.Content.Tuning.Board.Radius, foes, null, Array.Empty<string>(), Array.Empty<GroundAt>(), opening.Id);
                        var state = Battle.Start(Pack.Rules, run.Meet(Pack.Rules, fight)).State;
                        while (state.Outcome == Outcome.None) state = Battle.Apply(state, Greedy.Choose(state)).State;
                        lock (this) { all++; if (state.Outcome == Outcome.Won) { won++; left += 100m * state.Fighters[0].Hp / state.Fighters[0].MaxHp; } }
                    });
                _out.WriteLine($"level {level}, {what}: won {100 * won / all}%, {(won > 0 ? left / won : 0):0}% of the hero left");
            }
    }
}
