using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Core.Characters;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.Workspace;
using FusionRpg.Data;
using FusionRpg.Data.Kernel;
using FusionRpg.Data.Tests;
using FusionRpg.Server.Gateway;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// W10 P1 fix: gateway create_character goes through the canonical
/// CharacterCreationEngine + CharacterPresetHub catalogue (level/allocation/equipment)
/// and enforces the newbie level cap while preserving provenance fields.
/// </summary>
public class CharacterCreationGatewayTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-character-creation-" + Guid.NewGuid().ToString("N"));
    readonly DataTestStore _testStore;
    readonly RpgStore _store;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly CharacterGatewayService _service;
    readonly CharacterAttributeRules _rules;
    readonly long _playerId;

    static string TuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");

    public CharacterCreationGatewayTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        _playerId = _store.GetCurrentPlayerId();
        _rules = CharacterAttributeRulesLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-attributes.v1.json")));
        CharacterAttributeRulesHub.Configure(_rules);
        var catalog = CharacterPresetLoader.Parse(
            """{"schemaVersion":1,"profileId":"keepverse","version":1,"presets":[{"presetId":"pc-test","default":false,"displayName":"Test Veteran","kind":"pc","speciesId":null,"startingLevel":2,"startingXp":0,"attributeAllocation":{"Might":2,"Vigor":1},"startingEquipment":[],"startingActions":[]}]}""",
            _rules);
        CharacterPresetHub.Configure(catalog);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _service = new CharacterGatewayService(_store, _flow, _playerId);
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

    [Fact]
    public async Task Create_character_uses_canonical_creation_engine_catalogue_and_cap()
    {
        var refs = new[] { new ContentRef("ancestry", "anc:human", "1", "sha256:a") };
        var auto = new[] { new AutoFilledField("class", AutoFillStrategy.ContentDefault, null, "sha256:b") };
        var preset = new ResolvedCharacterPreset(
            "Lvl Two", 2, refs, "sha256:content", auto,
            new ContentRef("characterPreset", "characterPreset:test", "1", "sha256:p"),
            "anc:human", "class:fighter", "bg:soldier");
        var result = await _service.CreateCharacterAsync(
            preset, new OperationContext("create-canonical-1", OperationSource.Tool, ChatId: "chat-1", CampaignId: "camp-1"));
        Assert.True(result.Ok, result.Refusal?.Message);
        var view = result.Value!;
        Assert.Equal(2, view.Level);
        Assert.Equal("sha256:content", view.ContentDigest);
        Assert.NotNull(view.AutoFilled);
        Assert.Single(view.AutoFilled!);
        Assert.NotNull(view.SelectedContentRefs);
        Assert.Single(view.SelectedContentRefs!);
        Assert.Equal("anc:human", preset.AncestryId);

        var actor = _store.GetUniqueActor(view.CharacterId)!;
        Assert.Equal(2, actor.Level);
        var attrs = _store.GetUniqueActorAttributes(view.CharacterId)!;
        Assert.Equal(_rules.BaseScore + 2, attrs.Score("Might"));
        Assert.Equal(_rules.BaseScore + 1, attrs.Score("Vigor"));
        var expectedUnspent = _rules.CreationPoints + _rules.PointsPerLevel - 3;
        Assert.Equal(expectedUnspent, attrs.UnspentPoints);
        Assert.Equal(_rules.MaxHp(_rules.BaseScore + 1), attrs.HpMax);

        // Partial catalog (only level-2 pc preset): level 1 must refuse rather than silently creating level 2.
        var before = _store.ListUniqueActors(_playerId).Items.Count;
        var wrongLevel = await _service.CreateCharacterAsync(
            preset with { Level = 1 },
            new OperationContext("create-canonical-level1", OperationSource.Tool, ChatId: "chat-1", CampaignId: "camp-1"));
        Assert.False(wrongLevel.Ok);
        Assert.Equal("unknown_preset", wrongLevel.Refusal!.Code);
        Assert.Equal(before, _store.ListUniqueActors(_playerId).Items.Count);
        var capped = await _service.CreateCharacterAsync(
            preset with { Level = _rules.NewbieLevelCap + 1 },
            new OperationContext("create-canonical-2", OperationSource.Tool, ChatId: "chat-1", CampaignId: "camp-1"));
        Assert.False(capped.Ok);
        Assert.Equal("invalid_level", capped.Refusal!.Code);
        Assert.Equal(before, _store.ListUniqueActors(_playerId).Items.Count);
    }
    [Fact]
    public async Task Create_character_host_action_consumes_ruleset_envelope_item_book_and_grants_starting_gear()
    {
        var inventory = new CharacterCarriedInventoryStore(_kernel);
        var service = new CharacterGatewayService(_store, _flow, _playerId, inventory: inventory);
        var gateway = new ActionGateway(_flow, WorldForgeContentEngine.Create(), characterCreation: service);
        var preset = new ResolvedCharacterPreset(
            "Gear Hero", 2, Array.Empty<ContentRef>(), "sha256:content", Array.Empty<AutoFilledField>(),
            new ContentRef("characterPreset", "characterPreset:test", "1", "sha256:p"),
            null, null, null);
        var definition = (JsonObject)JsonNode.Parse("""
        {
          "id":"ruleset:test","schemaVersion":1,"version":1,"name":"Test Rules",
          "coverage":{},"resolution":{},"sheet":{"version":1,"abilities":[],"skills":[]},"gm":{},
          "items":{
            "currencies":[{"id":"family:coin","units":[{"id":"gp","label":"Gold"}]}],
            "startingGear":[{"id":"kit","label":"Starter Kit","lines":[{"coins":"gp","count":3}],"choices":[]}]
          }
        }
        """)!;
        var args = new CreateCharacterArgs(preset, definition, null,
            (JsonObject)JsonNode.Parse("""{"gear":"kit","choices":[],"picks":{}}""")!);
        var result = await gateway.ExecuteAsync(
            new ActionProposal<CreateCharacterArgs, CreatedCharacterView>(ActionName.CreateCharacter)
            {
                ProposalId = "create-gear", Payload = args, Source = OperationSource.Tool,
            }, new ActionGatewayContext("create-gear-req", ChatId: "chat-1", CampaignId: "camp-1"));
        Assert.True(result.Ok, result.Refusal?.Message);
        var view = result.Value!;
        Assert.NotNull(view.SheetEnvelope);
        Assert.Equal(1, view.SheetEnvelope!["v"]!.GetValue<int>());
        Assert.NotNull(view.StartingGear);
        Assert.True(view.StartingGear!["ok"]!.GetValue<bool>());
        Assert.NotNull(view.ItemBook);
        var stacks = inventory.ReadProjection(view.CharacterId)["stacks"] as JsonArray;
        Assert.NotNull(stacks);
        Assert.Single(stacks!.OfType<JsonObject>());
        Assert.Contains(stacks!.OfType<JsonObject>(), st => st["quantity"]!.GetValue<double>() == 3);

        // Replaying the same create action returns the same actor and never double-grants gear.
        var replay = await gateway.ExecuteAsync(
            new ActionProposal<CreateCharacterArgs, CreatedCharacterView>(ActionName.CreateCharacter)
            {
                ProposalId = "create-gear", Payload = args, Source = OperationSource.Tool,
            }, new ActionGatewayContext("create-gear-req", ChatId: "chat-1", CampaignId: "camp-1"));
        Assert.True(replay.Ok, replay.Refusal?.Message);
        Assert.Equal(view.CharacterId, replay.Value!.CharacterId);
        var replayStacks = inventory.ReadProjection(view.CharacterId)["stacks"] as JsonArray;
        Assert.Single(replayStacks!.OfType<JsonObject>());
        Assert.Contains(replayStacks!.OfType<JsonObject>(), st => st["quantity"]!.GetValue<double>() == 3);

        // Invalid definition refuses before the actor is created.
        var before = _store.ListUniqueActors(_playerId).Items.Count;
        var badDef = (JsonObject)definition.DeepClone();
        badDef["schemaVersion"] = 2;
        var bad = await gateway.ExecuteAsync(
            new ActionProposal<CreateCharacterArgs, CreatedCharacterView>(ActionName.CreateCharacter)
            {
                ProposalId = "create-bad-def", Payload = new CreateCharacterArgs(preset, badDef),
                Source = OperationSource.Tool,
            }, new ActionGatewayContext("create-bad-def-req", ChatId: "chat-1", CampaignId: "camp-1"));
        Assert.False(bad.Ok);
        Assert.Equal("invalid_payload", bad.Refusal!.Code);
        Assert.Equal(before, _store.ListUniqueActors(_playerId).Items.Count);

        // Unknown gear item refuses at preflight before actor creation (no orphan/partial gear).
        var beforeGear = _store.ListUniqueActors(_playerId).Items.Count;
        var badGearDef = (JsonObject)definition.DeepClone();
        var gearRows = (JsonArray)badGearDef["items"]!["startingGear"]!;
        gearRows.Add(JsonNode.Parse("""{"id":"bad-kit","label":"Bad Kit","lines":[{"item":"ghost"}],"choices":[]}"""));
        var badGear = await gateway.ExecuteAsync(
            new ActionProposal<CreateCharacterArgs, CreatedCharacterView>(ActionName.CreateCharacter)
            {
                ProposalId = "create-bad-gear",
                Payload = new CreateCharacterArgs(preset, badGearDef, null,
                    (JsonObject)JsonNode.Parse("""{"gear":"bad-kit","choices":[],"picks":{}}""")!),
                Source = OperationSource.Tool,
            }, new ActionGatewayContext("create-bad-gear-req", ChatId: "chat-1", CampaignId: "camp-1"));
        Assert.False(badGear.Ok);
        Assert.Equal("unknown-item", badGear.Refusal!.Code);
        Assert.Equal(beforeGear, _store.ListUniqueActors(_playerId).Items.Count);
    }

}
