using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.WorldSim;
using FusionRpg.Data.Kernel;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W3 day-boundary proof on the real path: game-flow campaign clock advances
/// in whole turns → the turn window feeds the world-sim engine → provider
/// boundary events fire exactly once per crossing (day = turn gear tooth,
/// week = 7 teeth), and replaying the same advance request never re-fires.
/// Providers: `qi.zone` week refill is exercised via a stub week-boundary
/// provider with the same `[from,to)`/`(from,to]` window discipline as
/// `zone.cooldown`; the production `qi.zone` provider itself lands with W7
/// (cultivation), this proof pins the mesh mechanic it will ride on.
/// </summary>
public class DayBoundaryProofTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-dayboundary-test-" + Guid.NewGuid().ToString("N"));
    readonly List<DataKernel> _kernels = [];

    sealed class WeekRefillProvider : SimulationProvider
    {
        public string Id => "qi.zone";
        public string Version => "1";
        public int Order => 100;
        public IReadOnlyList<string>? DependsOn => null;

        public ReadResult<SimulationProviderTickResult> Tick(SimulationTickContext context)
        {
            var events = new List<SimulationEvent>();
            // Refill boundaries at turns 7, 14, 21, ... — the (from, to] window reports each once.
            for (var boundary = ((context.FromTurn / 7) + 1) * 7; boundary <= context.ToTurn; boundary += 7)
            {
                events.Add(new SimulationEvent("qi.zone.refilled", new JsonObject
                {
                    ["boundaryTurn"] = boundary,
                }));
            }
            var state = new JsonObject
            {
                ["lastTurn"] = context.ToTurn,
                ["refills"] = events.Count,
            };
            return ReadResult<SimulationProviderTickResult>.Success(new SimulationProviderTickResult(state, events));
        }
    }

    sealed class StubContent(IReadOnlyDictionary<string, JsonNode?> contents) : SimulationContentPort
    {
        public Task<ReadResult<JsonNode?>> ReadContentAsync(ContentRef contentRef) =>
            Task.FromResult(contents.TryGetValue(SimulationContent.ContentRefKey(contentRef), out var value)
                ? ReadResult<JsonNode?>.Success(value is null ? null : JsonNode.Parse(value.ToJsonString()))
                : ReadResult<JsonNode?>.Refused(new Refusal("not_found", "missing content")));

        public Task<ReadResult<IReadOnlyList<ContentPackPin>>> PackPinsAsync() =>
            Task.FromResult(ReadResult<IReadOnlyList<ContentPackPin>>.Success([]));
    }

    public DayBoundaryProofTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        foreach (var kernel in _kernels) kernel.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
    }

    (WorldSimulationEngine Engine, GameFlowStore Flow) MakePair()
    {
        var simKernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "sim.db") });
        _kernels.Add(simKernel);
        var registry = new SimulationProviderRegistry();
        registry.Register(new WeekRefillProvider());
        var engine = new WorldSimulationEngine(new WorldSimulationEngineOptions(
            new DataKernelSimulationStore(simKernel), registry));

        var flowKernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "flow.db") });
        _kernels.Add(flowKernel);
        return (engine, new GameFlowStore(flowKernel));
    }

    static GameFlowCommitOptions Opt(string requestId) => new() { RequestId = requestId };

    [Fact]
    public async Task Campaign_turns_drive_sim_windows_and_week_boundary_fires_once()
    {
        var (engine, flow) = MakePair();

        // arrange: campaign + session through the real FSM host
        Assert.IsType<GameFlowCommitResult.Committed>(flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
                new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
            }, Opt("req-setup")));

        // act: advance the campaign clock 0 -> 6 -> 8 -> 15 turns, ticking the sim per window
        var seenRefills = new List<int>();
        var windows = new[] { (0, 6), (6, 8), (8, 15) };
        for (var i = 0; i < windows.Length; i++)
        {
            var (from, to) = windows[i];
            Assert.IsType<GameFlowCommitResult.Committed>(flow.ApplyCommand(
                new GameFlowCommand.AdvanceCampaignTime("camp-1", to - from), Opt($"req-advance-{i}")));
            Assert.Equal(to, flow.GetState().Campaigns["camp-1"].ClockTurn);

            var tick = await engine.AdvanceAsync(new SimulationAdvanceRequest(
                $"sim-adv-{i}", "camp-1", from, to, "digest-1"));
            Assert.True(tick.Status == MutationStatus.Committed,
                $"window {from}->{to} refused: {tick.Refusal?.Code} {tick.Refusal?.Message}");
            foreach (var evt in tick.Value!.Events.Where(e => e.Type == "qi.zone.refilled"))
                seenRefills.Add(evt.Payload!["boundaryTurn"]!.GetValue<int>());
        }

        // Week boundaries at 7 and 14 crossed exactly once across the three windows.
        Assert.Equal(new[] { 7, 14 }, seenRefills);

        // Replaying the middle window's request must not re-fire the boundary.
        var replayed = await engine.AdvanceAsync(new SimulationAdvanceRequest("sim-adv-1", "camp-1", 6, 8, "digest-1"));
        Assert.Equal(MutationStatus.Replayed, replayed.Status);
        Assert.Empty(replayed.Value!.Events);

        // Snapshot clock agrees with the campaign clock (the mesh point value).
        var snapshot = await engine.GetSnapshotAsync("camp-1");
        Assert.Equal(15, snapshot.Value!.LastTurn);
        Assert.Equal(flow.GetState().Campaigns["camp-1"].ClockTurn, snapshot.Value.LastTurn);
    }

    [Fact]
    public async Task Zone_respawn_boundary_also_fires_once_across_contiguous_windows()
    {
        var definitionNode = new JsonObject
        {
            ["zoneId"] = "zone-a",
            ["cooldownTurns"] = 1,
            ["respawnTurns"] = 4,
        };
        var simKernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "zone.db") });
        _kernels.Add(simKernel);
        var registry = new SimulationProviderRegistry();
        registry.Register(new ZoneCooldownProvider());
        var engine = new WorldSimulationEngine(new WorldSimulationEngineOptions(
            new DataKernelSimulationStore(simKernel),
            registry)
        {
            Content = new StubContent(new Dictionary<string, JsonNode?>
            {
                [ZoneCooldownProvider.DefinitionContentKey("zone-a")] = definitionNode,
            }),
            ContentRefs = [ZoneCooldownProvider.DefinitionRef("zone-a")],
        });

        var applied = await engine.ApplyOutcomeAsync(new ZoneOutcomeCommand(
            "out-1", "camp-1", "zone-a", "cleared", 2));
        Assert.Equal(MutationStatus.Committed, applied.Status);
        // Outcome at turn 2 with cooldown 1 / respawn 4: cooldownUntil=3, respawnAt=6.

        var first = await engine.AdvanceAsync(new SimulationAdvanceRequest("adv-1", "camp-1", 0, 4, "digest-1"));
        Assert.Contains(first.Value!.Events, e => e.Type == "zone.cooldown.started");

        var second = await engine.AdvanceAsync(new SimulationAdvanceRequest("adv-2", "camp-1", 4, 9, "digest-1"));
        Assert.Contains(second.Value!.Events, e => e.Type == "zone.respawn.ready");

        var third = await engine.AdvanceAsync(new SimulationAdvanceRequest("adv-3", "camp-1", 9, 12, "digest-1"));
        Assert.DoesNotContain(third.Value!.Events, e => e.Type == "zone.respawn.ready");
        Assert.DoesNotContain(third.Value.Events, e => e.Type == "zone.cooldown.started");
    }
}
