using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Time in a battle: who is twice as fast acts twice as often, and everything that lasts is counted in the same time for all.</summary>
public sealed class ClockTests
{
    static readonly RpgRules Real = Small.With(Array.Empty<IActorPart>(), ("tuning", "\"move\": 0, \"main\": 1000, \"least\": 1000", "\"move\": 250, \"main\": 750, \"least\": 500"));

    static BattleState Field(RpgRules rules, string foe, Hex at, string nodes = "") => Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", Small.Hero(nodes), default) },
        new Placed[] { new("foe-1", Small.Foe(foe), at) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;

    /// <summary>Everything that happens while the player only passes, until so many rounds are over.</summary>
    static List<BattleEvent> Pass(BattleState s, int rounds)
    {
        var all = new List<BattleEvent>();
        while (s.Outcome == Outcome.None && s.Round <= rounds)
        {
            var step = Battle.Apply(s, BattleCommand.End);
            all.AddRange(step.Events.TakeWhile(e => e is not RoundStart r || r.Round <= rounds));
            s = step.State;
        }
        return all;
    }

    static int Turns(IEnumerable<BattleEvent> events, string who) => events.Count(e => e is Turn t && t.Actor == who);

    [Fact]
    public void Who_is_twice_as_fast_acts_twice_as_often()
    {
        // The hare has speed 20, the hero and the post have 10. The hero's first turn came before the first event here.
        var hare = Pass(Field(Small.Rules, "hare", new(4, 0)), 4);
        Assert.Equal((3, 7), (Turns(hare, "hero"), Turns(hare, "foe-1")));
        var post = Pass(Field(Small.Rules, "post", new(4, 0)), 4);
        Assert.Equal((3, 4), (Turns(post, "hero"), Turns(post, "foe-1")));
    }

    [Fact]
    public void Who_does_less_acts_again_sooner()
    {
        int Took(params BattleCommand[] does)
        {
            var s = Field(Real, "post", new(2, 0));
            var from = s.Now;
            foreach (var c in does.Append(BattleCommand.End)) s = Battle.Apply(s, c) is { Refusal: null } step ? step.State : throw new InvalidOperationException();
            return s.Now - from;
        }
        var (walk, strike) = (BattleCommand.Move(new(1, 0)), BattleCommand.Use("skill.hit", new(2, 0)));
        Assert.Equal((500, 500, 750, 1000), (Took(), Took(walk), Took(BattleCommand.Use("skill.fire", new(2, 0))), Took(walk, strike)));
    }

    [Fact]
    public void Who_is_slowed_while_waiting_keeps_what_was_done_and_does_the_rest_slowly()
    {
        var slows = Small.With(Array.Empty<IActorPart>(), ("statuses", "{ \"number\": \"move\", \"op\": \"flat\", \"amount\": -1 }] },\n  { \"id\": \"status.spark\"",
            "{ \"number\": \"speed\", \"op\": \"more\", \"amount\": -50 }] },\n  { \"id\": \"status.spark\""), ("skills", "\"stacks\": 3", "\"stacks\": 1"));
        var s = Field(slows, "hare", new(4, 0));
        // The hare acted at 250 and would again at 750. At 500 half of that is done; at half the speed the rest takes until 1000.
        Assert.Equal((500, 750), (s.Now, s.When(s.Fighters[1])));
        s = Battle.Apply(s, BattleCommand.Use("skill.frost", new(4, 0))).State;
        Assert.Equal(1000, s.When(s.Fighters[1]));
    }

    [Fact]
    public void Who_is_frozen_loses_a_round_and_cannot_be_held_again_at_once()
    {
        var s = Field(Small.Rules, "post", new(4, 0));
        var frost = BattleCommand.Use("skill.frost", new(4, 0));
        // Its turn would be now. Held for a round, it still has all of it to do afterwards that it had before.
        Assert.Equal(500, s.When(s.Fighters[1]));
        s = Battle.Apply(s, frost).State;
        Assert.Equal(1500, s.When(s.Fighters[1]));
        s = Battle.Apply(s, BattleCommand.End).State;
        Assert.Equal((1500, 1500), (s.Now, s.When(s.Fighters[1])));
        s = Battle.Apply(s, frost).State;
        Assert.Equal(1500, s.When(s.Fighters[1]));
        Assert.Empty(s.Fighters[1].Statuses.Where(x => !x.Immune));
    }

    [Fact]
    public void What_burns_hurts_the_quick_no_more_often_than_the_slow()
    {
        foreach (var who in new[] { "hare", "post" })
        {
            var s = Battle.Apply(Field(Small.Rules, who, new(4, 0)), BattleCommand.Use("skill.fire", new(4, 0))).State;
            Assert.Equal(2, Pass(s, 5).OfType<Tick>().Count(t => t.Actor == "foe-1" && t.Source == "status.burn"));
        }
    }

    [Fact]
    public void The_order_shows_every_turn_of_the_quick()
    {
        var order = BattlePages.View(Field(Small.Rules, "hare", new(4, 0)), Scene.Any).Order;
        Assert.Equal(new[] { "foe-1 now done", "hero now active", "foe-1 now waiting", "foe-1 next waiting", "hero next waiting", "foe-1 next waiting" }, order.Select(t => $"{t.Actor} {t.Round} {t.State}"));
    }
}
