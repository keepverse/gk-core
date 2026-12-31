using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using Xunit;

namespace FusionRpg.Core.Tests.Contracts;

/// <summary>
/// Parity shapes for the ADR-0065 wave-1 contract port. Assertions mirror the
/// blueprint `rpg-contracts` test intent (boundaries/contracts suites): the
/// discriminated result shapes, receipt identity, and turn-window advance
/// contract. Minute windows from the blueprint become turn windows per the
/// D1(a) whole-turn decision — asserted here as FromTurn/ToTurn, not minutes.
/// </summary>
public class EngineContractsParityTests
{
    static ReceiptRef Receipt(string requestId = "req-1") => new(
        ReceiptId: "rcpt-1",
        RequestId: requestId,
        IntentHash: "sha256:abc",
        Profile: new RuntimeProfilePin(
            RulesetId: "d6-lite",
            ProfileVersion: "1.0.0",
            ProfileDigest: "sha256:" + new string('a', 64),
            RuntimeVersion: "1.0.0",
            ContentPins: [new ContentPackPin("d6-core", "1.0.0", "sha256:" + new string('c', 64))]));

    [Fact]
    public void Schema_version_matches_blueprint_pin()
    {
        Assert.Equal(1, EngineContractSchema.Version);
    }

    [Fact]
    public void ReadResult_factories_keep_ok_and_refusal_exclusive()
    {
        var ok = ReadResult<int>.Success(42);
        Assert.True(ok.Ok);
        Assert.Equal(42, ok.Value);
        Assert.Null(ok.Refusal);

        var refused = ReadResult<int>.Refused(new Refusal("not_found", "missing"));
        Assert.False(refused.Ok);
        Assert.Equal("not_found", refused.Refusal!.Code);
    }

    [Fact]
    public void MutationResult_committed_and_replayed_carry_receipt()
    {
        var receipt = Receipt();

        var committed = MutationResult<string>.Committed("v", receipt);
        Assert.True(committed.Ok);
        Assert.Equal(MutationStatus.Committed, committed.Status);
        Assert.Equal(receipt, committed.Receipt);

        var replayed = MutationResult<string>.Replayed("v", receipt);
        Assert.True(replayed.Ok);
        Assert.Equal(MutationStatus.Replayed, replayed.Status);
        Assert.Equal("req-1", replayed.Receipt!.RequestId);
    }

    [Fact]
    public void MutationResult_refused_keeps_stored_receipt_for_idempotency_conflict()
    {
        // D2: same requestId + different payload refuses by name and keeps the
        // original receipt visible to the caller.
        var refused = MutationResult<string>.Refused(
            new Refusal("idempotency_conflict", "requestId already recorded with a different intent"),
            Receipt());

        Assert.False(refused.Ok);
        Assert.Equal(MutationStatus.Refused, refused.Status);
        Assert.Equal("idempotency_conflict", refused.Refusal!.Code);
        Assert.Equal("rcpt-1", refused.Receipt!.ReceiptId);

        var bare = MutationResult<string>.Refused(new Refusal("invalid", "bad window"));
        Assert.Null(bare.Receipt);
    }

    [Fact]
    public void Simulation_advance_request_is_turn_windowed()
    {
        var request = new SimulationAdvanceRequest(
            RequestId: "req-9",
            CampaignId: "camp-1",
            FromTurn: 3,
            ToTurn: 5,
            ContentDigest: "sha256:" + new string('d', 64));

        Assert.Equal(3, request.FromTurn);
        Assert.Equal(5, request.ToTurn);
        Assert.True(request.ToTurn > request.FromTurn);
    }

    sealed class StubProvider : SimulationProvider
    {
        public string Id => "stub";
        public string Version => "1";
        public int Order => 10;
        public IReadOnlyList<string>? DependsOn => null;

        public ReadResult<SimulationProviderTickResult> Tick(SimulationTickContext context)
        {
            Assert.Equal("stub", context.ProviderId);
            Assert.True(context.ToTurn >= context.FromTurn);
            return ReadResult<SimulationProviderTickResult>.Success(new SimulationProviderTickResult(
                State: JsonValue.Create(7),
                Events: [new SimulationEvent("stub.ticked")]));
        }
    }

    [Fact]
    public void Simulation_provider_contract_roundtrips_through_result_shapes()
    {
        var snapshot = new SimulationSnapshot(
            SchemaVersion: 1,
            CampaignId: "camp-1",
            LastTurn: 4,
            Revision: 9,
            ProviderVersions: new Dictionary<string, string> { ["stub"] = "1" },
            ProviderStates: new Dictionary<string, JsonNode?> { ["stub"] = JsonValue.Create(7) },
            ContentDigest: "sha256:" + new string('d', 64));
        var ctx = new SimulationTickContext(
            ProviderId: "stub",
            CampaignId: "camp-1",
            FromTurn: 4,
            ToTurn: 5,
            ContentDigest: snapshot.ContentDigest!,
            Snapshot: snapshot,
            Rng: null!);

        var result = new StubProvider().Tick(ctx);

        Assert.True(result.Ok);
        Assert.Equal(7, result.Value!.State!.GetValue<int>());
        Assert.Equal("stub.ticked", result.Value.Events![0].Type);
    }

    [Fact]
    public void Simulation_snapshot_serializes_turn_based_shape()
    {
        var snapshot = new SimulationSnapshot(
            SchemaVersion: 1,
            CampaignId: "camp-1",
            LastTurn: 11,
            Revision: 3,
            ProviderVersions: new Dictionary<string, string>(),
            ProviderStates: new Dictionary<string, JsonNode?>());

        var json = JsonSerializer.Serialize(snapshot);

        Assert.Contains("\"LastTurn\":11", json);
        Assert.DoesNotContain("Minute", json);
    }

    [Theory]
    [InlineData(FsmSnapshotQueryKind.Chat)]
    [InlineData(FsmSnapshotQueryKind.Session)]
    [InlineData(FsmSnapshotQueryKind.Campaign)]
    public void Fsm_snapshot_query_factories_set_exactly_one_id(FsmSnapshotQueryKind kind)
    {
        var query = kind switch
        {
            FsmSnapshotQueryKind.Chat => FsmSnapshotQuery.ByChat("chat-1"),
            FsmSnapshotQueryKind.Session => FsmSnapshotQuery.BySession("sess-1"),
            _ => FsmSnapshotQuery.ByCampaign("camp-1"),
        };

        Assert.Equal(kind, query.By);
        var setIds = new[] { query.ChatId, query.ChatSessionId, query.CampaignId }.Count(id => id is not null);
        Assert.Equal(1, setIds);
    }

    [Fact]
    public void Fsm_snapshot_carries_blueprint_state_unions()
    {
        var snapshot = new FsmSnapshot(
            SchemaVersion: 1,
            CampaignId: "camp-1",
            CampaignState: FsmCampaignState.Active,
            ChatSessionState: FsmChatSessionState.SuspendedWhileMapActive,
            Authority: new FsmAuthorityView(FsmAuthorityKind.MapInstance, MapInstanceId: "map-1"),
            MapInstanceState: FsmMapInstanceState.RunningVcmi,
            ClockTurn: 12);

        Assert.Equal(FsmCampaignState.Active, snapshot.CampaignState);
        Assert.Equal(FsmChatSessionState.SuspendedWhileMapActive, snapshot.ChatSessionState);
        Assert.Equal(FsmMapInstanceState.RunningVcmi, snapshot.MapInstanceState);
        Assert.Equal(12, snapshot.ClockTurn);
    }

    [Fact]
    public void Result_unions_have_no_public_constructors()
    {
        // Factories are the only construction path (W1 auditor Major #3):
        // impossible states must stay unrepresentable for W3/W4 consumers.
        Assert.Empty(typeof(ReadResult<int>).GetConstructors());
        Assert.Empty(typeof(MutationResult<int>).GetConstructors());
        Assert.Empty(typeof(FsmSnapshotQuery).GetConstructors());
    }

    [Fact]
    public void Operation_context_carries_flat_scope_refs_like_blueprint()
    {
        var ctx = new OperationContext(
            RequestId: "req-5",
            Source: OperationSource.GmMachine,
            CampaignId: "camp-1",
            MapInstanceId: "map-1");

        Assert.Equal("req-5", ctx.RequestId);
        Assert.Equal("camp-1", ctx.CampaignId);
        Assert.Equal("map-1", ctx.MapInstanceId);
        Assert.Null(ctx.ChatId);
    }
}
