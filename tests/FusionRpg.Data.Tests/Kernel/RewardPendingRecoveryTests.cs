using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.Workspace;
using FusionRpg.Data;
using FusionRpg.Data.Kernel;
using Xunit;

namespace FusionRpg.Data.Tests.Kernel;

public class RewardPendingRecoveryTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-reward-recovery-" + Guid.NewGuid().ToString("N"));
    readonly DataTestStore _testStore;
    readonly RpgStore _store;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly CharacterCarriedInventoryStore _inventory;
    readonly RewardApplicationStore _rewardApply;
    readonly RewardSheetMutationAdapter _rewardSheet;

    static string TuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");

    public RewardPendingRecoveryTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        CharacterAttributeRulesHub.Configure(CharacterAttributeRulesLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-attributes.v1.json"))));
        CharacterXpTuningHub.Configure(CharacterXpTuningLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-xp.v1.json"))));
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "kernel.db") });
        _flow = new GameFlowStore(_kernel);
        _inventory = new CharacterCarriedInventoryStore(_kernel);
        _rewardApply = new RewardApplicationStore(_flow, _kernel);
        _rewardSheet = new RewardSheetMutationAdapter(_kernel, _store, _flow, _inventory);
    }

    public void Dispose()
    {
        _kernel.Dispose();
        _testStore.Dispose();
        CharacterAttributeRulesHub.ResetForTests();
        CharacterXpTuningHub.ResetForTests();
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public async Task Xp_refusal_after_pending_prepare_compensates_inventory_flags_and_marker()
    {
        var actor = _store.CreateUniqueActor(_store.GetCurrentPlayerId(), "plant", 1).InstanceId;
        _flow.ApplyCommands(new GameFlowCommand[]
        {
            new GameFlowCommand.CreateCampaign("camp-rec"),
            new GameFlowCommand.ActivateCampaign("camp-rec"),
            new GameFlowCommand.CreateChatSession("sess-rec", "camp-rec", new ChatRef("chat-rec")),
            new GameFlowCommand.AttachCharacterToSession("sess-rec", actor),
            new GameFlowCommand.RequestEncounter(
                "enc-rec", "camp-rec", EncounterSourceKind.ChatSession,
                ChatSessionId: "sess-rec", SourceRef: "sess-rec",
                SpecDigest: "sha256:" + new string('2', 64)),
            new GameFlowCommand.EndEncounter("enc-rec"),
        }, new GameFlowCommitOptions { RequestId = "recovery-setup" });
        var ctx = new OperationContext("recovery-apply", OperationSource.Tool,
            ChatId: "chat-rec", ChatSessionId: "sess-rec", CampaignId: "camp-rec", EncounterId: "enc-rec");
        var resolution = new RewardResolution("victory",
            new[]
            {
                new RewardGrant("xp", "party", Amount: 20),
                new RewardGrant("item", "party", ItemRef: new ContentRef("item", "sword", "1", "sha256:s"), Quantity: 2),
                new RewardGrant("flag", "campaign", Key: "recovered", Value: JsonValue.Create(true)),
            }, Array.Empty<RollRecord>(), "sha256:recovery", Array.Empty<AutoFilledField>());
        var request = new RewardApplyRequest("enc-rec", "victory", resolution);
        var applied = await _rewardApply.ApplyRewardsAsync(request, ctx);
        Assert.True(applied.Ok, applied.Refusal?.Message);

        // Simulate concurrent retirement between prepare commit and XP application.
        _rewardSheet.AfterPendingCommitForTests = _ =>
            Assert.True(_store.TryRetireUniqueActor(actor).Ok);
        var resumed = await _rewardSheet.ApplyStoredAsync("enc-rec", "sha256:recovery", ctx);
        Assert.False(resumed.Ok);
        Assert.Equal("phase.retired", resumed.Refusal!.Code);

        // Prepare effects are compensated: no marker, no inventory, no flag, no XP.
        Assert.Null(_kernel.GetRecord(RewardSheetMutationAdapter.MarkerKind, "enc-rec:sha256:recovery"));
        Assert.Empty(_inventory.ReadStacks(actor)!);
        Assert.Equal(0, _store.GetUniqueActor(actor)!.Xp);
        var scope = RewardSheetMutationAdapter.ScopeKeyOf("camp-rec", "sess-rec", "enc-rec");
        Assert.Null(_rewardSheet.ReadFlag(scope, "campaign", "camp-rec", "recovered"));

        // Retry refuses cleanly at preflight with no further writes.
        var retry = await _rewardSheet.ApplyStoredAsync("enc-rec", "sha256:recovery", ctx);
        Assert.False(retry.Ok);
        Assert.Equal("phase.retired", retry.Refusal!.Code);
        Assert.Empty(_inventory.ReadStacks(actor)!);
        Assert.Equal(0, _store.GetUniqueActor(actor)!.Xp);
    }
}
