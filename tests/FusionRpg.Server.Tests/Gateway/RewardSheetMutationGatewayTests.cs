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
/// W11 T11.5c: reward application grants apply XP on the canonical actor and
/// currency/items to canonical carried inventory; replay is idempotent and a
/// preflight refusal writes no application record or grant.
/// </summary>
public class RewardSheetMutationGatewayTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-reward-sheet-" + Guid.NewGuid().ToString("N"));
    readonly DataTestStore _testStore;
    readonly RpgStore _store;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly WorldForgeContentEngine _forge = WorldForgeContentEngine.Create();
    readonly CombatResultApplicationStore _combatApply;
    readonly RewardApplicationStore _rewardApply;
    readonly CombatResultSheetMutationAdapter _combatSheet;
    readonly CharacterCarriedInventoryStore _inventory;
    readonly RewardSheetMutationAdapter _rewardSheet;
    readonly ActionGateway _gateway;
    readonly CharacterAttributeRules _rules;
    readonly long _playerId;

    static string TuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");

    public RewardSheetMutationGatewayTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        _playerId = _store.GetCurrentPlayerId();
        _rules = CharacterAttributeRulesLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-attributes.v1.json")));
        CharacterAttributeRulesHub.Configure(_rules);
        CharacterXpTuningHub.Configure(CharacterXpTuningLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-xp.v1.json"))));
        var catalog = CharacterPresetLoader.Parse(
            """{"schemaVersion":1,"profileId":"keepverse","version":1,"presets":[{"presetId":"pc-test","default":true,"displayName":"Fighter","kind":"pc","speciesId":null,"startingLevel":1,"startingXp":0,"attributeAllocation":{},"startingEquipment":[],"startingActions":[]}]}""",
            _rules);
        CharacterPresetHub.Configure(catalog);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _combatApply = new CombatResultApplicationStore(_flow, _kernel);
        _rewardApply = new RewardApplicationStore(_flow, _kernel);
        _combatSheet = new CombatResultSheetMutationAdapter(_kernel, _store, _flow);
        _inventory = new CharacterCarriedInventoryStore(_kernel);
        _rewardSheet = new RewardSheetMutationAdapter(_kernel, _store, _flow, _inventory);
        _gateway = new ActionGateway(_flow, _forge, _combatApply, _rewardApply,
            combatSheetMutation: _combatSheet, rewardSheetMutation: _rewardSheet);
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
        CharacterXpTuningHub.ResetForTests();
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

    void AttachPartyAndEncounter(string a, string b, string encounterId, string requestId)
    {
        _flow.ApplyCommands(new GameFlowCommand[]
        {
            new GameFlowCommand.AttachCharacterToSession("sess-1", a),
            new GameFlowCommand.AttachCharacterToSession("sess-1", b),
            new GameFlowCommand.CreateParty("party-1", "camp-1", "sess-1", a),
            new GameFlowCommand.InviteMember("party-1", b),
            new GameFlowCommand.RequestEncounter(
                encounterId, "camp-1", EncounterSourceKind.ChatSession,
                ChatSessionId: "sess-1", SourceRef: "sess-1",
                SpecDigest: "sha256:" + new string('1', 64)),
        }, new GameFlowCommitOptions { RequestId = requestId });
    }

    void AttachEncounterOnly(string a, string b, string encounterId, string requestId)
    {
        _flow.ApplyCommands(new GameFlowCommand[]
        {
            new GameFlowCommand.AttachCharacterToSession("sess-1", a),
            new GameFlowCommand.AttachCharacterToSession("sess-1", b),
            new GameFlowCommand.RequestEncounter(
                encounterId, "camp-1", EncounterSourceKind.ChatSession,
                ChatSessionId: "sess-1", SourceRef: "sess-1",
                SpecDigest: "sha256:" + new string('1', 64)),
        }, new GameFlowCommitOptions { RequestId = requestId });
    }

    async Task EndEncounterAsync(string encounterId, string requestId, params string[] ids)
    {
        var req = new CombatResultApplyRequest(
            encounterId, "camp-1", "ended", "sha256:" + new string('1', 64),
            ids.Select(id => new CombatantResultChange(id, _store.GetUniqueActorAttributes(id)!.Revision, Array.Empty<JsonObject>())).ToArray());
        var ended = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            { ProposalId = requestId, Payload = req, Source = OperationSource.GmMachine },
            Ctx(requestId, encounterId));
        Assert.True(ended.Ok, ended.Refusal?.Message);
    }

    static string NameOf(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    static double NumOf(JsonNode? node)
    {
        if (node is not JsonValue v) return 0;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return 0;
    }

    static ActionGatewayContext Ctx(string requestId, string encounterId) =>
        new(requestId, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1", EncounterId: encounterId);

    [Fact]
    public async Task Apply_rewards_mutates_xp_inventory_and_replays_idempotently()
    {
        var a = CreateActor("Reward Hero", "create-a");
        var b = CreateActor("Reward Ally", "create-b");
        AttachPartyAndEncounter(a, b, "enc-rew-1", "setup-party");
        var endReq = new CombatResultApplyRequest(
            "enc-rew-1", "camp-1", "ended", "sha256:" + new string('1', 64),
            new[]
            {
                new CombatantResultChange(a, _store.GetUniqueActorAttributes(a)!.Revision, Array.Empty<JsonObject>()),
                new CombatantResultChange(b, _store.GetUniqueActorAttributes(b)!.Revision, Array.Empty<JsonObject>()),
            });
        var ended = await _gateway.ExecuteAsync(
            new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
            { ProposalId = "end-1", Payload = endReq, Source = OperationSource.GmMachine },
            Ctx("gw-end-1", "enc-rew-1"));
        Assert.True(ended.Ok, ended.Refusal?.Message);

        var grantRefs = new[]
        {
            new RewardGrant("xp", "party", Amount: 25),
            new RewardGrant("currency", "party", Amount: 7, CurrencyRef: new ContentRef("currency", "gold", "1", "sha256:curr")),
            new RewardGrant("item", "party", ItemRef: new ContentRef("item", "sword", "1", "sha256:item"), Quantity: 2),
            new RewardGrant("flag", "campaign", Key: "won", Value: JsonValue.Create(true)),
        };
        var resolution = new RewardResolution("victory", grantRefs, Array.Empty<RollRecord>(), "sha256:rew", Array.Empty<AutoFilledField>());
        var rewardReq = new RewardApplyRequest("enc-rew-1", "victory", resolution);
        var proposal = new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
        { ProposalId = "rew-1", Payload = rewardReq, Source = OperationSource.GmMachine };
        var applied = await _gateway.ExecuteAsync(proposal, Ctx("gw-rew-1", "enc-rew-1"));
        Assert.True(applied.Ok, applied.Refusal?.Message);
        Assert.Equal(MutationStatus.Committed, applied.Status);
        foreach (var id in new[] { a, b })
        {
            var actor = _store.GetUniqueActor(id)!;
            Assert.Equal(25, actor.Xp);
            var stacks = _inventory.ReadStacks(id)!;
            Assert.Equal(2, stacks.Count);
            Assert.Contains(stacks.OfType<JsonObject>(), s => NameOf(s["name"]) == "gold" && NumOf(s["quantity"]) == 7);
            Assert.Contains(stacks.OfType<JsonObject>(), s => NameOf(s["name"]) == "sword" && NumOf(s["quantity"]) == 2);
        }
        Assert.NotNull(_kernel.GetRecord(RewardSheetMutationAdapter.MarkerKind, "enc-rew-1:sha256:rew"));
        var gatewayService = new CharacterGatewayService(_store, _flow, _playerId, inventory: _inventory);
        var invView = gatewayService.ReadInventoryAsync(
            new CharacterProjectionQuery(a), new OperationContext("inv-read", OperationSource.Tool)).GetAwaiter().GetResult();
        Assert.True(invView.Ok, invView.Refusal?.Message);
        Assert.Contains(invView.Value!.Items, i => i.Name == "sword" && i.Quantity == 2 && i.ItemRef?.Id == "sword");
        var scopeKey = RewardSheetMutationAdapter.ScopeKeyOf("camp-1", "sess-1", "enc-rew-1");
        Assert.Equal(true, _rewardSheet.ReadFlag(scopeKey, "campaign", "camp-1", "won")!.GetValue<bool>());
        Assert.Null(_rewardSheet.ReadFlag(RewardSheetMutationAdapter.ScopeKeyOf("camp-other", "sess-other", "enc-other"), "campaign", "camp-1", "won"));
        var proj = _inventory.ReadProjection(a);
        Assert.Contains(proj["stacks"] is JsonArray ps ? ps.OfType<JsonObject>() : Enumerable.Empty<JsonObject>(),
            st => st["itemRef"] is JsonObject rf && rf["id"]!.GetValue<string>() == "gold");

        var replay = await _gateway.ExecuteAsync(proposal, Ctx("gw-rew-1", "enc-rew-1"));
        Assert.True(replay.Ok, replay.Refusal?.Message);
        Assert.Equal(MutationStatus.Replayed, replay.Status);
        foreach (var id in new[] { a, b })
        {
            Assert.Equal(25, _store.GetUniqueActor(id)!.Xp);
            Assert.Equal(2, _inventory.ReadStacks(id)!.Count);
        }
    }

    [Fact]
    public async Task Reward_preflight_refusal_writes_no_application_or_grant()
    {
        var a = CreateActor("Reward Hero 2", "create-a2");
        var b = CreateActor("Reward Ally 2", "create-b2");
        AttachPartyAndEncounter(a, b, "enc-rew-bad", "setup-party-2");
        var resolution = new RewardResolution("victory",
            new[]
            {
                new RewardGrant("xp", "character", Amount: 10, TargetId: "ghost"),
                new RewardGrant("item", "party", ItemRef: new ContentRef("item", "sword", "1", "sha256:item"), Quantity: 1),
            }, Array.Empty<RollRecord>(), "sha256:rewbad", Array.Empty<AutoFilledField>());
        var bad = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-bad",
                Payload = new RewardApplyRequest("enc-rew-bad", "victory", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-bad", "enc-rew-bad"));
        Assert.False(bad.Ok);
        Assert.Equal("character_not_found", bad.Refusal!.Code);
        Assert.Null(_kernel.GetRecord(RewardApplicationStore.KindName, "enc-rew-bad:sha256:rewbad"));
        Assert.Null(_kernel.GetRecord(RewardSheetMutationAdapter.MarkerKind, "enc-rew-bad:sha256:rewbad"));
        Assert.Equal(0, _store.GetUniqueActor(a)!.Xp);
        Assert.Empty(_inventory.ReadStacks(a)!);
    }
    [Fact]
    public async Task Missing_grant_reference_refuses_before_any_xp_or_marker_write()
    {
        var a = CreateActor("Reward Hero 3", "create-a3");
        var b = CreateActor("Reward Ally 3", "create-b3");
        AttachPartyAndEncounter(a, b, "enc-rew-missing-ref", "setup-party-3");
        var resolution = new RewardResolution("victory",
            new[]
            {
                new RewardGrant("xp", "party", Amount: 10),
                new RewardGrant("currency", "party", Amount: 5, CurrencyRef: null),
            }, Array.Empty<RollRecord>(), "sha256:rewref", Array.Empty<AutoFilledField>());
        var bad = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-missing-ref",
                Payload = new RewardApplyRequest("enc-rew-missing-ref", "victory", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-missing-ref", "enc-rew-missing-ref"));
        Assert.False(bad.Ok);
        Assert.Equal("invalid_payload", bad.Refusal!.Code);
        Assert.Null(_kernel.GetRecord(RewardApplicationStore.KindName, "enc-rew-missing-ref:sha256:rewref"));
        Assert.Null(_kernel.GetRecord(RewardSheetMutationAdapter.MarkerKind, "enc-rew-missing-ref:sha256:rewref"));
        Assert.Equal(0, _store.GetUniqueActor(a)!.Xp);
        Assert.Empty(_inventory.ReadStacks(a)!);
    }

    [Fact]
    public async Task Out_of_scope_character_target_refuses_before_application_record()
    {
        var a = CreateActor("Reward Hero 4", "create-a4");
        var b = CreateActor("Reward Ally 4", "create-b4");
        AttachPartyAndEncounter(a, b, "enc-rew-outsider", "setup-party-4");
        var outsider = CreateActor("Outside Reward", "create-outsider");
        var resolution = new RewardResolution("victory",
            new[] { new RewardGrant("xp", "character", Amount: 10, TargetId: outsider) },
            Array.Empty<RollRecord>(), "sha256:rewout", Array.Empty<AutoFilledField>());
        var bad = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-outsider",
                Payload = new RewardApplyRequest("enc-rew-outsider", "victory", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-outsider", "enc-rew-outsider"));
        Assert.False(bad.Ok);
        Assert.Equal("scope_mismatch", bad.Refusal!.Code);
        Assert.Null(_kernel.GetRecord(RewardApplicationStore.KindName, "enc-rew-outsider:sha256:rewout"));
        Assert.Equal(0, _store.GetUniqueActor(outsider)!.Xp);
        Assert.Empty(_inventory.ReadStacks(outsider)!);
    }
    [Fact]
    public async Task Duplicate_flags_dedupe_conflicting_flags_refuse_without_partial_grants_and_flags_are_scoped()
    {
        var a = CreateActor("Reward Hero 5", "create-a5");
        var b = CreateActor("Reward Ally 5", "create-b5");
        AttachPartyAndEncounter(a, b, "enc-rew-flags", "setup-party-5");
        await EndEncounterAsync("enc-rew-flags", "gw-end-flags", a, b);
        var resolution = new RewardResolution("victory",
            new[]
            {
                new RewardGrant("xp", "party", Amount: 10),
                new RewardGrant("flag", "campaign", Key: "won", Value: JsonValue.Create(true)),
                new RewardGrant("flag", "campaign", Key: "won", Value: JsonValue.Create(true)),
                new RewardGrant("flag", "party", Key: "saved", Value: JsonValue.Create(1)),
                new RewardGrant("flag", "character", TargetId: a, Key: "mvp", Value: JsonValue.Create("yes")),
            }, Array.Empty<RollRecord>(), "sha256:rewdup", Array.Empty<AutoFilledField>());
        var applied = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-dup", Payload = new RewardApplyRequest("enc-rew-flags", "victory", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-flags", "enc-rew-flags"));
        Assert.True(applied.Ok, applied.Refusal?.Message);
        Assert.Equal(10, _store.GetUniqueActor(a)!.Xp);
        var scope = RewardSheetMutationAdapter.ScopeKeyOf("camp-1", "sess-1", "enc-rew-flags");
        Assert.Equal(true, _rewardSheet.ReadFlag(scope, "campaign", "camp-1", "won")!.GetValue<bool>());
        Assert.Equal(1, _rewardSheet.ReadFlag(scope, "party", "sess-1", "saved")!.GetValue<int>());
        Assert.Equal("yes", _rewardSheet.ReadFlag(scope, "character", a, "mvp")!.GetValue<string>());
        Assert.Null(_rewardSheet.ReadFlag(RewardSheetMutationAdapter.ScopeKeyOf("camp-1", "sess-1", "enc-other"), "campaign", "camp-1", "won"));
        Assert.Equal(3, _kernel.ListRecords(new ListRecordsOptions { Kind = RewardSheetMutationAdapter.FlagKind }).Count);

        // Conflicting duplicate flag + out-of-scope flag target refuse before any writes.
        var c = CreateActor("Reward Hero 6", "create-a6");
        var d = CreateActor("Reward Ally 6", "create-d6");
        AttachEncounterOnly(c, d, "enc-rew-conflict", "setup-party-6");
        var conflict = new RewardResolution("victory",
            new[]
            {
                new RewardGrant("xp", "party", Amount: 9),
                new RewardGrant("flag", "campaign", Key: "won", Value: JsonValue.Create(true)),
                new RewardGrant("flag", "campaign", Key: "won", Value: JsonValue.Create(false)),
            }, Array.Empty<RollRecord>(), "sha256:rewconflict", Array.Empty<AutoFilledField>());
        var conflictResult = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-conflict", Payload = new RewardApplyRequest("enc-rew-conflict", "victory", conflict),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-conflict", "enc-rew-conflict"));
        Assert.False(conflictResult.Ok);
        Assert.Equal("invalid_payload", conflictResult.Refusal!.Code);
        Assert.Equal(0, _store.GetUniqueActor(c)!.Xp);
        Assert.Empty(_inventory.ReadStacks(c)!);
        Assert.Null(_kernel.GetRecord(RewardSheetMutationAdapter.MarkerKind, "enc-rew-conflict:sha256:rewconflict"));

        var outsider = CreateActor("Flag Outsider", "create-outsider-flag");
        var outScope = new RewardResolution("victory",
            new[]
            {
                new RewardGrant("flag", "character", TargetId: outsider, Key: "x", Value: JsonValue.Create(1)),
            }, Array.Empty<RollRecord>(), "sha256:rewflagscope", Array.Empty<AutoFilledField>());
        var outScopeResult = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-flagscope", Payload = new RewardApplyRequest("enc-rew-conflict", "victory", outScope),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-flagscope", "enc-rew-conflict"));
        Assert.False(outScopeResult.Ok);
        Assert.Equal("scope_mismatch", outScopeResult.Refusal!.Code);
    }

    [Fact]
    public async Task Retired_actor_refuses_before_application_marker_or_any_grant()
    {
        var a = CreateActor("Reward Retired", "create-retired");
        var rb = CreateActor("Reward Retired Ally", "create-retired-b");
        AttachPartyAndEncounter(a, rb, "enc-rew-retired", "setup-party-retired");
        Assert.True(_store.TryRetireUniqueActor(a).Ok);
        var resolution = new RewardResolution("victory",
            new[]
            {
                new RewardGrant("xp", "party", Amount: 15),
                new RewardGrant("item", "party", ItemRef: new ContentRef("item", "sword", "1", "sha256:item"), Quantity: 1),
            }, Array.Empty<RollRecord>(), "sha256:rewretired", Array.Empty<AutoFilledField>());
        var bad = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-retired", Payload = new RewardApplyRequest("enc-rew-retired", "victory", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-retired", "enc-rew-retired"));
        Assert.False(bad.Ok);
        Assert.Equal("phase.retired", bad.Refusal!.Code);
        Assert.Equal(0, _store.GetUniqueActor(a)!.Xp);
        Assert.Empty(_inventory.ReadStacks(a)!);
        Assert.Null(_kernel.GetRecord(RewardSheetMutationAdapter.MarkerKind, "enc-rew-retired:sha256:rewretired"));
        Assert.Null(_kernel.GetRecord(RewardApplicationStore.KindName, "enc-rew-retired:sha256:rewretired"));
    }

    [Fact]
    public async Task Concurrent_duplicate_reward_requests_award_exactly_once()
    {
        var a = CreateActor("Reward Hero 7", "create-a7");
        var b = CreateActor("Reward Ally 7", "create-b7");
        AttachPartyAndEncounter(a, b, "enc-rew-concurrent", "setup-party-7");
        await EndEncounterAsync("enc-rew-concurrent", "gw-end-concurrent", a, b);
        var resolution = new RewardResolution("victory",
            new[]
            {
                new RewardGrant("xp", "party", Amount: 20),
                new RewardGrant("currency", "party", Amount: 3, CurrencyRef: new ContentRef("currency", "gold", "1", "sha256:c")),
                new RewardGrant("item", "party", ItemRef: new ContentRef("item", "sword", "1", "sha256:s"), Quantity: 2),
                new RewardGrant("flag", "campaign", Key: "race", Value: JsonValue.Create(true)),
            }, Array.Empty<RollRecord>(), "sha256:rewrace", Array.Empty<AutoFilledField>());
        var t1 = Task.Run(() => _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-race-1", Payload = new RewardApplyRequest("enc-rew-concurrent", "victory", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-race-1", "enc-rew-concurrent")));
        var t2 = Task.Run(() => _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-race-2", Payload = new RewardApplyRequest("enc-rew-concurrent", "victory", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-race-2", "enc-rew-concurrent")));
        var both = await Task.WhenAll(t1, t2);
        Assert.True(both[0].Ok, both[0].Refusal?.Message);
        Assert.True(both[1].Ok, both[1].Refusal?.Message);
        foreach (var id in new[] { a, b })
        {
            Assert.Equal(20, _store.GetUniqueActor(id)!.Xp);
            var stacks = _inventory.ReadStacks(id)!;
            Assert.Equal(2, stacks.Count);
        }
        var replay = await _gateway.ExecuteAsync(
            new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
            {
                ProposalId = "rew-race-3", Payload = new RewardApplyRequest("enc-rew-concurrent", "victory", resolution),
                Source = OperationSource.GmMachine,
            }, Ctx("gw-rew-race-3", "enc-rew-concurrent"));
        Assert.True(replay.Ok, replay.Refusal?.Message);
        foreach (var id in new[] { a, b })
        {
            Assert.Equal(20, _store.GetUniqueActor(id)!.Xp);
            Assert.Equal(2, _inventory.ReadStacks(id)!.Count);
        }
    }

}
