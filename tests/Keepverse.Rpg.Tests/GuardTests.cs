using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>A stack takes a blow for its leader: when it does, how often, and how much it can stop.</summary>
public sealed class GuardTests
{
    const string End = "\"on\": [\"Hit\", \"Impact\"] }\n  ]", Coward = "\"name\": \"coward\", \"text\": \"-\", \"hp\": 100", Hit = "\"name\": \"Hit\", \"text\": \"-\", \"slot\": \"Main\", \"tags\": [\"Strike\"";

    /// <summary>Somebody steps in when the hero would lose more than 15 of 100 before their side acts.</summary>
    static RpgRules Rules(int hp = 100, bool precise = false, int uses = 1, double pause = 0) => Small.With(Array.Empty<IActorPart>(),
        ("blow", End, End + $", \"guards\": [{{ \"id\": \"in\", \"name\": \"in\", \"text\": \"-\", \"above\": 15, \"uses\": {uses}, \"most\": 3, \"pause\": {pause}, \"bodies\": 6, \"least\": 10, \"past\": \"Precise\" }}]"),
        ("species", Coward, Coward.Replace("100", hp.ToString())), ("skills", Hit, Hit + (precise ? ", \"Precise\"" : "")));

    /// <summary>What befalls the hero and those beside them while the enemies, each with a blow of 10, have one turn.</summary>
    static (int Hero, int Guards, BattleStep Step) Passed(RpgRules rules, int foes, int bodies = 3, bool beside = true)
    {
        var hero = Build.Of(rules.Content, "Hero", "kin.root", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, Array.Empty<string>(), new[] { Small.Item("club") });
        var stack = Build.Stack(rules.Content, "foe.coward", 1, bodies, Side.Warband, hero);
        var around = new Hex[] { new(1, 0), new(0, 1), new(-1, 1), new(1, -1) };
        var s = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, default), new("troops", stack, beside ? new(-1, 0) : new(-4, 0)) },
            around.Take(foes).Select((h, i) => new Placed($"foe-{i + 1}", Build.Stack(rules.Content, "foe.post", 1, 1, Side.Enemy), h)).ToArray(), new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
        s = Battle.Apply(s, BattleCommand.End).State;
        var step = Battle.Apply(s, BattleCommand.End);
        return (100 - step.State.Fighters[0].Hp, s.Fighters[1].Hp - step.State.Fighters[1].Hp, step);
    }

    [Fact]
    public void It_steps_in_when_a_pack_would_take_too_much_before_anybody_can_answer()
    {
        Assert.Equal((10, 0), Passed(Rules(), 1) is var one ? (one.Hero, one.Guards) : default);
        // Of three, the first and the last have the hero between them and strike for 15 each. The second blow is taken; then the use is gone.
        Assert.Equal((30, 10), Passed(Rules(), 3) is var three ? (three.Hero, three.Guards) : default);
        Assert.Equal((15, 25), Passed(Rules(uses: 2), 3) is var twice ? (twice.Hero, twice.Guards) : default);
        Assert.Equal((30, 10), Passed(Rules(uses: 2, pause: 3), 3) is var paused ? (paused.Hero, paused.Guards) : default);
        Assert.Contains(Passed(Rules(), 2).Step.Events.OfType<Triggered>(), t => t is { Actor: "troops", Name: "in" });
    }

    [Fact]
    public void There_are_ways_past_it()
    {
        Assert.Equal((20, 0), Passed(Rules(), 2, beside: false) is var apart ? (apart.Hero, apart.Guards) : default);
        Assert.Equal((20, 0), Passed(Rules(precise: true), 2) is var precise ? (precise.Hero, precise.Guards) : default);
    }

    [Fact]
    public void Numbers_do_not_stand_in_for_strength()
    {
        // A body that bears 3 of 10 stops 9% of it: three stop 27%, and a thousand no more than six do, 54%.
        Assert.Equal((17, 3), Passed(Rules(hp: 3), 2) is var few ? (few.Hero, few.Guards) : default);
        Assert.Equal((15, 5), Passed(Rules(hp: 3), 2, bodies: 1000) is var many ? (many.Hero, many.Guards) : default);
        // At 1 of 10 a thousand would stop 6%: nobody dies for that.
        Assert.Equal((20, 0), Passed(Rules(hp: 1), 2, bodies: 1000) is var none ? (none.Hero, none.Guards) : default);
    }
}
