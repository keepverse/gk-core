namespace Keepverse.Actor;

/// <summary>How a number joins a channel: flats add up, increases add up as percent, and each "more" is a
/// percent of its own.</summary>
public enum Op { Flat, Increased, More }

/// <summary>One thing a system gives an actor.</summary>
public abstract record Gift
{
    Gift() { }

    /// <param name="For">Which actions it touches. <see cref="TagSet.Any"/> also covers the actor itself.</param>
    public sealed record Number(string Channel, Op Op, double Amount, TagSet For) : Gift;

    public sealed record Action(string ActionId) : Gift;

    /// <summary>When <paramref name="When"/> happens through an action inside <paramref name="For"/>, the
    /// host runs <paramref name="Effect"/>. The platform carries the words; the host gives them meaning.</summary>
    public sealed record Trigger(string When, string Effect, string Argument, double Amount, TagSet For) : Gift;

    public sealed record Tag(string Value) : Gift;

    /// <summary>Something the source carries that means nothing in this host. It changes no number and stays
    /// visible with its reason, so a gift is never dropped in silence.</summary>
    public sealed record Refused(string What, string Because) : Gift;
}

/// <summary>The scores an actor must reach for a gift to work.</summary>
public sealed class Need
{
    public static readonly Need None = new(new Dictionary<string, double>());

    Need(IReadOnlyDictionary<string, double> scores) => Scores = scores;

    public IReadOnlyDictionary<string, double> Scores { get; }

    public static Need Of(string score, double minimum) => Of(new Dictionary<string, double> { [score] = minimum });

    public static Need Of(IReadOnlyDictionary<string, double> scores) =>
        scores.Count == 0 ? None : new Need(new SortedDictionary<string, double>(scores.ToDictionary(s => s.Key, s => s.Value), StringComparer.Ordinal));

    public override string ToString() => Scores.Count == 0 ? "nothing" : string.Join(", ", Scores.Select(s => $"{s.Key} {s.Value:0.##}"));
}

/// <summary>A gift, who gave it, and what it needs. All three are always stated.</summary>
public sealed record Contribution
{
    public Contribution(string source, Gift gives, Need needs)
    {
        if (string.IsNullOrWhiteSpace(source)) throw new ActorRuleException("a contribution must name its source");
        Source = source;
        Gives = gives ?? throw new ActorRuleException($"'{source}' gives nothing");
        Needs = needs ?? throw new ActorRuleException($"'{source}' does not say what it needs");
    }

    public string Source { get; }
    public Gift Gives { get; }
    public Need Needs { get; }
}

/// <summary>A contributor's whole answer for one actor: gifts, or the reason there are none.</summary>
public sealed class Contributed
{
    Contributed(IReadOnlyList<Contribution> gifts, string? nothingBecause) => (Gifts, NothingBecause) = (gifts, nothingBecause);

    public IReadOnlyList<Contribution> Gifts { get; }
    public string? NothingBecause { get; }

    public static Contributed Nothing(string because) => string.IsNullOrWhiteSpace(because)
        ? throw new ActorRuleException("giving nothing needs a reason")
        : new Contributed(Array.Empty<Contribution>(), because);

    /// <param name="otherwise">The reason to report when <paramref name="gifts"/> turns out empty.</param>
    public static Contributed Of(IEnumerable<Contribution> gifts, string otherwise)
    {
        var list = gifts.ToArray();
        return list.Length == 0 ? Nothing(otherwise) : new Contributed(list, null);
    }
}

/// <summary>One system that shapes actors. It reads its own data for the subject and knows no reader.</summary>
public interface IContributor<in TSubject>
{
    string Id { get; }
    Contributed From(TSubject subject);
}

/// <summary>A rule of the platform was broken: a wiring or content mistake, never a player's.</summary>
public sealed class ActorRuleException : Exception
{
    public ActorRuleException(string message) : base(message) { }
}
