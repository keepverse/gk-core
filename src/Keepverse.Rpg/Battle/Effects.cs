using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Something that happened in a fight and that a trigger may answer.</summary>
/// <param name="When">One of the <see cref="Moment"/>s, or one another system brings.</param>
/// <param name="Owner">Whose triggers are asked.</param>
/// <param name="Damage">What it took, Ward included.</param>
/// <param name="Had">What the other one carried just before.</param>
public sealed record Happened(string When, Fighter Owner, Fighter? Other, TagSet Tags, int Hex, int Distance, int Damage, IReadOnlyList<Status> Had);

/// <summary>What an effect can do to a fight, and what it may know.</summary>
public interface IHand
{
    BattleState Field { get; }
    TriggerRule Rule { get; }
    Happened Because { get; }
    /// <summary>The trigger's own amount, with everything its owner carries counted in.</summary>
    decimal Amount { get; }
    /// <summary>The record that gave the trigger.</summary>
    string Source { get; }
    Fighter Owner { get; }
    /// <summary>Whom it is for, by the place the trigger names.</summary>
    IReadOnlyList<Fighter> On { get; }
    /// <summary>The hex it is for; -1 for none.</summary>
    int Place { get; }

    /// <summary>To be asked before anything is done: it shows the trigger and takes its limit. False when that is used up. A trigger that
    /// would do nothing does not ask, and neither shows nor uses it up.</summary>
    bool Once();

    bool CanStrike(Fighter by, Fighter target);
    void Strike(Fighter by, Fighter target);
    void Heal(Fighter f, int amount);
    void Gain(Fighter f, string status, int stacks, decimal amount);
    /// <summary>How strong a status is when this trigger's owner causes it.</summary>
    decimal StrengthOf(string status, Fighter on);
    void Ward(Fighter f, string status, int amount);
    /// <summary>All that is left of a status lands now on its bearer, and a part of it on the enemies beside them.</summary>
    void Burst(Fighter f, string status, decimal percentBeside);
    void Ground(int hex, string ground);
    void AnotherMain();
    void Mark(string skill, int hex);
}

/// <summary>One kind of thing a trigger can do.</summary>
/// <param name="What">What kind of record its "what" names; none when it needs none.</param>
public sealed record EffectKind(string Id, string? What, Action<IHand> Do)
{
    public const string Status = "status", Ground = "ground", Skill = "skill";
}

/// <summary>What every game has. Another system brings its own through its <see cref="Vocabulary"/>.</summary>
internal static class Effects
{
    public const string Strike = "Strike", DelayedHit = "DelayedHit";

    public static readonly IReadOnlyList<EffectKind> Core = new EffectKind[]
    {
        new(Strike, null, h =>
        {
            var doers = h.Rule.ByManaged ? h.Field.Living.Where(f => f.Side == h.Owner.Side && f.IsManagedBy(h.Owner)).ToArray() : new[] { h.Owner };
            foreach (var (doer, target) in doers.SelectMany(d => h.On.Select(t => (d, t))).Where(x => h.CanStrike(x.d, x.t)).ToArray())
                if (doer.Alive && target.Alive && h.Once()) h.Strike(doer, target);
        }),
        new("Heal", null, h =>
        {
            var healed = Rounding.HalfUp((h.Rule.OfDamage ? h.Because.Damage : h.Owner.MaxHp) * h.Amount / 100);
            foreach (var f in h.On.Where(f => healed > 0 && f.Wound > 0))
                if (h.Once()) h.Heal(f, healed);
        }),
        new("ApplyStatus", EffectKind.Status, h =>
        {
            foreach (var f in h.On)
                if (h.Once())
                {
                    if (h.Field.Content.Statuses[h.Rule.What!].Absorbs) h.Ward(f, h.Rule.What!, Rounding.HalfUp(h.Owner.MaxHp * h.Amount / 100));
                    else h.Gain(f, h.Rule.What!, 1, h.StrengthOf(h.Rule.What!, f));
                }
        }),
        new("CopyStatus", EffectKind.Status, h =>
        {
            foreach (var f in h.On)
                if (h.Once())
                    foreach (var s in h.Because.Had.Where(s => s.Id == h.Rule.What && !s.Immune)) h.Gain(f, s.Id, s.Stacks, s.Amount);
        }),
        new("SpendStatus", EffectKind.Status, h =>
        {
            foreach (var f in h.On.Where(f => f.Statuses.Any(s => s.Id == h.Rule.What && !s.Immune)))
                if (h.Once()) h.Burst(f, h.Rule.What!, h.Amount);
        }),
        new("MakeGround", EffectKind.Ground, h =>
        {
            if (h.Place is >= 0 and var at && !h.Field.GroundAt(at).BlocksMove && h.Field.GroundAt(at).Id != h.Rule.What && h.Once()) h.Ground(at, h.Rule.What!);
        }),
        new("RegainMain", null, h => { if (h.Owner == h.Field.Current && h.Once()) h.AnotherMain(); }),
        new(DelayedHit, EffectKind.Skill, h =>
        {
            // One mark of a kind: who has already named a place lets it stand.
            foreach (var f in h.On.Where(_ => h.Field.Marks.All(m => m.Owner != h.Owner.Id || m.Skill != h.Rule.What)))
                if (h.Once()) h.Mark(h.Rule.What!, f.At);
        }),
    };
}

/// <summary>When a trigger answers: a tree of questions about what just happened. Every question says whose fact it reads.</summary>
public delegate bool Condition(BattleState field, TriggerRule rule, Happened h);

/// <summary>One question as the pack asks it, and how it reads what it asks for.</summary>
public sealed class Question
{
    readonly List<(string Kind, string Id)> _names;
    internal Question(Node from, string key, Vocabulary words, List<(string, string)> names) => (From, Key, Words, _names) = (from, key, words, names);
    public Node From { get; }
    public string Key { get; }
    public Vocabulary Words { get; }
    public decimal Number => From.Number(Key);
    /// <summary>A record it asks about, which has to exist.</summary>
    /// <param name="kind">As in <see cref="EffectKind.What"/>.</param>
    public string Names(string kind) => Named(kind, From.Text(Key));
    public IReadOnlyList<string> ManyNames(string kind) => From.Texts(Key).Select(id => Named(kind, id)).ToArray();
    string Named(string kind, string id) { _names.Add((kind, id)); return id; }
}

/// <summary>The questions every game has. Another system brings its own through its <see cref="Vocabulary"/>.</summary>
internal static class Conditions
{
    const int Deepest = 4, Most = 16;

    public static readonly IReadOnlyDictionary<string, Func<Question, Condition>> Core = new Dictionary<string, Func<Question, Condition>>(StringComparer.Ordinal)
    {
        ["otherHad"] = q => { var id = q.Names(EffectKind.Status); return (_, _, h) => h.Had.Any(s => s.Id == id && !s.Immune); },
        ["otherHas"] = q => { var id = q.Names(EffectKind.Status); return (_, _, h) => Has(h.Other, id); },
        ["ownHas"] = q => { var id = q.Names(EffectKind.Status); return (_, _, h) => Has(h.Owner, id); },
        ["distance"] = q => { var least = q.Number; return (_, _, h) => h.Distance >= least; },
        ["without"] = q => { var tags = GiftSpec.Tags(q.From, q.Key, q.Words); return (_, _, h) => !tags.Any(h.Tags.Has); },
        ["ground"] = q => { var any = q.ManyNames(EffectKind.Ground); return (s, r, h) => r.PlaceOf(h) is >= 0 and var at && any.Contains(s.GroundAt(at).Id); },
        ["foesBeside"] = q => { var least = q.Number; return (s, _, h) => s.Beside(h.Owner).Count(o => o.Side != h.Owner.Side) >= least; },
        ["ownBelow"] = q => { var share = q.Number; return (_, _, h) => Left(h.Owner) < share; },
        ["ownAbove"] = q => { var share = q.Number; return (_, _, h) => Left(h.Owner) > share; },
        ["otherBelow"] = q => { var share = q.Number; return (_, _, h) => h.Other is { } o && Left(o) < share; },
        ["otherAbove"] = q => { var share = q.Number; return (_, _, h) => h.Other is { } o && Left(o) > share; },
    };

    static bool Has(Fighter? f, string status) => f?.Statuses.Any(s => s.Id == status && !s.Immune) == true;
    /// <summary>Of its health, in percent.</summary>
    static decimal Left(Fighter f) => 100m * f.Hp / f.MaxHp;

    /// <summary>An object of questions, all of which must be met. "all" and "any" hold lists of such objects, "not" holds one.</summary>
    public static (Condition Met, IReadOnlyList<(string Kind, string Id)> Names) Read(Node from, Vocabulary words)
    {
        var (asked, names) = (0, new List<(string, string)>());
        return (Of(from, 1), names);

        Condition Of(Node n, int depth)
        {
            if (depth > Deepest) throw n.Wrong($"questions may lie {Deepest} deep");
            var all = new List<Condition>();
            foreach (var key in n.Names)
            {
                if (++asked > Most) throw n.Wrong($"one trigger may ask {Most} questions");
                switch (key)
                {
                    case "all": { var each = n.Children(key).Select(c => Of(c, depth + 1)).ToArray(); all.Add((s, r, h) => each.All(c => c(s, r, h))); break; }
                    case "any": { var each = n.Children(key).Select(c => Of(c, depth + 1)).ToArray(); all.Add((s, r, h) => each.Any(c => c(s, r, h))); break; }
                    case "not": { var one = Of(n.Child(key), depth + 1); all.Add((s, r, h) => !one(s, r, h)); break; }
                    default: all.Add(words.Conditions.TryGetValue(key, out var make) ? make(new Question(n, key, words, names)) : throw n.Wrong($"unknown question '{key}'")); break;
                }
            }
            n.End();
            return (s, r, h) => all.All(c => c(s, r, h));
        }
    }
}
