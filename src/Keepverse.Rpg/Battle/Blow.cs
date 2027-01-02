using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>How harm reaches somebody: struck, thrown against something, or by a status that gnaws at them.</summary>
public enum Way { Hit, Impact, Tick }

/// <summary>Harm on its way to one target. Everything that changes it is a step of the pack's blow.json, in the order written there.</summary>
public sealed class Harming
{
    internal Harming(BattleState field, Fighter? by, Fighter on, Ability? with, TagSet tags, Way comes, decimal amount, Action<string>? spend = null) =>
        (Field, By, On, With, Tags, Comes, Amount, _spend) = (field, by, on, with, tags, comes, amount, spend);

    readonly Action<string>? _spend;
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
public sealed record BlowEntry(string Id, IBlowStep Step, IReadOnlyList<Way> On);

/// <summary>The steps every blow goes through, in order.</summary>
public sealed class BlowRules
{
    readonly IReadOnlyList<BlowEntry> _steps;
    BlowRules(IReadOnlyList<BlowEntry> steps) => _steps = steps;

    public void Take(Harming blow)
    {
        foreach (var s in _steps)
            if (s.On.Contains(blow.Comes) && (!blow.Weighed || s.Step.Anywhere)) s.Step.Take(blow);
    }

    /// <param name="kinds">Every kind of step there is, by the word the pack uses for it, and how it reads its own numbers.</param>
    internal static BlowRules Read(Node n, IReadOnlyDictionary<string, Func<Node, string, IBlowStep>> kinds)
    {
        var steps = n.Children("steps").Select(s =>
        {
            var (id, kind) = (s.Text("id"), s.Text("step"));
            var step = kinds.TryGetValue(kind, out var make) ? make(s, id) : throw s.Wrong($"'{kind}' is not a kind of step: {string.Join(", ", kinds.Keys.OrderBy(k => k, StringComparer.Ordinal))}");
            var on = s.Texts("on").Select(o => Enum.TryParse<Way>(o, out var way) ? way : throw s.Wrong($"'{o}' is not a way harm comes: {string.Join(", ", Enum.GetNames<Way>())}")).ToArray();
            s.End();
            return new BlowEntry(id, step, on);
        }).ToArray();
        n.End();
        return new(steps);
    }
}

/// <summary>The kinds of steps every game has. Another system brings its own through <see cref="IActorPart.Steps"/>.</summary>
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
        ["armour"] = (n, _) => new Armour(n.Number("leastShare")),
        ["bodies"] = (_, id) => new Bodies(id),
    };

    /// <summary>A number of the struck one that multiplies it. Whoever is not led does not hold the line either: the others take what was
    /// meant for them.</summary>
    sealed record Scale(string Channel) : IBlowStep
    {
        public bool Anywhere => true;
        public void Take(Harming b) => b.Amount *= b.On.Stats.Share(Channel, b.Tags) / b.On.Stats.Heart;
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

    /// <summary>Armour stops so much of each body's blow, and never all of it.</summary>
    sealed record Armour(decimal LeastShare) : IBlowStep
    {
        public bool Anywhere => true;
        public void Take(Harming b)
        {
            b.Amount = Math.Max(b.Amount * LeastShare, b.Amount - b.On.Stats.Armour);
            if (b.On.Stats.Actor.Applied.FirstOrDefault(c => c.Gives is Gift.Tag { Value: "Reeling" }) is { } reeling) b.Because(reeling.Source);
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
