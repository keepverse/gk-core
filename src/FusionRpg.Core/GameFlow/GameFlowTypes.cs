using FusionRpg.Contracts;

namespace FusionRpg.Core.GameFlow;

/// <summary>
/// Game-Flow aggregate types, ported from blueprint `game-flow-engine/src/types.ts`.
/// State enums are the W1 `Fsm*` enums from FusionRpg.Contracts (single
/// vocabulary — no parallel state enums). Under D1(a) the campaign clock is
/// whole turns (`ClockTurn`), never minutes.
/// </summary>
public sealed record ChatRef(string ChatId, string? BranchId = null);

public sealed record CampaignNode(string Id, FsmCampaignState State, string? Title = null, int? ClockTurn = null);

public sealed record ChatSessionNode(
    string Id,
    string CampaignId,
    FsmChatSessionState State,
    ChatRef ChatRef,
    IReadOnlyList<string> CharacterIds,
    string? ActiveMapInstanceId);

public sealed record MapInstanceRuntimeLease(
    string SessionId,
    string HeartbeatAt,
    int? Pid = null,
    string? StartedAt = null);

public sealed record MapInstanceNode(
    string Id,
    string CampaignId,
    FsmMapInstanceState State,
    string MapRef,
    string? WorldRef = null,
    string? SaveRef = null,
    string? HeroTemplateRef = null,
    MapInstanceRuntimeLease? Runtime = null);

public sealed record WorldMapLocationNode(
    string Id,
    string? Name = null,
    string? Kind = null,
    string? ParentId = null,
    IReadOnlyList<string>? Links = null);

public sealed record WorldMapNode(
    string Id,
    string CampaignId,
    string ChatSessionId,
    string Source,
    string StartingNodeId,
    string CurrentNodeId,
    IReadOnlyList<WorldMapLocationNode> Nodes,
    long? SourceRevision = null,
    string? SyncedAt = null);

public enum PartyMemberRole { Protagonist, Companion, NpcAlly }
public enum PartyMemberStatus { Available, Resting, Downed, Unavailable }
public enum PartyControlMode { Player, Ai }

public sealed record PartyMemberNode(
    string CharacterId,
    PartyMemberRole Role,
    bool Active,
    PartyControlMode Control,
    PartyMemberStatus Status);

public sealed record PartyNode(
    string Id,
    string CampaignId,
    long Revision,
    IReadOnlyList<PartyMemberNode> Members,
    string? ChatSessionId = null,
    string? LeaderCharacterId = null,
    IReadOnlyList<string?>? FormationSlots = null);

public enum EncounterState { Active, Ended, Abandoned }

public enum EncounterSourceKind { VisualNovel, EventTrigger, MapInstance, ChatSession, Standalone }

/// <summary>Authority return holder (blueprint `AuthorityHolder` discriminated union).</summary>
public abstract record AuthorityHolder
{
    public abstract FsmAuthorityKind Kind { get; }

    public sealed record Marinara : AuthorityHolder
    {
        public override FsmAuthorityKind Kind => FsmAuthorityKind.Marinara;
    }

    public sealed record MapInstance(string MapInstanceId) : AuthorityHolder
    {
        public override FsmAuthorityKind Kind => FsmAuthorityKind.MapInstance;
    }

    public sealed record Encounter(string EncounterId) : AuthorityHolder
    {
        public override FsmAuthorityKind Kind => FsmAuthorityKind.Encounter;
    }

    public sealed record Suspended : AuthorityHolder
    {
        public override FsmAuthorityKind Kind => FsmAuthorityKind.Suspended;
    }

    public sealed record None : AuthorityHolder
    {
        public override FsmAuthorityKind Kind => FsmAuthorityKind.None;
    }
}

public sealed record EncounterNode(
    string Id,
    string CampaignId,
    EncounterSourceKind SourceKind,
    EncounterState State,
    AuthorityHolder ReturnHolder,
    string? ChatSessionId = null,
    string? MapInstanceId = null,
    string? SourceRef = null,
    string? SpecDigest = null,
    string? ResultRef = null);

public sealed record AuthorityBinding(string ChatSessionId, AuthorityHolder Holder);

/// <summary>Pure aggregate document (blueprint `GameFlowState`).</summary>
public sealed record GameFlowState(
    IReadOnlyDictionary<string, CampaignNode> Campaigns,
    IReadOnlyDictionary<string, ChatSessionNode> ChatSessions,
    IReadOnlyDictionary<string, MapInstanceNode> MapInstances,
    IReadOnlyDictionary<string, WorldMapNode> WorldMaps,
    IReadOnlyDictionary<string, PartyNode> Parties,
    IReadOnlyDictionary<string, EncounterNode> Encounters,
    IReadOnlyDictionary<string, AuthorityBinding> Authorities)
{
    public static GameFlowState Empty() => new(
        new Dictionary<string, CampaignNode>(),
        new Dictionary<string, ChatSessionNode>(),
        new Dictionary<string, MapInstanceNode>(),
        new Dictionary<string, WorldMapNode>(),
        new Dictionary<string, PartyNode>(),
        new Dictionary<string, EncounterNode>(),
        new Dictionary<string, AuthorityBinding>());

    /// <summary>Deep copy for handler mutation (blueprint `cloneState` = structuredClone).</summary>
    public GameFlowState DeepCopy() => new(
        Campaigns.ToDictionary(kv => kv.Key, kv => kv.Value with { }, StringComparer.Ordinal),
        ChatSessions.ToDictionary(kv => kv.Key, kv => kv.Value with
        {
            CharacterIds = kv.Value.CharacterIds.ToArray(),
            ChatRef = kv.Value.ChatRef with { },
        }, StringComparer.Ordinal),
        MapInstances.ToDictionary(kv => kv.Key, kv => kv.Value with { Runtime = kv.Value.Runtime is null ? null : kv.Value.Runtime with { } }, StringComparer.Ordinal),
        WorldMaps.ToDictionary(kv => kv.Key, kv => kv.Value with
        {
            Nodes = kv.Value.Nodes.Select(n => n with { Links = n.Links?.ToArray() }).ToArray(),
        }, StringComparer.Ordinal),
        Parties.ToDictionary(kv => kv.Key, kv => kv.Value with
        {
            Members = kv.Value.Members.Select(m => m with { }).ToArray(),
            FormationSlots = kv.Value.FormationSlots?.ToArray(),
        }, StringComparer.Ordinal),
        Encounters.ToDictionary(kv => kv.Key, kv => kv.Value with { ReturnHolder = GameFlowHelpers.CopyHolder(kv.Value.ReturnHolder) }, StringComparer.Ordinal),
        Authorities.ToDictionary(kv => kv.Key, kv => kv.Value with { Holder = GameFlowHelpers.CopyHolder(kv.Value.Holder) }, StringComparer.Ordinal));
}

/// <summary>Refusal codes (blueprint `GameFlowRefusalCode`, verbatim).</summary>
public static class GameFlowRefusalCodes
{
    public const string InvalidState = "invalid_state";
    public const string InvalidCommand = "invalid_command";
    public const string CampaignNotFound = "campaign_not_found";
    public const string CampaignAlreadyExists = "campaign_already_exists";
    public const string CampaignNotActive = "campaign_not_active";
    public const string CampaignBusy = "campaign_busy";
    public const string SessionNotFound = "session_not_found";
    public const string SessionAlreadyExists = "session_already_exists";
    public const string SessionClosed = "session_closed";
    public const string MapNotFound = "map_not_found";
    public const string MapAlreadyExists = "map_already_exists";
    public const string CampaignMismatch = "campaign_mismatch";
    public const string InvalidTransition = "invalid_transition";
    public const string AuthorityConflict = "authority_conflict";
    public const string HandoffNotFound = "handoff_not_found";
    public const string MapNotReady = "map_not_ready";
    public const string MapBusy = "map_busy";
    public const string MapRunning = "map_running";
    public const string CharacterAlreadyAttached = "character_already_attached";
    public const string CharacterBusy = "character_busy";
    public const string EncounterNotFound = "encounter_not_found";
    public const string EncounterAlreadyExists = "encounter_already_exists";
    public const string EncounterNotActive = "encounter_not_active";
    public const string WorldMapRevisionStale = "world_map_revision_stale";
    public const string WorldNodeNotFound = "world_node_not_found";
    public const string ChatRefBusy = "chat_ref_busy";
    public const string PartyNotFound = "party_not_found";
    public const string PartyAlreadyExists = "party_already_exists";
    public const string PartyMemberNotFound = "party_member_not_found";
    public const string PartyMemberAlreadyExists = "party_member_already_exists";
    public const string PartyMemberNotAttached = "party_member_not_attached";
    public const string PartyLeaderInactive = "party_leader_inactive";
    public const string EncounterActive = "encounter_active";
}

/// <summary>Reducer refusal (blueprint `GameFlowRefusal`).</summary>
public sealed record GameFlowRefusal(string Code, string Message, IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonNode?>? Details = null);

/// <summary>Reducer result (blueprint `CommandResult`).</summary>
public abstract record CommandResult
{
    public sealed record Accepted(GameFlowState NextState, IReadOnlyList<GameFlowEvent> Events) : CommandResult;
    public sealed record Refused(GameFlowRefusal Refusal) : CommandResult
    {
        public IReadOnlyList<GameFlowEvent> Events => Array.Empty<GameFlowEvent>();
    }
}
