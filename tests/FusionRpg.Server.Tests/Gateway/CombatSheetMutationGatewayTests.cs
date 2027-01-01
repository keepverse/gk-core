using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Content;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.Workspace;
using FusionRpg.Data;
using FusionRpg.Data.Kernel;
using FusionRpg.Data.Tests;
using FusionRpg.Server.Gateway;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// W11 T11.5c: canonical-sheet combat mutation consumes stored record changes
/// with expectedRevision CAS, applies atomically, and refuses stale CAS before
/// the application record is written.
/// </summary>
public class CombatSheetMutationGatewayTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-combat-sheet-" + Guid.NewGuid().ToString("N"));
    readonly DataTestStore _testStore;
    readonly RpgStore _store;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly WorldForgeContentEngine _forge = WorldForgeContentEngine.Create();
    readonly CombatResultApplicationStore _combatApply;
    readonly RewardApplicationStore _rewardApply;
    readonly CombatResultSheetMutationAdapter _sheetAdapter;
    readonly ActionGateway _gateway;
    readonly CharacterAttributeRules _rules;
    readonly long _playerId;

    static string TuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");

    public CombatSheetMutationGatewayTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        _playerId = _store.GetCurrentPlayerId();
        _rules = CharacterAttributeRulesLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-attributes.v1.json")));
        CharacterAttributeRulesHub.Configure(_rules);
        var catalog = CharacterPresetLoader.Parse(
            """{"schemaVersion":1,"profileId":"keepverse","version":1,"presets":[{"presetId":"pc-test","default":true,"displayName":"Fighter","kind":"pc","speciesId":null,"startingLevel":1,"startingXp":0,"attributeAllocation":{},"startingEquipment":[],"startingActions":[]}]}""",
            _rules);
        CharacterPresetHub.Configure(catalog);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _combatApply = new CombatResultApplicationStore(_flow, _kernel);
        _rewardApply = new RewardApplicationStore(_flow, _kernel);
        _sheetAdapter = new CombatResultSheetMutationAdapter(_kernel, _store, _flow);
        _gateway = new ActionGateway(_flow, _forge, _combatApply, _rewardApply, combatSheetMutation: _sheetAdapter);
        _flow.ApplyCommands(new GameFlowCommand[]
        {
            new GameFlowCommand.CreateCampaign("camp-1"),
            new GameFlowCommand.ActivateCampaign("camp-1"),
            new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
        }, new GameFlowCommitOptions { RequestId = "setup" });
    }

    public void Dispose()
    {
        _kernel.Dispose();
        _testStore.Dispose();
        CharacterAttributeRulesHub.ResetForTests();
        CharacterPresetHub.ResetForTests();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
        catch (UnauthorizedAccessException ex) { Console.Error.WriteLine("temp cleanup failed: " + ex.Message); }
    }

    string CreateActor(string name, string requestId)
    {
        var preset = new ResolvedCharacterPreset(
            name, 1, Array.Empty<ContentRef>(), "sha256:c",
            Array.Empty<AutoFilledField>(),
            new ContentRef("characterPreset", "characterPreset:test", "1", "sha256:p"),
            null, null, null);
        var service = new CharacterGatewayService(_store, _flow, _playerId);
        var result = service.CreateCharacterAsync(preset, new OperationContext(requestId, OperationSource.Tool)).GetAwaiter().GetResult();
        Assert.True(result.Ok, result.Refusal?.Message);
        return result.Value!.CharacterId;
    }

    void AttachActor(string actorId, string requestId)
    {
        var result = _flow.ApplyCommand(new GameFlowCommand.AttachCharacterToSession("sess-1", actorId),
            new GameFlowCommitOptions { RequestId = requestId });
        Assert.IsType<GameFlowCommitResult.Committed>(result);
    }

    void SeedEncounter(string encounterId, string requestId)
    {
        var result = _flow.ApplyCommand(
            new GameFlowCommand.RequestEncounter(
                encounterId, "camp-1", EncounterSourceKind.ChatSession,
                ChatSessionId: "sess-1", SourceRef: "sess-1",
                SpecDigest: "sha256:" + new string('1', 64)),
            new GameFlowCommitOptions { RequestId = requestId });
        Assert.IsType<GameFlowCommitResult.Committed>(result);
    }

    static ActionGatewayContext Ctx(string requestId, string encounterId) =>
        new(requestId, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1", EncounterId: encounterId);

    [Fact]
    public async Task Apply_combat_result_mutates_canonical_sheet_with_cas_and_replays()
    {
        var actorId = CreateActor("Combat Hero", "create-hero");
        AttachActor(actorId, "attach-hero");
        var before = _store.GetUniqueActorAttributes(actorId)!;
        SeedEncounter("enc-sheet-1", "seed-1");
        var request = new CombatResultApplyRequest(
            "enc-sheet-1", "camp-1", "ended", "sha256:" + new string('1', 64),
            new[] { new CombatantResultChange(actorId, before.Revision, new List<JsonObject>
            {
                new() { ["path"] = "/hp/current", ["value"] = 5 },
                new() { ["path"] = "/conditions", ["value"] = new JsonArray() },
            }) }, ResultRef: "res-1");
        var proposal = new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
        {
            ProposalId = "p-sheet-1", Payload = request, Source = OperationSource.GmMachine,
        };
        var first = await _gateway.ExecuteAsync(proposal, Ctx("gw-sheet-1", "enc-sheet-1"));
        Assert.True(first.Ok, first.Refusal?.Message);
        Assert.Equal(MutationStatus.Committed, first.Status);
        var after = _store.GetUniqueActorAttributes(actorId)!;
        Assert.Equal(5, after.HpCurrent);
        Assert.Equal(before.Revision + 1, after.Revision);
        Assert.NotNull(_kernel.GetRecord(CombatResultSheetMutationAdapter.MarkerKind, "enc-sheet-1"));
        var history = _store.ListUniqueActorAttributeHistory(actorId);
        Assert.Contains(history, row => row.Revision == before.Revision);
        Assert.Equal(after.Revision, history[^1].Revision);
        Assert.Equal("gw-sheet-1", history[^1].RequestId);
        var charService = new CharacterGatewayService(_store, _flow, _playerId);
        var historyView = await charService.ReadHistoryAsync(
            new CharacterSheetHistoryQuery(actorId), new OperationContext("hist-read", OperationSource.Tool));
        Assert.True(historyView.Ok, historyView.Refusal?.Message);
        Assert.Equal(after.Revision, historyView.Value!.Entries[^1].Revision);
        Assert.Equal("gw-sheet-1", historyView.Value.Entries[^1].RequestId);

        var replay = await _gateway.ExecuteAsync(proposal, Ctx("gw-sheet-1", "enc-sheet-1"));
        Assert.True(replay.Ok, replay.Refusal?.Message);
        Assert.Equal(MutationStatus.Replayed, replay.Status);
        Assert.Equal(after.Revision, _store.GetUniqueActorAttributes(actorId)!.Revision);

    }

    [Fact]
    public async Task Stale_expected_revision_refuses_before_application_or_sheet_write()
    {
        var actorId = CreateActor("Stale Hero", "create-stale");
        AttachActor(actorId, "attach-stale");
        var before = _store.GetUniqueActorAttributes(actorId)!;
        var mutation = _store.ApplyUniqueActorSheetChanges(actorId,
            new JsonArray(new JsonObject { ["path"] = "/hp/current", ["value"] = 5 }),
            before.Revision, _rules);
        Assert.True(mutation.Accepted, mutation.Message);
        SeedEncounter("enc-sheet-stale", "seed-stale");
        var staleReq = new CombatResultApplyRequest(
            "enc-sheet-stale", "camp-1", "ended", "sha256:" + new string('1', 64),
            new[] { new CombatantResultChange(actorId, before.Revision, new List<JsonObject>
            {
                new() { ["path"] = "/hp/current", ["value"] = 1 },
            }) });
        var stale = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            { ProposalId = "p-sheet-stale", Payload = staleReq, Source = OperationSource.GmMachine },
            Ctx("gw-sheet-stale", "enc-sheet-stale"));
        Assert.False(stale.Ok);
        Assert.Equal("stale_revision", stale.Refusal!.Code);
        Assert.Null(_kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-sheet-stale"));
        Assert.Null(_kernel.GetRecord(CombatResultSheetMutationAdapter.MarkerKind, "enc-sheet-stale"));
        Assert.Equal(5, _store.GetUniqueActorAttributes(actorId)!.HpCurrent);
    }

    [Fact]
    public async Task Nonempty_conditions_refuses_before_application_record()
    {
        var actorId = CreateActor("Cond Hero", "create-cond");
        AttachActor(actorId, "attach-cond");
        var before = _store.GetUniqueActorAttributes(actorId)!;
        SeedEncounter("enc-sheet-cond", "seed-cond");
        var condReq = new CombatResultApplyRequest(
            "enc-sheet-cond", "camp-1", "ended", "sha256:" + new string('1', 64),
            new[] { new CombatantResultChange(actorId, before.Revision, new List<JsonObject>
            {
                new() { ["path"] = "/conditions", ["value"] = new JsonArray("hurt") },
            }) });
        var cond = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            { ProposalId = "p-sheet-cond", Payload = condReq, Source = OperationSource.GmMachine },
            Ctx("gw-sheet-cond", "enc-sheet-cond"));
        Assert.False(cond.Ok);
        Assert.Equal("unsupported_sheet_change", cond.Refusal!.Code);
        Assert.Null(_kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-sheet-cond"));
        Assert.Equal(before.Revision, _store.GetUniqueActorAttributes(actorId)!.Revision);
    }
    [Fact]
    public async Task Out_of_scope_combatant_refuses_before_application_record()
    {
        var actorId = CreateActor("Outsider Hero", "create-outsider");
        var before = _store.GetUniqueActorAttributes(actorId)!;
        SeedEncounter("enc-sheet-outsider", "seed-outsider");
        var req = new CombatResultApplyRequest(
            "enc-sheet-outsider", "camp-1", "ended", "sha256:" + new string('1', 64),
            new[] { new CombatantResultChange(actorId, before.Revision, new List<JsonObject>
            {
                new() { ["path"] = "/hp/current", ["value"] = 2 },
            }) });
        var refused = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            { ProposalId = "p-outsider", Payload = req, Source = OperationSource.GmMachine },
            Ctx("gw-outsider", "enc-sheet-outsider"));
        Assert.False(refused.Ok);
        Assert.Equal("scope_mismatch", refused.Refusal!.Code);
        Assert.Null(_kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-sheet-outsider"));
        Assert.Null(_kernel.GetRecord(CombatResultSheetMutationAdapter.MarkerKind, "enc-sheet-outsider"));
        Assert.Equal(before.HpCurrent, _store.GetUniqueActorAttributes(actorId)!.HpCurrent);
        Assert.Equal(before.Revision, _store.GetUniqueActorAttributes(actorId)!.Revision);
    }
}
