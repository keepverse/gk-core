using System.Text.Json;
using Keepverse.World;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Rpg.Tests;

/// <summary>A build opens ways over the land, and what it did to the land changes its fights.</summary>
[Trait("Category", "ContentVerdict")]
public class DeedVerdictTests
{
    static readonly WorldContent World = WorldContent.Load(Path.Combine(Path.GetDirectoryName(Pack.Folder)!, "world"));
    readonly ITestOutputHelper _out;
    public DeedVerdictTests(ITestOutputHelper output) => _out = output;

    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static World.World Of(RunState run) => run.Kept.Of<LandPart.Kept>("map")!.World;
    static string At(RunState run, int hex) => Land.GroundAt(World, Of(run), hex).Id;
    static Hex Place(RunState run, int hex) => Of(run).Page.Grid.Hexes[hex];
    static RunState Do(Game g, RunState? run, string command, object? give = null) { var r = g.Send(run, command, Give(give ?? new { })); Assert.Null(r.Refusal); return r.Run!; }

    /// <summary>A new hero as a preset makes it, out on the land of this seed.</summary>
    static (Game Game, RunState Run) Out(string preset, ulong seed)
    {
        var (g, p) = (new Game(Pack.Content, () => seed, LandPart.With(World)), Pack.Content.Presets[preset]);
        return (g, Do(g, Do(g, null, "hero.create", new { name = "H", species = p.Species, weapon = p.Weapon, stack = p.Stack, attributes = p.Scores }), "land.enter"));
    }

    /// <summary>The legion beside that hex, as if it had walked there.</summary>
    static RunState Beside(RunState run, int hex, Func<int, bool> fits)
    {
        var (w, grid) = (Of(run), Of(run).Page.Grid);
        var door = new Door(World, w);
        door.Through(Hand.Player, "test", new World.Change.Move("legion-1", Enumerable.Range(0, 6).Select(d => grid.Neighbour(hex, d)).First(h => h >= 0 && Land.GroundAt(World, w, h).Cost is not null && fits(h))));
        door.See(Sight.Of(World, door.World));
        return run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) };
    }

    [Fact]
    public void One_gate_three_builds_three_ways_and_three_different_lands()
    {
        const ulong seed = 7;
        var left = new Dictionary<string, string>();
        foreach (var (preset, deed) in new[] { ("preset.ram", "deed.smash"), ("preset.kiln", "deed.burn"), ("preset.captain", "deed.work") })
        {
            var (g, run) = Out(preset, seed);
            var gate = Enumerable.Range(0, Of(run).Page.Grid.Count).First(h => At(run, h) == World.Tuning.Gate);
            run = Beside(run, gate, _ => true);
            var can = ((MapView)g.Read(run, "map").Value!).Deeds.Where(d => d.Can && d.Makes.ContainsKey(World.Tuning.Gate)).Select(d => d.Id).ToArray();
            Assert.Contains(deed, can);
            Assert.Null(g.Preview(run, "land.go", Give(new { to = Place(run, gate) })).Value);
            run = Do(g, Do(g, run, "land.do", new { deed, to = Place(run, gate) }), "land.end");
            run = Do(g, Do(g, run, "land.end"), "land.end");
            // It is still so when the save is opened again, and now a way leads there.
            run = g.Load(g.Save(run));
            Assert.NotNull(g.Preview(run, "land.go", Give(new { to = Place(run, gate) })).Value);
            var changed = Of(run).Grounds.OrderBy(x => x.Key).Select(x => $"{x.Key}:{x.Value.Ground}").ToArray();
            left[preset] = string.Join(" ", changed);
            _out.WriteLine($"{preset} can {string.Join(", ", can)}; by {deed} the gate is {At(run, gate)} after three days, {changed.Length} hexes changed");
        }
        Assert.Equal(3, left.Values.Distinct().Count());
    }

    [Fact]
    public void The_same_herd_is_another_fight_when_its_thicket_has_burnt()
    {
        var told = 0;
        for (var seed = 1UL; seed <= 12 && told < 4; seed++)
        {
            var (g, run) = Out("preset.kiln", seed);
            var (w, grid) = (Of(run), Of(run).Page.Grid);
            // A herd with brush around it.
            var herd = w.Of(Kinds.Wild).FirstOrDefault(p => Enumerable.Range(0, grid.Count).Count(h => grid.Distance(h, p.At) <= 4 && At(run, h) == "ground.brush") >= 6);
            if (herd is null) continue;
            run = Beside(run, herd.At, _ => true);
            var before = Do(g, run, "land.meet", new { whom = herd.Id });
            // Everything that grows around them burns down; they stay where they are for the sake of the test.
            var door = new Door(World, Of(run));
            foreach (var h in Enumerable.Range(0, grid.Count).Where(h => grid.Distance(h, herd.At) <= 6 && At(run, h) == "ground.brush")) door.Through(Hand.Sim, "test", new World.Change.Ground(h, "ground.ash"));
            var after = Do(g, run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) }, "land.meet", new { whom = herd.Id });
            string Count(RunState r) => string.Join(", ", r.Battle!.Fight.Ground.GroupBy(x => x.Ground).OrderBy(x => x.Key).Select(x => $"{x.Count()} {x.Key}"));
            Assert.DoesNotContain(after.Battle!.Fight.Ground, x => x.Ground == "ground.brush");
            Assert.NotEqual(Count(before), Count(after));
            string Played(RunState r)
            {
                while (r.Live!.Outcome == Outcome.None) r = Do(g, r, "battle.act", Greedy.Choose(r.Live));
                var s = FightStory.Of(Pack.Rules, r);
                return $"{s.Outcome} in {s.Rounds} rounds, {s.Spared}% of our health left, {s.Fallen.Count(f => f.Side == Side.Enemy)} fell";
            }
            _out.WriteLine($"seed {seed}, {herd[Marching.Bodies]} boars\n  before: {Count(before)}: {Played(before)}\n  burnt:  {Count(after)}: {Played(after)}");
            told++;
        }
        Assert.True(told >= 3);
    }
}
