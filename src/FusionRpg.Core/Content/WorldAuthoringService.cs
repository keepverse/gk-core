using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// WorldPresetAuthoringPort (blueprint `world-authoring.ts`): compiles a
/// preset, stores the world document in the overlay, records a ledger receipt
/// for replay/conflict semantics.
/// </summary>
public sealed class WorldPresetAuthoringService : WorldPresetAuthoringPort
{
    readonly ContentStore _store;
    readonly MutationLedger _ledger;

    public WorldPresetAuthoringService(ContentStore store, MutationLedger ledger)
    {
        _store = store;
        _ledger = ledger;
    }

    static MutationResult<WorldResolution> Refused(Refusal refusal, ReceiptRef? receipt = null) =>
        MutationResult<WorldResolution>.Refused(refusal, receipt);

    public Task<MutationResult<WorldResolution>> CreateWorldPresetAsync(WorldPreset preset, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(context.RequestId))
        {
            return Task.FromResult(Refused(new Refusal(
                "invalid_context", "createWorldPreset requires OperationContext with a non-empty requestId.")));
        }

        var intentPayload = new JsonObject
        {
            ["preset"] = PresetNode(preset),
            ["campaignId"] = context.CampaignId is null ? null : JsonValue.Create(context.CampaignId),
            ["seedRef"] = context.SeedRef is null ? null : JsonValue.Create(context.SeedRef),
        };
        var intentHash = MutationLedger.MutationIntentHash("createWorldPreset", intentPayload);

        var inspected = _ledger.Inspect<WorldResolution>(context.RequestId, "createWorldPreset", intentHash);
        if (inspected is LedgerInspect<WorldResolution>.Replay replay)
            return Task.FromResult(MutationResult<WorldResolution>.Replayed(replay.Value, replay.Receipt));
        if (inspected is LedgerInspect<WorldResolution>.Conflict conflict)
        {
            return Task.FromResult(Refused(new Refusal(
                "idempotency_conflict",
                $"requestId \"{context.RequestId}\" was already used for a different authoring intent.",
                new Dictionary<string, JsonNode?> { ["requestId"] = JsonValue.Create(context.RequestId) }),
                conflict.Receipt));
        }

        var contentContext = new ContentResolutionContext(
            context.RequestId, context.CampaignId, context.ChatSessionId, context.MapInstanceId, context.SeedRef);
        var resolved = WorldResolver.ResolveWorldContent(_store, preset, contentContext);
        if (!resolved.Ok) return Task.FromResult(Refused(resolved.Refusal!));

        var recorded = _ledger.Record(context.RequestId, "createWorldPreset", intentHash, resolved.Value!);
        return Task.FromResult(MutationResult<WorldResolution>.Committed(recorded.Value, recorded.Receipt));
    }

    internal static JsonObject PresetNode(WorldPreset preset)
    {
        var node = new JsonObject { ["name"] = preset.Name };
        if (preset.Theme is not null) node["theme"] = preset.Theme;
        if (preset.BiomeHints is not null)
        {
            var hints = new JsonArray();
            foreach (var hint in preset.BiomeHints) hints.Add(hint);
            node["biomeHints"] = hints;
        }
        if (preset.DangerTierHint is not null) node["dangerTierHint"] = DangerTiers.NameOf(preset.DangerTierHint.Value);
        if (preset.Scale is not null) node["scale"] = WorldScales.NameOf(preset.Scale.Value);
        return node;
    }
}
