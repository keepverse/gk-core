using System.Text.Json;

namespace Keepverse.Rpg;

/// <summary>A whole way of being somebody, kept under a name: where the points lie, which nodes are open, which skills come along and what
/// is worn. Putting it on costs what doing it by hand would.</summary>
public sealed record SavedBuild(string Name, string Who, IReadOnlyDictionary<string, int> Scores, IReadOnlyList<string> Nodes, IReadOnlyList<string>? Carries, IReadOnlyList<string> Worn);

public sealed record SavedBuilds(IReadOnlyList<SavedBuild> All);

/// <param name="Worn">They are this way now.</param>
/// <param name="Price">Souls it costs to become so, when points have to be taken back first.</param>
/// <param name="Why">Why it cannot be put on.</param>
public sealed record SavedBuildView(string Name, string Who, IReadOnlyDictionary<string, int> Scores, IReadOnlyList<Word> Nodes, IReadOnlyList<Word> Skills, bool Worn, int Price, string? Why);

/// <summary>Builds kept by name, for anybody of the player's people.</summary>
public sealed class BuildsPart : IGamePart
{
    public const string Name = "builds";

    readonly GameTable _table;
    readonly Run _run;

    public BuildsPart(GameTable table) => (_table, _run) = (table, new Run(table.Rules));

    public string Id => Name;

    RpgContent C => _table.Rules.Content;

    sealed record Asked(string Name, string? Who);

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(Of(run).Select(b => View(run, b)).ToArray())) };

    public IEnumerable<Command> Commands => new[]
    {
        new Command("build.keep", (run, give) => Keep(run, Given.As<Asked>(give))) { Gives = Shown },
        new Command("build.wear", (run, give) => Find(run, Given.As<Asked>(give)) is { } b ? PutOn(run, b) : Nothing(run)) { Gives = Shown },
        new Command("build.drop", (run, give) => Find(run, Given.As<Asked>(give)) is { } b ? RunStep.To(With(run, Of(run).Where(x => x != b))) : Nothing(run)) { Gives = Shown },
    };

    object? Shown(RunStep step) => Of(step.Run).Select(b => View(step.Run, b)).ToArray();

    static RunStep Nothing(RunState run) => RunStep.No(run, "No build of that name is kept.");
    static IReadOnlyList<SavedBuild> Of(RunState run) => run.Kept.Of<SavedBuilds>(Name)?.All ?? Array.Empty<SavedBuild>();
    static RunState With(RunState run, IEnumerable<SavedBuild> all) => run with { Kept = run.Kept.With(Name, new SavedBuilds(all.ToArray())) };
    static SavedBuild? Find(RunState run, Asked a) => Of(run).FirstOrDefault(b => b.Name == a.Name && b.Who == (a.Who ?? RunState.HeroId));

    RunStep Keep(RunState run, Asked a)
    {
        var who = a.Who ?? RunState.HeroId;
        if (run.Find(who) is not { } p) return RunStep.No(run, "There is nobody of that name.");
        if (string.IsNullOrWhiteSpace(a.Name) || a.Name.Trim().Length > 24) return RunStep.No(run, "A name has 1 to 24 letters.");
        var others = Of(run).Where(b => b.Name != a.Name.Trim() || b.Who != who).ToArray();
        if (others.Count(b => b.Who == who) >= C.Tuning.SavedBuilds) return RunStep.No(run, $"{p.Name} can keep {C.Tuning.SavedBuilds} builds.");
        return RunStep.To(With(run, others.Append(new(a.Name.Trim(), who, p.Scores, p.Nodes, p.Carries, p.Worn.Select(i => i.Id).ToArray()))));
    }

    /// <summary>Every step is the command a player would give. The first that is refused stops it, and nothing was done.</summary>
    RunStep PutOn(RunState run, SavedBuild b)
    {
        if (run.Find(b.Who) is not { } p) return RunStep.No(run, "They are not with you any more.");
        var steps = new List<Func<RunState, RunStep>>();
        if (b.Scores.Any(s => p.Scores.GetValueOrDefault(s.Key) > s.Value)) steps.Add(r => _run.ResetAttributes(r, b.Who));
        foreach (var (score, value) in b.Scores) steps.Add(r => value - r.Find(b.Who)!.Scores.GetValueOrDefault(score) is var more and > 0 ? _run.Raise(r, score, b.Who, more) : RunStep.To(r));
        foreach (var node in b.Nodes) steps.Add(r => r.Find(b.Who)!.Nodes.Contains(node) ? RunStep.To(r) : _run.OpenNode(r, node, b.Who));
        // What was sold, fed or given to somebody else since is simply not there.
        foreach (var item in b.Worn) steps.Add(r => r.Bag.Any(i => i.Id == item) ? _run.Wear(r, item, b.Who) : RunStep.To(r));
        if (b.Carries is { } skills) steps.Add(r => r.Find(b.Who)!.Carries?.SequenceEqual(skills) == true ? RunStep.To(r) : _run.Carry(r, skills, b.Who));
        var now = run;
        foreach (var step in steps)
        {
            var next = step(now);
            if (next.Refusal is { } why) return RunStep.No(run, why);
            now = next.Run;
        }
        return RunStep.To(now);
    }

    SavedBuildView View(RunState run, SavedBuild b)
    {
        var (p, step) = (run.Find(b.Who), PutOn(run, b));
        Word[] Words(IEnumerable<string> ids) => ids.Select(id => C.WordOf(id)).OfType<Word>().ToArray();
        return new(b.Name, b.Who, b.Scores, Words(b.Nodes), Words(b.Carries ?? Array.Empty<string>()), step.Refusal is null && ReferenceEquals(step.Run, run),
            p is not null && b.Scores.Any(s => p.Scores.GetValueOrDefault(s.Key) > s.Value) ? Run.PriceOfAgain(C, p) : 0, step.Refusal);
    }
}
