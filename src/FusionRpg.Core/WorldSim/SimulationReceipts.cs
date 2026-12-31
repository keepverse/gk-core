using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>A stored receipt view for replay checks (blueprint `SimulationStoredReceipt`).</summary>
public sealed record SimulationStoredReceipt(ReceiptRef Receipt, bool Accepted, Refusal? Refusal);

/// <summary>Optional receipt-lookup seam; stores without it still enforce idempotency inside commit.</summary>
public interface SimulationReceiptLookupPort
{
    Task<ReadResult<SimulationStoredReceipt?>> GetRequestReceiptAsync(string requestId);
}

/// <summary>
/// Receipt replay helpers + store commit validation, ported from blueprint
/// `receipts.ts` and the shared half of `store.ts`. Replay answers a known
/// requestId before providers run; a different intent refuses by name (D2).
/// </summary>
public static class SimulationReceipts
{
    public static SimulationReceiptLookupPort? AsLookup(SimulationStorePort? store) =>
        store as SimulationReceiptLookupPort;

    static Refusal Conflict(string requestId, string campaignId, string kind) =>
        SimulationValidation.RefusalOf(
            "idempotency_conflict",
            $"requestId \"{requestId}\" was already used with a different {kind} intent",
            SimulationValidation.Details(
                ("requestId", JsonValue.Create(requestId)), ("campaignId", JsonValue.Create(campaignId))));

    public static async Task<MutationResult<SimulationAdvanceResult>?> ReplayAdvanceReceiptAsync(
        SimulationStorePort store, SimulationAdvanceRequest request, string requestIntentHash)
    {
        var lookup = AsLookup(store);
        if (lookup is null) return null;
        var seen = await lookup.GetRequestReceiptAsync(request.RequestId);
        if (!seen.Ok) return MutationResult<SimulationAdvanceResult>.Refused(seen.Refusal!, null);
        if (seen.Value is null) return null;
        if (seen.Value.Receipt.IntentHash != requestIntentHash)
            return MutationResult<SimulationAdvanceResult>.Refused(
                Conflict(request.RequestId, request.CampaignId, "advance"), seen.Value.Receipt);
        if (!seen.Value.Accepted)
            return MutationResult<SimulationAdvanceResult>.Refused(
                seen.Value.Refusal ?? SimulationValidation.RefusalOf("invalid_request", "Stored refusal receipt has no refusal detail"),
                seen.Value.Receipt);
        var current = await store.LoadAsync(request.CampaignId);
        if (!current.Ok) return MutationResult<SimulationAdvanceResult>.Refused(current.Refusal!, seen.Value.Receipt);
        if (current.Value is null)
            return MutationResult<SimulationAdvanceResult>.Refused(
                SimulationValidation.RefusalOf("not_found", $"No simulation snapshot for campaign \"{request.CampaignId}\""),
                seen.Value.Receipt);
        return MutationResult<SimulationAdvanceResult>.Replayed(
            new SimulationAdvanceResult(current.Value, Array.Empty<SimulationEvent>()), seen.Value.Receipt);
    }

    public static async Task<MutationResult<ZoneOutcomeApplyResult>?> ReplayOutcomeReceiptAsync(
        SimulationStorePort store, ZoneOutcomeCommand input, string requestIntentHash,
        Func<SimulationSnapshot, JsonNode?> zoneFromSnapshot)
    {
        var lookup = AsLookup(store);
        if (lookup is null) return null;
        var seen = await lookup.GetRequestReceiptAsync(input.RequestId);
        if (!seen.Ok) return MutationResult<ZoneOutcomeApplyResult>.Refused(seen.Refusal!, null);
        if (seen.Value is null) return null;
        if (seen.Value.Receipt.IntentHash != requestIntentHash)
            return MutationResult<ZoneOutcomeApplyResult>.Refused(
                Conflict(input.RequestId, input.CampaignId, "outcome"), seen.Value.Receipt);
        if (!seen.Value.Accepted)
            return MutationResult<ZoneOutcomeApplyResult>.Refused(
                seen.Value.Refusal ?? SimulationValidation.RefusalOf("invalid_request", "Stored refusal receipt has no refusal detail"),
                seen.Value.Receipt);
        var current = await store.LoadAsync(input.CampaignId);
        if (!current.Ok) return MutationResult<ZoneOutcomeApplyResult>.Refused(current.Refusal!, seen.Value.Receipt);
        if (current.Value is null)
            return MutationResult<ZoneOutcomeApplyResult>.Refused(
                SimulationValidation.RefusalOf("not_found", $"No simulation snapshot for campaign \"{input.CampaignId}\""),
                seen.Value.Receipt);
        return MutationResult<ZoneOutcomeApplyResult>.Replayed(
            new ZoneOutcomeApplyResult(current.Value, zoneFromSnapshot(current.Value)), seen.Value.Receipt);
    }
}
