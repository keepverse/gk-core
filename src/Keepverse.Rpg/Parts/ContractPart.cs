using System.Text.Json;

namespace Keepverse.Rpg;

/// <summary>The board of contracts, and what a won one puts on the table.</summary>
internal sealed class ContractPart : IGamePart
{
    readonly Run _run;
    readonly CampPages _pages;

    readonly GameTable _table;

    public ContractPart(Run run, CampPages pages, GameTable table) => (_run, _pages, _table) = (run, pages, table);

    public string Id => Offer.Maker;

    public IEnumerable<Page> Pages => new Page[]
    {
        new("contracts", run => new(_pages.Contracts(run, _table.Takes))),
        new("drop", run => run.Spoils is null ? new(null, "There is nothing to take.") : new(_pages.Drop(run))),
    };

    public IEnumerable<Command> Commands => new[]
    {
        new Command("camp.rest", (run, _) => _run.Rest(run) is { Refusal: null } step ? RunStep.To(_table.Days(step.Run, NightSpent.Camp)) : _run.Rest(run)),
        // What the days there and back take is known; what comes of the fight is not.
        new("contract.take", (run, give) => _run.Take(run, Given.Text(give, "contract"))) { Expects = (run, _) => _table.Foreseen(run, NightSpent.Contract) },
        new Command("drop.take", (run, give) => _run.TakeDrop(run, Given.Text(give, "item"))) { Foresees = Worn },
    };

    public RunStep Settle(RunState run) => _run.Leave(run);

    GameAnswer Worn(RunState run, JsonElement give)
    {
        var id = Given.Text(give, "item");
        return run.Spoils?.Items.FirstOrDefault(i => i.Id == id) is { } item ? new(_pages.Changes(run, run.With(RunState.HeroId, p => p with { Worn = p.WornWith(_pages.Content, item) }))) : new(null, "That item is not on offer.");
    }
}
