namespace Keepverse.Actor;

/// <summary>What an actor is right now, for every reader. Read-only, and only a hub can make one.</summary>
public sealed class ResolvedActor
{
    readonly ActorRules _rules;
    readonly ILookup<string, Contribution> _numbers;

    internal ResolvedActor(ActorRules rules, long count, IReadOnlyList<Contribution> applied,
        IReadOnlyList<Contribution> locked, IReadOnlyDictionary<string, string> nothing)
    {
        _rules = rules;
        Count = count;
        Applied = applied;
        _numbers = applied.Where(c => c.Gives is Gift.Number).ToLookup(c => ((Gift.Number)c.Gives).Channel, StringComparer.Ordinal);
        Locked = locked;
        Nothing = nothing;
        Tags = TagSet.From(applied.Select(c => c.Gives).OfType<Gift.Tag>().Select(t => t.Value));
        Actions = applied.Select(c => c.Gives).OfType<Gift.Action>().Select(a => a.ActionId).Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>How many bodies stand here. One is a unique actor; more is a stack of the same actor.</summary>
    public long Count { get; }

    public TagSet Tags { get; }
    public IReadOnlyList<string> Actions { get; }

    /// <summary>Every gift in force, with its source.</summary>
    public IReadOnlyList<Contribution> Applied { get; }

    /// <summary>Gifts the actor carries but cannot use yet.</summary>
    public IReadOnlyList<Contribution> Locked { get; }

    /// <summary>Contributors that gave nothing, each with its reason.</summary>
    public IReadOnlyDictionary<string, string> Nothing { get; }

    /// <summary>A number of the actor itself: only gifts with no scope count.</summary>
    public double Number(string channel) => Number(channel, TagSet.Any);

    /// <summary>A number of one of its actions, which carries <paramref name="tags"/>.</summary>
    public double Number(string channel, TagSet tags) => ActorHub<object>.Fold(_rules.Channel(channel), Explain(channel, tags));

    /// <summary>The same gifts applied to an action's own starting value instead of the channel's base.</summary>
    public double Number(string channel, TagSet tags, double start) => ActorHub<object>.Fold(_rules.Channel(channel), Explain(channel, tags), start);

    /// <summary>Exactly the gifts behind a number, for the sheet and the preview.</summary>
    public IEnumerable<Contribution> Explain(string channel, TagSet tags) =>
        _numbers[channel].Where(c => ((Gift.Number)c.Gives).For.Covers(tags));

    public IEnumerable<(Gift.Trigger Trigger, string Source)> Triggers(string when, TagSet tags) =>
        Applied.Where(c => c.Gives is Gift.Trigger t && t.When == when && t.For.Covers(tags)).Select(c => ((Gift.Trigger)c.Gives, c.Source));
}
