using System.Collections.Concurrent;

namespace Keepverse.Actor;

/// <summary>
/// The only place an actor is composed. Every system gives to it; every reader (battle, sheet, enemy mind,
/// preview) sees only the <see cref="ResolvedActor"/> it returns.
///
/// <para>A host that forgets a system, or wires one twice, cannot build a hub. A caller names a subject and a
/// count and has no way to pass gifts of its own.</para>
/// </summary>
public sealed class ActorHub<TSubject>
{
    readonly ActorRules _rules;
    readonly IContributor<TSubject>[] _contributors;
    /// <summary>What so many points of a score give, which is the same for everybody who has them.</summary>
    readonly ConcurrentDictionary<(string Score, double Points), Contribution[]> _worth = new();

    public ActorHub(ActorRules rules, IEnumerable<IContributor<TSubject>> contributors)
    {
        _rules = rules;
        _contributors = contributors.ToArray();
        var given = _contributors.Select(c => c.Id).ToList();
        var problems = rules.Contributors.Except(given).Select(id => $"'{id}' is missing")
            .Concat(given.Except(rules.Contributors).Select(id => $"'{id}' is not in the rules"))
            .Concat(given.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => $"'{g.Key}' is given {g.Count()} times"))
            .ToList();
        if (problems.Count > 0) throw new ActorRuleException("actor contributors: " + string.Join("; ", problems));
    }

    public ActorRules Rules => _rules;

    /// <param name="without">Contributors to leave out, for one who must know what an actor is before it adds its own.</param>
    public ResolvedActor Resolve(TSubject subject, long count = 1, IReadOnlyCollection<string>? without = null)
    {
        if (count < 1) throw new ActorRuleException($"an actor needs a count of at least 1, not {count}");

        if (without?.Except(_contributors.Select(c => c.Id)).FirstOrDefault() is { } stranger) throw new ActorRuleException($"'{stranger}' is no contributor, so it cannot be left out");

        var answers = _contributors.Where(c => without?.Contains(c.Id) != true).ToDictionary(c => c.Id,
            c => c.From(subject) ?? throw new ActorRuleException($"contributor '{c.Id}' gave no answer"), StringComparer.Ordinal);
        var all = answers.Values.SelectMany(a => a.Gifts).ToList();

        // Scores first: gates read them, so nothing gated may feed them.
        var feeding = all.Where(IsScoreGift).ToLookup(c => ((Gift.Number)c.Gives).Channel, StringComparer.Ordinal);
        var scores = _rules.Scores.ToDictionary(s => s, s => Fold(_rules.Channel(s), feeding[s]), StringComparer.Ordinal);

        var applied = new List<Contribution>();
        var locked = new List<Contribution>();
        foreach (var c in all)
        {
            if (c.Gives is Gift.Number n) _rules.Channel(n.Channel);
            var met = c.Needs.Scores.All(need => _rules.IsScore(need.Key)
                ? scores[need.Key] >= need.Value
                : throw new ActorRuleException($"'{c.Source}' needs '{need.Key}', which is not a score"));
            (met ? applied : locked).Add(c);
        }
        foreach (var (score, points) in scores)
            if (points != 0)
                applied.AddRange(_worth.GetOrAdd((score, points), x => _rules.PerPoint.Where(p => p.Score == x.Score)
                    .Select(p => new Contribution(p.Score, new Gift.Number(p.Channel, p.Op, p.Amount * x.Points, p.For), Need.None)).ToArray()));

        return new ResolvedActor(_rules, count, applied, locked,
            answers.Where(a => a.Value.NothingBecause is not null).ToDictionary(a => a.Key, a => a.Value.NothingBecause!, StringComparer.Ordinal));
    }

    bool IsScoreGift(Contribution c)
    {
        if (c.Gives is not Gift.Number n || !_rules.IsScore(n.Channel)) return false;
        if (c.Needs.Scores.Count > 0 || !n.For.Equals(TagSet.Any))
            throw new ActorRuleException($"'{c.Source}' raises score '{n.Channel}', so it cannot have a need or a scope");
        return true;
    }

    internal static double Fold(Channel channel, IEnumerable<Contribution> numbers, double? start = null)
    {
        double flat = start ?? channel.Base, increased = 0, more = 1;
        foreach (var n in numbers.Select(c => (Gift.Number)c.Gives))
            switch (n.Op)
            {
                case Op.Flat: flat += n.Amount; break;
                case Op.Increased: increased += n.Amount; break;
                case Op.More: more *= 1 + n.Amount / 100; break;
            }
        return Math.Clamp(flat * (1 + increased / 100) * more, channel.Min, channel.Max);
    }
}
