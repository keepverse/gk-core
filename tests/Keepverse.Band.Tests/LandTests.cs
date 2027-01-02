using Keepverse.Rpg;
using Keepverse.World;
using Xunit;

namespace Keepverse.Band.Tests;

/// <summary>The land gives goods too, and they have to go on a back like any other.</summary>
public sealed class LandTests
{
    /// <summary>A small land with a heap of two tusks in every zone.</summary>
    static readonly WorldContent World = WorldContent.Parse(new Dictionary<string, string>
    {
        ["tuning"] = """
            { "effort": 12, "fight": 4, "sight": 4, "creepSight": 6, "creepCost": 2, "crouch": 1, "detour": 6, "fallBack": 3, "landmarks": 1, "ridge": "ground.rock", "stream": "ground.lake", "thicket": "ground.grass", "gate": "ground.coal",
              "words": { "spare": { "some": 35 }, "ridges": { "mixed": 60 }, "gates": { "some": 30 }, "brush": { "some": 12 }, "water": { "some": 4 }, "stone": { "some": 3 } } }
            """,
        ["deeds"] = """
            [ { "id": "deed.cut", "name": "cut", "text": "-", "only": "-", "effort": 8, "shared": true } ]
            """,
        ["grounds"] = """
            [ { "id": "ground.bare", "cost": 2, "sign": "." }, { "id": "ground.grass", "cost": 3, "hides": true, "sign": "g" }, { "id": "ground.lake", "cost": 6, "sign": "~" }, { "id": "ground.rock", "hides": true, "sign": "#" }, { "id": "ground.coal", "hides": true, "sign": "&", "on": { "deed.cut": "ground.bare" } } ]
            """,
        ["things"] = """
            [ { "id": "thing.heap", "name": "heap", "text": "-", "only": "-", "start": "full", "states": {
                "full": { "name": "full", "text": "-", "on": [{ "with": "hand", "to": "bare", "effort": 1, "gives": { "good.tusk": 2 } }] }, "bare": { "name": "bare", "text": "-" } } } ]
            """,
        ["lands"] = """
            [ { "id": "land.small", "name": "small", "text": "-", "only": "-", "wide": 32, "high": 20, "zones": ["camp", "only", "only", "only"], "spare": "some", "ridges": "mixed", "gates": "some", "brush": "some", "water": "some", "stone": "some",
                "wild": [{ "what": "foe.boar", "zone": 1 }], "things": [{ "what": "thing.heap", "zone": 1 }, { "what": "thing.heap", "zone": 2 }], "names": ["A", "B", "C", "D"] } ]
            """,
    });

    [Fact]
    public void A_full_band_that_picks_something_up_leaves_something_and_says_what()
    {
        var camp = new Camp(land: LandPart.With(World));
        // Two bodies hold 10 each, and every bead weighs 1.
        var run = camp.With(camp.Start(5, ("foe.post", 1)), ("good.bead", 20));
        Assert.All(camp.Burden(run).Line, b => Assert.Equal(100, b.Share));
        (run, var heap) = Beside(camp, camp.Send(run, "land.enter"));
        Assert.Equal(20, run.Goods["good.bead"]);
        run = camp.Send(run, "land.use", new { thing = heap.Id, with = "hand" });
        // A tusk weighs as much as two beads and is worth more, so four beads make room.
        Assert.Equal((2, 16, 4), (run.Goods["good.tusk"], run.Goods["good.bead"], Camp.Lying(run, "good.bead")));
        Assert.Equal(new LyingView("good.bead", "bead", 4, "yours", false, false), camp.Burden(run).Ground.Single());
        Assert.All(camp.Burden(run).Line, b => Assert.Equal(100, b.Share));
        // Whoever barters waits at the camp.
        run = camp.Later(run, 3);
        Assert.EndsWith("waits in the camp. Go back there first.", camp.No(run, "market.barter", new { take = new { items = new[] { "p1-1" } } }));
    }

    /// <summary>Walks where nobody has been until the legion stands beside a heap.</summary>
    static (RunState Run, LandPiece Heap) Beside(Camp camp, RunState run)
    {
        var draw = new RandomStream(3);
        for (var n = 0; n < 300; n++)
        {
            var map = (MapView)camp.Game.Read(run, "map").Value!;
            var (us, heap) = (map.Legions[0], map.Pieces.FirstOrDefault(p => p.Kind == "thing" && !p.Hearsay));
            if (heap is not null && us.At.DistanceTo(heap.At) <= 1) return (run, heap);
            var goals = heap is not null ? new[] { heap.At } : Enumerable.Range(0, 640).Where(h => map.Ages[h] < 0).Select(h => new Hex(h % 32 - h / 32 / 2, h / 32)).ToArray();
            for (var t = 0; (us.Goal is null || heap is not null) && t < 20; t++)
                if (camp.Game.Send(run, "land.go", Camp.Give(new { to = draw.Pick(goals) })) is { Refusal: null } went) { run = went.Run!; break; }
            if (((MapView)camp.Game.Read(run, "map").Value!).Legions[0] is { Goal: not null } or { Effort.Now: < 6 }) run = camp.Game.Send(run, "land.end", Camp.Give(new { })).Run!;
        }
        throw new InvalidOperationException("no heap was found");
    }
}
