using System.Text.Json;

namespace Keepverse.Rpg;

/// <summary>The hero: made, grown, dressed, and at rest in camp.</summary>
internal sealed class HeroPart : IGamePart
{
    readonly RpgContent _content;
    readonly Run _run;
    readonly CampPages _pages;
    readonly Func<ulong> _newSeed;

    public HeroPart(RpgContent content, Run run, CampPages pages, Func<ulong> newSeed) => (_content, _run, _pages, _newSeed) = (content, run, pages, newSeed);

    public string Id => "hero";

    public IEnumerable<Page> Pages => new Page[]
    {
        new("creation", _ => new(_pages.Creation()), Begins: true),
        new("camp", run => new(_pages.Camp(run))),
        new("hero", run => new(_pages.Hero(run))),
        new("tree", run => new(_pages.Tree(run))),
    };

    public IEnumerable<Command> Commands => new[]
    {
        new("hero.create", (_, give) => Given.As<HeroDraft>(give) is var d ? _run.Create(_newSeed(), d.Name, d.Species, d.Weapon, StackOf(d), d.Attributes) : throw new JsonException(), Begins: true) { Foresees = Draft },
        new("save.open", (run, _) => RunStep.To(run)),
        Grows("gear.wear", (run, give) => _run.Wear(run, Given.Text(give, "item"))),
        Grows("gear.remove", (run, give) => Enum.TryParse<GearSlot>(Given.Text(give, "slot"), out var slot) ? _run.Remove(run, slot) : RunStep.No(run, "There is no such slot.")),
        Grows("attribute.raise", (run, give) => _run.Raise(run, Given.Text(give, "attribute"))),
        new("attribute.reset", (run, _) => _run.ResetAttributes(run)) { Gives = step => _pages.Hero(step.Run) },
        new("tree.open", (run, give) => _run.OpenNode(run, Given.Text(give, "node"))) { Gives = step => _pages.Tree(step.Run), Foresees = NodeAlone },
        new("tree.reset", (run, _) => _run.ResetNodes(run)) { Gives = step => _pages.Tree(step.Run) },
    };

    Command Grows(string id, Func<RunState, JsonElement, RunStep> what) => new(id, what) { Gives = step => _pages.Hero(step.Run), Shows = (before, step, _) => _pages.Changes(before, step.Run) };

    string StackOf(HeroDraft d) => d.Stack ?? _content.Tuning.StartStacks[0];

    /// <summary>The numbers of a hero who is not finished yet.</summary>
    GameAnswer Draft(RunState _, JsonElement give)
    {
        var d = Given.As<HeroDraft>(give);
        var name = string.IsNullOrWhiteSpace(d.Name) ? "?" : d.Name;
        return _run.RefuseDraft(name, d.Species, d.Weapon, StackOf(d), d.Attributes) is { } why ? new(null, why)
            : new(_pages.Sheet(_run.Draft(0, name, d.Species, d.Weapon, StackOf(d), d.Attributes)).Numbers);
    }

    /// <summary>What a node does for this hero, also while it is out of reach: a plan needs to see past the next step.
    /// A need not met yet counts as met on both sides, so only the node shows.</summary>
    GameAnswer? NodeAlone(RunState run, JsonElement give)
    {
        if (_content.Nodes.Find(Given.Text(give, "node")) is not { } node || run.Nodes.Contains(node.Id)) return null;
        var scores = run.Scores.ToDictionary(s => s.Key, s => Math.Max(s.Value, (int)Math.Ceiling(node.Need.Scores.GetValueOrDefault(s.Key))), StringComparer.Ordinal);
        var ready = run with { Scores = scores };
        return new(_pages.Changes(ready, ready with { Nodes = run.Nodes.Append(node.Id).ToArray() }));
    }
}
