using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Items;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Workspace;
using FusionRpg.Data;
using FusionRpg.Data.Tests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FusionRpg.Server.Tests;

public class CharacterCreationEndpointsTests : IAsyncLifetime
{
    DataTestStore _testStore = null!;
    RpgStore _store = null!;
    WebApplication _app = null!;
    HttpClient _http = null!;
    long _playerId;

    static string TuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");
    static string Read(string name) => File.ReadAllText(Path.Combine(TuningDir(), name));

    public async Task InitializeAsync()
    {
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        _playerId = _store.GetCurrentPlayerId();

        var rules = CharacterAttributeRulesLoader.Parse(Read("character-attributes.v1.json"));
        CharacterAttributeRulesHub.Configure(rules);
        CharacterXpTuningHub.Configure(CharacterXpTuningLoader.Parse(Read("character-xp.v1.json")));
        CharacterPresetHub.Configure(CharacterPresetLoader.Parse(Read("character-presets.v1.json"), rules));
        PowerTuningHub.Configure(PowerTuningLoader.Parse(Read("power-scale.v2.json")));
        var latestAptitudes = Directory.EnumerateFiles(TuningDir(), "aptitudes.v*.json")
            .Select(Path.GetFileName)
            .Select(n => (Name: n!, Match: System.Text.RegularExpressions.Regex.Match(n!, @"^aptitudes\.v(\d+)\.json$")))
            .Where(x => x.Match.Success)
            .OrderByDescending(x => int.Parse(x.Match.Groups[1].Value))
            .First().Name;
        AptitudeTuningHub.Configure(AptitudeTuningLoader.Parse(Read(latestAptitudes)));
        FusionRpg.Core.Progression.ProgressionTuningHub.Configure(
            FusionRpg.Core.Progression.ProgressionTuningLoader.Parse(Read("progression.v3.json")));
        FusionRpg.Core.Creatures.Contracts.ContractPolicy.Configure(
            FusionRpg.Core.Creatures.Contracts.ContractTuningLoader.Parse(Read("contracts.v1.json")));
        FusionRpg.Core.Status.StatusPolicy.Configure(
            FusionRpg.Core.Status.StatusTuningLoader.Parse(Read("status.v1.json")));
        FusionRpg.Core.Stats.Derived.StatsTuningHub.Configure(
            FusionRpg.Core.Stats.Derived.StatsTuningLoader.Parse(Read("stats.v1.json")));
        FusionRpg.Core.Creatures.CreatureSpeciesCatalog.ConfigureFromCompiledDefault();
        FusionRpg.Core.Progression.SpeciesProgressionTuningHub.Configure(
            FusionRpg.Core.Progression.SpeciesProgressionTuningLoader.Parse(Read("species-progression.v1.json")));

        // Canonical pc-veteran preset names this container; seed a real item container + atom so its
        // starting gear is produced/bound and appears on the unified sheet.
        Assert.True(_store.UpsertAtom(new AtomRow
        {
            AtomId = "atom.creation-veteran.t1", KindId = "stat.derived",
            FamilyId = "atom.creation-veteran", Variant = "", Tier = 1, Name = "Creation Veteran Gear",
            ParamsJson = "{\"channel\":\"combat.power.omni\",\"op\":\"flat\",\"amount\":3}",
        }).IsOk);
        Assert.True(_store.UpsertContainer(new ContainerRow
        {
            ContainerId = "item.fx-passive-atk-flat", Kind = ContainerKind.Item,
            Atoms = new[] { new ContainerAtomRow(1, "atom.creation-veteran.t1") },
        }).IsOk);

        var port = GetFreeTcpPort();
        var baseUrl = $"http://127.0.0.1:{port}";
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSignalR();
        builder.Services.AddSingleton(_store);
        builder.Services.AddSingleton<IActorLiveStateStore, ActorLiveStateStore>();
        builder.WebHost.UseUrls(baseUrl);
        _app = builder.Build();
        _app.UseDeveloperExceptionPage();
        _app.MapCharacterCreation();
        _app.MapStudioSessionActor();
        _app.MapAuraDerived();
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(baseUrl) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        _testStore.Dispose();
    }

    static int GetFreeTcpPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Fact]
    public async Task Blank_create_returns_actor_and_sheet_with_twelve_base_scores_and_is_idempotent()
    {
        var first = await _http.PostAsJsonAsync("/api/characters", new
        {
            displayName = "Aria", idempotencyKey = "blank-1", playerId = _playerId,
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDoc = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var root = firstDoc.RootElement;
        Assert.True(root.GetProperty("accepted").GetBoolean());
        Assert.False(root.GetProperty("replayed").GetBoolean());
        Assert.Equal("Aria", root.GetProperty("actor").GetProperty("displayName").GetString());
        var sheet = root.GetProperty("sheet");
        Assert.Equal(12, sheet.GetProperty("attributes").GetProperty("scores").EnumerateObject().Count());
        Assert.All(sheet.GetProperty("attributes").GetProperty("scores").EnumerateObject(),
            p => Assert.Equal(1, p.Value.GetInt32()));
        Assert.Equal(12, sheet.GetProperty("attributes").GetProperty("unspentPoints").GetInt32());
        Assert.Equal(22, sheet.GetProperty("progression").GetProperty("hpMax").GetInt32());
        Assert.Equal(1, sheet.GetProperty("progression").GetProperty("level").GetInt64());
        Assert.Equal(0, sheet.GetProperty("progression").GetProperty("xp").GetInt64());
        var actorId = root.GetProperty("actor").GetProperty("instanceId").GetString()!;

        var replay = await _http.PostAsJsonAsync("/api/characters", new
        {
            displayName = "Aria", idempotencyKey = "blank-1", playerId = _playerId,
        });
        using var replayDoc = JsonDocument.Parse(await replay.Content.ReadAsStringAsync());
        Assert.True(replayDoc.RootElement.GetProperty("replayed").GetBoolean());
        Assert.Equal(actorId, replayDoc.RootElement.GetProperty("actor").GetProperty("instanceId").GetString());

        // Read through the one unified sheet endpoint.
        var sheetResp = await _http.GetAsync($"/api/actors/{actorId}/sheet");
        Assert.Equal(HttpStatusCode.OK, sheetResp.StatusCode);
        using var sheetDoc = JsonDocument.Parse(await sheetResp.Content.ReadAsStringAsync());
        Assert.Equal("Aria", sheetDoc.RootElement.GetProperty("displayName").GetString());

        // Allocate through the owning gate, revision-guarded, persisted across reopen.
        var allocated = await _http.PostAsJsonAsync($"/api/actors/{actorId}/attributes/allocate", new
        {
            attributeId = "Might", points = 2, expectedRevision = 1,
        });
        Assert.Equal(HttpStatusCode.OK, allocated.StatusCode);
        using var allocDoc = JsonDocument.Parse(await allocated.Content.ReadAsStringAsync());
        Assert.True(allocDoc.RootElement.GetProperty("accepted").GetBoolean());
        Assert.Equal(3, allocDoc.RootElement.GetProperty("sheet").GetProperty("attributes").GetProperty("scores").GetProperty("Might").GetInt32());
        Assert.Equal(10, allocDoc.RootElement.GetProperty("sheet").GetProperty("attributes").GetProperty("unspentPoints").GetInt32());

        using var reopened = _testStore.Reopen();
        Assert.Equal(3, reopened.GetUniqueActorAttributes(actorId)!.Score("Might"));
        Assert.Equal("Aria", reopened.GetUniqueActor(actorId)!.DisplayName);
    }

    [Fact]
    public async Task Unknown_preset_is_refused_by_name_and_canonical_preset_creates_gear_visible_on_sheet()
    {
        var unknown = await _http.PostAsJsonAsync("/api/characters", new
        {
            displayName = "Nobody", presetId = "pc-missing", playerId = _playerId,
        });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        using (var doc = JsonDocument.Parse(await unknown.Content.ReadAsStringAsync()))
        {
            Assert.Equal("unknown_preset", doc.RootElement.GetProperty("error").GetString());
            Assert.Contains("pc-missing", doc.RootElement.GetProperty("detail").GetString());
        }

        var created = await _http.PostAsJsonAsync("/api/characters", new
        {
            displayName = "Garrick", presetId = "pc-veteran", idempotencyKey = "veteran-1", playerId = _playerId,
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        using var createdDoc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var sheet = createdDoc.RootElement.GetProperty("sheet");
        Assert.Equal("pc-veteran", createdDoc.RootElement.GetProperty("presetId").GetString());
        Assert.Equal(2, sheet.GetProperty("level").GetInt64());
        Assert.Equal(2, sheet.GetProperty("progression").GetProperty("level").GetInt64());
        Assert.Equal(3, sheet.GetProperty("attributes").GetProperty("scores").GetProperty("Might").GetInt32());
        Assert.Equal(2, sheet.GetProperty("attributes").GetProperty("scores").GetProperty("Vigor").GetInt32());
        Assert.Equal(12, sheet.GetProperty("attributes").GetProperty("unspentPoints").GetInt32());
        Assert.Equal(24, sheet.GetProperty("progression").GetProperty("hpMax").GetInt32());
        Assert.Equal(24, sheet.GetProperty("progression").GetProperty("hpCurrent").GetInt32());
        var slots = sheet.GetProperty("equipment").GetProperty("slots");
        Assert.Contains(slots.EnumerateArray(), s =>
            s.GetProperty("slot").GetString() == "armament-primary"
            && s.GetProperty("containerId").GetString() == "item.fx-passive-atk-flat");
        Assert.NotEmpty(sheet.GetProperty("equipment").GetProperty("mods").EnumerateArray());
    }


    [Fact]
    public async Task Blank_npc_create_is_supported_and_explicit_preset_on_fresh_session_actor_replaces_it()
    {
        var npc = await _http.PostAsJsonAsync("/api/characters", new
        {
            displayName = "Guard", kind = "npc", idempotencyKey = "npc-1", playerId = _playerId,
        });
        Assert.Equal(HttpStatusCode.OK, npc.StatusCode);
        using (var doc = JsonDocument.Parse(await npc.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Guard", doc.RootElement.GetProperty("actor").GetProperty("displayName").GetString());
            Assert.Equal(1, doc.RootElement.GetProperty("sheet").GetProperty("progression").GetProperty("level").GetInt64());
        }

        // Studio auto-ensure creates a fresh blank actor; an explicit preset create replaces it once.
        var ensured = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-preset/actor", new { playerId = _playerId });
        using var ensuredDoc = JsonDocument.Parse(await ensured.Content.ReadAsStringAsync());
        var freshId = ensuredDoc.RootElement.GetProperty("actorId").GetString()!;
        var replaced = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-preset/actor", new
        {
            displayName = "Garrick", presetId = "pc-veteran", playerId = _playerId,
            idempotencyKey = "preset-req-1",
        });
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        using var replacedDoc = JsonDocument.Parse(await replaced.Content.ReadAsStringAsync());
        Assert.False(replacedDoc.RootElement.GetProperty("created").GetBoolean());
        Assert.Equal("pc-veteran", replacedDoc.RootElement.GetProperty("appliedPreset").GetString());
        var newId = replacedDoc.RootElement.GetProperty("actorId").GetString()!;
        // CP4 re-audit: apply in place, preserving the session/party actor id.
        Assert.Equal(freshId, newId);
        Assert.Equal(newId, _store.GetStudioSessionActor("studio-sess-preset"));
        Assert.NotNull(_store.GetUniqueActor(freshId));
        var replacedSheet = replacedDoc.RootElement.GetProperty("sheet");
        Assert.Equal(2, replacedSheet.GetProperty("level").GetInt64());
        Assert.Equal(3, replacedSheet.GetProperty("attributes").GetProperty("scores").GetProperty("Might").GetInt32());
        Assert.Contains(replacedSheet.GetProperty("equipment").GetProperty("slots").EnumerateArray(), s => s.GetProperty("slot").GetString() == "armament-primary");

        // Retrying the same explicit preset request id replays instead of creating/reapplying.
        var replay = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-preset/actor", new
        {
            displayName = "Garrick", presetId = "pc-veteran", playerId = _playerId,
            idempotencyKey = "preset-req-1",
        });
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using (var replayDoc = JsonDocument.Parse(await replay.Content.ReadAsStringAsync()))
        {
            Assert.True(replayDoc.RootElement.GetProperty("replayed").GetBoolean());
            Assert.Equal(newId, replayDoc.RootElement.GetProperty("actorId").GetString());
        }

        // A progressed actor refuses a NEW explicit preset create instead of reporting a false success.
        Assert.True(_store.AllocateUniqueActorAttribute(newId, "Might", 1, null, CharacterAttributeRulesHub.Rules).Accepted);
        var refused = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-preset/actor", new
        {
            presetId = "pc-veteran", playerId = _playerId, idempotencyKey = "preset-req-2",
        });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var refusedDoc = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        Assert.Equal("preset_not_applicable", refusedDoc.RootElement.GetProperty("error").GetString());

        // Default/no-preset create with a changed name on a progressed actor refuses by name too.
        var defaultChange = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-preset/actor", new
        {
            displayName = "Renamed", presetId = "pc-default", playerId = _playerId,
        });
        Assert.Equal(HttpStatusCode.BadRequest, defaultChange.StatusCode);
        using (var changeDoc = JsonDocument.Parse(await defaultChange.Content.ReadAsStringAsync()))
            Assert.Equal("actor_not_fresh", changeDoc.RootElement.GetProperty("error").GetString());
        var noPresetChange = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-preset/actor", new
        {
            displayName = "Renamed2", playerId = _playerId,
        });
        Assert.Equal(HttpStatusCode.BadRequest, noPresetChange.StatusCode);
        using (var noPresetDoc = JsonDocument.Parse(await noPresetChange.Content.ReadAsStringAsync()))
            Assert.Equal("actor_not_fresh", noPresetDoc.RootElement.GetProperty("error").GetString());
        // Ensure with no name still returns the existing progressed actor.
        var ensureExisting = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-preset/actor", new { playerId = _playerId });
        Assert.Equal(HttpStatusCode.OK, ensureExisting.StatusCode);

        // Initial explicit-preset create records the caller request id and replays after cache loss.
        var initial = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-initial/actor", new
        {
            displayName = "Init", presetId = "pc-veteran", playerId = _playerId, idempotencyKey = "init-req-1",
        });
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        using var initialDoc = JsonDocument.Parse(await initial.Content.ReadAsStringAsync());
        var initActorId = initialDoc.RootElement.GetProperty("actorId").GetString()!;
        var initRetry = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-initial/actor", new
        {
            displayName = "Init", presetId = "pc-veteran", playerId = _playerId, idempotencyKey = "init-req-1",
        });
        Assert.Equal(HttpStatusCode.OK, initRetry.StatusCode);
        using var initRetryDoc = JsonDocument.Parse(await initRetry.Content.ReadAsStringAsync());
        Assert.True(initRetryDoc.RootElement.GetProperty("replayed").GetBoolean());
        Assert.Equal(initActorId, initRetryDoc.RootElement.GetProperty("actorId").GetString());
    }

    [Fact]
    public async Task Studio_session_actor_ensure_binds_one_actor_and_reopen_returns_same_id()
    {
        var first = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-1/actor", new
        {
            displayName = "Aria", presetId = "pc-default", playerId = _playerId,
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDoc = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.True(firstDoc.RootElement.GetProperty("created").GetBoolean());
        var actorId = firstDoc.RootElement.GetProperty("actorId").GetString()!;
        Assert.Equal(actorId, _store.GetStudioSessionActor("studio-sess-1"));

        var again = await _http.PostAsJsonAsync("/api/studio/sessions/studio-sess-1/actor", new { playerId = _playerId });
        using var againDoc = JsonDocument.Parse(await again.Content.ReadAsStringAsync());
        Assert.False(againDoc.RootElement.GetProperty("created").GetBoolean());
        Assert.Equal(actorId, againDoc.RootElement.GetProperty("actorId").GetString());

        var read = await _http.GetAsync("/api/studio/sessions/studio-sess-1/actor");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var readDoc = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
        Assert.Equal(actorId, readDoc.RootElement.GetProperty("actorId").GetString());

        Assert.NotNull(_store.GetStudioBag("studio-sess-1", actorId));
        var normalized = ActorRefs.Normalize(_store, "studio:studio-sess-1");
        Assert.True(normalized.Ok);
        Assert.Equal(actorId, normalized.InstanceId);
    }
}
