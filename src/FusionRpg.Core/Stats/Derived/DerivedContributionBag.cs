using Keepverse.Actor;

namespace FusionRpg.Core.Stats.Derived;

/// <summary>One gift behind a number: who gave it, how it joins, how much.</summary>
public sealed record DerivedContribution(string SourceId, Op Op, double Value);

/// <summary>Per channel, the gifts behind each number of a resolved actor. Keeps "why did my attack drop"
/// answerable on the sheet and in the debug trace.</summary>
public sealed class DerivedContributionBag
{
    public static readonly DerivedContributionBag Empty = new();

    readonly Dictionary<string, List<DerivedContribution>> _byChannel = new(StringComparer.Ordinal);

    public static DerivedContributionBag From(ResolvedActor actor)
    {
        var bag = new DerivedContributionBag();
        foreach (var c in actor.Applied)
        {
            if (c.Gives is not Gift.Number n) continue;
            if (!bag._byChannel.TryGetValue(n.Channel, out var list)) bag._byChannel[n.Channel] = list = new List<DerivedContribution>();
            list.Add(new DerivedContribution(c.Source, n.Op, n.Amount));
        }
        return bag;
    }

    public IReadOnlyList<DerivedContribution> ContributionsFor(string channelId) =>
        _byChannel.TryGetValue(channelId, out var list) ? list : Array.Empty<DerivedContribution>();

    public IReadOnlyCollection<string> Channels => _byChannel.Keys;
}
