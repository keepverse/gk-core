using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;

namespace FusionRpg.Core.MapBridge;

/// <summary>
/// W9 pure adventure-map lifecycle rules over the canonical GameFlow map FSM
/// (ADR-0072): dormancy/ticking classification, re-entry preparation and D4
/// resume=regeneration planning, and map outcome transition validation. VCMI
/// owns generation and the live map; this core never generates map data.
/// </summary>
public static class MapLifecycleCore
{
    public static string Wire(FsmMapInstanceState state) => state switch
    {
        FsmMapInstanceState.Defined => "defined",
        FsmMapInstanceState.Preparing => "preparing",
        FsmMapInstanceState.RunningVcmi => "running_vcmi",
        FsmMapInstanceState.Suspended => "suspended",
        FsmMapInstanceState.Completed => "completed",
        _ => "abandoned",
    };

    public static FsmMapInstanceState? ParseState(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "defined" => FsmMapInstanceState.Defined,
        "preparing" => FsmMapInstanceState.Preparing,
        "running_vcmi" => FsmMapInstanceState.RunningVcmi,
        "suspended" => FsmMapInstanceState.Suspended,
        "completed" => FsmMapInstanceState.Completed,
        "abandoned" => FsmMapInstanceState.Abandoned,
        _ => null,
    };

    /// <summary>Active only when running VCMI with an active session and live lease; terminal maps never tick; everything else is dormant.</summary>
    public static string Classify(FsmMapInstanceState state, bool sessionActive, bool hasLiveLease)
    {
        if (state is FsmMapInstanceState.Completed or FsmMapInstanceState.Abandoned) return "terminal";
        if (state == FsmMapInstanceState.RunningVcmi && sessionActive && hasLiveLease) return "active";
        return "dormant";
    }

    public static bool TickingAllowed(FsmMapInstanceState state, bool sessionActive, bool hasLiveLease) =>
        Classify(state, sessionActive, hasLiveLease) == "active";

    static JsonObject Refuse(string code, string message) =>
        new() { ["ok"] = false, ["code"] = code, ["message"] = message };

    /// <summary>
    /// Plan entering/re-entering a map for a chat session. Dormant/suspended maps resume by
    /// regeneration (D4); terminal maps refuse; a stale running map suspends before regenerating.
    /// </summary>
    public static JsonObject EntryPlan(FsmMapInstanceState state, bool sessionActive, bool hasLiveLease)
    {
        if (state is FsmMapInstanceState.Completed or FsmMapInstanceState.Abandoned)
            return Refuse("map_terminal", $"map in state {Wire(state)} cannot be entered");
        if (state == FsmMapInstanceState.RunningVcmi && sessionActive && hasLiveLease)
        {
            return new JsonObject
            {
                ["ok"] = true, ["action"] = "attach", ["from"] = Wire(state), ["to"] = Wire(state),
                ["regenerate"] = false, ["dropSaveRef"] = false, ["tickable"] = true,
                ["steps"] = new JsonArray(),
            };
        }
        if (state == FsmMapInstanceState.RunningVcmi)
        {
            // Stale/dormant running map: suspend first (legal FSM edge), then resume by regeneration.
            return new JsonObject
            {
                ["ok"] = true, ["action"] = "regenerate", ["from"] = Wire(state), ["to"] = "running_vcmi",
                ["regenerate"] = true, ["dropSaveRef"] = true, ["tickable"] = true,
                ["steps"] = new JsonArray("suspend", "regenerate", "start"),
            };
        }
        if (state == FsmMapInstanceState.Suspended)
        {
            return new JsonObject
            {
                ["ok"] = true, ["action"] = "regenerate", ["from"] = "suspended", ["to"] = "running_vcmi",
                ["regenerate"] = true, ["dropSaveRef"] = true, ["tickable"] = true,
                ["steps"] = new JsonArray("regenerate", "start"),
            };
        }
        if (state == FsmMapInstanceState.Preparing)
        {
            return new JsonObject
            {
                ["ok"] = true, ["action"] = "continue_prepare", ["from"] = "preparing", ["to"] = "preparing",
                ["regenerate"] = false, ["dropSaveRef"] = false, ["tickable"] = false,
                ["steps"] = new JsonArray(),
            };
        }
        // Defined: first entry starts preparing; generation belongs to VCMI.
        return new JsonObject
        {
            ["ok"] = true, ["action"] = "prepare", ["from"] = "defined", ["to"] = "preparing",
            ["regenerate"] = false, ["dropSaveRef"] = false, ["tickable"] = false,
            ["steps"] = new JsonArray("prepare"),
        };
    }

    /// <summary>Validate a map outcome against the canonical FSM table; D4 resume via started/suspended => regeneration.</summary>
    public static JsonObject ApplyOutcome(FsmMapInstanceState from, string outcome, bool sessionActive, bool hasLiveLease)
    {
        var target = outcome?.Trim().ToLowerInvariant() switch
        {
            "preparing" => FsmMapInstanceState.Preparing,
            "started" or "running_vcmi" or "regenerate" => FsmMapInstanceState.RunningVcmi,
            "suspended" => FsmMapInstanceState.Suspended,
            "completed" => FsmMapInstanceState.Completed,
            "abandoned" => FsmMapInstanceState.Abandoned,
            _ => (FsmMapInstanceState?)null,
        };
        if (target is null)
            return Refuse("invalid_outcome", "map outcome must be preparing|started|running_vcmi|regenerate|suspended|completed|abandoned");
        var to = target.Value;
        var regenerate = outcome!.Trim().ToLowerInvariant() == "regenerate"
            || (from == FsmMapInstanceState.Suspended && to == FsmMapInstanceState.RunningVcmi);
        if (from == FsmMapInstanceState.Suspended && to == FsmMapInstanceState.RunningVcmi)
        {
            return new JsonObject
            {
                ["ok"] = true, ["from"] = "suspended", ["to"] = "running_vcmi",
                ["regenerate"] = true, ["tickable"] = sessionActive && hasLiveLease,
            };
        }
        if (!GameFlowTransitions.CanMapInstanceTransition(from, to))
            return Refuse("invalid_transition", $"Invalid mapInstance transition: {Wire(from)} → {Wire(to)}");
        return new JsonObject
        {
            ["ok"] = true, ["from"] = Wire(from), ["to"] = Wire(to),
            ["regenerate"] = regenerate,
            ["tickable"] = to == FsmMapInstanceState.RunningVcmi && sessionActive && hasLiveLease,
        };
    }
}
