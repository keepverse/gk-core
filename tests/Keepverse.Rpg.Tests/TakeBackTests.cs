using System.Text.Json;
using Xunit;

namespace Keepverse.Rpg.Tests;

public sealed class TakeBackTests
{
    static string Board(BattleState s) => JsonSerializer.Serialize(BattlePages.View(s, Scene.Any), Game.Json);

    [Fact]
    public void Steps_that_came_to_nothing_are_taken_back_whole()
    {
        var s = new Scene().Foe("post", 4, 0).Start();
        s.Do(BattleCommand.End);
        Assert.False(Battle.CanTakeBack(s.State));
        var before = Board(s.State);
        s.Move(-2, 0);
        Assert.True(Battle.CanTakeBack(s.State));
        s.Do(BattleCommand.Back);
        Assert.Equal(before, Board(s.State));
        Assert.Equal(new[] { new Hex(0, 0) }, Assert.IsType<Moved>(Assert.Single(s.Events)).Path);
        Assert.Equal(new Hex(-1, 0), s.Move(-1, 0).Hero.Hex);
    }

    [Fact]
    public void A_step_that_something_came_of_stays()
    {
        const string late = "Too late: something came of that move, or has been done since.";
        string? Why(Scene s) => Battle.Refuse(s.State, BattleCommand.Back);
        Assert.Equal("It has not moved.", Why(new Scene().Foe("post", 4, 0).Start()));
        Assert.Equal(late, Why(new Scene().Foe("post", 4, 0).Ground("coal", (-1, 0)).Move(-1, 0)));
        Assert.Equal(late, Why(new Scene().Foe("post", 1, 0).Move(-1, 0)));
        Assert.Equal(late, Why(new Scene().At(-3, 0).Foe("brace", 0, 0).Move(-1, 0)));
        Assert.Equal(late, Why(new Scene().Foe("post", 4, 0).Move(-1, 0).Use("ward", -1, 0)));
        // A skill before the step does not bind it.
        Assert.Null(Why(new Scene().Foe("post", 4, 0).Use("ward", 0, 0).Move(-1, 0)));
    }
}
