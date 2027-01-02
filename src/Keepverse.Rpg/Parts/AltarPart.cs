using System.Text.Json;
using Keepverse.Roster;

namespace Keepverse.Rpg;

/// <summary>What calling costs in one rite.</summary>
/// <param name="Leans">How many times likelier a kind of the rite's element is among its rung; 1 for a rite that leans to none.</param>
public sealed record Rite(string Id, string Name, string Text, int One, int Ten, int Leans);

/// <summary>What the pack says of the altar, in altar.json.</summary>
/// <param name="SoulsPerCost">Souls of one fallen body for each point of its species' cost; also what its leadership is counted in.</param>
/// <param name="BodyPrice">How many times its own souls a body costs to call.</param>
/// <param name="PromotePrice">How many times its own souls it costs to make somebody of a body.</param>
/// <param name="First">The first who ever answers is of this rung at least.</param>
/// <param name="FirstShare">Percent of its price the very first call asks for, so that it comes while a tale is young.</param>
/// <param name="Turns">After so many contracts the leaning rite turns to the next element.</param>
/// <param name="Shining">One in so many is shining.</param>
/// <param name="Called">What each rung is called.</param>
public sealed record AltarTuning(CallingRates Rates, IReadOnlyList<Rite> Rites, int SoulsPerCost, int BodyPrice, int PromotePrice, Rung First, int FirstShare, int Turns, int Shining, IReadOnlyDictionary<Rung, int> Traits, IReadOnlyDictionary<Rung, string> Called,
    IReadOnlyList<string> Names, IReadOnlyList<string> Bynames);

/// <param name="Called">How many calls there ever were; each has its own dice.</param>
/// <param name="Known">Kinds whose souls were taken, in saves from before the purse knew them.</param>
/// <param name="Last">Whose souls the last fight gave.</param>
public sealed record AltarState(Waited Waited, int Called, IReadOnlyList<string> Known, IReadOnlyList<Taken> Last)
{
    public static readonly AltarState None = new(Waited.None, 0, Array.Empty<string>(), Array.Empty<Taken>());
}

/// <summary>Souls of one kind, and how many fell for them.</summary>
public sealed record Taken(string Species, int Bodies, int Souls)
{
    /// <summary>Those of them who had a name.</summary>
    public IReadOnlyList<string> Called { get; init; } = Array.Empty<string>();
}
public sealed record TakenView(string Kind, string Name, int Bodies, int Souls, IReadOnlyList<string> Called);

/// <param name="Leans">So many times likelier is a kind of that element among its rung.</param>
/// <param name="Toward">The kinds of that element.</param>
public sealed record RiteView(string Id, string Name, string Text, int One, int Ten, string? Element, int? Turns, int Leans, IReadOnlyList<string> Toward);
/// <param name="Name">As the world calls it.</param>
/// <param name="Each">Percent of a call in a long row, with the sure calls counted in.</param>
/// <param name="SureIn">So many calls from now one this rare or rarer has come for sure.</param>
public sealed record RungView(string Id, string Name, decimal Each, int? SureIn, IReadOnlyList<KindView> Kinds);
public sealed record KindView(string Kind, string Name, string Text);
public sealed record BodyOffer(string Kind, string Name, int Tier, int Price, int Have);
public sealed record PersonView(string Id, string Kind, string Name, int Level, bool Marches, string? Rarity, bool Shining, bool Locked, string? From, IReadOnlyList<Word> Traits, int Points, int Nodes, OutfitView? Worn);
/// <param name="Last">Whose souls the last fight gave.</param>
/// <param name="Board">The souls of everybody who waits in a contract, by its id.</param>
/// <param name="First">Nobody was ever called: whoever answers first is of this rung at least.</param>
public sealed record AltarView(int Souls, string? First, IReadOnlyList<TakenView> Last, IReadOnlyList<RiteView> Rites, IReadOnlyList<RungView> Rungs, IReadOnlyList<BodyOffer> Bodies, IReadOnlyList<BodyOffer> Promotions, IReadOnlyDictionary<string, int> Board);
/// <summary>Who came, in the order they came.</summary>
public sealed record CalledView(IReadOnlyList<PersonView> Came, AltarView Altar);

/// <summary>The altar: the souls of the fallen call people with a name, and bodies of any kind whose souls were taken. Nothing
/// comes from nowhere.</summary>
public sealed class AltarPart : IActorPart, IGamePart
{
    public const string Name = "altar";

    readonly AltarPart? _loaded;
    readonly GameTable? _table;
    AltarTuning? _tuning;
    IReadOnlyDictionary<Rung, decimal>? _longRun;

    /// <summary>To be given to the content.</summary>
    public AltarPart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public AltarPart(AltarPart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    AltarTuning T => _loaded?.T ?? _tuning ?? throw new InvalidOperationException("altar.json was not read");
    RpgContent C => _table!.Rules.Content;

    public void Read(string file, Node n, RpgContent content)
    {
        static Rung Rung(Node n, string id) => Enum.TryParse<Rung>(id, ignoreCase: true, out var r) ? r : throw n.Wrong($"'{id}' is no rung");
        var (sure, souls) = (n.Child("sure"), n.Child("souls"));
        IReadOnlyDictionary<Rung, int> ByRung(string field) => n.Map(field, (c, k) => (Rung: Rung(c, k), N: c.Int(k))).ToDictionary(x => x.Value.Rung, x => x.Value.N);
        _tuning = new(new CallingRates(ByRung("perMille"), sure.Int("heirloom"), sure.Int("sunwoven"), sure.Int("rampFrom"), sure.Int("ramp"), Rung(n, n.Text("floorOfTen"))),
            n.Children("rites").Select(r => { var rite = new Rite(r.Text("id"), r.Text("name"), r.Text("text"), r.Int("one"), r.Int("ten"), r.Int("leans", 1)); r.End(); return rite; }).ToArray(),
            souls.Int("perCost"), souls.Int("body"), souls.Int("promote"), Rung(n, n.Text("first")), n.Int("firstShare"), n.Int("turns"), n.Int("shining"), ByRung("traits"), n.Map("rungs", (c, k) => (Rung: Rung(c, k), Name: c.Text(k))).ToDictionary(x => x.Value.Rung, x => x.Value.Name), n.Texts("names"), n.Texts("bynames"));
        sure.End();
        souls.End();
        n.End();
        if (_tuning.Rates.Of(Roster.Rung.Chaff) < 0) throw n.Wrong("perMille: the chances add up to more than a thousand");
        foreach (var must in new[] { Roster.Rung.Chaff, _tuning.Rates.FloorOfTen, Roster.Rung.Heirloom, Roster.Rung.Sunwoven })
            if (!content.Species.All.Any(s => s.Rarity == must)) throw n.Wrong($"a sure call promises {must}, and no species is of that rung");
    }

    // ----- what the player sees

    public IEnumerable<Page> Pages => new Page[] { new(Name, run => new(View(run))), new("people", run => new(run.People.Select(p => Person(run, p)).ToArray())) };

    static AltarState Of(RunState run) => run.Kept.Of<AltarState>(Name) ?? AltarState.None;
    static RunState With(RunState run, AltarState state) => run with { Kept = run.Kept.With(Name, state) };

    bool Stands(Rung rung) => C.Species.All.Any(s => s.Rarity == rung);

    AltarView View(RunState run)
    {
        var (state, t) = (Of(run), T);
        _longRun ??= Calling.InTheLongRun(t.Rates, Stands);
        int? SureIn(Rung r) => r == Rung.Heirloom ? t.Rates.SureHeirloom - state.Waited.SinceHeirloom : r == Rung.Sunwoven ? t.Rates.SureSunwoven - state.Waited.SinceSunwoven : null;
        BodyOffer Offer(SpeciesEntry s, int times) => new(s.Id, s.Name, s.Tier, Souls(s) * times, run.Stacks.Where(x => x.Species == s.Id).Sum(x => x.Bodies));
        return new(Purse.Of(run), state.Called == 0 ? T.Called[T.First] : null, state.Last.Select(x => new TakenView(x.Species, x.Bodies == 1 ? C.Species[x.Species].One : C.Species[x.Species].Name, x.Bodies, x.Souls, x.Called)).ToArray(), t.Rites.Select(r => new RiteView(r.Id, r.Name, r.Text, One(r, state), r.Ten, r.Leans > 1 ? ElementOf(run) : null, r.Leans > 1 ? t.Turns - (run.Contract - 1) % t.Turns : null, r.Leans, r.Leans > 1 ? C.Species.All.Where(k => ElementOf(k) == ElementOf(run)).Select(k => k.Id).ToArray() : Array.Empty<string>())).ToArray(),
            _longRun.OrderByDescending(x => x.Key).Select(x => new RungView(x.Key.ToString(), t.Called[x.Key], x.Value / 10, SureIn(x.Key), C.Species.All.Where(s => s.Rarity == x.Key).Select(s => new KindView(s.Id, s.One, s.Text)).ToArray())).ToArray(),
            C.Species.All.Where(s => Purse.Knows(run, s.Id)).Select(s => Offer(s, t.BodyPrice)).ToArray(),
            C.Species.All.Where(s => run.Stacks.Any(x => x.Species == s.Id)).Select(s => Offer(s, t.PromotePrice)).ToArray(),
            run.Offers.ToDictionary(o => o.Id, o => o.Fight.All.Sum(f => f.Bodies * Souls(C.Species[f.Species]))));
    }

    PersonView Person(RunState run, Person p)
    {
        var origin = p.Origin;
        return new(p.Id, p.Species, p.Name, p.Level(C), p.Legion is null, origin?.Rarity.ToString(), origin?.Shining == true, origin?.Locked == true, origin?.From, p.Traits.Select(t => C.WordOf(t)!).ToArray(), p.PointsLeft(C), p.NodesLeft(C, run), p.Worn.Count > 0 ? CampPages.Outfit(C, p.Worn) : null);
    }

    int Souls(SpeciesEntry s) => (int)Math.Ceiling(s.Cost * T.SoulsPerCost);

    /// <summary>What a kind is made of, as far as the altar asks: the element of the blow it is born with.</summary>
    string? ElementOf(SpeciesEntry s) => s.Blow.Tags.FirstOrDefault(C.IsElement);

    /// <summary>The leaning rite turns with the contracts, so a player can wait for it and no clock is asked.</summary>
    string? ElementOf(RunState run)
    {
        var all = C.Elements.All.Where(e => !e.Plain).Select(e => e.Id).Where(e => C.Species.All.Any(s => ElementOf(s) == e)).ToArray();
        return all.Length == 0 ? null : all[(run.Contract - 1) / T.Turns % all.Length];
    }

    // ----- what the player does

    sealed record Call(string Rite, int Count);
    sealed record Kind(string Species, int Bodies);

    public IEnumerable<Command> Commands => new[]
    {
        new("altar.call", (run, give) => Given.As<Call>(give) is var c ? Called(run, c.Rite, c.Count) : null!) { Returns = (step, give) => new CalledView(step.Run.People.TakeLast(Given.As<Call>(give).Count).Select(p => Person(step.Run, p)).ToArray(), View(step.Run)) },
        new Command("altar.bodies", (run, give) => Given.As<Kind>(give) is var k ? Bodies(run, k.Species, k.Bodies) : null!) { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) },
        new Command("altar.promote", (run, give) => Promote(run, Given.Text(give, "stack"))) { Gives = step => Person(step.Run, step.Run.People[^1]) },
        new Command("person.name", (run, give) => Rename(run, Given.Text(give, "who"), Given.Text(give, "name"))) { Gives = step => step.Run.People.Select(p => Person(step.Run, p)).ToArray() },
        new Command("person.lock", (run, give) => Lock(run, Given.Text(give, "who"))) { Gives = step => step.Run.People.Select(p => Person(step.Run, p)).ToArray() },
    };

    static RunStep Done(RunState run) => new(run, Array.Empty<BattleEvent>());
    static RunStep No(RunState run, string why) => new(run, Array.Empty<BattleEvent>(), why);
    static string? Fighting(RunState run) => run.Battle is null ? null : "Finish the battle first.";

    int One(Rite r, AltarState state) => state.Called == 0 ? r.One * T.FirstShare / 100 : r.One;

    RunStep Called(RunState run, string rite, int count)
    {
        if (Fighting(run) is { } why) return No(run, why);
        if (T.Rites.FirstOrDefault(r => r.Id == rite) is not { } r) return No(run, "There is no such rite.");
        if (count is not (1 or 10)) return No(run, "One can be called, or ten.");
        var (state, price) = (Of(run), count == 10 ? r.Ten : One(r, Of(run)));
        if (Purse.Short(run, price) is { } poor) return No(run, poor);
        var draw = RandomStream.Of(run.Seed, FormattableString.Invariant($"call/{state.Called}/{rite}/{count}"));
        var (came, waited) = Calling.Roll(T.Rates, count, state.Waited, Stands, draw, state.Called == 0 ? T.First : Rung.Chaff);
        var element = r.Leans > 1 ? ElementOf(run) : null;
        foreach (var rung in came)
        {
            var kinds = C.Species.All.Where(s => s.Rarity == rung).SelectMany(s => Enumerable.Repeat(s, ElementOf(s) == element && element is not null ? r.Leans : 1)).ToArray();
            run = Born(run, draw.Pick(kinds), rung, draw, r.Name);
        }
        return Done(With(Purse.Pays(run, price), state with { Waited = waited, Called = state.Called + 1 }));
    }

    /// <summary>Someone new, at level 1, with the points everyone has spent the way their kind does. They rest in camp.</summary>
    RunState Born(RunState run, SpeciesEntry s, Rung rung, RandomStream draw, string from)
    {
        // Nobody shares a first name as long as there are others: a player calls them by it.
        string First(string name) => name.Split(' ')[0];
        var (taken, firsts) = (run.People.Select(p => p.Name).ToHashSet(), run.People.Select(p => First(p.Name)).ToHashSet());
        var free = T.Names.Where(n => !firsts.Contains(n)).ToArray();
        string Another() => draw.Pick(free.Length > 0 ? free : T.Names) + (free.Length == 0 || draw.Below(3) == 0 ? " " + draw.Pick(T.Bynames) : "");
        var name = Another();
        for (var tries = 0; taken.Contains(name); tries++) name = tries < 100 ? Another() : FormattableString.Invariant($"{name} {run.Named + 1}");
        var someone = new Person(FormattableString.Invariant($"person-{run.Named + 1}"), name, s.Id)
        {
            Scores = Build.ScoresOf(C, s.Id, 0), Legion = Rpg.Person.Resting, Traits = draw.Pick(s.Traits, Math.Min(s.Traits.Count, T.Traits.GetValueOrDefault(rung, 1))),
            Origin = new(rung, draw.Below(T.Shining) == 0, from),
        };
        return _table!.Joined(run with { Named = run.Named + 1, People = run.People.Append(someone).ToArray() }, someone.Id);
    }

    RunStep Bodies(RunState run, string species, int bodies)
    {
        if (Fighting(run) is { } why) return No(run, why);
        var state = Of(run);
        if (C.Species.Find(species) is not { } s || !Purse.Knows(run, species)) return No(run, "You have taken no soul of that kind yet.");
        if (bodies < 1) return No(run, "Call one at least.");
        var price = Souls(s) * T.BodyPrice * bodies;
        if (Purse.Short(run, price) is { } poor) return No(run, poor);
        var step = _table!.Welcome(run, species, bodies);
        return step.Refusal is null ? Done(Purse.Pays(step.Run, price)) : step;
    }

    RunStep Promote(RunState run, string stack)
    {
        if (Fighting(run) is { } why) return No(run, why);
        if (run.Stacks.FirstOrDefault(x => x.Id == stack) is not { } from) return No(run, "There is no such stack.");
        var s = C.Species[from.Species];
        var price = Souls(s) * T.PromotePrice;
        if (Purse.Short(run, price) is { } poor) return No(run, poor);
        run = run with { Stacks = run.Stacks.Select(x => x == from ? x with { Bodies = x.Bodies - 1 } : x).Where(x => x.Bodies > 0).ToArray() };
        run = _table!.Tell(run, new StackChange(StackChange.Left, from.Id, null, 1, from.Bodies));
        return Done(Purse.Pays(Names(run, s.Id, $"one of your {s.Name}"), price));
    }

    public RunState Names(RunState run, string species, string from) => Born(run, C.Species[species], C.Species[species].Rarity, RandomStream.Of(run.Seed, FormattableString.Invariant($"promote/{run.Named}")), from);

    RunStep Rename(RunState run, string who, string name)
    {
        if (run.Find(who) is null) return No(run, "There is nobody of that name.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 24) return No(run, "A name has 1 to 24 letters.");
        return Done(run.With(who, p => p with { Name = name.Trim() }));
    }

    RunStep Lock(RunState run, string who) => run.Find(who)?.Origin is not { } origin ? No(run, "There is nobody of that name who could be held.")
        : Done(run.With(who, p => p with { Origin = origin with { Locked = !origin.Locked } }));

    public RunState Opened(RunState run) => Of(run) is { Known.Count: > 0 } old ? With(Purse.Gains(run, 0, old.Known), old with { Known = Array.Empty<string>() }) : run;

    /// <summary>Every enemy who fell leaves a soul, in a lost fight too.</summary>
    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        var named = story.Remains.Where(r => r.Side == Side.Enemy && r.Unique).ToDictionary(r => r.Actor, r => r.Called);
        var fallen = story.Fallen.Where(f => f.Side == Side.Enemy).ToArray();
        var state = Of(after);
        var last = fallen.GroupBy(f => f.Species).Select(g => new Taken(g.Key, g.Count(), g.Count() * Souls(C.Species[g.Key])) { Called = g.Select(f => named.GetValueOrDefault(f.Actor)).OfType<string>().ToArray() }).ToArray();
        return With(Purse.Gains(after, last.Sum(x => x.Souls), last.Select(x => x.Species)), state with { Last = last });
    }
}
