using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Going alone is a way to play: a tale may begin with nobody marching along.</summary>
public sealed class AloneTests
{
    [Fact]
    public void A_tale_may_begin_alone_and_its_first_board_is_written_for_one()
    {
        foreach (var preset in Pack.Content.Presets.All)
        {
            RunState Begin(string stack) => new Run(Pack.Rules).Create(7, "Ada", preset.Species, preset.Weapon, stack, preset.Scores).Run;
            var (alone, led) = (Begin(Run.Alone), Begin(preset.Stack));
            Assert.Empty(alone.Stacks);
            Assert.Equal(3, alone.Offers.Count);
            decimal Against(RunState run) => run.Offers.Sum(o => o.Fight.Foes.Sum(f => f.Bodies * Pack.Content.Species[f.Species].Cost));
            Assert.True(Against(alone) < Against(led), $"{preset.Id}: {Against(alone)} against {Against(led)}");
            // Whoever marches with nobody can fight, and a saved tale of theirs opens again.
            var game = new Run(Pack.Rules);
            var fight = game.Take(alone, alone.Offers[0].Id).Run;
            Assert.Single(fight.Live!.Fighters.Where(f => f.Side == Side.Warband));
            while (fight.Live!.Outcome == Outcome.None) fight = game.Act(fight, BattleCommand.Auto).Run;
            Assert.Empty(Save.Read(Pack.Rules, Save.Write(alone)).Stacks);
        }
    }
}
