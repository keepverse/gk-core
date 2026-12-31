using FusionRpg.Contracts;

namespace FusionRpg.Core.GameFlow;

/// <summary>Typed invalid-transition error (blueprint `InvalidTransitionError`).</summary>
public sealed class InvalidTransitionException : Exception
{
    public InvalidTransitionException(string node, string from, string to)
        : base($"Invalid {node} transition: {from} → {to}")
    {
        Node = node;
        From = from;
        To = to;
    }

    public string Node { get; }
    public string From { get; }
    public string To { get; }
}

/// <summary>
/// Explicit FSM transition tables, ported verbatim from blueprint
/// `transitions.ts`. The state vocabularies are the W1 `Fsm*` enums.
/// </summary>
public static class GameFlowTransitions
{
    public static readonly IReadOnlyDictionary<FsmCampaignState, IReadOnlyList<FsmCampaignState>> Campaign =
        new Dictionary<FsmCampaignState, IReadOnlyList<FsmCampaignState>>
        {
            [FsmCampaignState.Created] = new[] { FsmCampaignState.Active },
            [FsmCampaignState.Active] = new[] { FsmCampaignState.Suspended, FsmCampaignState.Ended },
            [FsmCampaignState.Suspended] = new[] { FsmCampaignState.Active, FsmCampaignState.Ended },
            [FsmCampaignState.Ended] = Array.Empty<FsmCampaignState>(),
        };

    public static readonly IReadOnlyDictionary<FsmChatSessionState, IReadOnlyList<FsmChatSessionState>> ChatSession =
        new Dictionary<FsmChatSessionState, IReadOnlyList<FsmChatSessionState>>
        {
            [FsmChatSessionState.InStory] = new[] { FsmChatSessionState.HandoffPending, FsmChatSessionState.Closed },
            [FsmChatSessionState.HandoffPending] = new[] { FsmChatSessionState.SuspendedWhileMapActive, FsmChatSessionState.InStory },
            [FsmChatSessionState.SuspendedWhileMapActive] = new[] { FsmChatSessionState.InStory },
            [FsmChatSessionState.Closed] = Array.Empty<FsmChatSessionState>(),
        };

    public static readonly IReadOnlyDictionary<FsmMapInstanceState, IReadOnlyList<FsmMapInstanceState>> MapInstance =
        new Dictionary<FsmMapInstanceState, IReadOnlyList<FsmMapInstanceState>>
        {
            [FsmMapInstanceState.Defined] = new[] { FsmMapInstanceState.Preparing },
            [FsmMapInstanceState.Preparing] = new[] { FsmMapInstanceState.RunningVcmi, FsmMapInstanceState.Abandoned },
            [FsmMapInstanceState.RunningVcmi] = new[] { FsmMapInstanceState.Suspended, FsmMapInstanceState.Completed, FsmMapInstanceState.Abandoned },
            [FsmMapInstanceState.Suspended] = new[] { FsmMapInstanceState.RunningVcmi, FsmMapInstanceState.Abandoned },
            [FsmMapInstanceState.Completed] = Array.Empty<FsmMapInstanceState>(),
            [FsmMapInstanceState.Abandoned] = Array.Empty<FsmMapInstanceState>(),
        };

    public static readonly IReadOnlyDictionary<FsmAuthorityKind, IReadOnlyList<FsmAuthorityKind>> Authority =
        new Dictionary<FsmAuthorityKind, IReadOnlyList<FsmAuthorityKind>>
        {
            [FsmAuthorityKind.Marinara] = new[] { FsmAuthorityKind.MapInstance, FsmAuthorityKind.Encounter, FsmAuthorityKind.None },
            [FsmAuthorityKind.MapInstance] = new[] { FsmAuthorityKind.Encounter, FsmAuthorityKind.Suspended, FsmAuthorityKind.Marinara },
            [FsmAuthorityKind.Encounter] = new[] { FsmAuthorityKind.Marinara, FsmAuthorityKind.MapInstance },
            [FsmAuthorityKind.Suspended] = new[] { FsmAuthorityKind.Marinara },
            [FsmAuthorityKind.None] = Array.Empty<FsmAuthorityKind>(),
        };

    public static bool CanTransition<T>(IReadOnlyDictionary<T, IReadOnlyList<T>> table, T from, T to)
        where T : struct, Enum =>
        table.TryGetValue(from, out var row) && row.Contains(to);

    public static bool CanCampaignTransition(FsmCampaignState from, FsmCampaignState to) =>
        CanTransition(Campaign, from, to);

    public static FsmCampaignState TransitionCampaign(FsmCampaignState from, FsmCampaignState to) =>
        AssertTransition(Campaign, "campaign", from, to);

    public static bool CanChatSessionTransition(FsmChatSessionState from, FsmChatSessionState to) =>
        CanTransition(ChatSession, from, to);

    public static FsmChatSessionState TransitionChatSession(FsmChatSessionState from, FsmChatSessionState to) =>
        AssertTransition(ChatSession, "chatSession", from, to);

    public static bool CanMapInstanceTransition(FsmMapInstanceState from, FsmMapInstanceState to) =>
        CanTransition(MapInstance, from, to);

    public static FsmMapInstanceState TransitionMapInstance(FsmMapInstanceState from, FsmMapInstanceState to) =>
        AssertTransition(MapInstance, "mapInstance", from, to);

    public static bool CanAuthorityTransition(FsmAuthorityKind from, FsmAuthorityKind to) =>
        CanTransition(Authority, from, to);

    public static FsmAuthorityKind TransitionAuthority(FsmAuthorityKind from, FsmAuthorityKind to) =>
        AssertTransition(Authority, "authority", from, to);

    static T AssertTransition<T>(IReadOnlyDictionary<T, IReadOnlyList<T>> table, string node, T from, T to)
        where T : struct, Enum =>
        CanTransition(table, from, to)
            ? to
            : throw new InvalidTransitionException(node, from.ToString(), to.ToString());
}
