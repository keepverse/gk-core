using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>One gift moves one number on the sheet, and battle then plays by that number.</summary>
public sealed class SheetTests
{
    /// <summary>Each probe reads from a played battle what the sheet promised.</summary>
    static readonly Dictionary<string, Func<Build, decimal>> Battles = new()
    {
        ["hero/skill.hit/damage"] = b => 1000 - new Scene(b).Foe("post", 1, 0, 10).Use("hit", 1, 0)[1].Hp,
        ["hero/skill.hit/range"] = b => Enumerable.Range(1, 4).Count(d => Battle.Targets(new Scene(b).Foe("post", d, 0).Start().State, "skill.hit").Any()),
        ["hero/skill.shove/push"] = b => new Scene(b).At(-4, 0).Foe("post", -3, 0).Use("shove", -3, 0)[1].Hex.Q + 3,
        ["hero/skill.arc/radius"] = b => (Battle.Area(new Scene(b).Foe("post", 4, 0).Start().State, "skill.arc", new(1, 0)).Count - 1) / 2m,
        ["hero/skill.storm/chains"] = b => new Scene(b).Foe("post", 2, 0).Foe("post", 3, 0).Foe("post", 4, 0).Use("storm", 2, 0).Events.OfType<Hit>().Count() - 1,
        ["hero/skill.arc/cooldown"] = b => new Scene(b).Foe("post", 1, 0).Use("arc", 1, 0) is var s ? (s.Hero.Cooldowns.Single().Ready - s.State.Now) / 1000 : 0,
        ["hero/skill.fire/status"] = b => new Scene(b).Foe("post", 2, 0).Use("fire", 2, 0).End().Events.OfType<Tick>().Single().Amount * 20,
        ["hero/health"] = b => new Scene(b).Foe("post", 4, 0).Start().Hero.Hp,
        // Five blows of 10: armour of 10 leaves half of them.
        ["hero/armour"] = b => Rounding.HalfUp(500m / new Scene(b).Foe("post", 1, 0, 5).End().Events.OfType<Hit>().Single().Amount - 10),
        ["hero/move"] = b => Battle.Moves(new Scene(b).At(-4, 0).Foe("post", 4, -4).Start().State).Max(h => h.DistanceTo(new(-4, 0))),
        ["hero/mains"] = b => Uses(b),
        ["hero/pincer"] = b => (new Scene(b).Troops(2, 0).Foe("post", 1, 0, 10).Use("hit", 1, 0).Events.OfType<Hit>().First().Amount - 10) * 10,
        ["troop/bodies"] = b => new Scene(b).Troops(-4, 0).Foe("post", 4, 0).Start().Troop.Bodies,
        ["troop/health"] = b => new Scene(b).Troops(-4, 0).Foe("post", 4, 0).Start().Troop.Hp,
        ["troop/skill.hit/damage"] = b => TroopHit(b),
        ["troop/move"] = b => new Scene(b).Troops(-4, 0).Foe("post", 4, -4).End() is var s ? Battle.Moves(s.State).Select(h => h.DistanceTo(new(-4, 0))).DefaultIfEmpty(0).Max() : 0,
    };

    static decimal Uses(Build b)
    {
        var s = new Scene(b).Foe("post", 1, 0, 10).Start();
        var n = 0;
        for (; Battle.Blocked(s.State, s.Hero, "skill.hit") is null; n++) s.Use("hit", 1, 0);
        return n;
    }

    static decimal TroopHit(Build b)
    {
        var s = new Scene(b).At(-4, 0).Troops(2, 0).Foe("post", 3, 0, 10).End().Use("hit", 3, 0);
        return s.Events.OfType<Hit>().Single().Amount;
    }

    [Theory]
    [InlineData("more", "hero/skill.hit/damage")]
    [InlineData("brawn", "hero/skill.hit/damage")]
    [InlineData("range", "hero/skill.hit/range")]
    [InlineData("push", "hero/skill.shove/push")]
    [InlineData("width", "hero/skill.arc/radius")]
    [InlineData("chain", "hero/skill.storm/chains")]
    [InlineData("quick", "hero/skill.arc/cooldown")]
    [InlineData("status", "hero/skill.fire/status")]
    [InlineData("health", "hero/health")]
    [InlineData("armour", "hero/armour")]
    [InlineData("move", "hero/move")]
    [InlineData("mains", "hero/mains")]
    [InlineData("pincer", "hero/pincer")]
    [InlineData("troop", "troop/bodies")]
    [InlineData("troop", "troop/health")]
    [InlineData("troop", "troop/skill.hit/damage")]
    [InlineData("march", "troop/move")]
    public void A_node_changes_the_sheet_and_the_battle_by_the_same_number(string node, string line)
    {
        var (before, after) = (Small.Hero(), Small.Hero(node));
        Assert.Equal(OnSheet(before, line), Battles[line](before));
        Assert.Equal(OnSheet(after, line), Battles[line](after));
        Assert.NotEqual(OnSheet(before, line), OnSheet(after, line));
        Assert.NotEmpty(SheetOf(before).To(SheetOf(after)));
    }

    [Fact]
    public void An_item_does_the_same_as_a_node()
    {
        var before = Small.Hero();
        var after = before with { Gear = new[] { Small.Item("club", 2, "affix.sharp"), Small.Item("mail", 2) } };
        foreach (var line in new[] { "hero/skill.hit/damage", "hero/armour" })
        {
            Assert.Equal(OnSheet(after, line), Battles[line](after));
            Assert.NotEqual(OnSheet(before, line), OnSheet(after, line));
        }
        var club = SheetOf(after).To(SheetOf(after with { Gear = new[] { Small.Item("bow") } }));
        Assert.Contains(club, c => c.Name == "Hit range" && c.Before == "1" && c.After == "4" && c.Better == true && c.Of == "skill.hit");
        Assert.Contains(club, c => c.Name == "Hit damage" && c.Before == "20" && c.After == "10" && c.Better == false);
    }

    [Fact]
    public void A_change_says_whom_it_is_about()
    {
        var before = SheetOf(Small.Hero());
        Assert.All(before.To(SheetOf(Small.Hero("troop"))), c => Assert.Equal("foe.post", c.Of));
        Assert.Null(before.To(SheetOf(Small.Hero("move"))).Single().Of);
        Assert.Equal(("skill.hit", "foe.post", null), (Of("hero/skill.hit/damage"), Of("troop/bodies"), Of("hero/health")));

        string? Of(string id) => before.Numbers.Single(n => n.Id == id).Of;
    }

    [Fact]
    public void A_stack_shows_the_damage_it_does_together_and_says_how_many_there_are()
    {
        var line = SheetOf(Small.Hero("troop")).Numbers.Single(n => n.Id == "troop/skill.hit/damage");
        Assert.Equal("80", line.Value); // 10, doubled by the node, from 4 bodies
        Assert.Contains(line.Gifts, g => g.Text == "4 bodies");
    }

    [Theory]
    [InlineData("speed")]
    [InlineData("ram")]
    [InlineData("soft")]
    [InlineData("fire")]
    [InlineData("taken")]
    [InlineData("wade")]
    [InlineData("pushed")]
    [InlineData("spill")]
    public void Every_kind_of_gift_shows_in_a_comparison(string node) =>
        Assert.NotEmpty(SheetOf(Small.Hero()).To(SheetOf(Small.Hero(node))));

    [Fact]
    public void A_gift_waits_for_its_need_and_the_sheet_says_so()
    {
        var closed = SheetOf(Small.Hero("gated", red: 2));
        var waiting = Assert.Single(closed.Locked);
        Assert.Equal(new NeedView("red", 3, false), Assert.Single(waiting.Needs));
        Assert.Equal(10, Battles["hero/skill.hit/damage"](Small.Hero("gated", red: 2)));
        Assert.Equal(20, Battles["hero/skill.hit/damage"](Small.Hero("gated", red: 3)));
        var change = closed.To(SheetOf(Small.Hero("gated", red: 3)));
        Assert.Contains(change, c => c.Name == "Hard" && c.Before == "locked" && c.After == "open");
        Assert.Equal("Needs Red 3.", Battle.Blocked(new Scene().Foe("post", 1, 0).Start().State, new Scene().Foe("post", 1, 0).Start().Hero, "skill.hard"));
    }

    /// <summary>A line that is nothing is left off the sheet.</summary>
    static decimal OnSheet(Build hero, string id) => SheetOf(hero).ValueOf(id) ?? 0;

    static Sheet SheetOf(Build hero) => new(Small.Rules, hero, Small.Troop(hero));
}
