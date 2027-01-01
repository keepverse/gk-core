using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.WorldSim;
using FusionRpg.Data.Kernel;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// Parity for the qi providers ported to close audit C1: week-refill stock,
/// absorption debit, site registration/pruning — plus store/content/clock
/// seam fixes from the same audit (M1–M5).
/// </summary>
public class QiProviderTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-qi-test-" + Guid.NewGuid().ToString("N"));
    readonly List<DataKernel> _kernels = [];

    public QiProviderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        foreach (var kernel in _kernels) kernel.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
    }

    sealed class StubContent(IReadOnlyDictionary<string, JsonNode?> contents, bool throwOnRead = false) : SimulationContentPort
    {
        public int Reads;

        public Task<ReadResult<JsonNode?>> ReadContentAsync(ContentRef contentRef)
        {
            Reads++;
            if (throwOnRead) throw new InvalidOperationException("content store exploded");
            return Task.FromResult(contents.TryGetValue(SimulationContent.ContentRefKey(contentRef), out var value)
                ? ReadResult<JsonNode?>.Success(value is null ? null : JsonNode.Parse(value.ToJsonString()))
                : ReadResult<JsonNode?>.Refused(new Refusal("not_found", "missing content")));
        }

        public Task<ReadResult<IReadOnlyList<ContentPackPin>>> PackPinsAsync() =>
            Task.FromResult(ReadResult<IReadOnlyList<ContentPackPin>>.Success([]));
    }

    static SimulationSnapshot SnapshotWith(JsonNode? state, string providerId)
    {
        var states = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        if (state is not null) states[providerId] = state;
        return new SimulationSnapshot(1, "camp-1", 0, 0, new Dictionary<string, string>(), states);
    }

    static SimulationTickContext Ctx(string providerId, int from, int to, SimulationSnapshot snapshot,
        IReadOnlyDictionary<string, JsonNode?>? content = null) =>
        new(providerId, "camp-1", from, to, "digest-1", snapshot,
            DeterministicRng.CreateProviderRng("camp-1", providerId), content);

    [Fact]
    public void QiZone_tick_initializes_at_capacity_and_refills_on_week_crossing()
    {
        var definition = new JsonObject { ["zoneId"] = "z1", ["qiPreset"] = "rich" };
        var content = new Dictionary<string, JsonNode?> { ["encounterZone:z1"] = definition };
        var provider = new QiZoneProvider();

        // First tick initializes the zone at capacity, no event.
        var first = provider.Tick(Ctx("qi.zone", 0, 3, SnapshotWith(null, "qi.zone"), content));
        Assert.True(first.Ok);
        var afterInit = Assert.IsType<QiZoneState>(QiZoneProvider.ParseState(first.Value!.State).Value);
        Assert.Equal(240, afterInit.Zones["z1"].Stock);
        Assert.Empty(first.Value.Events!);

        // Deplete via absorption, then cross a week boundary (turn 7): +120 refill.
        var (depleted, consumed) = QiZoneProvider.ApplyQiAbsorption(afterInit, "z1", 200, QiPresetId.Rich, 0);
        Assert.Equal(200, consumed);
        Assert.Equal(40, depleted.Zones["z1"].Stock);

        var snapshot = SnapshotWith(depleted.ToNode(), "qi.zone");
        var refill = provider.Tick(Ctx("qi.zone", 5, 8, snapshot, content));
        Assert.True(refill.Ok);
        var evt = Assert.Single(refill.Value!.Events!);
        Assert.Equal("qi.zone.refilled", evt.Type);
        Assert.Equal(160, evt.Payload!["stock"]!.GetValue<double>());
        Assert.Equal(1, evt.Payload["weeksCrossed"]!.GetValue<int>());

        // Same window again: refillWeek already at toWeek -> no second event.
        var againSnapshot = SnapshotWith(null, "qi.zone") with
        {
            ProviderStates = new Dictionary<string, JsonNode?> { ["qi.zone"] = refill.Value.State },
        };
        var again = provider.Tick(Ctx("qi.zone", 5, 8, againSnapshot, content));
        Assert.Empty(again.Value!.Events!);
    }

    [Fact]
    public void QiZone_absorption_clamps_at_zero()
    {
        var state = new QiZoneState(new Dictionary<string, QiZoneRecord>
        {
            ["z1"] = new("ordinary", 30, 0),
        });
        var (next, consumed) = QiZoneProvider.ApplyQiAbsorption(state, "z1", 999, QiPresetId.Ordinary, 0);
        Assert.Equal(30, consumed);
        Assert.Equal(0, next.Zones["z1"].Stock);
        Assert.Equal(long.MaxValue, QiZoneProvider.RoundsUntilEmpty(10, 0));
        Assert.Equal(3, QiZoneProvider.RoundsUntilEmpty(10, 3));
    }

    [Fact]
    public void QiSite_register_then_prune_expired()
    {
        var provider = new QiSiteProvider();
        var state = QiSiteState.Empty();
        state = QiSiteProvider.RegisterQiSite(state, new QiSiteInstance("site-1", "extremeyin.hollow", ExpiresAtTurn: 10));
        state = QiSiteProvider.RegisterQiSite(state, new QiSiteInstance("site-2", "fire.vein"));

        var before = provider.Tick(Ctx("qi.site", 0, 9, SnapshotWith(state.ToNode(), "qi.site")));
        Assert.True(before.Ok);
        Assert.Empty(before.Value!.Events!);

        var at = provider.Tick(Ctx("qi.site", 9, 10, SnapshotWith(state.ToNode(), "qi.site")));
        var evt = Assert.Single(at.Value!.Events!);
        Assert.Equal("qi.site.expired", evt.Type);
        Assert.Equal("site-1", evt.Payload!["siteId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Content_seam_duplicate_conflict_and_failures_refuse_closed()
    {
        var content = new StubContent(new Dictionary<string, JsonNode?>());
        var refs = new[]
        {
            ZoneCooldownProvider.DefinitionRef("z1", "1"),
            ZoneCooldownProvider.DefinitionRef("z1", "2"),
        };
        var conflict = await SimulationContent.LoadPinnedContentAsync(content, refs);
        Assert.False(conflict.Ok);
        Assert.Equal("duplicate_content_ref", conflict.Refusal!.Code);
        Assert.Equal(0, content.Reads);

        var missing = await SimulationContent.LoadPinnedContentAsync(null, [ZoneCooldownProvider.DefinitionRef("z1")]);
        Assert.Equal("content_port_missing", missing.Refusal!.Code);

        var throwing = new StubContent(new Dictionary<string, JsonNode?>(), throwOnRead: true);
        var failed = await SimulationContent.LoadPinnedContentAsync(throwing, [ZoneCooldownProvider.DefinitionRef("z1")]);
        Assert.Equal("content_read_failed", failed.Refusal!.Code);
        Assert.Contains("exploded", failed.Refusal.Message);

        var invalid = await SimulationContent.LoadPinnedContentAsync(content,
            [new ContentRef("", "z1", "1")]);
        Assert.Equal("invalid_content_ref", invalid.Refusal!.Code);
    }

    [Fact]
    public async Task Store_enforces_revision_relation_and_validates_on_load()
    {
        var path = Path.Combine(_dir, "store.db");
        var kernel = new DataKernel(new DataKernelOptions { Path = path });
        _kernels.Add(kernel);
        var store = new DataKernelSimulationStore(kernel);

        var badSnapshot = new SimulationSnapshot(1, "camp-1", 0, 5, new Dictionary<string, string>(), new Dictionary<string, JsonNode?>());
        var bad = await store.CommitAsync(new SimulationCommitRequest("req-bad-rev", badSnapshot, [], 0));
        Assert.False(bad.Ok);
        Assert.Equal("invalid_request", bad.Refusal!.Code);
        Assert.Contains("expectedRevision + 1", bad.Refusal.Message);

        var good = new SimulationSnapshot(1, "camp-1", 0, 1, new Dictionary<string, string>(), new Dictionary<string, JsonNode?>());
        var committed = await store.CommitAsync(new SimulationCommitRequest("req-good", good, [], 0));
        Assert.Equal(MutationStatus.Committed, committed.Status);

        // Corrupt the stored payload directly: load must now refuse invalid_snapshot.
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE records SET data_json = '{\"schemaVersion\":99,\"campaignId\":\"other\",\"lastTurn\":-3,\"revision\":77,\"providerVersions\":[],\"providerStates\":{}}' WHERE kind = 'simulationSnapshot'";
            cmd.ExecuteNonQuery();
        }
        var loaded = await store.LoadAsync("camp-1");
        Assert.False(loaded.Ok);
        Assert.Equal("invalid_snapshot", loaded.Refusal!.Code);

        var emptyId = await store.LoadAsync("");
        Assert.Equal("invalid_request", emptyId.Refusal!.Code);
    }

    [Fact]
    public async Task Store_stale_expected_revision_refuses_with_persisted_receipt_and_store_stays_loadable()
    {
        var path = Path.Combine(_dir, "store-stale.db");
        var kernel = new DataKernel(new DataKernelOptions { Path = path });
        _kernels.Add(kernel);
        var store = new DataKernelSimulationStore(kernel);

        var rev1 = new SimulationSnapshot(1, "camp-1", 0, 1, new Dictionary<string, string>(), new Dictionary<string, JsonNode?>());
        Assert.Equal(MutationStatus.Committed,
            (await store.CommitAsync(new SimulationCommitRequest("req-first", rev1, [], 0))).Status);

        // Stale writer: explicit ExpectedRevision=0 while current is 1, snapshot
        // revision 1 == expected+1 passes the relation precheck but must lose the
        // kernel CAS — and the refusal must persist as a receipt (D2).
        var staleSnapshot = rev1 with { LastTurn = 9 };
        var stale = await store.CommitAsync(new SimulationCommitRequest("req-stale", staleSnapshot, [], 0));
        Assert.False(stale.Ok);
        Assert.Equal("stale_revision", stale.Refusal!.Code);
        Assert.NotNull(stale.Receipt);

        var stored = await store.GetRequestReceiptAsync("req-stale");
        Assert.True(stored.Ok);
        Assert.NotNull(stored.Value);
        Assert.False(stored.Value!.Accepted);

        var replayedStale = await store.CommitAsync(new SimulationCommitRequest("req-stale", staleSnapshot, [], 0));
        Assert.False(replayedStale.Ok);
        Assert.Equal("stale_revision", replayedStale.Refusal!.Code);

        var loaded = await store.LoadAsync("camp-1");
        Assert.True(loaded.Ok, $"store poisoned after stale commit: {loaded.Refusal?.Message}");
        Assert.Equal(1, loaded.Value!.Revision);
    }

    [Fact]
    public async Task Clock_adapter_reads_turn_and_refuses_missing_campaign()
    {
        var state = GameFlowState.Empty() with
        {
            Campaigns = new Dictionary<string, CampaignNode>
            {
                ["camp-1"] = new("camp-1", FusionRpg.Contracts.FsmCampaignState.Active, null, 12),
            },
        };
        var port = new GameFlowClockPort((Func<string, GameFlowState?>)(_ => state));

        var ok = await port.ReadClockAsync("camp-1");
        Assert.True(ok.Ok);
        Assert.Equal(12, ok.Value!.Turn);

        var missing = await port.ReadClockAsync("nope");
        Assert.Equal("campaign_not_found", missing.Refusal!.Code);

        var invalid = await port.ReadClockAsync("");
        Assert.Equal("invalid_request", invalid.Refusal!.Code);
    }
}
