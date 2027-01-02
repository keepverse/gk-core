using System.Text.Json;
using Keepverse.World;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>The land joined to the hero, the bags and the fight.</summary>
public class LandPartTests
{
    internal static readonly WorldContent World = WorldContent.Parse(new Dictionary<string, string>
    {
        ["tuning"] = """
            { "effort": 12, "fight": 4, "sight": 4, "creepSight": 6, "creepCost": 2, "crouch": 1, "detour": 6, "fallBack": 3, "landmarks": 1, "signDays": 4, "harmGap": 8, "away": 3, "nearer": 1, "ridge": "ground.rock", "stream": "ground.lake", "thicket": "ground.grass", "gate": "ground.coal",
              "words": { "dry": { "least": 4, "most": 8 }, "wet": { "least": 2, "most": 4 }, "eager": { "joins": 0, "leaves": 100, "flees": 0, "attacks": 0, "asks": 10 }, "open": { "joins": 0, "leaves": 100, "flees": 0, "attacks": 0, "asks": 10 }, "wary": { "joins": 0, "leaves": 0, "flees": 100, "attacks": 0, "asks": 10 }, "hostile": { "joins": 0, "leaves": 0, "flees": 0, "attacks": 100, "asks": 10 },
                "strength": { "near": 15, "far": 40 }, "notice": { "base": 2, "bodies": 8, "most": 6, "creeps": 2 }, "spare": { "some": 35 }, "ridges": { "mixed": 60 }, "gates": { "some": 30 }, "brush": { "some": 12 }, "water": { "some": 4 }, "stone": { "some": 3 } } }
            """,
        ["deeds"] = """
            [ { "id": "deed.cut", "name": "cut", "text": "-", "only": "-", "effort": 8, "shared": true }, { "id": "deed.dig", "name": "dig", "text": "-", "only": "-", "effort": 8, "shared": true } ]
            """,
        ["grounds"] = """
            [ { "id": "ground.bare", "cost": 2, "sign": ".", "tracks": true, "on": { "deed.dig": "ground.hole" } }, { "id": "ground.hole", "cost": 2, "sign": "o", "holds": true }, { "id": "ground.grass", "cost": 3, "hides": true, "sign": "g" }, { "id": "ground.lake", "cost": 6, "sign": "~" }, { "id": "ground.rock", "hides": true, "sign": "#" }, { "id": "ground.coal", "hides": true, "sign": "&", "on": { "deed.cut": "ground.bare" } } ]
            """,
        ["things"] = """
            [ { "id": "thing.heap", "name": "heap", "text": "-", "only": "-", "start": "full", "states": {
                "full": { "name": "full", "text": "-", "on": [{ "with": "hand", "to": "bare", "effort": 1, "gives": { "good.tusk": 2 } }] }, "bare": { "name": "bare", "text": "-" } } },
              { "id": "thing.luck", "name": "luck", "text": "-", "only": "-", "start": "whole", "states": {
                "whole": { "name": "whole", "text": "-", "on": [{ "with": "hand", "to": "gone", "effort": 1, "gives": { "good.charm": 1 } }], "finds": { "by": ["foe.boar"], "within": 1, "chance": 10, "to": "gone", "makes": "trait.frail", "leaves": { "good.charm": 3 } } },
                "gone": { "name": "gone", "text": "-", "after": { "days": 1 } } } } ]
            """,
        ["rules"] = "[]",
        ["lands"] = """
            [ { "id": "land.small", "name": "small", "text": "-", "only": "-", "wide": 32, "high": 20, "zones": ["camp", "only", "only", "only"], "spare": "some", "ridges": "mixed", "gates": "some", "brush": "some", "water": "some", "stone": "some",
                "wild": [{ "what": "foe.boar", "zone": 1 }], "things": [{ "what": "thing.heap", "zone": 1 }, { "what": "thing.heap", "zone": 2 }], "names": ["A", "B", "C", "D"] },
              { "id": "land.far", "name": "far", "text": "-", "only": "-", "wide": 32, "high": 20, "zones": ["camp", "only", "only", "only"], "spare": "some", "ridges": "mixed", "gates": "some", "brush": "some", "water": "some", "stone": "some",
                "wild": [{ "what": "foe.boar", "zone": 1 }], "things": [{ "what": "thing.heap", "zone": 1 }, { "what": "thing.heap", "zone": 2 }], "names": ["K", "L", "M", "N"], "opens": { "land": "land.small", "parts": 2 } } ]
            """,
    });

    static readonly Game G = new(Small.Rules.Content, () => 1, LandPart.With(World));
    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Do(RunState run, string command, object? give = null) { var r = G.Send(run, command, Give(give ?? new { })); Assert.Null(r.Refusal); return r.Run!; }
    static string? No(RunState run, string command, object? give = null) => G.Send(run, command, Give(give ?? new { })).Refusal;
    static MapView Map(RunState run) => (MapView)G.Read(run, "map").Value!;
    static RunState Start(ulong seed = 5) => new()
    {
        Seed = seed, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 9, ["blue"] = 1 }, Worn = new[] { Small.Item("club") } } }, Stacks = new[] { new Stack("troops", "foe.post", 3) },
    };

    /// <summary>Walks by what the page says until the legion stands beside one of these, as a player does.</summary>
    static (RunState Run, LandPiece Piece) Find(RunState run, string kind)
    {
        var draw = new RandomStream(3);
        for (var n = 0; n < 200; n++)
        {
            var (map, us) = (Map(run), Map(run).Legions[0]);
            var piece = map.Pieces.FirstOrDefault(p => p.Kind == kind && !p.Hearsay);
            if (piece is not null && us.At.DistanceTo(piece.At) <= 1) return (run, piece);
            var goals = piece is not null ? new[] { piece.At } : Enumerable.Range(0, 640).Where(h => map.Ages[h] < 0).Select(h => new Hex(h % 32 - h / 32 / 2, h / 32)).ToArray();
            if (us.Goal is null || piece is not null)
                for (var t = 0; t < 20 && G.Send(run, "land.go", Give(new { to = draw.Pick(goals) })) is var r; t++)
                    if (r.Refusal is null) { run = r.Run!; break; }
            if (Map(run).Legions[0] is { Goal: not null } or { Effort.Now: < 6 }) run = Do(run, "land.end");
        }
        throw new InvalidOperationException($"no {kind} was found");
    }

    [Fact]
    public void Out_of_camp_everything_waits_until_the_legion_is_back()
    {
        Assert.Equal("Nobody of yours is out there.", G.Read(Start(), "map").Refusal);
        var run = Do(Start(), "land.enter");
        Assert.Equal(("map", 1, true), (run.Place, Map(run).Day, Map(run).Legions[0].AtCamp));
        // A band can change what it wears wherever it is, but the board hangs in the camp.
        Assert.Null(No(run, "attribute.reset"));
        Assert.Equal("The board hangs in the camp. Go back there first.", No(run, "contract.take", new { contract = "x" }));
        run = Do(Do(run, "land.creep", new { creeps = true }), "land.end");
        Assert.Equal((2, true, 12), (Map(run).Day, Map(run).Legions[0].Creeps, Map(run).Legions[0].Effort.Now));
        Assert.Equal("camp", Do(run, "land.leave").Place);
        // The land goes on from where it was, and a day that was spent is not given twice.
        var tired = Do(Do(Do(run, "land.creep", new { creeps = false }), "land.creep", new { creeps = true }), "land.leave");
        Assert.Equal(11, Map(Do(tired, "land.enter")).Legions[0].Effort.Now);
        Assert.Equal(2, Map(Do(Do(run, "land.leave"), "land.enter")).Day);
    }

    [Fact]
    public void While_the_band_is_away_on_a_contract_days_go_by_on_the_land()
    {
        var run = Do(Do(Start(), "land.enter"), "land.leave");
        var before = run.Kept.Of<LandPart.Kept>("map")!.World;
        run = new Run(Small.Rules).TakeDrop(run with { Spoils = new Spoils(new[] { Small.Item("club") }) }, "club").Run;
        run = Do(Do(run, "contract.take", new { contract = run.Offers[0].Id }), "battle.leave");
        var after = run.Kept.Of<LandPart.Kept>("map")!.World;
        Assert.Equal((before.Day + 3, "camp"), (after.Day, run.Place));
        Assert.Contains(after.Of(Kinds.Wild), p => before.Find(p.Id) is { } was && was.At != p.At);
        Assert.Equal(after.Day, Map(Do(run, "land.enter")).Day);
    }

    [Fact]
    public void A_save_whose_land_cannot_be_read_is_a_broken_save_and_no_crash()
    {
        var save = G.Save(Do(Start(), "land.enter"));
        Assert.Equal(1, Map(G.Load(save)).Day);
        Assert.StartsWith("save: what 'map' keeps cannot be read", Assert.Throws<ContentException>(() => G.Load(save.Replace("\"pieces\":[", "\"pieces\":[7,"))).Message);
    }

    [Fact]
    public void A_thing_gathered_is_in_the_bags_once_and_in_the_chronicle()
    {
        var (run, heap) = Find(Do(Start(), "land.enter"), "thing");
        Assert.Equal(2, Assert.Single(Assert.Single(heap.Uses).Gives).Have);
        var order = new { thing = heap.Id, with = "hand", key = "once" };
        run = Do(Do(run, "land.use", order), "land.use", order);
        Assert.Equal(2, run.Goods["good.tusk"]);
        var fact = Assert.Single(run.Kept.Of<Chronicle>("chronicle")!.Read(kinds: new[] { "took" }));
        Assert.Equal((2, "good.tusk", "once"), (fact.Numbers["count"], fact.Words["good"], fact.Because));
        Assert.Contains(fact.Place, new[] { "A", "B", "C", "D" });
    }

    [Fact]
    public void A_wild_legion_is_fought_on_its_ground_and_what_is_left_of_it_stays_on_the_land()
    {
        var (run, boars) = Find(Do(Start(), "land.enter"), "wild");
        run = Do(run, "land.meet", new { whom = boars.Id });
        var fight = run.Battle!.Fight;
        Assert.Equal(("battle", "map", boars.Id, boars.Bodies), (run.Place, fight.From, fight.About, fight.Foes.Sum(f => f.Bodies)));
        // The field is the land around them, as many hexes and more of each ground as were not in somebody's way.
        Assert.NotEmpty(fight.Ground);
        var mid = run;
        while (run.Live!.Outcome == Outcome.None && run.Live.Fighters.Where(f => f.Side == Side.Enemy).All(f => f.Bodies == f.StartBodies)) run = Do(run, "battle.act", Greedy.Choose(run.Live));
        var fell = boars.Bodies - run.Live!.Fighters.Where(f => f.Side == Side.Enemy).Sum(f => f.Bodies);
        run = G.Load(G.Save(Do(run, "battle.leave")));
        var (after, there) = (Map(run), Map(run).Pieces.Single(p => p.Kind == "wild"));
        Assert.Equal(("map", boars.Bodies - fell, 0), (run.Place, there.Bodies, after.Legions[0].Effort.Now));
        var fact = Assert.Single(run.Kept.Of<Chronicle>("chronicle")!.Read(kinds: new[] { "fight" }));
        Assert.Equal((fight.Day, fight.Where, "lost"), (fact.Day, fact.Place, fact.Words["result"]));
        Assert.Equal(mid.Battle!.Fight.Title, fact.Words["title"]);
    }

    [Fact]
    public void One_who_came_by_a_fortune_has_a_name_and_a_trait_in_the_fight_and_leaves_what_it_found()
    {
        var (run, boars) = Find(Do(Start() is var start ? start with { People = new[] { start.Hero with { Scores = new Dictionary<string, int> { ["red"] = 90, ["blue"] = 1 } } } } : start, "land.enter"), "wild");
        var trait = World.Things["thing.luck"].States["whole"].Finds!.Makes;
        var door = new Door(World, run.Kept.Of<LandPart.Kept>("map")!.World);
        door.Through(Hand.Sim, "test", new World.Change.Turn(boars.Id, trait), new World.Change.Count(boars.Id, Marching.Bodies, 3));
        door.See(Sight.Of(World, door.World));
        run = run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) };
        var seen = Map(run).Pieces.Single(p => p.Id == boars.Id).Fortune!;
        run = Do(run, "land.meet", new { whom = boars.Id });
        var one = Assert.Single(run.Battle!.Fight.Foes, f => f.Elite);
        Assert.Equal((seen.Name, trait, 1, 3), (one.Title, one.Trait, one.Bodies, run.Battle.Fight.Foes.Sum(f => f.Bodies)));
        // Left alive it keeps its name, and what it had found.
        var early = Do(run, "battle.leave");
        Assert.Equal((0, trait), (early.Goods.GetValueOrDefault("good.charm"), early.Kept.Of<LandPart.Kept>("map")!.World.Find(boars.Id)!.State));
        // It comes out in front of the others, and right up to the hero.
        var close = run.Battle.Fight with { Ground = Array.Empty<GroundAt>(), Foes = run.Battle.Fight.Foes.Select(f => f.Elite ? f with { At = Small.Rules.Content.Tuning.Starts.Hero + Hex.Directions[0] } : f).ToArray() };
        run = run with { Battle = run.Battle with { Fight = close }, Live = Battle.Start(Small.Rules, run.Meet(Small.Rules, close)).State };
        while (run.Live!.Outcome == Outcome.None && run.Live.Fighters.Any(f => f.Side == Side.Enemy && f.Build.Unique && f.Alive)) run = Do(run, "battle.act", Greedy.Choose(run.Live));
        run = Do(run, "battle.leave");
        Assert.Equal(3, run.Goods["good.charm"]);
        Assert.DoesNotContain(run.Kept.Of<LandPart.Kept>("map")!.World.Of(Kinds.Wild), p => p.State is not null);
    }

    [Fact]
    public void Who_is_willing_comes_along_when_asked_that_day_and_is_on_the_land_no_more()
    {
        var (run, boars) = Find(Do(Start(), "land.enter"), "wild");
        Assert.Contains(No(run, "land.welcome", new { whom = boars.Id }), new[] { "They have not noticed you yet. Let them see you first.", "They let you be today, and no more. Tomorrow they may think otherwise." });
        var w = run.Kept.Of<LandPart.Kept>("map")!.World;
        var door = new Door(World, w);
        door.Through(Hand.Sim, "test", new World.Change.Count(boars.Id, Moods.Willing, w.Day));
        run = run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) };
        var asks = Map(run).Pieces.Single(p => p.Id == boars.Id).Asks!.Value;
        Assert.Equal($"That takes {asks} souls, and you have 0.", No(run, "land.welcome", new { whom = boars.Id }));
        run = Purse.Gains(run, asks * boars.Bodies + 5);
        Assert.Equal(new WelcomePreview(1, boars.Bodies, asks, asks * (boars.Bodies - 1) + 5), G.Preview(run, "land.welcome", Give(new { whom = boars.Id, bodies = 1 })).Value);
        // One of them alone: the others stay, and have thought better of it.
        var one = Do(run, "land.welcome", new { whom = boars.Id, bodies = 1 });
        Assert.Equal((1, boars.Bodies - 1, null), (one.Stacks.Single(s => s.Species == "foe.boar").Bodies, Map(one).Pieces.Single(p => p.Id == boars.Id).Bodies, Map(one).Pieces.Single(p => p.Id == boars.Id).Asks));
        // Tomorrow they have thought better of it, or have gone.
        Assert.NotNull(No(Do(run, "land.end"), "land.welcome", new { whom = boars.Id }));
        run = Do(run, "land.welcome", new { whom = boars.Id });
        Assert.Equal((boars.Bodies, 5), (run.Stacks.Single(s => s.Species == "foe.boar").Bodies, Purse.Of(run)));
        Assert.DoesNotContain(Map(run).Pieces, p => p.Id == boars.Id);
    }

    [Fact]
    public void Who_is_followed_day_after_day_gets_half_as_far_and_turns_round_the_third_time()
    {
        // Against a worth of ten, ten bodies are wary, and the wary of the tests always run.
        var run = Do(Start(), "land.enter");
        var (w, wild) = (run.Kept.Of<LandPart.Kept>("map")!.World, run.Kept.Of<LandPart.Kept>("map")!.World.Of(Kinds.Wild).First());
        var (moods, grid) = (new Moods(Small.Rules, World), w.Page.Grid);
        var land = new Land(World, moods);
        var far = new List<int>();
        for (var time = 0; time < 3; time++)
        {
            var (door, at) = (new Door(World, w), w.Find(wild.Id)!.At);
            foreach (var h in Enumerable.Range(0, grid.Count).Where(h => Land.GroundAt(World, w, h).Id != "ground.bare" && w.Pieces.All(p => p.At != h))) door.Through(Hand.Sim, "test", new World.Change.Ground(h, "ground.bare"));
            var near = Enumerable.Range(0, grid.Count).First(h => grid.Distance(h, at) == 3 && w.Pieces.All(p => p.At != h));
            door.Through(Hand.Player, "test", new World.Change.Move("legion-1", near), new World.Change.Count("legion-1", Moods.Worth, 6), new World.Change.Count("legion-1", Marching.Effort, 12), new World.Change.Count(wild.Id, Marching.Bodies, 10));
            door.See(Sight.Of(World, door.World));
            var to = Enumerable.Range(0, grid.Count).First(h => grid.Distance(h, at) == 2 && grid.Distance(h, near) == 1 && w.Pieces.All(p => p.At != h));
            var step = land.Send(door.World, new($"go-{time}", "go", "legion-1", to));
            far.Add(grid.Distance(at, step.World.Find(wild.Id)!.At));
            if (time == 2) { Assert.Contains(step.Told, t => t.What == "cornered"); break; }
            Assert.Contains(step.Told, t => t.What == "fled");
            // Nobody is believed to stand where they have just run from.
            Assert.DoesNotContain(step.World.Memory.Pieces, s => s.Piece.Id == wild.Id && s.Piece.At == at);
            w = land.Days(step.World, 1).World;
        }
        Assert.True(far[0] > far[1] && far[1] > far[2] && far[2] == 0, string.Join(" ", far));
    }

    [Fact]
    public void Another_land_opens_to_whoever_has_seen_enough_and_the_first_lives_on_meanwhile()
    {
        var run = Do(Do(Start(), "land.enter"), "land.leave");
        LandBrief Far(RunState r) => ((LandsView)G.Read(r, "lands").Value!).Lands.Single(l => l.Id == "land.far");
        Assert.Equal("Nobody knows the way there yet. Whoever has seen 2 parts of small finds it; you have seen 1.", No(run, "land.enter", new { land = "land.far" }));
        Assert.Equal((1, 4, null, true), (Far(run).Seen + 1, Far(run).Parts, Far(run).Ago, Far(run).Closed is not null));
        // Somebody has seen the middle of every part.
        var door = new Door(World, run.Kept.Of<LandPart.Kept>("map")!.World);
        door.See(door.World.Page.Zones.Select(z => z.Centre).ToHashSet());
        run = run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) };
        var first = door.World;
        var there = Do(run, "land.enter", new { land = "land.far" });
        Assert.Equal(("far", first.Day), (Map(there).Name, Map(there).Day));
        for (var day = 0; day < 9; day++) there = Do(there, "land.end");
        there = Do(there, "land.leave");
        Assert.Equal((0, null), (Far(there).Ago, Far(there).Closed));
        // Whoever comes back finds nine days gone by, the same as if they had gone by one after another.
        var back = G.Load(G.Save(Do(there, "land.enter", new { land = "land.small" }))).Kept.Of<LandPart.Kept>("map")!;
        var lived = new Land(World, new Herds(Small.Rules, World), new Moods(Small.Rules, World)).Days(first, 9).World;
        Assert.Equal(first.Day + 9, back.World.Day);
        string Wild(World.World w) => JsonSerializer.Serialize(w.Of(Kinds.Wild));
        Assert.Equal(Wild(lived), Wild(back.World));
        Assert.Equal("land.far", Assert.Single(back.Elsewhere).Page.Land);
    }

    [Fact]
    public void A_herd_that_goes_over_a_pit_is_held_a_day_and_neither_runs_nor_looks_up()
    {
        var (run, _) = Find(Do(Start(), "land.enter"), "wild");
        var (w, grid) = (run.Kept.Of<LandPart.Kept>("map")!.World, run.Kept.Of<LandPart.Kept>("map")!.World.Page.Grid);
        var herd = w.Of(Kinds.Wild).First();
        // Pits on every side of them, and the legion out of their way.
        var door = new Door(World, w);
        door.Through(Hand.Player, "test", new World.Change.Move("legion-1", Enumerable.Range(0, grid.Count).First(h => grid.Distance(h, herd.At) is 3 && w.Pieces.All(p => p.At != h) && Land.GroundAt(World, w, h).Cost is not null)));
        foreach (var h in Enumerable.Range(0, grid.Count).Where(h => grid.Distance(h, herd.At) == 1 && w.Pieces.All(p => p.At != h))) door.Through(Hand.Player, "test", new World.Change.Ground(h, "ground.hole"));
        run = run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) };
        // Some night they set out.
        var held = (World.World?)null;
        for (var night = 0; night < 4 && held is null; night++)
        {
            var reply = G.Send(run, "land.end", Give(new { }));
            run = reply.Run!;
            if (run.Place != "map") return;
            if (run.Kept.Of<LandPart.Kept>("map")!.World is var now && now.Find(herd.Id)![Herds.Held] >= now.Day) held = now;
        }
        var sits = held!.Find(herd.Id)!;
        Assert.Equal((1, "ground.bare"), (grid.Distance(sits.At, herd.At), Land.GroundAt(World, held, sits.At).Id));
        // Whoever walks up to them, upright and in plain sight, finds them so.
        door = new Door(World, held);
        door.Through(Hand.Player, "test", new World.Change.Move("legion-1", Enumerable.Range(0, grid.Count).First(h => grid.Distance(h, sits.At) == 1 && held.Pieces.All(p => p.At != h) && Land.GroundAt(World, held, h).Cost is not null)), new World.Change.Count("legion-1", Marching.Effort, 12), new World.Change.Count("legion-1", Marching.Creeps, 0));
        door.See(Sight.Of(World, door.World));
        run = run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) };
        Assert.True(Map(run).Pieces.Single(p => p.Id == herd.Id).Held);
        Assert.True(((MeetPreview)G.Preview(run, "land.meet", Give(new { whom = herd.Id })).Value!).Resting);
        // A day later they have climbed out.
        Assert.False(Do(run, "land.end").Kept.Of<LandPart.Kept>("map")!.World is var later && later.Find(herd.Id)![Herds.Held] >= later.Day);
    }

    static Piece Boars(int bodies, int fought = 0) => new("wild-1", Kinds.Wild, "foe.boar", 0, new Dictionary<string, int> { [Marching.Bodies] = bodies, [Moods.Fought] = fought });

    [Fact]
    public void A_mood_goes_by_who_is_stronger_and_by_what_this_very_legion_has_been_through()
    {
        var moods = new Moods(Small.Rules, World);
        // Ten bodies of price one against a worth of ten are even, and the boars of the tests are open.
        Assert.Equal(new[] { "eager", "eager", "open", "wary", "hostile" }, new[] { 90, 16, 10, 6, 3 }.Select(worth => moods.MoodOf(Boars(10), worth)));
        Assert.Equal("wary", moods.MoodOf(Boars(10, fought: 1), 10));
        Piece Legion(int bodies, int creeps) => new("us", Kinds.Legion, "us", 0, new Dictionary<string, int> { [Marching.Bodies] = bodies, [Marching.Creeps] = creeps });
        Assert.Equal((2, 0, 4, 2, 6), (moods.NoticedAt(Legion(4, 0)), moods.NoticedAt(Legion(4, 1)), moods.NoticedAt(Legion(16, 0)), moods.NoticedAt(Legion(16, 1)), moods.NoticedAt(Legion(90, 0))));
    }

    [Fact]
    public void Who_comes_near_is_answered_at_once_and_an_attack_is_a_fight()
    {
        // Few against many: hostile, and the hostile of the tests always attack.
        var run = Do(Start() with { Stacks = Array.Empty<Stack>() }, "land.enter");
        var w = run.Kept.Of<LandPart.Kept>("map")!.World;
        var wild = w.Of(Kinds.Wild).First();
        var door = new Door(World, w);
        var grid = w.Page.Grid;
        // Thirty of them, and the legion three hexes off on open ground.
        door.Through(Hand.Sim, "test", new World.Change.Count(wild.Id, Marching.Bodies, 30));
        var near = Enumerable.Range(0, grid.Count).Where(h => grid.Distance(h, wild.At) <= 4).ToArray();
        foreach (var h in near.Where(h => Land.GroundAt(World, w, h).Id != "ground.bare")) door.Through(Hand.Sim, "test", new World.Change.Ground(h, "ground.bare"));
        door.Through(Hand.Player, "test", new World.Change.Move("legion-1", near.First(h => grid.Distance(h, wild.At) == 3)));
        door.See(Sight.Of(World, door.World));
        run = run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) };
        // The preview knows nothing of it: what they will do is theirs.
        var to = grid.Hexes[near.First(h => grid.Distance(h, wild.At) == 1 && grid.Distance(h, door.World.Find("legion-1")!.At) == 2)];
        Assert.IsType<WayPreview>(G.Preview(run, "land.go", Give(new { to })).Value);
        var reply = G.Send(run, "land.go", Give(new { to }));
        var report = (MapReport)reply.Result!;
        Assert.Equal(("battle", "battle", "attacked"), (report.Place, reply.Run!.Place, report.Told.Last(t => t.What is "attacked" or "fled" or "watched").What));
        Assert.Equal(30, reply.Run!.Battle!.Fight.Foes.Sum(f => f.Bodies));
    }

    [Fact]
    public void A_way_is_shown_with_its_nights_and_a_refusal_says_why()
    {
        var run = Do(Start(), "land.enter");
        var (map, far) = (Map(run), new Hex(0, 0));
        foreach (var h in Enumerable.Range(0, 640).Where(h => map.Ages[h] < 0))
            if (G.Preview(run, "land.go", Give(new { to = far = new Hex(h % 32 - h / 32 / 2, h / 32) })).Value is WayPreview { Nights.Count: > 1 } way)
            {
                Assert.Equal(far, way.Path[^1]);
                Assert.All(way.Nights, n => Assert.Contains(n, way.Path));
                Assert.True(way.Effort > 12);
                break;
            }
        Assert.Equal("They are there already.", G.Preview(run, "land.go", Give(new { to = map.Camp })).Refusal);
        Assert.Equal("Nobody knows of them.", G.Preview(run, "land.meet", Give(new { whom = "wild-9" })).Refusal);
    }
}
