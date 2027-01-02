using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>A guard that is held: it stops much, costs breath as it is raised, by what it stops and by the time, and pays when it is let go.</summary>
public sealed class StanceTests
{
    const string Old = "\"untilTurn\": true, \"gifts\": [{\"trigger\": \"EnemyAdjacent\", \"effect\": \"Strike\", \"amount\": 50, \"at\": \"other\"}]";
    const string Still = "\"skills\": [\"skill.hit\"], \"gifts\": []";

    /// <summary>Setting spears is raising a guard here: 10 breath to raise, 80% stopped, 100 breath for a whole health of it, 5 each round.</summary>
    static RpgRules Rules(int drain = 100, int wears = 0) => Small.With(Array.Empty<IActorPart>(),
        ("statuses", Old, $"\"stance\": {{\"pool\": \"breath\", \"stops\": 80, \"against\": \"blockBreak\", \"half\": 10, \"drain\": {drain}, \"eachRound\": 5, \"riposte\": 2, \"most\": 60}}"),
        ("skills", "\"stands\": true, \"status\": \"status.set\"", "\"stands\": true, \"status\": \"status.set\", \"costs\": {\"breath\": 10}"),
        ("species", Still, $"\"skills\": [\"skill.hit\"], \"gifts\": [{{\"number\": \"blockBreak\", \"op\": \"flat\", \"amount\": {wears}}}]"));

    static BattleState Field(RpgRules rules)
    {
        var hero = Build.Of(rules.Content, "Hero", "kin.root", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, Array.Empty<string>(), new[] { Small.Item("club") });
        return Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, default) }, new Placed[] { new("foe-1", Build.Stack(rules.Content, "foe.post", 1, 1, Side.Enemy), new(1, 0)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
    }
    static BattleState Do(BattleState s, BattleCommand c) => Battle.Apply(s, c) is { Refusal: null } step ? step.State : throw new InvalidOperationException(Battle.Refuse(s, c));
    static readonly BattleCommand Raise = BattleCommand.Use("skill.set", default);
    static int Breath(BattleState s) => s.Fighters[0].Fills.By["breath"].Left;
    static bool Holds(BattleState s) => s.StanceOf(s.Fighters[0]) is not null;

    [Fact]
    public void It_is_paid_three_times_and_held_until_it_is_let_go()
    {
        var s = Do(Field(Rules()), Raise);
        Assert.Equal(90, Breath(s));
        // A blow of 10 leaves 2. The 8 it stopped are 8 of 100 health, and the round takes 5 and gives none back.
        s = Do(s, BattleCommand.End);
        Assert.Equal((98, 90 - 8 - 5, true), (s.Fighters[0].Hp, Breath(s), Holds(s)));
        Assert.Equal("It holds Set. Let go first.", Battle.Refuse(s, BattleCommand.Use("skill.hit", new(1, 0))));
        Assert.Equal(new[] { BattleCommand.Release(null), BattleCommand.Release(new(1, 0)), BattleCommand.End }, Battle.Legal(s));
        Assert.Equal(26, BattlePages.View(s, Scene.Any).Choices!.Holds!.Harder);
    }

    [Fact]
    public void What_was_spent_is_in_the_blow_that_lets_go()
    {
        var s = Do(Do(Field(Rules()), Raise), BattleCommand.End);
        // 13 spent at 2 percent each: 10 becomes 12.6.
        var step = Battle.Apply(s, BattleCommand.Release(new(1, 0)));
        Assert.Equal((13, false), (step.Events.OfType<Hit>().First(h => h.By == "hero").Amount, Holds(step.State)));
        Assert.Equal("It holds nothing.", Battle.Refuse(step.State, BattleCommand.Release(null)));
        // Let go of without a blow it is only gone.
        Assert.DoesNotContain(Battle.Apply(s, BattleCommand.Release(null)).Events.OfType<Hit>(), h => h.By == "hero");
    }

    [Fact]
    public void It_breaks_when_there_is_nothing_left_and_onslaught_wears_it()
    {
        // Stopping 8 would take 160 breath and there are 90: it stops half of the blow and is broken. Out of breath it is so slow that it is
        // struck once more before it can do anything.
        var broken = Battle.Apply(Do(Field(Rules(drain: 2000)), Raise), BattleCommand.End);
        Assert.Equal(new[] { 5, 10 }, broken.Events.OfType<Hit>().Select(h => h.Amount));
        Assert.False(Holds(broken.State));
        // At 10 it stops half as much: 4 of 10.
        Assert.Equal(94, Do(Do(Field(Rules(wears: 10)), Raise), BattleCommand.End).Fighters[0].Hp);
    }

    [Fact]
    public void Nobody_holds_for_ever()
    {
        var s = Do(Field(Rules(drain: 0)), Raise);
        for (var n = 0; n < 9 && Holds(s) && s.Outcome == Outcome.None; n++) s = Do(s, BattleCommand.End);
        Assert.Equal(90 - 5 * 9, Breath(s));
    }
}
