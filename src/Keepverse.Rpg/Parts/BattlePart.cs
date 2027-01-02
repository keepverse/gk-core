using System.Text.Json;

namespace Keepverse.Rpg;

/// <summary>The fight under way, whoever made it.</summary>
internal sealed class BattlePart : IGamePart
{
    readonly Run _run;
    readonly Func<RunState, RunStep> _settle;

    /// <param name="settle">Hands a finished fight back to the part that made it.</param>
    public BattlePart(Run run, Func<RunState, RunStep> settle) => (_run, _settle) = (run, settle);

    public string Id => "battle";

    public IEnumerable<Page> Pages => new Page[] { new("battle", run => run.Battle is null ? new(null, "There is no battle.") : new(View(run))) };

    public IEnumerable<Command> Commands => new[]
    {
        new("battle.act", (run, give) => _run.Act(run, Given.As<BattleCommand>(give)))
        {
            Shows = (before, _, give) => Given.As<BattleCommand>(give) is var c ? BattlePages.Preview(before.Live!, Battle.Imagine(before.Live!, c), c) : null,
            Gives = step => new BattleReport(BattlePages.Known(step.Events), View(step.Run)),
        },
        new Command("battle.down", (run, give) => _run.Unload(run, Given.As<Unloading>(give).Who ?? Array.Empty<string>())) { Shows = (_, step, _) => View(step.Run), Gives = step => new BattleReport(BattlePages.Known(step.Events), View(step.Run)) },
        new Command("battle.leave", (run, _) => run.Battle is null ? RunStep.No(run, "There is no battle.") : _settle(run)),
    };

    sealed record Unloading(IReadOnlyList<string>? Who);

    static BattleView View(RunState run) => BattlePages.View(run.Live!, run.Battle!.Fight, run.Taken);
}
