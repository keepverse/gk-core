using System.Runtime.CompilerServices;
using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Passes on the gifts for troops of whoever manages this stack. The manager is resolved first, so a gift they
/// have not earned does not reach the stack either.</summary>
internal sealed class ManagerContributor : IContributor<Subject>
{
    readonly Func<Subject, ResolvedActor> _resolve;
    public ManagerContributor(Func<Subject, ResolvedActor> resolve) => _resolve = resolve;
    public string Id => "manager";

    /// <summary>What each of them passes on, as long as anybody knows them: a build never changes, and all they lead ask the same.</summary>
    readonly ConditionalWeakTable<Build, Contribution[]> _gifts = new();

    public Contributed From(Subject s) => s.Build.Manager is not { } manager
        ? Contributed.Nothing("nobody manages it")
        : Contributed.Of(_gifts.GetValue(manager, m => _resolve(Subject.AtCamp(m)).Applied
            .Where(c => c.Gives is Gift.Number n && n.Channel.StartsWith(Words.TroopPrefix, StringComparison.Ordinal))
            .Select(c => new Contribution(c.Source, (Gift.Number)c.Gives with { Channel = ((Gift.Number)c.Gives).Channel[Words.TroopPrefix.Length..] }, Need.None)).ToArray()),
            "the manager gives its troops nothing");
}
