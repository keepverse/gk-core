using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Data.Kernel;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FusionRpg.Data.Tests.Kernel;

/// <summary>
/// T6.3 parity with blueprint `rpg-engine/src/encounter-snapshot-store.ts`
/// (`DataEngineEncounterSnapshotStore`): kind `encounterSnapshot`, owner `rpg`,
/// schema v1, request id derived from expected revision + sha256 digest,
/// snapshot profile pin passed to the kernel, load returns stored payload as-is.
/// </summary>
public class EncounterSnapshotStoreTests
{
    const string Digest = "sha256:1111111111111111111111111111111111111111111111111111111111111111";
    const string ProfileDigest = "sha256:2222222222222222222222222222222222222222222222222222222222222222";

    static JsonObject Stats() => new()
    {
        ["hp"] = new JsonObject { ["current"] = 10, ["max"] = 10, ["temp"] = 0 },
        ["ac"] = 14,
        ["speedFeet"] = 25,
        ["level"] = 1,
        ["perception"] = 0,
    };

    static JsonObject ValidSnapshot() => new()
    {
        ["schemaVersion"] = 1,
        ["encounterId"] = "snapshot-e",
        ["profilePin"] = new JsonObject
        {
            ["rulesetId"] = "d20",
            ["profileVersion"] = "1.0.0",
            ["profileDigest"] = ProfileDigest,
            ["runtimeVersion"] = "1.0.0",
        },
        ["combatContractDigest"] = Digest,
        ["combatants"] = new JsonArray
        {
            new JsonObject
            {
                ["id"] = "a",
                ["characterId"] = "char-a",
                ["name"] = "An",
                ["side"] = "party",
                ["position"] = new JsonObject { ["x"] = 1, ["y"] = 1 },
                ["size"] = "medium",
                ["footprint"] = new JsonArray { new JsonObject { ["x"] = 1, ["y"] = 1 } },
                ["reachFeet"] = 5,
                ["character"] = new JsonObject { ["id"] = "char-a", ["values"] = new JsonObject { ["hp"] = 10 } },
                ["revision"] = 1,
                ["initiative"] = 10,
                ["stats"] = Stats(),
                ["conditions"] = new JsonArray(),
                ["pools"] = new JsonObject
                {
                    ["unitBalances"] = new JsonObject
                    {
                        ["action"] = new JsonObject { ["current"] = 2, ["max"] = 3 },
                    },
                    ["ledgerPools"] = new JsonObject(),
                },
                ["resources"] = new JsonArray(),
                ["dying"] = 0,
                ["wounded"] = 0,
                ["appliedChanges"] = new JsonArray(),
            },
        },
        ["order"] = new JsonArray { new JsonObject { ["combatantId"] = "a", ["initiative"] = 10 } },
        ["round"] = 1,
        ["turn"] = "a",
        ["seq"] = 3,
        ["seed"] = 41,
        ["rngSeq"] = 0,
        ["processedRequestIds"] = new JsonObject(),
        ["log"] = new JsonArray { new JsonObject { ["seq"] = 1, ["type"] = "encounter.started" } },
        ["context"] = new JsonObject
        {
            ["campaignId"] = "snapshot-c",
            ["sourceKind"] = "standalone",
            ["status"] = "active",
            ["grid"] = new JsonObject
            {
                ["width"] = 6,
                ["height"] = 6,
                ["cellSizeFeet"] = 5,
                ["diagonalRule"] = "5-10-5",
                ["diagonalAlgorithm"] = "equal",
                ["cells"] = new JsonObject(),
            },
            ["objectives"] = new JsonArray(),
            ["reactionDepth"] = 0,
        },
    };

    static string Canon(JsonNode? node) => FusionRpg.Contracts.CanonicalJson.Serialize(node);

    [Fact]
    public void Save_commits_snapshot_with_blueprint_kind_owner_request_id_and_profile()
    {
        using var temp = new KernelTempDir();
        using var kernel = new DataKernel(new DataKernelOptions { Path = temp.Db("snap.db") });
        var store = new EncounterSnapshotStore(kernel);

        var kind = Assert.Single(kernel.ListKinds(), k => k.Kind == EncounterSnapshotStore.SnapshotKindName);
        Assert.Equal("rpg", kind.Owner);
        Assert.Equal(1, kind.SchemaVersion);

        // Constructing another store over the same kernel must not re-register the kind.
        var secondStore = new EncounterSnapshotStore(kernel);
        Assert.Single(kernel.ListKinds(), k => k.Kind == EncounterSnapshotStore.SnapshotKindName);

        var snapshot = ValidSnapshot();
        var first = store.SaveSnapshot(snapshot);
        Assert.True(first.Ok, first.Refusal?.Message);
        Assert.Equal("committed", first.Status);
        Assert.Equal("snapshot-e", first.EncounterId);
        Assert.Equal(1, first.Revision);
        Assert.Null(first.Refusal);

        var digest = "sha256:" + FusionRpg.Contracts.CanonicalJson.ComputeIntentHash(snapshot);
        var requestId = $"encounterSnapshot:snapshot-e:0:{digest}";
        var receipt = kernel.GetReceipt("rpg", requestId);
        Assert.NotNull(receipt);
        Assert.True(receipt!.Accepted);
        Assert.Equal("rpg", receipt.Owner);
        Assert.Equal(requestId, receipt.RequestId);
        Assert.Equal(digest, receipt.IntentHash);
        var change = Assert.Single(receipt.Changes);
        Assert.Equal("encounterSnapshot", change.Kind);
        Assert.Equal("snapshot-e", change.Id);
        Assert.Equal(1, change.Revision);
        Assert.NotNull(receipt.Profile);
        Assert.Equal("d20", receipt.Profile!.RulesetId);
        Assert.Equal("1.0.0", receipt.Profile.ProfileVersion);
        Assert.Equal(ProfileDigest, receipt.Profile.ProfileDigest);
        Assert.Equal("1.0.0", receipt.Profile.RuntimeVersion);

        var record = kernel.GetRecord("encounterSnapshot", "snapshot-e");
        Assert.NotNull(record);
        Assert.Equal("rpg", record!.Owner);
        Assert.Equal(1, record.SchemaVersion);
        Assert.Equal(1, record.Revision);
        Assert.Equal(Canon(snapshot), Canon(record.Data));

        var loaded = secondStore.LoadSnapshot("snapshot-e");
        Assert.NotNull(loaded);
        Assert.Equal(Canon(snapshot), Canon(loaded));

        // A second save derives a new request id from the new expected revision
        // (blueprint `encounterSnapshot:{id}:{expectedRevision}:{digest}`).
        var second = store.SaveSnapshot(snapshot);
        Assert.True(second.Ok, second.Refusal?.Message);
        Assert.Equal("committed", second.Status);
        Assert.Equal(2, second.Revision);
        var secondReceipt = kernel.GetReceipt("rpg", $"encounterSnapshot:snapshot-e:1:{digest}");
        Assert.NotNull(secondReceipt);
        Assert.Equal(2, kernel.GetRecord("encounterSnapshot", "snapshot-e")!.Revision);
    }

    [Fact]
    public void Save_invalid_snapshot_refuses_with_blueprint_message_details_and_writes_nothing()
    {
        using var temp = new KernelTempDir();
        using var kernel = new DataKernel(new DataKernelOptions { Path = temp.Db("snap.db") });
        var store = new EncounterSnapshotStore(kernel);

        var bad = ValidSnapshot();
        bad["schemaVersion"] = 2;
        for (var i = 1; i <= 21; i++) bad[$"x{i}"] = i;

        var refused = store.SaveSnapshot(bad);
        Assert.False(refused.Ok);
        Assert.Equal("refused", refused.Status);
        Assert.Null(refused.EncounterId);
        Assert.Equal(0, refused.Revision);
        var refusal = Assert.IsType<Refusal>(refused.Refusal);
        Assert.Equal("encounter_snapshot_invalid", refusal.Code);
        Assert.Equal("Encounter snapshot failed schema validation", refusal.Message);
        var issues = Assert.IsType<JsonArray>(refusal.Details!["issues"]);
        Assert.Equal(20, issues.Count); // blueprint issues.slice(0, 20)
        Assert.Equal("snapshot has unknown field \"x1\"", issues[0]!.GetValue<string>());

        Assert.Null(store.LoadSnapshot("snapshot-e"));
        var stats = kernel.Stats();
        Assert.Equal(0, stats.RecordCount);
        Assert.Equal(0, stats.ReceiptCount);

        var emptyRefused = store.SaveSnapshot(new JsonObject());
        Assert.False(emptyRefused.Ok);
        Assert.Equal("refused", emptyRefused.Status);
        Assert.Equal("encounter_snapshot_invalid", emptyRefused.Refusal!.Code);
        Assert.True(emptyRefused.Refusal.Details!["issues"] is JsonArray { Count: > 0 });
    }

    [Fact]
    public void Load_returns_null_for_missing_or_empty_id()
    {
        using var temp = new KernelTempDir();
        using var kernel = new DataKernel(new DataKernelOptions { Path = temp.Db("snap.db") });
        var store = new EncounterSnapshotStore(kernel);

        Assert.Null(store.LoadSnapshot("missing"));
        Assert.Null(store.LoadSnapshot(""));
        Assert.Null(store.LoadSnapshot("   "));
    }

    [Fact]
    public void Persisted_snapshot_survives_reopen_and_load_returns_payload_as_is()
    {
        using var temp = new KernelTempDir();
        var path = temp.Db("snap.db");
        var snapshot = ValidSnapshot();
        var originalCanon = Canon(snapshot);

        using (var kernel = new DataKernel(new DataKernelOptions { Path = path }))
        {
            var store = new EncounterSnapshotStore(kernel);
            Assert.True(store.SaveSnapshot(snapshot).Ok);
        }

        using (var kernel = new DataKernel(new DataKernelOptions { Path = path }))
        {
            var store = new EncounterSnapshotStore(kernel);
            var loaded = store.LoadSnapshot("snapshot-e");
            Assert.NotNull(loaded);
            Assert.Equal(originalCanon, Canon(loaded));
        }

        // Corrupt the stored payload directly in SQLite, like the blueprint
        // host-persistence tests: load returns it as-is; resume/validation catches it.
        var corrupt = new JsonObject { ["schemaVersion"] = 2, ["encounterId"] = "snapshot-e" };
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE records SET data_json = $data WHERE kind = 'encounterSnapshot' AND id = 'snapshot-e'";
            cmd.Parameters.AddWithValue("$data", corrupt.ToJsonString());
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }

        using (var kernel = new DataKernel(new DataKernelOptions { Path = path }))
        {
            var store = new EncounterSnapshotStore(kernel);
            var loaded = store.LoadSnapshot("snapshot-e");
            Assert.NotNull(loaded);
            Assert.Equal(Canon(corrupt), Canon(loaded));
            var issues = EncounterSnapshotValidation.ValidateEncounterSnapshotV1(loaded);
            Assert.Contains("schemaVersion must be 1", issues);
            Assert.Contains("combatants must be a non-empty array", issues);
        }
    }

    [Fact]
    public void Direct_kernel_commit_of_invalid_snapshot_refuses_by_registered_kind_validator()
    {
        using var temp = new KernelTempDir();
        using var kernel = new DataKernel(new DataKernelOptions { Path = temp.Db("snap.db") });
        _ = new EncounterSnapshotStore(kernel);

        var bad = ValidSnapshot();
        bad["schemaVersion"] = 2;
        var requestId = "direct-invalid";
        var commit = kernel.Commit(new CommitRequest(
            "rpg",
            requestId,
            "direct-intent",
            new KernelOperation[]
            {
                new PutOperation(
                    EncounterSnapshotStore.SnapshotKindName,
                    "snapshot-e",
                    1,
                    bad,
                    0),
            }));

        var refused = Assert.IsType<CommitResult.Refused>(commit);
        Assert.Equal(KernelRefusalCodes.ValidationFailed, refused.RefusalDetail.Code);
        Assert.True(refused.RefusalDetail.Details!["issues"] is JsonArray { Count: > 0 });
        Assert.Null(kernel.GetRecord(EncounterSnapshotStore.SnapshotKindName, "snapshot-e"));
    }

    [Fact]
    public void Save_attaches_profile_content_pins_to_the_kernel_receipt()
    {
        using var temp = new KernelTempDir();
        using var kernel = new DataKernel(new DataKernelOptions { Path = temp.Db("snap.db") });
        var store = new EncounterSnapshotStore(kernel);

        var snapshot = ValidSnapshot();
        snapshot["profilePin"]!.AsObject()["contentPins"] = new JsonArray
        {
            new JsonObject
            {
                ["id"] = "pack-a",
                ["version"] = "1.0.0",
                ["digest"] = Digest,
                ["integrity"] = "sha256-abc",
            },
        };

        var result = store.SaveSnapshot(snapshot);
        Assert.True(result.Ok, result.Refusal?.Message);

        var digest = "sha256:" + FusionRpg.Contracts.CanonicalJson.ComputeIntentHash(snapshot);
        var receipt = kernel.GetReceipt("rpg", $"encounterSnapshot:snapshot-e:0:{digest}");
        Assert.NotNull(receipt);
        Assert.NotNull(receipt!.Profile);
        var pin = Assert.Single(receipt.Profile!.ContentPins!);
        Assert.Equal("pack-a", pin.Id);
        Assert.Equal("1.0.0", pin.Version);
        Assert.Equal(Digest, pin.Digest);
        Assert.Equal("sha256-abc", pin.Integrity);
    }

    [Fact]
    public void Save_replayed_request_returns_replayed_status_and_receipt_revision()
    {
        using var temp = new KernelTempDir();
        var path = temp.Db("snap.db");
        var snapshot = ValidSnapshot();
        using (var kernel = new DataKernel(new DataKernelOptions { Path = path }))
        {
            var store = new EncounterSnapshotStore(kernel);
            Assert.True(store.SaveSnapshot(snapshot).Ok);
        }

        // Remove the record row while keeping the accepted receipt: the next save
        // computes expectedRevision 0 and hits the stored request id (blueprint replay path).
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DELETE FROM records WHERE kind = 'encounterSnapshot' AND id = 'snapshot-e'";
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }

        using var reopened = new DataKernel(new DataKernelOptions { Path = path });
        var replayStore = new EncounterSnapshotStore(reopened);
        var replayed = replayStore.SaveSnapshot(snapshot);
        Assert.True(replayed.Ok, replayed.Refusal?.Message);
        Assert.Equal("replayed", replayed.Status);
        Assert.Equal("snapshot-e", replayed.EncounterId);
        Assert.Equal(1, replayed.Revision); // revisionOf(replayed) falls back to receipt change revision
        Assert.Null(reopened.GetRecord(EncounterSnapshotStore.SnapshotKindName, "snapshot-e"));
    }

    [Fact]
    public void Save_with_profile_content_pin_without_digest_serializes_like_blueprint_pin()
    {
        using var temp = new KernelTempDir();
        using var kernel = new DataKernel(new DataKernelOptions { Path = temp.Db("snap.db") });
        var store = new EncounterSnapshotStore(kernel);

        var snapshot = ValidSnapshot();
        snapshot["profilePin"]!.AsObject()["contentPins"] = new JsonArray
        {
            new JsonObject { ["id"] = "pack-a", ["version"] = "1.0.0" },
        };

        var result = store.SaveSnapshot(snapshot);
        Assert.True(result.Ok, result.Refusal?.Message);
        Assert.Equal("committed", result.Status);

        var digest = "sha256:" + FusionRpg.Contracts.CanonicalJson.ComputeIntentHash(snapshot);
        var receipt = kernel.GetReceipt("rpg", $"encounterSnapshot:snapshot-e:0:{digest}");
        Assert.NotNull(receipt);
        Assert.NotNull(receipt!.Profile);
        var pin = Assert.Single(receipt.Profile!.ContentPins!);
        Assert.Equal("pack-a", pin.Id);
        Assert.Equal("1.0.0", pin.Version);
        Assert.Null(pin.Digest);
        Assert.Null(pin.Integrity);
    }

    [Fact]
    public void Save_refuses_whitespace_only_encounter_id_without_writing()
    {
        using var temp = new KernelTempDir();
        using var kernel = new DataKernel(new DataKernelOptions { Path = temp.Db("snap.db") });
        var store = new EncounterSnapshotStore(kernel);

        var snapshot = ValidSnapshot();
        snapshot["encounterId"] = "   ";

        var refused = store.SaveSnapshot(snapshot);
        Assert.False(refused.Ok);
        Assert.Equal("refused", refused.Status);
        var refusal = Assert.IsType<Refusal>(refused.Refusal);
        Assert.Equal("encounter_snapshot_invalid", refusal.Code);
        var issues = Assert.IsType<JsonArray>(refusal.Details!["issues"]);
        Assert.Equal("encounterId must be non-empty", Assert.Single(issues)!.GetValue<string>());
        Assert.Equal(0, kernel.Stats().RecordCount);
        Assert.Equal(0, kernel.Stats().ReceiptCount);
    }
}
