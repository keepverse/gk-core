using Keepverse.Rpg;

namespace Keepverse.Legion;

/// <summary>The player's legions: a page to look at them, commands to arrange them, and what a fight leaves of them.</summary>
public sealed class LegionGamePart : IGamePart
{
    readonly Legions _legions;
    readonly LegionPages _pages;

    public LegionGamePart(LegionPart part, GameTable table) => _pages = new(part, table.Rules, _legions = new(part, table));

    public string Id => LegionPart.Name;

    public IEnumerable<Page> Pages => new[] { new Page(Id, run => new(_pages.View(run))) };

    sealed record Places(IReadOnlyList<string> Stacks);
    sealed record Station(string Who, bool Marches);
    sealed record Part(string Stack, int Bodies, string? Legion = null);

    public IEnumerable<Command> Commands => new[]
    {
        Changes("legion.order", (run, give) => _legions.Order(run, Given.As<Places>(give).Stacks ?? Array.Empty<string>())),
        Changes("legion.split", (run, give) => Given.As<Part>(give) is var p ? _legions.Split(run, p.Stack, p.Bodies) : null!),
        Changes("legion.join", (run, give) => _legions.Join(run, Given.Text(give, "stack"), Given.Text(give, "into"))),
        Changes("legion.send", (run, give) => Given.As<Part>(give) is var p ? _legions.Send(run, p.Stack, p.Bodies, p.Legion) : null!),
        Changes("legion.lead", (run, give) => _legions.Lead(run, Given.Text(give, "stack"), Given.Text(give, "who"))),
        Changes("legion.station", (run, give) => Given.As<Station>(give) is var s ? _legions.Station(run, s.Who, s.Marches) : null!),
        Changes("legion.name", (run, give) => _legions.Rename(run, Given.Text(give, "legion"), Given.Text(give, "name"))),
        Changes("legion.accept", (run, give) => _legions.Accept(run, Given.As<Part>(give).Bodies)),
    };

    /// <summary>A preview shows the whole legion as it would be, so that the price is seen before it is paid.</summary>
    Command Changes(string id, Func<RunState, System.Text.Json.JsonElement, RunStep> what) => new(id, what) { Gives = step => _pages.View(step.Run), Shows = (_, step, _) => _pages.View(step.Run) };

    public IReadOnlyList<Alive> Spares(RunState before, FightStory story) => _legions.Spares(story);

    public RunState Ended(RunState before, FightStory story, RunState after) => _legions.Ended(before, story, after);

    public RunStep? Welcome(RunState run, string species, int bodies) => _legions.Welcome(run, species, bodies);

    public RunState Opened(RunState run)
    {
        var state = LegionState.Of(run);
        foreach (var s in run.Stacks)
            if (s.Legion is { } legion && state.Others.All(l => l.Id != legion)) throw new ContentException($"save: {s.Id} stands in '{legion}', which is no legion");
        return state == LegionState.None ? run : state.In(run);
    }
}
