using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>The ways of the Bastion: a blow that is blocked, and a blow that costs its striker.</summary>
public sealed class DefenceTests
{
    const string LastStep = "{ \"id\": \"crowd\"", More = "{\"number\": \"damage\", \"op\": \"more\", \"amount\": 50, \"for\": [\"Melee\"]}", Still = "\"skills\": [\"skill.hit\"], \"gifts\": []";
    static string Gives(params (string Number, int Amount)[] all) => string.Join(", ", all.Select(x => $"{{\"number\": \"{x.Number}\", \"op\": \"flat\", \"amount\": {x.Amount}}}"));
    static string Chance(string id, string whose, string number, string against, int leaves) =>
        $"{{ \"id\": \"{id}\", \"step\": \"chance\", \"whose\": \"{whose}\", \"number\": \"{number}\", \"against\": \"{against}\", \"most\": 100, \"half\": 1, \"decided\": \"pity\", \"leaves\": {leaves}, \"outcome\": \"how\", \"name\": \"{id}\", \"text\": \"-\", \"on\": [\"Hit\"] }}, ";
    const string Reflect = "{ \"id\": \"back\", \"step\": \"reflect\", \"number\": \"reflect\", \"against\": \"reflectResist\", \"most\": 100, \"half\": 50, \"name\": \"back\", \"text\": \"-\", \"on\": [\"Hit\"] }, ";

    /// <summary>The hero strikes for 10 once, with these numbers on either side.</summary>
    static BattleStep Struck((string, int)[] hero, (string, int)[] foe, string nodes = "more")
    {
        var rules = Small.With(Array.Empty<IActorPart>(), ("blow", LastStep, Chance("blocked", "struck", "block", "blockBreak", 50) + Chance("home", "striker", "crit", "critResist", 300) + Reflect + LastStep), ("tree", More, Gives(hero)), ("species", Still, $"\"skills\": [\"skill.hit\"], \"gifts\": [{Gives(foe)}]"));
        var who = Build.Of(rules.Content, "Hero", "kin.root", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, nodes.Split(' ').Select(n => "node." + n).ToArray(), new[] { Small.Item("club") });
        var s = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", who, default) }, new Placed[] { new("foe-1", Build.Stack(rules.Content, "foe.post", 1, 1, Side.Enemy), new(1, 0)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
        return Battle.Apply(s, BattleCommand.Use("skill.hit", new(1, 0)));
    }

    static readonly (string, int)[] Sure = { ("block", 1_000_000) };

    [Fact]
    public void What_is_blocked_lands_by_half_and_never_strikes_home()
    {
        var hit = Struck(new[] { ("crit", 1_000_000) }, Sure).Events.OfType<Hit>().First();
        Assert.Equal((5, "blocked"), (hit.Amount, hit.Boosts.Single()));
        Assert.Equal((30, "home"), Struck(new[] { ("crit", 1_000_000), ("blockBreak", 1_000_000) }, Sure).Events.OfType<Hit>().First() is var clean ? (clean.Amount, clean.Boosts.Single()) : default);
    }

    [Fact]
    public void A_blow_costs_its_striker_part_of_what_it_takes_and_it_does_not_go_on_for_ever()
    {
        // 50 over 50 is half of all. The hero gives back too, and gets nothing of it again.
        var hits = Struck(new[] { ("reflect", 50) }, new[] { ("reflect", 50) }).Events.OfType<Hit>().TakeWhile(h => h.Source is "skill.hit" or "back").ToArray();
        Assert.Equal(new[] { ("foe-1", 10, "skill.hit"), ("hero", 5, "back") }, hits.Select(h => (h.Actor, h.Amount, h.Source)));
        Assert.DoesNotContain(Struck(new[] { ("reflectResist", 50) }, new[] { ("reflect", 50) }).Events.OfType<Hit>(), h => h.Source == "back");
    }
}
