using FusionRpg.Contracts;
using static FusionRpg.Core.GameFlow.GameFlowHelpers;
using static FusionRpg.Core.GameFlow.Handlers.CampaignHandlers;

namespace FusionRpg.Core.GameFlow.Handlers;

/// <summary>
/// World-map + campaign-clock + map-runtime-lease commands, ported from
/// blueprint `handlers/world.ts`. `advanceCampaignTime` becomes whole turns
/// under D1(a): 1..31 turns per call (the blueprint ceiling of 44640 minutes
/// is exactly 31 days).
/// </summary>
public static class WorldHandlers
{
    public static CommandResult RegisterWorldMap(GameFlowState state, GameFlowCommand.RegisterWorldMap command)
    {
        if (!IsNonEmptyString(command.WorldMapId) || !IsNonEmptyString(command.CampaignId)
            || !IsNonEmptyString(command.ChatSessionId) || !IsNonEmptyString(command.StartingNodeId)
            || !IsOptionalString(command.Source) || !IsOptionalString(command.SyncedAt))
        {
            return InvalidCommand("registerWorldMap requires worldMapId, campaignId, chatSessionId, startingNodeId and optional strings");
        }
        if (command.SourceRevision is < 0)
            return InvalidCommand("registerWorldMap sourceRevision must be an integer >= 0");
        if (command.Nodes is null || command.Nodes.Count == 0)
            return InvalidCommand("registerWorldMap requires a non-empty nodes array");
        var seenNodeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in command.Nodes)
        {
            if (!IsNonEmptyString(node.Id))
                return InvalidCommand("registerWorldMap nodes need non-empty id");
            if (!seenNodeIds.Add(node.Id))
                return InvalidCommand($"registerWorldMap duplicate node id \"{node.Id}\"");
            if (!IsOptionalString(node.Name) || !IsOptionalString(node.Kind) || !IsOptionalString(node.ParentId))
                return InvalidCommand("registerWorldMap nodes[].name/kind/parentId must be strings when provided");
            if (node.Links is not null)
            {
                if (node.Links.Any(link => !IsNonEmptyString(link)) || node.Links.Distinct(StringComparer.Ordinal).Count() != node.Links.Count)
                    return InvalidCommand("registerWorldMap nodes[].links must be unique non-empty strings");
            }
        }
        if (!seenNodeIds.Contains(command.StartingNodeId))
            return InvalidCommand("registerWorldMap startingNodeId must reference a node");

        if (!state.Campaigns.TryGetValue(command.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{command.CampaignId}\" not found",
                Details(("campaignId", command.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{command.CampaignId}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", command.CampaignId), ("state", CampaignStateName(campaign.State))));

        if (!state.ChatSessions.TryGetValue(command.ChatSessionId, out var session))
            return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session \"{command.ChatSessionId}\" not found",
                Details(("chatSessionId", command.ChatSessionId)));
        if (session.State == FsmChatSessionState.Closed)
            return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{command.ChatSessionId}\" is closed",
                Details(("chatSessionId", command.ChatSessionId)));
        if (session.CampaignId != command.CampaignId)
            return Refuse(GameFlowRefusalCodes.CampaignMismatch, $"Chat session \"{command.ChatSessionId}\" belongs to another campaign",
                Details(("chatSessionId", command.ChatSessionId), ("campaignId", command.CampaignId), ("sessionCampaignId", session.CampaignId)));

        state.WorldMaps.TryGetValue(command.WorldMapId, out var existing);
        if (existing is not null)
        {
            if (existing.CampaignId != command.CampaignId || existing.ChatSessionId != command.ChatSessionId)
                return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                    $"World map \"{command.WorldMapId}\" belongs to another campaign/chat session",
                    Details(("worldMapId", command.WorldMapId), ("campaignId", command.CampaignId), ("chatSessionId", command.ChatSessionId)));
            if (command.SourceRevision is not null && existing.SourceRevision is not null
                && command.SourceRevision.Value < existing.SourceRevision.Value)
            {
                return Refuse(GameFlowRefusalCodes.WorldMapRevisionStale,
                    $"World map \"{command.WorldMapId}\" sourceRevision {command.SourceRevision.Value} is older than {existing.SourceRevision.Value}",
                    Details(("worldMapId", command.WorldMapId), ("sourceRevision", command.SourceRevision.Value), ("currentSourceRevision", existing.SourceRevision.Value)));
            }
        }
        else if (state.WorldMaps.Values.Any(entry => entry.ChatSessionId == command.ChatSessionId))
        {
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{command.ChatSessionId}\" already has a world map",
                Details(("chatSessionId", command.ChatSessionId), ("worldMapId", command.WorldMapId)));
        }

        var next = CloneState(state);
        var maps = Mutable(next.WorldMaps);
        var prior = existing is not null ? next.WorldMaps[command.WorldMapId] : null;
        var currentNodeId = prior is not null && seenNodeIds.Contains(prior.CurrentNodeId)
            ? prior.CurrentNodeId
            : command.StartingNodeId;
        maps[command.WorldMapId] = new WorldMapNode(
            command.WorldMapId,
            command.CampaignId,
            command.ChatSessionId,
            command.Source ?? prior?.Source ?? "marinara",
            command.StartingNodeId,
            currentNodeId,
            command.Nodes.Select(node => new WorldMapLocationNode(
                node.Id, node.Name, node.Kind, node.ParentId,
                node.Links is null ? null : node.Links.ToArray())).ToArray(),
            command.SourceRevision,
            command.SyncedAt);
        return new CommandResult.Accepted(next with { WorldMaps = maps },
            new GameFlowEvent[] { new GameFlowEvent.WorldMapRegistered(command.WorldMapId, command.CampaignId, command.ChatSessionId) });
    }

    public static CommandResult SelectWorldNode(GameFlowState state, GameFlowCommand.SelectWorldNode command)
    {
        if (!IsNonEmptyString(command.WorldMapId) || !IsNonEmptyString(command.NodeId))
            return InvalidCommand("selectWorldNode requires non-empty worldMapId and nodeId");
        if (!state.WorldMaps.TryGetValue(command.WorldMapId, out var worldMap))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"World map \"{command.WorldMapId}\" not found",
                Details(("worldMapId", command.WorldMapId)));
        if (!worldMap.Nodes.Any(node => node.Id == command.NodeId))
            return Refuse(GameFlowRefusalCodes.WorldNodeNotFound, $"World node \"{command.NodeId}\" not found",
                Details(("worldMapId", command.WorldMapId), ("nodeId", command.NodeId)));
        if (!state.ChatSessions.TryGetValue(worldMap.ChatSessionId, out var session))
            return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session \"{worldMap.ChatSessionId}\" not found",
                Details(("chatSessionId", worldMap.ChatSessionId)));
        if (session.State == FsmChatSessionState.Closed)
            return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{session.Id}\" is closed",
                Details(("chatSessionId", session.Id)));
        if (session.State != FsmChatSessionState.InStory)
            return Refuse(GameFlowRefusalCodes.InvalidState,
                $"Cannot select world node while chat session is {ChatStateName(session.State)}",
                Details(("chatSessionId", session.Id), ("state", ChatStateName(session.State))));
        state.Authorities.TryGetValue(worldMap.ChatSessionId, out var binding);
        if (binding is null || binding.Holder.Kind != FsmAuthorityKind.Marinara)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{worldMap.ChatSessionId}\" must hold Marinara authority to select a world node",
                Details(("chatSessionId", worldMap.ChatSessionId), ("holder", binding?.Holder.Kind is FsmAuthorityKind k ? AuthorityKindName(k) : null)));
        if (worldMap.CurrentNodeId == command.NodeId)
            return InvalidCommand("selectWorldNode already selected this node");

        var next = CloneState(state);
        var maps = Mutable(next.WorldMaps);
        maps[command.WorldMapId] = worldMap with { CurrentNodeId = command.NodeId };
        return new CommandResult.Accepted(next with { WorldMaps = maps },
            new GameFlowEvent[] { new GameFlowEvent.WorldMapNodeSelected(command.WorldMapId, command.NodeId) });
    }

    public static CommandResult AdvanceCampaignTime(GameFlowState state, GameFlowCommand.AdvanceCampaignTime command)
    {
        if (!IsNonEmptyString(command.CampaignId))
            return InvalidCommand("advanceCampaignTime requires a non-empty campaignId");
        if (command.Turns < 1 || command.Turns > 31)
            return InvalidCommand("advanceCampaignTime turns must be an integer 1..31");
        if (!state.Campaigns.TryGetValue(command.CampaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{command.CampaignId}\" not found",
                Details(("campaignId", command.CampaignId)));
        if (campaign.State != FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{command.CampaignId}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", command.CampaignId), ("state", CampaignStateName(campaign.State))));

        var next = CloneState(state);
        var campaigns = Mutable(next.Campaigns);
        var clockTurn = (campaign.ClockTurn ?? 0) + command.Turns;
        campaigns[command.CampaignId] = campaign with { ClockTurn = clockTurn };
        return new CommandResult.Accepted(next with { Campaigns = campaigns },
            new GameFlowEvent[] { new GameFlowEvent.CampaignClockAdvanced(command.CampaignId, command.Turns, clockTurn) });
    }

    public static CommandResult RecordMapRuntimeLease(GameFlowState state, GameFlowCommand.RecordMapRuntimeLease command)
    {
        if (!IsNonEmptyString(command.MapInstanceId) || !IsNonEmptyString(command.SessionId) || !IsNonEmptyString(command.HeartbeatAt))
            return InvalidCommand("recordMapRuntimeLease requires mapInstanceId, sessionId and heartbeatAt");
        if (command.Pid is < 0)
            return InvalidCommand("recordMapRuntimeLease pid must be an integer >= 0");
        if (!IsOptionalString(command.StartedAt))
            return InvalidCommand("recordMapRuntimeLease startedAt must be a string");
        if (!state.MapInstances.TryGetValue(command.MapInstanceId, out var map))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{command.MapInstanceId}\" not found",
                Details(("mapInstanceId", command.MapInstanceId)));
        if (map.State != FsmMapInstanceState.RunningVcmi)
            return Refuse(GameFlowRefusalCodes.MapNotReady,
                $"Map instance \"{command.MapInstanceId}\" is {MapStateName(map.State)}; runtime lease requires running_vcmi",
                Details(("mapInstanceId", command.MapInstanceId), ("state", MapStateName(map.State))));
        var session = FindSessionForMap(state, command.MapInstanceId, FsmChatSessionState.SuspendedWhileMapActive);
        if (session is null)
            return Refuse(GameFlowRefusalCodes.HandoffNotFound, $"No active map session for map \"{command.MapInstanceId}\"",
                Details(("mapInstanceId", command.MapInstanceId)));

        state.Authorities.TryGetValue(session.Id, out var binding);
        var encounter = ActiveEncounterForMap(state, command.MapInstanceId);
        var holderMatchesMap = binding?.Holder is AuthorityHolder.MapInstance hm && hm.MapInstanceId == command.MapInstanceId;
        var holderMatchesEncounter = binding?.Holder is AuthorityHolder.Encounter he && encounter is not null && he.EncounterId == encounter.Id;
        if (binding is null || (!holderMatchesMap && !holderMatchesEncounter))
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Chat session \"{session.Id}\" does not hold map/active encounter authority for \"{command.MapInstanceId}\"",
                Details(("chatSessionId", session.Id), ("mapInstanceId", command.MapInstanceId), ("holder", HolderName(binding?.Holder))));
        if (map.Runtime is not null && map.Runtime.SessionId != command.SessionId)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Map \"{command.MapInstanceId}\" runtime lease belongs to another session",
                Details(("mapInstanceId", command.MapInstanceId), ("holderSessionId", map.Runtime.SessionId), ("sessionId", command.SessionId)));

        var next = CloneState(state);
        var maps = Mutable(next.MapInstances);
        maps[command.MapInstanceId] = map with
        {
            Runtime = new MapInstanceRuntimeLease(command.SessionId, command.HeartbeatAt, command.Pid, command.StartedAt),
        };
        return new CommandResult.Accepted(next with { MapInstances = maps },
            new GameFlowEvent[]
            {
                new GameFlowEvent.MapRuntimeLeaseRecorded(
                    command.MapInstanceId, command.SessionId, command.HeartbeatAt, command.Pid, command.StartedAt),
            });
    }

    public static CommandResult HeartbeatMapRuntime(GameFlowState state, GameFlowCommand.HeartbeatMapRuntime command)
    {
        if (!IsNonEmptyString(command.MapInstanceId) || !IsNonEmptyString(command.SessionId) || !IsNonEmptyString(command.HeartbeatAt))
            return InvalidCommand("heartbeatMapRuntime requires mapInstanceId, sessionId and heartbeatAt");
        if (!state.MapInstances.TryGetValue(command.MapInstanceId, out var map))
            return Refuse(GameFlowRefusalCodes.MapNotFound, $"Map instance \"{command.MapInstanceId}\" not found",
                Details(("mapInstanceId", command.MapInstanceId)));
        if (map.State != FsmMapInstanceState.RunningVcmi)
            return Refuse(GameFlowRefusalCodes.MapNotReady,
                $"Map instance \"{command.MapInstanceId}\" is {MapStateName(map.State)}; heartbeat requires running_vcmi",
                Details(("mapInstanceId", command.MapInstanceId), ("state", MapStateName(map.State))));
        if (map.Runtime is null || map.Runtime.SessionId != command.SessionId)
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Map \"{command.MapInstanceId}\" runtime lease does not match session \"{command.SessionId}\"",
                Details(("mapInstanceId", command.MapInstanceId), ("runtimeSessionId", map.Runtime?.SessionId), ("sessionId", command.SessionId)));

        var session = FindSessionForMap(state, command.MapInstanceId, FsmChatSessionState.SuspendedWhileMapActive);
        AuthorityBinding? binding = null;
        if (session is not null) state.Authorities.TryGetValue(session.Id, out binding);
        var encounter = ActiveEncounterForMap(state, command.MapInstanceId);
        var holderMatchesMap = binding?.Holder is AuthorityHolder.MapInstance hm && hm.MapInstanceId == command.MapInstanceId;
        var holderMatchesEncounter = binding?.Holder is AuthorityHolder.Encounter he && encounter is not null && he.EncounterId == encounter.Id;
        if (session is null || binding is null || (!holderMatchesMap && !holderMatchesEncounter))
            return Refuse(GameFlowRefusalCodes.AuthorityConflict,
                $"Map \"{command.MapInstanceId}\" is not held by its active map session/encounter",
                Details(("mapInstanceId", command.MapInstanceId), ("sessionId", command.SessionId)));
        if (map.Runtime.HeartbeatAt == command.HeartbeatAt)
            return InvalidCommand("heartbeatMapRuntime heartbeatAt is unchanged");

        var next = CloneState(state);
        var maps = Mutable(next.MapInstances);
        maps[command.MapInstanceId] = map with { Runtime = map.Runtime with { HeartbeatAt = command.HeartbeatAt } };
        return new CommandResult.Accepted(next with { MapInstances = maps }, Array.Empty<GameFlowEvent>());
    }

    internal static string? HolderName(AuthorityHolder? holder) =>
        holder is null ? null : AuthorityKindName(holder.Kind);
}
