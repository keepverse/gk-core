using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Data.Kernel;
using Xunit;

namespace FusionRpg.Data.Tests.Kernel;

/// <summary>
/// Parity with blueprint `concurrency.test.ts` (3 tests): two writers race on
/// one file through two kernel connections. Blueprint uses worker threads +
/// a shared barrier; C# uses two threads released together — the asserted
/// outcomes (one winner, one stale refusal; migrate-once; commit+replay with
/// exactly one write) are identical.
/// </summary>
public class KernelConcurrencyTests
{
    static string ReceiptKey(Receipt receipt) =>
        JsonSerializer.Serialize(receipt, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    static CommitResult[] RunRace(string dbPath, CommitRequest[] requests)
    {
        using var barrier = new Barrier(requests.Length);
        var results = new CommitResult?[requests.Length];
        var errors = new Exception?[requests.Length];
        var threads = new Thread[requests.Length];
        for (var i = 0; i < requests.Length; i++)
        {
            var index = i;
            threads[i] = new Thread(() =>
            {
                try
                {
                    using var kernel = KernelTestSeams.Open(dbPath);
                    barrier.SignalAndWait();
                    results[index] = kernel.Commit(requests[index]);
                }
                catch (Exception ex)
                {
                    errors[index] = ex;
                }
            });
            threads[i].Start();
        }
        foreach (var thread in threads) thread.Join();
        for (var i = 0; i < results.Length; i++)
            Assert.True(errors[i] is null, $"worker {i} failed: {errors[i]}");
        return results.Select(r => r!).ToArray();
    }

    static CommitRequest RacePut(string requestId, string title, long expectedRevision)
    {
        var intent = new JsonObject
        {
            ["requestId"] = requestId,
            ["title"] = title,
            ["expectedRevision"] = expectedRevision,
        };
        return new CommitRequest(
            KernelTestSeams.FixtureOwner, requestId,
            CanonicalJson.ComputeIntentHash(intent),
            [new PutOperation(KernelTestSeams.FixtureKind, "shared", 1,
                KernelTestSeams.NoteData(title), expectedRevision)]);
    }

    [Fact]
    public void Concurrent_writers_on_same_revision_one_wins_one_refused_stale()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("race-revision.db");
        using (var setup = KernelTestSeams.Open(dbPath))
        {
            Assert.IsType<CommitResult.Committed>(setup.Commit(RacePut("seed", "base", 0)));
        }

        var results = RunRace(dbPath, [RacePut("race-a", "A", 1), RacePut("race-b", "B", 1)]);
        var committed = results.OfType<CommitResult.Committed>().ToList();
        var refused = results.OfType<CommitResult.Refused>().ToList();
        Assert.Single(committed);
        var refusal = Assert.Single(refused);
        Assert.Equal(KernelRefusalCodes.StaleRevision, refusal.RefusalDetail.Code);

        using var verify = KernelTestSeams.Open(dbPath);
        var record = verify.GetRecord(KernelTestSeams.FixtureKind, "shared");
        Assert.NotNull(record);
        Assert.Equal(2, record.Revision);
        var expectedTitle = committed[0].Receipt.RequestId == "race-a" ? "A" : "B";
        Assert.Equal(expectedTitle, record.Data!["title"]!.GetValue<string>());
        Assert.Equal(3, verify.Stats().ReceiptCount);
        Assert.Equal(0, verify.Stats().OutboxCount);
    }

    [Fact]
    public void Concurrent_open_on_fresh_database_migrates_once_and_both_writers_commit()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("race-fresh.db");
        var k = KernelTestSeams.FixtureKind;

        CommitRequest Fresh(string id, string title) => new(
            KernelTestSeams.FixtureOwner, $"fresh-{id}",
            CanonicalJson.ComputeIntentHash(new JsonObject { ["fresh"] = id }),
            [new PutOperation(k, id, 1, KernelTestSeams.NoteData(title), 0)]);

        var results = RunRace(dbPath, [Fresh("a", "A"), Fresh("b", "B")]);
        Assert.All(results, r => Assert.IsType<CommitResult.Committed>(r));

        using var verify = KernelTestSeams.Open(dbPath);
        Assert.Equal(2, verify.Stats().SchemaVersion);
        Assert.Equal(1, verify.GetRecord(k, "a")!.Revision);
        Assert.Equal(1, verify.GetRecord(k, "b")!.Revision);
    }

    [Fact]
    public void Concurrent_duplicate_requestId_one_commit_one_replay_exactly_one_write()
    {
        using var temp = new KernelTempDir();
        var dbPath = temp.Db("race-duplicate.db");
        using (var setup = KernelTestSeams.Open(dbPath)) { }

        var request = RacePut("dup-race", "once", 0) with
        {
            Outbox = [new OutboxEventInput("fixture.duplicate.race", new JsonObject { ["ok"] = true })],
        };

        var results = RunRace(dbPath, [request, request]);
        var committed = results.OfType<CommitResult.Committed>().ToList();
        var replayed = results.OfType<CommitResult.Replayed>().ToList();
        Assert.Single(committed);
        Assert.Single(replayed);
        Assert.Equal(ReceiptKey(committed[0].Receipt), ReceiptKey(replayed[0].Receipt));

        using var verify = KernelTestSeams.Open(dbPath);
        var record = verify.GetRecord(KernelTestSeams.FixtureKind, "shared");
        Assert.NotNull(record);
        Assert.Equal(1, record.Revision);
        Assert.Equal(1, verify.Stats().RecordCount);
        Assert.Equal(1, verify.Stats().ReceiptCount);
        Assert.Equal(1, verify.Stats().OutboxCount);
    }
}
