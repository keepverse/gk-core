using System.Text.Json;
using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>What the band carries and whom it barters with: two pages, what can be done on them, and what the board has to say about both.</summary>
public sealed class BandGamePart : IGamePart
{
    readonly Burdens _burdens;
    readonly Peddlers _peddlers;
    readonly BandPages _pages;
    readonly Nights _nights;

    public BandGamePart(BandPart part, GameTable table)
    {
        _burdens = new(part, table.Rules, _peddlers = new(part, table));
        _nights = new(part, table, _burdens);
        _pages = new(part, table, _burdens, _peddlers, _nights);
    }

    public string Id => BandPart.Name;

    public IEnumerable<Page> Pages => new[] { new Page("burden", run => new(_pages.Burden(run))), new Page("market", run => new(_pages.Market(run))), new Page("hauls", run => new(_pages.Hauls(run))) };

    sealed record Move(string? Good, string? Item, int N, string From, string To);
    sealed record Pan(Dictionary<string, int>? Goods, IReadOnlyList<string>? Items, Dictionary<string, int>? Bodies);
    sealed record Scale(Pan? Give, Pan? Take);

    /// <summary>A preview shows the whole page as it would be.</summary>
    public IEnumerable<Command> Commands => new[]
    {
        Packs("band.move", (run, give) => Given.As<Move>(give) is var m ? _burdens.Move(run, m.Good ?? m.Item ?? throw new JsonException("'good' or 'item' is missing"), m.Item is null ? m.N : 1, m.From, m.To) : null!),
        Packs("band.auto", (run, _) => _burdens.Auto(run)),
        new Command("market.barter", (run, give) => _peddlers.Barter(run, DealOf(give)))
        {
            // The scale answers also while it is not level.
            Foresees = (run, give) => _pages.Barter(run, DealOf(give)) is { } seen ? new(seen) : null,
            Gives = step => _pages.Market(step.Run),
        },
    };

    Command Packs(string id, Func<RunState, JsonElement, RunStep> what) => new(id, what) { Gives = step => _pages.Burden(step.Run), Shows = (_, step, _) => _pages.Burden(step.Run) };

    static Deal DealOf(JsonElement give)
    {
        var (mine, theirs) = Given.As<Scale>(give) is var s ? (s.Give, s.Take) : default;
        Pack Counted(Dictionary<string, int>? all) => all?.Values.Any(n => n < 0) == true ? throw new JsonException("less than nothing was given") : Band.Packs.Of((all ?? new()).Select(x => (x.Key, x.Value)));
        return new(Counted(mine?.Goods), mine?.Items ?? Array.Empty<string>(), theirs?.Items ?? Array.Empty<string>(), Counted(theirs?.Bodies)) { Food = Counted(theirs?.Goods) };
    }

    public RunState Night(RunState run, NightSpent night) => _nights.Night(run, night);
    public RunState Ended(RunState before, FightStory story, RunState after) => _burdens.Ended(before, story, after);
    public RunState Heard(RunState run, StackChange change) => _burdens.Heard(run, change);
    public RunState Opened(RunState run) => _burdens.Opened(run);
    public RunState Tidied(RunState run) => _burdens.Tidied(run);
}
