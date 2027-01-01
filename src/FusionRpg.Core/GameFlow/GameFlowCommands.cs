using FusionRpg.Contracts;

namespace FusionRpg.Core.GameFlow;

/// <summary>
/// FSM commands (blueprint `GameFlowCommand` discriminated union). `Type`
/// keeps the blueprint literal so persistence intent hashing and logs stay
/// byte-compatible. `AdvanceCampaignTime` carries whole turns under D1(a):
/// the blueprint `minutes` field becomes `turns` (1..31 — one month at most
/// per call, matching the blueprint 44640-minute ceiling = 31 days).
/// </summary>
public abstract record GameFlowCommand
{
    public abstract string Type { get; }

    public sealed record CreateCampaign(string CampaignId, string? Title = null) : GameFlowCommand
    { public override string Type => "createCampaign"; }

    public sealed record ActivateCampaign(string CampaignId) : GameFlowCommand
    { public override string Type => "activateCampaign"; }

    public sealed record SuspendCampaign(string CampaignId) : GameFlowCommand
    { public override string Type => "suspendCampaign"; }

    public sealed record ResumeCampaign(string CampaignId) : GameFlowCommand
    { public override string Type => "resumeCampaign"; }

    public sealed record EndCampaign(string CampaignId) : GameFlowCommand
    { public override string Type => "endCampaign"; }

    public sealed record CreateChatSession(string ChatSessionId, string CampaignId, ChatRef ChatRef) : GameFlowCommand
    { public override string Type => "createChatSession"; }

    public sealed record AttachCharacterToSession(string ChatSessionId, string CharacterId) : GameFlowCommand
    { public override string Type => "attachCharacterToSession"; }

    public sealed record CloseSession(string ChatSessionId) : GameFlowCommand
    { public override string Type => "closeSession"; }

    public sealed record CreateParty(string PartyId, string CampaignId, string? ChatSessionId = null, string? LeaderCharacterId = null) : GameFlowCommand
    { public override string Type => "createParty"; }

    public sealed record InviteMember(string PartyId, string CharacterId, PartyMemberRole Role = PartyMemberRole.Companion, bool Active = true) : GameFlowCommand
    { public override string Type => "inviteMember"; }

    public sealed record DismissMember(string PartyId, string CharacterId) : GameFlowCommand
    { public override string Type => "dismissMember"; }

    public sealed record SetMemberActive(string PartyId, string CharacterId, bool Active) : GameFlowCommand
    { public override string Type => "setMemberActive"; }

    public sealed record SetLeader(string PartyId, string CharacterId) : GameFlowCommand
    { public override string Type => "setLeader"; }

    public sealed record SetFormation(string PartyId, IReadOnlyList<string?> Slots) : GameFlowCommand
    { public override string Type => "setFormation"; }

    public sealed record SetControlMode(string PartyId, string CharacterId, PartyControlMode Mode) : GameFlowCommand
    { public override string Type => "setControlMode"; }

    public sealed record CreateMapInstance(
        string MapInstanceId, string CampaignId, string MapRef,
        string? WorldRef = null, string? SaveRef = null, string? HeroTemplateRef = null) : GameFlowCommand
    { public override string Type => "createMapInstance"; }

    public sealed record RequestMapHandoff(string ChatSessionId, string MapInstanceId) : GameFlowCommand
    { public override string Type => "requestMapHandoff"; }

    public sealed record CancelMapHandoff(string ChatSessionId) : GameFlowCommand
    { public override string Type => "cancelMapHandoff"; }

    public sealed record StartMapRuntime(string MapInstanceId) : GameFlowCommand
    { public override string Type => "startMapRuntime"; }

    public sealed record SuspendMap(string MapInstanceId, string? SaveRef = null) : GameFlowCommand
    { public override string Type => "suspendMap"; }

    public sealed record RecordMapResult(string MapInstanceId, FsmMapInstanceState Result, string? SaveRef = null) : GameFlowCommand
    { public override string Type => "recordMapResult"; }

    /// <summary>W9 adventure-map bridge outcome transition (ADR-0072); D4 resume=regeneration clears the stale SaveRef.</summary>
    public sealed record ApplyMapBridgeOutcome(
        string MapInstanceId, FsmMapInstanceState Result, bool Regenerate = false, string? SaveRef = null) : GameFlowCommand
    { public override string Type => "applyMapBridgeOutcome"; }

    public sealed record ReturnToStory(string ChatSessionId) : GameFlowCommand
    { public override string Type => "returnToStory"; }

    public sealed record RegisterWorldMap(
        string WorldMapId, string CampaignId, string ChatSessionId,
        IReadOnlyList<WorldMapLocationNode> Nodes, string StartingNodeId,
        string? Source = null, long? SourceRevision = null, string? SyncedAt = null) : GameFlowCommand
    { public override string Type => "registerWorldMap"; }

    public sealed record SelectWorldNode(string WorldMapId, string NodeId) : GameFlowCommand
    { public override string Type => "selectWorldNode"; }

    /// <summary>Advances the campaign clock by whole turns (D1(a); blueprint `advanceCampaignTime` minutes).</summary>
    public sealed record AdvanceCampaignTime(string CampaignId, int Turns) : GameFlowCommand
    { public override string Type => "advanceCampaignTime"; }

    public sealed record RecordMapRuntimeLease(
        string MapInstanceId, string SessionId, string HeartbeatAt, int? Pid = null, string? StartedAt = null) : GameFlowCommand
    { public override string Type => "recordMapRuntimeLease"; }

    public sealed record HeartbeatMapRuntime(string MapInstanceId, string SessionId, string HeartbeatAt) : GameFlowCommand
    { public override string Type => "heartbeatMapRuntime"; }

    public sealed record RequestEncounter(
        string EncounterId, string CampaignId, EncounterSourceKind SourceKind,
        string? ChatSessionId = null, string? MapInstanceId = null,
        string? SourceRef = null, string? SpecDigest = null) : GameFlowCommand
    { public override string Type => "requestEncounter"; }

    public sealed record EndEncounter(string EncounterId, string? ResultRef = null) : GameFlowCommand
    { public override string Type => "endEncounter"; }

    public sealed record AbandonEncounter(string EncounterId, string? Reason = null) : GameFlowCommand
    { public override string Type => "abandonEncounter"; }
}

/// <summary>
/// FSM events (blueprint `GameFlowEvent` discriminated union; `Type` keeps the
/// blueprint literal). Payload fields mirror the blueprint event shapes.
/// </summary>
public abstract record GameFlowEvent
{
    public abstract string Type { get; }

    public sealed record CampaignCreated(string CampaignId) : GameFlowEvent
    { public override string Type => "campaign.created"; }

    public sealed record CampaignActivated(string CampaignId) : GameFlowEvent
    { public override string Type => "campaign.activated"; }

    public sealed record CampaignSuspended(string CampaignId) : GameFlowEvent
    { public override string Type => "campaign.suspended"; }

    public sealed record CampaignResumed(string CampaignId) : GameFlowEvent
    { public override string Type => "campaign.resumed"; }

    public sealed record CampaignEnded(string CampaignId) : GameFlowEvent
    { public override string Type => "campaign.ended"; }

    public sealed record SessionCreated(string ChatSessionId, string CampaignId) : GameFlowEvent
    { public override string Type => "session.created"; }

    public sealed record SessionCharacterAttached(string ChatSessionId, string CharacterId) : GameFlowEvent
    { public override string Type => "session.character.attached"; }

    public sealed record SessionAuthorityChanged(string ChatSessionId, AuthorityHolder Holder) : GameFlowEvent
    { public override string Type => "session.authority.changed"; }

    public sealed record SessionSuspended(string ChatSessionId, string MapInstanceId) : GameFlowEvent
    { public override string Type => "session.suspended"; }

    public sealed record SessionResumed(string ChatSessionId, string MapInstanceId) : GameFlowEvent
    { public override string Type => "session.resumed"; }

    public sealed record SessionClosed(string ChatSessionId) : GameFlowEvent
    { public override string Type => "session.closed"; }

    public sealed record PartyCreated(string PartyId, string CampaignId) : GameFlowEvent
    { public override string Type => "party.created"; }

    public sealed record PartyUpdated(string PartyId, string CampaignId, string Action) : GameFlowEvent
    { public override string Type => "party.updated"; }

    public sealed record MapCreated(string MapInstanceId, string CampaignId, string MapRef) : GameFlowEvent
    { public override string Type => "map.created"; }

    public sealed record MapHandoffRequested(string ChatSessionId, string MapInstanceId, string MapRef) : GameFlowEvent
    { public override string Type => "map.handoff.requested"; }

    public sealed record MapHandoffCancelled(string ChatSessionId, string MapInstanceId, FsmMapInstanceState MapState) : GameFlowEvent
    { public override string Type => "map.handoff.cancelled"; }

    public sealed record MapRuntimeStarted(string MapInstanceId, string ChatSessionId) : GameFlowEvent
    { public override string Type => "map.runtime.started"; }

    public sealed record MapSuspended(string MapInstanceId, string? SaveRef) : GameFlowEvent
    { public override string Type => "map.suspended"; }

    public sealed record MapResultRecorded(string MapInstanceId, FsmMapInstanceState Result, string? SaveRef) : GameFlowEvent
    { public override string Type => "map.result.recorded"; }

    public sealed record WorldMapRegistered(string WorldMapId, string CampaignId, string ChatSessionId) : GameFlowEvent
    { public override string Type => "worldMap.registered"; }

    public sealed record WorldMapNodeSelected(string WorldMapId, string NodeId) : GameFlowEvent
    { public override string Type => "worldMap.node.selected"; }

    /// <summary>Clock advance event (turns under D1(a); blueprint carries minutes + clock).</summary>
    public sealed record CampaignClockAdvanced(string CampaignId, int Turns, int ClockTurn) : GameFlowEvent
    { public override string Type => "campaign.clock.advanced"; }

    public sealed record MapRuntimeLeaseRecorded(
        string MapInstanceId, string SessionId, string HeartbeatAt, int? Pid = null, string? StartedAt = null) : GameFlowEvent
    { public override string Type => "map.runtime.lease.recorded"; }

    public sealed record EncounterStarted(
        string EncounterId, string CampaignId, string ChatSessionId,
        EncounterSourceKind SourceKind, string? MapInstanceId = null) : GameFlowEvent
    { public override string Type => "encounter.started"; }

    public sealed record EncounterEnded(string EncounterId, string? ResultRef = null) : GameFlowEvent
    { public override string Type => "encounter.ended"; }

    public sealed record EncounterAbandoned(string EncounterId, string? Reason = null) : GameFlowEvent
    { public override string Type => "encounter.abandoned"; }
}
