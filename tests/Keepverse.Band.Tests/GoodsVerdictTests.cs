using Keepverse.Actor;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Band.Tests;

/// <summary>There is no common resource: whoever always fills their backs with the same good does badly at most peddlers.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class GoodsVerdictTests
{
    readonly ITestOutputHelper _out;
    public GoodsVerdictTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void A_made_piece_fetches_more_than_one_of_its_smallest_parts_and_never_more_than_all()
    {
        var (c, peddlers) = (Pack.Content, new Peddlers(Pack.Band, new(Pack.Rules, null!, null!)));
        foreach (var recipe in c.Recipes.All)
            for (var seed = 1; seed <= 1000; seed++)
            {
                var p = peddlers.Tidied(new RunState { Seed = (ulong)seed * 7919 }, BandState.New).Peddler!;
                var piece = new Item("made", recipe.Makes, Rarity.Wrought, 1 + seed % 20, Array.Empty<string>());
                var (parts, run) = (peddlers.Parts(piece)!, new RunState { Bag = new[] { piece } });
                var made = peddlers.Gives(run, p, new(Packs.Empty, new[] { piece.Id }, Array.Empty<string>(), Packs.Empty));
                Assert.True(made <= parts.Sum(g => peddlers.Worth(p, g.Key, g.Value)), $"{recipe.Id}, seed {seed}");
                // Not than one wyrm tooth: a maul is one tooth and three tusks, and they take only a share of it.
                var least = parts.Keys.MinBy(g => c.Goods[g].Worth)!;
                Assert.True(made > peddlers.Next(p, least, 0), $"{recipe.Id} fetches less than one {least}, seed {seed}");
            }
    }

    [Fact]
    public void No_good_is_the_best_load_for_more_than_a_third_of_the_peddlers()
    {
        const int many = 1000;
        var (c, peddlers) = (Pack.Content, new Peddlers(Pack.Band, new(Pack.Rules, null!, null!)));
        var camp = new Burdens(Pack.Band, Pack.Rules, peddlers);
        var backs = c.Species.All.Where(s => s.Wild is null && s.Tier < Pack.Band.Tuning.Peddler.BelowTier).Select(s => camp.BackOf(s.Id, Build.Stack(c, s.Id, 1, 1, Side.Warband), c.Goods.All.Select(Burdens.WareOf))).ToArray();
        var best = new Dictionary<string, int>();
        for (var seed = 1; seed <= many; seed++)
        {
            var p = peddlers.Tidied(new RunState { Seed = (ulong)seed * 7919 }, BandState.New).Peddler!;
            foreach (var back in backs)
            {
                var id = c.Goods.All.MaxBy(g => peddlers.Worth(p, g.Id, back.Fits(g.Id, new Bulk(), 100)))!.Id;
                best[id] = best.GetValueOrDefault(id) + 1;
            }
        }
        foreach (var (id, n) in best.OrderByDescending(x => x.Value)) _out.WriteLine(FormattableString.Invariant($"{c.Goods[id].Name,-14} {100m * n / (many * backs.Length):0.0}%"));
        Assert.True(best.Values.Max() * 3 <= many * backs.Length, $"{c.Goods[best.MaxBy(x => x.Value).Key].Name} is the best load nearly everywhere");
    }
}
