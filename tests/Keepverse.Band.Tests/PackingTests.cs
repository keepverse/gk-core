using Keepverse.Actor;
using Xunit;
using Pack = System.Collections.Generic.IReadOnlyDictionary<string, int>;

namespace Keepverse.Band.Tests;

/// <summary>The packing itself, on numbers made up here: no game is needed for it.</summary>
public sealed class PackingTests
{
    static readonly int[] Levels = { 50, 80, 100 };
    const int Slot = Bulk.Slot;

    static Ware Ware(string id, int worth = 1) => new(id, 1, 1, Amount.Of(worth), TagSet.Any);
    static Pack Of(params (string Id, int N)[] all) => Packs.Of(all);
    static readonly Dictionary<string, Pack> Nothing = new();

    /// <summary>A back of one body for each ten of weight, and what a unit of each ware takes: weight, and how many share a slot.</summary>
    static Back Back(string id, int bodies, int load, int slots, params (string Ware, int Weight, int PerSlot)[] takes) =>
        new(id, bodies, new(load * 100L * bodies, (long)slots * Slot * bodies), takes.ToDictionary(t => t.Ware, t => new Bulk(t.Weight * 100, Slot / t.PerSlot)), new[] { false, false, false });

    /// <summary>A band, what it has, and what the player put where.</summary>
    static (Back[] Backs, Dictionary<string, Ware> Wares, Pack Have, Dictionary<string, Pack> ByHand) Band(Random draw)
    {
        var wares = Enumerable.Range(0, draw.Next(1, 12)).Select(i => Ware($"w{i}", draw.Next(1, 20))).ToArray();
        var numbers = wares.ToDictionary(w => w.Id, _ => (Weight: draw.Next(1, 7), PerSlot: draw.Next(1, 6)));
        var backs = Enumerable.Range(0, draw.Next(1, 9)).Select(i => Back($"b{i}", draw.Next(1, 40), draw.Next(5, 20), draw.Next(1, 8), wares.Select(w => (w.Id, Math.Max(1, numbers[w.Id].Weight * draw.Next(1, 3) / 2), numbers[w.Id].PerSlot * draw.Next(1, 3))).ToArray())
            with { Minds = new[] { false, draw.Next(4) == 0, draw.Next(4) == 0 } }).ToArray();
        var have = Of(wares.Select(w => (w.Id, draw.Next(0, 2 + backs.Sum(b => b.Bodies)))).ToArray());
        var hand = backs.Where(_ => draw.Next(3) == 0).ToDictionary(b => b.Id, _ => Of(wares.Where(_ => draw.Next(3) == 0).Select(w => (w.Id, draw.Next(1, 30))).ToArray()));
        return (backs, wares.ToDictionary(w => w.Id), have, hand);
    }

    static Pack Sum(IEnumerable<Pack> packs) => packs.Aggregate(Packs.Empty, Packs.Plus);

    [Fact]
    public void Nothing_is_lost_or_doubled_and_nobody_bears_more_than_they_can()
    {
        for (var seed = 0; seed < 1000; seed++)
        {
            var (backs, wares, have, hand) = Band(new Random(seed));
            var packed = Packing.Of(backs, wares, have, hand, Levels);
            Assert.True(Sum(packed.Backs.Values.Append(packed.Left)).Same(have), $"band {seed}");
            Assert.All(backs, b => Assert.InRange(b.Share(b.Used(packed.Backs[b.Id])), 0, 100));
            // What was put there by hand is there, or as much of it as there is and as fits.
            foreach (var b in backs)
                foreach (var (id, n) in hand.GetValueOrDefault(b.Id) ?? Packs.Empty)
                {
                    var kept = packed.ByHand[b.Id].GetValueOrDefault(id);
                    Assert.True(packed.Backs[b.Id].GetValueOrDefault(id) >= kept);
                    Assert.True(kept == n || packed.ByHand.Values.Sum(p => p.GetValueOrDefault(id)) == have.GetValueOrDefault(id) || b.Fits(id, b.Used(packed.ByHand[b.Id]), 100) == 0, $"band {seed}: {kept} of {n} {id}");
                }
            // Packing what is packed changes nothing, and the order of what there is does not matter.
            var carried = have.Minus(packed.Left);
            var again = Packing.Of(backs, wares, carried.Reverse().ToDictionary(x => x.Key, x => x.Value), packed.ByHand, Levels);
            Assert.Empty(again.Left);
            Assert.All(backs, b => Assert.True(again.Backs[b.Id].Same(packed.Backs[b.Id]), $"band {seed}"));
            var turned = Packing.Of(backs, wares, have.Reverse().ToDictionary(x => x.Key, x => x.Value), hand, Levels);
            Assert.All(backs, b => Assert.True(turned.Backs[b.Id].Same(packed.Backs[b.Id]), $"band {seed}"));
        }
    }

    [Fact]
    public void Each_thing_goes_on_the_back_that_suits_it_and_all_are_light_before_one_is_laden()
    {
        // The strong one holds 3 ore or 2 poles, the long one 2 ore or 8 poles.
        var (strong, tall) = (Back("strong", 2, 15, 2, ("ore", 5, 2), ("pole", 1, 1)), Back("tall", 2, 10, 4, ("ore", 5, 2), ("pole", 1, 2)));
        var wares = new[] { Ware("ore"), Ware("pole") }.ToDictionary(w => w.Id);
        var packed = Packing.Of(new[] { strong, tall }, wares, Of(("ore", 3), ("pole", 8)), Nothing, Levels);
        Assert.Equal((3, 0, 0, 8), (packed.Backs["strong"].GetValueOrDefault("ore"), packed.Backs["strong"].GetValueOrDefault("pole"), packed.Backs["tall"].GetValueOrDefault("ore"), packed.Backs["tall"].GetValueOrDefault("pole")));
        // A fourth ore would make the strong one Laden, and the tall one is full to the edge of Light already; a fifth is for nobody Light.
        Assert.Equal(4, Packing.Of(new[] { strong, tall }, wares, Of(("ore", 4)), Nothing, Levels).Backs.Values.Sum(p => p["ore"]));
        Assert.Equal((3, 1), Packing.Of(new[] { strong, tall }, wares, Of(("ore", 4)), Nothing, Levels) is var four ? (four.Backs["strong"]["ore"], four.Backs["tall"]["ore"]) : default);
    }

    [Fact]
    public void Who_would_lose_something_by_the_next_level_is_the_last_to_go_there()
    {
        (string, int, int)[] ore = { ("ore", 5, 2) };
        var (flier, walker) = (Back("flier", 2, 20, 9, ore) with { Minds = new[] { false, false, true } }, Back("walker", 2, 10, 9, ore));
        var wares = new[] { Ware("ore") }.ToDictionary(w => w.Id);
        int On(int n, string back) => Packing.Of(new[] { flier, walker }, wares, Of(("ore", n)), Nothing, Levels).Backs[back].GetValueOrDefault("ore");
        // Up to 80 the flier is the better back; on from there the walker is filled first.
        Assert.Equal((6, 3), (On(9, "flier"), On(9, "walker")));
        Assert.Equal((6, 4), (On(10, "flier"), On(10, "walker")));
        Assert.Equal((7, 4), (On(11, "flier"), On(11, "walker")));
    }

    [Fact]
    public void What_is_worth_least_for_its_room_stays_behind()
    {
        var back = Back("b", 1, 10, 9, ("ore", 5, 2), ("amber", 1, 2), ("stone", 11, 1));
        var wares = new[] { Ware("ore", 11), Ware("amber", 4), Ware("stone", 1000) }.ToDictionary(w => w.Id);
        var packed = Packing.Of(new[] { back }, wares, Of(("ore", 2), ("amber", 6), ("stone", 1)), Nothing, Levels);
        // Six ambers are worth more than the ore in whose place they are; what fits on no back does not push anything off.
        Assert.Equal((6, 0, 2, 1), (packed.Backs["b"]["amber"], packed.Backs["b"].GetValueOrDefault("ore"), packed.Left["ore"], packed.Left["stone"]));
        // But what the player put there stays there.
        var hand = new Dictionary<string, Pack> { ["b"] = Of(("ore", 1)) };
        packed = Packing.Of(new[] { back }, wares, Of(("ore", 2), ("amber", 6)), hand, Levels);
        Assert.Equal((5, 1), (packed.Backs["b"]["amber"], packed.Backs["b"]["ore"]));
    }
}
