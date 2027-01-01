using Xunit;

namespace Keepverse.Rpg.Tests;

public sealed class OpeningTests
{
    static Hex At(Scene s, int foe) => s[foe].Hex;

    [Fact]
    public void Who_holds_its_ground_stays_until_the_stated_round()
    {
        var s = new Scene().At(-4, 0).Foe("walker", 3, 0).Opening("wait").Start();
        Assert.True(Forecast.Intents(s.State).Single() is { Path.Count: 0, Skill: null });
        s.End();
        Assert.Equal(new Hex(3, 0), At(s, 1));
        s.End();
        Assert.Equal(new Hex(3, 0), At(s, 1));
        Assert.NotEmpty(Forecast.Intents(s.State).Single().Path);
        s.End();
        Assert.NotEqual(new Hex(3, 0), At(s, 1));
        Assert.Contains(s.Events, e => e is Triggered { Name: "Now" });
        s.End();
        Assert.DoesNotContain(s.Events, e => e is Triggered { Name: "Now" });
    }

    [Fact]
    public void It_shoots_from_where_it_stands()
    {
        var s = new Scene().At(-1, 0).Foe("archer", 3, 0).Opening("wait").End();
        Assert.Equal((new Hex(3, 0), 90), (At(s, 1), s.Hero.Hp));
        Assert.True(s.State.Waiting);
    }

    [Fact]
    public void All_of_them_set_out_when_one_is_hurt_or_someone_comes_near()
    {
        var hurt = new Scene().At(-2, 0).Foe("walker", 3, 0).Foe("walker", 4, -1).Use("fire", 3, 0).End();
        Assert.NotEqual(new Hex(4, -1), At(hurt, 2));
        var far = new Scene().At(-2, 0).Foe("walker", 4, 0).Opening("wait").Move(-1, 0).End();
        Assert.Equal(new Hex(4, 0), At(far, 1));
        var near = new Scene().At(-2, 0).Foe("walker", 4, 0).Opening("wait").Move(2, 0).End();
        Assert.NotEqual(new Hex(4, 0), At(near, 1));
    }

    [Fact]
    public void A_fast_one_waits_for_its_friends_unless_it_can_fell_someone()
    {
        Scene Field(Build? hero = null) => new Scene(hero).At(-4, 0);
        // The posts never move, so the runner's friends stay far behind.
        var alone = Field().Foe("walker", 0, 0).Foe("post", 4, 0).Foe("post", 4, -1).End();
        Assert.Equal(3, At(alone, 1).DistanceTo(alone.Hero.Hex));
        var single = Field().Foe("walker", 0, 0).End();
        Assert.Equal(1, At(single, 1).DistanceTo(single.Hero.Hex));
        var together = Field().Foe("walker", 0, 0).Foe("walker", 0, 1).End();
        Assert.Equal(1, At(together, 1).DistanceTo(together.Hero.Hex));
        var killer = Field().Foe(Small.Foe("walker", 30), 0, 0).Foe("post", 4, 0).Foe("post", 4, -1).End();
        Assert.Equal(Outcome.Lost, killer.State.Outcome);
    }

    [Theory]
    [InlineData("fire", 4, 0, "It needs an enemy.")]
    [InlineData("fire", 3, 0, "Rock blocks the view.")]
    [InlineData("fire", 0, 3, "Grass blocks the view.")]
    [InlineData("hit", 3, 0, "Too far: reaches 1, this is 3 away.")]
    [InlineData("dash", 1, 1, "Not in a straight line.")]
    [InlineData("dash", 3, 0, "Something stands in the way.")]
    [InlineData("mend", 3, 0, "It needs a friend.")]
    [InlineData("order", 3, 0, "You have no troops.")]
    [InlineData("leap", 3, 0, "Somebody stands there.")]
    [InlineData("leap", 1, 0, "Rock is in the way.")]
    public void A_skill_that_cannot_be_aimed_says_why(string skill, int q, int r, string why)
    {
        var s = new Scene().Foe("post", 3, 0).Foe("post", 0, 3).Foe("post", 1, 1).Ground("rock", (1, 0)).Ground("grass", (0, 1)).Start();
        Assert.Equal(why, Battle.Refuse(s.State, BattleCommand.Use("skill." + skill, new(q, r))));
    }

    [Theory]
    [InlineData(4, 0, "Too far: you can move 4.")]
    [InlineData(-3, 0, "Rock is in the way.")]
    [InlineData(-4, 3, "Somebody stands there.")]
    [InlineData(-1, 0, "The way there is too long: you can move 4.")]
    [InlineData(9, 9, "That is off the field.")]
    public void A_move_that_cannot_be_made_says_why(int q, int r, string why)
    {
        // Two stones in front, water around them.
        var s = new Scene().At(-4, 0).Foe("post", -4, 3).Ground("rock", (-3, 0)).Ground("lake", (-3, -1), (-4, 1), (-3, 1), (-2, -1), (-2, 0)).Start();
        Assert.Equal(why, Battle.Refuse(s.State, BattleCommand.Move(new(q, r))));
    }
}
