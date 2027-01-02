using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Band.Tests;

/// <summary>The land gives goods too, and they have to go on a back like any other.</summary>
public sealed class LandTests
{
    [Fact]
    public void A_full_band_that_picks_something_up_leaves_something_and_says_what()
    {
        var camp = new Camp(land: LandPart.With(SmallLand.World));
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
