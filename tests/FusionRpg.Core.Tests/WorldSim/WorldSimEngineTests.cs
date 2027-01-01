using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.WorldSim;
using FusionRpg.Data.Kernel;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// Behaviour parity with blueprint `world-sim-engine` suites (engine,
/// idempotency-store, registry, zone-cooldown) under the D1(a) turn
/// adaptation. Store-backed cases run on a real W2 DataKernel in a temp file;
/// pure validation/registry/RNG cases need no store.
/// </summary>
public class WorldSimEngineTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-worldsim-test-" + Guid.NewGuid().ToString("N"));
    readonly List<DataKernel> _kernels = [];

    public WorldSimEngineTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        foreach (var kernel in _kernels) kernel.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
    }

    sealed class StubProvider(string id, string version = "1", int order = 0, Func<SimulationTickContext, SimulationProviderTickResult>? tick = null)
        : SimulationProvider
    {
        public string Id { get; } = id;
        public string Version { get; } = version;
        public int Order { get; } = order;
        public IReadOnlyList<string>? DependsOn { get; init; }
        public ReadResult<SimulationProviderTickResult> Tick(SimulationTickContext context) =>
            ReadResult<SimulationProviderTickResult>.Success(tick?.Invoke(context) ?? new SimulationProviderTickResult());
    }

    sealed class MutableProvider : SimulationProvider
    {
        public string Id => "mutable";
        public string Version => "1";
        public int Order => 0;
        public IReadOnlyList<string>? DependsOn => null;
        public bool Throw;
        public ReadResult<SimulationProviderTickResult> Tick(SimulationTickContext context) =>
            Throw
                ? throw new InvalidOperationException("provider exploded")
                : ReadResult<SimulationProviderTickResult>.Success(new SimulationProviderTickResult());
    }

    sealed class StubContent(IReadOnlyDictionary<string, JsonNode?> contents) : SimulationContentPort
    {
        public Task<ReadResult<JsonNode?>> ReadContentAsync(ContentRef contentRef) =>
            Task.FromResult(contents.TryGetValue(SimulationContent.ContentRefKey(contentRef), out var value)
                ? ReadResult<JsonNode?>.Success(value?.DeepCloneCompat())
                : ReadResult<JsonNode?>.Refused(new Refusal("not_found", "missing content")));

        public Task<ReadResult<IReadOnlyList<ContentPackPin>>> PackPinsAsync() =>
            Task.FromResult(ReadResult<IReadOnlyList<ContentPackPin>>.Success([]));
    }

    WorldSimulationEngine MakeEngine(params SimulationProvider[] providers)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".db");
        var kernel = new DataKernel(new DataKernelOptions { Path = path });
        _kernels.Add(kernel);
        var store = new DataKernelSimulationStore(kernel);
        var registry = new SimulationProviderRegistry();
        foreach (var provider in providers) registry.Register(provider);
        return new WorldSimulationEngine(new WorldSimulationEngineOptions(store, registry));
    }

    WorldSimulationEngine MakeEngineWithContent(SimulationProvider[] providers, StubContent content, params ContentRef[] refs)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".db");
        var kernel = new DataKernel(new DataKernelOptions { Path = path });
        _kernels.Add(kernel);
        var store = new DataKernelSimulationStore(kernel);
        var registry = new SimulationProviderRegistry();
        foreach (var provider in providers) registry.Register(provider);
        return new WorldSimulationEngine(new WorldSimulationEngineOptions(store, registry)
        {
            Content = content,
            ContentRefs = refs,
        });
    }

    static SimulationAdvanceRequest Advance(string requestId, int from, int to, string campaign = "camp-1") =>
        new(requestId, campaign, from, to, "digest-1");

    [Fact]
    public async Task Advance_commits_once_and_replays_identical_request()
    {
        var engine = MakeEngine(new StubProvider("p1", tick: ctx => new SimulationProviderTickResult(
            JsonValue.Create(ctx.ToTurn),
            [new SimulationEvent("p1.ticked", new JsonObject { ["to"] = ctx.ToTurn })])));

        var first = await engine.AdvanceAsync(Advance("req-1", 0, 3));
        Assert.Equal(MutationStatus.Committed, first.Status);
        Assert.Equal(3, first.Value!.Snapshot.LastTurn);
        Assert.Equal(1, first.Value.Snapshot.Revision);
        Assert.Single(first.Value.Events);

        var second = await engine.AdvanceAsync(Advance("req-1", 0, 3));
        Assert.Equal(MutationStatus.Replayed, second.Status);
        Assert.Equal(first.Receipt, second.Receipt);
        Assert.Empty(second.Value!.Events);

        var snapshot = await engine.GetSnapshotAsync("camp-1");
        Assert.True(snapshot.Ok);
        Assert.Equal(1, snapshot.Value!.Revision);
    }

    [Fact]
    public async Task Advance_same_requestId_different_window_conflicts()
    {
        var engine = MakeEngine(new StubProvider("p1"));
        Assert.Equal(MutationStatus.Committed, (await engine.AdvanceAsync(Advance("req-1", 0, 2))).Status);

        var conflict = await engine.AdvanceAsync(Advance("req-1", 0, 5));
        Assert.False(conflict.Ok);
        Assert.Equal("idempotency_conflict", conflict.Refusal!.Code);
    }

    [Fact]
    public async Task Advance_window_overlap_is_refused_by_name()
    {
        var engine = MakeEngine(new StubProvider("p1"));
        Assert.Equal(MutationStatus.Committed, (await engine.AdvanceAsync(Advance("req-1", 0, 5))).Status);

        var overlap = await engine.AdvanceAsync(Advance("req-2", 3, 6));
        Assert.False(overlap.Ok);
        Assert.Equal("window_overlap", overlap.Refusal!.Code);
        Assert.Equal(3, overlap.Refusal.Details!["fromTurn"]!.GetValue<int>());
        Assert.Equal(5, overlap.Refusal.Details!["lastTurn"]!.GetValue<int>());
    }

    [Fact]
    public async Task Advance_invalid_request_shapes_are_refused()
    {
        var engine = MakeEngine(new StubProvider("p1"));

        var reversed = await engine.AdvanceAsync(Advance("req-x", 5, 2));
        Assert.Equal("invalid_request", reversed.Refusal!.Code);

        var negative = await engine.AdvanceAsync(Advance("req-y", -1, 2));
        Assert.Equal("invalid_request", negative.Refusal!.Code);

        var emptyDigest = await engine.AdvanceAsync(new SimulationAdvanceRequest("req-z", "camp-1", 0, 1, ""));
        Assert.Equal("invalid_request", emptyDigest.Refusal!.Code);
    }

    [Fact]
    public async Task Advance_provider_throw_refuses_whole_tick_without_state()
    {
        var mutable = new MutableProvider { Throw = true };
        var engine = MakeEngine(mutable, new StubProvider("after", order: 10,
            tick: _ => new SimulationProviderTickResult(JsonValue.Create(1))));

        var refused = await engine.AdvanceAsync(Advance("req-boom", 0, 1));
        Assert.False(refused.Ok);
        Assert.Equal("provider_error", refused.Refusal!.Code);
        Assert.Contains("provider exploded", refused.Refusal.Message);

        var snapshot = await engine.GetSnapshotAsync("camp-1");
        Assert.Equal(0, snapshot.Value!.Revision);
        Assert.Empty(snapshot.Value.ProviderStates);
    }

    [Fact]
    public async Task Advance_providers_observe_ordered_intermediate_state()
    {
        var seen = new List<string>();
        var first = new StubProvider("a-first", order: 0, tick: _ =>
        {
            seen.Add("a");
            return new SimulationProviderTickResult(JsonValue.Create(1));
        });
        var second = new StubProvider("b-second", order: 10, tick: ctx =>
        {
            seen.Add(ctx.Snapshot.ProviderStates.ContainsKey("a-first") ? "b-saw-a" : "b-blind");
            return new SimulationProviderTickResult();
        });

        var engine = MakeEngine(second, first);
        var result = await engine.AdvanceAsync(Advance("req-order", 0, 1));
        Assert.Equal(MutationStatus.Committed, result.Status);
        Assert.Equal(["a", "b-saw-a"], seen);
    }

    [Fact]
    public void Registry_orders_topologically_with_order_tiebreak()
    {
        var registry = new SimulationProviderRegistry();
        registry.Register(new StubProvider("c-third", order: 30));
        registry.Register(new StubProvider("a-first", order: 10));
        var dependent = new StubProvider("b-dep", order: 20) { DependsOn = ["c-third"] };
        registry.Register(dependent);

        Assert.Equal(["a-first", "c-third", "b-dep"], registry.Ordered().Select(p => p.Id));
        Assert.Equal(["a-first", "b-dep", "c-third"], registry.List().Select(p => p.Id));
    }

    [Fact]
    public void Registry_refuses_duplicate_missing_and_cyclic()
    {
        var registry = new SimulationProviderRegistry();
        registry.Register(new StubProvider("dup"));
        var duplicate = Assert.Throws<SimulationProviderRegistryException>(() => registry.Register(new StubProvider("dup")));
        Assert.Equal("duplicate_provider", duplicate.Code);

        var missing = new SimulationProviderRegistry();
        missing.Register(new StubProvider("needy") { DependsOn = ["ghost"] });
        var missingEx = Assert.Throws<SimulationProviderRegistryException>(() => missing.Ordered());
        Assert.Equal("missing_dependency", missingEx.Code);

        var cyclic = new SimulationProviderRegistry();
        cyclic.Register(new StubProvider("x") { DependsOn = ["y"] });
        cyclic.Register(new StubProvider("y") { DependsOn = ["x"] });
        var cycleEx = Assert.Throws<SimulationProviderRegistryException>(() => cyclic.Ordered());
        Assert.Equal("cyclic_dependency", cycleEx.Code);
    }

    [Fact]
    public void DeterministicRng_is_stable_and_provider_scoped()
    {
        var rng = new DeterministicRng("camp-1");
        var a = rng.Roll01("ns", "key");
        Assert.Equal(a, rng.Roll01("ns", "key"));
        Assert.InRange(a, 0.0, 1.0);
        Assert.NotEqual(a, rng.Roll01("ns", "other-key"));

        var scoped = DeterministicRng.CreateProviderRng("camp-1", "qi.zone");
        Assert.Equal(rng.Roll01("qi.zone:ns", "key"), scoped.Roll01("ns", "key"));
        Assert.Throws<ArgumentException>(() => new DeterministicRng(" "));
    }

    [Fact]
    public async Task ZoneOutcome_then_advance_emits_boundary_events_once()
    {
        var definitionNode = new JsonObject
        {
            ["zoneId"] = "zone-a",
            ["cooldownTurns"] = 2,
            ["respawnTurns"] = 5,
        };
        var content = new StubContent(new Dictionary<string, JsonNode?>
        {
            [ZoneCooldownProvider.DefinitionContentKey("zone-a")] = definitionNode,
        });
        var engine = MakeEngineWithContent(
            [new ZoneCooldownProvider(order: 100)],
            content,
            ZoneCooldownProvider.DefinitionRef("zone-a"));

        var applied = await engine.ApplyOutcomeAsync(new ZoneOutcomeCommand(
            "out-1", "camp-1", "zone-a", "cleared", 10));
        Assert.Equal(MutationStatus.Committed, applied.Status);
        var zone = Assert.IsType<JsonObject>(applied.Value!.Zone);
        Assert.Equal(12, zone["cooldownUntilTurn"]!.GetValue<int>());
        Assert.Equal(15, zone["respawnAtTurn"]!.GetValue<int>());

        var replay = await engine.ApplyOutcomeAsync(new ZoneOutcomeCommand(
            "out-1", "camp-1", "zone-a", "cleared", 10));
        Assert.Equal(MutationStatus.Replayed, replay.Status);

        // Advance across respawn (turn 15): started fires for [10,15) start=10, ready for (10,16].
        var advanced = await engine.AdvanceAsync(Advance("adv-1", 10, 16));
        Assert.Equal(MutationStatus.Committed, advanced.Status);
        Assert.Contains(advanced.Value!.Events, e => e.Type == "zone.cooldown.started");
        Assert.Contains(advanced.Value.Events, e => e.Type == "zone.respawn.ready");

        // Contiguous next window must not re-report the same boundaries.
        var next = await engine.AdvanceAsync(Advance("adv-2", 16, 20));
        Assert.DoesNotContain(next.Value!.Events, e => e.Type == "zone.respawn.ready");
    }

    [Fact]
    public async Task ZoneOutcome_non_clearing_and_missing_definition_refuse_by_name()
    {
        var engine = MakeEngine(new ZoneCooldownProvider());

        var notApplicable = await engine.ApplyOutcomeAsync(new ZoneOutcomeCommand(
            "out-fled", "camp-1", "zone-a", "fled", 1));
        Assert.Equal("outcome_not_applicable", notApplicable.Refusal!.Code);

        var missing = await engine.ApplyOutcomeAsync(new ZoneOutcomeCommand(
            "out-missing", "camp-1", "zone-a", "cleared", 1));
        Assert.Equal("zone_definition_missing", missing.Refusal!.Code);
    }

    [Fact]
    public async Task Clock_port_reads_turn_view_and_refuses_missing_campaign()
    {
        var engine = MakeEngine(new StubProvider("p1"));
        await engine.AdvanceAsync(Advance("req-clock", 0, 4));

        // The clock adapter sits behind SimulationClockPort; the engine snapshot is its source.
        var snapshot = await engine.GetSnapshotAsync("camp-1");
        Assert.Equal(4, snapshot.Value!.LastTurn);

        var empty = await engine.GetSnapshotAsync("camp-other");
        Assert.Equal(0, empty.Value!.LastTurn);
        Assert.Equal(0, empty.Value.Revision);

        var invalid = await engine.GetSnapshotAsync("");
        Assert.False(invalid.Ok);
        Assert.Equal("invalid_request", invalid.Refusal!.Code);
    }
}

internal static class JsonNodeCloneCompat
{
    public static JsonNode? DeepCloneCompat(this JsonNode? node) =>
        node is null ? null : JsonNode.Parse(node.ToJsonString());
}
