using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using Microsoft.Data.Sqlite;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// Generic record kernel with kind registry, CAS commits, durable receipts,
/// transactional outbox, and fencing-token leases — ported 1:1 from the
/// Studio blueprint `DataEngine` (`data-engine/src/engine.ts`, schema v2)
/// into its existing `FusionRpg.Data` home per D3. One SQLite connection,
/// WAL on file databases, every public operation serialized on a lock
/// (blueprint relies on `DatabaseSync` single-connection discipline).
/// Payloads persist as JSON text next to the domain store tables; receipts
/// persist camelCase JSON so stored field names keep blueprint spelling.
/// </summary>
public sealed class DataKernel : IDisposable
{
    public const int SchemaVersion = KernelSchema.CurrentVersion;

    const int DefaultBusyTimeoutMs = 5000;
    const int DefaultListLimit = 1000;
    const int DefaultOutboxLimit = 100;
    const int MaxListLimit = 10000;

    // CamelCase + omit-null: stored receipt/ref JSON keeps blueprint field names AND
    // shape (undefined fields absent, never explicit null) — cross-format compatible
    // with blueprint-written rows in both directions (W2 audit M1).
    static readonly JsonSerializerOptions ReceiptJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = CanonicalJson.Relaxed.Encoder,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    sealed class KernelRefusalException(Refusal detail) : Exception(detail.Message)
    {
        public Refusal Detail { get; } = detail;
    }

    sealed record RecordRow(string Kind, string Id, string Owner, int SchemaVersion, long Revision,
        string DataJson, string RefsJson, string CreatedAt, string UpdatedAt);

    sealed record ReceiptRow(string IntentHash, bool Accepted, string ReceiptJson, string? RequestDigest);

    readonly SqliteConnection _db;
    readonly string _path;
    readonly KernelClock _clock;
    readonly KindRegistry _registry = new();
    readonly object _gate = new();
    bool _closed;

    public DataKernel(DataKernelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.Path))
            throw new ArgumentException("DataKernel requires a non-empty database path");

        _path = options.Path;
        _clock = options.Clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var busyTimeoutMs = options.BusyTimeoutMs ?? DefaultBusyTimeoutMs;
        if (busyTimeoutMs < 0)
            throw new ArgumentException("busyTimeoutMs must be a non-negative integer");

        if (_path != ":memory:")
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Pooling = false,
        };
        _db = new SqliteConnection(csb.ToString());
        try
        {
            _db.Open();
            KernelSql.Exec(_db, $"PRAGMA busy_timeout = {busyTimeoutMs}");

            // Reject a future kernel schema before any write/PRAGMA mutates the file.
            var initialVersion = KernelSchema.ReadUserVersion(_db);
            if (initialVersion > SchemaVersion)
                throw new InvalidOperationException(
                    $"Unsupported database schema version {initialVersion}; kernel supports up to {SchemaVersion}");

            KernelSql.Exec(_db, "PRAGMA foreign_keys = ON");
            if (_path != ":memory:")
                EnterWalMode(busyTimeoutMs);
            KernelSql.Exec(_db, "PRAGMA synchronous = FULL");
            KernelSchema.ApplyMigrations(_db, SafeRollback);

            if (_path != ":memory:")
            {
                var mode = ReadJournalMode();
                if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"SQLite database is not in WAL mode (got {mode})");
            }

            foreach (var kind in options.Kinds ?? [])
                _registry.Register(kind);
        }
        catch
        {
            try { _db.Dispose(); } catch { /* already closed or never opened fully */ }
            throw;
        }
    }

    public string PathName => _path;

    public void Close()
    {
        lock (_gate)
        {
            if (_closed) return;
            _db.Dispose();
            _closed = true;
        }
    }

    public void Dispose() => Close();

    public void RegisterKind(KindDefinition definition)
    {
        lock (_gate)
        {
            EnsureOpen();
            _registry.Register(definition);
        }
    }

    public IReadOnlyList<KindSummary> ListKinds()
    {
        lock (_gate)
        {
            EnsureOpen();
            return _registry.List();
        }
    }

    // ------------------------------------------------------------------ records

    public RecordEnvelope? GetRecord(string kind, string id)
    {
        lock (_gate)
        {
            EnsureOpen();
            if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("kind and id must be non-empty strings");
            var row = SelectRecordRow(kind, id);
            return row is null ? null : ToEnvelope(row);
        }
    }

    public IReadOnlyList<RecordEnvelope> ListRecords(ListRecordsOptions? options = null)
    {
        lock (_gate)
        {
            EnsureOpen();
            options ??= new ListRecordsOptions();
            var where = new List<string>();
            var pars = new List<(string Name, object Value)>();
            var i = 0;
            if (options.Kind is not null)
            {
                if (string.IsNullOrWhiteSpace(options.Kind)) throw new ArgumentException("kind must be a non-empty string");
                where.Add($"kind = $p{i}"); pars.Add(($"$p{i}", options.Kind)); i++;
            }
            if (options.Owner is not null)
            {
                if (string.IsNullOrWhiteSpace(options.Owner)) throw new ArgumentException("owner must be a non-empty string");
                where.Add($"owner = $p{i}"); pars.Add(($"$p{i}", options.Owner)); i++;
            }
            if (options.After is not null)
            {
                if (string.IsNullOrWhiteSpace(options.After.Kind) || string.IsNullOrWhiteSpace(options.After.Id))
                    throw new ArgumentException("after cursor requires non-empty kind and id");
                where.Add($"(kind > $p{i} OR (kind = $p{i + 1} AND id > $p{i + 2}))");
                pars.Add(($"$p{i}", options.After.Kind));
                pars.Add(($"$p{i + 1}", options.After.Kind));
                pars.Add(($"$p{i + 2}", options.After.Id));
                i += 3;
            }
            var limit = NormalizeLimit(options.Limit, DefaultListLimit);
            var sql = $"SELECT kind, id, owner, schema_version, revision, data_json, refs_json, created_at, updated_at FROM records " +
                      (where.Count > 0 ? $"WHERE {string.Join(" AND ", where)} " : "") +
                      $"ORDER BY kind, id LIMIT $p{i}";
            pars.Add(($"$p{i}", limit));

            using var cmd = _db.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (name, value) in pars) cmd.Parameters.AddWithValue(name, value);
            return ReadEnvelopes(cmd);
        }
    }

    public IReadOnlyList<RecordEnvelope> FindRecordsByRef(FindByRefQuery query)
    {
        lock (_gate)
        {
            EnsureOpen();
            ArgumentNullException.ThrowIfNull(query);
            if (string.IsNullOrWhiteSpace(query.TargetKind) || string.IsNullOrWhiteSpace(query.TargetId))
                throw new ArgumentException("targetKind and targetId must be non-empty strings");
            if (query.Relation is not null && string.IsNullOrWhiteSpace(query.Relation))
                throw new ArgumentException("relation must be a non-empty string");
            if (query.SourceKind is not null && string.IsNullOrWhiteSpace(query.SourceKind))
                throw new ArgumentException("sourceKind must be a non-empty string");

            var where = new List<string> { "rr.target_kind = $p0", "rr.target_id = $p1" };
            var pars = new List<(string, object)> { ("$p0", query.TargetKind), ("$p1", query.TargetId) };
            var i = 2;
            if (query.Relation is not null) { where.Add($"rr.relation = $p{i}"); pars.Add(($"$p{i}", query.Relation)); i++; }
            if (query.SourceKind is not null) { where.Add($"r.kind = $p{i}"); pars.Add(($"$p{i}", query.SourceKind)); i++; }

            using var cmd = _db.CreateCommand();
            cmd.CommandText =
                "SELECT DISTINCT r.kind, r.id, r.owner, r.schema_version, r.revision, r.data_json, r.refs_json, r.created_at, r.updated_at " +
                "FROM record_refs rr JOIN records r ON r.kind = rr.source_kind AND r.id = rr.source_id " +
                $"WHERE {string.Join(" AND ", where)} ORDER BY r.kind, r.id";
            foreach (var (name, value) in pars) cmd.Parameters.AddWithValue(name, value);
            return ReadEnvelopes(cmd);
        }
    }

    // ------------------------------------------------------------------ commit

    public CommitResult Commit(CommitRequest request)
    {
        lock (_gate)
        {
            EnsureOpen();
            if (ValidateIdentity(request) is { } identityRefusal)
                return new CommitResult.Refused(identityRefusal, null);

            string requestDigest;
            try
            {
                requestDigest = CanonicalJson.ComputeIntentHash(BuildRequestBodyNode(request));
            }
            catch (Exception ex)
            {
                return new CommitResult.Refused(new Refusal(
                    KernelRefusalCodes.InvalidPayload,
                    $"Request body is not canonicalizable: {ex.Message}"), null);
            }

            KernelSql.Exec(_db, "BEGIN IMMEDIATE");
            try
            {
                var existing = SelectReceiptRow(request.Owner, request.RequestId);
                if (existing is not null)
                {
                    var hashMatches = existing.IntentHash == request.IntentHash;
                    var digestMatches = existing.RequestDigest is null || existing.RequestDigest == requestDigest;
                    var existingReceipt = DeserializeReceipt(existing.ReceiptJson);
                    var profileMatches =
                        CanonicalJson.Serialize(ProfileNode(existingReceipt.Profile)) ==
                        CanonicalJson.Serialize(ProfileNode(request.Profile));
                    KernelSql.Exec(_db, "ROLLBACK");
                    if (hashMatches && digestMatches && profileMatches)
                    {
                        if (existingReceipt.Accepted)
                            return new CommitResult.Replayed(existingReceipt);
                        return new CommitResult.Refused(
                            existingReceipt.Refusal ?? new Refusal(KernelRefusalCodes.InvalidRequest,
                                "Stored refusal receipt has no refusal detail"),
                            existingReceipt);
                    }
                    var message = !profileMatches
                        ? $"requestId \"{request.RequestId}\" was already used under a different profile pin"
                        : hashMatches
                            ? $"requestId \"{request.RequestId}\" was already used with a different request body"
                            : $"requestId \"{request.RequestId}\" was already used with a different intentHash";
                    return new CommitResult.Refused(new Refusal(
                        KernelRefusalCodes.IdempotencyConflict, message,
                        new Dictionary<string, JsonNode?>
                        {
                            ["owner"] = JsonValue.Create(request.Owner),
                            ["requestId"] = JsonValue.Create(request.RequestId),
                        }), null);
                }

                // Apply inside a savepoint so an expected refusal rolls back only
                // the domain changes, then persist its refusal receipt atomically.
                KernelSql.Exec(_db, "SAVEPOINT command_apply");
                try
                {
                    var receipt = ApplyCommitInTransaction(request, requestDigest);
                    KernelSql.Exec(_db, "RELEASE command_apply");
                    KernelSql.Exec(_db, "COMMIT");
                    return new CommitResult.Committed(receipt);
                }
                catch (KernelRefusalException ex)
                {
                    KernelSql.Exec(_db, "ROLLBACK TO command_apply");
                    KernelSql.Exec(_db, "RELEASE command_apply");
                    var receipt = BuildReceipt(request, accepted: false, [], [], ex.Detail);
                    InsertReceipt(receipt, requestDigest);
                    KernelSql.Exec(_db, "COMMIT");
                    return new CommitResult.Refused(ex.Detail, receipt);
                }
            }
            catch
            {
                SafeRollback();
                throw;
            }
        }
    }

    public Receipt? GetReceipt(string owner, string requestId)
    {
        lock (_gate)
        {
            EnsureOpen();
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(requestId))
                throw new ArgumentException("owner and requestId must be non-empty strings");
            var row = SelectReceiptRow(owner, requestId);
            return row is null ? null : DeserializeReceipt(row.ReceiptJson);
        }
    }

    public IReadOnlyList<OutboxEvent> ListOutbox(ListOutboxOptions? options = null)
    {
        lock (_gate)
        {
            EnsureOpen();
            options ??= new ListOutboxOptions();
            var where = new List<string>();
            var pars = new List<(string, object)>();
            var i = 0;
            if (options.Owner is not null)
            {
                if (string.IsNullOrWhiteSpace(options.Owner)) throw new ArgumentException("owner must be a non-empty string");
                where.Add($"owner = $p{i}"); pars.Add(($"$p{i}", options.Owner)); i++;
            }
            if (options.AfterSeq is not null)
            {
                if (options.AfterSeq < 0) throw new ArgumentException("afterSeq must be a non-negative integer");
                where.Add($"seq > $p{i}"); pars.Add(($"$p{i}", options.AfterSeq.Value)); i++;
            }
            if (options.IncludeDispatched == false)
                where.Add("dispatched_at IS NULL");
            var limit = NormalizeLimit(options.Limit, DefaultOutboxLimit);

            using var cmd = _db.CreateCommand();
            cmd.CommandText =
                "SELECT seq, event_id, owner, receipt_id, type, payload_json, created_at, dispatched_at FROM outbox " +
                (where.Count > 0 ? $"WHERE {string.Join(" AND ", where)} " : "") +
                $"ORDER BY seq LIMIT $p{i}";
            foreach (var (name, value) in pars) cmd.Parameters.AddWithValue(name, value);
            cmd.Parameters.AddWithValue($"$p{i}", limit);

            var events = new List<OutboxEvent>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                events.Add(new OutboxEvent(
                    reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetString(4), ParseNode(reader.GetString(5)), reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7)));
            }
            return events;
        }
    }

    public int AckOutbox(IReadOnlyList<string> eventIds)
    {
        lock (_gate)
        {
            EnsureOpen();
            ArgumentNullException.ThrowIfNull(eventIds);
            foreach (var eventId in eventIds)
            {
                if (string.IsNullOrWhiteSpace(eventId))
                    throw new ArgumentException("eventId must be a non-empty string");
            }
            if (eventIds.Count == 0) return 0;

            var now = NowIso();
            KernelSql.Exec(_db, "BEGIN IMMEDIATE");
            try
            {
                var acknowledged = 0;
                using var cmd = _db.CreateCommand();
                cmd.CommandText = "UPDATE outbox SET dispatched_at = $now WHERE event_id = $id AND dispatched_at IS NULL";
                cmd.Parameters.AddWithValue("$now", now);
                var idParam = cmd.Parameters.AddWithValue("$id", "");
                foreach (var eventId in eventIds)
                {
                    idParam.Value = eventId;
                    acknowledged += cmd.ExecuteNonQuery();
                }
                KernelSql.Exec(_db, "COMMIT");
                return acknowledged;
            }
            catch
            {
                SafeRollback();
                throw;
            }
        }
    }

    // ------------------------------------------------------------------ leases

    public Lease? GetLease(string name)
    {
        lock (_gate)
        {
            EnsureOpen();
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("lease name must be a non-empty string");
            return KernelLeases.GetLease(_db, name);
        }
    }

    public LeaseAcquireResult AcquireLease(string name, string holder, long ttlMs)
    {
        lock (_gate)
        {
            EnsureOpen();
            return KernelLeases.Acquire(_db, _clock, SafeRollback, name, holder, ttlMs);
        }
    }

    public LeaseRenewResult RenewLease(string name, string holder, string token, long ttlMs)
    {
        lock (_gate)
        {
            EnsureOpen();
            return KernelLeases.Renew(_db, _clock, SafeRollback, name, holder, token, ttlMs);
        }
    }

    public LeaseReleaseResult ReleaseLease(string name, string holder, string token)
    {
        lock (_gate)
        {
            EnsureOpen();
            return KernelLeases.Release(_db, SafeRollback, name, holder, token);
        }
    }

    // ------------------------------------------------------------------ migrations / backup / export / stats

    public KindMigrationReport MigrateRecords()
    {
        lock (_gate)
        {
            EnsureOpen();
            return MigratePayloadRecords();
        }
    }

    public void BackupTo(string destinationPath)
    {
        lock (_gate)
        {
            EnsureOpen();
            if (string.IsNullOrWhiteSpace(destinationPath))
                throw new ArgumentException("backup destination path must be a non-empty string");
            if (_path != ":memory:" && destinationPath == _path)
                throw new InvalidOperationException("backup destination must differ from the live database path");
            var dir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "VACUUM INTO $dest";
            cmd.Parameters.AddWithValue("$dest", destinationPath);
            cmd.ExecuteNonQuery();
        }
    }

    public DataExport ExportData()
    {
        lock (_gate)
        {
            EnsureOpen();
            KernelSql.Exec(_db, "BEGIN DEFERRED");
            try
            {
                var schemaVersion = KernelSchema.ReadUserVersion(_db);
                var records = ReadAllEnvelopes(
                    "SELECT kind, id, owner, schema_version, revision, data_json, refs_json, created_at, updated_at FROM records ORDER BY kind, id");
                var receipts = new List<Receipt>();
                using (var cmd = _db.CreateCommand())
                {
                    cmd.CommandText = "SELECT receipt_json FROM receipts ORDER BY owner, request_id";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read()) receipts.Add(DeserializeReceipt(reader.GetString(0)));
                }
                var outbox = new List<OutboxEvent>();
                using (var cmd = _db.CreateCommand())
                {
                    cmd.CommandText = "SELECT seq, event_id, owner, receipt_id, type, payload_json, created_at, dispatched_at FROM outbox ORDER BY seq";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        outbox.Add(new OutboxEvent(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                            reader.GetString(3), reader.GetString(4), ParseNode(reader.GetString(5)),
                            reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7)));
                    }
                }
                var leases = new List<Lease>();
                using (var cmd = _db.CreateCommand())
                {
                    cmd.CommandText = "SELECT name, holder, token, expires_at, revision, updated_at FROM leases ORDER BY name";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        leases.Add(new Lease(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                            reader.GetInt64(3), reader.GetInt64(4), reader.GetString(5)));
                    }
                }
                var export = new DataExport(schemaVersion, NowIso(), records, receipts, outbox, leases);
                KernelSql.Exec(_db, "COMMIT");
                return export;
            }
            catch
            {
                SafeRollback();
                throw;
            }
        }
    }

    public DataKernelStats Stats()
    {
        lock (_gate)
        {
            EnsureOpen();
            KernelSql.Exec(_db, "BEGIN DEFERRED");
            try
            {
                long Count(string sql)
                {
                    using var cmd = _db.CreateCommand();
                    cmd.CommandText = sql;
                    return Convert.ToInt64(cmd.ExecuteScalar());
                }
                var stats = new DataKernelStats(
                    KernelSchema.ReadUserVersion(_db),
                    Count("SELECT COUNT(*) FROM records"),
                    Count("SELECT COUNT(*) FROM record_refs"),
                    Count("SELECT COUNT(*) FROM receipts"),
                    Count("SELECT COUNT(*) FROM outbox"),
                    Count("SELECT COUNT(*) FROM outbox WHERE dispatched_at IS NULL"),
                    Count("SELECT COUNT(*) FROM leases"));
                KernelSql.Exec(_db, "COMMIT");
                return stats;
            }
            catch
            {
                SafeRollback();
                throw;
            }
        }
    }

    // ------------------------------------------------------------------ internals

    void EnsureOpen()
    {
        if (_closed) throw new InvalidOperationException("DataKernel is closed");
    }

    string NowIso() => KernelTime.Iso(_clock());

    void SafeRollback()
    {
        try { KernelSql.Exec(_db, "ROLLBACK"); }
        catch (SqliteException) { /* transaction already closed */ }
    }

    string ReadJournalMode()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode";
        return cmd.ExecuteScalar()?.ToString() ?? "";
    }

    void EnterWalMode(int busyTimeoutMs)
    {
        // SQLite can return SQLITE_BUSY from the journal_mode pragma without
        // honoring busy_timeout when two connections open a fresh file at once.
        var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(busyTimeoutMs);
        while (true)
        {
            try
            {
                using var cmd = _db.CreateCommand();
                cmd.CommandText = "PRAGMA journal_mode = WAL";
                var mode = cmd.ExecuteScalar()?.ToString();
                if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"SQLite database could not enter WAL mode (got {mode})");
                return;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6 || ex.Message.Contains("locked", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("busy", StringComparison.OrdinalIgnoreCase))
            {
                if (DateTime.UtcNow >= deadline) throw;
                Thread.Sleep(25);
            }
        }
    }

    static int NormalizeLimit(int? limit, int fallback)
    {
        if (limit is null) return fallback;
        if (limit < 1) throw new ArgumentException("limit must be a positive integer");
        return Math.Min(limit.Value, MaxListLimit);
    }

    static string EncodeIdSegment(string value) => value.Replace("%", "%25").Replace(":", "%3A");
    static string ReceiptIdFor(string owner, string requestId) => $"rc:{EncodeIdSegment(owner)}:{EncodeIdSegment(requestId)}";
    static string DefaultEventId(string owner, string requestId, int index) => $"evt:{EncodeIdSegment(owner)}:{EncodeIdSegment(requestId)}:{index}";

    static JsonNode? ParseNode(string json) => JsonNode.Parse(json);

    static string SerializePayload(JsonNode? value) =>
        CanonicalJson.ToSerializableCopy(value)?.ToJsonString(CanonicalJson.Relaxed) ?? "null";

    static string SerializeReceipt(Receipt receipt) =>
        JsonSerializer.Serialize(receipt, ReceiptJsonOptions);

    static Receipt DeserializeReceipt(string json) =>
        JsonSerializer.Deserialize<Receipt>(json, ReceiptJsonOptions)
        ?? throw new InvalidOperationException("Stored receipt JSON deserialized to null");

    static JsonNode? ProfileNode(RuntimeProfilePin? profile) =>
        profile is null ? null : JsonNode.Parse(JsonSerializer.Serialize(profile, ReceiptJsonOptions));

    static Refusal? ValidateIdentity(CommitRequest? request)
    {
        if (request is null)
            return new Refusal(KernelRefusalCodes.InvalidRequest, "Commit request must be an object");
        if (string.IsNullOrWhiteSpace(request.Owner))
            return new Refusal(KernelRefusalCodes.InvalidRequest, "owner must be a non-empty string");
        if (string.IsNullOrWhiteSpace(request.RequestId))
            return new Refusal(KernelRefusalCodes.InvalidRequest, "requestId must be a non-empty string");
        if (string.IsNullOrWhiteSpace(request.IntentHash))
            return new Refusal(KernelRefusalCodes.InvalidRequest, "intentHash must be a non-empty string");
        return null;
    }

    static JsonObject BuildRequestBodyNode(CommitRequest request)
    {
        var ops = new JsonArray();
        foreach (var op in request.Operations ?? [])
        {
            switch (op)
            {
                case PutOperation put:
                {
                    var node = new JsonObject
                    {
                        ["op"] = "put",
                        ["kind"] = put.Kind,
                        ["id"] = put.Id,
                        ["schemaVersion"] = put.SchemaVersion,
                        ["data"] = put.Data?.DeepClone(),
                        ["expectedRevision"] = put.ExpectedRevision,
                    };
                    if (put.Refs is not null)
                    {
                        var refs = new JsonArray();
                        foreach (var r in put.Refs)
                            refs.Add(new JsonObject { ["relation"] = r.Relation, ["kind"] = r.Kind, ["id"] = r.Id });
                        node["refs"] = refs;
                    }
                    ops.Add(node);
                    break;
                }
                case DeleteOperation del:
                    ops.Add(new JsonObject
                    {
                        ["op"] = "delete",
                        ["kind"] = del.Kind,
                        ["id"] = del.Id,
                        ["expectedRevision"] = del.ExpectedRevision,
                    });
                    break;
                default:
                    ops.Add(new JsonObject { ["op"] = op?.GetType().Name });
                    break;
            }
        }

        var outbox = new JsonArray();
        foreach (var evt in request.Outbox ?? [])
        {
            var node = new JsonObject { ["type"] = evt.Type };
            if (evt.Payload is not null) node["payload"] = evt.Payload.DeepClone();
            if (evt.EventId is not null) node["eventId"] = evt.EventId;
            outbox.Add(node);
        }

        var body = new JsonObject
        {
            ["operations"] = ops,
            ["outbox"] = outbox,
        };
        if (request.Profile is not null)
            body["profile"] = ProfileNode(request.Profile);
        return body;
    }

    Receipt BuildReceipt(CommitRequest request, bool accepted, IReadOnlyList<RecordChange> changes,
        IReadOnlyList<string> outboxEventIds, Refusal? refusal = null) =>
        new(
            ReceiptIdFor(request.Owner, request.RequestId),
            request.Owner,
            request.RequestId,
            request.IntentHash,
            accepted,
            Guid.NewGuid().ToString(),
            NowIso(),
            changes,
            outboxEventIds,
            refusal,
            request.Profile);

    void InsertReceipt(Receipt receipt, string? requestDigest)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText =
            "INSERT INTO receipts (receipt_id, owner, request_id, intent_hash, accepted, receipt_json, created_at, request_digest) " +
            "VALUES ($receiptId, $owner, $requestId, $intentHash, $accepted, $receiptJson, $createdAt, $digest)";
        cmd.Parameters.AddWithValue("$receiptId", receipt.ReceiptId);
        cmd.Parameters.AddWithValue("$owner", receipt.Owner);
        cmd.Parameters.AddWithValue("$requestId", receipt.RequestId);
        cmd.Parameters.AddWithValue("$intentHash", receipt.IntentHash);
        cmd.Parameters.AddWithValue("$accepted", receipt.Accepted ? 1 : 0);
        cmd.Parameters.AddWithValue("$receiptJson", SerializeReceipt(receipt));
        cmd.Parameters.AddWithValue("$createdAt", receipt.CommittedAt);
        cmd.Parameters.AddWithValue("$digest", (object?)requestDigest ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    ReceiptRow? SelectReceiptRow(string owner, string requestId)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText =
            "SELECT intent_hash, accepted, receipt_json, request_digest FROM receipts WHERE owner = $owner AND request_id = $requestId";
        cmd.Parameters.AddWithValue("$owner", owner);
        cmd.Parameters.AddWithValue("$requestId", requestId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        return new ReceiptRow(
            reader.GetString(0), reader.GetInt64(1) != 0, reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3));
    }

    RecordRow? SelectRecordRow(string kind, string id)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText =
            "SELECT kind, id, owner, schema_version, revision, data_json, refs_json, created_at, updated_at FROM records WHERE kind = $kind AND id = $id";
        cmd.Parameters.AddWithValue("$kind", kind);
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadRecordRow(reader) : null;
    }

    static RecordRow ReadRecordRow(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2),
        reader.GetInt32(3), reader.GetInt64(4), reader.GetString(5),
        reader.GetString(6), reader.GetString(7), reader.GetString(8));

    static RecordEnvelope ToEnvelope(RecordRow row)
    {
        var refs = JsonSerializer.Deserialize<List<RecordRef>>(row.RefsJson, ReceiptJsonOptions) ?? [];
        return new RecordEnvelope(row.Kind, row.Id, row.Owner, row.SchemaVersion, row.Revision,
            ParseNode(row.DataJson), refs, row.CreatedAt, row.UpdatedAt);
    }

    List<RecordEnvelope> ReadEnvelopes(SqliteCommand cmd)
    {
        var list = new List<RecordEnvelope>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) list.Add(ToEnvelope(ReadRecordRow(reader)));
        return list;
    }

    List<RecordEnvelope> ReadAllEnvelopes(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        return ReadEnvelopes(cmd);
    }

    static KernelRefusalException Refuse(string code, string message, IReadOnlyDictionary<string, JsonNode?>? details = null) =>
        new(new Refusal(code, message, details));

    static Dictionary<string, JsonNode?> Details(params (string Key, JsonNode? Value)[] entries)
    {
        var d = new Dictionary<string, JsonNode?>();
        foreach (var (key, value) in entries) d[key] = value;
        return d;
    }

    IReadOnlyList<string> ValidateKind(KindDefinition definition, JsonNode? data)
    {
        try
        {
            var issues = definition.Validate(data, new KindValidationContext(definition.Kind, definition.Owner, definition.SchemaVersion));
            return issues ?? [];
        }
        catch (Exception ex)
        {
            return [ex.Message];
        }
    }

    static List<RecordRef> NormalizeRefs(IReadOnlyList<RecordRef>? refs)
    {
        if (refs is null) return [];
        var seen = new HashSet<(string, string, string)>();
        var result = new List<RecordRef>();
        for (var i = 0; i < refs.Count; i++)
        {
            var r = refs[i];
            if (r is null || string.IsNullOrWhiteSpace(r.Relation) || string.IsNullOrWhiteSpace(r.Kind) || string.IsNullOrWhiteSpace(r.Id))
                throw Refuse(KernelRefusalCodes.InvalidRefs, $"refs[{i}] requires non-empty relation, kind, and id");
            if (seen.Add((r.Relation, r.Kind, r.Id)))
                result.Add(r);
        }
        return result;
    }

    Receipt ApplyCommitInTransaction(CommitRequest request, string requestDigest)
    {
        var operations = request.Operations
            ?? throw Refuse(KernelRefusalCodes.InvalidRequest, "operations must be an array");

        var changes = new List<RecordChange>();
        foreach (var operation in operations)
            changes.Add(ApplyOperation(request.Owner, operation));

        var now = NowIso();
        var outboxInputs = request.Outbox ?? [];
        var eventIds = new List<string>();
        var events = new List<(string EventId, string Type, string PayloadJson)>();
        var seenEventIds = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < outboxInputs.Count; index++)
        {
            var evt = outboxInputs[index];
            if (evt is null)
                throw Refuse(KernelRefusalCodes.InvalidRequest, $"outbox[{index}] must be an object");
            if (string.IsNullOrWhiteSpace(evt.Type))
                throw Refuse(KernelRefusalCodes.InvalidRequest, $"outbox[{index}].type must be a non-empty string");
            if (evt.EventId is not null && string.IsNullOrWhiteSpace(evt.EventId))
                throw Refuse(KernelRefusalCodes.InvalidRequest, $"outbox[{index}].eventId must be a non-empty string");
            var eventId = evt.EventId ?? DefaultEventId(request.Owner, request.RequestId, index);
            if (!seenEventIds.Add(eventId))
                throw Refuse(KernelRefusalCodes.DuplicateEventId, $"Duplicate eventId \"{eventId}\" in request");
            if (OutboxEventExists(eventId))
                throw Refuse(KernelRefusalCodes.DuplicateEventId, $"Outbox eventId \"{eventId}\" already exists");
            var payloadJson = SerializePayload(evt.Payload);
            eventIds.Add(eventId);
            events.Add((eventId, evt.Type, payloadJson));
        }

        var receipt = new Receipt(
            ReceiptIdFor(request.Owner, request.RequestId),
            request.Owner,
            request.RequestId,
            request.IntentHash,
            Accepted: true,
            Guid.NewGuid().ToString(),
            now,
            changes,
            eventIds,
            Refusal: null,
            request.Profile);
        InsertReceipt(receipt, requestDigest);

        using (var cmd = _db.CreateCommand())
        {
            cmd.CommandText =
                "INSERT INTO outbox (event_id, owner, receipt_id, type, payload_json, created_at, dispatched_at) " +
                "VALUES ($eventId, $owner, $receiptId, $type, $payloadJson, $createdAt, NULL)";
            var eventIdParam = cmd.Parameters.AddWithValue("$eventId", "");
            cmd.Parameters.AddWithValue("$owner", request.Owner);
            cmd.Parameters.AddWithValue("$receiptId", receipt.ReceiptId);
            var typeParam = cmd.Parameters.AddWithValue("$type", "");
            var payloadParam = cmd.Parameters.AddWithValue("$payloadJson", "");
            cmd.Parameters.AddWithValue("$createdAt", now);
            foreach (var (eventId, type, payloadJson) in events)
            {
                eventIdParam.Value = eventId;
                typeParam.Value = type;
                payloadParam.Value = payloadJson;
                cmd.ExecuteNonQuery();
            }
        }
        return receipt;
    }

    bool OutboxEventExists(string eventId)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM outbox WHERE event_id = $eventId";
        cmd.Parameters.AddWithValue("$eventId", eventId);
        return cmd.ExecuteScalar() is not null;
    }

    RecordChange ApplyOperation(string owner, KernelOperation? operation) => operation switch
    {
        PutOperation put => ApplyPut(owner, put),
        DeleteOperation del => ApplyDelete(owner, del),
        null => throw Refuse(KernelRefusalCodes.InvalidOperation, "operation must be an object"),
        _ => throw Refuse(KernelRefusalCodes.InvalidOperation, $"Unknown operation \"{operation.GetType().Name}\""),
    };

    RecordChange ApplyPut(string owner, PutOperation operation)
    {
        if (string.IsNullOrWhiteSpace(operation.Kind) || string.IsNullOrWhiteSpace(operation.Id))
            throw Refuse(KernelRefusalCodes.InvalidOperation, "put requires non-empty kind and id");
        if (operation.ExpectedRevision < 0)
            throw Refuse(KernelRefusalCodes.InvalidOperation, "put requires expectedRevision integer >= 0");
        if (operation.SchemaVersion < 1)
            throw Refuse(KernelRefusalCodes.InvalidOperation, "put requires schemaVersion integer >= 1");

        var definition = _registry.Get(operation.Kind)
            ?? throw Refuse(KernelRefusalCodes.UnknownKind, $"Kind \"{operation.Kind}\" is not registered",
                Details(("kind", JsonValue.Create(operation.Kind))));
        if (!string.Equals(definition.Owner, owner, StringComparison.Ordinal))
            throw Refuse(KernelRefusalCodes.OwnerMismatch,
                $"Owner \"{owner}\" cannot write kind \"{operation.Kind}\" owned by \"{definition.Owner}\"",
                Details(("kind", JsonValue.Create(operation.Kind)),
                        ("expectedOwner", JsonValue.Create(definition.Owner)),
                        ("actualOwner", JsonValue.Create(owner))));
        if (operation.SchemaVersion != definition.SchemaVersion)
            throw Refuse(KernelRefusalCodes.SchemaVersionUnsupported,
                $"Kind \"{operation.Kind}\" expects schemaVersion {definition.SchemaVersion}, got {operation.SchemaVersion}",
                Details(("kind", JsonValue.Create(operation.Kind)),
                        ("registeredSchemaVersion", JsonValue.Create(definition.SchemaVersion)),
                        ("actualSchemaVersion", JsonValue.Create(operation.SchemaVersion))));

        var issues = ValidateKind(definition, operation.Data);
        if (issues.Count > 0)
        {
            var issueNodes = new JsonArray();
            foreach (var issue in issues) issueNodes.Add(JsonValue.Create(issue));
            throw Refuse(KernelRefusalCodes.ValidationFailed,
                $"Payload for {operation.Kind}/{operation.Id} failed validation: {string.Join("; ", issues)}",
                Details(("kind", JsonValue.Create(operation.Kind)),
                        ("id", JsonValue.Create(operation.Id)),
                        ("issues", issueNodes)));
        }

        var refs = NormalizeRefs(operation.Refs);
        var dataJson = SerializePayload(operation.Data);
        var refsJson = JsonSerializer.Serialize(refs, ReceiptJsonOptions);

        var existing = SelectRecordRow(operation.Kind, operation.Id);
        if (existing is not null && !string.Equals(existing.Owner, owner, StringComparison.Ordinal))
            throw Refuse(KernelRefusalCodes.OwnerMismatch,
                $"Record {operation.Kind}/{operation.Id} is owned by \"{existing.Owner}\"",
                Details(("kind", JsonValue.Create(operation.Kind)),
                        ("id", JsonValue.Create(operation.Id)),
                        ("expectedOwner", JsonValue.Create(existing.Owner)),
                        ("actualOwner", JsonValue.Create(owner))));

        var currentRevision = existing?.Revision ?? 0;
        if (currentRevision != operation.ExpectedRevision)
            throw Refuse(KernelRefusalCodes.StaleRevision,
                $"Expected revision {operation.ExpectedRevision} for {operation.Kind}/{operation.Id}, actual {currentRevision}",
                Details(("kind", JsonValue.Create(operation.Kind)),
                        ("id", JsonValue.Create(operation.Id)),
                        ("expectedRevision", JsonValue.Create(operation.ExpectedRevision)),
                        ("actualRevision", JsonValue.Create(currentRevision))));

        var now = NowIso();
        var revision = currentRevision + 1;
        using (var cmd = _db.CreateCommand())
        {
            if (existing is not null)
            {
                cmd.CommandText =
                    "UPDATE records SET owner = $owner, schema_version = $schemaVersion, revision = $revision, data_json = $dataJson, refs_json = $refsJson, updated_at = $now WHERE kind = $kind AND id = $id";
            }
            else
            {
                cmd.CommandText =
                    "INSERT INTO records (kind, id, owner, schema_version, revision, data_json, refs_json, created_at, updated_at) " +
                    "VALUES ($kind, $id, $owner, $schemaVersion, $revision, $dataJson, $refsJson, $now, $now)";
            }
            cmd.Parameters.AddWithValue("$kind", operation.Kind);
            cmd.Parameters.AddWithValue("$id", operation.Id);
            cmd.Parameters.AddWithValue("$owner", owner);
            cmd.Parameters.AddWithValue("$schemaVersion", operation.SchemaVersion);
            cmd.Parameters.AddWithValue("$revision", revision);
            cmd.Parameters.AddWithValue("$dataJson", dataJson);
            cmd.Parameters.AddWithValue("$refsJson", refsJson);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }

        ReplaceRefs(operation.Kind, operation.Id, refs);

        return new RecordChange(operation.Kind, operation.Id,
            existing is not null ? RecordChangeAction.Updated : RecordChangeAction.Created, revision);
    }

    RecordChange ApplyDelete(string owner, DeleteOperation operation)
    {
        if (string.IsNullOrWhiteSpace(operation.Kind) || string.IsNullOrWhiteSpace(operation.Id))
            throw Refuse(KernelRefusalCodes.InvalidOperation, "delete requires non-empty kind and id");
        if (operation.ExpectedRevision < 0)
            throw Refuse(KernelRefusalCodes.InvalidOperation, "delete requires expectedRevision integer >= 0");

        var definition = _registry.Get(operation.Kind)
            ?? throw Refuse(KernelRefusalCodes.UnknownKind, $"Kind \"{operation.Kind}\" is not registered",
                Details(("kind", JsonValue.Create(operation.Kind))));
        if (!string.Equals(definition.Owner, owner, StringComparison.Ordinal))
            throw Refuse(KernelRefusalCodes.OwnerMismatch,
                $"Owner \"{owner}\" cannot delete kind \"{operation.Kind}\" owned by \"{definition.Owner}\"",
                Details(("kind", JsonValue.Create(operation.Kind)),
                        ("expectedOwner", JsonValue.Create(definition.Owner)),
                        ("actualOwner", JsonValue.Create(owner))));

        var existing = SelectRecordRow(operation.Kind, operation.Id)
            ?? throw Refuse(KernelRefusalCodes.NotFound,
                $"Record {operation.Kind}/{operation.Id} does not exist",
                Details(("kind", JsonValue.Create(operation.Kind)), ("id", JsonValue.Create(operation.Id))));
        if (!string.Equals(existing.Owner, owner, StringComparison.Ordinal))
            throw Refuse(KernelRefusalCodes.OwnerMismatch,
                $"Record {operation.Kind}/{operation.Id} is owned by \"{existing.Owner}\"",
                Details(("kind", JsonValue.Create(operation.Kind)),
                        ("id", JsonValue.Create(operation.Id)),
                        ("expectedOwner", JsonValue.Create(existing.Owner)),
                        ("actualOwner", JsonValue.Create(owner))));
        if (existing.Revision != operation.ExpectedRevision)
            throw Refuse(KernelRefusalCodes.StaleRevision,
                $"Expected revision {operation.ExpectedRevision} for {operation.Kind}/{operation.Id}, actual {existing.Revision}",
                Details(("kind", JsonValue.Create(operation.Kind)),
                        ("id", JsonValue.Create(operation.Id)),
                        ("expectedRevision", JsonValue.Create(operation.ExpectedRevision)),
                        ("actualRevision", JsonValue.Create(existing.Revision))));

        DeleteRefs(operation.Kind, operation.Id);
        using (var cmd = _db.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM records WHERE kind = $kind AND id = $id";
            cmd.Parameters.AddWithValue("$kind", operation.Kind);
            cmd.Parameters.AddWithValue("$id", operation.Id);
            cmd.ExecuteNonQuery();
        }
        return new RecordChange(operation.Kind, operation.Id, RecordChangeAction.Deleted, 0);
    }

    void ReplaceRefs(string sourceKind, string sourceId, IReadOnlyList<RecordRef> refs)
    {
        DeleteRefs(sourceKind, sourceId);
        if (refs.Count == 0) return;
        using var cmd = _db.CreateCommand();
        cmd.CommandText =
            "INSERT INTO record_refs (source_kind, source_id, relation, target_kind, target_id) VALUES ($sk, $sid, $rel, $tk, $tid)";
        cmd.Parameters.AddWithValue("$sk", sourceKind);
        cmd.Parameters.AddWithValue("$sid", sourceId);
        var rel = cmd.Parameters.AddWithValue("$rel", "");
        var tk = cmd.Parameters.AddWithValue("$tk", "");
        var tid = cmd.Parameters.AddWithValue("$tid", "");
        foreach (var r in refs)
        {
            rel.Value = r.Relation;
            tk.Value = r.Kind;
            tid.Value = r.Id;
            cmd.ExecuteNonQuery();
        }
    }

    void DeleteRefs(string sourceKind, string sourceId)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "DELETE FROM record_refs WHERE source_kind = $sk AND source_id = $sid";
        cmd.Parameters.AddWithValue("$sk", sourceKind);
        cmd.Parameters.AddWithValue("$sid", sourceId);
        cmd.ExecuteNonQuery();
    }

    KindMigrationReport MigratePayloadRecords()
    {
        var migrated = new List<KindMigrationEntry>();
        var skipped = new List<KindMigrationSkip>();
        KernelSql.Exec(_db, "BEGIN IMMEDIATE");
        try
        {
            var rows = ReadAllRows(
                "SELECT kind, id, owner, schema_version, revision, data_json, refs_json, created_at, updated_at FROM records ORDER BY kind, id");
            foreach (var row in rows)
            {
                var def = _registry.Get(row.Kind);
                if (def is null)
                {
                    skipped.Add(new KindMigrationSkip(row.Kind, row.Id, row.SchemaVersion, KindMigrationReport.ReasonUnregisteredKind));
                    continue;
                }
                if (row.SchemaVersion > def.SchemaVersion)
                    throw new InvalidOperationException(
                        $"Record {row.Kind}/{row.Id} has schemaVersion {row.SchemaVersion}, newer than registered {def.SchemaVersion}");
                if (row.SchemaVersion == def.SchemaVersion) continue;
                if (def.Migrate is null)
                    throw new InvalidOperationException(
                        $"No migrator registered for {row.Kind} from v{row.SchemaVersion} to v{def.SchemaVersion}");

                JsonNode? migratedData;
                try
                {
                    migratedData = def.Migrate(ParseNode(row.DataJson), row.SchemaVersion, def.SchemaVersion);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Migration failed for {row.Kind}/{row.Id}: {ex.Message}", ex);
                }
                var issues = ValidateKind(def, migratedData);
                if (issues.Count > 0)
                    throw new InvalidOperationException(
                        $"Migrated record {row.Kind}/{row.Id} failed validation: {string.Join("; ", issues)}");

                var dataJson = SerializePayload(migratedData);
                var revision = row.Revision + 1;
                var updatedAt = NowIso();
                using (var cmd = _db.CreateCommand())
                {
                    cmd.CommandText =
                        "UPDATE records SET schema_version = $sv, data_json = $dataJson, revision = $rev, updated_at = $now WHERE kind = $kind AND id = $id";
                    cmd.Parameters.AddWithValue("$sv", def.SchemaVersion);
                    cmd.Parameters.AddWithValue("$dataJson", dataJson);
                    cmd.Parameters.AddWithValue("$rev", revision);
                    cmd.Parameters.AddWithValue("$now", updatedAt);
                    cmd.Parameters.AddWithValue("$kind", row.Kind);
                    cmd.Parameters.AddWithValue("$id", row.Id);
                    cmd.ExecuteNonQuery();
                }
                migrated.Add(new KindMigrationEntry(row.Kind, row.Id, row.SchemaVersion, def.SchemaVersion, revision));
            }
            KernelSql.Exec(_db, "COMMIT");
        }
        catch
        {
            SafeRollback();
            throw;
        }
        return new KindMigrationReport(migrated, skipped);
    }

    List<RecordRow> ReadAllRows(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        var rows = new List<RecordRow>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) rows.Add(ReadRecordRow(reader));
        return rows;
    }
}
