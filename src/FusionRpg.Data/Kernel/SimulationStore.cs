using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// Simulation snapshot store on the W2 DataKernel, replacing the blueprint
/// `data-engine-store.ts` adapter. One kernel record per campaign
/// (`simulationSnapshot` kind, owner `world-sim`, schema v1); commits ride
/// kernel transactions so snapshot + events + receipt land atomically (D2),
/// and the receipt lookup seam reads kernel receipts back for replay checks.
/// </summary>
public sealed class DataKernelSimulationStore : SimulationStorePort, SimulationReceiptLookupPort
{
    public const string Owner = SimulationSnapshotKind.Owner;
    public const string SnapshotKindName = SimulationSnapshotKind.SnapshotKind;

    readonly DataKernel _kernel;

    public DataKernelSimulationStore(DataKernel kernel)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        _kernel.RegisterKind(SimulationKindRegistration.SnapshotKindDefinition());
    }

    public Task<ReadResult<SimulationSnapshot?>> LoadAsync(string campaignId)
    {
        var record = _kernel.GetRecord(SnapshotKindName, campaignId);
        if (record is null) return Task.FromResult(ReadResult<SimulationSnapshot?>.Success(null));
        return Task.FromResult(ReadResult<SimulationSnapshot?>.Success(ToSnapshot(record)));
    }

    public Task<MutationResult<SimulationSnapshot>> CommitAsync(SimulationCommitRequest request)
    {
        var (refusalMessage, intentHash) = ProviderRunner.ValidateCommitRequest(request);
        if (refusalMessage is not null)
        {
            return Task.FromResult(MutationResult<SimulationSnapshot>.Refused(
                new Refusal("invalid_request", refusalMessage), null));
        }

        var snapshot = request.Snapshot;
        var effectiveIntentHash = request.IntentHashOverride ?? intentHash!;
        var payload = SimulationValidation.SnapshotNode(snapshot);

        // Kernel revision advances in lockstep with snapshot revisions written by
        // this store (both count commits from 0), so the kernel's own
        // expectedRevision CAS is the authoritative stale_revision guard; the
        // caller's ExpectedRevision must already equal the current kernel
        // revision, which the read-modify-write in the engine guarantees.
        var current = _kernel.GetRecord(SnapshotKindName, snapshot.CampaignId);
        var currentRevision = current?.Revision ?? 0;
        if (request.ExpectedRevision is long expected && expected != currentRevision)
        {
            return Task.FromResult(MutationResult<SimulationSnapshot>.Refused(
                new Refusal("stale_revision",
                    $"Expected revision {expected}, actual {currentRevision}"),
                null));
        }

        var result = _kernel.Commit(new CommitRequest(
            Owner,
            request.RequestId,
            effectiveIntentHash,
            [new PutOperation(SnapshotKindName, snapshot.CampaignId, SimulationSnapshotKind.KindSchemaVersion, payload, currentRevision)],
            EventsToOutbox(request.Events, snapshot.Revision)));

        return Task.FromResult(result switch
        {
            CommitResult.Committed committed => MutationResult<SimulationSnapshot>.Committed(snapshot, ToReceiptRef(committed.Receipt)),
            CommitResult.Replayed replayed => MutationResult<SimulationSnapshot>.Replayed(
                LoadSnapshotOr(snapshot.CampaignId, snapshot), ToReceiptRef(replayed.Receipt)),
            CommitResult.Refused refused => MutationResult<SimulationSnapshot>.Refused(
                MapKernelRefusal(refused.RefusalDetail), refused.Receipt is null ? null : ToReceiptRef(refused.Receipt)),
            _ => MutationResult<SimulationSnapshot>.Refused(new Refusal("invalid_request", "unknown kernel result"), null),
        });
    }

    public Task<ReadResult<SimulationStoredReceipt?>> GetRequestReceiptAsync(string requestId)
    {
        var receipt = _kernel.GetReceipt(Owner, requestId);
        if (receipt is null) return Task.FromResult(ReadResult<SimulationStoredReceipt?>.Success(null));
        return Task.FromResult(ReadResult<SimulationStoredReceipt?>.Success(
            new SimulationStoredReceipt(ToReceiptRef(receipt), receipt.Accepted, receipt.Refusal)));
    }

    SimulationSnapshot LoadSnapshotOr(string campaignId, SimulationSnapshot fallback)
    {
        var record = _kernel.GetRecord(SnapshotKindName, campaignId);
        return record is null ? fallback : ToSnapshot(record);
    }

    static SimulationSnapshot ToSnapshot(RecordEnvelope record)
    {
        var data = record.Data as JsonObject ?? new JsonObject();
        var versions = new Dictionary<string, string>(StringComparer.Ordinal);
        if (data["providerVersions"] is JsonObject versionsNode)
            foreach (var (k, v) in versionsNode) versions[k] = v?.GetValue<string>() ?? "";
        var states = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        if (data["providerStates"] is JsonObject statesNode)
            foreach (var (k, v) in statesNode) states[k] = v?.DeepClone();
        return new SimulationSnapshot(
            data["schemaVersion"]?.GetValue<int>() ?? SimulationSnapshotKind.SchemaVersion,
            record.Id,
            data["lastTurn"]?.GetValue<int>() ?? 0,
            data["revision"]?.GetValue<long>() ?? record.Revision,
            versions,
            states,
            data["contentDigest"]?.GetValue<string>());
    }

    // Event ids include the resulting snapshot revision: the same event type in a
    // later tick is a different domain event and must not collide in the outbox.
    static IReadOnlyList<OutboxEventInput> EventsToOutbox(IReadOnlyList<SimulationEvent> events, long revision) =>
        events.Select((evt, index) => new OutboxEventInput(
            evt.Type,
            evt.Payload?.DeepClone(),
            $"evt:{Owner}:r{revision}:{index}:{evt.Type}")).ToList();

    static ReceiptRef ToReceiptRef(Receipt receipt) => new(
        receipt.ReceiptId, receipt.RequestId, receipt.IntentHash, receipt.Profile);

    static Refusal MapKernelRefusal(Refusal refusal) => refusal;
}
