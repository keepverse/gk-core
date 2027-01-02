using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Blows that are announced, charges that meet stone, and leaving the field alive.</summary>
public class PreparedTests
{
    static Hex At(int q, int r) => new(q, r);
    static IReadOnlyList<Hex> Marked(Scene s) => BattlePages.View(s.State, Scene.Any).Marks.SelectMany(m => m.Hexes).ToArray();

    /// <summary>The hero stands three hexes from a boar, in a line.</summary>
    static Scene Boar(int bodies = 1) => new Scene().At(0, 0).Foe("boar", 3, 0, bodies);

    [Fact]
    public void A_charge_is_shown_first_and_runs_down_its_whole_line_when_the_one_who_was_meant_has_stepped_aside()
    {
        var s = Boar().End();
        Assert.Equal(new[] { At(2, 0), At(1, 0), At(0, 0), At(-1, 0), At(-2, 0) }, Marked(s));
        Assert.Equal(At(3, 0), Assert.Single(BattlePages.View(s.State, Scene.Any).Marks).From);
        Assert.Equal((100, At(3, 0)), (s.Hero.Hp, s[1].Hex));
        s.Move(0, 1).End();
        Assert.Equal((100, At(-2, 0)), (s.Hero.Hp, s[1].Hex));
        Assert.Empty(Marked(s));
    }

    [Fact]
    public void Who_stays_is_struck_pushed_along_and_then_bitten()
    {
        var s = Boar().End().End();
        Assert.Equal((70, At(-1, 0), At(0, 0)), (s.Hero.Hp, s.Hero.Hex, s[1].Hex));
        Assert.Equal(new[] { "skill.charge", "skill.hit" }, s.Events.OfType<Hit>().Select(h => h.Source));
    }

    [Fact]
    public void A_charge_strikes_a_friend_who_was_pushed_into_its_way()
    {
        var s = new Scene().At(0, 0).Ground("rock", (0, -1)).Foe("boar", 3, 0).Foe("post", 0, 1).End();
        Assert.Contains(At(0, 0), Marked(s));
        s.Move(0, 2).Use("shove", 0, 1).End();
        Assert.Equal(new[] { ("foe-1", 20) }, s.Events.OfType<Hit>().Where(h => h.Actor == "foe-2").Select(h => (h.By!, h.Amount)));
    }

    [Fact]
    public void Nobody_takes_aim_through_a_friend_or_walks_into_its_line()
    {
        Assert.Empty(Marked(new Scene().At(0, 0).Foe("boar", 3, 0).Foe("post", 2, 0).End()));
        // The only way to the hero leads into the line.
        var s = new Scene().At(0, 0).Ground("rock", (1, -1), (0, -1), (-1, 0), (-1, 1), (0, 1)).Foe("boar", 3, 0).Foe("walker", 3, -2).End();
        Assert.Contains(At(1, 0), Marked(s));
        Assert.Equal((100, false), (s.Hero.Hp, Marked(s).Contains(s[2].Hex)));
    }

    [Fact]
    public void A_blind_blow_is_aimed_through_a_friend_and_strikes_whoever_has_not_stepped_aside()
    {
        var s = new Scene().At(0, 0).Foe("cracker", 3, 0).Foe("post", 2, 0).End();
        Assert.Contains(At(2, 0), Marked(s));
        // It is paid for when it was announced, and its owner acts again in the next round.
        s.End();
        Assert.Equal(new[] { "foe-2", "hero" }, s.Events.OfType<Hit>().Where(h => h.Source == "skill.crack").Select(h => h.Actor));
    }

    [Fact]
    public void A_charge_takes_a_run_up_and_is_not_made_by_who_holds_its_ground()
    {
        var beside = new Scene().At(0, 0).Foe("boar", 1, 0).End();
        Assert.Equal((90, 0), (beside.Hero.Hp, Marked(beside).Count));
        Assert.Empty(Marked(new Scene().At(0, 0).Opening("wait").Foe("boar", 3, 0).End()));
    }

    [Fact]
    public void A_run_that_meets_nobody_leaves_it_a_strike_where_it_ends()
    {
        // The line runs past the place the hero steps to, five hexes on.
        var s = Boar().End().Move(-2, 1).End();
        Assert.Equal(At(-2, 0), s[1].Hex);
        Assert.Equal(90, s.Hero.Hp);
        Assert.Equal("skill.hit", s.Events.OfType<Acted>().Last().Skill);
    }

    [Fact]
    public void Who_holds_a_spear_strikes_first()
    {
        var s = new Scene(Small.Hero("thorns")).At(0, 0).Foe("boar", 3, 0).End().End();
        Assert.Equal(1, s.Stacks(s[1], "bleed"));
        Assert.True(s.Events.ToList().FindIndex(e => e is StatusChanged) < s.Events.ToList().FindIndex(e => e is Hit));
    }

    [Fact]
    public void Stone_ends_a_charge_staggers_the_one_who_ran_and_breaks()
    {
        var s = Boar().Ground("rock", (-2, 0)).End();
        // The stone is the last hex that is shown.
        Assert.Equal(At(-2, 0), Marked(s)[^1]);
        s.Move(0, 1).End();
        Assert.Equal(At(-1, 0), s[1].Hex);
        Assert.Contains(s.Events.OfType<StatusChanged>(), e => e.Actor == "foe-1" && e.Status.Id == "status.stun" && !e.Gone);
        Assert.True(s[1].Hp < 100);
        Assert.Equal("Bare", s.GroundAt(-2, 0));
    }

    [Fact]
    public void A_charge_is_lost_when_its_owner_is_moved_and_any_prepared_blow_when_it_is_frozen()
    {
        var hook = new Scene().At(0, 0).Foe("boar", 3, 0).End();
        hook.Use("hook", 3, 0).End();
        Assert.Contains(hook.Events.OfType<Triggered>(), t => t.Name == "thwarted");
        Assert.DoesNotContain(hook.Events.OfType<Moved>(), m => m.How == "charge");
        var frost = new Scene().At(0, 0).Foe("shaker", 3, 0).End();
        Assert.Equal(new[] { At(2, 0), At(1, 0), At(0, 0) }, Marked(frost));
        // It is lost the moment it freezes, and everybody sees it.
        Assert.Contains(frost.Use("frost", 3, 0).Events.OfType<Triggered>(), t => t.Name == "thwarted");
        Assert.Equal(100, frost.End().Hero.Hp);
    }

    [Fact]
    public void The_enemy_tells_that_it_will_prepare_but_not_at_whom_and_nothing_new_while_it_lands()
    {
        var s = Boar().Start();
        var intent = Assert.Single(BattlePages.View(s.State, Scene.Any).Intents);
        Assert.Equal(("skill.charge", 0, null), (intent.Skill, intent.Path.Count, intent.Target));
        // It lands, and prepares nothing new in the same turn.
        s.End();
        // Once it is announced, all of it is told.
        Assert.Equal(new[] { new Harm("hero", 20, false) }, Assert.Single(BattlePages.View(s.State, Scene.Any).Marks).Harms);
        s.End();
        Assert.Empty(Marked(s));
        Assert.DoesNotContain(s.Events, e => e is Prepared);
    }

    [Fact]
    public void A_coward_runs_for_the_rim_and_leaves_alive()
    {
        var s = new Scene().At(0, 0).Foe("coward", 2, 0).Start();
        while (s.State.Outcome == Outcome.None) s.Use("storm", s[1].Hex.Q, s[1].Hex.R).End();
        Assert.True(s.State.Outcome != Outcome.None);
        Assert.Equal((true, false, false), (s[1].Left, s[1].Fell, s[1].Alive));
        Assert.True(s[1].Bodies > 0);
        Assert.Equal(Outcome.Won, s.State.Outcome);
        Assert.DoesNotContain(BattlePages.View(s.State, Scene.Any).Actors, a => a.Id == "foe-1");
    }

    [Fact]
    public void The_player_may_leave_when_the_rim_is_a_step_nearer_than_the_way_goes()
    {
        var s = new Scene().At(-3, 0).Foe("post", 4, 0).Start();
        Assert.True(Battle.CanLeave(s.State));
        s.Do(BattleCommand.Leave);
        Assert.Equal((true, Outcome.Lost), (s.Hero.Left, s.State.Outcome));
        // From the centre of a field of radius 4 the rim is as far as it can go, and the step over is missing.
        var middle = new Scene().At(0, 0).Foe("post", 4, 0).Start();
        Assert.Equal("The rim is too far: going over it takes one step more.", Battle.Refuse(middle.State, BattleCommand.Leave));
        Assert.DoesNotContain(BattleCommand.Leave, Battle.Legal(middle.State));
    }
}
