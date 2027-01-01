using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What a trigger does beyond its moment and amount. Battle finds it by <see cref="Key"/>, which
/// travels as the argument of the platform's trigger gift.</summary>
/// <param name="Name">What the player sees when it fires; without one, the record's name.</param>
public sealed record TriggerRule(string Key, Moment When, Effect Effect, string? What, string At, bool ByManaged, bool OfDamage, Limit Limit,
    string? OtherHad, int Distance, IReadOnlyList<string> Ground, IReadOnlyList<string> Without, bool AnyRange, bool NoPush, string? Name);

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

    /// <summary>It asks for more than the record that carries it.</summary>
    public bool Gated => _need.Scores.Count > 0;

    /// <param name="level">Drives the gift's curve, when it has one.</param>
    /// <param name="tier">Which of several amounts, from 1.</param>
    public Contribution From(string source, Tuning tuning, int level = 1, int tier = 1, bool waiveNeed = false)
    {
        var amount = _amounts[Math.Min(tier, _amounts.Count) - 1];
        if (_curve is not null) amount *= tuning.Curve(_curve, level);
        return new Contribution(source, _make((double)amount), waiveNeed ? Need.None : _need);
    }

    internal static GiftSpec Read(Node n, string key, Tuning tuning)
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
        else if (n.TextOrNull("action") is { } action)
            spec = new GiftSpec(_ => new Gift.Action(action), amounts, null, need, null) { Teaches = action };
        else
        {
            var rule = ReadRule(n, key, words);
            spec = new GiftSpec(a => new Gift.Trigger(rule.When.ToString(), rule.Effect.ToString(), rule.Key, a, scope), amounts, null, need, rule);
        }
        n.End();
        return spec;
    }

    static TriggerRule ReadRule(Node n, string key, Vocabulary words)
    {
        var when = n.Word<Moment>("trigger");
        var effect = n.Word<Effect>("effect");
        var at = n.Text("at");
        if (!Words.Places.Contains(at)) throw n.Wrong($"unknown place '{at}'");
        var by = n.TextOrNull("by");
        if (by is not null and not "self" and not "managed") throw n.Wrong($"unknown doer '{by}'");
        var of = n.TextOrNull("of");
        if (of is not null and not "health" and not "damage") throw n.Wrong($"unknown share '{of}'");
        var what = n.TextOrNull("what");
        if (what is null && effect is Effect.ApplyStatus or Effect.CopyStatus or Effect.SpendStatus or Effect.MakeGround or Effect.DelayedHit)
            throw n.Wrong($"effect '{effect}' needs 'what'");
        var (had, distance, ground, without) = ((string?)null, 0, (IReadOnlyList<string>)Array.Empty<string>(), (IReadOnlyList<string>)Array.Empty<string>());
        if (n.Has("if"))
        {
            var c = n.Child("if");
            (had, distance, ground, without) = (c.TextOrNull("otherHad"), c.Int("distance", 0), c.Texts("ground"), Tags(c, "without", words));
            c.End();
        }
        return new TriggerRule(key, when, effect, what, at, by == "managed", of == "damage", n.Word("limit", Limit.Activation),
            had, distance, ground, without, n.Flag("anyRange"), n.Flag("noPush"), n.TextOrNull("name"));
    }

    internal static TagSet Scope(Node n, string field, Vocabulary words) => TagSet.From(Tags(n, field, words));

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
