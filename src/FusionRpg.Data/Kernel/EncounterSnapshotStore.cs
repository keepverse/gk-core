using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// Snapshot save result (blueprint `EncounterSnapshotSaveResult` union):
/// accepted saves carry status `committed`/`replayed` + id + revision;
/// refusals carry status `refused` + the typed refusal only.
/// </summary>
public sealed record EncounterSnapshotSaveResult(
    bool Ok,
    string Status,
    string? EncounterId,
    long Revision,
    Refusal? Refusal = null);

/// <summary>
/// Durable encounter-snapshot store on the W2 DataKernel, ported 1:1 from the
/// blueprint `DataEngineEncounterSnapshotStore` (`rpg-engine/src/encounter-snapshot-store.ts`):
/// kind `encounterSnapshot`, owner `rpg`, schemaVersion 1. Save validates the
/// v1 shape, derives the idempotent request id
/// `encounterSnapshot:{encounterId}:{expectedRevision}:{sha256 digest}` and
/// commits through the kernel with the snapshot profile pin. Load returns the
/// stored payload as-is; resume validates before trusting it (blueprint
/// behaviour; typed EncounterState resume belongs to the tactical legion plan).
/// </summary>
public sealed class EncounterSnapshotStore
{
    public const string Owner = "rpg";
    public const string SnapshotKindName = "encounterSnapshot";
    public const int SnapshotKindSchemaVersion = EncounterSnapshotValidation.SchemaVersion;

    readonly DataKernel _kernel;

    public EncounterSnapshotStore(DataKernel kernel)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        if (!_kernel.ListKinds().Any(k => k.Kind == SnapshotKindName))
        {
            _kernel.RegisterKind(new KindDefinition(
                SnapshotKindName, Owner, SnapshotKindSchemaVersion,
                (data, _) => EncounterSnapshotValidation.ValidateEncounterSnapshotV1(data)));
        }
    }

    public EncounterSnapshotSaveResult SaveSnapshot(JsonObject snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var issues = EncounterSnapshotValidation.ValidateEncounterSnapshotV1(snapshot);
        if (issues.Count > 0)
            return Refused(InvalidSnapshot(issues));

        var encounterId = SafeString(snapshot, "encounterId");
        // Validation guarantees a non-empty string encounterId; the guard keeps
        // a hostile whitespace-only id refusing instead of hitting the kernel's
        // trim-based argument guard.
        if (string.IsNullOrWhiteSpace(encounterId))
            return Refused(InvalidSnapshot(new[] { "encounterId must be non-empty" }));

        var existing = _kernel.GetRecord(SnapshotKindName, encounterId);
        var expectedRevision = existing?.Revision ?? 0;
        var intentHash = DigestJson(snapshot);
        var requestId = $"encounterSnapshot:{encounterId}:{expectedRevision}:{intentHash}";

        var result = _kernel.Commit(new CommitRequest(
            Owner,
            requestId,
            intentHash,
            new KernelOperation[]
            {
                new PutOperation(
                    SnapshotKindName,
                    encounterId,
                    SnapshotKindSchemaVersion,
                    FusionRpg.Contracts.CanonicalJson.DeepClone(snapshot),
                    expectedRevision),
            },
            null,
            ProfileFromSnapshot(snapshot["profilePin"])));

        switch (result)
        {
            case CommitResult.Committed committed:
                return new EncounterSnapshotSaveResult(
                    true, "committed", encounterId,
                    RevisionOf("committed", committed.Receipt, encounterId));
            case CommitResult.Replayed replayed:
                return new EncounterSnapshotSaveResult(
                    true, "replayed", encounterId,
                    RevisionOf("replayed", replayed.Receipt, encounterId));
            case CommitResult.Refused refused:
                return Refused(refused.RefusalDetail);
            default:
                return Refused(new Refusal("invalid_request", "unknown kernel commit result"));
        }
    }

    /// <summary>
    /// Blueprint `loadSnapshot`: returns the stored payload as-is (null when
    /// absent or empty id). Resume validates the returned payload.
    /// </summary>
    public JsonNode? LoadSnapshot(string encounterId)
    {
        if (string.IsNullOrWhiteSpace(encounterId)) return null;
        var record = _kernel.GetRecord(SnapshotKindName, encounterId);
        return record?.Data;
    }

    static EncounterSnapshotSaveResult Refused(Refusal refusal) =>
        new(false, "refused", null, 0, refusal);

    static Refusal InvalidSnapshot(IReadOnlyList<string> issues)
    {
        var listed = new JsonArray();
        foreach (var issue in issues.Take(20)) listed.Add(JsonValue.Create(issue));
        return new Refusal(
            "encounter_snapshot_invalid",
            "Encounter snapshot failed schema validation",
            new Dictionary<string, JsonNode?> { ["issues"] = listed });
    }

    static string DigestJson(JsonNode? value) =>
        "sha256:" + FusionRpg.Contracts.CanonicalJson.ComputeIntentHash(value);

    long RevisionOf(string status, Receipt receipt, string encounterId)
    {
        if (status == "replayed")
        {
            var existing = _kernel.GetRecord(SnapshotKindName, encounterId);
            if (existing is not null) return existing.Revision;
        }
        foreach (var change in receipt.Changes)
        {
            if (change.Kind == SnapshotKindName && change.Id == encounterId) return change.Revision;
        }
        return 0;
    }

    static string? SafeString(JsonObject o, string field)
    {
        var node = o[field];
        if (node is null) return null;
        return FusionRpg.Contracts.CanonicalJson.KindOfPublic(node) == System.Text.Json.JsonValueKind.String
            ? node.GetValue<string>()
            : null;
    }

    static RuntimeProfilePin? ProfileFromSnapshot(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        var contentPins = o["contentPins"] is JsonArray arr
            ? arr.OfType<JsonObject>().Select(pin => new ContentPackPin(
                SafeString(pin, "id")!,
                SafeString(pin, "version")!,
                SafeString(pin, "digest")!,
                SafeString(pin, "integrity"))).ToList()
            : null;
        return new RuntimeProfilePin(
            SafeString(o, "rulesetId")!,
            SafeString(o, "profileVersion")!,
            SafeString(o, "profileDigest")!,
            SafeString(o, "runtimeVersion")!,
            contentPins);
    }
}
