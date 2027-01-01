using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Passes on the gifts for troops of whoever manages this stack. The manager is resolved first, so a gift they
/// have not earned does not reach the stack either.</summary>
internal sealed class ManagerContributor : IContributor<Subject>
{
    readonly Func<Subject, ResolvedActor> _resolve;
    public ManagerContributor(Func<Subject, ResolvedActor> resolve) => _resolve = resolve;
    public string Id => "manager";

    public Contributed From(Subject s) => s.Build.Manager is not { } manager
        ? Contributed.Nothing("nobody manages it")
        : Contributed.Of(_resolve(Subject.AtCamp(manager)).Applied
            .Where(c => c.Gives is Gift.Number n && n.Channel.StartsWith(Words.TroopPrefix, StringComparison.Ordinal))
            .Select(c => new Contribution(c.Source, (Gift.Number)c.Gives with { Channel = ((Gift.Number)c.Gives).Channel[Words.TroopPrefix.Length..] }, Need.None)),
            "the manager gives its troops nothing");
}
