using Keepverse.Actor;
using Keepverse.Roster;

namespace Keepverse.Rpg;

/// <summary>What a whole stack can be given: a path of its species, or a piece for one place.</summary>
/// <param name="Place">Where it goes; a stack has one of each. A path takes the place <see cref="Path"/>.</param>
/// <param name="Species">Whom it is for; none for everybody.</param>
/// <param name="Asks">Goods for every <paramref name="Per"/> bodies, and for what is left over.</param>
public sealed record OutfitEntry(string Id, string Name, string Text, string Place, string? Species, int Per, IReadOnlyDictionary<string, int> Asks, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text)
{
    public const string Path = "path";

    public IReadOnlyDictionary<string, int> For(int bodies) => Asks.ToDictionary(a => a.Key, a => a.Value * ((bodies + Per - 1) / Per));
}

/// <summary>What the stacks have, by the id of the stack and the place.</summary>
/// <param name="Store">Pieces nobody has on, by their id.</param>
/// <param name="Changed">How often a stack left a path for the other.</param>
public sealed record Outfits(IReadOnlyDictionary<string, IReadOnlyDictionary<string, Fit>> Of, IReadOnlyDictionary<string, int> Store, IReadOnlyDictionary<string, int> Changed)
{
    static readonly IReadOnlyDictionary<string, Fit> Bare = new Dictionary<string, Fit>();
    public static readonly Outfits None = new(new Dictionary<string, IReadOnlyDictionary<string, Fit>>(), new Dictionary<string, int>(), new Dictionary<string, int>());

    public IReadOnlyDictionary<string, Fit> On(string stack) => Of.GetValueOrDefault(stack) ?? Bare;

    /// <summary>With this on, or nothing.</summary>
    public Outfits With(string stack, string place, Fit? fit)
    {
        var on = On(stack).Where(x => x.Key != place).ToDictionary(x => x.Key, x => x.Value);
        if (fit is { Bodies: > 0 }) on[place] = fit;
        return this with { Of = Sorted(Of.Where(x => x.Key != stack).Concat(on.Count > 0 ? new[] { KeyValuePair.Create(stack, Sorted(on)) } : Array.Empty<KeyValuePair<string, IReadOnlyDictionary<string, Fit>>>())) };
    }

    public Outfits Stored(string piece, int n) => n == 0 ? this : this with { Store = Sorted(Store.Where(x => x.Key != piece).Append(KeyValuePair.Create(piece, Store.GetValueOrDefault(piece) + n)).Where(x => x.Value > 0)) };
    public Outfits Turned(string stack) => this with { Changed = Sorted(Changed.Where(x => x.Key != stack).Append(KeyValuePair.Create(stack, Changed.GetValueOrDefault(stack) + 1))) };

    static IReadOnlyDictionary<string, T> Sorted<T>(IEnumerable<KeyValuePair<string, T>> all) => new SortedDictionary<string, T>(all.ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal);
}

/// <summary>What a stack has when it goes to a fight.</summary>
/// <param name="Ids">What all of them have.</param>
/// <param name="Lacking">What only some have, and so is of no use.</param>
public sealed record Fitted(IReadOnlyList<string> Ids, IReadOnlyList<Fit> Lacking, int Bodies);

/// <param name="Bodies">How many have it, out of <paramref name="Of"/>.</param>
/// <param name="Needs">What it takes until everybody has it; what lies in store is used first.</param>
/// <param name="Souls">For leaving the other path.</param>
public sealed record FitView(string Id, string Name, string Text, IReadOnlyList<GiftView> Gifts, int Bodies, int Of, bool Works, int InStore, IReadOnlyList<RecipeNeed> Needs, int Souls, string? Why);
/// <param name="On">The one they have; none of <paramref name="Offers"/> before anything was chosen.</param>
public sealed record OutfitPlaceView(string Id, string Name, string? On, IReadOnlyList<FitView> Offers);
public sealed record OutfitStackView(string Stack, string Species, string Name, int Bodies, int Level, IReadOnlyList<OutfitPlaceView> Places);
/// <param name="PathFrom">The level of a stack a path opens at.</param>
public sealed record OutfitsView(int PathFrom, IReadOnlyList<OutfitStackView> Stacks);

/// <summary>A stack is raised as a whole: one of the two paths of its species, and gear for three places. Everything counts by
/// number, works only when the whole stack has it, and goes down with those who fall.</summary>
public sealed class OutfitPart : IActorPart, IGamePart
{
    public const string Name = "outfits";

    readonly OutfitPart? _loaded;
    readonly GameTable? _table;
    Book<OutfitEntry>? _all;
    IReadOnlyList<(string Key, string Value)> _places = Array.Empty<(string, string)>();
    int _from;

    /// <summary>To be given to the content.</summary>
    public OutfitPart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public OutfitPart(OutfitPart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    Book<OutfitEntry> All => _loaded?.All ?? _all ?? throw new InvalidOperationException("outfits.json was not read");
    RpgContent C => _table!.Rules.Content;

    public void Read(string file, Node n, RpgContent content)
    {
        _places = n.Map("places", (c, k) => c.Text(k));
        _from = n.Int("pathFrom");
        _all = new Book<OutfitEntry>($"{file}.json", n.Children("outfits").Select(o =>
        {
            var id = o.Text("id");
            var e = new OutfitEntry(id, o.Text("name"), o.Text("text"), o.Text("place"), o.TextOrNull("species"), o.Int("per"),
                o.Map("asks", (c, k) => c.Int(k)).ToDictionary(x => content.Goods[x.Key].Id, x => x.Value), o.Children("gifts").Select((g, i) => GiftSpec.Read(g, $"{id}/{i}", content.Tuning)).ToArray()) { Only = o.Text("only") };
            o.End();
            if (_places.All(p => p.Key != e.Place)) throw o.Wrong($"there is no place '{e.Place}'");
            if (e.Species is { } kind) _ = content.Species[kind];
            if ((e.Species is null) == (e.Place == OutfitEntry.Path)) throw o.Wrong("a path belongs to a species, and a piece to everybody");
            if (e.Per < 1) throw o.Wrong("'per' is one body at least");
            foreach (var skill in e.Gifts.Select(g => g.Teaches).OfType<string>()) _ = content.Skills[skill];
            if (e.Gifts.Any(g => g.Rule is not null)) throw o.Wrong("it gives numbers, tags and skills, and no triggers");
            return e;
        }).ToArray());
        n.End();
        if (_all.All.Where(e => e.Species is not null).GroupBy(e => e.Species).FirstOrDefault(g => g.Count() != 2) is { } odd) throw n.Wrong($"{odd.Key} has {odd.Count()} paths, and there are two to choose from");
    }

    // ----- what it gives to a stack

    static Outfits Of(RunState run) => run.Kept.Of<Outfits>(Name) ?? Outfits.None;
    static RunState With(RunState run, Outfits o) => run with { Kept = run.Kept.With(Name, o) };

    public Word? WordOf(string id) => All.Find(id) is { } e ? new Word(e.Name, e.Text) : null;

    public object? Knows(RpgRules rules, RunState run, string who) => run.Stacks.FirstOrDefault(s => s.Id == who) is { } s && Of(run).On(who).Values.ToArray() is { Length: > 0 } on
        ? new Fitted(on.Where(f => f.Works(s.Bodies)).Select(f => f.Id).ToArray(), on.Where(f => !f.Works(s.Bodies)).ToArray(), s.Bodies) : null;

    public IReadOnlyList<string> Teaches(Build b) => b.Known.Of<Fitted>(Name) is { } f ? f.Ids.SelectMany(id => All[id].Gifts).Select(g => g.Teaches).OfType<string>().ToArray() : Array.Empty<string>();

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Giver(this, content);

    sealed class Giver : IContributor<Subject>
    {
        readonly OutfitPart _part;
        readonly RpgContent _content;
        public Giver(OutfitPart part, RpgContent content) => (_part, _content) = (part, content);
        public string Id => Name;
        public Contributed From(Subject s) => s.Build.Known.Of<Fitted>(Name) is { } f
            ? Contributed.Of(f.Ids.Select(id => _part.All[id]).SelectMany(e => e.Gifts.Select(g => g.From(e.Id, _content.Tuning))), "not everybody has it yet") : Contributed.Nothing("they have nothing in common yet");
    }

    /// <summary>What they have in common is seen on the field.</summary>
    public IEnumerable<Fact> Tells(RpgContent content, Kept known) => known.Of<Fitted>(Name) is { } f ? f.Ids.Select(id => All[id]).Select(e => new Fact(e.Name, e.Text, e.Id))
        .Concat(f.Lacking.Select(l => new Fact(All[l.Id].Name, FormattableString.Invariant($"{l.Bodies} of {f.Bodies} have it, and it is of no use yet"), l.Id))) : Array.Empty<Fact>();

    /// <summary>They have something in common that a newcomer would lack.</summary>
    public bool Apart(RunState run, string stack) => run.Stacks.FirstOrDefault(s => s.Id == stack) is { } s && Of(run).On(stack).Values.Any(f => f.Works(s.Bodies));

    // ----- what the player sees

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(View(run))) };
    public string? Named(string id) => All.Find(id)?.Name;

    OutfitsView View(RunState run) => new(_loaded!._from, run.Stacks.Select(s =>
    {
        var on = Of(run).On(s.Id);
        return new OutfitStackView(s.Id, s.Species, C.Species[s.Species].Name, s.Bodies, s.Level(C), _loaded._places.Select(p =>
            new OutfitPlaceView(p.Key, p.Value, on.GetValueOrDefault(p.Key)?.Id, All.All.Where(e => e.Place == p.Key && (e.Species is null || e.Species == s.Species)).Select(e => Offer(run, s, e)).ToArray())).ToArray());
    }).ToArray());

    FitView Offer(RunState run, Stack s, OutfitEntry e)
    {
        var (has, price) = (Has(run, s, e), Price(run, s, e));
        return new(e.Id, e.Name, e.Text, e.Gifts.Select(g => GiftText.Of(C, g.From(e.Id, C.Tuning))).ToArray(), has, s.Bodies, has >= s.Bodies, Of(run).Store.GetValueOrDefault(e.Id), Stock.Needs(C, run, price.Goods), price.Souls, Why(s, e));
    }

    static int Has(RunState run, Stack s, OutfitEntry e) => Of(run).On(s.Id).GetValueOrDefault(e.Place) is { } f && f.Id == e.Id ? f.Bodies : 0;

    string? Why(Stack s, OutfitEntry e) => e.Place == OutfitEntry.Path && s.Level(C) < _loaded!._from ? $"They choose a path at level {_loaded._from}." : null;

    /// <summary>For those who have none yet. Pieces in store are used first; what was learned for the other path is of no use, and
    /// forgetting it is dearer every time.</summary>
    (IReadOnlyDictionary<string, int> Goods, int FromStore, int Souls) Price(RunState run, Stack s, OutfitEntry e)
    {
        var missing = s.Bodies - Math.Min(s.Bodies, Has(run, s, e));
        var store = Math.Min(missing, Of(run).Store.GetValueOrDefault(e.Id));
        var turns = e.Place == OutfitEntry.Path && Of(run).On(s.Id).GetValueOrDefault(e.Place) is { } other && other.Id != e.Id;
        return (e.For(missing - store).Where(a => a.Value > 0).ToDictionary(a => a.Key, a => a.Value), store, turns ? C.Tuning.AgainPrice * (1 + Of(run).Changed.GetValueOrDefault(s.Id)) : 0);
    }

    // ----- what the player does

    sealed record What(string Stack, string? Id = null, string? Place = null);

    public IEnumerable<Command> Commands => new[]
    {
        Changes("outfit.give", (run, s, w) => All.Find(w.Id ?? "") is { } e ? Give(run, s, e) : RunStep.No(run, "Nobody knows of such a thing.")),
        Changes("outfit.take", (run, s, w) => Take(run, s, w.Place ?? "")),
        Changes("outfit.fill", (run, s, _) => Fill(run, s)),
    };

    Command Changes(string id, Func<RunState, Stack, What, RunStep> what) => new(id, (run, give) =>
    {
        var w = Given.As<What>(give);
        return run.Battle is not null ? RunStep.No(run, "Finish the battle first.") : run.Stacks.FirstOrDefault(s => s.Id == w.Stack) is { } s ? what(run, s, w) : RunStep.No(run, "There is no such stack.");
    })
    { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) };

    /// <summary>To everybody who has none yet. What they had in that place goes into store.</summary>
    RunStep Give(RunState run, Stack s, OutfitEntry e)
    {
        if (e.Species is { } kind && kind != s.Species) return RunStep.No(run, $"That is a path for {C.Species[kind].Name}.");
        if (Why(s, e) is { } why) return RunStep.No(run, why);
        if (Has(run, s, e) >= s.Bodies) return RunStep.No(run, "Everybody has it already.");
        var (goods, store, souls) = Price(run, s, e);
        if ((Stock.Short(C, run, goods) ?? (souls > 0 ? Purse.Short(run, souls) : null)) is { } poor) return RunStep.No(run, poor);
        var now = Of(run);
        if (now.On(s.Id).GetValueOrDefault(e.Place) is { } had && had.Id != e.Id) now = e.Place == OutfitEntry.Path ? now.Turned(s.Id) : now.Stored(had.Id, had.Bodies);
        run = Stock.Pays(run, goods);
        return RunStep.To(With(souls > 0 ? Purse.Pays(run, souls) : run, now.Stored(e.Id, -store).With(s.Id, e.Place, new Fit(e.Id, s.Bodies))));
    }

    RunStep Take(RunState run, Stack s, string place) => place == OutfitEntry.Path ? RunStep.No(run, "What they have learned cannot be taken off.")
        : Of(run).On(s.Id).GetValueOrDefault(place) is { } had ? RunStep.To(With(run, Of(run).Stored(had.Id, had.Bodies).With(s.Id, place, null))) : RunStep.No(run, "They have nothing there.");

    /// <summary>Whatever some of them have, for all of them.</summary>
    RunStep Fill(RunState run, Stack s)
    {
        var lacking = Of(run).On(s.Id).Values.Where(f => !f.Works(s.Bodies)).ToArray();
        if (lacking.Length == 0) return RunStep.No(run, "Nobody lacks anything.");
        var at = run;
        foreach (var f in lacking)
        {
            var step = Give(at, s, All[f.Id]);
            if (step.Refusal is { } why) return RunStep.No(run, why);
            at = step.Run;
        }
        return RunStep.To(at);
    }

    // ----- what happens to a stack

    public RunState Heard(RunState run, StackChange change)
    {
        var now = Of(run);
        if (now.On(change.Stack) is not { Count: > 0 } on && (change.To is null || now.On(change.To).Count == 0)) return run;
        foreach (var (place, fit) in now.On(change.Stack).ToArray())
        {
            var (stays, goes) = fit.Part(change.Bodies, change.Of);
            switch (change.Kind)
            {
                case StackChange.Came: continue;
                case StackChange.Split: now = now.With(change.Stack, place, stays).With(change.To!, place, goes); break;
                case StackChange.Joined when now.On(change.To!).GetValueOrDefault(place) is { } there && there.Id == fit.Id:
                    now = now.With(change.Stack, place, stays).With(change.To!, place, there with { Bodies = there.Bodies + goes.Bodies }); break;
                // One of each place: what more of them have stays, and the others take it up.
                case StackChange.Joined:
                    var theirs = now.On(change.To!).GetValueOrDefault(place);
                    var (keeps, hands) = theirs is null || goes.Bodies > theirs.Bodies ? (goes, theirs) : (theirs, goes);
                    now = now.With(change.Stack, place, stays).With(change.To!, place, keeps);
                    if (hands is not null && place != OutfitEntry.Path) now = now.Stored(hands.Id, hands.Bodies);
                    break;
                default: now = now.With(change.Stack, place, fit.Left(change.Of - change.Bodies)); break;
            }
        }
        return With(run, now);
    }

    public RunState Opened(RunState run)
    {
        foreach (var id in Of(run).Of.Values.SelectMany(x => x.Values).Select(f => f.Id).Concat(Of(run).Store.Keys)) _ = All[id];
        return run;
    }
}
