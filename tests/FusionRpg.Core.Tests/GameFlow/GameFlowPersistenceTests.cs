using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data.Kernel;
using Xunit;

namespace FusionRpg.Core.Tests.GameFlow;

/// <summary>
/// Persistence parity with blueprint `game-flow-engine/test/persistence.test.ts`:
/// the host applies commands in memory and writes changed records + outbox
/// events in one kernel transaction with idempotency and CAS revisions.
/// Runs on a real W2 DataKernel temp file.
/// </summary>
public class GameFlowPersistenceTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-gameflow-test-" + Guid.NewGuid().ToString("N"));
    readonly DataKernel _kernel;
    readonly GameFlowStore _store;

    public GameFlowPersistenceTests()
    {
        Directory.CreateDirectory(_dir);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gameflow.db") });
        _store = new GameFlowStore(_kernel);
    }

    public void Dispose()
    {
        _kernel.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
    }

    static GameFlowCommitOptions Opt(string requestId) => new() { RequestId = requestId };

    [Fact]
    public void Batch_create_activate_session_commits_once_and_replays()
    {
        var batch = new GameFlowCommand[]
        {
            new GameFlowCommand.CreateCampaign("camp-1", "T"),
            new GameFlowCommand.ActivateCampaign("camp-1"),
            new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
            new GameFlowCommand.AttachCharacterToSession("sess-1", "hero-1"),
        };

        var committed = Assert.IsType<GameFlowCommitResult.Committed>(
            _store.ApplyCommands(batch, Opt("req-batch-1")));
        Assert.Equal("committed", committed.Status);
        Assert.Equal(4, committed.Events.Count);
        Assert.True(_store.GetState().Campaigns.ContainsKey("camp-1"));
        Assert.Contains("hero-1", _store.GetState().ChatSessions["sess-1"].CharacterIds);

        var replayed = Assert.IsType<GameFlowCommitResult.Committed>(
            _store.ApplyCommands(batch, Opt("req-batch-1")));
        Assert.Equal("replayed", replayed.Status);
        Assert.Empty(replayed.Events);

        // Same requestId, different batch -> conflict by name.
        var conflict = Assert.IsType<GameFlowCommitResult.Refused>(
            _store.ApplyCommands([new GameFlowCommand.CreateCampaign("camp-2")], Opt("req-batch-1")));
        Assert.Equal("idempotency_conflict", conflict.Refusal.Code);
        Assert.NotNull(conflict.Receipt);
    }

    [Fact]
    public void Refused_command_writes_nothing()
    {
        var refused = Assert.IsType<GameFlowCommitResult.Refused>(
            _store.ApplyCommand(new GameFlowCommand.ActivateCampaign("ghost"), Opt("req-ghost")));
        Assert.Equal("campaign_not_found", refused.Refusal.Code);
        Assert.Empty(_store.GetState().Campaigns);
        Assert.Null(_store.GetReceipt("req-ghost")); // reducer refusals never reach the kernel
    }

    [Fact]
    public void Clock_advances_persist_across_reopen()
    {
        Assert.IsType<GameFlowCommitResult.Committed>(_store.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
            }, Opt("req-clock-1")));

        Assert.IsType<GameFlowCommitResult.Committed>(_store.ApplyCommand(
            new GameFlowCommand.AdvanceCampaignTime("camp-1", 7), Opt("req-clock-2")));

        var reopened = new GameFlowStore(_kernel);
        Assert.Equal(7, reopened.GetState().Campaigns["camp-1"].ClockTurn);
    }

    [Fact]
    public void Outbox_events_land_with_receipt()
    {
        Assert.IsType<GameFlowCommitResult.Committed>(_store.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
            }, Opt("req-outbox-1")));

        var events = _kernel.ListOutbox(new ListOutboxOptions { Owner = GameFlowStore.Owner });
        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e.Type == "game-flow.campaign.created");
        Assert.Contains(events, e => e.Type == "game-flow.campaign.activated");
    }

    [Fact]
    public void Empty_batch_and_missing_request_id_refuse()
    {
        var empty = Assert.IsType<GameFlowCommitResult.Refused>(
            _store.ApplyCommands([], Opt("req-empty")));
        Assert.Equal("invalid_command", empty.Refusal.Code);

        var noId = Assert.IsType<GameFlowCommitResult.Refused>(
            _store.ApplyCommand(new GameFlowCommand.CreateCampaign("c1"), new GameFlowCommitOptions { RequestId = "" }));
        Assert.Equal("invalid_request", noId.Refusal.Code);
    }
}
