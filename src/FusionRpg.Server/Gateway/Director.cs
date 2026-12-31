using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Server.Gateway;

/// <summary>
/// Story event input for the policy boundary (blueprint `StoryEvent`).
/// </summary>
public sealed record StoryEvent(
    string Id,
    string Type,
    string? SessionId = null,
    long? Seq = null,
    string? Ts = null,
    JsonObject? Payload = null);

/// <summary>Policy input (blueprint `EventPolicyInput`).</summary>
public sealed record EventPolicyInput(
    StoryEvent Event,
    FsmSnapshot FsmSnapshot,
    string? ContentDigest = null,
    string? SeedRef = null);

/// <summary>Closed policy action vocabulary (blueprint `EventPolicyAction`).</summary>
public enum EventPolicyAction { Drop, Fold, Digest, TriggerStory, TriggerCombat }

/// <summary>
/// Policy decision (blueprint `EventPolicyDecision`): when a proposal is
/// present it is executed exclusively through the Action Gateway — the
/// policy itself never writes state.
/// </summary>
public sealed record EventPolicyDecision(
    EventPolicyAction Action,
    string Reason,
    string? RuleId = null,
    string? Outcome = null,
    string? DowngradedFrom = null,
    ActionProposalBase? Proposal = null);

/// <summary>Deterministic policy boundary: pure and synchronous, no LLM/wall clock in the decision path.</summary>
public interface EventPolicyPort
{
    ReadResult<EventPolicyDecision> Decide(EventPolicyInput input);
}

/// <summary>
/// Default deterministic policy (blueprint L0 shape): malformed events drop;
/// chat-closed sessions fold to digest; campaign not active folds; an active
/// encounter digests further story triggers; combat-ish event types trigger
/// combat; everything else triggers story. Rules are named for replay/debug.
/// </summary>
public sealed class DefaultEventPolicy : EventPolicyPort
{
    public ReadResult<EventPolicyDecision> Decide(EventPolicyInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var evt = input.Event;
        if (string.IsNullOrWhiteSpace(evt?.Id) || string.IsNullOrWhiteSpace(evt?.Type))
            return ReadResult<EventPolicyDecision>.Success(new EventPolicyDecision(
                EventPolicyAction.Drop, "event requires non-empty id and type", "malformed-event"));

        if (input.FsmSnapshot.ChatSessionState == FsmChatSessionState.Closed)
            return ReadResult<EventPolicyDecision>.Success(new EventPolicyDecision(
                EventPolicyAction.Fold, "chat session is closed", "session-closed"));

        if (input.FsmSnapshot.CampaignState is not null and not FsmCampaignState.Active)
            return ReadResult<EventPolicyDecision>.Success(new EventPolicyDecision(
                EventPolicyAction.Fold, "campaign is not active", "campaign-inactive"));

        if (input.FsmSnapshot.Authority?.Kind == FsmAuthorityKind.Encounter)
            return ReadResult<EventPolicyDecision>.Success(new EventPolicyDecision(
                EventPolicyAction.Digest, "an encounter already holds authority", "encounter-holds-authority"));

        var type = evt!.Type;
        if (type.Contains("combat", StringComparison.OrdinalIgnoreCase)
            || type.Contains("battle", StringComparison.OrdinalIgnoreCase)
            || type.Contains("encounter", StringComparison.OrdinalIgnoreCase))
        {
            return ReadResult<EventPolicyDecision>.Success(new EventPolicyDecision(
                EventPolicyAction.TriggerCombat, "event type names a combat beat", "combat-type"));
        }

        return ReadResult<EventPolicyDecision>.Success(new EventPolicyDecision(
            EventPolicyAction.TriggerStory, "default story trigger", "default-story"));
    }
}

/// <summary>
/// Director use-case facade (blueprint `DirectorPort`): coordinates use cases
/// and sends proposals through the Action Gateway. It owns no canonical state
/// and no content tables; its results are the gateway's typed results.
/// </summary>
public sealed class Director
{
    readonly ActionGatewayPort _gateway;

    public Director(ActionGatewayPort gateway) =>
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));

    public Task<MutationResult<PartyView>> ManagePartyAsync(
        PartyCommandEnvelope envelope, OperationContext context) =>
        _gateway.ExecuteAsync(
            new ActionProposal<PartyCommandEnvelope, PartyView>(ActionName.ManageParty)
            {
                ProposalId = $"{context.RequestId}:manage-party",
                Payload = envelope,
                Source = context.Source,
            },
            ToGatewayContext(context));

    public Task<MutationResult<AttachCharacterResult>> AttachCharacterAsync(
        AttachCharacterArgs args, OperationContext context) =>
        _gateway.ExecuteAsync(
            new ActionProposal<AttachCharacterArgs, AttachCharacterResult>(ActionName.AttachCharacter)
            {
                ProposalId = $"{context.RequestId}:attach-character",
                Payload = args,
                Source = context.Source,
            },
            ToGatewayContext(context));

    /// <summary>
    /// W4 prepared-command helper retained for direct gateway-path tests. The
    /// LLM/StoryTool `propose_encounter` path is <see cref="EncounterProposalFlow"/>
    /// (FSM/party scope + W5 EncounterResolutionPort + derived encounter id);
    /// do not call this helper from a GM/StoryTool path.
    /// </summary>
    public Task<MutationResult<ProposedEncounterResult>> ProposeEncounterAsync(
        RequestEncounterArgs args, OperationContext context) =>
        _gateway.ExecuteAsync(
            new ActionProposal<RequestEncounterArgs, ProposedEncounterResult>(ActionName.RequestEncounter)
            {
                ProposalId = $"{context.RequestId}:request-encounter",
                Payload = args,
                Source = context.Source,
            },
            ToGatewayContext(context));

    public Task<MutationResult<EncounterNodeView>> EndEncounterAsync(
        EndEncounterArgs args, OperationContext context) =>
        _gateway.ExecuteAsync(
            new ActionProposal<EndEncounterArgs, EncounterNodeView>(ActionName.EndEncounter)
            {
                ProposalId = $"{context.RequestId}:end-encounter",
                Payload = args,
                Source = context.Source,
            },
            ToGatewayContext(context));

    static ActionGatewayContext ToGatewayContext(OperationContext context) => new(
        context.RequestId,
        context.ChatId,
        context.ChatSessionId,
        context.CampaignId,
        context.MapInstanceId,
        context.EncounterId,
        context.SeedRef);
}
