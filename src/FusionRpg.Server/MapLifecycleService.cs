using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.MapBridge;
using FusionRpg.Data.Kernel;

namespace FusionRpg.Server;

/// <summary>
/// W9 canonical map lifecycle orchestration over existing GameFlow commands
/// (ADR-0072): enter/attach, prepare/handoff/runtime start, D4 resume=regeneration,
/// exit suspend/complete/abandon and end-session ordering. Never mutates state
/// directly; every transition is a canonical GameFlow command with receipts and
/// session/authority invariants preserved.
/// </summary>
public sealed class MapLifecycleService
{
    public sealed record MapLifecycleView(
        string MapInstanceId,
        string State,
        bool Regenerate,
        bool Tickable,
        string? SaveRef,
        string? ChatSessionId = null);

    readonly GameFlowStore _flow;

    public MapLifecycleService(GameFlowStore flow)
    {
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
    }

    static Refusal Refuse(string code, string message) => new(code, message);

    static ReceiptRef ToRef(Receipt receipt) =>
        new(receipt.ReceiptId, receipt.RequestId, receipt.IntentHash, receipt.Profile);

    static ReceiptRef Synthetic(string tag, string requestId) =>
        new($"rc:{tag}:{requestId}", requestId, tag, null);

    public bool IsTickable(string? mapInstanceId)
    {
        if (string.IsNullOrWhiteSpace(mapInstanceId)) return false;
        var state = _flow.GetState();
        if (!state.MapInstances.TryGetValue(mapInstanceId, out var map)) return false;
        var session = state.ChatSessions.Values.FirstOrDefault(s => s.ActiveMapInstanceId == mapInstanceId);
        var sessionActive = session is not null && session.State == FsmChatSessionState.SuspendedWhileMapActive;
        var liveLease = map.Runtime is not null;
        return MapLifecycleCore.TickingAllowed(map.State, sessionActive, liveLease);
    }

    public MapLifecycleView? CurrentView(string? mapInstanceId, bool regenerate = false)
    {
        if (string.IsNullOrWhiteSpace(mapInstanceId)) return null;
        var state = _flow.GetState();
        if (!state.MapInstances.TryGetValue(mapInstanceId, out var map)) return null;
        return new MapLifecycleView(mapInstanceId, MapLifecycleCore.Wire(map.State), regenerate,
            IsTickable(mapInstanceId), map.SaveRef,
            state.ChatSessions.Values.FirstOrDefault(s => s.ActiveMapInstanceId == mapInstanceId)?.Id);
    }

    (MutationResult<MapLifecycleView>? Refusal, ReceiptRef? Receipt, GameFlowState? FinalState, bool Replayed) ApplyCommands(
        string requestId, IReadOnlyList<GameFlowCommand> commands)
    {
        var commit = _flow.ApplyCommands(commands, new GameFlowCommitOptions { RequestId = requestId });
        if (commit is GameFlowCommitResult.Refused refused)
        {
            return (MutationResult<MapLifecycleView>.Refused(
                new Refusal(refused.Refusal.Code, refused.Refusal.Message, refused.Refusal.Details),
                refused.Receipt is null ? null : ToRef(refused.Receipt)), null, null, false);
        }
        if (commit is not GameFlowCommitResult.Committed committed)
            return (MutationResult<MapLifecycleView>.Refused(Refuse("invalid_request", "unknown commit result")), null, null, false);
        return (null, ToRef(committed.Receipt), committed.State, committed.Status == "replayed");
    }

    static void ValidateScope(OperationContext context, ChatSessionNode session)
    {
        if (string.IsNullOrWhiteSpace(context.CampaignId) || context.CampaignId != session.CampaignId)
            throw new MapScopeException("scope_mismatch",
                $"context campaignId \"{context.CampaignId ?? "(missing)"}\" does not match chat session campaignId \"{session.CampaignId}\" (fail closed)");
        if (!string.IsNullOrWhiteSpace(context.ChatSessionId) && context.ChatSessionId != session.Id)
            throw new MapScopeException("scope_mismatch",
                $"context chatSessionId \"{context.ChatSessionId}\" does not match target chat session \"{session.Id}\" (fail closed)");
    }

    sealed class MapScopeException : Exception
    {
        public string Code { get; }
        public MapScopeException(string code, string message) : base(message) { Code = code; }
    }

    public Task<MutationResult<MapLifecycleView>> EnterAsync(
        string chatSessionId, string mapInstanceId, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(chatSessionId) || string.IsNullOrWhiteSpace(mapInstanceId))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("invalid_request", "enter requires chatSessionId and mapInstanceId")));
        if (string.IsNullOrWhiteSpace(context.CampaignId))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("scope_mismatch", "context campaignId is required (fail closed)")));
        if (!string.IsNullOrWhiteSpace(context.ChatSessionId) && context.ChatSessionId != chatSessionId)
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("scope_mismatch", $"context chatSessionId \"{context.ChatSessionId}\" does not match target chat session \"{chatSessionId}\" (fail closed)")));
        var state = _flow.GetState();
        if (!state.ChatSessions.TryGetValue(chatSessionId, out var session))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("chat_session_not_found", $"Chat session \"{chatSessionId}\" not found")));
        try { ValidateScope(context, session); }
        catch (MapScopeException ex)
        {
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(Refuse(ex.Code, ex.Message)));
        }
        if (!state.MapInstances.TryGetValue(mapInstanceId, out var map))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("map_not_found", $"Map instance \"{mapInstanceId}\" not found")));
        if (map.CampaignId != session.CampaignId)
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("campaign_mismatch", $"Map instance \"{mapInstanceId}\" belongs to campaign \"{map.CampaignId}\", not \"{session.CampaignId}\"")));
        var opRequestId = $"{context.RequestId}:enter";
        if (_flow.GetReceipt(opRequestId) is { } existingReceipt)
        {
            var current = CurrentView(mapInstanceId) ?? new MapLifecycleView(mapInstanceId, MapLifecycleCore.Wire(map.State), false, false, map.SaveRef, chatSessionId);
            return Task.FromResult(MutationResult<MapLifecycleView>.Replayed(
                current with { ChatSessionId = chatSessionId }, ToRef(existingReceipt)));
        }
        var sessionActive = session.ActiveMapInstanceId == mapInstanceId && session.State == FsmChatSessionState.SuspendedWhileMapActive;
        var plan = MapLifecycleCore.EntryPlan(map.State, sessionActive, map.Runtime is not null);
        if (!(plan["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var ok) && ok))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse(Str(plan["code"]), Str(plan["message"]))));
        var action = Str(plan["action"]);
        if (action == "attach")
        {
            var view = CurrentView(mapInstanceId)!;
            return Task.FromResult(MutationResult<MapLifecycleView>.Replayed(view,
                Synthetic("map-enter-attach", context.RequestId)));
        }
        var preCommands = new List<GameFlowCommand>();
        var enterCommands = new List<GameFlowCommand>();
        var regenerate = false;
        if (action == "continue_prepare")
        {
            if (session.State != FsmChatSessionState.HandoffPending)
                return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                    Refuse("invalid_state", $"map {MapLifecycleCore.Wire(map.State)} requires a pending handoff session")));
            enterCommands.Add(new GameFlowCommand.StartMapRuntime(mapInstanceId));
            regenerate = false;
        }
        else
        {
            // InStory/Marinara requires RequestMapHandoff; a suspended session must first
            // leave the active map cleanly through canonical SuspendMap/ReturnToStory.
            var projectedSessionState = session.State;
            var projectedMapState = map.State;
            if (projectedSessionState == FsmChatSessionState.SuspendedWhileMapActive)
            {
                state.Authorities.TryGetValue(chatSessionId, out var binding);
                if (map.State == FsmMapInstanceState.RunningVcmi)
                {
                    if (binding?.Holder is not AuthorityHolder.MapInstance held || held.MapInstanceId != mapInstanceId)
                        return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                            Refuse("authority_conflict", $"Chat session \"{chatSessionId}\" does not hold map authority")));
                    preCommands.Add(new GameFlowCommand.SuspendMap(mapInstanceId));
                    projectedMapState = FsmMapInstanceState.Suspended;
                }
                else if (map.State != FsmMapInstanceState.Suspended)
                    return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                        Refuse("invalid_state", $"cannot re-enter map from state {MapLifecycleCore.Wire(map.State)}")));
                preCommands.Add(new GameFlowCommand.ReturnToStory(chatSessionId));
                projectedSessionState = FsmChatSessionState.InStory;
            }
            if (projectedSessionState != FsmChatSessionState.HandoffPending)
            {
                if (projectedSessionState != FsmChatSessionState.InStory)
                    return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                        Refuse("invalid_state", $"chat session state {projectedSessionState} cannot request a map handoff")));
                if (projectedMapState is not (FsmMapInstanceState.Defined or FsmMapInstanceState.Suspended))
                    return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                        Refuse("invalid_state", $"map state {MapLifecycleCore.Wire(map.State)} cannot start a handoff from story")));
                enterCommands.Add(new GameFlowCommand.RequestMapHandoff(chatSessionId, mapInstanceId));
            }
            regenerate = action == "regenerate" || projectedMapState == FsmMapInstanceState.Suspended;
            enterCommands.Add(new GameFlowCommand.StartMapRuntime(mapInstanceId, regenerate));
        }
        // Atomicity/prevalidation: simulate the full command sequence on the pure reducer
        // before committing anything, so a later refusal leaves no partial lifecycle state.
        var simulated = _flow.GetState();
        foreach (var command in preCommands.Concat(enterCommands))
        {
            var result = GameFlowReducer.ApplyCommand(simulated, command);
            if (result is CommandResult.Refused refused)
                return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                    new Refusal(refused.Refusal.Code, refused.Refusal.Message, refused.Refusal.Details)));
            simulated = ((CommandResult.Accepted)result).NextState;
        }
        if (preCommands.Count > 0)
        {
            var left = ApplyCommands($"{opRequestId}:leave", preCommands);
            if (left.Refusal is not null) return Task.FromResult(left.Refusal);
        }
        var applied = ApplyCommands(opRequestId, enterCommands);
        if (applied.Refusal is not null) return Task.FromResult(applied.Refusal);
        var finalState = applied.FinalState ?? _flow.GetState();
        var finalMap = finalState.MapInstances[mapInstanceId];
        var finalView = new MapLifecycleView(
            mapInstanceId, MapLifecycleCore.Wire(finalMap.State), regenerate,
            IsTickable(mapInstanceId), finalMap.SaveRef, chatSessionId);
        return Task.FromResult(applied.Replayed
            ? MutationResult<MapLifecycleView>.Replayed(finalView, applied.Receipt!)
            : MutationResult<MapLifecycleView>.Committed(finalView, applied.Receipt!));
    }

    static string Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    public Task<MutationResult<MapLifecycleView>> ExitAsync(
        string chatSessionId, string mapInstanceId, string outcome, string? saveRef, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(chatSessionId) || string.IsNullOrWhiteSpace(mapInstanceId))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("invalid_request", "exit requires chatSessionId and mapInstanceId")));
        var normalizedOutcome = (outcome ?? "").Trim().ToLowerInvariant();
        if (normalizedOutcome is not ("suspended" or "completed" or "abandoned"))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("invalid_outcome", "map exit outcome must be suspended|completed|abandoned")));
        if (string.IsNullOrWhiteSpace(context.CampaignId))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("scope_mismatch", "context campaignId is required (fail closed)")));
        if (!string.IsNullOrWhiteSpace(context.ChatSessionId) && context.ChatSessionId != chatSessionId)
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("scope_mismatch", $"context chatSessionId \"{context.ChatSessionId}\" does not match target chat session \"{chatSessionId}\" (fail closed)")));
        var state = _flow.GetState();
        if (!state.ChatSessions.TryGetValue(chatSessionId, out var session))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("chat_session_not_found", $"Chat session \"{chatSessionId}\" not found")));
        try { ValidateScope(context, session); }
        catch (MapScopeException ex)
        {
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(Refuse(ex.Code, ex.Message)));
        }
        if (!state.MapInstances.TryGetValue(mapInstanceId, out var map))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("map_not_found", $"Map instance \"{mapInstanceId}\" not found")));
        if (map.CampaignId != session.CampaignId)
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("campaign_mismatch", $"Map instance \"{mapInstanceId}\" belongs to campaign \"{map.CampaignId}\", not \"{session.CampaignId}\"")));
        var opRequestId = $"{context.RequestId}:exit";
        if (_flow.GetReceipt(opRequestId) is { } existingReceipt)
        {
            var currentMap = _flow.GetState().MapInstances[mapInstanceId];
            return Task.FromResult(MutationResult<MapLifecycleView>.Replayed(
                new MapLifecycleView(mapInstanceId, MapLifecycleCore.Wire(currentMap.State),
                    currentMap.State == FsmMapInstanceState.Suspended, IsTickable(mapInstanceId),
                    currentMap.SaveRef, null),
                ToRef(existingReceipt)));
        }
        var commands = new List<GameFlowCommand>();
        var target = normalizedOutcome switch
        {
            "suspended" => FsmMapInstanceState.Suspended,
            "completed" => FsmMapInstanceState.Completed,
            _ => FsmMapInstanceState.Abandoned,
        };
        if (map.State == FsmMapInstanceState.RunningVcmi)
        {
            if (session.State != FsmChatSessionState.SuspendedWhileMapActive || session.ActiveMapInstanceId != mapInstanceId)
                return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                    Refuse("invalid_state", $"map {mapInstanceId} is running without an active suspended chat session")));
            state.Authorities.TryGetValue(chatSessionId, out var binding);
            if (binding?.Holder is not AuthorityHolder.MapInstance held || held.MapInstanceId != mapInstanceId)
                return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                    Refuse("authority_conflict", $"Chat session \"{chatSessionId}\" does not hold map authority")));
            if (target == FsmMapInstanceState.Suspended)
                commands.Add(new GameFlowCommand.SuspendMap(mapInstanceId, saveRef));
            else
                commands.Add(new GameFlowCommand.RecordMapResult(mapInstanceId, target, saveRef));
            commands.Add(new GameFlowCommand.ReturnToStory(chatSessionId));
        }
        else if (map.State == FsmMapInstanceState.Suspended)
        {
            if (target == FsmMapInstanceState.Completed)
                return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                    Refuse("invalid_transition", "Invalid mapInstance transition: suspended → completed")));
            if (target == FsmMapInstanceState.Abandoned)
            {
                if (session.State != FsmChatSessionState.SuspendedWhileMapActive)
                    return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                        Refuse("invalid_state", "suspended map abandonment requires its active suspended session")));
                commands.Add(new GameFlowCommand.RecordMapResult(mapInstanceId, target, saveRef));
                commands.Add(new GameFlowCommand.ReturnToStory(chatSessionId));
            }
            else if (session.State == FsmChatSessionState.SuspendedWhileMapActive && session.ActiveMapInstanceId == mapInstanceId)
                commands.Add(new GameFlowCommand.ReturnToStory(chatSessionId));
            else if (session.State == FsmChatSessionState.HandoffPending && session.ActiveMapInstanceId == mapInstanceId)
                commands.Add(new GameFlowCommand.CancelMapHandoff(chatSessionId));
        }
        else if (map.State == FsmMapInstanceState.Preparing)
        {
            if (target == FsmMapInstanceState.Abandoned && session.State == FsmChatSessionState.HandoffPending)
                commands.Add(new GameFlowCommand.CancelMapHandoff(chatSessionId));
            else
                return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                    Refuse("invalid_state", $"preparing map can only exit via handoff cancellation/abandon")));
        }
        else if (map.State is FsmMapInstanceState.Defined)
        {
            if (session.State != FsmChatSessionState.InStory)
                return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                    Refuse("invalid_state", "inactive map exit requires the session in story")));
        }
        else
        {
            // Terminal map: already exited; return current state (no duplicate command).
        }
        var replayed = false;
        var receipt = Synthetic("map-exit-noop", context.RequestId);
        if (commands.Count > 0)
        {
            var applied = ApplyCommands(opRequestId, commands);
            if (applied.Refusal is not null) return Task.FromResult(applied.Refusal);
            receipt = applied.Receipt!;
            replayed = applied.Replayed;
        }
        var finalState = _flow.GetState();
        var finalMap = finalState.MapInstances[mapInstanceId];
        var finalSession = finalState.ChatSessions[chatSessionId];
        var view = new MapLifecycleView(mapInstanceId, MapLifecycleCore.Wire(finalMap.State),
            target == FsmMapInstanceState.Suspended, IsTickable(mapInstanceId), finalMap.SaveRef,
            finalSession.State == FsmChatSessionState.SuspendedWhileMapActive ? chatSessionId : null);
        return Task.FromResult(replayed
            ? MutationResult<MapLifecycleView>.Replayed(view, receipt)
            : MutationResult<MapLifecycleView>.Committed(view, receipt));
    }

    public Task<MutationResult<MapLifecycleView>> EndSessionAsync(
        string chatSessionId, string? mapInstanceId, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(chatSessionId))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("invalid_request", "end_session requires chatSessionId")));
        if (string.IsNullOrWhiteSpace(context.CampaignId))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("scope_mismatch", "context campaignId is required (fail closed)")));
        if (!string.IsNullOrWhiteSpace(context.ChatSessionId) && context.ChatSessionId != chatSessionId)
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("scope_mismatch", $"context chatSessionId \"{context.ChatSessionId}\" does not match target chat session \"{chatSessionId}\" (fail closed)")));
        var state = _flow.GetState();
        if (!state.ChatSessions.TryGetValue(chatSessionId, out var session))
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("chat_session_not_found", $"Chat session \"{chatSessionId}\" not found")));
        try { ValidateScope(context, session); }
        catch (MapScopeException ex)
        {
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(Refuse(ex.Code, ex.Message)));
        }
        var opRequestId = $"{context.RequestId}:end-session";
        if (_flow.GetReceipt(opRequestId) is { } existingReceipt)
        {
            var currentState = _flow.GetState();
            var currentMapId = mapInstanceId;
            var currentMapState = currentMapId is not null && currentState.MapInstances.TryGetValue(currentMapId, out var mapExisting)
                ? MapLifecycleCore.Wire(mapExisting.State) : "none";
            var currentSave = currentMapId is not null && currentState.MapInstances.TryGetValue(currentMapId, out var mapExisting2)
                ? mapExisting2.SaveRef : null;
            return Task.FromResult(MutationResult<MapLifecycleView>.Replayed(
                new MapLifecycleView(currentMapId ?? "", currentMapState, false, false, currentSave, chatSessionId),
                ToRef(existingReceipt)));
        }
        if (session.State == FsmChatSessionState.Closed)
            return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                Refuse("session_closed", $"Chat session \"{chatSessionId}\" is already closed")));
        var commands = new List<GameFlowCommand>();
        var activeMapId = session.ActiveMapInstanceId ?? mapInstanceId;
        if (session.State == FsmChatSessionState.HandoffPending)
            commands.Add(new GameFlowCommand.CancelMapHandoff(chatSessionId));
        else if (session.State == FsmChatSessionState.SuspendedWhileMapActive)
        {
            if (!string.IsNullOrWhiteSpace(activeMapId) && state.MapInstances.TryGetValue(activeMapId, out var map))
            {
                if (map.State == FsmMapInstanceState.RunningVcmi)
                {
                    state.Authorities.TryGetValue(chatSessionId, out var binding);
                    if (binding?.Holder is not AuthorityHolder.MapInstance held || held.MapInstanceId != activeMapId)
                        return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                            Refuse("authority_conflict", $"Chat session \"{chatSessionId}\" does not hold map authority")));
                    commands.Add(new GameFlowCommand.SuspendMap(activeMapId));
                }
                else if (map.State is not (FsmMapInstanceState.Suspended or FsmMapInstanceState.Preparing))
                    return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                        Refuse("invalid_state", $"cannot end session while its map is {MapLifecycleCore.Wire(map.State)}")));
                else if (map.State == FsmMapInstanceState.Preparing)
                    return Task.FromResult(MutationResult<MapLifecycleView>.Refused(
                        Refuse("invalid_state", "suspended-while-map session cannot hold a preparing map")));
            }
            commands.Add(new GameFlowCommand.ReturnToStory(chatSessionId));
        }
        commands.Add(new GameFlowCommand.CloseSession(chatSessionId));
        var applied = ApplyCommands(opRequestId, commands);
        if (applied.Refusal is not null) return Task.FromResult(applied.Refusal);
        var finalState = _flow.GetState();
        var finalMapState = activeMapId is not null && finalState.MapInstances.TryGetValue(activeMapId, out var finalMap)
            ? MapLifecycleCore.Wire(finalMap.State) : null;
        var view = new MapLifecycleView(activeMapId ?? "", finalMapState ?? "none", false, false,
            activeMapId is not null && finalState.MapInstances.TryGetValue(activeMapId, out var m2) ? m2.SaveRef : null,
            chatSessionId);
        return Task.FromResult(applied.Replayed
            ? MutationResult<MapLifecycleView>.Replayed(view, applied.Receipt!)
            : MutationResult<MapLifecycleView>.Committed(view, applied.Receipt!));
    }
}
