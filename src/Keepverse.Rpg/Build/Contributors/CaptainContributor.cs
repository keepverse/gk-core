using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Passes the captain's troop gifts on. The captain is resolved first, so a gift it has not earned
/// does not reach the troops either.</summary>
internal sealed class CaptainContributor : IContributor<Subject>
{
    readonly Func<Subject, ResolvedActor> _resolve;
    public CaptainContributor(Func<Subject, ResolvedActor> resolve) => _resolve = resolve;
    public string Id => "captain";

    public Contributed From(Subject s) => s.Build.Captain is not { } captain
        ? Contributed.Nothing("nobody leads it")
        : Contributed.Of(_resolve(Subject.AtCamp(captain)).Applied
            .Where(c => c.Gives is Gift.Number n && n.Channel.StartsWith(Words.TroopPrefix, StringComparison.Ordinal))
            .Select(c => new Contribution(c.Source, (Gift.Number)c.Gives with { Channel = ((Gift.Number)c.Gives).Channel[Words.TroopPrefix.Length..] }, Need.None)),
            "the captain gives the troops nothing");
}
