using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>A stack that is not fully led: it strikes by that much less, and now and then a turn is its own. No dice, and the
/// strip says so before.</summary>
public class ControlTests
{
    /// <summary>A hero at the edge, a stack of three walkers with this trait, and posts that never move.</summary>
    static BattleState Field(string trait, (int Q, int R) stack, params (int Q, int R)[] foes)
    {
        var hero = Small.Hero();
        var own = Build.Stack(Small.Rules.Content, "foe.walker", 1, 3, Side.Warband, hero) with { Traits = new[] { "trait." + trait } };
        return Battle.Start(Small.Rules, new BattleSetup(4, new Placed[] { new("hero", hero, new(-4, 0)), new("troops", own, new(stack.Q, stack.R)) },
            foes.Select((f, i) => new Placed($"foe-{i + 1}", Small.Foe("post"), new(f.Q, f.R))).ToArray(), new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
    }

    static BattleStep End(BattleState s) => Battle.Apply(s, BattleCommand.End);

    [Theory]
    [InlineData("slack", 23)]
    [InlineData("half", 15)]
    [InlineData("unruly", 8)]
    public void It_strikes_by_as_much_less_as_it_lacks_and_never_by_less_than_a_quarter(string trait, int harm)
    {
        var s = End(Field(trait, (0, 0), (1, 0))).State;
        // Three bodies strike for 30 when they obey. An unruly one may be gone its own way already.
        var hit = s.Current!.Name == "troops" ? Battle.Apply(s, BattleCommand.Use("skill.hit", new(1, 0))).Events.OfType<Hit>().First() : null;
        Assert.Equal(harm, hit?.Amount ?? Rounding.HalfUp(s.Fighters[1].Stats.Ability("skill.hit").Damage * 3));
    }

    [Theory]
    [InlineData("slack", "...!...!")]
    [InlineData("half", ".!.!.!.!")]
    [InlineData("unruly", ".!!!.!!!")]
    public void A_turn_of_its_own_comes_as_often_as_it_lacks_and_the_strip_tells_it_before(string trait, string turns)
    {
        var s = Field(trait, (0, 0), (4, 0));
        foreach (var turn in turns)
        {
            while (s.Current!.Name != "hero") s = End(s).State;
            var told = BattlePages.View(s, Scene.Any).Order.First(t => t.Actor == "troops" && t.State == "waiting");
            Assert.Equal(turn == '!', told.Astray);
            var step = End(s);
            Assert.Equal(turn == '!', step.Events.Any(e => e is Triggered { Name: "astray", Actor: "troops" }));
            s = step.State;
        }
    }

    [Fact]
    public void On_its_own_it_goes_for_the_nearest_enemy_and_the_plan_says_so()
    {
        var s = End(End(Field("half", (0, 0), (4, 0), (0, 4))).State).State;
        var plan = Forecast.Intents(s).Single(i => i.Actor == "troops");
        var step = End(s);
        Assert.Contains(step.Events, e => e is Triggered { Name: "astray" });
        var hit = step.Events.OfType<Hit>().First(h => h.By == "troops");
        Assert.Equal((hit.Actor, hit.Amount), (plan.Target, plan.Amount));
    }

    [Fact]
    public void One_that_is_hardly_led_takes_the_nearest_body_for_an_enemy_and_a_half_led_one_does_not()
    {
        BattleStep Second(string trait) { var s = End(End(Field(trait, (-2, 0), (4, 0))).State); while (!s.Events.Any(e => e is Triggered { Name: "astray" })) s = End(s.State); return s; }
        Assert.Contains(Second("unruly").Events, e => e is Hit { Actor: "hero", By: "troops" });
        Assert.DoesNotContain(Second("half").Events, e => e is Hit { Actor: "hero", By: "troops" });
    }

    [Fact]
    public void Below_three_quarters_it_acts_after_everyone_who_obeys()
    {
        string[] Order(string trait) => BattlePages.View(Field(trait, (0, 0), (4, 0)), Scene.Any).Order.Where(t => t.Round == "now").Select(t => t.Actor).ToArray();
        Assert.Equal(new[] { "hero", "troops", "foe-1" }, Order("slack"));
        Assert.Equal(new[] { "hero", "foe-1", "troops" }, Order("half"));
    }

    /// <summary>It holds on both sides: kill who leads them, and the others waver.</summary>
    [Fact]
    public void When_a_leader_falls_those_it_led_obey_less_until_the_end()
    {
        var c = Small.Rules.Content;
        var captain = Small.Foe("walker") with { Name = "E", Unique = true, Scores = new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 } };
        var led = Small.Foe("post", 3) with { Manager = captain };
        var hero = Small.Hero("more more more more more more more");
        var s = Battle.Start(Small.Rules, new BattleSetup(4, new Placed[] { new("hero", hero, new(0, 0)) },
            new Placed[] { new("foe-1", captain, new(1, 0)), new("foe-2", led, new(4, 0)), new("foe-3", Small.Foe("post"), new(4, -1)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
        while (s.Fighters[1].Alive)
        {
            var blow = BattleCommand.Use("skill.hit", s.Fighters[1].Hex);
            s = Battle.Apply(s, Battle.Refuse(s, blow) is null ? blow : BattleCommand.End).State;
        }
        Assert.Equal((75m, 100m), (s.Fighters[2].Stats.Control, s.Fighters[3].Stats.Control));
        Assert.Contains(BattlePages.View(s, Scene.Any).Actors.Single(a => a.Id == "foe-2").Statuses, x => x.Id == c.Tuning.Control.Leaderless);
    }
}
