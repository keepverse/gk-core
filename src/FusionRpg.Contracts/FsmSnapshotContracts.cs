namespace FusionRpg.Contracts;

/// <summary>
/// Read-only FSM snapshot contracts, ported 1:1 from blueprint
/// `rpg-contracts/src/fsm.ts`. These unions mirror Game-Flow's public
/// states; transition tables and writes remain owned by the FSM core —
/// this is only a read projection. Chat-session ownership per D4: the chat
/// session lifecycle is Marinara-owned; Keepverse binds only the FSM part
/// exposed here. Recorded adaptation vs blueprint text: `clockMinutes`
/// becomes `ClockTurn` under the D1(a) whole-turn clock decision.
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

/// <summary>
/// Snapshot lookup key; exactly one id flavour is set per kind. The private
/// constructor makes the factories the only construction path, so the
/// exactly-one-id invariant is enforced by the type (W1 auditor Major #3).
/// </summary>
public sealed class FsmSnapshotQuery
{
    private FsmSnapshotQuery(FsmSnapshotQueryKind by, string? chatId, string? chatSessionId, string? campaignId)
    {
        By = by;
        ChatId = chatId;
        ChatSessionId = chatSessionId;
        CampaignId = campaignId;
    }

    public FsmSnapshotQueryKind By { get; }
    public string? ChatId { get; }
    public string? ChatSessionId { get; }
    public string? CampaignId { get; }

    public static FsmSnapshotQuery ByChat(string chatId) => new(FsmSnapshotQueryKind.Chat, chatId, null, null);
    public static FsmSnapshotQuery BySession(string chatSessionId) => new(FsmSnapshotQueryKind.Session, null, chatSessionId, null);
    public static FsmSnapshotQuery ByCampaign(string campaignId) => new(FsmSnapshotQueryKind.Campaign, null, null, campaignId);
}

/// <summary>Read-only port; no implementation in this assembly opens the database.</summary>
public interface FsmSnapshotPort
{
    Task<ReadResult<FsmSnapshot>> ReadSnapshotAsync(FsmSnapshotQuery query);
}
