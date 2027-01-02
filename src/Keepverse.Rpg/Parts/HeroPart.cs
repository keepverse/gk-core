using System.Text.Json;

namespace Keepverse.Rpg;

/// <summary>The hero: made, grown, dressed, and at rest in camp.</summary>
internal sealed class HeroPart : IGamePart
{
    readonly RpgContent _content;
    readonly Run _run;
    readonly CampPages _pages;
    readonly Func<ulong> _newSeed;
    readonly GameTable _table;

    public HeroPart(RpgContent content, Run run, CampPages pages, Func<ulong> newSeed, GameTable table) => (_content, _run, _pages, _newSeed, _table) = (content, run, pages, newSeed, table);

    public string Id => "hero";

    public IEnumerable<Page> Pages => new Page[]
    {
        new("creation", _ => new(_pages.Creation()), Begins: true),
        new("camp", run => new(_pages.Camp(run, _table.Warnings(run), _table.Web(run)))),
        new("hero", run => new(_pages.Hero(run))) { Of = (run, who) => Somebody(run, who, () => _pages.Hero(run, who)) },
        new("tree", run => new(_pages.Tree(run))) { Of = (run, who) => Somebody(run, who, () => _pages.Tree(run, who)) },
    };

    static GameAnswer Somebody(RunState run, string who, Func<object> page) => run.Find(who) is null ? new(null, "There is nobody of that name.") : new(page());

    /// <summary>Whom a command is for: the hero, when it does not say.</summary>
    static string Who(JsonElement give) => give.ValueKind == JsonValueKind.Object && give.TryGetProperty("who", out var who) && who.ValueKind == JsonValueKind.String ? who.GetString()! : RunState.HeroId;

    /// <summary>How many at once: one, when it does not say.</summary>
    static int Many(JsonElement give) => give.TryGetProperty("by", out var by) && by.TryGetInt32(out var n) ? n : 1;

    sealed record Carried(IReadOnlyList<string> Skills);

    public IEnumerable<Command> Commands => new[]
    {
        new("hero.create", (_, give) => Given.As<HeroDraft>(give) is var d ? _run.Create(_newSeed(), d.Name, d.Species, d.Weapon, StackOf(d), d.Attributes) : throw new JsonException(), Begins: true) { Foresees = Draft },
        new Command("save.open", (run, _) => RunStep.To(run)) { Ever = true },
        Grows("gear.wear", (run, give) => _run.Wear(run, Given.Text(give, "item"), Who(give))),
        Grows("gear.remove", (run, give) => Enum.TryParse<GearSlot>(Given.Text(give, "slot"), out var slot) ? _run.Remove(run, slot, Who(give)) : RunStep.No(run, "There is no such slot.")),
        Grows("skills.carry", (run, give) => _run.Carry(run, Given.As<Carried>(give).Skills ?? Array.Empty<string>(), Who(give))),
        new Command("school.teach", (run, give) => _run.Teach(run, Who(give))),
        new Command("school.end", (run, _) => _run.Teach(run, null)),
        Grows("attribute.raise", (run, give) => _run.Raise(run, Given.Text(give, "attribute"), Who(give), Many(give))),
        Grows("attribute.spend", (run, give) => _run.Spend(run, Given.Text(give, "way"), Who(give))),
        Grows("attribute.reset", (run, give) => _run.ResetAttributes(run, Who(give))) with { Shows = null },
        Climbs("tree.open", (run, give) => _run.OpenNode(run, Given.Text(give, "node"), Who(give))) with { Foresees = NodeAlone },
        Climbs("tree.reset", (run, give) => _run.ResetNodes(run, Who(give))),
    };

    Command Grows(string id, Func<RunState, JsonElement, RunStep> what) => new(id, what) { Returns = (step, give) => _pages.Hero(step.Run, Who(give)), Shows = (before, step, give) => _pages.Changes(before, step.Run, Who(give)) };
    Command Climbs(string id, Func<RunState, JsonElement, RunStep> what) => new(id, what) { Returns = (step, give) => _pages.Tree(step.Run, Who(give)) };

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
        var who = Who(give);
        if (run.Find(who) is not { } p || _content.Nodes.Find(Given.Text(give, "node")) is not { } node || p.Nodes.Contains(node.Id)) return null;
        var scores = p.Scores.ToDictionary(s => s.Key, s => Math.Max(s.Value, (int)Math.Ceiling(node.Need.Scores.GetValueOrDefault(s.Key))), StringComparer.Ordinal);
        var ready = run.With(who, x => x with { Scores = scores });
        return new(_pages.Changes(ready, ready.With(who, x => x with { Nodes = p.Nodes.Append(node.Id).ToArray() }), who));
    }
}
