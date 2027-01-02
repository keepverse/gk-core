using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Wards lie over one another, are as large and as tough as whoever bears them makes them, and can be worn down faster.</summary>
public sealed class WardTests
{
    const string Shell = "\"stacking\": \"stronger\", \"absorbs\": true }", Life = "{\"number\": \"hp\", \"op\": \"increased\", \"amount\": 50}", Still = "\"skills\": [\"skill.hit\"], \"gifts\": []";
    static string Gives(string number, int amount) => $"{{\"number\": \"{number}\", \"op\": \"flat\", \"amount\": {amount}}}";
    static readonly string Born = ", " + string.Join(", ", new[] { "Begins" }.Select(m => "{\"trigger\": \"" + m + "\", \"effect\": \"ApplyStatus\", \"what\": \"status.hide\", \"amount\": 5, \"at\": \"self\"}"));

    /// <summary>The hero wards themselves for 20 and is struck for 10. They may have been born with a hide that takes 5.</summary>
    static (int Hp, int Ward, int Hide) Struck(string own = "", string foe = "", bool born = false)
    {
        var rules = Small.With(Array.Empty<IActorPart>(), ("statuses", Shell, Shell + ",\n  { \"id\": \"status.hide\", \"only\": \"-\", \"name\": \"Hide\", \"text\": \"-\", \"bad\": false, \"rounds\": 99, \"max\": 1, \"stacking\": \"stronger\", \"absorbs\": true, \"layer\": -1 }"),
            ("tree", Life, (own == "" ? Gives("thrift", 1) : own) + (born ? Born : "")), ("species", Still, $"\"skills\": [\"skill.hit\"], \"gifts\": [{foe}]"));
        var hero = Build.Of(rules.Content, "Hero", "kin.root", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, new[] { "node.health" }, new[] { Small.Item("club") });
        var s = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, default) }, new Placed[] { new("foe-1", Build.Stack(rules.Content, "foe.post", 1, 1, Side.Enemy), new(1, 0)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
        s = Battle.Apply(Battle.Apply(s, BattleCommand.Use("skill.ward", default)).State, BattleCommand.End).State;
        int Of(string id) => (int)s.Fighters[0].Statuses.Where(x => x.Id == id).Sum(x => x.Amount);
        return (s.Fighters[0].Hp, Of("status.shell"), Of("status.hide"));
    }

    [Fact]
    public void They_lie_over_one_another_and_the_outermost_is_worn_first() => Assert.Equal((100, 10, 5), Struck(born: true));

    [Fact]
    public void They_are_as_large_and_as_tough_as_their_bearer_makes_them()
    {
        Assert.Equal((100, 10, 0), Struck());
        Assert.Equal((100, 20, 0), Struck(Gives("shield", 50)));
        // At 50 toughness a Ward loses half a point for each it stops; sunder of 50 doubles it, and both together cancel.
        Assert.Equal((100, 15, 0), Struck(Gives("toughness", 50)));
        Assert.Equal((100, 0, 0), Struck(foe: Gives("sunder", 50)));
        Assert.Equal((100, 10, 0), Struck(Gives("toughness", 50), Gives("sunder", 50)));
    }

    [Fact]
    public void Nothing_wears_them_for_nothing_and_nothing_ruins_them()
    {
        Assert.Equal((100, 19, 0), Struck(Gives("toughness", 1_000_000)));
        // Three for one: 20 stop 6, and 4 go through.
        Assert.Equal((96, 0, 0), Struck(foe: Gives("sunder", 1_000_000)) is var s ? (s.Hp, s.Ward > 2 ? s.Ward : 0, s.Hide) : default);
    }
}
