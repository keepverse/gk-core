using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>Input bundle for one provider run (blueprint `ProviderRunInput`, turn windows).</summary>
public sealed record ProviderRunInput(
    IReadOnlyList<SimulationProvider> Ordered,
    SimulationSnapshot Previous,
    string CampaignId,
    int FromTurn,
    int ToTurn,
    string ContentDigest,
    IReadOnlyDictionary<string, JsonNode?> Content);

/// <summary>Run output: next provider states/versions + ordered events (blueprint `ProviderRunResult`).</summary>
public sealed record ProviderRunResult(
    IReadOnlyDictionary<string, JsonNode?> ProviderStates,
    IReadOnlyDictionary<string, string> ProviderVersions,
    IReadOnlyList<SimulationEvent> Events);

/// <summary>
/// Runs registered providers synchronously in deterministic order over a
/// read-only intermediate snapshot view and validates their output; ported 1:1
/// from blueprint `provider-runner.ts`. A provider that throws or returns a
/// malformed result refuses the whole advance — no partial state leaks.
/// </summary>
public static class ProviderRunner
{
    public static ReadResult<ProviderRunResult> Run(ProviderRunInput input)
    {
        var providerStates = new Dictionary<string, JsonNode?>(input.Previous.ProviderStates, StringComparer.Ordinal);
        var providerVersions = new Dictionary<string, string>(input.Previous.ProviderVersions, StringComparer.Ordinal);
        var events = new List<SimulationEvent>();

        foreach (var provider in input.Ordered)
        {
            var intermediate = input.Previous with
            {
                ProviderVersions = new Dictionary<string, string>(providerVersions),
                ProviderStates = providerStates.ToDictionary(kv => kv.Key, kv => kv.Value is null ? null : CanonicalJson.DeepClone(kv.Value), StringComparer.Ordinal),
            };
            var context = new SimulationTickContext(
                provider.Id,
                input.CampaignId,
                input.FromTurn,
                input.ToTurn,
                input.ContentDigest,
                intermediate,
                DeterministicRng.CreateProviderRng(input.CampaignId, provider.Id),
                input.Content);

            ReadResult<SimulationProviderTickResult> raw;
            try
            {
                raw = provider.Tick(context);
            }
            catch (Exception ex)
            {
                return ReadResult<ProviderRunResult>.Refused(new Refusal(
                    "provider_error",
                    $"Provider \"{provider.Id}\" threw: {ex.Message}",
                    SimulationValidation.Details(("providerId", JsonValue.Create(provider.Id)))));
            }

            if (!raw.Ok)
            {
                var refusal = raw.Refusal ?? new Refusal(
                    "provider_error",
                    $"Provider \"{provider.Id}\" refused without a valid refusal",
                    SimulationValidation.Details(("providerId", JsonValue.Create(provider.Id))));
                return ReadResult<ProviderRunResult>.Refused(refusal);
            }

            if (raw.Value is null)
            {
                // `Success(null)` never reaches a typed provider correctly — the blueprint
                // refuses it as invalid_provider_result; a typed API cannot express
                // "value present but not an object" any other way.
                return ReadResult<ProviderRunResult>.Refused(new Refusal(
                    "invalid_provider_result",
                    $"Provider \"{provider.Id}\" value must be an object",
                    SimulationValidation.Details(("providerId", JsonValue.Create(provider.Id)))));
            }
            var result = raw.Value;
            if (result.State is not null && !SimulationSnapshotKind.IsJsonValue(result.State))
            {
                return ReadResult<ProviderRunResult>.Refused(new Refusal(
                    "invalid_provider_state",
                    $"Provider \"{provider.Id}\" returned a non-JSON state",
                    SimulationValidation.Details(("providerId", JsonValue.Create(provider.Id)))));
            }

            var providerEvents = result.Events ?? Array.Empty<SimulationEvent>();
            for (var index = 0; index < providerEvents.Count; index++)
            {
                var evt = providerEvents[index];
                if (evt is null || !SimulationValidation.IsNonEmptyString(evt.Type)
                    || (evt.Payload is not null && (!IsJsonObject(evt.Payload) || !SimulationSnapshotKind.IsJsonValue(evt.Payload))))
                {
                    return ReadResult<ProviderRunResult>.Refused(new Refusal(
                        "invalid_provider_event",
                        $"Provider \"{provider.Id}\" returned an invalid event at index {index}",
                        SimulationValidation.Details(("providerId", JsonValue.Create(provider.Id)), ("index", JsonValue.Create(index)))));
                }
                events.Add(new SimulationEvent(evt.Type, evt.Payload is null ? null : (JsonObject)CanonicalJson.DeepClone(evt.Payload)!));
            }

            if (result.State is not null)
                providerStates[provider.Id] = CanonicalJson.DeepClone(result.State);
            providerVersions[provider.Id] = provider.Version;
        }

        return ReadResult<ProviderRunResult>.Success(new ProviderRunResult(providerStates, providerVersions, events));
    }

    static bool IsJsonObject(JsonNode? node) => node is JsonObject;

    /// <summary>Shared commit-request validation (blueprint `validateSimulationCommitRequest`).</summary>
    public static (string? RefusalMessage, string? IntentHash) ValidateCommitRequest(SimulationCommitRequest request)
    {
        if (request is null) return ("commit request must be an object", null);
        if (!SimulationValidation.IsNonEmptyString(request.RequestId))
            return ("requestId must be a non-empty string", null);
        if (request.ExpectedRevision is < 0)
            return ("expectedRevision must be an integer >= 0 when provided", null);
        var issues = SimulationSnapshotKind.Validate(SnapshotPayloadNode(request.Snapshot));
        if (issues.Count > 0)
            return ($"Snapshot is invalid: {string.Join("; ", issues)}", null);
        if (request.Events is null) return ("events must be an array", null);
        for (var index = 0; index < request.Events.Count; index++)
        {
            var evt = request.Events[index];
            if (evt is null) return ($"events[{index}] must be an object", null);
            if (!SimulationValidation.IsNonEmptyString(evt.Type)) return ($"events[{index}].type must be a non-empty string", null);
            if (evt.Payload is not null && !IsJsonObject(evt.Payload))
                return ($"events[{index}].payload must be a JSON object", null);
        }
        return (null, SimulationValidation.ResolveCommitIntentHash(request));
    }

    internal static JsonObject SnapshotPayloadNode(SimulationSnapshot snapshot) =>
        SimulationValidation.SnapshotNode(snapshot);
}
