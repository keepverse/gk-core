using FusionRpg.Contracts;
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
/// W11 T11.5b: durable creation provenance over DataKernel and projection reads
/// by canonical actor id; replayed creation keeps the stored provenance.
/// </summary>
public class ProvenanceGatewayTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-provenance-" + Guid.NewGuid().ToString("N"));
    readonly DataTestStore _testStore;
    readonly RpgStore _store;
    readonly DataKernel _kernel;
    readonly GameFlowStore _flow;
    readonly CharacterProvenanceStore _provenance;
    readonly CharacterGatewayService _service;
    readonly CharacterAttributeRules _rules;
    readonly long _playerId;

    static string TuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");

    public ProvenanceGatewayTests()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        _playerId = _store.GetCurrentPlayerId();
        _rules = CharacterAttributeRulesLoader.Parse(
            File.ReadAllText(Path.Combine(TuningDir(), "character-attributes.v1.json")));
        CharacterAttributeRulesHub.Configure(_rules);
        var catalog = CharacterPresetLoader.Parse(
            """{"schemaVersion":1,"profileId":"keepverse","version":1,"presets":[{"presetId":"pc-test","default":true,"displayName":"Test Veteran","kind":"pc","speciesId":null,"startingLevel":1,"startingXp":0,"attributeAllocation":{},"startingEquipment":[],"startingActions":[]}]}""",
            _rules);
        CharacterPresetHub.Configure(catalog);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "gateway.db") });
        _flow = new GameFlowStore(_kernel);
        _provenance = new CharacterProvenanceStore(_kernel);
        _service = new CharacterGatewayService(_store, _flow, _playerId, _provenance);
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
    public async Task Create_persists_provenance_and_projection_reads_it()
    {
        var refs = new[] { new ContentRef("ancestry", "anc:human", "1", "sha256:a") };
        var auto = new[] { new AutoFilledField("class", AutoFillStrategy.ContentDefault, null, "sha256:b") };
        var presetRef = new ContentRef("characterPreset", "characterPreset:test", "1", "sha256:p");
        var preset = new ResolvedCharacterPreset(
            "Provenance One", 1, refs, "sha256:content", auto, presetRef,
            "anc:human", "class:fighter", "bg:soldier");
        var ctx = new OperationContext("prov-create-1", OperationSource.Tool, ChatId: "chat-1", CampaignId: "camp-1");
        var created = await _service.CreateCharacterAsync(preset, ctx);
        Assert.True(created.Ok, created.Refusal?.Message);
        var actorId = created.Value!.CharacterId;

        var stored = await _provenance.ReadAsync(actorId);
        Assert.NotNull(stored);
        Assert.Equal("sha256:content", stored!.ContentDigest);
        Assert.Equal(presetRef, stored.ContentRef);
        Assert.Equal(refs, stored.SelectedContentRefs);
        Assert.Equal(auto, stored.AutoFilled);

        var projection = await _service.ReadCharacterProjectionAsync(
            new CharacterProjectionQuery(CharacterId: actorId),
            new OperationContext("prov-read-1", OperationSource.Tool));
        Assert.True(projection.Ok, projection.Refusal?.Message);
        Assert.Equal("sha256:content", projection.Value!.ContentDigest);
        Assert.Equal(presetRef, projection.Value.ContentRef);
        Assert.Equal(refs, projection.Value.SelectedContentRefs);
        Assert.Equal(auto, projection.Value.AutoFilled);

        var replay = await _service.CreateCharacterAsync(preset, ctx);
        Assert.True(replay.Ok);
        Assert.Equal(actorId, replay.Value!.CharacterId);
        var afterReplay = await _provenance.ReadAsync(actorId);
        Assert.Equal("sha256:content", afterReplay!.ContentDigest);
    }
}
