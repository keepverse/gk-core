using System.Text.Json;
using Keepverse.Actor;
using Keepverse.World;

namespace Keepverse.Rpg;

/// <summary>Things made from one species that belong together. Whoever wears one of every kind of piece has a rule more, and it
/// grows when it is fed with what that species gives.</summary>
/// <param name="Kind">The species it comes from.</param>
/// <param name="Pieces">For every piece the bases that count as it, the plain one and what is made of it.</param>
/// <param name="Feeds">What the first step costs; the second twice as much, and so on.</param>
/// <param name="Texts">What it does, step by step.</param>
public sealed record SetEntry(string Id, string Name, string Text, string Kind, IReadOnlyList<IReadOnlyList<string>> Pieces, IReadOnlyDictionary<string, int> Feeds, IReadOnlyList<string> Texts, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

/// <summary>How often each set was fed, by id.</summary>
public sealed record SetSteps(IReadOnlyDictionary<string, int> Fed);

/// <param name="Worn">The hero wears it; <paramref name="Have"/>: it is in the bag at least.</param>
public sealed record SetPieceView(string Base, string Name, bool Worn, bool Have);
/// <param name="Does">What it does now, when all of it is worn.</param>
/// <param name="Next">What it would do after one more step; null at the last.</param>
public sealed record SetView(string Id, string Name, string Kind, IReadOnlyList<SetPieceView> Pieces, bool Whole, string Does, string? Next, IReadOnlyList<RecipeNeed> Needs, bool Ready);

/// <summary>Sets as a system of its own: a contributor to whoever wears one, a page, and one command.</summary>
public sealed class SetPart : IActorPart, IGamePart
{
    public const string Name = "sets";

    readonly SetPart? _loaded;
    readonly GameTable? _table;
    Book<SetEntry>? _sets;

    /// <summary>To be given to the content.</summary>
    public SetPart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public SetPart(SetPart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    Book<SetEntry> Sets => _loaded?.Sets ?? _sets ?? throw new InvalidOperationException("sets.json was not read");
    RpgContent C => _table!.Rules.Content;

    public void Read(string file, Node root, RpgContent content)
    {
        _sets = new Book<SetEntry>($"{file}.json", root.Children("sets").Select(n =>
        {
            var id = n.Text("id");
            var set = new SetEntry(id, n.Text("name"), n.Text("text"), n.Text("kind"), n.Children("pieces").Select(p => { var of = p.Texts("of"); p.End(); return of; }).ToArray(),
                n.Map("feeds", (c, k) => c.Int(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), n.Texts("texts"), n.Children("gifts").Select((g, i) => GiftSpec.Read(g, $"{id}/{i}", content.Tuning)).ToArray()) { Only = n.Text("only") };
            n.End();
            _ = content.Species[set.Kind];
            foreach (var b in set.Pieces.SelectMany(p => p)) _ = content.Bases[b];
            foreach (var g in set.Feeds.Keys) _ = content.Goods[g];
            if (set.Pieces.Count < 2 || set.Texts.Count == 0) throw n.Wrong("a set has two pieces or more, and says what it does");
            // The battle looks up triggers among what the content brings, and these are not.
            if (set.Gifts.Any(g => g.Rule is not null)) throw n.Wrong("a set gives numbers, tags and skills, and no triggers");
            return set;
        }).ToArray());
        root.End();
    }

    public Word? WordOf(string id) => Sets.Find(id) is { } s ? new Word(s.Name, s.Text) : null;

    public object? Knows(RpgRules rules, RunState run, string who) => run.Find(who) is null ? null : run.Kept.Of<SetSteps>(Name);

    public IContributor<Subject>? Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Giver(this, content);

    sealed class Giver : IContributor<Subject>
    {
        readonly SetPart _part;
        readonly RpgContent _content;
        public Giver(SetPart part, RpgContent content) => (_part, _content) = (part, content);
        public string Id => Name;
        public Contributed From(Subject s)
        {
            var worn = s.Build.Gear.Select(i => i.Base).ToHashSet(StringComparer.Ordinal);
            var whole = worn.Count < 2 ? Array.Empty<SetEntry>() : _part.Sets.All.Where(x => x.Pieces.All(p => p.Any(worn.Contains))).ToArray();
            if (whole.Length == 0) return Contributed.Nothing("no set is whole");
            var fed = s.Build.Known.Of<SetSteps>(Name)?.Fed;
            return Contributed.Of(whole.SelectMany(x => x.Gifts.Select(g => g.From(x.Id, _content.Tuning, tier: 1 + (fed?.GetValueOrDefault(x.Id) ?? 0)))), "");
        }
    }

    // ---- the player's side of it

    public IEnumerable<Page> Pages => new Page[] { new(Name, run => new(View(run))) };
    public IEnumerable<Command> Commands => new[] { new Command("set.feed", Feed) { Gives = s => View(s.Run) } };
    public string? Named(string id) => Sets.Find(id)?.Name;

    public RunState Opened(RunState run)
    {
        if (run.Kept.Of<SetSteps>(Name) is not { } kept) return run;
        foreach (var id in kept.Fed.Keys) _ = Sets[id];
        return run with { Kept = run.Kept.With(Name, kept) };
    }

    static int Fed(RunState run, SetEntry s) => run.Kept.Of<SetSteps>(Name)?.Fed.GetValueOrDefault(s.Id) ?? 0;
    static bool Worn(RunState run, IReadOnlyList<string> piece) => run.Hero.Worn.Any(i => piece.Contains(i.Base));
    static IEnumerable<(string Good, int Needs)> Costs(RunState run, SetEntry s) => s.Feeds.Select(f => (f.Key, f.Value * (Fed(run, s) + 1)));

    RunStep Feed(RunState run, JsonElement give)
    {
        if (run.Battle is not null || run.Spoils is not null) return RunStep.No(run, "Finish what you are at first.");
        if (Sets.Find(Given.Text(give, "set")) is not { } set) return RunStep.No(run, "Nobody knows of such a set.");
        if (!set.Pieces.All(p => Worn(run, p))) return RunStep.No(run, "Wear all of it first.");
        if (Fed(run, set) + 1 >= set.Texts.Count) return RunStep.No(run, "It cannot grow any further.");
        foreach (var (good, needs) in Costs(run, set))
            if (run.Goods.GetValueOrDefault(good) is var have && have < needs) return RunStep.No(run, $"Needs {needs - have} more {C.Goods[good].Name}.");
        var cost = Costs(run, set).ToDictionary(x => x.Good, x => x.Needs);
        var fed = new SortedDictionary<string, int>((run.Kept.Of<SetSteps>(Name)?.Fed ?? new Dictionary<string, int>()).ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal) { [set.Id] = Fed(run, set) + 1 };
        return RunStep.To(run with
        {
            Goods = run.Goods.Select(g => (g.Key, Value: g.Value - cost.GetValueOrDefault(g.Key))).Where(g => g.Value > 0).ToDictionary(g => g.Key, g => g.Value),
            Kept = run.Kept.With(Name, new SetSteps(fed)),
        });
    }

    IReadOnlyList<SetView> View(RunState run) => Sets.All.Select(s =>
    {
        var (step, whole) = (Fed(run, s), s.Pieces.All(p => Worn(run, p)));
        var needs = step + 1 < s.Texts.Count ? Costs(run, s).Select(x => new RecipeNeed(x.Good, C.Goods[x.Good].Name, x.Needs, run.Goods.GetValueOrDefault(x.Good))).ToArray() : Array.Empty<RecipeNeed>();
        return new SetView(s.Id, s.Name, s.Kind, s.Pieces.Select(p =>
        {
            var mine = run.Hero.Worn.Concat(run.Bag).FirstOrDefault(i => p.Contains(i.Base))?.Base ?? p[0];
            return new SetPieceView(mine, C.Bases[mine].Name, Worn(run, p), run.Hero.Worn.Concat(run.Bag).Any(i => p.Contains(i.Base)));
        }).ToArray(), whole, s.Texts[step], needs.Length > 0 ? s.Texts[step + 1] : null, needs, whole && needs.Length > 0 && needs.All(n => n.Have >= n.Needs));
    }).ToArray();
}
