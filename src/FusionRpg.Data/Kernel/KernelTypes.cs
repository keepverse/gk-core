using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FusionRpg.Contracts;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// Public kernel contract types, ported 1:1 from the Studio blueprint
/// `data-engine/src/types.ts` (ADR-0065 wave 2, D3). Payloads are
/// <see cref="JsonNode"/> trees; refusal details reuse the W1
/// <see cref="Refusal"/> shape so the assembly carries one refusal type.
/// </summary>
public sealed record RecordRef(string Relation, string Kind, string Id);

public sealed record RecordEnvelope(
    string Kind,
    string Id,
    string Owner,
    int SchemaVersion,
    long Revision,
    JsonNode? Data,
    IReadOnlyList<RecordRef> Refs,
    string CreatedAt,
    string UpdatedAt);

public sealed record KindValidationContext(string Kind, string Owner, int SchemaVersion);

/// <summary>Return issues (null/empty = valid) or throw; both forms are validation failures.</summary>
public delegate IReadOnlyList<string>? KindValidator(JsonNode? data, KindValidationContext context);

/// <summary>Migrates an old payload directly from <paramref name="fromVersion"/> to <paramref name="toVersion"/>.</summary>
public delegate JsonNode? KindMigrator(JsonNode? data, int fromVersion, int toVersion);

public sealed record KindDefinition(
    string Kind,
    string Owner,
    int SchemaVersion,
    KindValidator Validate,
    KindMigrator? Migrate = null);

public sealed record KindSummary(string Kind, string Owner, int SchemaVersion, bool HasMigrator);

/// <summary>A single record mutation inside a commit. `ExpectedRevision` 0 = must not exist (put) / must equal current (delete).</summary>
public abstract record KernelOperation;

public sealed record PutOperation(
    string Kind,
    string Id,
    int SchemaVersion,
    JsonNode? Data,
    long ExpectedRevision,
    IReadOnlyList<RecordRef>? Refs = null) : KernelOperation;

public sealed record DeleteOperation(string Kind, string Id, long ExpectedRevision) : KernelOperation;

public sealed record OutboxEventInput(string Type, JsonNode? Payload = null, string? EventId = null);

public sealed record CommitRequest(
    string Owner,
    string RequestId,
    string IntentHash,
    IReadOnlyList<KernelOperation> Operations,
    IReadOnlyList<OutboxEventInput>? Outbox = null,
    RuntimeProfilePin? Profile = null);

public static class KernelRefusalCodes
{
    public const string InvalidRequest = "invalid_request";
    public const string InvalidOperation = "invalid_operation";
    public const string UnknownKind = "unknown_kind";
    public const string OwnerMismatch = "owner_mismatch";
    public const string SchemaVersionUnsupported = "schema_version_unsupported";
    public const string ValidationFailed = "validation_failed";
    public const string InvalidRefs = "invalid_refs";
    public const string InvalidPayload = "invalid_payload";
    public const string StaleRevision = "stale_revision";
    public const string NotFound = "not_found";
    public const string IdempotencyConflict = "idempotency_conflict";
    public const string DuplicateEventId = "duplicate_event_id";
}

public enum RecordChangeAction
{
    Created,
    Updated,
    Deleted,
}

/// <summary>Writes `created|updated|deleted` (blueprint literals), not numbers.</summary>
public sealed class RecordChangeActionConverter : JsonConverter<RecordChangeAction>
{
    public override RecordChangeAction Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString() switch
        {
            "created" => RecordChangeAction.Created,
            "updated" => RecordChangeAction.Updated,
            "deleted" => RecordChangeAction.Deleted,
            var other => throw new JsonException($"Unknown RecordChangeAction \"{other}\""),
        };

    public override void Write(Utf8JsonWriter writer, RecordChangeAction value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            RecordChangeAction.Created => "created",
            RecordChangeAction.Updated => "updated",
            _ => "deleted",
        });
}

/// <summary>Resulting revision; 0 for a deleted record.</summary>
public sealed record RecordChange(
    string Kind,
    string Id,
    [property: JsonConverter(typeof(RecordChangeActionConverter))] RecordChangeAction Action,
    long Revision);

/// <summary>
/// Durable commit receipt. `Refused` commits still persist this receipt
/// (accepted=false) so the refusal replays identically (blueprint D2 shape).
/// </summary>
public sealed record Receipt(
    string ReceiptId,
    string Owner,
    string RequestId,
    string IntentHash,
    bool Accepted,
    string TxId,
    string CommittedAt,
    IReadOnlyList<RecordChange> Changes,
    IReadOnlyList<string> OutboxEventIds,
    Refusal? Refusal = null,
    RuntimeProfilePin? Profile = null);

/// <summary>`replayed` always carries an accepted receipt; replayed refusals return `refused`.</summary>
public abstract record CommitResult
{
    public abstract string Status { get; }

    public sealed record Committed(Receipt Receipt) : CommitResult
    {
        public override string Status => "committed";
    }

    public sealed record Replayed(Receipt Receipt) : CommitResult
    {
        public override string Status => "replayed";
    }

    public sealed record Refused(Refusal RefusalDetail, Receipt? Receipt) : CommitResult
    {
        public override string Status => "refused";
    }
}

public sealed record OutboxEvent(
    long Seq,
    string EventId,
    string Owner,
    string ReceiptId,
    string Type,
    JsonNode? Payload,
    string CreatedAt,
    string? DispatchedAt);

public sealed record ListOutboxOptions
{
    public string? Owner { get; init; }
    public long? AfterSeq { get; init; }

    /// <summary>Null/true = include dispatched (blueprint default); false = pending only.</summary>
    public bool? IncludeDispatched { get; init; }
    public int? Limit { get; init; }
}

public sealed record Lease(
    string Name,
    string Holder,
    string Token,
    long ExpiresAt,
    long Revision,
    string UpdatedAt);

public static class LeaseRefusalCodes
{
    public const string InvalidLease = "invalid_lease";
    public const string LeaseHeld = "lease_held";
    public const string LeaseLost = "lease_lost";
    public const string LeaseExpired = "lease_expired";
}

public sealed record LeaseCurrent(string Holder, long ExpiresAt, long Revision);

public sealed record LeaseRefusalInfo(string Code, string Message, LeaseCurrent? Current = null);

public abstract record LeaseAcquireResult
{
    public sealed record Acquired(Lease Lease) : LeaseAcquireResult;
    public sealed record Refused(LeaseRefusalInfo Refusal) : LeaseAcquireResult;
}

public abstract record LeaseRenewResult
{
    public sealed record Renewed(Lease Lease) : LeaseRenewResult;
    public sealed record Refused(LeaseRefusalInfo Refusal) : LeaseRenewResult;
}

public abstract record LeaseReleaseResult
{
    public sealed record Released(Lease Lease) : LeaseReleaseResult;
    public sealed record Refused(LeaseRefusalInfo Refusal) : LeaseReleaseResult;
}

public sealed record KindMigrationEntry(string Kind, string Id, int FromVersion, int ToVersion, long Revision);

public sealed record KindMigrationSkip(string Kind, string Id, int SchemaVersion, string Reason);

public sealed record KindMigrationReport(
    IReadOnlyList<KindMigrationEntry> Migrated,
    IReadOnlyList<KindMigrationSkip> Skipped)
{
    public const string ReasonUnregisteredKind = "unregistered_kind";
}

public sealed record DataKernelStats(
    int SchemaVersion,
    long RecordCount,
    long RefCount,
    long ReceiptCount,
    long OutboxCount,
    long PendingOutboxCount,
    long LeaseCount);

public sealed record DataExport(
    int SchemaVersion,
    string ExportedAt,
    IReadOnlyList<RecordEnvelope> Records,
    IReadOnlyList<Receipt> Receipts,
    IReadOnlyList<OutboxEvent> Outbox,
    IReadOnlyList<Lease> Leases);

public sealed record RecordCursor(string Kind, string Id);

public sealed record ListRecordsOptions
{
    public string? Kind { get; init; }
    public string? Owner { get; init; }
    public int? Limit { get; init; }

    /// <summary>Keyset cursor: return records strictly after this (kind, id) pair.</summary>
    public RecordCursor? After { get; init; }
}

public sealed record FindByRefQuery(string TargetKind, string TargetId, string? Relation = null, string? SourceKind = null);

/// <summary>Millisecond epoch clock (blueprint `Clock`); injectable for deterministic tests.</summary>
public delegate long KernelClock();

public sealed class DataKernelOptions
{
    /// <summary>SQLite database file path, or ":memory:".</summary>
    public required string Path { get; init; }
    public KernelClock? Clock { get; init; }
    public int? BusyTimeoutMs { get; init; }

    /// <summary>Domain kinds registered before the engine starts serving.</summary>
    public IEnumerable<KindDefinition>? Kinds { get; init; }
}
