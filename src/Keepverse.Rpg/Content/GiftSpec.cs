using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What a trigger does beyond its moment and amount. Battle finds it by <see cref="Key"/>, which
/// travels as the argument of the platform's trigger gift.</summary>
/// <param name="Name">What the player sees when it fires; without one, the record's name.</param>
/// <param name="Met">What is asked before it answers.</param>
/// <param name="Names">Records it speaks of, which have to exist.</param>
public sealed record TriggerRule(string Key, string When, EffectKind Effect, string? What, string At, bool ByManaged, bool OfDamage, Limit Limit,
    Condition Met, IReadOnlyList<(string Kind, string Id)> Names, bool AnyRange, bool NoPush, string? Name)
{
    /// <summary>The hex it is about; -1 for none.</summary>
    public int PlaceOf(Happened h) => At switch
    {
        "self" => h.Owner.At,
        "hex" => h.Hex,
        _ => h.Other?.At ?? -1,
    };
}

/// <summary>A gift as content writes it: one shape for every system.</summary>
public sealed class GiftSpec
{
    readonly Func<double, Gift> _make;
    readonly IReadOnlyList<decimal> _amounts;
    readonly string? _curve;
    readonly Need _need;

    GiftSpec(Func<double, Gift> make, IReadOnlyList<decimal> amounts, string? curve, Need need, TriggerRule? rule) =>
        (_make, _amounts, _curve, _need, Rule) = (make, amounts, curve, need, rule);

    public TriggerRule? Rule { get; }

    /// <summary>The skill it gives.</summary>
    public string? Teaches { get; private init; }

    /// <param name="level">Drives the gift's curve, when it has one.</param>
    /// <param name="tier">Which of several amounts, from 1.</param>
    public Contribution From(string source, Tuning tuning, int level = 1, int tier = 1)
    {
        var amount = _amounts[Math.Min(tier, _amounts.Count) - 1];
        if (_curve is not null) amount *= tuning.Curve(_curve, level);
        return new Contribution(source, _make((double)amount), _need);
    }

    /// <param name="key">Names it among all gifts of the content.</param>
    public static GiftSpec Read(Node n, string key, Tuning tuning)
    {
        var words = tuning.Vocabulary;
        var scope = Scope(n, "for", words);
        var need = ReadNeed(n, tuning.Scores);
        var amounts = n.Has("amount") ? n.Numbers("amount") : new[] { 0m };
        if (amounts.Count == 0) throw n.Wrong("field 'amount' is empty");
        GiftSpec spec;
        if (n.TextOrNull("number") is { } channel)
        {
            if (!words.HasChannel(channel)) throw n.Wrong($"unknown channel '{channel}'");
            if (!n.Has("amount")) throw n.Wrong("field 'amount' is missing");
            var op = n.Word<Op>("op");
            var curve = n.TextOrNull("scale");
            if (curve is not null && !tuning.Curves.ContainsKey(curve)) throw n.Wrong($"unknown curve '{curve}'");
            spec = new GiftSpec(a => new Gift.Number(channel, op, a, scope), amounts, curve, need, null);
        }
        else if (n.TextOrNull("tag") is { } tag)
        {
            if (!(scope.Equals(TagSet.Any) ? words.ActorTags : words.Tags).Contains(tag)) throw n.Wrong($"unknown tag '{tag}'");
            spec = new GiftSpec(_ => scope.Equals(TagSet.Any) ? new Gift.Tag(tag) : new Gift.Number(Words.GainsPrefix + tag, Op.Flat, 1, scope), amounts, null, need, null);
        }
        else if (n.TextOrNull("converts") is { } into)
        {
            if (!words.Tags.Contains(into)) throw n.Wrong($"unknown tag '{into}'");
            if (amounts.Any(a => a is <= 0 or > 100)) throw n.Wrong("field 'amount' is a part in percent");
            spec = new GiftSpec(a => new Gift.Number(Words.ConvertsPrefix + into, Op.Flat, a, scope), amounts, null, need, null);
        }
        else if (n.TextOrNull("action") is { } action)
            spec = new GiftSpec(_ => new Gift.Action(action), amounts, null, need, null) { Teaches = action };
        else
        {
            var rule = ReadRule(n, key, words);
            spec = new GiftSpec(a => new Gift.Trigger(rule.When, rule.Effect.Id, rule.Key, a, scope), amounts, null, need, rule);
        }
        n.End();
        return spec;
    }

    static TriggerRule ReadRule(Node n, string key, Vocabulary words)
    {
        var (when, does) = (n.Text("trigger"), n.Text("effect"));
        if (!words.Moments.Contains(when)) throw n.Wrong($"'{when}' is not one of {string.Join(", ", words.Moments)}");
        var effect = words.Effects.FirstOrDefault(e => e.Id == does) ?? throw n.Wrong($"'{does}' is not one of {string.Join(", ", words.Effects.Select(e => e.Id))}");
        var at = n.Text("at");
        if (!Words.Places.Contains(at)) throw n.Wrong($"unknown place '{at}'");
        var by = n.TextOrNull("by");
        if (by is not null and not "self" and not "managed") throw n.Wrong($"unknown doer '{by}'");
        var of = n.TextOrNull("of");
        if (of is not null and not "health" and not "damage") throw n.Wrong($"unknown share '{of}'");
        var what = n.TextOrNull("what");
        if (what is null && effect.What is not null) throw n.Wrong($"effect '{effect.Id}' needs 'what'");
        var (met, names) = n.Has("if") ? Conditions.Read(n.Child("if"), words) : ((_, _, _) => true, Array.Empty<(string, string)>());
        if (effect.What is { } kind) names = names.Append((kind, what!)).ToArray();
        return new TriggerRule(key, when, effect, what, at, by == "managed", of == "damage", n.Word("limit", Limit.Activation), met, names, n.Flag("anyRange"), n.Flag("noPush"), n.TextOrNull("name"));
    }

    public static TagSet Scope(Node n, string field, Vocabulary words) => TagSet.From(Tags(n, field, words));

    internal static IReadOnlyList<string> Tags(Node n, string field, Vocabulary words)
    {
        var tags = n.Texts(field);
        foreach (var t in tags)
            if (!words.Tags.Contains(t)) throw n.Wrong($"unknown tag '{t}' in '{field}'");
        return tags;
    }

    internal static Need ReadNeed(Node n, IReadOnlyCollection<string> scores)
    {
        var need = n.Map("need", (c, k) => c.Int(k));
        foreach (var (score, _) in need)
            if (!scores.Contains(score)) throw n.Wrong($"need: '{score}' is not an attribute");
        return Need.Of(need.ToDictionary(x => x.Key, x => (double)x.Value));
    }
}
