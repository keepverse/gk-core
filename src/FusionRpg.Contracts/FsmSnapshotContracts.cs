namespace FusionRpg.Contracts;

/// <summary>
/// Read-only FSM snapshot contracts, ported 1:1 from blueprint
/// `rpg-contracts/src/fsm.ts`. These unions mirror Game-Flow's public
/// states; transition tables and writes remain owned by the FSM core —
/// this is only a read projection. Chat-session ownership per D4: the chat
/// session lifecycle is Marinara-owned; Keepverse binds only the FSM part
/// exposed here.
/// </summary>
public enum FsmCampaignState
{
    Created,
    Active,
    Suspended,
    Ended,
}

public enum FsmChatSessionState
{
    InStory,
    HandoffPending,
    SuspendedWhileMapActive,
    Closed,
}

public enum FsmMapInstanceState
{
    Defined,
    Preparing,
    RunningVcmi,
    Suspended,
    Completed,
    Abandoned,
}

public enum FsmAuthorityKind
{
    Marinara,
    MapInstance,
    Encounter,
    Suspended,
    None,
}

public sealed record FsmAuthorityView(
    FsmAuthorityKind Kind,
    string? MapInstanceId = null,
    string? EncounterId = null);

public sealed record FsmSnapshot(
    int SchemaVersion,
    string CampaignId,
    FsmCampaignState? CampaignState = null,
    string? ChatId = null,
    string? ChatSessionId = null,
    FsmChatSessionState? ChatSessionState = null,
    FsmAuthorityView? Authority = null,
    string? ActiveMapInstanceId = null,
    FsmMapInstanceState? MapInstanceState = null,
    string? ActiveEncounterId = null,
    string? CurrentWorldNodeId = null,
    int? ClockTurn = null,
    IReadOnlyList<string>? AttachedCharacterIds = null);

public enum FsmSnapshotQueryKind
{
    Chat,
    Session,
    Campaign,
}

/// <summary>Snapshot lookup key; exactly one id flavour is set per kind.</summary>
public sealed record FsmSnapshotQuery(
    FsmSnapshotQueryKind By,
    string? ChatId = null,
    string? ChatSessionId = null,
    string? CampaignId = null)
{
    public static FsmSnapshotQuery ByChat(string chatId) => new(FsmSnapshotQueryKind.Chat, ChatId: chatId);
    public static FsmSnapshotQuery BySession(string chatSessionId) => new(FsmSnapshotQueryKind.Session, ChatSessionId: chatSessionId);
    public static FsmSnapshotQuery ByCampaign(string campaignId) => new(FsmSnapshotQueryKind.Campaign, CampaignId: campaignId);
}

/// <summary>Read-only port; no implementation in this assembly opens the database.</summary>
public interface FsmSnapshotPort
{
    Task<ReadResult<FsmSnapshot>> ReadSnapshotAsync(FsmSnapshotQuery query);
}
