using System.Text.Json.Nodes;
using FusionRpg.Data.Kernel;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FusionRpg.Data.Tests.Kernel;

/// <summary>
/// Parity with blueprint `data-engine/test/migrations.test.ts` (7 tests):
/// kernel schema user_version 0→2, future-version fail-closed without
/// journal mutation, v1→v2 receipt_digest column, kind payload migration
/// lifecycle (upgrade/validate/revision/idempotent rerun), unregistered
/// skip, whole-batch rollback on failure, downgrade refusal.
/// </summary>
public class KernelMigrationsTests
{
    static KindDefinition LegacyV1Kind() => new("fixture.legacy", "fixture", 1, (data, _) =>
        data is JsonObject obj && obj["title"]?.GetValueKind() == System.Text.Json.JsonValueKind.String
            ? []
            : ["title must be a string"]);

    static KindDefinition LegacyV2Kind(string? failOnId = null) => new("fixture.legacy", "fixture", 2,
        (data, _) =>
        {
            if (data is not JsonObject obj) return ["payload must be an object"];
            var issues = new List<string>();
            if (obj["title"]?.GetValueKind() != System.Text.Json.JsonValueKind.String) issues.Add("title must be a string");
            if (obj["version"]?.GetValue<int>() != 2) issues.Add("version must be 2");
            return issues;
        },
        (data, fromVersion, toVersion) =>
        {
            var obj = (JsonObject)data!;
            if (failOnId is not null && obj["id"]?.GetValue<string>() == failOnId)
                throw new InvalidOperationException("synthetic migration failure");
            var clone = (JsonObject)obj.DeepClone();
            clone["version"] = toVersion;
            clone["migratedFrom"] = fromVersion;
            return clone;
        });

    static CommitRequest PutLegacy(string requestId, string id, string title) => new(
        "fixture", requestId,
        CanonicalJson.ComputeIntentHash(new JsonObject { ["requestId"] = requestId, ["id"] = id, ["title"] = title }),
        [new PutOperation("fixture.legacy", id, 1, new JsonObject { ["id"] = id, ["title"] = title }, 0)]);

    static DataKernel OpenLegacy(string path, KindDefinition kind) =>
        new(new DataKernelOptions { Path = path, Kinds = [kind] });

    static long RawUserVersion(string path)
    {
        using var db = new SqliteConnection($"Data Source={path};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    static string RawJournalMode(string path)
    {
        using var db = new SqliteConnection($"Data Source={path};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode";
        return cmd.ExecuteScalar()?.ToString() ?? "";
    }

    [Fact]
    public void Fresh_database_migrates_kernel_schema_from_user_version_0_to_current()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("fresh.db");
        using (var engine = OpenLegacy(dbPath, LegacyV1Kind()))
        {
            Assert.Equal(2, engine.Stats().SchemaVersion);
        }

        Assert.Equal(2, RawUserVersion(dbPath));
        using var db = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
        using var reader = cmd.ExecuteReader();
        var tables = new List<string>();
        while (reader.Read()) tables.Add(reader.GetString(0));
        foreach (var table in new[] { "leases", "outbox", "receipts", "record_refs", "records" })
            Assert.Contains(table, tables);
        Assert.Equal("wal", RawJournalMode(dbPath));
    }

    [Fact]
    public void Opening_a_database_with_future_schema_version_fails_closed()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("future.db");
        using (var engine = OpenLegacy(dbPath, LegacyV1Kind())) { }
        using (var raw = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 999";
            cmd.ExecuteNonQuery();
        }

        var ex = Assert.Throws<InvalidOperationException>(() => OpenLegacy(dbPath, LegacyV1Kind()));
        Assert.Contains("Unsupported database schema version 999", ex.Message);
    }

    [Fact]
    public void Opening_future_schema_version_does_not_mutate_journal_mode()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("future-no-write.db");
        using (var raw = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode = DELETE; PRAGMA user_version = 999;";
            cmd.ExecuteNonQuery();
        }

        Assert.Throws<InvalidOperationException>(() => OpenLegacy(dbPath, LegacyV1Kind()));
        Assert.Equal("delete", RawJournalMode(dbPath));
        Assert.Equal(999, RawUserVersion(dbPath));
    }

    [Fact]
    public void V1_database_migrates_receipts_table_to_v2_with_request_digest()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("v1-to-v2.db");
        using (var raw = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE records (
                  kind TEXT NOT NULL, id TEXT NOT NULL, owner TEXT NOT NULL,
                  schema_version INTEGER NOT NULL, revision INTEGER NOT NULL,
                  data_json TEXT NOT NULL, refs_json TEXT NOT NULL,
                  created_at TEXT NOT NULL, updated_at TEXT NOT NULL,
                  PRIMARY KEY (kind, id)
                );
                CREATE TABLE record_refs (
                  source_kind TEXT NOT NULL, source_id TEXT NOT NULL, relation TEXT NOT NULL,
                  target_kind TEXT NOT NULL, target_id TEXT NOT NULL,
                  PRIMARY KEY (source_kind, source_id, relation, target_kind, target_id)
                );
                CREATE TABLE receipts (
                  receipt_id TEXT PRIMARY KEY, owner TEXT NOT NULL, request_id TEXT NOT NULL,
                  intent_hash TEXT NOT NULL, accepted INTEGER NOT NULL,
                  receipt_json TEXT NOT NULL, created_at TEXT NOT NULL,
                  UNIQUE (owner, request_id)
                );
                CREATE TABLE outbox (
                  seq INTEGER PRIMARY KEY AUTOINCREMENT, event_id TEXT NOT NULL UNIQUE,
                  owner TEXT NOT NULL, receipt_id TEXT NOT NULL, type TEXT NOT NULL,
                  payload_json TEXT NOT NULL, created_at TEXT NOT NULL, dispatched_at TEXT
                );
                CREATE TABLE leases (
                  name TEXT PRIMARY KEY, holder TEXT NOT NULL, token TEXT NOT NULL UNIQUE,
                  expires_at INTEGER NOT NULL, revision INTEGER NOT NULL, updated_at TEXT NOT NULL
                );
                PRAGMA user_version = 1;
                """;
            cmd.ExecuteNonQuery();
        }

        using (var engine = OpenLegacy(dbPath, LegacyV1Kind()))
        {
            Assert.Equal(2, engine.Stats().SchemaVersion);
            Assert.IsType<CommitResult.Committed>(engine.Commit(PutLegacy("seed-after-v2", "rec-1", "hi")));
        }

        using var verify = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        verify.Open();
        using var check = verify.CreateCommand();
        check.CommandText = "PRAGMA table_info(receipts)";
        using var reader = check.ExecuteReader();
        var columns = new List<string>();
        while (reader.Read()) columns.Add(reader.GetString(1));
        Assert.Contains("request_digest", columns);
    }

    [Fact]
    public void Registered_kind_migration_upgrades_payload_validates_and_bumps_revision()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("kind-migrate.db");

        using (var v1 = OpenLegacy(dbPath, LegacyV1Kind()))
        {
            Assert.IsType<CommitResult.Committed>(v1.Commit(PutLegacy("seed-v1", "rec-1", "hello")));
        }

        using (var v2 = OpenLegacy(dbPath, LegacyV2Kind()))
        {
            var before = v2.GetRecord("fixture.legacy", "rec-1");
            Assert.NotNull(before);
            Assert.Equal(1, before.SchemaVersion);
            Assert.Equal(1, before.Revision);

            var report = v2.MigrateRecords();
            Assert.Equal(
                [new KindMigrationEntry("fixture.legacy", "rec-1", 1, 2, 2)],
                report.Migrated);
            Assert.Empty(report.Skipped);

            var after = v2.GetRecord("fixture.legacy", "rec-1");
            Assert.NotNull(after);
            Assert.Equal(2, after.SchemaVersion);
            Assert.Equal(2, after.Revision);
            Assert.Equal(2, after.Data!["version"]!.GetValue<int>());
            Assert.Equal(1, after.Data!["migratedFrom"]!.GetValue<int>());

            var rerun = v2.MigrateRecords();
            Assert.Empty(rerun.Migrated);
            Assert.Empty(rerun.Skipped);
        }

        using var reopened = OpenLegacy(dbPath, LegacyV2Kind());
        var record = reopened.GetRecord("fixture.legacy", "rec-1");
        Assert.NotNull(record);
        Assert.Equal(2, record.SchemaVersion);
        Assert.Equal(2, record.Revision);
    }

    [Fact]
    public void Unregistered_kinds_are_skipped_during_payload_migration()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("unregistered.db");

        using (var v1 = OpenLegacy(dbPath, LegacyV1Kind()))
        {
            Assert.IsType<CommitResult.Committed>(v1.Commit(PutLegacy("seed", "rec-1", "hello")));
        }

        using var noKinds = new DataKernel(new DataKernelOptions { Path = dbPath });
        var report = noKinds.MigrateRecords();
        Assert.Empty(report.Migrated);
        Assert.Equal(
            [new KindMigrationSkip("fixture.legacy", "rec-1", 1, "unregistered_kind")],
            report.Skipped);
        var record = noKinds.GetRecord("fixture.legacy", "rec-1");
        Assert.NotNull(record);
        Assert.Equal(1, record.SchemaVersion);
        Assert.Equal(1, record.Revision);
    }

    [Fact]
    public void Payload_migration_failure_rolls_back_all_records()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("kind-migrate-fail.db");

        using (var v1 = OpenLegacy(dbPath, LegacyV1Kind()))
        {
            Assert.IsType<CommitResult.Committed>(v1.Commit(PutLegacy("seed-1", "rec-1", "one")));
            Assert.IsType<CommitResult.Committed>(v1.Commit(PutLegacy("seed-2", "rec-2", "two")));
        }

        using (var v2 = OpenLegacy(dbPath, LegacyV2Kind(failOnId: "rec-2")))
        {
            var ex = Assert.Throws<InvalidOperationException>(() => v2.MigrateRecords());
            Assert.Contains("Migration failed for fixture.legacy/rec-2", ex.Message);
            foreach (var id in new[] { "rec-1", "rec-2" })
            {
                var record = v2.GetRecord("fixture.legacy", id);
                Assert.NotNull(record);
                Assert.Equal(1, record.SchemaVersion);
                Assert.Equal(1, record.Revision);
            }
        }
    }

    [Fact]
    public void Record_with_newer_schemaVersion_than_registered_is_refused()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("downgrade.db");

        using (var v2 = OpenLegacy(dbPath, LegacyV2Kind()))
        {
            Assert.IsType<CommitResult.Committed>(v2.Commit(new CommitRequest(
                "fixture", "seed-v2", "seed-v2",
                [new PutOperation("fixture.legacy", "rec-1", 2,
                    new JsonObject { ["id"] = "rec-1", ["title"] = "new", ["version"] = 2 }, 0)])));
        }

        using var v1 = OpenLegacy(dbPath, LegacyV1Kind());
        var ex = Assert.Throws<InvalidOperationException>(() => v1.MigrateRecords());
        Assert.Contains("newer than registered 1", ex.Message);
    }
}
