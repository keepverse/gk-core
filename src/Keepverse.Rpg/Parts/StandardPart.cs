using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What a standard is cut for: always something better and something worse.</summary>
/// <param name="Colour">Of the cloth, as #rrggbb.</param>
public sealed record PatternEntry(string Id, string Name, string Text, string Colour, IReadOnlyDictionary<string, int> Asks, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

/// <summary>A ribbon tells of one kind of deed, and can be sewn on once there are enough of them.</summary>
/// <param name="Deed">One of <see cref="Feats.All"/>.</param>
/// <param name="Every">The first rank takes so many deeds, the second twice as many more, and so on.</param>
/// <param name="Asks">Goods for the first rank; the second asks for twice as much.</param>
public sealed record RibbonEntry(string Id, string Name, string Text, string Colour, string Deed, int Every, int Ranks, IReadOnlyDictionary<string, int> Asks, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text)
{
    /// <summary>Deeds until this rank, all together.</summary>
    public int For(int rank) => Every * rank * (rank + 1) / 2;
}

/// <summary>What a fight can be told of.</summary>
public static class Feats
{
    public static readonly IReadOnlyDictionary<string, Func<RunState, FightStory, bool>> All = new Dictionary<string, Func<RunState, FightStory, bool>>
    {
        ["won"] = (_, s) => s.Won,
        ["above"] = (r, s) => s.Won && s.Fight.Level > r.Live!.Fighters[0].Build.Level,
        ["whole"] = (_, s) => s.Won && s.Fallen.All(f => f.Side != Side.Warband),
        ["captain"] = (_, s) => s.Remains.Any(x => x.Side == Side.Enemy && x.Unique && x.Bodies == 0 && !x.Left),
        ["narrow"] = (_, s) => s.Won && Bodies(s, x => x.Started) is > 0 and var began && Bodies(s, x => x.Bodies) * 3 <= began,
        ["leaderless"] = (r, s) => s.Won && r.Live!.Fighters[0].Fell,
    };

    static int Bodies(FightStory s, Func<Remains, int> of) => s.Remains.Where(r => r.Side == Side.Warband).Sum(of);
}

/// <param name="Bearer">Who carries it; it flies only while they march.</param>
/// <param name="Done">How often each deed was done under it.</param>
/// <param name="Sewn">The rank of each ribbon on it.</param>
/// <param name="Taken">The enemy has it: who led them, or their kind. The ribbons are gone.</param>
public sealed record Standard(string Pattern, string Name, string Bearer, IReadOnlyDictionary<string, int> Done, IReadOnlyDictionary<string, int> Sewn, string? Taken = null);

/// <summary>What flies over somebody in a fight.</summary>
public sealed record Flying(string Pattern, string Name, IReadOnlyDictionary<string, int> Sewn, bool Bears);

public sealed record PatternView(string Id, string Name, string Text, string Colour, IReadOnlyList<GiftView> Gifts, IReadOnlyList<RecipeNeed> Needs, bool On);
/// <param name="Done">Deeds so far, out of <paramref name="For"/> the next rank takes; none at the last.</param>
/// <param name="Gifts">What it gives now, and <paramref name="Next"/> with one rank more.</param>
public sealed record RibbonView(string Id, string Name, string Text, string Colour, int Rank, int Ranks, int Done, int? For, IReadOnlyList<GiftView> Gifts, IReadOnlyList<GiftView> Next, IReadOnlyList<RecipeNeed> Needs, bool Ready);
/// <param name="Name">None while the legion has no standard.</param>
/// <param name="Flies">Its bearer marches.</param>
public sealed record StandardView(string? Name, string? Bearer, bool Flies, string? Taken, IReadOnlyList<PatternView> Patterns, IReadOnlyList<RibbonView> Ribbons);

/// <summary>A legion has one standard: cut for one way of marching, carried by one of its people, and told of what was done under it
/// by ribbons somebody has to sew. Everybody who marches fights under it. When its bearer falls in a lost fight the enemy takes it,
/// and the ribbons with it; the cloth comes home when one of their captains is beaten.</summary>
public sealed class StandardPart : IActorPart, IGamePart
{
    public const string Name = "standard";

    readonly StandardPart? _loaded;
    readonly GameTable? _table;
    Book<PatternEntry>? _patterns;
    Book<RibbonEntry>? _ribbons;

    /// <summary>To be given to the content.</summary>
    public StandardPart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public StandardPart(StandardPart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    Book<PatternEntry> Patterns => _loaded?.Patterns ?? _patterns ?? throw new InvalidOperationException("standard.json was not read");
    Book<RibbonEntry> Ribbons => _loaded?.Ribbons ?? _ribbons!;
    RpgContent C => _table!.Rules.Content;

    public void Read(string file, Node n, RpgContent content)
    {
        IReadOnlyDictionary<string, int> Asks(Node e) => e.Map("asks", (c, k) => c.Int(k)).ToDictionary(x => content.Goods[x.Key].Id, x => x.Value);
        static string Colour(Node e) => e.Text("colour") is var c && c.Length == 7 && c[0] == '#' && c.Skip(1).All(Uri.IsHexDigit) ? c : throw e.Wrong("a colour is #rrggbb");
        IReadOnlyList<GiftSpec> Gifts(Node e, string id)
        {
            var gifts = e.Children("gifts").Select((g, i) => GiftSpec.Read(g, $"{id}/{i}", content.Tuning)).ToArray();
            return gifts.Any(g => g.Rule is not null) ? throw e.Wrong("it gives numbers and tags, and no triggers") : gifts;
        }
        _patterns = new Book<PatternEntry>($"{file}.json", n.Children("patterns").Select(e => { var id = e.Text("id"); var p = new PatternEntry(id, e.Text("name"), e.Text("text"), Colour(e), Asks(e), Gifts(e, id)) { Only = e.Text("only") }; e.End(); return p; }).ToArray());
        _ribbons = new Book<RibbonEntry>($"{file}.json", n.Children("ribbons").Select(e =>
        {
            var id = e.Text("id");
            var r = new RibbonEntry(id, e.Text("name"), e.Text("text"), Colour(e), e.Text("deed"), e.Int("every"), e.Int("ranks"), Asks(e), Gifts(e, id)) { Only = e.Text("only") };
            e.End();
            return Feats.All.ContainsKey(r.Deed) ? r : throw e.Wrong($"nobody tells of '{r.Deed}'; there is {string.Join(", ", Feats.All.Keys)}");
        }).ToArray());
        n.End();
    }

    // ----- what it gives to everybody under it

    static Standard? Of(RunState run) => run.Kept.Of<Standard>(Name);
    static RunState With(RunState run, Standard s) => run with { Kept = run.Kept.With(Name, s) };
    static bool Flies(RunState run, Standard s) => s.Taken is null && run.Find(s.Bearer) is { Legion: null };

    public Word? WordOf(string id) => (Patterns.Find(id) as Entry ?? Ribbons.Find(id)) is { } e ? new Word(e.Name, e.Text) : null;

    public object? Knows(RpgRules rules, RunState run, string who) => Of(run) is { } s && Flies(run, s) && (run.Find(who) is { Legion: null } || run.Stacks.Any(x => x.Id == who && x.Legion is null)) ? new Flying(s.Pattern, s.Name, s.Sewn, s.Bearer == who) : null;

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Giver(this, content);

    sealed class Giver : IContributor<Subject>
    {
        readonly StandardPart _part;
        readonly RpgContent _content;
        public Giver(StandardPart part, RpgContent content) => (_part, _content) = (part, content);
        public string Id => Name;
        public Contributed From(Subject s) => s.Build.Known.Of<Flying>(Name) is not { } f ? Contributed.Nothing("no standard flies over them")
            : Contributed.Of(_part.Patterns[f.Pattern].Gifts.Select(g => g.From(f.Pattern, _content.Tuning)).Concat(f.Sewn.SelectMany(x => _part.Ribbons[x.Key].Gifts.Select(g => g.From(x.Key, _content.Tuning, tier: x.Value)))), "");
    }

    public IEnumerable<Fact> Tells(RpgContent content, Kept known) => known.Of<Flying>(Name) is { Bears: true } f ? new[] { new Fact(f.Name, "the standard; if they fall and you lose, it is lost", Name) } : Array.Empty<Fact>();

    // ----- what the player sees

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(View(run))) };
    public string? Named(string id) => Patterns.Find(id)?.Name ?? Ribbons.Find(id)?.Name;

    StandardView View(RunState run) => Of(run) is var s ? new(s?.Name, s?.Bearer, s is not null && Flies(run, s), s?.Taken,
        Patterns.All.Select(p => new PatternView(p.Id, p.Name, p.Text, p.Colour, p.Gifts.Select(g => GiftText.Of(C, g.From(p.Id, C.Tuning))).ToArray(), Stock.Needs(C, run, p.Asks), s?.Pattern == p.Id && s.Taken is null)).ToArray(),
        Ribbons.All.Select(r =>
        {
            var (rank, done) = (s?.Sewn.GetValueOrDefault(r.Id) ?? 0, s?.Done.GetValueOrDefault(r.Deed) ?? 0);
            IReadOnlyList<GiftView> At(int tier) => tier is 0 || tier > r.Ranks ? Array.Empty<GiftView>() : r.Gifts.Select(g => GiftText.Of(C, g.From(r.Id, C.Tuning, tier: tier))).ToArray();
            return new RibbonView(r.Id, r.Name, r.Text, r.Colour, rank, r.Ranks, done, rank < r.Ranks ? r.For(rank + 1) : null, At(rank), At(rank + 1), rank < r.Ranks ? Stock.Needs(C, run, Price(r, rank)) : Array.Empty<RecipeNeed>(), s is { Taken: null } && Why(run, s, r) is null);
        }).ToArray()) : null!;

    static IReadOnlyDictionary<string, int> Price(RibbonEntry r, int rank) => r.Asks.ToDictionary(a => a.Key, a => a.Value * (rank + 1));

    string? Why(RunState run, Standard s, RibbonEntry r)
    {
        var (rank, done) = (s.Sewn.GetValueOrDefault(r.Id), s.Done.GetValueOrDefault(r.Deed));
        return rank >= r.Ranks ? "There is no finer ribbon of that kind." : done < r.For(rank + 1) ? $"That takes {r.For(rank + 1) - done} more such deeds." : Stock.Short(C, run, Price(r, rank));
    }

    // ----- what the player does

    sealed record Cut(string Pattern, string Who, string? Name = null);

    public IEnumerable<Command> Commands => new[]
    {
        Changes("standard.raise", (run, give) => Given.As<Cut>(give) is var c ? Raise(run, c) : null!),
        Changes("standard.bear", (run, give) => Of(run) is not { Taken: null } s ? RunStep.No(run, "There is no standard to carry.") : Bearer(run, Given.Text(give, "who")) is { } why ? RunStep.No(run, why) : RunStep.To(With(run, s with { Bearer = Given.Text(give, "who") }))),
        Changes("standard.sew", (run, give) => Of(run) is not { Taken: null } s ? RunStep.No(run, "There is no standard to sew it on.") : Ribbons.Find(Given.Text(give, "ribbon")) is not { } r ? RunStep.No(run, "There is no such ribbon.")
            : Why(run, s, r) is { } why ? RunStep.No(run, why) : RunStep.To(With(Stock.Pays(run, Price(r, s.Sewn.GetValueOrDefault(r.Id))), s with { Sewn = Counted(s.Sewn, r.Id) }))),
    };

    Command Changes(string id, Func<RunState, System.Text.Json.JsonElement, RunStep> what) => new(id, (run, give) => run.Battle is not null ? RunStep.No(run, "Finish the battle first.") : what(run, give)) { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) };

    static string? Bearer(RunState run, string who) => run.Find(who) is null ? "There is nobody of that name." : null;

    /// <summary>A new standard, or the same one cut anew: what was sewn on stays on.</summary>
    RunStep Raise(RunState run, Cut cut)
    {
        if (Patterns.Find(cut.Pattern) is not { } p) return RunStep.No(run, "Nobody knows that pattern.");
        if (Bearer(run, cut.Who) is { } why) return RunStep.No(run, why);
        var had = Of(run);
        if (had is { Taken: null } && had.Pattern == p.Id) return RunStep.No(run, "It is cut like that already.");
        var name = cut.Name?.Trim() is { Length: > 0 } given ? given : had?.Name ?? p.Name;
        if (name.Length > 24) return RunStep.No(run, "A name has 1 to 24 letters.");
        if (Stock.Short(C, run, p.Asks) is { } poor) return RunStep.No(run, poor);
        var none = new Dictionary<string, int>();
        return RunStep.To(With(Stock.Pays(run, p.Asks), new Standard(p.Id, name, cut.Who, had?.Done ?? none, had?.Sewn ?? none)));
    }

    static IReadOnlyDictionary<string, int> Counted(IReadOnlyDictionary<string, int> all, string what) =>
        new SortedDictionary<string, int>(all.Where(x => x.Key != what).Append(KeyValuePair.Create(what, all.GetValueOrDefault(what) + 1)).ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal);

    // ----- what happens to it

    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        if (Of(after) is not { } s) return after;
        // It was taken before: whoever beats one of their captains brings the cloth home.
        if (s.Taken is not null) return story.Won && Feats.All["captain"](before, story) ? With(after, s with { Taken = null, Bearer = after.Find(s.Bearer) is null ? RunState.HeroId : s.Bearer }) : after;
        if (!Flies(before, s)) return after;
        if (!story.Won && before.Live!.Fighters.Any(f => f.Build.Id == s.Bearer && f.Fell))
        {
            var none = new Dictionary<string, int>();
            var by = story.Remains.Where(r => r.Side == Side.Enemy).OrderByDescending(r => r.Unique).FirstOrDefault()?.Called ?? "the enemy";
            return With(after, s with { Taken = by, Done = none, Sewn = none });
        }
        foreach (var (deed, _) in Feats.All.Where(d => d.Value(before, story))) s = s with { Done = Counted(s.Done, deed) };
        // Whoever carried it is dead: the hero takes it up.
        return With(after, after.Find(s.Bearer) is null ? s with { Bearer = RunState.HeroId } : s);
    }

    public RunState Opened(RunState run)
    {
        if (Of(run) is not { } s) return run;
        _ = Patterns[s.Pattern];
        foreach (var id in s.Sewn.Keys) _ = Ribbons[id];
        return run;
    }
}
