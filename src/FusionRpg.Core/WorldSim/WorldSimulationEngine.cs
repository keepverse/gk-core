using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>Engine wiring options (blueprint `WorldSimulationEngineOptions`).</summary>
public sealed class WorldSimulationEngineOptions
{
    public WorldSimulationEngineOptions(SimulationStorePort store, SimulationProviderRegistry registry)
    {
        Store = store ?? throw new ArgumentNullException(nameof(store));
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public SimulationStorePort Store { get; }
    public SimulationProviderRegistry Registry { get; }
    public SimulationContentPort? Content { get; init; }

    /// <summary>Content refs preloaded (keyed `kind:id`) before providers tick.</summary>
    public IReadOnlyList<ContentRef> ContentRefs { get; init; } = Array.Empty<ContentRef>();
}

/// <summary>Command dependency bundle shared by advance/outcome commands.</summary>
public sealed record SimulationCommandDeps(
    SimulationStorePort Store,
    SimulationProviderRegistry Registry,
    SimulationContentPort? Content,
    IReadOnlyList<ContentRef> ContentRefs);

/// <summary>
/// World simulation engine facade, ported from blueprint `engine.ts` +
/// `advance-command.ts` + `outcome-command.ts` with turn windows per D1(a).
/// Orchestration: validate → replay check → load → window guard → registry →
/// pinned content → pure provider run → one idempotent store commit. The
/// engine never reads a wall clock and never writes any store but its own
/// snapshot (via the W2 DataKernel in production wiring).
/// </summary>
public sealed class WorldSimulationEngine : SimulationEnginePort, SimulationReadPort
{
    readonly SimulationCommandDeps _deps;

    public WorldSimulationEngine(WorldSimulationEngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Store);
        ArgumentNullException.ThrowIfNull(options.Registry);
        _deps = new SimulationCommandDeps(
            options.Store, options.Registry, options.Content, options.ContentRefs.ToArray());
    }

    public async Task<ReadResult<SimulationSnapshot>> GetSnapshotAsync(string campaignId)
    {
        if (!SimulationValidation.IsNonEmptyString(campaignId))
            return ReadResult<SimulationSnapshot>.Refused(
                SimulationValidation.RefusalOf("invalid_request", "campaignId must be a non-empty string"));
        var loaded = await _deps.Store.LoadAsync(campaignId);
        if (!loaded.Ok) return ReadResult<SimulationSnapshot>.Refused(loaded.Refusal!);
        if (loaded.Value is null)
            return ReadResult<SimulationSnapshot>.Success(SimulationSnapshotKind.Empty(campaignId));
        if (loaded.Value.CampaignId != campaignId)
            return ReadResult<SimulationSnapshot>.Refused(SimulationValidation.RefusalOf(
                "invalid_snapshot",
                $"Loaded snapshot campaignId \"{loaded.Value.CampaignId}\" does not match \"{campaignId}\""));
        return ReadResult<SimulationSnapshot>.Success(loaded.Value);
    }

    public async Task<MutationResult<SimulationAdvanceResult>> AdvanceAsync(SimulationAdvanceRequest request)
    {
        var requestIssue = SimulationValidation.ValidateAdvanceRequest(request);
        if (requestIssue is not null)
            return MutationResult<SimulationAdvanceResult>.Refused(requestIssue, null);
        var requestIntentHash = SimulationValidation.ComputeAdvanceIntentHash(request);

        var replay = await SimulationReceipts.ReplayAdvanceReceiptAsync(_deps.Store, request, requestIntentHash);
        if (replay is not null) return replay;

        var loaded = await _deps.Store.LoadAsync(request.CampaignId);
        if (!loaded.Ok) return MutationResult<SimulationAdvanceResult>.Refused(loaded.Refusal!, null);
        var previous = loaded.Value ?? SimulationSnapshotKind.Empty(request.CampaignId);
        if (previous.CampaignId != request.CampaignId)
        {
            return MutationResult<SimulationAdvanceResult>.Refused(SimulationValidation.RefusalOf(
                "invalid_snapshot",
                $"Loaded snapshot campaignId \"{previous.CampaignId}\" does not match \"{request.CampaignId}\""), null);
        }
        if (request.FromTurn < previous.LastTurn)
        {
            return MutationResult<SimulationAdvanceResult>.Refused(SimulationValidation.RefusalOf(
                "window_overlap",
                $"fromTurn {request.FromTurn} is before snapshot lastTurn {previous.LastTurn}",
                SimulationValidation.Details(
                    ("campaignId", JsonValue.Create(request.CampaignId)),
                    ("fromTurn", JsonValue.Create(request.FromTurn)),
                    ("lastTurn", JsonValue.Create(previous.LastTurn)))), null);
        }

        IReadOnlyList<SimulationProvider> ordered;
        try
        {
            ordered = _deps.Registry.Ordered();
        }
        catch (SimulationProviderRegistryException ex)
        {
            return MutationResult<SimulationAdvanceResult>.Refused(
                SimulationValidation.RefusalOf(ex.Code, ex.Message, ex.Details), null);
        }
        catch (Exception ex)
        {
            return MutationResult<SimulationAdvanceResult>.Refused(
                SimulationValidation.RefusalOf("provider_registry_invalid", ex.Message), null);
        }

        var contentResult = await SimulationContent.LoadPinnedContentAsync(_deps.Content, _deps.ContentRefs);
        if (!contentResult.Ok)
            return MutationResult<SimulationAdvanceResult>.Refused(contentResult.Refusal!, null);

        var run = ProviderRunner.Run(new ProviderRunInput(
            ordered, previous, request.CampaignId, request.FromTurn, request.ToTurn,
            request.ContentDigest, contentResult.Value!));
        if (!run.Ok) return MutationResult<SimulationAdvanceResult>.Refused(run.Refusal!, null);

        var nextSnapshot = new SimulationSnapshot(
            SimulationSnapshotKind.SchemaVersion,
            request.CampaignId,
            request.ToTurn,
            previous.Revision + 1,
            run.Value!.ProviderVersions,
            run.Value.ProviderStates,
            request.ContentDigest);
        var commitRequest = new SimulationCommitRequest(
            request.RequestId, nextSnapshot, run.Value.Events, previous.Revision)
        {
            IntentHashOverride = requestIntentHash,
        };
        var committed = await _deps.Store.CommitAsync(commitRequest);
        if (!committed.Ok)
            return MutationResult<SimulationAdvanceResult>.Refused(committed.Refusal!, committed.Receipt);
        if (committed.Status == MutationStatus.Committed)
        {
            return MutationResult<SimulationAdvanceResult>.Committed(
                new SimulationAdvanceResult(committed.Value!, run.Value.Events), committed.Receipt!);
        }
        return MutationResult<SimulationAdvanceResult>.Replayed(
            new SimulationAdvanceResult(committed.Value!, Array.Empty<SimulationEvent>()), committed.Receipt!);
    }

    /// <summary>
    /// Persist a zone-clearing map outcome into the zone-cooldown provider state with
    /// requestId idempotency/receipt. Emits no events; a later advance tick reports
    /// `zone.cooldown.started` / `zone.respawn.ready` when crossing the windows.
    /// </summary>
    public async Task<MutationResult<ZoneOutcomeApplyResult>> ApplyOutcomeAsync(ZoneOutcomeCommand input)
    {
        var issue = SimulationValidation.ValidateOutcomeCommand(input);
        if (issue is not null)
            return MutationResult<ZoneOutcomeApplyResult>.Refused(issue, null);
        if (input.Outcome is not ("cleared" or "defeated"))
        {
            return MutationResult<ZoneOutcomeApplyResult>.Refused(SimulationValidation.RefusalOf(
                "outcome_not_applicable",
                "Only cleared/defeated outcomes start zone cooldown and respawn timers",
                SimulationValidation.Details(("outcome", JsonValue.Create(input.Outcome)))), null);
        }
        var intentHash = SimulationValidation.ComputeOutcomeIntentHash(input);

        var replay = await SimulationReceipts.ReplayOutcomeReceiptAsync(
            _deps.Store, input, intentHash,
            snapshot => ZoneCooldownState.FromSnapshot(snapshot)?.Zones.TryGetValue(input.ZoneId, out var r) == true
                ? ZoneCooldownProvider.RecordNode(r)
                : null);
        if (replay is not null) return replay;

        var loaded = await _deps.Store.LoadAsync(input.CampaignId);
        if (!loaded.Ok) return MutationResult<ZoneOutcomeApplyResult>.Refused(loaded.Refusal!, null);
        var previous = loaded.Value ?? SimulationSnapshotKind.Empty(input.CampaignId);
        if (previous.CampaignId != input.CampaignId)
        {
            return MutationResult<ZoneOutcomeApplyResult>.Refused(SimulationValidation.RefusalOf(
                "invalid_snapshot",
                $"Loaded snapshot campaignId \"{previous.CampaignId}\" does not match \"{input.CampaignId}\""), null);
        }
        if (input.Turn < previous.LastTurn)
        {
            return MutationResult<ZoneOutcomeApplyResult>.Refused(SimulationValidation.RefusalOf(
                "window_overlap",
                $"Outcome turn {input.Turn} is before snapshot lastTurn {previous.LastTurn}",
                SimulationValidation.Details(
                    ("campaignId", JsonValue.Create(input.CampaignId)),
                    ("turn", JsonValue.Create(input.Turn)),
                    ("lastTurn", JsonValue.Create(previous.LastTurn)))), null);
        }

        var contentResult = await SimulationContent.LoadPinnedContentAsync(_deps.Content, _deps.ContentRefs);
        if (!contentResult.Ok)
            return MutationResult<ZoneOutcomeApplyResult>.Refused(contentResult.Refusal!, null);
        var definitionsResult = ZoneCooldownProvider.ReadDefinitions(contentResult.Value);
        if (!definitionsResult.Ok)
            return MutationResult<ZoneOutcomeApplyResult>.Refused(definitionsResult.Refusal!, null);
        if (!definitionsResult.Value!.TryGetValue(input.ZoneId, out var definition))
        {
            return MutationResult<ZoneOutcomeApplyResult>.Refused(SimulationValidation.RefusalOf(
                "zone_definition_missing",
                $"No pinned zone definition for \"{input.ZoneId}\"",
                SimulationValidation.Details(("zoneId", JsonValue.Create(input.ZoneId)))), null);
        }

        var stateResult = ZoneCooldownProvider.ParseState(previous.ProviderStates.GetValueOrDefault(ZoneCooldownProvider.ProviderId));
        if (!stateResult.Ok)
            return MutationResult<ZoneOutcomeApplyResult>.Refused(stateResult.Refusal!, null);
        var (nextState, recordNode) = ZoneCooldownProvider.ApplyOutcome(stateResult.Value!, input, definition);
        if (ReferenceEquals(nextState, stateResult.Value))
        {
            return MutationResult<ZoneOutcomeApplyResult>.Refused(SimulationValidation.RefusalOf(
                "outcome_not_applicable",
                "Outcome did not change zone state",
                SimulationValidation.Details(("outcome", JsonValue.Create(input.Outcome)))), null);
        }

        var providerVersion = _deps.Registry.Get(ZoneCooldownProvider.ProviderId)?.Version ?? ZoneCooldownProvider.VersionValue;
        var nextStates = new Dictionary<string, JsonNode?>(previous.ProviderStates, StringComparer.Ordinal)
        {
            [ZoneCooldownProvider.ProviderId] = nextState.ToNode(),
        };
        var nextVersions = new Dictionary<string, string>(previous.ProviderVersions, StringComparer.Ordinal)
        {
            [ZoneCooldownProvider.ProviderId] = providerVersion,
        };
        var nextSnapshot = previous with
        {
            Revision = previous.Revision + 1,
            ProviderStates = nextStates,
            ProviderVersions = nextVersions,
        };
        var commitRequest = new SimulationCommitRequest(
            input.RequestId, nextSnapshot, Array.Empty<SimulationEvent>(), previous.Revision) { IntentHashOverride = intentHash };
        var committed = await _deps.Store.CommitAsync(commitRequest);
        if (!committed.Ok)
            return MutationResult<ZoneOutcomeApplyResult>.Refused(committed.Refusal!, committed.Receipt);
        var zoneNode = committed.Value is not null
            ? (ZoneCooldownState.FromSnapshot(committed.Value)?.Zones.TryGetValue(input.ZoneId, out var committedZone) == true
                ? ZoneCooldownProvider.RecordNode(committedZone)
                : recordNode)
            : recordNode;
        if (committed.Status == MutationStatus.Committed)
        {
            return MutationResult<ZoneOutcomeApplyResult>.Committed(
                new ZoneOutcomeApplyResult(committed.Value!, zoneNode), committed.Receipt!);
        }
        return MutationResult<ZoneOutcomeApplyResult>.Replayed(
            new ZoneOutcomeApplyResult(committed.Value!, zoneNode), committed.Receipt!);
    }
}
