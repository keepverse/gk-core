using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>The arithmetic of leading: whole bodies, in the player's order, and nothing spent on one that stays unled.</summary>
public class LeadingTests
{
    static Dictionary<string, decimal> Of(params (string Attribute, decimal Amount)[] all) => all.ToDictionary(x => x.Attribute, x => x.Amount);
    static Led Spears(int bodies, string id = "spears") => new(id, bodies, true, Of(("might", 20)));
    static Led TwoSided(int bodies) => new("two", bodies, false, Of(("might", 200), ("focus", 200)));
    static Led Dragons(int bodies) => new("dragon", bodies, false, Of(("might", 1000)));
    static Leader Hero(decimal might, decimal focus = 100, params string[] own) => new("hero", Of(("might", might), ("focus", focus)), own, true);
    static Share Only(Led stack, Leader leader, int free = 80) => Leading.Of(new[] { stack }, new[] { leader }, free).Stacks[stack.Id];

    [Fact]
    public void Might_100_leads_ten_dragons_and_no_two_sided_body()
    {
        Assert.Equal((10, 0), (Only(Dragons(10), Hero(10_000)).Paid, Only(Dragons(10), Hero(10_000)).Short));
        Assert.Equal(1, Only(Dragons(11), Hero(10_000)).Short);
        Assert.Equal((0, 10), (Only(TwoSided(10), Hero(10_000)).Paid, Only(TwoSided(10), Hero(10_000)).Short));
    }

    [Fact]
    public void Eighty_bodies_ask_nothing_and_the_next_one_does()
    {
        var nobody = Hero(0, 0);
        Assert.Equal((80, 100m), (Only(Spears(80), nobody).Covered, Only(Spears(80), nobody).Control));
        Assert.Equal((80, 1, 98.8m), (Only(Spears(81), nobody).Covered, Only(Spears(81), nobody).Short, Only(Spears(81), nobody).Control));
        Assert.Equal(0, Only(Spears(81), Hero(20)).Short);
        // A dragon asks from the first body.
        Assert.Equal(0, Only(Dragons(1), nobody).Control);
    }

    [Fact]
    public void Nothing_is_spent_on_a_body_that_stays_unled_and_the_order_is_the_players()
    {
        var all = new[] { TwoSided(10), Spears(155) };
        var shares = Leading.Of(all, new[] { Hero(3100, 100, "two", "spears") }, free: 0).Stacks;
        Assert.Equal((0, 155), (shares["two"].Paid, shares["spears"].Paid));

        var (first, second) = (Spears(60, "a"), Spears(60, "b"));
        int Short(params Led[] order) => Leading.Of(order, Array.Empty<Leader>(), 80).Stacks["a"].Short;
        Assert.Equal((0, 40), (Short(first, second), Short(second, first)));
    }

    /// <summary>Everybody feels it when some have nobody to lead them, and the more the heavier those are.</summary>
    [Fact]
    public void One_dragon_nobody_leads_troubles_the_legion_more_than_one_spearman()
    {
        decimal Spearmen(Led more) => Leading.Of(new[] { Spears(80), more }, new[] { Hero(0, 0) }, 80, spreads: 50).Stacks["spears"].Control;
        Assert.Equal((99.4m, 80.8m), (Spearmen(Spears(1, "one")), Spearmen(Dragons(1))));
        Assert.Equal(100, Leading.Of(new[] { Spears(80), Dragons(1) }, new[] { Hero(1000) }, 80, spreads: 50).Stacks["spears"].Control);
    }

    [Fact]
    public void A_commander_pays_for_its_own_first_and_only_who_helps_pays_for_others()
    {
        var all = new[] { Spears(100, "a"), Spears(100, "b") };
        var commander = new Leader("c", Of(("might", 3000)), new[] { "b" }, false);
        var shares = Leading.Of(all, new[] { commander, Hero(1000) }, free: 0).Stacks;
        // The commander has enough for 150 but leads its own 100; the hero's 1000 lead 50 of the others.
        Assert.Equal((50, 100), (shares["a"].Paid, shares["b"].Paid));
    }

    [Fact]
    public void Leading_is_never_paid_twice_and_never_more_than_there_is()
    {
        var draw = new Random(7);
        for (var i = 0; i < 2000; i++)
        {
            var stacks = Enumerable.Range(0, draw.Next(1, 9)).Select(n => new Led($"s{n}", draw.Next(1, 200), draw.Next(4) > 0, Of(("might", draw.Next(0, 300)), ("focus", draw.Next(0, 300))))).ToArray();
            var leaders = Enumerable.Range(0, draw.Next(0, 5)).Select(n => new Leader($"l{n}", Of(("might", draw.Next(0, 20000)), ("focus", draw.Next(0, 20000))), stacks.Where(_ => draw.Next(3) == 0).Select(s => s.Id).ToArray(), draw.Next(2) == 0)).ToArray();
            var (shares, left) = Leading.Of(stacks, leaders, 80);
            Assert.All(shares.Values, s => Assert.True(s.Short >= 0 && s.Covered >= 0 && s.Paid >= 0));
            Assert.True(shares.Values.Sum(s => s.Covered) <= 80);
            foreach (var attribute in new[] { "might", "focus" })
                Assert.True(stacks.Sum(s => s.Each[attribute] * shares[s.Id].Paid) <= leaders.Sum(l => l.Has[attribute]));
            Assert.All(left.Values.SelectMany(l => l.Values), x => Assert.True(x >= 0));
        }
    }
}
