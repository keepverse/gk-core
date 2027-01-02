using Xunit;

namespace Keepverse.Rpg.Tests;

public sealed class FightTests
{
    [Fact]
    public void A_stack_hits_by_its_bodies_and_loses_them_from_one_pool()
    {
        var s = new Scene().Foe("post", 1, 0, bodies: 3).End();
        Assert.Equal(100 - 30, s.Hero.Hp);
        var cut = new Scene(Small.Hero("more more more more more more")).Foe("post", 1, 0, bodies: 2).Use("shove", 1, 0);
        Assert.Equal((200 - 114, 1), (cut[1].Hp, cut[1].Bodies));
    }

    /// <summary>However a stack is split, its bodies strike for as much together.</summary>
    [Fact]
    public void Splitting_neither_gives_nor_takes()
    {
        int Harm(params int[] stacks)
        {
            var s = new Scene(Small.Hero("health health health"));
            foreach (var (bodies, i) in stacks.Select((n, i) => (n, i))) s.Foe("post", 1 - i, i, bodies);
            s.Start();
            var before = s.Hero.Hp;
            return before - s.End().Hero.Hp;
        }
        Assert.Equal(Harm(4), Harm(2, 2));
    }

    [Fact]
    public void A_pincer_needs_a_friend_beside_the_target_and_not_beside_you()
    {
        Assert.Equal(85, new Scene().Troops(2, 0).Foe("post", 1, 0).Use("hit", 1, 0)[1].Hp);
        Assert.Equal(90, new Scene().Troops(0, 1).Foe("post", 1, 0).Use("hit", 1, 0)[1].Hp);
        Assert.Equal(90, new Scene(Small.Hero(weapon: "bow")).Troops(3, 0).Foe("post", 2, 0).Use("hit", 2, 0)[1].Hp);
        Assert.Equal(80, new Scene(Small.Hero("pincer", "bow")).Troops(3, 0).Foe("post", 2, 0).Use("hit", 2, 0)[1].Hp);
    }

    [Fact]
    public void Leaving_an_enemy_costs_a_parting_blow_once_a_round_unless_you_leap()
    {
        Assert.Equal(95, new Scene().Foe("post", 1, 0).Move(-1, 0).Hero.Hp);
        Assert.Equal(100, new Scene().Foe("post", 1, 0).Move(0, 1).Hero.Hp);
        Assert.Equal(100, new Scene(Small.Hero("soft")).Foe("post", 1, 0).Move(-1, 0).Hero.Hp);
        Assert.Equal(100, new Scene().Foe("post", 1, 0).Use("leap", -2, 0).Hero.Hp);
    }

    [Fact]
    public void A_brace_strikes_the_first_to_walk_up_and_not_who_dashes()
    {
        Assert.Equal(95, new Scene().At(-3, 0).Foe("brace", 0, 0).Move(-1, 0).Hero.Hp);
        Assert.Equal(100, new Scene().At(-3, 0).Foe("brace", 0, 0).Use("dash", 0, 0).Hero.Hp);
    }

    [Fact]
    public void A_dash_needs_a_free_straight_way()
    {
        var s = new Scene().At(-3, 0).Foe("post", 0, 0).Foe("post", -1, -1).Ground("rock", (-3, 1)).Foe("post", -3, 3).Start();
        Assert.Equal(new[] { new Hex(0, 0) }, Battle.Targets(s.State, "skill.dash"));
        Assert.Equal(new Hex(-1, 0), s.Use("dash", 0, 0).Hero.Hex);
    }

    [Fact]
    public void Shelter_counts_once()
    {
        Assert.Equal(95, new Scene().Foe("post", 1, 0).Foe("guard", 2, 0).Foe("guard", 1, 1).Use("hit", 1, 0)[1].Hp);
    }

    [Fact]
    public void Areas_cover_what_they_say()
    {
        IReadOnlyList<Hex> Area(string nodes, string skill, Hex at, Hex hero) => Battle.Area(new Scene(Small.Hero(nodes)).At(hero.Q, hero.R).Foe("post", 4, 0).Start().State, "skill." + skill, at);
        Assert.Equal(new[] { new Hex(1, 0), new Hex(0, 1), new Hex(1, -1) }, Area("", "arc", new(1, 0), new(0, 0)));
        Assert.Equal(5, Area("width", "arc", new(1, 0), new(0, 0)).Count);
        Assert.Equal(new[] { new Hex(-3, 0), new Hex(-2, 0), new Hex(-1, 0) }, Area("", "line", new(-1, 0), new(-4, 0)));
        Assert.Equal(3 + 5, Area("width", "line", new(-1, 0), new(-4, 0)).Count);
    }

    [Fact]
    public void A_chain_takes_the_nearest_unhit_enemy_and_then_the_weaker()
    {
        var s = new Scene(Small.Hero("chain")).Foe("post", 2, 0).Foe("post", 4, 0, bodies: 2).Foe("post", 3, 1).Foe("post", -4, 0).Use("storm", 2, 0);
        Assert.Equal((90, 200, 90, 100), (s[1].Hp, s[2].Hp, s[3].Hp, s[4].Hp));
    }

    [Fact]
    public void Holding_moves_to_the_end_of_the_round_once_and_starts_no_second_turn()
    {
        var s = new Scene().Foe("walker", 1, 0).Ground("coal", (0, 0)).Start();
        Assert.Equal(1, s.Stacks(s.Hero, "burn"));
        s.Do(BattleCommand.Hold);
        Assert.Equal(s.Hero, s.State.Current);
        Assert.Equal(1, s.Stacks(s.Hero, "burn"));
        Assert.Equal(90, s.Hero.Hp);
        Assert.NotNull(Battle.Refuse(s.State, BattleCommand.Hold));
    }

    [Fact]
    public void Cooldowns_count_your_own_turns()
    {
        var s = new Scene().Foe("post", 1, 0).Use("arc", 1, 0).End();
        Assert.Equal("Ready in 2 turns.", Battle.Blocked(s.State, s.Hero, "skill.arc"));
        Assert.Equal("Ready next turn.", Battle.Blocked(s.End().State, s.Hero, "skill.arc"));
        Assert.Null(Battle.Blocked(s.End().State, s.Hero, "skill.arc"));
    }

    [Fact]
    public void In_still_air_only_a_fallen_body_brings_a_skill_back()
    {
        var s = new Scene(Small.Hero("mains more more more more more more")).Twist("still").Foe("post", 1, 0, 2).Use("arc", 1, 0);
        Assert.Equal(1, s.Hero.CooldownOf("skill.arc"));
        Assert.Equal(1, s.End().Hero.CooldownOf("skill.arc"));
        Assert.Equal(0, s.Use("shove", 1, 0).Hero.CooldownOf("skill.arc"));
    }

    [Fact]
    public void The_tenth_round_ends_in_a_loss_and_an_empty_field_in_a_win()
    {
        var s = new Scene().At(-4, 0).Foe("post", 4, 0).Start();
        for (var i = 0; i < 10; i++) s.End();
        Assert.Equal(Outcome.Lost, s.State.Outcome);
        Assert.Equal("lost", Assert.Single(s.Events.OfType<Ended>()).Result);
        var won = new Scene(Small.Hero("more more more more more more")).Foe("post", 1, 0).Use("shove", 1, 0);
        Assert.Equal(Outcome.Won, won.State.Outcome);
    }

    [Fact]
    public void A_late_stack_enters_at_its_round_and_shared_blood_goes_to_friends()
    {
        var s = new Scene().At(-4, 0).Foe("post", 4, 0).Twist("late").Late(2, "post", 4, 0).End();
        Assert.Equal(1, s[2].Hex.DistanceTo(new(4, 0)));
        var arrived = Assert.Single(s.Events.OfType<Arrived>());
        Assert.Equal((s[2].Name, s[2].Hex), (arrived.Actor, arrived.At));
        Assert.Single(s.Events, e => e.Beat == arrived.Beat);
        Assert.Equal(arrived, s.Events.First(e => Text(e).Contains(s[2].Name, StringComparison.Ordinal)));
        var shared = new Scene().Twist("share").Foe("post", 1, 0).Foe("post", 4, 0).Foe("post", 4, -1).Use("hit", 1, 0);
        Assert.Equal((94, 98, 98), (shared[1].Hp, shared[2].Hp, shared[3].Hp));
    }

    static string Text(object e) => System.Text.Json.JsonSerializer.Serialize(e, Game.Json);

    [Fact]
    public void Flyers_cross_everything_and_land_on_free_hexes()
    {
        var s = new Scene().At(-1, 0).Foe("bird", 2, 0).Ground("rock", (1, 0), (1, 1), (2, -1)).End();
        Assert.Equal(1, s[1].Hex.DistanceTo(s.Hero.Hex));
    }

    /// <summary>The largest fight there is: a hero, four commanders and eight stacks on each side.</summary>
    [Fact]
    public void A_field_of_any_size_holds_thirteen_a_side_to_the_end()
    {
        const int radius = 6;
        IReadOnlyList<Placed> Side13(Side side)
        {
            // The stacks in the front column, those with a name behind them.
            IEnumerable<Hex> Column(int q) => Grid.Hexagon(radius).Hexes.Where(h => h.Q == (side == Side.Warband ? q : -q));
            var named = Column(-radius).Take(5).Select((at, i) => new Placed($"{side}-{i + 1}", Small.Hero() with { Side = side }, at));
            return named.Concat(Column(1 - radius).Select((at, i) => new Placed($"{side}-stack-{i + 1}", Small.Foe("walker", 40) with { Side = side }, at))).ToArray();
        }
        var step = Battle.Start(Small.Rules, new BattleSetup(radius, Side13(Side.Warband), Side13(Side.Enemy), new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>()));
        Assert.Equal((26, 127), (step.State.Fighters.Count, step.State.Field.Count));
        while (step.State.Outcome == Outcome.None) step = Battle.Apply(step.State, BattleCommand.End);
        Assert.NotEqual(Outcome.None, step.State.Outcome);
    }
}
