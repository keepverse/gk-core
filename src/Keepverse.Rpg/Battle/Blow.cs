using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>How harm reaches somebody: struck, thrown against something, or by a status that gnaws at them.</summary>
public enum Way { Hit, Impact, Tick }

/// <summary>Harm on its way to one target. Everything that changes it is a step of the pack's blow.json, in the order written there.</summary>
public sealed class Harming
{
    internal Harming(BattleState field, Fighter? by, Fighter on, Ability? with, TagSet tags, Way comes, decimal amount, IFate fate, Action<string>? spend = null) =>
        (Field, By, On, With, Tags, Comes, Amount, _fate, _spend) = (field, by, on, with, tags, comes, amount, fate, spend);

    readonly Action<string>? _spend;
    readonly IFate _fate;
    readonly List<(Fighter Who, string Moment)> _answers = new();
    readonly List<string> _why = new();

    public BattleState Field { get; }
    /// <summary>None for what nobody can be named for.</summary>
    public Fighter? By { get; }
    public Fighter On { get; }
    /// <summary>The skill; none for a status.</summary>
    public Ability? With { get; }
    public TagSet Tags { get; }
    public Way Comes { get; }
    /// <summary>What it comes to so far: of one body, until the bodies are counted.</summary>
    public decimal Amount { get; set; }
    /// <summary>What made it what it is, for whoever watches.</summary>
    public IReadOnlyList<string> Why => _why;
    public void Because(string id) => _why.Add(id);

    /// <summary>A number that hangs on what the blow is made of: that of each part, by its weight.</summary>
    public decimal Over(Func<BlowPart, decimal> of)
    {
        decimal all = 0;
        // What a status gnaws with is what it is, whoever caused it.
        foreach (var p in By is { } by && Comes != Way.Tick ? by.Stats.PartsOf(Tags) : Field.Content.PartsOf(Tags)) all += p.Weight * of(p);
        return all;
    }

    /// <summary>Nothing of it lands.</summary>
    public bool Missed { get; set; }
    /// <summary>Percent of the health it takes that its striker suffers in turn.</summary>
    public decimal Back { get; set; }
    /// <summary>What names that.</summary>
    public string? BackWhy { get; set; }

    readonly Dictionary<string, decimal> _settled = new(StringComparer.Ordinal);
    /// <summary>A blow has one outcome: what was dodged is not blocked as well, and what was blocked does not strike home.</summary>
    /// <returns>The part of it for which this is still open.</returns>
    internal decimal Unsettled(string? of) => of is null ? 1 : 1 - _settled.GetValueOrDefault(of);
    internal void Settle(string? of, decimal part) { if (of is not null) _settled[of] = Math.Min(1, _settled.GetValueOrDefault(of) + part); }

    /// <summary>Somebody may answer what became of it.</summary>
    internal IReadOnlyList<(Fighter Who, string Moment)> Answers => _answers;
    internal void Answer(Fighter who, string moment) => _answers.Add((who, moment));

    readonly List<Odd> _odds = new();
    /// <summary>What may come of it, for whoever only thinks of it.</summary>
    public IReadOnlyList<Odd> Odds => _odds;
    internal void May(string id, decimal part)
    {
        if (_fate is Guess && part < 1) _odds.Add(new(id, Math.Max(1, Rounding.HalfUp(part * 100))));
        else Because(id);
    }

    /// <summary>How many of the bodies that strike have something come off that comes as often as this, in parts of them all.</summary>
    /// <param name="whose">Who is owed it when it fails.</param>
    public decimal Chance(Fighter whose, string what, decimal chance, Deciding by) => _fate.Of(whose, what, chance, By is { } striker && Comes == Way.Hit ? striker.Reaching(On) : 1, by);

    /// <summary>It is only weighed, wherever the two may stand: nothing of it happens.</summary>
    public bool Weighed => _spend is null;
    /// <summary>Uses up a status of the target that this blow lived on.</summary>
    public void Spend(string status) => _spend?.Invoke(status);
}

/// <summary>One thing that changes a blow.</summary>
public interface IBlowStep
{
    /// <summary>It asks only who the two are and not where they stand, so it can be weighed beforehand.</summary>
    bool Anywhere => false;
    void Take(Harming blow);
}

/// <param name="Id">Also what a hit names as its reason.</param>
/// <param name="Word">What the player reads when it is named.</param>
public sealed record BlowEntry(string Id, IBlowStep Step, IReadOnlyList<Way> On, Word? Word = null);

/// <summary>Stacks that take a blow for whoever leads them. How much they stop is decided by what one body can bear of it, twice over, so that
/// numbers do not stand in for strength.</summary>
/// <param name="Above">Percent of the leader's health: when a blow would bring what they lost since their side last acted above it, it is taken.</param>
/// <param name="Uses">In a fight, before anything adds to it, and never more than <paramref name="Most"/>.</param>
/// <param name="Pause">Rounds between two.</param>
/// <param name="Bodies">So many find room in the way.</param>
/// <param name="Least">Percent of the blow: for less nobody steps in, and the use is kept.</param>
/// <param name="Past">Blows with this tag go past it.</param>
public sealed record GuardRule(string Id, Word Word, decimal Above, int Uses, int Most, decimal Pause, int Bodies, decimal Least, string? Past);

/// <summary>The steps every blow goes through, in order.</summary>
public sealed class BlowRules
{
    readonly IReadOnlyList<BlowEntry> _steps;
    BlowRules(IReadOnlyList<BlowEntry> steps, IReadOnlyList<GuardRule> guards) => (_steps, Guards) = (steps, guards);

    /// <summary>The ways somebody takes a blow for another, in the order they are tried.</summary>
    public IReadOnlyList<GuardRule> Guards { get; }

    /// <summary>The steps that have a name of their own.</summary>
    public IEnumerable<string> Named => _steps.Where(s => s.Word is not null).Select(s => s.Id).Concat(Guards.Select(g => g.Id));
    public Word? WordOf(string id) => _steps.FirstOrDefault(s => s.Id == id)?.Word ?? Guards.FirstOrDefault(g => g.Id == id)?.Word;

    public void Take(Harming blow)
    {
        foreach (var s in _steps)
            if (!blow.Missed && s.On.Contains(blow.Comes) && (!blow.Weighed || s.Step.Anywhere)) s.Step.Take(blow);
    }

    /// <param name="kinds">Every kind of step there is, by the word the pack uses for it, and how it reads its own numbers.</param>
    internal static BlowRules Read(Node n, IReadOnlyDictionary<string, Func<Node, string, IBlowStep>> kinds)
    {
        var steps = n.Children("steps").Select(s =>
        {
            var (id, kind) = (s.Text("id"), s.Text("step"));
            var step = kinds.TryGetValue(kind, out var make) ? make(s, id) : throw s.Wrong($"'{kind}' is not a kind of step: {string.Join(", ", kinds.Keys.OrderBy(k => k, StringComparer.Ordinal))}");
            var on = s.Texts("on").Select(o => Enum.TryParse<Way>(o, out var way) ? way : throw s.Wrong($"'{o}' is not a way harm comes: {string.Join(", ", Enum.GetNames<Way>())}")).ToArray();
            var word = s.TextOrNull("name") is { } name ? new Word(name, s.Text("text")) : null;
            s.End();
            return new BlowEntry(id, step, on, word);
        }).ToArray();
        var guards = (n.Has("guards") ? n.Children("guards") : Array.Empty<Node>()).Select(g =>
        {
            var rule = new GuardRule(g.Text("id"), new Word(g.Text("name"), g.Text("text")), g.Number("above"), g.Int("uses"), g.Int("most"), g.Number("pause"), g.Int("bodies"), g.Number("least"), g.TextOrNull("past"));
            g.End();
            return rule;
        }).ToArray();
        n.End();
        return new(steps, guards);
    }
}

/// <summary>The kinds of steps every game has. Another system brings its own through its <see cref="Vocabulary"/>.</summary>
internal static class BlowSteps
{
    public static readonly IReadOnlyDictionary<string, Func<Node, string, IBlowStep>> Core = new Dictionary<string, Func<Node, string, IBlowStep>>(StringComparer.Ordinal)
    {
        ["scale"] = (n, _) => new Scale(n.Text("channel")),
        ["runUp"] = (n, id) => new RunUp(id, n.Int("most")),
        ["pincer"] = (_, id) => new Pincer(id),
        ["harder"] = (_, _) => new Harder(),
        ["shelter"] = (_, _) => new Shelter(),
        ["cover"] = (_, _) => new Cover(),
        ["armour"] = (n, id) => new Armour(id, n.Number("hardness"), n.TextOrNull("against"), n.Number("half", 1)),
        ["chance"] = (n, id) => new Happens(id, n.Word<Whose>("whose"), n.Text("number"), n.TextOrNull("against"), n.Number("most"), n.Number("half"), n.Word<Deciding>("decided"),
            n.Number("leaves"), n.TextOrNull("more"), n.TextOrNull("less"), n.TextOrNull("moment"), n.TextOrNull("outcome"), n.Number("least", 0), n.TextOrNull("unless")),
        ["resist"] = (n, _) => new Resists(n.Text("number"), n.TextOrNull("against"), n.Number("most"), n.Number("half")),
        ["matchup"] = (n, id) => new Matchup(id, n.Flag("weak"), n.Number("by")),
        ["reflect"] = (n, id) => new Reflects(id, n.Text("number"), n.TextOrNull("against"), n.Number("most"), n.Number("half"), n.TextOrNull("unless")),
        ["bodies"] = (_, id) => new Bodies(id),
    };

    /// <summary>A number of the struck one that multiplies it. Whoever is not led does not hold the line either: the others take what was
    /// meant for them.</summary>
    sealed record Scale(string Channel) : IBlowStep
    {
        public bool Anywhere => true;
        public void Take(Harming b) => b.Amount *= b.Over(p => b.On.Stats.Share(Channel, p.Tags)) / b.On.Stats.Heart;
    }

    /// <summary>The struck one suffers less of what it has resistance for. It comes near to the most and never reaches it: nobody is immune by numbers.</summary>
    sealed record Resists(string Number, string? Against, decimal Most, decimal Half) : IBlowStep
    {
        public bool Anywhere => true;
        public void Take(Harming b) => b.Amount *= b.Over(p =>
        {
            var over = b.On.Stats.Share(Number, p.Tags) - (Against is { } against && b.By is { } by ? by.Stats.Share(against, p.Tags) : 0);
            return over > 0 ? 1 - Most / 100 * over / (over + Half) : 1;
        });
    }

    /// <summary>What a blow is made of against what the struck body is made of, root by root.</summary>
    /// <param name="Weak">It asks where the blow is at a loss, and otherwise where it has the better of them.</param>
    sealed record Matchup(string Id, bool Weak, decimal By) : IBlowStep
    {
        public bool Anywhere => true;
        public void Take(Harming b)
        {
            var c = b.Field.Content;
            var body = c.Species[b.On.Build.Species].Elements;
            if (body.Count == 0) return;
            bool Beats(string one, string other) => c.Elements[one].Strong.Contains(other);
            var factor = b.Over(p => p.Root is not { } root ? 1 : body.Aggregate(1m, (all, e) => all * (1 + (Weak ? -By : By) / 100 * c.RootsOf(e).Where(r => Weak ? Beats(r.Root, root) : Beats(root, r.Root)).Sum(r => r.Part))));
            if (factor == 1) return;
            b.Amount *= factor;
            b.Because(Id);
        }
    }

    /// <summary>Every hex travelled before it, up to so many.</summary>
    sealed record RunUp(string Id, int Most) : IBlowStep
    {
        public void Take(Harming b)
        {
            if (b.By is not { } by || by != b.Field.Current || by.Stats.Share("momentum") is not (> 0 and var each) || b.Field.Travelled == 0) return;
            b.Amount *= 1 + each / 100 * Math.Min(b.Field.Travelled, Most);
            b.Because(Id);
        }
    }

    /// <summary>A friend stands on the other side.</summary>
    sealed record Pincer(string Id) : IBlowStep
    {
        public void Take(Harming b)
        {
            if (b is not { By: { } by, With.Pincer: > 0 and var more } || !b.Field.Living.Any(f => f.Side == by.Side && f.Id != by.Id && b.Field.Adjacent(f, b.On) && !b.Field.Adjacent(f, by))) return;
            b.Amount *= 1 + more / 100;
            b.Because(Id);
        }
    }

    /// <summary>Statuses that wait for a hit to make it harder, and are gone with it.</summary>
    sealed record Harder : IBlowStep
    {
        public void Take(Harming b)
        {
            foreach (var s in b.On.Statuses.Where(s => b.Field.Content.Statuses[s.Id] is { HitMore: > 0 } e && !s.Immune && !e.Tag.Covers(b.Tags)).ToArray())
            {
                b.Amount *= 1 + s.Amount / 100;
                b.Because(s.Id);
                b.Spend(s.Id);
            }
        }
    }

    /// <summary>The best of the friends beside the struck one holds something off.</summary>
    sealed record Shelter : IBlowStep
    {
        public void Take(Harming b) => b.Amount *= 1 - b.Field.Beside(b.On).Where(f => f.Side == b.On.Side).Select(f => f.Stats.Shelter).DefaultIfEmpty(0).Max() / 100;
    }

    /// <summary>The ground under the struck one, against what comes from afar.</summary>
    sealed record Cover : IBlowStep
    {
        public void Take(Harming b)
        {
            var ground = b.Field.GroundAt(b.On.At);
            if (ground.Cover == 0 || b.With?.Ranged != true || b.By!.Hex.DistanceTo(b.On.Hex) < ground.CoverFrom) return;
            b.Amount *= 1 - ground.Cover / 100;
            if (ground.Cover < 0) b.Because(ground.Id);
        }
    }

    /// <summary>Armour divides each body's blow. What it stops is a share that hangs on how large the two are beside each other, so it is
    /// worth the same at every level, comes near to everything and never reaches it.</summary>
    /// <param name="Hardness">Armour as large as so many blows leaves half of one.</param>
    /// <param name="Against">A number of the striker that makes it thinner: at <paramref name="Half"/> it is half as thick.</param>
    sealed record Armour(string Id, decimal Hardness, string? Against, decimal Half) : IBlowStep
    {
        public bool Anywhere => true;
        public void Take(Harming b)
        {
            var thick = b.On.Stats.Armour;
            if (thick > 0 && Against is { } against && b.By?.Stats.Share(against, b.Tags) is > 0 and var through)
            {
                thick /= 1 + through / Half;
                // A word for every scratch would be a word for nothing.
                if (through * 3 >= Half) b.Because(Id);
            }
            if (thick > 0 && b.Amount > 0) b.Amount *= Hardness * b.Amount / (Hardness * b.Amount + thick);
            if (b.On.Stats.Actor.Applied.FirstOrDefault(c => c.Gives is Gift.Tag { Value: "Reeling" }) is { } reeling) b.Because(reeling.Source);
        }
    }

    /// <summary>Part of what it costs the struck one costs the striker too. It is measured by health lost: what a Ward took does not come back.</summary>
    sealed record Reflects(string Id, string Number, string? Against, decimal Most, decimal Half, string? Unless) : IBlowStep
    {
        public void Take(Harming b)
        {
            if (b.By is not { } by || Unless is { } tag && b.On.Stats.Is(tag)) return;
            var over = b.On.Stats.Share(Number, b.Tags) - (Against is { } against ? by.Stats.Share(against, b.Tags) : 0);
            if (over > 0) (b.Back, b.BackWhy) = (Most * over / (over + Half), Id);
        }
    }

    enum Whose { Striker, Struck }

    /// <summary>Something that comes off now and then: a dodge, a blow that strikes home.</summary>
    /// <param name="Whose">Who has the number, and is owed it when it fails.</param>
    /// <param name="Number">How good they are at it.</param>
    /// <param name="Against">What the other has against it. What is over counts.</param>
    /// <param name="Most">It never comes oftener, in percent, however much is over; at <paramref name="Half"/> it comes half as often.</param>
    /// <param name="Leaves">What is left of the blow then, in percent; with nothing left it has missed.</param>
    /// <param name="More">A number of the same one that makes that more, and <paramref name="Less"/> of the other against it.</param>
    /// <param name="Moment">When it comes off, they may answer that.</param>
    /// <param name="Outcome">Of all steps that decide this together only one comes off for a blow.</param>
    /// <param name="Least">What would come more seldom, in percent, never comes: everybody has a few points of everything, and no plan would be sure.</param>
    /// <param name="Unless">A tag of whoever has the number, with which they cannot.</param>
    sealed record Happens(string Id, Whose Whose, string Number, string? Against, decimal Most, decimal Half, Deciding Decided, decimal Leaves, string? More, string? Less, string? Moment, string? Outcome, decimal Least, string? Unless) : IBlowStep
    {
        public bool Anywhere => true;
        public void Take(Harming b)
        {
            if (b.By is not { } by) return;
            var (own, other) = Whose == Whose.Striker ? (by, b.On) : (b.On, by);
            decimal Over(string? of, string? against) => of is null ? 0 : Math.Max(0, own.Stats.Share(of, b.Tags) - (against is null ? 0 : other.Stats.Share(against, b.Tags)));
            if (Unless is { } tag && own.Stats.Is(tag) || Over(Number, Against) is not (> 0 and var over)) return;
            if (b.Unsettled(Outcome) is not (> 0 and var open)) return;
            var rate = Most * over / (over + Half);
            if (rate < Least) return;
            var part = open * b.Chance(own, Id, rate / 100, Decided);
            if (part <= 0) return;
            b.Settle(Outcome, part);
            b.May(Id, part);
            b.Amount *= 1 - part + part * (Leaves + Over(More, Less)) / 100;
            if (part == 1 && Leaves == 0 && More is null) b.Missed = true;
            if (Moment is { } moment && part == 1) b.Answer(own, moment);
        }
    }

    /// <summary>As many blows as bodies can get at the struck one.</summary>
    sealed record Bodies(string Id) : IBlowStep
    {
        public bool Anywhere => true;
        public void Take(Harming b)
        {
            if (b.By is not { } by) return;
            if (b.Comes == Way.Hit && by.Reaching(b.On) < by.Bodies) b.Because(Id);
            b.Amount *= by.Blows(b.On);
        }
    }
}
