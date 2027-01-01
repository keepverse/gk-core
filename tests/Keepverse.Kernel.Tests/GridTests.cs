using Xunit;

namespace Keepverse.Kernel.Tests;

public class GridTests
{
    [Theory]
    [InlineData(4, 61)]
    [InlineData(6, 127)]
    public void A_hexagon_has_every_hex_once_and_six_neighbours_inside(int radius, int count)
    {
        var g = Grid.Hexagon(radius);
        Assert.Equal(count, g.Count);
        Assert.Equal(Enumerable.Range(0, count), g.Hexes.Select(g.IndexOf));
        Assert.Equal(-1, g.IndexOf(new(radius + 1, 0)));
        Assert.All(Enumerable.Range(0, 6), d => Assert.Equal(g.IndexOf(Hex.Directions[d]), g.Neighbour(g.IndexOf(default), d)));
        Assert.Same(g, Grid.Hexagon(radius));
    }

    [Fact]
    public void A_page_maps_one_to_one_onto_a_square_grid()
    {
        var g = Grid.Page(32, 20);
        Assert.Equal(640, g.Count);
        for (var i = 0; i < g.Count; i++)
        {
            var (column, row) = (i % 32, i / 32);
            Assert.Equal(new Hex(column - row / 2, row), g.Hexes[i]);
            // A neighbour on the page is never further than one column and one row away on the squares.
            for (var d = 0; d < 6; d++)
                if (g.Neighbour(i, d) is var n and >= 0) Assert.True(Math.Abs(n % 32 - column) <= 1 && Math.Abs(n / 32 - row) <= 1 && g.Distance(i, n) == 1);
        }
    }

    [Fact]
    public void Sight_passes_beside_a_single_block_but_not_through_a_wall()
    {
        var g = Grid.Hexagon(4);
        int from = g.IndexOf(new(-2, 1)), to = g.IndexOf(new(2, -1)), beside = g.IndexOf(new(0, 0));
        Assert.True(g.Clear(from, to, _ => false));
        Assert.False(g.Clear(from, to, i => i == beside));
        int a = g.IndexOf(new(-1, -1)), b = g.IndexOf(new(1, -2)), one = g.IndexOf(new(0, -1)), two = g.IndexOf(new(0, -2));
        Assert.True(g.Clear(a, b, i => i == one));
        Assert.False(g.Clear(a, b, i => i == one || i == two));
    }

    [Fact]
    public void The_cheapest_way_wins_and_a_dear_hex_is_gone_around()
    {
        var g = Grid.Page(5, 3);
        int start = g.IndexOf(new(0, 1)), dear = g.IndexOf(new(1, 1)), end = g.IndexOf(new(2, 1)), wall = g.IndexOf(new(2, 0));
        var ways = Ways.From(g, start, 6, h => h == wall ? null : h == dear ? 5 : 1);
        Assert.Equal(3, ways.CostOf(end));
        Assert.DoesNotContain(dear, ways.To(end));
        Assert.Equal(end, ways.To(end)[^1]);
        Assert.False(ways.Reaches(wall));
        // Entered but not left: nothing beyond a hex that ends the way.
        Assert.False(Ways.From(Grid.Page(3, 1), 0, 9, _ => 1, ends: h => h == 1).Reaches(2));
        Assert.Empty(ways.To(start));
    }
}
