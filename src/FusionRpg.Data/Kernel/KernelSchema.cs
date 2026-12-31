using Microsoft.Data.Sqlite;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// Raw-SQL helpers + kernel schema migrations, ported from blueprint
/// `schema.ts`. Transactions are driven with explicit
/// BEGIN IMMEDIATE/COMMIT/ROLLBACK/SAVEPOINT statements on the kernel's
/// single connection, exactly as the blueprint drives `DatabaseSync`.
/// </summary>
internal static class KernelSql
{
    public static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}

internal static class KernelSchema
{
    public const int CurrentVersion = 2;

    public static int ReadUserVersion(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        var value = cmd.ExecuteScalar();
        return value is null ? 0 : Convert.ToInt32(value);
    }

    public static void ApplyMigrations(SqliteConnection db, Action safeRollback)
    {
        var current = ReadUserVersion(db);
        if (current > CurrentVersion)
            throw new InvalidOperationException(
                $"Unsupported database schema version {current}; kernel supports up to {CurrentVersion}");

        foreach (var (version, up) in Migrations)
        {
            if (version <= current) continue;
            KernelSql.Exec(db, "BEGIN IMMEDIATE");
            try
            {
                // Another connection may have migrated while we waited for the lock.
                var lockedVersion = ReadUserVersion(db);
                if (lockedVersion > CurrentVersion)
                    throw new InvalidOperationException(
                        $"Unsupported database schema version {lockedVersion}; kernel supports up to {CurrentVersion}");
                if (version <= lockedVersion)
                {
                    KernelSql.Exec(db, "COMMIT");
                    current = lockedVersion;
                    continue;
                }
                up(db);
                KernelSql.Exec(db, $"PRAGMA user_version = {version}");
                KernelSql.Exec(db, "COMMIT");
                current = version;
            }
            catch
            {
                safeRollback();
                throw;
            }
        }
    }

    static readonly (int Version, Action<SqliteConnection> Up)[] Migrations =
    [
        (1, db => KernelSql.Exec(db, """
            CREATE TABLE records (
              kind TEXT NOT NULL,
              id TEXT NOT NULL,
              owner TEXT NOT NULL,
              schema_version INTEGER NOT NULL,
              revision INTEGER NOT NULL,
              data_json TEXT NOT NULL,
              refs_json TEXT NOT NULL,
              created_at TEXT NOT NULL,
              updated_at TEXT NOT NULL,
              PRIMARY KEY (kind, id)
            );
            CREATE INDEX idx_records_owner_kind ON records(owner, kind);

            CREATE TABLE record_refs (
              source_kind TEXT NOT NULL,
              source_id TEXT NOT NULL,
              relation TEXT NOT NULL,
              target_kind TEXT NOT NULL,
              target_id TEXT NOT NULL,
              PRIMARY KEY (source_kind, source_id, relation, target_kind, target_id)
            );
            CREATE INDEX idx_record_refs_target
              ON record_refs(target_kind, target_id, relation, source_kind, source_id);

            CREATE TABLE receipts (
              receipt_id TEXT PRIMARY KEY,
              owner TEXT NOT NULL,
              request_id TEXT NOT NULL,
              intent_hash TEXT NOT NULL,
              accepted INTEGER NOT NULL,
              receipt_json TEXT NOT NULL,
              created_at TEXT NOT NULL,
              UNIQUE (owner, request_id)
            );
            CREATE INDEX idx_receipts_owner_created ON receipts(owner, created_at);

            CREATE TABLE outbox (
              seq INTEGER PRIMARY KEY AUTOINCREMENT,
              event_id TEXT NOT NULL UNIQUE,
              owner TEXT NOT NULL,
              receipt_id TEXT NOT NULL,
              type TEXT NOT NULL,
              payload_json TEXT NOT NULL,
              created_at TEXT NOT NULL,
              dispatched_at TEXT
            );
            CREATE INDEX idx_outbox_owner_seq ON outbox(owner, seq);

            CREATE TABLE leases (
              name TEXT PRIMARY KEY,
              holder TEXT NOT NULL,
              token TEXT NOT NULL UNIQUE,
              expires_at INTEGER NOT NULL,
              revision INTEGER NOT NULL,
              updated_at TEXT NOT NULL
            );
            """)),
        (2, db => KernelSql.Exec(db, "ALTER TABLE receipts ADD COLUMN request_digest TEXT")),
    ];
}
