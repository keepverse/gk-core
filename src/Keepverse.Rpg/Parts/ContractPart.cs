using System.Text.Json;

namespace Keepverse.Rpg;

/// <summary>The board of contracts, and what a won one puts on the table.</summary>
internal sealed class ContractPart : IGamePart
{
    readonly Run _run;
    readonly CampPages _pages;

    readonly Func<RunState, RunState> _rested;

    /// <param name="rested">Lets every part know that time went by in camp.</param>
    public ContractPart(Run run, CampPages pages, Func<RunState, RunState> rested) => (_run, _pages, _rested) = (run, pages, rested);

    public string Id => Offer.Maker;

    public IEnumerable<Page> Pages => new Page[]
    {
        new("contracts", run => new(_pages.Contracts(run))),
        new("drop", run => run.Spoils is null ? new(null, "There is nothing to take.") : new(_pages.Drop(run))),
    };

    public IEnumerable<Command> Commands => new[]
    {
        new Command("camp.rest", (run, _) => _run.Rest(run) is { Refusal: null } step ? RunStep.To(_rested(step.Run)) : _run.Rest(run)),
        new("contract.take", (run, give) => _run.Take(run, Given.Text(give, "contract"))),
        new Command("drop.take", (run, give) => _run.TakeDrop(run, Given.Text(give, "item"))) { Foresees = Worn },
    };

    public RunStep Settle(RunState run) => _run.Leave(run);

    GameAnswer Worn(RunState run, JsonElement give)
    {
        var id = Given.Text(give, "item");
        return run.Spoils?.Items.FirstOrDefault(i => i.Id == id) is { } item ? new(_pages.Changes(run, run.With(RunState.HeroId, p => p with { Worn = p.WornWith(_pages.Content, item) }))) : new(null, "That item is not on offer.");
    }
}
