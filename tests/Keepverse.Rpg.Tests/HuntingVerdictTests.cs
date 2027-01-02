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
                var told = new List<string>();
                foreach (var path in new[] { "Ram", "Kiln", "Captain" })
                {
                    var won = 0;
                    Parallel.For(0, 24, i =>
                    {
                        var (run, draw) = (GrownHero.Of(path, level).Run((ulong)(i + 1) * 7919), RandomStream.Of((ulong)i, what));
                        var (at, opening) = (Herds.Census(what, "bold", level, draw), Pack.Content.Openings.All[0]);
                        var stacks = Math.Min(at[Herds.Stacks], at[Marching.Bodies]);
                        var foes = draw.Pick(opening.Melee, stacks).Select((h, n) => new Foe(what, at[Marching.Bodies] / stacks + (n < at[Marching.Bodies] % stacks ? 1 : 0), false, null, h)).ToArray();
                        // Where it lives there is stone about.
                        var stones = draw.Pick(Grid.Hexagon(4).Hexes.Where(h => h.DistanceTo(default) < 4 && foes.All(f => f.At != h)).ToArray(), 7).Select(h => new GroundAt(h, "ground.stone")).ToArray();
                        var fight = new Fight("test", "", at[Herds.Level], Pack.Content.Tuning.Board.Radius, foes, null, Array.Empty<string>(), stones, opening.Id);
                        var state = Battle.Start(Pack.Rules, run.Meet(Pack.Rules, fight)).State;
                        while (state.Outcome == Outcome.None) state = Battle.Apply(state, Greedy.Choose(state)).State;
                        if (state.Outcome == Outcome.Won) Interlocked.Increment(ref won);
                    });
                    told.Add($"{path} {100 * won / 24}%");
                }
                _out.WriteLine($"level {level}, {what}: won by {string.Join(", ", told)}");
            }
    }

    [Fact]
    public void Whoever_stands_beside_the_one_that_is_met_is_in_the_fight_and_each_herd_keeps_its_own_dead()
    {
        JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
        var (g, preset) = (new Game(Pack.Content, () => 1, LandPart.With(World)), Pack.Content.Presets["preset.ram"]);
        RunState Do(RunState? run, string command, object give) { var r = g.Send(run, command, Give(give)); Assert.Null(r.Refusal); return r.Run!; }
        World.World Of(RunState run) => run.Kept.Of<LandPart.Kept>("map")!.World;
        var run = Do(Do(null, "hero.create", new { name = "H", species = preset.Species, weapon = preset.Weapon, stack = preset.Stack, attributes = preset.Scores }), "land.enter", new { });
        var (w, grid) = (Of(run), Of(run).Page.Grid);
        bool Free(int h) => h >= 0 && Keepverse.World.Land.GroundAt(World, w, h).Cost is not null && w.Pieces.All(p => p.At != h);
        var boars = w.Of(Kinds.Wild).First(p => p.What == "species.bramble-boar" && Enumerable.Range(0, 6).Count(d => Free(grid.Neighbour(p.At, d))) >= 2);
        var beside = Enumerable.Range(0, 6).Select(d => grid.Neighbour(boars.At, d)).Where(Free).ToArray();
        var door = new Door(World, w);
        door.Through(Hand.Player, "test", new World.Change.Move("legion-1", beside[0]));
        door.Through(Hand.Sim, "test", new World.Change.Put(new("wild-5.1", Kinds.Wild, Wyrm, beside[1], new Dictionary<string, int> { [Marching.Bodies] = 1, [Herds.Full] = 1, [Herds.Level] = 1, [Herds.Stacks] = 5 })));
        door.See(Sight.Of(World, door.World));
        run = run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) };
        // One step to another side of them: they have eyes only for each other, so nobody runs and nobody comes.
        Assert.Equal(new[] { "prey", "prey" }, ((MapView)g.Read(run, "map").Value!).Pieces.Where(p => p.Id == boars.Id || p.Id == "wild-5.1").Select(p => p.Bound));
        var step = Enumerable.Range(0, 6).Select(d => grid.Neighbour(beside[0], d)).First(h => Free(h) && h != beside[1]);
        run = Do(Do(run, "land.go", new { to = grid.Hexes[step] }), "land.go", new { to = grid.Hexes[beside[0]] });
        Assert.Equal(("map", boars.At), (run.Place, Of(run).Find(boars.Id)!.At));
        var seen = (MeetPreview)g.Preview(run, "land.meet", Give(new { whom = boars.Id })).Value!;
        Assert.True(seen.Resting);
        Assert.Equal(new[] { (Wyrm, 1) }, seen.Beside.Select(x => (x.What, x.Bodies)));

        run = Do(run, "land.meet", new { whom = boars.Id });
        Assert.Equal(boars[Marching.Bodies], run.Battle!.Fight.Foes.Where(f => f.Species == boars.What).Sum(f => f.Bodies));
        Assert.Equal(1, run.Battle.Fight.Foes.Where(f => f.Species == Wyrm).Sum(f => f.Bodies));
        while (run.Live!.Outcome == Outcome.None) run = Do(run, "battle.act", Greedy.Choose(run.Live));
        var story = FightStory.Of(Pack.Rules, run);
        int Left(string what) => story.Remains.Where(r => r.Side == Side.Enemy && r.Species == what).Sum(r => r.Bodies);
        run = Do(run, "battle.leave", new { });
        Assert.Equal((Left(boars.What), Left(Wyrm)), (Of(run).Find(boars.Id)?[Marching.Bodies] ?? 0, Of(run).Find("wild-5.1")?[Marching.Bodies] ?? 0));
        _out.WriteLine($"{story.Outcome}; {Left(boars.What)} of {boars[Marching.Bodies]} boars and {Left(Wyrm)} wyrm left");
    }

    [Fact]
    public void What_is_made_of_its_tooth_opens_stone_for_who_could_not()
    {
        JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
        var (g, preset) = (new Game(Pack.Content, () => 1, LandPart.With(World)), Pack.Content.Presets["preset.captain"]);
        RunState Do(RunState? run, string command, object give) { var r = g.Send(run, command, Give(give)); Assert.Null(r.Refusal); return r.Run!; }
        var run = Do(Do(null, "hero.create", new { name = "H", species = preset.Species, weapon = preset.Weapon, stack = preset.Stack, attributes = preset.Scores }), "land.enter", new { });
        bool Smashes(RunState r) => ((MapView)g.Read(r, "map").Value!).Deeds.Single(d => d.Id == "deed.smash").Can;
        Assert.False(Smashes(run));
        Assert.True(Smashes(run with { People = run.People.Select(p => p.Id == RunState.HeroId ? p with { Worn = new[] { Pack.Item("base.wyrm-maul", 5) } } : p).ToArray() }));
    }
}
