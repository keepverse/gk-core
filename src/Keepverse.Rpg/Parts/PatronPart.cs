using Keepverse.Actor;
using Keepverse.Roster;

namespace Keepverse.Rpg;

/// <param name="Who">None while nobody is.</param>
/// <param name="Changed">How often the player has named one; the first costs nothing.</param>
public sealed record PatronState(string? Who, int Changed);

/// <summary>What a patron lends the hero in one fight.</summary>
/// <param name="Tag">What they strike with: the hero's hits of that kind grow, and hits of that kind hurt less.</param>
/// <param name="Power">Percent.</param>
public sealed record Blessing(string Tag, decimal Power, decimal Guard);

/// <param name="Price">Souls for naming somebody now.</param>
/// <param name="Lends">What each of those who rest would lend.</param>
public sealed record PatronView(string? Who, int Price, IReadOnlyList<LendView> Lends);
/// <param name="Tag">The element as its id.</param>
public sealed record LendView(string Who, string Name, string Tag, Word Element, decimal Power, decimal Guard);

/// <summary>Somebody who stays in camp and stands behind the hero from there. It is what those can do who are too wounded to march,
/// or too dear to lose.</summary>
public sealed class PatronPart : IActorPart, IGamePart
{
    public const string Name = "patron";

    readonly PatronPart? _loaded;
    readonly GameTable? _table;
    IReadOnlyDictionary<Rung, int> _base = new Dictionary<Rung, int>();
    int _perLevel, _price, _guard;

    /// <summary>To be given to the content.</summary>
    public PatronPart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public PatronPart(PatronPart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };

    public void Read(string file, Node n, RpgContent content)
    {
        _base = n.Map("rarity", (c, k) => c.Int(k)).ToDictionary(x => Enum.Parse<Rung>(x.Key, ignoreCase: true), x => x.Value);
        (_perLevel, _price, _guard) = (n.Int("perLevel"), n.Int("price"), n.Int("guard"));
        n.End();
    }

    // ----- what it gives to the hero

    static PatronState Of(RunState run) => run.Kept.Of<PatronState>(Name) ?? new(null, 0);

    Blessing Lent(RpgContent c, Person p) => c.Species[p.Species] is var s && (_base[s.Rarity] + _perLevel * p.Level(c)) / 10m is var power ? new(s.Blow.Tags[0], power, power * _guard / 100) : null!;

    public object? Knows(RpgRules rules, RunState run, string who) => who == RunState.HeroId && Of(run).Who is { } patron && run.Find(patron) is { } p ? Lent(rules.Content, p) : null;

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Stands();

    sealed class Stands : IContributor<Subject>
    {
        public string Id => Name;
        public Contributed From(Subject s)
        {
            if (s.Build.Known.Of<Blessing>(Name) is not { } b) return Contributed.Nothing("nobody stands behind them");
            Contribution Of(string channel, Op op, decimal percent) => new(RuleSource.Patron, new Gift.Number(channel, op, (double)percent, TagSet.Of(b.Tag)), Need.None);
            return Contributed.Of(new[] { Of("damage", Op.Increased, b.Power), Of("taken", Op.More, -b.Guard) }, "");
        }
    }

    // ----- what the player sees and does

    int Price(PatronState state) => state.Changed == 0 ? 0 : _loaded!._price;

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(View(run))) };

    PatronView View(RunState run) => new(Of(run).Who, Price(Of(run)), run.People.Where(p => p.Legion is not null && p.Id != RunState.HeroId).Select(p =>
        _loaded!.Lent(_table!.Rules.Content, p) is var b ? new LendView(p.Id, p.Name, b.Tag, _table.Rules.Content.WordOf(b.Tag) ?? new(b.Tag, ""), b.Power, b.Guard) : null!).ToArray());

    public IEnumerable<Command> Commands => new[]
    {
        new Command("patron.name", (run, give) => Names(run, Given.Text(give, "who"))) { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) },
        new Command("patron.free", (run, _) => run.Battle is not null ? RunStep.No(run, "Finish the battle first.") : Of(run) is { Who: not null } state ? RunStep.To(run with { Kept = run.Kept.With(Name, state with { Who = null }) }) : RunStep.No(run, "Nobody stands behind you."))
        { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) },
    };

    RunStep Names(RunState run, string who)
    {
        var (state, price) = (Of(run), Price(Of(run)));
        if (run.Battle is not null) return RunStep.No(run, "Finish the battle first.");
        if (run.Find(who) is not { } p || who == RunState.HeroId) return RunStep.No(run, "There is nobody of that name who could.");
        if (p.Legion is null) return RunStep.No(run, $"{p.Name} marches. A patron stays in camp.");
        if (state.Who == who) return RunStep.No(run, $"{p.Name} stands behind you already.");
        if (_table!.Objects(run, who) is { } unwilling) return RunStep.No(run, unwilling);
        return Purse.Short(run, price) is { } poor ? RunStep.No(run, poor) : RunStep.To(Purse.Pays(run with { Kept = run.Kept.With(Name, new PatronState(who, state.Changed + 1)) }, price));
    }

    public string? Keeps(RunState run, string who) => Of(run).Who == who ? $"{run.Find(who)!.Name} stands behind you. Name another patron first." : null;

    /// <summary>A patron is asked to march like anyone else, and says no as long as they are one.</summary>
    public string? Objects(RunState run, string who) => Of(run).Who == who ? $"{run.Find(who)!.Name} stands behind you, and stays in camp for as long as they do." : null;
}
