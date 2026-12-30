using FusionRpg.Core.Battle.Legion;
using Xunit;

namespace FusionRpg.Core.Tests.Battle;

/// <summary>
/// Hex substrate contract (fantasy legion slice, Wave 3): axial math round-trips
/// against offset storage, distance/line are exact, occupancy enforces single-owner
/// hexes incl. double-wide footprints, and pathfinding is deterministic with
/// flying/ground transit rules distinct.
/// </summary>
public class HexBoardTests
{
    [Fact]
    public void Offset_round_trips_for_every_board_cell()
    {
        var spec = HexBoardSpec.Battlefield15x11();
        for (var row = 0; row < spec.Height; row++)
        for (var col = 0; col < spec.Width; col++)
        {
            var h = HexCoord.FromOffset(col, row);
            Assert.Equal(col, h.Col);
            Assert.Equal(row, h.Row);
            Assert.True(spec.Contains(h));
        }
        Assert.False(spec.Contains(HexCoord.FromOffset(15, 0)));
        Assert.False(spec.Contains(HexCoord.FromOffset(0, 11)));
    }

    [Fact]
    public void Distance_and_line_are_exact()
    {
        var a = HexCoord.FromOffset(0, 5);
        var b = HexCoord.FromOffset(3, 5);
        Assert.Equal(3, a.DistanceTo(b));
        var line = a.LineTo(b);
        Assert.Equal(4, line.Count);
        Assert.Equal(a, line[0]);
        Assert.Equal(b, line[^1]);
        for (var i = 1; i < line.Count; i++)
            Assert.Equal(1, line[i - 1].DistanceTo(line[i]));
        Assert.Equal(0, a.DistanceTo(a));
        Assert.Equal(new[] { a }, a.LineTo(a));
    }

    [Fact]
    public void Occupancy_owns_hexes_and_double_wide_claims_head_and_tail()
    {
        var occ = new HexOccupancy(HexBoardSpec.Battlefield15x11());
        var head = HexCoord.FromOffset(2, 5);
        occ.Place("gryphon-a", HexOccupancy.Footprint(head, 0, doubleWide: true));
        Assert.Equal("gryphon-a", occ.OwnerOf(head));
        Assert.Equal("gryphon-a", occ.OwnerOf(head.Neighbor(0)));
        Assert.False(occ.CanPlace("other", new[] { head.Neighbor(0) }));
        Assert.True(occ.CanPlace("gryphon-a", new[] { head.Neighbor(0) })); // own hex re-claim is legal
        Assert.Throws<InvalidOperationException>(() =>
            occ.Place("other", new[] { head }));
        occ.Remove("gryphon-a");
        Assert.Null(occ.OwnerOf(head));
    }

    [Fact]
    public void Pathfinding_ground_detours_and_respects_movement_budget()
    {
        var occ = new HexOccupancy(HexBoardSpec.Battlefield15x11());
        var start = HexCoord.FromOffset(0, 5);
        var goal = HexCoord.FromOffset(3, 5);
        var blocker = HexCoord.FromOffset(1, 5);
        occ.Place("mover", new[] { start });
        occ.Place("wall", new[] { blocker });

        var rich = HexPathfinder.FindPath(occ, "mover", start, 0, false, flying: false, goal, movementPoints: 10);
        Assert.NotNull(rich);
        Assert.True(rich!.Cost >= 3);
        Assert.DoesNotContain(blocker, rich.Heads);

        var poor = HexPathfinder.FindPath(occ, "mover", start, 0, false, flying: false, goal, movementPoints: 2);
        Assert.Null(poor);
    }

    [Fact]
    public void Pathfinding_flying_crosses_blockers_but_must_land_free()
    {
        var occ = new HexOccupancy(HexBoardSpec.Battlefield15x11());
        var start = HexCoord.FromOffset(0, 5);
        var goal = HexCoord.FromOffset(3, 5);
        occ.Place("mover", new[] { start });
        occ.Place("wall", new[] { HexCoord.FromOffset(1, 5), HexCoord.FromOffset(2, 5) });

        var fly = HexPathfinder.FindPath(occ, "mover", start, 0, false, flying: true, goal, movementPoints: 3);
        Assert.NotNull(fly);
        Assert.Equal(3, fly!.Cost);

        occ.Place("squatter", new[] { goal });
        Assert.Null(HexPathfinder.FindPath(occ, "mover", start, 0, false, flying: true, goal, movementPoints: 10));
    }

    [Fact]
    public void Pathfinding_double_wide_needs_room_for_head_and_tail()
    {
        var occ = new HexOccupancy(HexBoardSpec.Battlefield15x11());
        var start = HexCoord.FromOffset(0, 5);
        occ.Place("gryphon", HexOccupancy.Footprint(start, 0, true));
        // Goal at col 13 facing east(+1Q): tail would land col 14 — legal.
        var far = HexPathfinder.FindPath(occ, "gryphon", start, 0, true, flying: true,
            HexCoord.FromOffset(13, 5), movementPoints: 20);
        Assert.NotNull(far);
        // Goal at col 14 facing east: tail at col 15 is off-board — illegal landing.
        Assert.Null(HexPathfinder.FindPath(occ, "gryphon", start, 0, true, flying: true,
            HexCoord.FromOffset(14, 5), movementPoints: 20));
    }

    [Fact]
    public void Adjacency_uses_any_footprint_hex()
    {
        var a = HexOccupancy.Footprint(HexCoord.FromOffset(2, 5), 0, true);
        var nearTail = new[] { HexCoord.FromOffset(4, 5) };
        var far = new[] { HexCoord.FromOffset(6, 5) };
        Assert.True(HexPathfinder.Adjacent(a, nearTail));
        Assert.False(HexPathfinder.Adjacent(a, far));
    }
}
