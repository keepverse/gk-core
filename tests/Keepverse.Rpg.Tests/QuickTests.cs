using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>The words a Quick of one's own is made of, each on its own.</summary>
public sealed class QuickTests
{
    static string? Why(Scene s, string skill, int q, int r) => Battle.Refuse(s.State, BattleCommand.Use("skill." + skill, new(q, r)));

    [Fact]
    public void A_set_stance_ends_moving_and_strikes_all_who_come_until_the_next_turn()
    {
        var s = new Scene().Foe("walker", 3, 0).Foe("walker", 0, 3).Use("set", 0, 0);
        Assert.Equal("It has already moved.", Battle.Refuse(s.State, BattleCommand.Move(new(-1, 0))));
        s.End();
        Assert.Equal((95, 95), (s[1].Hp, s[2].Hp));
        Assert.Equal(0, s.Stacks(s.Hero, "set"));
        // Walking there first is how one chooses the place.
        Assert.Null(Why(new Scene().Foe("post", 4, 0).Move(-1, 0), "set", -1, 0));
    }

    [Fact]
    public void A_pinned_enemy_moves_less_in_its_next_turn_only()
    {
        var s = new Scene().At(-4, 0).Foe("walker", 1, 0).Use("pin", 1, 0);
        Assert.Equal((2, 100), (s[1].Stats.Move, s[1].Hp));
        Assert.Equal((new Hex(-1, 0), 4), (s.End()[1].Hex, s[1].Stats.Move));
        Assert.Equal("It needs an enemy.", Why(new Scene().Foe("post", 4, 0).Start(), "pin", 1, 0));
    }

    [Fact]
    public void Getting_away_has_to_follow_a_Main()
    {
        var s = new Scene().Foe("post", 1, 0).Start();
        Assert.Equal("Only after a Main skill.", Why(s, "off", -2, 0));
        Assert.Equal((new Hex(-2, 0), 100), (s.Use("hit", 1, 0).Use("off", -2, 0).Hero.Hex, s.Hero.Hp));
    }

    [Fact]
    public void Hits_on_the_covered_land_on_whoever_covers_while_they_stand_together()
    {
        var s = new Scene().At(0, 1).Troops(0, 0).Foe("post", 1, -1).Use("cover", 0, 0).End().End();
        Assert.Equal((300, 90), (s.Troop.Hp, s.Hero.Hp));
        Assert.Equal(0, s.Stacks(s.Troop, "cover"));
        Assert.Equal("It needs someone else.", Why(new Scene().Foe("post", 4, 0).Start(), "cover", 0, 0));
        // Two steps away nobody can stand in.
        var apart = new Scene().At(0, 1).Troops(0, 0).Foe("post", 1, -1).Use("cover", 0, 0).Move(-1, 3).End().End();
        Assert.Equal((290, 100), (apart.Troop.Hp, apart.Hero.Hp));
    }

    [Fact]
    public void More_steps_come_beside_the_move_and_are_still_steps()
    {
        var s = new Scene().Foe("post", 1, 0).Use("step", -1, 0);
        Assert.Equal((95, new Hex(-1, 0)), (s.Hero.Hp, s.Hero.Hex));
        Assert.Equal(new Hex(-4, 0), s.Move(-4, 0).Hero.Hex);
        Assert.Equal("Too far: this is 2 steps at most.", Why(new Scene().Foe("post", 4, 0).Start(), "step", -3, 0));
    }

    [Fact]
    public void Ground_is_made_where_it_is_wanted_and_not_twice()
    {
        var s = new Scene().Foe("post", 2, 0).Use("flood", 2, 0);
        Assert.Equal(("Lake", 100), (s.GroundAt(2, 0), s[1].Hp));
        var there = new Scene().Foe("post", 4, 0).Ground("lake", (2, 0)).Ground("rock", (0, 2)).Start();
        Assert.Equal("There is Lake already.", Why(there, "flood", 2, 0));
        Assert.Equal("Rock is in the way.", Why(there, "flood", 0, 2));
    }

    [Fact]
    public void Anyone_can_be_thrown_and_a_friend_is_thrown_without_a_blow()
    {
        var foe = new Scene().Foe("post", 1, 0).Use("throw", 1, 0);
        Assert.Equal((new Hex(3, 0), 100), (foe[1].Hex, foe[1].Hp));
        var friend = new Scene(Small.Hero("bulwark ram")).Troops(1, 0).Foe("post", 2, 0).Use("throw", 1, 0);
        // Into an enemy: both are hurt, two steps left at 5 each. No reward for pushing, no Strike for the impact.
        Assert.Equal((290, 90, 0), (friend.Troop.Hp, friend[1].Hp, friend.Hero.Ward));
        Assert.Equal("Nothing moves them.", Why(new Scene().Foe("root", 1, 0).Start(), "throw", 1, 0));
        Assert.Equal("It needs someone beside you.", Why(new Scene().Foe("root", 1, 0).Start(), "throw", -1, 0));
    }

    [Fact]
    public void Two_change_places_on_any_ground_without_a_parting_blow()
    {
        var s = new Scene().Foe("post", 1, 0).Foe("post", -1, 0).Ground("coal", (0, 0)).Use("swap", 1, 0);
        Assert.Equal((new Hex(1, 0), new Hex(0, 0)), (s.Hero.Hex, s[1].Hex));
        Assert.Equal((100, 1), (s.Hero.Hp, s.Stacks(s[1], "burn")));
        Assert.Equal("Nothing moves you.", Why(new Scene(Small.Hero(species: "kin.root")).Foe("post", 1, 0).Start(), "swap", 1, 0));
    }

    [Fact]
    public void A_mark_can_be_named_and_lands_with_the_next_turn()
    {
        var s = new Scene().At(-4, 0).Foe("post", 0, 0).Use("name", 0, 0);
        Assert.Equal(7, s.State.Marks.Single().Hexes.Count);
        Assert.Equal((90, 0), (s.End()[1].Hp, s.State.Marks.Count));
    }

    [Fact]
    public void Nobody_s_mind_forgets_its_Quick_and_the_plan_shows_it()
    {
        var s = new Scene().At(-1, 0).Foe(Small.Learned("archer", "skill.pin"), 3, 0).Start();
        var plan = Assert.Single(Forecast.Intents(s.State));
        Assert.Equal(("skill.hit", "hero", "skill.pin", "hero"), (plan.Skill, plan.Target, plan.Quick!.Skill, plan.Quick.Target));
        s.End();
        Assert.Equal(new[] { "skill.hit", "skill.pin" }, s.Events.OfType<Acted>().Select(a => a.Skill).OrderBy(x => x));
        Assert.Equal(2, s.Hero.Stats.Move);
    }
}
