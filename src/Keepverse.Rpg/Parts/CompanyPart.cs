using Keepverse.Roster;

namespace Keepverse.Rpg;

/// <summary>The hardest fight a stack came back from.</summary>
public sealed record Narrow(int Left, int Of, string Where);

/// <summary>What a stack has lived through.</summary>
/// <param name="Name">What the player calls it.</param>
/// <param name="Captains">Names of those they felled.</param>
public sealed record Company(string? Name, int Fights, int Won, int Felled, IReadOnlyList<string> Captains, Narrow? Narrow)
{
    public static readonly Company New = new(null, 0, 0, 0, Array.Empty<string>(), null);
}

/// <summary>A stack of which nobody came back.</summary>
public sealed record LostCompany(string Species, Company Was, string Where, string? By, int Contract);

/// <param name="Of">By the id of the stack.</param>
/// <param name="Stepped">Who stepped out of a stack after the last fight.</param>
public sealed record Companies(IReadOnlyDictionary<string, Company> Of, IReadOnlyList<LostCompany> Lost, IReadOnlyList<Stepped> Stepped)
{
    public static readonly Companies None = new(new Dictionary<string, Company>(), Array.Empty<LostCompany>(), Array.Empty<Stepped>());

    public Companies With(string stack, Company? company) => this with
    {
        Of = new SortedDictionary<string, Company>(Of.Where(x => x.Key != stack).Concat(company is null ? Array.Empty<KeyValuePair<string, Company>>() : new[] { KeyValuePair.Create(stack, company) }).ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal),
    };
}

/// <param name="Who">The id they have among the people now.</param>
/// <param name="Left">How many of them came back, out of <paramref name="Of"/>.</param>
public sealed record Stepped(string Who, string Stack, string Called, int Left, int Of, string Where);

/// <param name="Called">Its own name, or that of its kind.</param>
/// <param name="Steps">If no more than so many come back from a won fight, one of them may step forward with a name; none when they are too few for it.</param>
public sealed record CompanyView(string Stack, string Species, string Called, bool Own, int Bodies, int Fights, int Won, int Felled, IReadOnlyList<string> Captains, Narrow? Narrow, int? Steps);
public sealed record LostCompanyView(string Species, string Called, bool Own, int Fights, int Won, int Felled, IReadOnlyList<string> Captains, string Where, string? By, int Contract);
/// <param name="Chance">Percent that one steps forward.</param>
public sealed record CompaniesView(int Chance, IReadOnlyList<CompanyView> Companies, IReadOnlyList<LostCompanyView> Lost, IReadOnlyList<Stepped> Stepped);

/// <summary>A stack is somebody too: it has a name if the player gives it one, and what it has done is told. When all but a few of
/// them fall and the fight is still won, one of those few may step out of the ranks as a person.</summary>
public sealed class CompanyPart : IActorPart, IGamePart
{
    public const string Name = "companies";

    readonly CompanyPart? _loaded;
    readonly GameTable? _table;
    SurvivorRules? _rules;
    int _told;

    /// <summary>To be given to the content.</summary>
    public CompanyPart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public CompanyPart(CompanyPart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    SurvivorRules R => _loaded!._rules!;
    RpgContent C => _table!.Rules.Content;

    public void Read(string file, Node n, RpgContent content)
    {
        _rules = new(n.Int("least"), n.Int("share"), n.Int("chance"));
        _told = n.Int("told");
        n.End();
    }

    static Companies Of(RunState run) => run.Kept.Of<Companies>(Name) ?? Companies.None;
    static RunState With(RunState run, Companies now) => run with { Kept = run.Kept.With(Name, now) };
    string Called(string species, Company c) => c.Name ?? C.Species[species].Name;

    public object? Knows(RpgRules rules, RunState run, string who) => Of(run).Of.GetValueOrDefault(who) is { Name: not null } c ? c : null;

    /// <summary>On the field they stand under their name.</summary>
    public IEnumerable<Fact> Tells(RpgContent content, Kept known) => known.Of<Company>(Name) is { Name: { } name } c ? new[] { new Fact(name, FormattableString.Invariant($"{c.Won} of {c.Fights} fights won"), Name) } : Array.Empty<Fact>();

    // ----- what the player sees and does

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(View(run))) };

    CompaniesView View(RunState run) => new(R.Chance, run.Stacks.Select(s => (Stack: s, Was: Of(run).Of.GetValueOrDefault(s.Id) ?? Company.New)).Select(x =>
            new CompanyView(x.Stack.Id, x.Stack.Species, Called(x.Stack.Species, x.Was), x.Was.Name is not null, x.Stack.Bodies, x.Was.Fights, x.Was.Won, x.Was.Felled, x.Was.Captains, x.Was.Narrow, R.Most(x.Stack.Bodies) is > 0 and var most ? most : null)).ToArray(),
        Of(run).Lost.Select(l => new LostCompanyView(l.Species, Called(l.Species, l.Was), l.Was.Name is not null, l.Was.Fights, l.Was.Won, l.Was.Felled, l.Was.Captains, l.Where, l.By, l.Contract)).ToArray(), Of(run).Stepped);

    sealed record Naming(string Stack, string? Name);

    public IEnumerable<Command> Commands => new[]
    {
        new Command("company.name", (run, give) => Given.As<Naming>(give) is var n ? Christen(run, n.Stack, n.Name?.Trim() ?? "") : null!) { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) },
    };

    RunStep Christen(RunState run, string stack, string name) => run.Stacks.All(s => s.Id != stack) ? RunStep.No(run, "There is no such stack.")
        : name.Length > 24 ? RunStep.No(run, "A name has 1 to 24 letters.")
        : RunStep.To(With(run, Of(run).With(stack, (Of(run).Of.GetValueOrDefault(stack) ?? Company.New) with { Name = name.Length == 0 ? null : name })));

    // ----- what happens to a stack

    public RunState Heard(RunState run, StackChange change)
    {
        var now = Of(run);
        if (now.Of.GetValueOrDefault(change.Stack) is not { } mine) return run;
        // Whoever joins others goes by what the older of the two was called.
        if (change.Kind == StackChange.Joined && change.Bodies == change.Of)
            return With(run, now.With(change.Stack, null).With(change.To!, now.Of.GetValueOrDefault(change.To!) is { } theirs && (theirs.Fights, theirs.Name is not null).CompareTo((mine.Fights, mine.Name is not null)) >= 0 ? theirs : mine));
        return change.Kind == StackChange.Left && change.Bodies == change.Of ? With(run, now.With(change.Stack, null)) : run;
    }

    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        var (now, stepped) = (Of(after) with { Stepped = Array.Empty<Stepped>() }, new List<Stepped>());
        foreach (var f in before.Live!.Fighters.Where(f => f.Side == Side.Warband && f.Build.Id is not null && !f.Build.Unique))
        {
            var (id, was) = (f.Build.Id!, now.Of.GetValueOrDefault(f.Build.Id!) ?? Company.New);
            var felled = story.Fallen.Where(x => x.Side == Side.Enemy && x.By == f.Name).ToArray();
            var captains = felled.Select(x => story.Remains.First(r => r.Actor == x.Actor)).Where(r => r.Unique).Select(r => r.Called);
            // Bodies somebody lent them are not theirs to lose.
            var (began, left) = (before.Stacks.First(s => s.Id == id).Bodies, after.Stacks.FirstOrDefault(s => s.Id == id)?.Bodies ?? 0);
            var narrow = was.Narrow is { } n && n.Left * began <= left * n.Of ? n : left > 0 && left < began ? new Narrow(left, began, story.Fight.Title) : was.Narrow;
            var company = new Company(was.Name, was.Fights + 1, was.Won + (story.Won ? 1 : 0), was.Felled + felled.Length, was.Captains.Concat(captains).ToArray(), narrow);
            now = now.With(id, left > 0 ? company : null);
            if (left == 0)
            {
                // A stack nobody knew is not missed by name.
                if (f.Fell && (company.Name is not null || company.Fights >= _loaded!._told))
                    now = now with { Lost = now.Lost.Append(new(f.Build.Species, company, story.Fight.Title, story.Fallen.LastOrDefault(x => x.Actor == f.Name)?.By is { } by ? story.Remains.FirstOrDefault(r => r.Actor == by)?.Called : null, before.Contract)).ToArray() };
                continue;
            }
            if (!story.Won || !R.May(began, left) || !before.Draw("survivor", id).Chance(R.Chance)) continue;
            if (_table!.Names(after, f.Build.Species, FormattableString.Invariant($"the {(left == 1 ? "last" : $"last {left}")} of {Called(f.Build.Species, company)}, {story.Fight.Title}")) is not { } named) continue;
            // What the ranks went through, they went through too.
            named = named.With(named.People[^1].Id, p => p with { Kept = p.Kept.With(RenownPart.Name, new Renown(company.Fights, company.Won, 0, 0, new[] { new Memory(Memory.Last, null, story.Fight.Title, before.Contract) })) });
            stepped.Add(new(named.People[^1].Id, id, Called(f.Build.Species, company), left, began, story.Fight.Title));
            // They leave the ranks; when it was the last one, the stack is no more.
            after = _table.Tell(named with { Stacks = named.Stacks.Select(s => s.Id == id ? s with { Bodies = s.Bodies - 1 } : s).Where(s => s.Bodies > 0).ToArray() }, new StackChange(StackChange.Left, id, null, 1, left));
            if (left == 1) now = now.With(id, null);
        }
        return With(after, now with { Stepped = stepped });
    }
}
