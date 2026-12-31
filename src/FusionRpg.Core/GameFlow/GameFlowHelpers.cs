using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.GameFlow;

/// <summary>Reducer helpers, ported 1:1 from blueprint `reducer-helpers.ts`.</summary>
public static class GameFlowHelpers
{
    public static bool IsNonEmptyString(string? value) => !string.IsNullOrWhiteSpace(value);

    public static bool IsOptionalString(string? value) => value is null || value.GetType() == typeof(string);

    public static CommandResult Refuse(string code, string message, IReadOnlyDictionary<string, JsonNode?>? details = null) =>
        new CommandResult.Refused(new GameFlowRefusal(code, message, details));

    public static CommandResult InvalidCommand(string message) => Refuse(GameFlowRefusalCodes.InvalidCommand, message);

    public static CommandResult InvalidTransition(string node, string id, string from, string to) =>
        Refuse(GameFlowRefusalCodes.InvalidTransition,
            $"Invalid {node} transition for \"{id}\": {from} → {to}",
            Details(("node", node), ("id", id), ("from", from), ("to", to)));

    public static GameFlowState CloneState(GameFlowState state) => state.DeepCopy();

    public static IReadOnlyDictionary<string, JsonNode?>? CampaignBusyDetails(GameFlowState state, string campaignId)
    {
        foreach (var map in state.MapInstances.Values)
        {
            if (map.CampaignId == campaignId &&
                (map.State == FsmMapInstanceState.Preparing || map.State == FsmMapInstanceState.RunningVcmi))
            {
                return Details(("mapInstanceId", map.Id), ("mapState", MapStateName(map.State)));
            }
        }
        foreach (var session in state.ChatSessions.Values)
        {
            if (session.CampaignId == campaignId &&
                (session.State == FsmChatSessionState.HandoffPending || session.State == FsmChatSessionState.SuspendedWhileMapActive))
            {
                return Details(("chatSessionId", session.Id), ("sessionState", ChatStateName(session.State)));
            }
        }
        foreach (var encounter in state.Encounters.Values)
        {
            if (encounter.CampaignId == campaignId && encounter.State == EncounterState.Active)
                return Details(("encounterId", encounter.Id), ("encounterState", "active"));
        }
        return null;
    }

    public static ChatSessionNode? FindSessionForMap(GameFlowState state, string mapInstanceId, FsmChatSessionState? requiredState = null) =>
        state.ChatSessions.Values.FirstOrDefault(session =>
            session.ActiveMapInstanceId == mapInstanceId &&
            (requiredState is null || session.State == requiredState.Value));

    public static WorldMapNode? WorldMapForChat(GameFlowState state, string campaignId, string chatSessionId) =>
        state.WorldMaps.Values.FirstOrDefault(map => map.CampaignId == campaignId && map.ChatSessionId == chatSessionId);

    public static bool WorldMapHasNode(GameFlowState state, string campaignId, string nodeId) =>
        state.WorldMaps.Values.Any(map => map.CampaignId == campaignId && map.Nodes.Any(n => n.Id == nodeId));

    public static WorldMapNode? WorldMapForNode(GameFlowState state, string campaignId, string chatSessionId, string nodeId) =>
        state.WorldMaps.Values.FirstOrDefault(map =>
            map.CampaignId == campaignId && map.ChatSessionId == chatSessionId && map.Nodes.Any(n => n.Id == nodeId));

    public static EncounterNode? ActiveEncounterForCampaign(GameFlowState state, string campaignId) =>
        state.Encounters.Values.FirstOrDefault(e => e.State == EncounterState.Active && e.CampaignId == campaignId);

    public static EncounterNode? ActiveEncounterForMap(GameFlowState state, string mapInstanceId) =>
        state.Encounters.Values.FirstOrDefault(e => e.State == EncounterState.Active && e.MapInstanceId == mapInstanceId);

    public static AuthorityHolder HolderForMap(string mapInstanceId) => new AuthorityHolder.MapInstance(mapInstanceId);

    public static AuthorityHolder CopyHolder(AuthorityHolder holder) => holder switch
    {
        AuthorityHolder.MapInstance m => new AuthorityHolder.MapInstance(m.MapInstanceId),
        AuthorityHolder.Encounter e => new AuthorityHolder.Encounter(e.EncounterId),
        AuthorityHolder.Marinara => new AuthorityHolder.Marinara(),
        AuthorityHolder.Suspended => new AuthorityHolder.Suspended(),
        _ => new AuthorityHolder.None(),
    };

    internal static Dictionary<string, JsonNode?> Details(params (string Key, object? Value)[] entries)
    {
        var result = new Dictionary<string, JsonNode?>();
        foreach (var (key, value) in entries)
        {
            result[key] = value switch
            {
                null => null,
                string s => JsonValue.Create(s),
                int i => JsonValue.Create(i),
                long l => JsonValue.Create(l),
                bool b => JsonValue.Create(b),
                JsonNode node => node,
                _ => JsonValue.Create(value.ToString()),
            };
        }
        return result;
    }

    internal static string MapStateName(FsmMapInstanceState state) => state switch
    {
        FsmMapInstanceState.Defined => "defined",
        FsmMapInstanceState.Preparing => "preparing",
        FsmMapInstanceState.RunningVcmi => "running_vcmi",
        FsmMapInstanceState.Suspended => "suspended",
        FsmMapInstanceState.Completed => "completed",
        _ => "abandoned",
    };

    internal static string ChatStateName(FsmChatSessionState state) => state switch
    {
        FsmChatSessionState.InStory => "in_story",
        FsmChatSessionState.HandoffPending => "handoff_pending",
        FsmChatSessionState.SuspendedWhileMapActive => "suspended_while_map_active",
        _ => "closed",
    };

    internal static string CampaignStateName(FsmCampaignState state) => state switch
    {
        FsmCampaignState.Created => "created",
        FsmCampaignState.Active => "active",
        FsmCampaignState.Suspended => "suspended",
        _ => "ended",
    };

    internal static string AuthorityKindName(FsmAuthorityKind kind) => kind switch
    {
        FsmAuthorityKind.Marinara => "marinara",
        FsmAuthorityKind.MapInstance => "mapInstance",
        FsmAuthorityKind.Encounter => "encounter",
        FsmAuthorityKind.Suspended => "suspended",
        _ => "none",
    };
}
