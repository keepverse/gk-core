using System.Text.Json;
using Keepverse.Actor;
using Keepverse.Roster;

namespace Keepverse.Rpg;

/// <summary>Two kinds that make a third.</summary>
public sealed record FusionRecipe(string Makes, string First, string Second);

/// <summary>What fusion keeps about somebody.</summary>
/// <param name="Risen">They have risen a rung, which happens once.</param>
/// <param name="Given">The names of those who went into them, the first first.</param>
public sealed record Forged(int Stars, bool Risen, IReadOnlyList<string> Given)
{
    public static readonly Forged None = new(0, false, Array.Empty<string>());
}

/// <param name="Made">Kinds the player has made, for the book.</param>
public sealed record FusionState(IReadOnlyList<string> Made);

/// <param name="Takes">How many people of their rung the next star takes; none with every star.</param>
/// <param name="Strength">Percent more, now and with the next star.</param>
/// <param name="Rises">What rising a rung asks for, when they can.</param>
public sealed record ForgedView(string Who, string Name, string Rung, int Stars, int MostStars, int? Takes, decimal Strength, decimal? Next, IReadOnlyList<RecipeNeed>? Rises, IReadOnlyList<string> Given);
/// <param name="Makes">None until the player has made one: the book keeps its secret, and shows who it takes once both are known.</param>
public sealed record RecipeBookView(string? Makes, string? Name, string Rung, IReadOnlyList<KindView?> Of, IReadOnlyList<string> Ready);
public sealed record FusionView(IReadOnlyList<ForgedView> People, IReadOnlyList<RecipeBookView> Book);
/// <summary>What two people would become.</summary>
/// <param name="Name">None while nobody has made one.</param>
/// <param name="Traits">How many it will have. Those who are picked are sure, the others come from the same list by chance.</param>
/// <param name="Level">They begin at: what the two had learned goes with them.</param>
/// <param name="Needs">For everything that is picked, together.</param>
/// <param name="Picks">Every trait either of them or their kinds could pass on, and what being sure of it asks for.</param>
public sealed record FusionOffer(string? Kind, string? Name, string Rung, int Level, IReadOnlyList<RecipeNeed> Needs, int Traits, IReadOnlyList<PickView> Picks);
public sealed record PickView(string Trait, Word Word, IReadOnlyList<RecipeNeed> Needs, bool Picked);

/// <summary>People into people: a star for one out of others, or one of a rarer kind out of two. Nothing is hidden but what nobody
/// has made yet, and whoever is held fast, marches or stands behind the hero is never taken.</summary>
public sealed class FusionPart : IActorPart, IGamePart
{
    public const string Name = "fusion";

    readonly FusionPart? _loaded;
    readonly GameTable? _table;
    FusionRules? _rules;
    IReadOnlyList<FusionRecipe> _recipes = Array.Empty<FusionRecipe>();
    IReadOnlyDictionary<Rung, string> _called = new Dictionary<Rung, string>();

    /// <summary>To be given to the content.</summary>
    public FusionPart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public FusionPart(FusionPart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    FusionRules R => _loaded?.R ?? _rules ?? throw new InvalidOperationException("fusion.json was not read");
    IReadOnlyList<FusionRecipe> Recipes => _loaded!._recipes;
    RpgContent C => _table!.Rules.Content;

    public void Read(string file, Node n, RpgContent content)
    {
        IReadOnlyDictionary<Rung, int> ByRung(string field) => n.Map(field, (c, k) => (Rung: RungOf(c, k), N: c.Int(k))).ToDictionary(x => x.Value.Rung, x => x.Value.N);
        static Rung RungOf(Node n, string id) => Enum.TryParse<Rung>(id, ignoreCase: true, out var r) ? r : throw n.Wrong($"'{id}' is no rung");
        static IReadOnlyDictionary<string, int> GoodsOf(Node n, string id, RpgContent content) => n.Map(id, (c, k) => c.Int(k)).ToDictionary(x => content.Goods[x.Key].Id, x => x.Value);
        _rules = new(ByRung("stars"), n.Int("atFive"), n.Map("rise", (c, k) => (Rung: RungOf(c, k), Price: GoodsOf(c, k, content))).ToDictionary(x => x.Value.Rung, x => x.Value.Price),
            n.Map("pick", (c, k) => GoodsOf(c, k, content)).ToDictionary(x => content.Traits[x.Key].Id, x => x.Value), ByRung("traits"));
        _called = n.Map("rungs", (c, k) => (Rung: RungOf(c, k), Name: c.Text(k))).ToDictionary(x => x.Value.Rung, x => x.Value.Name);
        _recipes = n.Children("recipes").Select(r =>
        {
            var (makes, of) = (content.Species[r.Text("makes")], r.Texts("of").Select(id => content.Species[id]).ToArray());
            if (of.Length != 2) throw r.Wrong("two make one");
            if (of.Any(s => s.Rarity >= makes.Rarity)) throw r.Wrong($"{makes.Id} is no rarer than what it is made of");
            if (of.Append(makes).SelectMany(s => s.Traits).FirstOrDefault(t => !_rules.Pick.ContainsKey(t)) is { } free) throw r.Wrong($"{free} has no price to be sure of it");
            r.End();
            return new FusionRecipe(makes.Id, of[0].Id, of[1].Id);
        }).ToArray();
        if (_recipes.GroupBy(r => r.Makes).FirstOrDefault(g => g.Count() > 1) is { } twice) throw n.Wrong($"{twice.Key} is made in two ways");
        if (_recipes.GroupBy(r => string.Join("+", new[] { r.First, r.Second }.OrderBy(x => x, StringComparer.Ordinal))).FirstOrDefault(g => g.Count() > 1) is { } same) throw n.Wrong($"{same.Key} makes two things");
        n.End();
    }

    // ----- what a star gives

    public object? Knows(RpgRules rules, RunState run, string who) => run.Find(who)?.Kept.Of<Forged>(Name) is { Stars: > 0 } f ? f : null;

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Stars(this);

    sealed class Stars : IContributor<Subject>
    {
        readonly FusionPart _part;
        public Stars(FusionPart part) => _part = part;
        public string Id => Name;
        public Contributed From(Subject s)
        {
            if (s.Build.Known.Of<Forged>(Name) is not { Stars: > 0 } f) return Contributed.Nothing("no star is on them");
            Contribution More(string channel) => new(RuleSource.Star, new Gift.Number(channel, Op.More, (double)Fusing.Strength(_part.R, f.Stars), TagSet.Any), Need.None);
            return Contributed.Of(new[] { More("damage"), More("hp") }, "");
        }
    }

    // ----- what the player sees

    static Forged Of(Person p) => p.Kept.Of<Forged>(Name) ?? Forged.None;
    static FusionState Of(RunState run) => run.Kept.Of<FusionState>(Name) ?? new(Array.Empty<string>());
    Rung RungOf(Person p) => p.Origin?.Rarity ?? C.Species[p.Species].Rarity;
    string Called(Rung rung) => _loaded!._called[rung];

    /// <summary>A kind is known once one of it served or fell.</summary>
    static bool Known(RunState run, string species) => run.People.Any(p => p.Species == species) || run.Stacks.Any(s => s.Species == species) || Purse.Knows(run, species);

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(View(run))) };

    FusionView View(RunState run) => new(run.People.Where(p => p.Id != RunState.HeroId).Select(p =>
        {
            var (f, rung) = (Of(p), RungOf(p));
            var full = f.Stars >= R.Stars[rung];
            return new ForgedView(p.Id, p.Name, Called(rung), f.Stars, R.Stars[rung], full ? null : Fusing.Takes(f.Stars), Fusing.Strength(R, f.Stars), full ? null : Fusing.Strength(R, f.Stars + 1),
                full && !f.Risen && rung != Rung.Almanac ? Stock.Needs(C, run, R.Rise[rung]) : null, f.Given);
        }).ToArray(),
        Recipes.OrderBy(r => C.Species[r.Makes].Rarity).Select(r =>
        {
            var (makes, made, of) = (C.Species[r.Makes], Of(run).Made.Contains(r.Makes), new[] { r.First, r.Second });
            var shows = made || of.All(s => Known(run, s));
            return new RecipeBookView(made ? makes.Id : null, made ? makes.One : null, Called(makes.Rarity), of.Select(s => shows ? new KindView(s, C.Species[s].One, C.Species[s].Text) : null).ToArray(),
                shows ? run.People.Where(p => of.Contains(p.Species) && Kept(run, p) is null).Select(p => p.Id).ToArray() : Array.Empty<string>());
        }).ToArray());

    /// <summary>Why somebody cannot be given away, or null.</summary>
    string? Kept(RunState run, Person p) => p.Id == RunState.HeroId ? "The hero gives themselves to nobody." : p.Legion is null ? $"{p.Name} marches. Send them to camp first." : p.Origin?.Locked == true ? $"{p.Name} is held fast."
        : _table!.Keeps(run, p.Id);

    // ----- what the player does

    sealed record Merge(string Who, IReadOnlyList<string> Given);
    sealed record Make(string First, string Second, IReadOnlyList<string>? Keep = null);

    public IEnumerable<Command> Commands => new[]
    {
        new Command("fusion.star", (run, give) => Given.As<Merge>(give) is var m ? Star(run, m.Who, m.Given ?? Array.Empty<string>()) : null!) { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) },
        new Command("fusion.rise", (run, give) => Rise(run, Given.Text(give, "who"))) { Gives = step => View(step.Run) },
        new Command("fusion.make", (run, give) => Given.As<Make>(give) is var m ? Makes(run, m) : null!) { Gives = step => step.Run.People[^1].Id, Foresees = (run, give) => Given.As<Make>(give) is var m ? Offer(run, m) : null },
    };

    static RunStep No(RunState run, string why) => RunStep.No(run, why);

    RunStep Star(RunState run, string who, IReadOnlyList<string> given)
    {
        if (run.Battle is not null) return No(run, "Finish the battle first.");
        if (run.Find(who) is not { } p || who == RunState.HeroId) return No(run, "There is nobody of that name who could.");
        var (f, rung) = (Of(p), RungOf(p));
        if (f.Stars >= R.Stars[rung]) return No(run, $"{p.Name} has every star of their rung.");
        var gifts = given.Distinct().Select(run.Find).OfType<Person>().ToArray();
        if (gifts.Length != given.Count || gifts.Any(g => g.Id == who)) return No(run, "Each of them can be given once, and nobody to themselves.");
        if (gifts.Length != Fusing.Takes(f.Stars)) return No(run, $"The next star takes {Fusing.Takes(f.Stars)} people.");
        if (gifts.FirstOrDefault(g => RungOf(g) != rung) is { } other) return No(run, $"{other.Name} is not of the same rung.");
        if (gifts.Select(g => Kept(run, g)).FirstOrDefault(why => why is not null) is { } kept) return No(run, kept);
        run = Gone(run, gifts);
        return RunStep.To(Now(run, who, f with { Stars = f.Stars + 1, Given = f.Given.Concat(gifts.Select(g => g.Name)).ToArray() }));
    }

    RunStep Rise(RunState run, string who)
    {
        if (run.Battle is not null) return No(run, "Finish the battle first.");
        if (run.Find(who) is not { Origin: { } origin } p) return No(run, "There is nobody of that name who could.");
        var (f, rung) = (Of(p), RungOf(p));
        if (f.Risen) return No(run, $"{p.Name} has risen once already.");
        if (f.Stars < R.Stars[rung]) return No(run, $"{p.Name} needs all {R.Stars[rung]} stars first.");
        if (rung == Rung.Almanac) return No(run, "There is nothing above.");
        if (Stock.Short(C, run, R.Rise[rung]) is { } poor) return No(run, poor);
        var (next, draw) = (Fusing.Above(rung), RandomStream.Of(run.Seed, "rise/" + who));
        var traits = p.Traits.ToList();
        // One trait more, or as many as the rung has; and every star stays.
        var others = C.Species[p.Species].Traits.Except(traits).ToArray();
        traits.AddRange(draw.Pick(others, Math.Min(others.Length, Math.Max(1, R.Traits[next] - traits.Count))));
        run = Stock.Pays(run, R.Rise[rung]).With(who, x => x with { Origin = origin with { Rarity = next }, Traits = traits });
        return RunStep.To(Now(run, who, f with { Risen = true }));
    }

    /// <summary>Who they would become, or why they would not.</summary>
    (FusionRecipe? Recipe, Person[] Two, string? Why) Two(RunState run, Make m)
    {
        if (run.Battle is not null) return (null, Array.Empty<Person>(), "Finish the battle first.");
        if (m.First == m.Second || run.Find(m.First) is not { } a || run.Find(m.Second) is not { } b) return (null, Array.Empty<Person>(), "Two people are needed.");
        if ((Kept(run, a) ?? Kept(run, b)) is { } kept) return (null, Array.Empty<Person>(), kept);
        var recipe = Recipes.FirstOrDefault(r => r.First == a.Species && r.Second == b.Species || r.First == b.Species && r.Second == a.Species);
        return (recipe, new[] { a, b }, recipe is null ? $"Nothing comes of {a.Name} and {b.Name}." : null);
    }

    /// <summary>What can be passed on: what the two have themselves, and what their kinds could have had.</summary>
    IReadOnlyList<string> Pool(Person[] two, string makes) => two.SelectMany(p => p.Traits.Concat(C.Species[p.Species].Traits)).Concat(C.Species[makes].Traits).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToArray();

    IReadOnlyDictionary<string, int> Price(IEnumerable<string> keep) => keep.SelectMany(t => R.Pick[t]).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));

    GameAnswer Offer(RunState run, Make m)
    {
        var (recipe, two, why) = Two(run, m);
        if (recipe is null) return new(null, why);
        var (makes, pool, keep) = (C.Species[recipe.Makes], Pool(two, recipe.Makes), m.Keep ?? Array.Empty<string>());
        var made = Of(run).Made.Contains(recipe.Makes);
        return new(new FusionOffer(made ? makes.Id : null, made ? makes.One : null, Called(makes.Rarity), 1, Stock.Needs(C, run, Price(pool.Where(keep.Contains))), R.Traits[makes.Rarity],
            pool.Select(t => new PickView(t, C.WordOf(t)!, Stock.Needs(C, run, R.Pick[t]), keep.Contains(t))).ToArray()));
    }

    RunStep Makes(RunState run, Make m)
    {
        var (recipe, two, why) = Two(run, m);
        if (recipe is null) return No(run, why!);
        var (makes, pool, keep) = (C.Species[recipe.Makes], Pool(two, recipe.Makes), (m.Keep ?? Array.Empty<string>()).Distinct().ToArray());
        var places = R.Traits[makes.Rarity];
        if (keep.FirstOrDefault(t => !pool.Contains(t)) is { } strange) return No(run, $"Neither of them could pass on {C.NameOf(strange)}.");
        if (keep.Length > places) return No(run, $"{makes.One} has places for {places} traits.");
        if (Stock.Short(C, run, Price(keep)) is { } poor) return No(run, poor);
        var (who, draw) = (FormattableString.Invariant($"person-{run.Named + 1}"), RandomStream.Of(run.Seed, FormattableString.Invariant($"fusion/{run.Named}")));
        var others = pool.Except(keep).ToArray();
        // They go by the name of the one who was given first, until the player finds them another.
        var someone = new Person(who, two[0].Name, makes.Id)
        {
            Scores = Build.ScoresOf(C, makes.Id, 0), Legion = Person.Resting, Traits = keep.Concat(draw.Pick(others, Math.Min(others.Length, places - keep.Length))).ToArray(),
            Origin = new(makes.Rarity, two.Any(p => p.Origin?.Shining == true), $"{two[0].Name} and {two[1].Name}"),
        };
        run = Gone(Stock.Pays(run, Price(keep)), two);
        run = run with { Named = run.Named + 1, People = run.People.Append(someone).ToArray(), Kept = run.Kept.With(Name, new FusionState(Of(run).Made.Union(new[] { makes.Id }).ToArray())) };
        return RunStep.To(_table!.Joined(Now(run, who, Forged.None with { Given = two.Select(p => p.Name).ToArray() }), who));
    }

    static RunState Now(RunState run, string who, Forged f) => run.With(who, p => p with { Kept = p.Kept.With(Name, f) });

    /// <summary>They are gone, and what they wore lies in the bag.</summary>
    static RunState Gone(RunState run, IReadOnlyList<Person> people) => run with
    {
        People = run.People.Where(p => people.All(g => g.Id != p.Id)).ToArray(), Bag = run.Bag.Concat(people.SelectMany(p => p.Worn)).ToArray(),
        Stacks = run.Stacks.Select(s => people.Any(g => g.Id == s.Leader) ? s with { Leader = null } : s).ToArray(),
    };
}
