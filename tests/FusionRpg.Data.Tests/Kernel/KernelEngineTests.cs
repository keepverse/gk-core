using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Data.Kernel;
using Xunit;

namespace FusionRpg.Data.Tests.Kernel;

/// <summary>
/// Behaviour parity with blueprint `data-engine/test/kernel.test.ts`
/// (14 tests) plus one profile-pin idempotency case covering the
/// `profileMatches` branch of the blueprint commit path. Transaction ids
/// and timestamps are compared through a serialized receipt key because
/// record list members compare by reference across a replay.
/// </summary>
public class KernelEngineTests
{
    static string ReceiptKey(Receipt receipt) =>
        JsonSerializer.Serialize(receipt, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    static CommitResult.Committed AssertCommitted(CommitResult result)
    {
        var committed = Assert.IsType<CommitResult.Committed>(result);
        Assert.True(committed.Receipt.Accepted);
        return committed;
    }

    static CommitResult.Refused AssertRefused(CommitResult result, string code)
    {
        var refused = Assert.IsType<CommitResult.Refused>(result);
        Assert.Equal(code, refused.RefusalDetail.Code);
        return refused;
    }

    [Fact]
    public void Duplicate_requestId_returns_stored_receipt_and_writes_once()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));

        var request = new CommitRequest(
            KernelTestSeams.FixtureOwner,
            "req-duplicate",
            KernelTestSeams.Hash(new JsonObject { ["note"] = 1 }),
            [new PutOperation(KernelTestSeams.FixtureKind, "note-1", 1,
                KernelTestSeams.NoteData("hello"), 0,
                [new RecordRef("parent", KernelTestSeams.FixtureKind, "root")])],
            [new OutboxEventInput("fixture.note.created", new JsonObject { ["id"] = "note-1" })]);

        var first = AssertCommitted(engine.Commit(request));
        Assert.Single(first.Receipt.Changes);
        Assert.Single(first.Receipt.OutboxEventIds);

        var second = Assert.IsType<CommitResult.Replayed>(engine.Commit(request));
        Assert.Equal(ReceiptKey(first.Receipt), ReceiptKey(second.Receipt));

        var record = engine.GetRecord(KernelTestSeams.FixtureKind, "note-1");
        Assert.NotNull(record);
        Assert.Equal(1, record.Revision);
        Assert.Equal("hello", record.Data!["title"]!.GetValue<string>());

        var outbox = engine.ListOutbox();
        var evt = Assert.Single(outbox);
        Assert.Equal("fixture.note.created", evt.Type);
        Assert.Equal("note-1", evt.Payload!["id"]!.GetValue<string>());

        var stats = engine.Stats();
        Assert.Equal(1, stats.RecordCount);
        Assert.Equal(1, stats.ReceiptCount);
        Assert.Equal(1, stats.OutboxCount);

        // Same requestId, different caller intentHash -> conflict, no stored receipt returned.
        var conflict = AssertRefused(engine.Commit(request with
        {
            IntentHash = KernelTestSeams.Hash(new JsonObject { ["note"] = 2 }),
        }), KernelRefusalCodes.IdempotencyConflict);
        Assert.Null(conflict.Receipt);

        // Same intentHash but different body -> kernel request digest refuses too.
        var bodyConflict = AssertRefused(engine.Commit(request with
        {
            Operations =
            [
                new PutOperation(KernelTestSeams.FixtureKind, "note-2", 1,
                    KernelTestSeams.NoteData("different body"), 0),
            ],
        }), KernelRefusalCodes.IdempotencyConflict);
        Assert.Null(bodyConflict.Receipt);
        Assert.Null(engine.GetRecord(KernelTestSeams.FixtureKind, "note-2"));
        Assert.Equal(1, engine.Stats().RecordCount);
        Assert.Equal(1, engine.Stats().OutboxCount);
    }

    [Fact]
    public void Stale_revision_is_refused_without_changing_state_and_refusal_is_replayable()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));

        var create = AssertCommitted(engine.Commit(
            KernelTestSeams.PutNote("note-1", "v1", 0, "req-create")));
        Assert.Equal(1, create.Receipt.Changes[0].Revision);

        var update = AssertCommitted(engine.Commit(
            KernelTestSeams.PutNote("note-1", "v2", 1, "req-update")));
        Assert.Equal(2, update.Receipt.Changes[0].Revision);

        var staleRequest = KernelTestSeams.PutNote("note-1", "v3", 1, "req-stale");
        var stale = AssertRefused(engine.Commit(staleRequest), KernelRefusalCodes.StaleRevision);
        Assert.Equal(1, stale.RefusalDetail.Details!["expectedRevision"]!.GetValue<long>());
        Assert.Equal(2, stale.RefusalDetail.Details!["actualRevision"]!.GetValue<long>());
        Assert.NotNull(stale.Receipt);
        Assert.False(stale.Receipt!.Accepted);
        Assert.Equal(KernelRefusalCodes.StaleRevision, stale.Receipt.Refusal!.Code);

        var record = engine.GetRecord(KernelTestSeams.FixtureKind, "note-1");
        Assert.Equal(2, record!.Revision);
        Assert.Equal("v2", record.Data!["title"]!.GetValue<string>());

        // Replayed refusal returns the stored refusal receipt (D2).
        var replay = AssertRefused(engine.Commit(staleRequest), KernelRefusalCodes.StaleRevision);
        Assert.Equal(ReceiptKey(stale.Receipt), ReceiptKey(replay.Receipt!));

        var createOnExisting = AssertRefused(engine.Commit(
            KernelTestSeams.PutNote("note-1", "v4", 0, "req-create-existing")), KernelRefusalCodes.StaleRevision);
        Assert.Equal(KernelRefusalCodes.StaleRevision, createOnExisting.RefusalDetail.Code);
        Assert.Equal(2, engine.GetRecord(KernelTestSeams.FixtureKind, "note-1")!.Revision);
    }

    [Fact]
    public void Failure_mid_transaction_rolls_back_records_refs_and_outbox()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));

        AssertCommitted(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "seed", "seed",
            [new PutOperation(KernelTestSeams.FixtureKind, "a", 1, KernelTestSeams.NoteData("a1"), 0,
                [new RecordRef("tag", KernelTestSeams.FixtureKind, "t1")])])));

        var failing = new CommitRequest(
            KernelTestSeams.FixtureOwner, "tx-fail",
            KernelTestSeams.Hash(new JsonObject { ["tx"] = "fail" }),
            [
                new PutOperation(KernelTestSeams.FixtureKind, "a", 1, KernelTestSeams.NoteData("a2"), 1,
                    [new RecordRef("tag", KernelTestSeams.FixtureKind, "t2")]),
                new PutOperation(KernelTestSeams.FixtureKind, "b", 1, KernelTestSeams.NoteData("b1"), 0),
                // a was already updated to revision 2 earlier in this same transaction.
                new PutOperation(KernelTestSeams.FixtureKind, "a", 1, KernelTestSeams.NoteData("a3"), 1),
            ],
            [new OutboxEventInput("fixture.tx.failed")]);

        var result = AssertRefused(engine.Commit(failing), KernelRefusalCodes.StaleRevision);
        Assert.NotNull(result.Receipt);
        Assert.False(result.Receipt!.Accepted);

        var a = engine.GetRecord(KernelTestSeams.FixtureKind, "a");
        Assert.NotNull(a);
        Assert.Equal(1, a.Revision);
        Assert.Equal("a1", a.Data!["title"]!.GetValue<string>());
        Assert.Equal(new RecordRef("tag", KernelTestSeams.FixtureKind, "t1"), Assert.Single(a.Refs));
        Assert.Null(engine.GetRecord(KernelTestSeams.FixtureKind, "b"));
        Assert.Empty(engine.ListOutbox());
        Assert.Empty(engine.FindRecordsByRef(new FindByRefQuery(KernelTestSeams.FixtureKind, "t2")));
        Assert.Single(engine.FindRecordsByRef(new FindByRefQuery(KernelTestSeams.FixtureKind, "t1")));
        Assert.Equal(1, engine.Stats().RecordCount);
        Assert.Equal(0, engine.Stats().OutboxCount);
    }

    [Fact]
    public void Generic_ref_index_follows_updates_and_deletes()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));
        var k = KernelTestSeams.FixtureKind;

        AssertCommitted(engine.Commit(KernelTestSeams.PutNote("parent-1", "parent", 0, "p1")));
        AssertCommitted(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "c1", "c1",
            [new PutOperation(k, "child-1", 1, KernelTestSeams.NoteData("child"), 0,
                [new RecordRef("parent", k, "parent-1")])])));

        Assert.Equal(["child-1"], engine.FindRecordsByRef(new FindByRefQuery(k, "parent-1")).Select(r => r.Id));
        Assert.Equal(["child-1"], engine.FindRecordsByRef(new FindByRefQuery(k, "parent-1", "parent", k)).Select(r => r.Id));
        Assert.Empty(engine.FindRecordsByRef(new FindByRefQuery(k, "parent-1", Relation: "other")));

        AssertCommitted(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "c2", "c2",
            [new PutOperation(k, "child-1", 1, KernelTestSeams.NoteData("child-2"), 1,
                [new RecordRef("sibling", k, "parent-1")])])));
        Assert.Empty(engine.FindRecordsByRef(new FindByRefQuery(k, "parent-1", Relation: "parent")));
        Assert.Equal(["child-1"], engine.FindRecordsByRef(new FindByRefQuery(k, "parent-1", Relation: "sibling")).Select(r => r.Id));

        AssertCommitted(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "c3", "c3",
            [new DeleteOperation(k, "child-1", 2)])));
        Assert.Null(engine.GetRecord(k, "child-1"));
        Assert.Empty(engine.FindRecordsByRef(new FindByRefQuery(k, "parent-1")));
        Assert.Equal(0, engine.Stats().RefCount);
    }

    [Fact]
    public void Delete_enforces_expectedRevision_and_reports_not_found()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));
        var k = KernelTestSeams.FixtureKind;

        AssertCommitted(engine.Commit(KernelTestSeams.PutNote("n1", "one", 0, "create-n1")));

        var staleDelete = AssertRefused(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "del-stale", "del-stale",
            [new DeleteOperation(k, "n1", 0)])), KernelRefusalCodes.StaleRevision);
        Assert.Equal(KernelRefusalCodes.StaleRevision, staleDelete.RefusalDetail.Code);
        Assert.Equal(1, engine.GetRecord(k, "n1")!.Revision);

        var deleted = AssertCommitted(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "del-ok", "del-ok",
            [new DeleteOperation(k, "n1", 1)])));
        Assert.Equal(new RecordChange(k, "n1", RecordChangeAction.Deleted, 0), deleted.Receipt.Changes[0]);
        Assert.Null(engine.GetRecord(k, "n1"));

        AssertRefused(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "del-missing", "del-missing",
            [new DeleteOperation(k, "n1", 1)])), KernelRefusalCodes.NotFound);
    }

    [Fact]
    public void Kind_registry_enforces_validation_owner_schema_and_known_kinds()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));
        var k = KernelTestSeams.FixtureKind;

        CommitRequest Put(string owner, string requestId, string kind, int schemaVersion, JsonObject data) => new(
            owner, requestId, requestId,
            [new PutOperation(kind, "x", schemaVersion, data, 0)]);

        var invalid = AssertRefused(engine.Commit(Put(KernelTestSeams.FixtureOwner, "invalid-payload", k, 1,
            new JsonObject { ["title"] = "" })), KernelRefusalCodes.ValidationFailed);
        Assert.Equal(KernelRefusalCodes.ValidationFailed, invalid.RefusalDetail.Code);
        Assert.Null(engine.GetRecord(k, "x"));

        AssertRefused(engine.Commit(Put("someone-else", "wrong-owner", k, 1,
            KernelTestSeams.NoteData("x"))), KernelRefusalCodes.OwnerMismatch);

        AssertRefused(engine.Commit(Put(KernelTestSeams.FixtureOwner, "wrong-schema", k, 2,
            KernelTestSeams.NoteData("x"))), KernelRefusalCodes.SchemaVersionUnsupported);

        AssertRefused(engine.Commit(Put(KernelTestSeams.FixtureOwner, "unknown-kind", "no.such.kind", 1,
            new JsonObject())), KernelRefusalCodes.UnknownKind);

        engine.RegisterKind(new KindDefinition("fixture.throws", KernelTestSeams.FixtureOwner, 1,
            (_, _) => throw new InvalidOperationException("validator exploded")));
        var thrown = AssertRefused(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "throwing-validator", "throwing-validator",
            [new PutOperation("fixture.throws", "x", 1, new JsonObject { ["ok"] = true }, 0)])),
            KernelRefusalCodes.ValidationFailed);
        Assert.Contains("validator exploded", thrown.RefusalDetail.Message);
        Assert.Null(engine.GetRecord("fixture.throws", "x"));

        AssertRefused(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "bad-refs", "bad-refs",
            [new PutOperation(k, "x", 1, KernelTestSeams.NoteData("x"), 0,
                [new RecordRef("", k, "y")])])), KernelRefusalCodes.InvalidRefs);

        Assert.Equal(2, engine.ListKinds().Count);
    }

    [Fact]
    public void Lease_acquire_renew_expiry_release_are_compare_and_set()
    {
        using var temp = new KernelTempDir();
        var clock = new KernelTestClock(1000);
        using var engine = KernelTestSeams.Open(temp.Db("data.db"), clock.Now);

        var invalid = Assert.IsType<LeaseAcquireResult.Refused>(engine.AcquireLease("map:1", "holder-a", 0));
        Assert.Equal(LeaseRefusalCodes.InvalidLease, invalid.Refusal.Code);

        var acquired = Assert.IsType<LeaseAcquireResult.Acquired>(engine.AcquireLease("map:1", "holder-a", 1000));
        var tokenA = acquired.Lease.Token;
        Assert.Equal(2000, acquired.Lease.ExpiresAt);
        Assert.Equal(1, acquired.Lease.Revision);

        var held = Assert.IsType<LeaseAcquireResult.Refused>(engine.AcquireLease("map:1", "holder-b", 1000));
        Assert.Equal(LeaseRefusalCodes.LeaseHeld, held.Refusal.Code);
        Assert.Equal("holder-a", held.Refusal.Current!.Holder);

        var badRenew = Assert.IsType<LeaseRenewResult.Refused>(engine.RenewLease("map:1", "holder-a", "wrong-token", 1000));
        Assert.Equal(LeaseRefusalCodes.LeaseLost, badRenew.Refusal.Code);

        clock.Advance(400);
        var renewed = Assert.IsType<LeaseRenewResult.Renewed>(engine.RenewLease("map:1", "holder-a", tokenA, 1000));
        Assert.Equal(2400, renewed.Lease.ExpiresAt);
        Assert.Equal(2, renewed.Lease.Revision);

        var badRelease = Assert.IsType<LeaseReleaseResult.Refused>(engine.ReleaseLease("map:1", "holder-a", "wrong-token"));
        Assert.Equal(LeaseRefusalCodes.LeaseLost, badRelease.Refusal.Code);

        clock.Set(2400);
        var expiredRenew = Assert.IsType<LeaseRenewResult.Refused>(engine.RenewLease("map:1", "holder-a", tokenA, 1000));
        Assert.Equal(LeaseRefusalCodes.LeaseExpired, expiredRenew.Refusal.Code);

        var takeOver = Assert.IsType<LeaseAcquireResult.Acquired>(engine.AcquireLease("map:1", "holder-b", 500));
        var tokenB = takeOver.Lease.Token;
        Assert.NotEqual(tokenB, tokenA);
        Assert.Equal(3, takeOver.Lease.Revision);

        var oldHolder = Assert.IsType<LeaseRenewResult.Refused>(engine.RenewLease("map:1", "holder-a", tokenA, 500));
        Assert.Equal(LeaseRefusalCodes.LeaseLost, oldHolder.Refusal.Code);

        Assert.IsType<LeaseReleaseResult.Released>(engine.ReleaseLease("map:1", "holder-b", tokenB));
        Assert.Null(engine.GetLease("map:1"));

        Assert.IsType<LeaseAcquireResult.Acquired>(engine.AcquireLease("map:1", "holder-a", 100));
    }

    [Fact]
    public void Outbox_list_filters_ack_is_idempotent_and_pending_count_updates()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));
        var k = KernelTestSeams.FixtureKind;

        AssertCommitted(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "outbox-1", "outbox-1",
            [new PutOperation(k, "n1", 1, KernelTestSeams.NoteData("n1"), 0)],
            [
                new OutboxEventInput("fixture.one", new JsonObject { ["n"] = 1 }),
                new OutboxEventInput("fixture.two", new JsonObject { ["n"] = 2 }, "custom-event-2"),
            ])));

        var events = engine.ListOutbox();
        Assert.Equal(2, events.Count);
        Assert.Equal($"evt:{KernelTestSeams.FixtureOwner}:outbox-1:0", events[0].EventId);
        Assert.Equal("custom-event-2", events[1].EventId);
        Assert.Equal(2, engine.Stats().PendingOutboxCount);

        var limited = engine.ListOutbox(new ListOutboxOptions { Limit = 1, AfterSeq = events[0].Seq });
        Assert.Equal(["custom-event-2"], limited.Select(e => e.EventId));

        Assert.Equal(1, engine.AckOutbox([events[0].EventId]));
        Assert.Equal(0, engine.AckOutbox([events[0].EventId]));
        Assert.Equal(["custom-event-2"], engine.ListOutbox(new ListOutboxOptions { IncludeDispatched = false }).Select(e => e.EventId));
        Assert.Equal(2, engine.ListOutbox(new ListOutboxOptions { IncludeDispatched = true }).Count);
        Assert.Equal(1, engine.Stats().PendingOutboxCount);
        Assert.Equal(1, engine.AckOutbox(["custom-event-2"]));
        Assert.Equal(0, engine.Stats().PendingOutboxCount);
    }

    [Fact]
    public void Restart_rereads_committed_records_receipts_outbox_and_leases()
    {
        using var temp = new KernelTempDir();
        var path = temp.Db("data.db");
        var clock = new KernelTestClock(5000);
        string receiptId, eventId, leaseToken;
        var k = KernelTestSeams.FixtureKind;

        var request = new CommitRequest(
            KernelTestSeams.FixtureOwner, "persist-1",
            KernelTestSeams.Hash(new JsonObject { ["persist"] = true }),
            [new PutOperation(k, "persisted", 1, KernelTestSeams.NoteData("survives restart"), 0)],
            [new OutboxEventInput("fixture.persisted", new JsonObject { ["ok"] = true })]);

        using (var engine = KernelTestSeams.Open(path, clock.Now))
        {
            var result = AssertCommitted(engine.Commit(request));
            receiptId = result.Receipt.ReceiptId;
            eventId = result.Receipt.OutboxEventIds[0];
            var lease = Assert.IsType<LeaseAcquireResult.Acquired>(engine.AcquireLease("runtime:1", "host-a", 60000));
            leaseToken = lease.Lease.Token;
        }

        using var reopened = KernelTestSeams.Open(path, clock.Now);
        var record = reopened.GetRecord(k, "persisted");
        Assert.NotNull(record);
        Assert.Equal(1, record.Revision);
        Assert.Equal("survives restart", record.Data!["title"]!.GetValue<string>());

        var receipt = reopened.GetReceipt(KernelTestSeams.FixtureOwner, "persist-1");
        Assert.NotNull(receipt);
        Assert.Equal(receiptId, receipt.ReceiptId);

        var outbox = reopened.ListOutbox();
        var stored = Assert.Single(outbox);
        Assert.Equal(eventId, stored.EventId);
        Assert.True(stored.Payload!["ok"]!.GetValue<bool>());

        var replay = Assert.IsType<CommitResult.Replayed>(reopened.Commit(request));
        Assert.Equal(receiptId, replay.Receipt.ReceiptId);
        Assert.Equal("survives restart", reopened.GetRecord(k, "persisted")!.Data!["title"]!.GetValue<string>());

        var leaseAfter = reopened.GetLease("runtime:1");
        Assert.NotNull(leaseAfter);
        Assert.Equal(leaseToken, leaseAfter.Token);
        Assert.Equal("host-a", leaseAfter.Holder);
    }

    [Fact]
    public void Backup_and_export_contain_committed_state()
    {
        using var temp = new KernelTempDir();
        var backupPath = temp.Db("backup.db");
        var k = KernelTestSeams.FixtureKind;

        using (var engine = KernelTestSeams.Open(temp.Db("data.db")))
        {
            AssertCommitted(engine.Commit(new CommitRequest(
                KernelTestSeams.FixtureOwner, "backup-1", "backup-1",
                [new PutOperation(k, "b1", 1, KernelTestSeams.NoteData("backup me"), 0)],
                [new OutboxEventInput("fixture.backed_up")])));
            Assert.IsType<LeaseAcquireResult.Acquired>(engine.AcquireLease("lease-1", "holder", 10000));

            var exported = engine.ExportData();
            Assert.Equal(2, exported.SchemaVersion);
            Assert.Single(exported.Records);
            Assert.Single(exported.Receipts);
            Assert.Single(exported.Outbox);
            Assert.Single(exported.Leases);

            engine.BackupTo(backupPath);
            Assert.True(File.Exists(backupPath));
            Assert.True(new FileInfo(backupPath).Length > 0);
            Assert.ThrowsAny<Exception>(() => engine.BackupTo(backupPath));
        }

        using var backupEngine = KernelTestSeams.Open(backupPath);
        var record = backupEngine.GetRecord(k, "b1");
        Assert.NotNull(record);
        Assert.Equal("backup me", record.Data!["title"]!.GetValue<string>());
        Assert.Single(backupEngine.ListOutbox());
        Assert.Equal("holder", backupEngine.GetLease("lease-1")!.Holder);
    }

    [Fact]
    public void ListRecords_supports_keyset_pagination_beyond_page_limit()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("paging.db"));
        var k = KernelTestSeams.FixtureKind;

        for (var i = 1; i <= 5; i++)
        {
            AssertCommitted(engine.Commit(
                KernelTestSeams.PutNote($"note-{i}", $"title {i}", 0, $"req-note-{i}")));
        }

        var page1 = engine.ListRecords(new ListRecordsOptions { Kind = k, Limit = 2 });
        Assert.Equal(["note-1", "note-2"], page1.Select(r => r.Id));
        var last1 = page1[^1];
        var page2 = engine.ListRecords(new ListRecordsOptions
        {
            Kind = k, Limit = 2, After = new RecordCursor(last1.Kind, last1.Id),
        });
        Assert.Equal(["note-3", "note-4"], page2.Select(r => r.Id));
        var last2 = page2[^1];
        var page3 = engine.ListRecords(new ListRecordsOptions
        {
            Kind = k, Limit = 2, After = new RecordCursor(last2.Kind, last2.Id),
        });
        Assert.Equal(["note-5"], page3.Select(r => r.Id));
    }

    [Fact]
    public void ReceiptId_and_default_eventId_stay_injective_when_owner_contains_colons()
    {
        using var temp = new KernelTempDir();
        using var engine = new DataKernel(new DataKernelOptions
        {
            Path = temp.Db("ids.db"),
            Kinds =
            [
                new KindDefinition("kind.a", "a", 1, (_, _) => []),
                new KindDefinition("kind.b", "a:b", 1, (_, _) => []),
            ],
        });

        var first = AssertCommitted(engine.Commit(new CommitRequest(
            "a", "b:c", "h1",
            [new PutOperation("kind.a", "1", 1, new JsonObject(), 0)],
            [new OutboxEventInput("evt")])));
        var second = AssertCommitted(engine.Commit(new CommitRequest(
            "a:b", "c", "h2",
            [new PutOperation("kind.b", "2", 1, new JsonObject(), 0)],
            [new OutboxEventInput("evt")])));

        Assert.NotEqual(first.Receipt.ReceiptId, second.Receipt.ReceiptId);
        Assert.NotEqual(first.Receipt.OutboxEventIds[0], second.Receipt.OutboxEventIds[0]);
        Assert.Equal(2, engine.ListOutbox().Count);
    }

    [Fact]
    public void Constructor_closes_handle_when_kind_registration_fails()
    {
        using var temp = new KernelTempDir();
        var duplicate = KernelTestSeams.FixtureNoteKind();
        Assert.Throws<ArgumentException>(() => new DataKernel(new DataKernelOptions
        {
            Path = temp.Db("bad-kinds.db"),
            Kinds = [duplicate, duplicate],
        }));
        // On Windows a leaked SQLite handle would keep the file locked; delete must succeed.
        Directory.Delete(temp.Dir, recursive: true);
    }

    [Fact]
    public void Engine_close_is_fail_closed_for_later_operations()
    {
        using var temp = new KernelTempDir();
        var engine = new DataKernel(new DataKernelOptions
        {
            Path = temp.Db("data.db"),
            Kinds = [KernelTestSeams.FixtureNoteKind()],
        });
        engine.Close();
        engine.Close();
        Assert.Throws<InvalidOperationException>(() => engine.GetRecord(KernelTestSeams.FixtureKind, "x"));
        Assert.Throws<InvalidOperationException>(() => engine.Commit(
            KernelTestSeams.PutNote("x", "x", 0, "closed")));
    }

    [Fact]
    public void Profile_pin_scopes_idempotency_same_profile_replays_other_refused()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));
        var profile = new RuntimeProfilePin("ruleset-a", "1.0.0", "digest-a", "1.0.0");
        var otherProfile = new RuntimeProfilePin("ruleset-b", "1.0.0", "digest-a", "1.0.0");

        var request = KernelTestSeams.PutNote("note-1", "pinned", 0, "profile-req") with { Profile = profile };
        AssertCommitted(engine.Commit(request));
        Assert.IsType<CommitResult.Replayed>(engine.Commit(request));

        var conflict = AssertRefused(engine.Commit(request with { Profile = otherProfile }),
            KernelRefusalCodes.IdempotencyConflict);
        Assert.Contains("profile pin", conflict.RefusalDetail.Message);
    }

    [Fact]
    public void Duplicate_event_id_in_request_is_refused_and_rolled_back()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));
        var k = KernelTestSeams.FixtureKind;

        var refused = AssertRefused(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "dup-evt-req", "dup-evt-req",
            [new PutOperation(k, "n1", 1, KernelTestSeams.NoteData("n1"), 0)],
            [
                new OutboxEventInput("fixture.one", null, "dup-evt"),
                new OutboxEventInput("fixture.two", null, "dup-evt"),
            ])), KernelRefusalCodes.DuplicateEventId);

        Assert.NotNull(refused.Receipt);
        Assert.False(refused.Receipt!.Accepted);
        Assert.Null(engine.GetRecord(k, "n1"));
        Assert.Empty(engine.ListOutbox());
    }

    [Fact]
    public void Duplicate_event_id_across_commits_is_refused()
    {
        using var temp = new KernelTempDir();
        using var engine = KernelTestSeams.Open(temp.Db("data.db"));
        var k = KernelTestSeams.FixtureKind;

        AssertCommitted(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "evt-first", "evt-first",
            [new PutOperation(k, "n1", 1, KernelTestSeams.NoteData("n1"), 0)],
            [new OutboxEventInput("fixture.one", null, "shared-evt")])));

        var refused = AssertRefused(engine.Commit(new CommitRequest(
            KernelTestSeams.FixtureOwner, "evt-second", "evt-second",
            [new PutOperation(k, "n2", 1, KernelTestSeams.NoteData("n2"), 0)],
            [new OutboxEventInput("fixture.two", null, "shared-evt")])),
            KernelRefusalCodes.DuplicateEventId);
        Assert.NotNull(refused.Receipt);
        Assert.Null(engine.GetRecord(k, "n2"));
        Assert.Single(engine.ListOutbox());
    }

    [Fact]
    public void Legacy_receipt_with_null_request_digest_replays_on_hash_match()
    {
        using var temp = new KernelTempDir();
        var path = temp.Db("data.db");
        var request = KernelTestSeams.PutNote("note-1", "legacy", 0, "legacy-req");

        using (var engine = KernelTestSeams.Open(path))
        {
            AssertCommitted(engine.Commit(request));
        }

        // Simulate a v1-era row: digest column NULL (schema v2 allows it).
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE receipts SET request_digest = NULL";
            cmd.ExecuteNonQuery();
        }

        using var reopened = KernelTestSeams.Open(path);
        var replay = Assert.IsType<CommitResult.Replayed>(reopened.Commit(request));
        Assert.Equal("legacy-req", replay.Receipt.RequestId);
    }

    [Fact]
    public void Stored_refs_and_receipt_json_keep_blueprint_shape()
    {
        using var temp = new KernelTempDir();
        var path = temp.Db("data.db");
        var k = KernelTestSeams.FixtureKind;

        using (var engine = KernelTestSeams.Open(path))
        {
            AssertCommitted(engine.Commit(KernelTestSeams.PutNote(
                "note-1", "shaped", 0, "shape-req",
                refs: [new RecordRef("parent", k, "root")])));
        }

        using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT refs_json, receipt_json FROM records, receipts LIMIT 1";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        var refsJson = reader.GetString(0);
        var receiptJson = reader.GetString(1);

        // camelCase refs (blueprint rowToEnvelope reads relation/kind/id)
        Assert.Contains("\"relation\":\"parent\"", refsJson);
        Assert.Contains("\"kind\":\"fixture.note\"", refsJson);
        Assert.DoesNotContain("\"Relation\"", refsJson);

        // omit-null receipt shape: no refusal/profile keys when absent
        Assert.DoesNotContain("\"refusal\":null", receiptJson);
        Assert.DoesNotContain("\"profile\":null", receiptJson);
        Assert.Contains("\"action\":\"created\"", receiptJson);
    }

    [Fact]
    public void Receipt_ids_stay_injective_when_owner_contains_percent()
    {
        using var temp = new KernelTempDir();
        using var engine = new DataKernel(new DataKernelOptions
        {
            Path = temp.Db("pct.db"),
            Kinds =
            [
                new KindDefinition("kind.pct", "a%b", 1, (_, _) => []),
                new KindDefinition("kind.pct25", "a%25b", 1, (_, _) => []),
            ],
        });

        var first = AssertCommitted(engine.Commit(new CommitRequest(
            "a%b", "r", "h1",
            [new PutOperation("kind.pct", "1", 1, new JsonObject(), 0)],
            [new OutboxEventInput("evt")])));
        var second = AssertCommitted(engine.Commit(new CommitRequest(
            "a%25b", "r", "h2",
            [new PutOperation("kind.pct25", "2", 1, new JsonObject(), 0)],
            [new OutboxEventInput("evt")])));

        Assert.NotEqual(first.Receipt.ReceiptId, second.Receipt.ReceiptId);
        Assert.NotEqual(first.Receipt.OutboxEventIds[0], second.Receipt.OutboxEventIds[0]);
    }
}
