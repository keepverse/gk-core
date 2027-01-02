using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>A stack takes a blow for its leader: when it does, how often, and how much it can stop.</summary>
public sealed class GuardTests
{
    const string Flees = "{\"number\": \"flees\", \"op\": \"flat\", \"amount\": 50}";
    const string End = "\"on\": [\"Hit\", \"Impact\"] }\n  ]", Coward = "\"name\": \"coward\", \"text\": \"-\", \"hp\": 100", Hit = "\"name\": \"Hit\", \"text\": \"-\", \"slot\": \"Main\", \"tags\": [\"Strike\"";

    /// <summary>Somebody steps in when the hero would lose more than 15 of 100 before their side acts.</summary>
    static RpgRules Rules(int hp = 100, bool precise = false, int uses = 1, double pause = 0, bool reels = false) => Small.With(Array.Empty<IActorPart>(),
        ("blow", End, End + $", \"guards\": [{{ \"id\": \"in\", \"name\": \"in\", \"text\": \"-\", \"above\": 15, \"uses\": {uses}, \"most\": 3, \"pause\": {pause}, \"bodies\": 6, \"least\": 10, \"past\": \"Precise\" }}]"),
        ("species", Coward, Coward.Replace("100", hp.ToString())), ("species", Flees, reels ? Flees + ", {\"tag\": \"Reeling\"}" : Flees), ("skills", Hit, Hit + (precise ? ", \"Precise\"" : "")));

    /// <summary>What befalls the hero and those beside them while the enemies, each with a blow of 10, have one turn.</summary>
    static (int Hero, int Guards, BattleStep Step) Passed(RpgRules rules, int foes, int bodies = 3, bool beside = true, string? ground = null)
    {
        var hero = Build.Of(rules.Content, "Hero", "kin.root", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, Array.Empty<string>(), new[] { Small.Item("club") });
        var stack = Build.Stack(rules.Content, "foe.coward", 1, bodies, Side.Warband, hero);
        var around = new Hex[] { new(1, 0), new(0, 1), new(-1, 1), new(1, -1) };
        var s = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, default), new("troops", stack, beside ? new(-1, 0) : new(-4, 0)) },
            around.Take(foes).Select((h, i) => new Placed($"foe-{i + 1}", Build.Stack(rules.Content, "foe.post", 1, 1, Side.Enemy), h)).Append(new Placed("far", Build.Stack(rules.Content, "foe.post", 1, 1, Side.Enemy), new(4, 0))).ToArray(), ground is null ? new Dictionary<Hex, string>() : new() { [default] = ground }, Array.Empty<string>(), Array.Empty<Arrival>())).State;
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
    public void Whoever_reels_steps_in_for_nobody()
    {
        // The stack is born reeling here, and stands where it stood before.
        var reels = Rules(reels: true);
        Assert.Equal((20, 0), Passed(reels, 2) is var p ? (p.Hero, p.Guards) : default);
    }

    [Fact]
    public void A_lesser_blow_baits_it_and_the_next_one_lands()
    {
        // 10 and 10 are enough to be taken; what comes after, however hard, finds nobody.
        var (hero, guards, step) = Passed(Rules(), 3);
        var after = step.Events.SkipWhile(e => e is not Triggered { Name: "in" }).OfType<Hit>().Skip(1).First(h => h.By == "foe-3");
        Assert.Equal(("hero", 15), (after.Actor, after.Amount));
        Assert.True(hero > guards);
    }

    [Fact]
    public void Nobody_burns_for_another()
    {
        var (hero, guards, step) = Passed(Rules(), 0, ground: "ground.coal");
        for (var n = 0; n < 4; n++) step = Battle.Apply(step.State, BattleCommand.End);
        Assert.True(step.State.Fighters[0].Hp < 80, $"{step.State.Fighters[0].Hp}");
        Assert.Equal(300, step.State.Fighters[1].Hp);
        Assert.Equal(0, guards);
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
