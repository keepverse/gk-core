using Keepverse.Actor;
using Keepverse.Roster;

namespace Keepverse.Rpg;

/// <param name="Bought">Places beyond those there are from the start.</param>
public sealed record PactState(int Bought);

/// <param name="Loyalty">Out of <paramref name="Most"/>.</param>
/// <param name="Gifts">What the rank gives them.</param>
/// <param name="Next">The rank after this one, and the loyalty it begins at.</param>
/// <param name="Refuses">They will not march.</param>
/// <param name="Price">Souls for a ritual in their honour, and what it brings.</param>
public sealed record PactView(string Who, string Name, bool Bound, int Loyalty, int Most, string? Rank, IReadOnlyList<GiftView> Gifts, string? Next, int? NextAt, Word Temper, bool Refuses, int Price, int Brings);
/// <param name="Price">Souls for one place more.</param>
/// <param name="Ranks">Every rank and the loyalty it begins at, the lowest first.</param>
public sealed record PactsView(Meter Places, int Price, int Won, int Lost, IReadOnlyList<RankView> Ranks, IReadOnlyList<PactView> People)
{
    /// <summary>What those who are dead felt in the end.</summary>
    public IReadOnlyList<PactView> Dead { get; init; } = Array.Empty<PactView>();
}
public sealed record RankView(string Name, int From);

/// <summary>What somebody with a name feels for whom they serve. A pact takes a place, grows with every fight they march in, and
/// whoever lost too many of them will not march any more.</summary>
public sealed class PactPart : IActorPart, IGamePart
{
    public const string Name = "pacts";

    readonly PactPart? _loaded;
    readonly GameTable? _table;
    PactRules? _rules;
    IReadOnlyDictionary<string, IReadOnlyList<Contribution>> _gives = new Dictionary<string, IReadOnlyList<Contribution>>();
    IReadOnlyDictionary<Rung, int> _rituals = new Dictionary<Rung, int>();

    /// <summary>To be given to the content.</summary>
    public PactPart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public PactPart(PactPart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    PactRules R => _loaded?.R ?? _rules ?? throw new InvalidOperationException("pacts.json was not read");
    RpgContent C => _table!.Rules.Content;

    public void Read(string file, Node n, RpgContent content)
    {
        var gives = new Dictionary<string, IReadOnlyList<Contribution>>();
        var ranks = n.Children("ranks").Select(r =>
        {
            var rank = new PactRank(r.Text("id"), r.Text("name"), r.Int("from"));
            gives[rank.Id] = r.Children("gifts").Select(g => { var gift = GiftSpec.Read(g, $"{file}/{rank.Id}", content.Tuning).From(RuleSource.Pact, content.Tuning); g.End(); return gift; }).ToArray();
            r.End();
            return rank;
        }).ToArray();
        var tempers = n.Children("tempers").Select(t => { var temper = new Temper(t.Text("id"), t.Text("name"), t.Text("text"), t.Int("gain"), t.Int("decay"), t.Int("upkeep")); t.End(); return temper; }).ToArray();
        _rules = new(n.Int("most"), n.Int("begins"), n.Int("refuses"), n.Int("won"), n.Int("lost"), n.Int("ritual"), n.Int("hungry"), n.Int("places"), n.Int("placePrice"), ranks, tempers);
        _gives = gives;
        _rituals = n.Map("rituals", (c, k) => c.Int(k)).ToDictionary(x => Enum.Parse<Rung>(x.Key, ignoreCase: true), x => x.Value);
        n.End();
    }

    // ----- what it gives to an actor

    public object? Knows(RpgRules rules, RunState run, string who) => run.Find(who)?.Kept.Of<Pact>(Name);

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Trust(this);

    sealed class Trust : IContributor<Subject>
    {
        readonly PactPart _part;
        public Trust(PactPart part) => _part = part;
        public string Id => Name;
        public Contributed From(Subject s) => s.Build.Known.Of<Pact>(Name) is { } pact && Pacts.RankOf(_part.R, pact) is { } rank && _part._gives[rank.Id] is { Count: > 0 } gives ? Contributed.Of(gives, "") : Contributed.Nothing("no pact has grown yet");
    }

    // ----- what the player sees

    static PactState Of(RunState run) => run.Kept.Of<PactState>(Name) ?? new(0);
    static Pact? Of(Person p) => p.Kept.Of<Pact>(Name);

    /// <summary>It comes with them from the seed, so nobody needs to remember it.</summary>
    Temper TemperOf(RunState run, string who) => RandomStream.Of(run.Seed, "temper/" + who).Pick(R.Tempers);

    int Price(Person p) => _loaded!._rituals[C.Species[p.Species].Rarity];
    int Places(RunState run) => R.Places + Of(run).Bought;
    static int Kept(RunState run) => run.People.Count(p => Of(p) is { Bound: true });

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(View(run))) };

    PactsView View(RunState run) => new(new(Kept(run), Places(run)), Pacts.PriceOfPlace(R, Of(run).Bought), R.Won, R.Lost, R.Ranks.Select(r => new RankView(r.Name, r.From)).ToArray(), Seen(run, run.People)) { Dead = Seen(run, run.Dead) };

    PactView[] Seen(RunState run, IEnumerable<Person> people) => people.Where(p => p.Id != RunState.HeroId).Select(p =>
    {
        var (pact, temper) = (Of(p) ?? new Pact(R.Begins, false), TemperOf(run, p.Id));
        var (rank, next) = (Pacts.RankOf(R, pact), Pacts.Next(R, pact));
        return new PactView(p.Id, p.Name, pact.Bound, pact.Loyalty, R.Most, rank?.Name, rank is null ? Array.Empty<GiftView>() : _loaded!._gives[rank.Id].Select(g => GiftText.Of(C, g)).ToArray(),
            next?.Name, next?.From, new(temper.Name, temper.Text), Pacts.Refuses(R, pact), Price(p), Pacts.Honoured(R, pact, temper).Loyalty - pact.Loyalty);
    }).ToArray();

    // ----- what the player does

    public IEnumerable<Command> Commands => new[]
    {
        Changes("pact.bind", (run, p) => Of(p) is { Bound: true } ? No(run, $"{p.Name} serves you already.") : Kept(run) >= Places(run) ? No(run, $"You keep {Places(run)} pacts, and can keep no more.") : Done(Now(run, p, (Of(p) ?? new(R.Begins, false)) with { Bound = true }))),
        Changes("pact.release", (run, p) => Of(p) is not { Bound: true } pact ? No(run, $"No pact binds {p.Name}.") : p.Legion is null ? No(run, $"{p.Name} marches. Send them to camp first.") : Done(Now(run, p, pact with { Bound = false }))),
        Changes("pact.ritual", (run, p) => Of(p) is not { Bound: true } pact ? No(run, $"No pact binds {p.Name}.") : pact.Loyalty >= R.Begins ? No(run, $"{p.Name} holds nothing against you. More trust is only won by marching together.")
            : Purse.Short(run, Price(p)) is { } poor ? No(run, poor) : Done(Purse.Pays(Now(run, p, Pacts.Honoured(R, pact, TemperOf(run, p.Id))), Price(p)))),
        new Command("pact.place", (run, _) => Pacts.PriceOfPlace(R, Of(run).Bought) is var price && Fighting(run) is { } why ? No(run, why) : Purse.Short(run, price) is { } poor ? No(run, poor)
            : Done(Purse.Pays(run with { Kept = run.Kept.With(Name, new PactState(Of(run).Bought + 1)) }, price))) { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) },
    };

    Command Changes(string id, Func<RunState, Person, RunStep> what) => new(id, (run, give) =>
        Fighting(run) is { } why ? No(run, why) : run.Find(Given.Text(give, "who")) is not { } p ? No(run, "There is nobody of that name.") : p.Id == RunState.HeroId ? No(run, "The hero serves nobody.") : what(run, p))
    { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) };

    static RunStep Done(RunState run) => RunStep.To(run);
    static RunStep No(RunState run, string why) => RunStep.No(run, why);
    static string? Fighting(RunState run) => run.Battle is null ? null : "Finish the battle first.";
    static RunState Now(RunState run, Person p, Pact pact) => run.With(p.Id, x => x with { Kept = x.Kept.With(Name, pact) });

    // ----- what happens to them

    /// <summary>Whoever comes serves at once, as long as there is a place for one more.</summary>
    public RunState Joined(RunState run, string who) => run.Find(who) is { } p && who != RunState.HeroId && Of(p) is null ? Now(run, p, new(R.Begins, Kept(run) < Places(run))) : run;

    public RunState Opened(RunState run) => run.People.Aggregate(run, (now, p) => Joined(now, p.Id));

    public string? Objects(RunState run, string who) => run.Find(who) is not { } p || who == RunState.HeroId ? null
        : Of(p) is not { Bound: true } pact ? $"No pact binds {p.Name}." : Pacts.Refuses(R, pact) ? $"{p.Name} has lost faith in you and will not march." : null;

    public RunState Starved(RunState run, string who) => run.Find(who) is { } p && Of(p) is { Bound: true } pact ? Now(run, p, Pacts.Starved(R, pact, TemperOf(run, who))) : run;

    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        foreach (var who in before.Live!.Fighters.Select(f => f.Build.Id).OfType<string>())
        {
            if (after.Find(who) is not { } p || Of(p) is not { } was) continue;
            var pact = Pacts.Fought(R, was, TemperOf(after, who), story.Won);
            after = Now(after, p, pact);
            if (Pacts.Refuses(R, pact)) after = after.With(who, x => x with { Legion = Person.Resting });
        }
        return after;
    }
}
