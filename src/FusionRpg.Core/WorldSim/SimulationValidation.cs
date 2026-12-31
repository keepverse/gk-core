using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Request validation and intent hashing for simulation commands, ported from
/// blueprint `validation.ts` with the D1(a) turn-window adaptation
/// (`FromTurn`/`ToTurn` replace `fromMinute`/`toMinute`; refusal codes and
/// messages rename accordingly — the one recorded wording deviation).
/// </summary>
public static class SimulationValidation
{
    public static bool IsNonEmptyString(string? value) => !string.IsNullOrWhiteSpace(value);

    public static Refusal RefusalOf(string code, string message, IReadOnlyDictionary<string, JsonNode?>? details = null) =>
        new(code, message, details);

    public static MutationResult<T> Refused<T>(Refusal refusal, ReceiptRef? receipt) =>
        MutationResult<T>.Refused(refusal, receipt);

    /// <summary>Maps a provider-returned refusal-shaped object back to a typed refusal (blueprint parity guard).</summary>
    public static Refusal? AsRefusal(JsonNode? value)
    {
        if (value is not JsonObject obj) return null;
        var code = obj["code"]?.GetValue<string>();
        var message = obj["message"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(code) || message is null) return null;
        if (obj["details"] is JsonObject details && SimulationSnapshotKind.IsJsonValue(details))
        {
            var map = new Dictionary<string, JsonNode?>();
            foreach (var (k, v) in details) map[k] = v is null ? null : CanonicalJson.DeepClone(v);
            return new Refusal(code, message, map);
        }
        if (obj["details"] is not null) return null;
        return new Refusal(code, message);
    }

    public static string ErrorMessage(Exception error) => error.Message;

    public static Refusal? ValidateAdvanceRequest(SimulationAdvanceRequest? request)
    {
        if (request is null) return RefusalOf("invalid_request", "advance request must be an object");
        if (!IsNonEmptyString(request.RequestId)) return RefusalOf("invalid_request", "requestId must be a non-empty string");
        if (!IsNonEmptyString(request.CampaignId)) return RefusalOf("invalid_request", "campaignId must be a non-empty string");
        if (request.FromTurn < 0) return RefusalOf("invalid_request", "fromTurn must be an integer >= 0");
        if (request.ToTurn < 0) return RefusalOf("invalid_request", "toTurn must be an integer >= 0");
        if (request.FromTurn > request.ToTurn)
            return RefusalOf("invalid_request", "fromTurn must be <= toTurn",
                Details(("fromTurn", JsonValue.Create(request.FromTurn)), ("toTurn", JsonValue.Create(request.ToTurn))));
        if (!IsNonEmptyString(request.ContentDigest)) return RefusalOf("invalid_request", "contentDigest must be a non-empty string");
        return null;
    }

    public static Refusal? ValidateOutcomeCommand(ZoneOutcomeCommand? input)
    {
        if (input is null) return RefusalOf("invalid_request", "zone outcome command must be an object");
        if (!IsNonEmptyString(input.RequestId)) return RefusalOf("invalid_request", "requestId must be a non-empty string");
        if (!IsNonEmptyString(input.CampaignId)) return RefusalOf("invalid_request", "campaignId must be a non-empty string");
        if (!IsNonEmptyString(input.ZoneId)) return RefusalOf("invalid_request", "zoneId must be a non-empty string");
        if (input.Turn < 0) return RefusalOf("invalid_request", "turn must be an integer >= 0");
        if (input.Outcome is not ("cleared" or "defeated" or "fled" or "abandoned" or "unchanged"))
            return RefusalOf("invalid_request", "outcome must be cleared|defeated|fled|abandoned|unchanged");
        if (input.EncounterId is not null && !IsNonEmptyString(input.EncounterId))
            return RefusalOf("invalid_request", "encounterId must be a non-empty string when provided");
        return null;
    }

    /// <summary>Canonical intent hash over the advance intent (blueprint field order irrelevant — canonical JSON sorts).</summary>
    public static string ComputeAdvanceIntentHash(SimulationAdvanceRequest request) =>
        CanonicalJson.ComputeIntentHash(new JsonObject
        {
            ["owner"] = SimulationSnapshotKind.Owner,
            ["operation"] = "advance",
            ["campaignId"] = request.CampaignId,
            ["fromTurn"] = request.FromTurn,
            ["toTurn"] = request.ToTurn,
            ["contentDigest"] = request.ContentDigest,
        });

    public static string ComputeOutcomeIntentHash(ZoneOutcomeCommand input) =>
        CanonicalJson.ComputeIntentHash(new JsonObject
        {
            ["owner"] = SimulationSnapshotKind.Owner,
            ["operation"] = "applyOutcome",
            ["campaignId"] = input.CampaignId,
            ["zoneId"] = input.ZoneId,
            ["outcome"] = input.Outcome,
            ["turn"] = input.Turn,
            ["encounterId"] = input.EncounterId is null ? null : JsonValue.Create(input.EncounterId),
        });

    /// <summary>Hash used when a commit request carries no explicit intent hash (blueprint fallback).</summary>
    public static string ResolveCommitIntentHash(SimulationCommitRequest request) =>
        CanonicalJson.ComputeIntentHash(new JsonObject
        {
            ["owner"] = SimulationSnapshotKind.Owner,
            ["kind"] = "simulationCommit",
            ["expectedRevision"] = request.ExpectedRevision is null ? null : JsonValue.Create(request.ExpectedRevision.Value),
            ["snapshot"] = SnapshotNode(request.Snapshot),
            ["events"] = EventsNode(request.Events),
        });

    public static JsonObject SnapshotNode(SimulationSnapshot snapshot)
    {
        var versions = new JsonObject();
        foreach (var (k, v) in snapshot.ProviderVersions) versions[k] = v;
        var states = new JsonObject();
        foreach (var (k, v) in snapshot.ProviderStates) states[k] = v is null ? null : CanonicalJson.DeepClone(v);
        var node = new JsonObject
        {
            ["schemaVersion"] = snapshot.SchemaVersion,
            ["campaignId"] = snapshot.CampaignId,
            ["lastTurn"] = snapshot.LastTurn,
            ["revision"] = snapshot.Revision,
            ["providerVersions"] = versions,
            ["providerStates"] = states,
        };
        if (snapshot.ContentDigest is not null) node["contentDigest"] = snapshot.ContentDigest;
        return node;
    }

    public static JsonArray EventsNode(IReadOnlyList<SimulationEvent> events)
    {
        var arr = new JsonArray();
        foreach (var evt in events)
        {
            var node = new JsonObject { ["type"] = evt.Type };
            if (evt.Payload is not null) node["payload"] = CanonicalJson.DeepClone(evt.Payload);
            arr.Add(node);
        }
        return arr;
    }

    internal static Dictionary<string, JsonNode?> Details(params (string Key, JsonNode? Value)[] entries)
    {
        var result = new Dictionary<string, JsonNode?>();
        foreach (var (key, value) in entries) result[key] = value;
        return result;
    }
}

/// <summary>Zone outcome input (blueprint `ZoneOutcomeCommand`; `minute` → `turn` under D1(a)).</summary>
public sealed record ZoneOutcomeCommand(
    string RequestId,
    string CampaignId,
    string ZoneId,
    string Outcome,
    int Turn,
    string? EncounterId = null);

/// <summary>Result of applying a zone outcome (blueprint `ZoneOutcomeApplyResult`).</summary>
public sealed record ZoneOutcomeApplyResult(SimulationSnapshot Snapshot, JsonNode? Zone);
