using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Commanders;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Saves;
using FusionRpg.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using FusionRpg.Data.Tests;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Server.Tests;

/// <summary>Q2 / AE-2B.2: actor-owned aura gate and durable state over HTTP. No player-scope RAM
/// cache; the actor's 5-slot loadout equips auras, the per-actor store persists active ids + revision,
/// FIFO eviction follows activation order, and actor B is never touched by actor A's toggle.</summary>
public class AuraRuntimeEndpointsTests : IAsyncLifetime
{
    DataTestStore _testStore = null!;
    RpgStore _store = null!;
    WebApplication _app = null!;
    HttpClient _http = null!;
    long _playerId;

    public async Task InitializeAsync()
    {
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        _playerId = _store.GetCurrentPlayerId();
        AuraTuningHub.Configure(
            AuraTuningLoader.Parse(File.ReadAllText(Path.Combine(RepoTuningDir(), "aura.v1.json"))));

        var port = GetFreeTcpPort();
        var baseUrl = $"http://127.0.0.1:{port}";
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_store);
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<InjectorCommandInbox>();
        builder.Services.AddSingleton<UniqueActorService>();
        builder.WebHost.UseUrls(baseUrl);
        _app = builder.Build();
        _app.UseDeveloperExceptionPage();
        _app.MapAuraRuntime();
        _app.MapSpecimenLoadout();
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(baseUrl) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        _testStore.Dispose();
    }

    string CreateActor(string side = "plant", int typeId = 1) =>
        _store.CreateUniqueActor(_playerId, side, typeId).InstanceId;

    void Equip(string actorId, params string[] ids)
    {
        var result = _store.SetLoadout(
            new OwnerScope(OwnerKind.Entity, actorId),
            ids,
            isHeld: id => AuraContentCatalog.IsKnown(id),
            isMidRun: () => false);
        Assert.True(result.Ok, result.Reason?.ToString());
    }

    [Fact]
    public async Task Get_unknownActor_returns404_and_legacyPlayerRoute_isGone()
    {
        var unknown = await _http.GetAsync("/api/actors/not-a-real-actor/auras");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var legacy = await _http.GetAsync($"/api/aura-runtime/{_playerId}");
        Assert.Equal(HttpStatusCode.NotFound, legacy.StatusCode);
    }

    [Fact]
    public async Task Get_freshActor_returnsEmptyStateWithAuthoredUpkeepAndRevisionZero()
    {
        var actorId = CreateActor();
        var resp = await _http.GetAsync($"/api/actors/{actorId}/auras");
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.Equal(actorId, root.GetProperty("instanceId").GetString());
        Assert.Empty(root.GetProperty("activeAuraIds").EnumerateArray());
        Assert.Empty(root.GetProperty("equippedAuraIds").EnumerateArray());
        Assert.Equal(AuraTuningHub.Tuning.MaxActiveAuras, root.GetProperty("maxActiveAuras").GetInt32());
        Assert.Equal(0, root.GetProperty("revision").GetInt64());
        Assert.Equal("qi", root.GetProperty("upkeepByAura").GetProperty("Might")[0].GetProperty("resourceId").GetString());
    }

    [Fact]
    public async Task Enable_unknownAura_returns400()
    {
        var actorId = CreateActor();
        var resp = await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/enable", new { auraId = "not-a-real-aura" });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Enable_notEquipped_refusesWithNotEquipped()
    {
        var actorId = CreateActor();
        var resp = await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/enable", new { auraId = "Might" });
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        Assert.Equal("NotEquipped", body!["reason"].ToString());
    }

    [Fact]
    public async Task Actor_A_toggle_persists_and_never_affects_actor_B()
    {
        var a = CreateActor();
        var b = CreateActor("zombie", 2);
        Equip(a, "Might");

        var resp = await _http.PostAsJsonAsync($"/api/actors/{a}/auras/enable", new { auraId = "Might" });
        resp.EnsureSuccessStatusCode();
        using (var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()))
            Assert.Equal(1, doc.RootElement.GetProperty("revision").GetInt64());

        var stateA = _store.GetUniqueActorAuraState(a)!;
        Assert.Equal(new[] { "Might" }, stateA.ActiveAuraIds);
        Assert.Equal(1, stateA.Revision);
        var stateB = _store.GetUniqueActorAuraState(b)!;
        Assert.Empty(stateB.ActiveAuraIds);
        Assert.Equal(0, stateB.Revision);

        var getA = await _http.GetAsync($"/api/actors/{a}/auras");
        getA.EnsureSuccessStatusCode();
        using var docA = JsonDocument.Parse(await getA.Content.ReadAsStringAsync());
        Assert.Equal("Might", docA.RootElement.GetProperty("activeAuraIds")[0].GetString());
        Assert.Contains("Might", docA.RootElement.GetProperty("equippedAuraIds").EnumerateArray().Select(e => e.GetString()));

        var getB = await _http.GetAsync($"/api/actors/{b}/auras");
        getB.EnsureSuccessStatusCode();
        using var docB = JsonDocument.Parse(await getB.Content.ReadAsStringAsync());
        Assert.Empty(docB.RootElement.GetProperty("activeAuraIds").EnumerateArray());
    }

    [Fact]
    public async Task Enable_atCap_evictsOldest_andPersistsFifoOrder()
    {
        Assert.Equal(1, AuraTuningHub.Tuning.MaxActiveAuras);
        var actorId = CreateActor();
        Equip(actorId, "Might", "Fortitude");

        (await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/enable", new { auraId = "Might" }))
            .EnsureSuccessStatusCode();
        var second = await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/enable", new { auraId = "Fortitude" });
        second.EnsureSuccessStatusCode();
        using (var doc = JsonDocument.Parse(await second.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Fortitude", doc.RootElement.GetProperty("enabledAuraId").GetString());
            Assert.Equal("Might", doc.RootElement.GetProperty("evictedAuraId").GetString());
            Assert.Equal("Fortitude", doc.RootElement.GetProperty("activeAuraIds")[0].GetString());
            Assert.Equal(2, doc.RootElement.GetProperty("revision").GetInt64());
        }
        Assert.Equal(new[] { "Fortitude" }, _store.GetUniqueActorAuraState(actorId)!.ActiveAuraIds);
    }

    [Fact]
    public async Task Enable_alreadyActive_refusesWithAlreadyActive_andStaleRevisionRefused()
    {
        var actorId = CreateActor();
        Equip(actorId, "Might", "Fortitude");
        (await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/enable", new { auraId = "Might" }))
            .EnsureSuccessStatusCode();

        var again = await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/enable", new { auraId = "Might" });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        using (var doc = JsonDocument.Parse(await again.Content.ReadAsStringAsync()))
            Assert.Equal("AlreadyActive", doc.RootElement.GetProperty("reason").GetString());

        var stale = await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/disable",
            new { auraId = "Might", expectedRevision = 0 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using (var doc = JsonDocument.Parse(await stale.Content.ReadAsStringAsync()))
            Assert.Equal("stale_revision", doc.RootElement.GetProperty("reason").GetString());
        Assert.Equal(new[] { "Might" }, _store.GetUniqueActorAuraState(actorId)!.ActiveAuraIds);
    }

    [Fact]
    public async Task Disable_removesActive_andNeverActive_isSafeNoOp()
    {
        var actorId = CreateActor();
        Equip(actorId, "Might");
        (await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/enable", new { auraId = "Might" }))
            .EnsureSuccessStatusCode();

        var off = await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/disable", new { auraId = "Might" });
        off.EnsureSuccessStatusCode();
        using (var doc = JsonDocument.Parse(await off.Content.ReadAsStringAsync()))
        {
            Assert.True(doc.RootElement.GetProperty("wasActive").GetBoolean());
            Assert.Empty(doc.RootElement.GetProperty("activeAuraIds").EnumerateArray());
        }

        var noop = await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/disable", new { auraId = "Might" });
        noop.EnsureSuccessStatusCode();
        using var docNoop = JsonDocument.Parse(await noop.Content.ReadAsStringAsync());
        Assert.False(docNoop.RootElement.GetProperty("wasActive").GetBoolean());
    }

    [Fact]
    public async Task RoleHolder_commanderRef_normalizesToActor_auraGate_acceptsOnlyNormalizedId()
    {
        var actorId = CreateActor();
        var empire = new EmpireRef(new SaveId(_playerId), _store.HumanEmpireOf(_playerId));
        Assert.True(_store.GrantCommanderRole(empire, actorId).Ok);
        Equip(actorId, "Might");

        var commanderRef = UniqueCommanderSource.UniquePrefix + actorId;
        var resolved = ActorRefs.Normalize(_store, commanderRef);
        Assert.True(resolved.Ok, resolved.Message);
        Assert.Equal(actorId, resolved.InstanceId);

        var raw = await _http.PostAsJsonAsync($"/api/actors/{Uri.EscapeDataString(commanderRef)}/auras/enable",
            new { auraId = "Might" });
        Assert.Equal(HttpStatusCode.BadRequest, raw.StatusCode);
        using (var doc = JsonDocument.Parse(await raw.Content.ReadAsStringAsync()))
            Assert.Equal(ActorRefs.ErrNotNormalized, doc.RootElement.GetProperty("error").GetString());

        var resp = await _http.PostAsJsonAsync($"/api/actors/{resolved.InstanceId}/auras/enable", new { auraId = "Might" });
        resp.EnsureSuccessStatusCode();
        Assert.Equal(new[] { "Might" }, _store.GetUniqueActorAuraState(actorId)!.ActiveAuraIds);
    }

    [Fact]
    public async Task Actor_loadout_endpoint_accepts_aura_ids_as_equipped_skill_slots()
    {
        // Through the real actor loadout HTTP gate: aura ids occupy the same 5-slot loadout.
        var actorId = CreateActor();
        var post = await _http.PostAsJsonAsync($"/api/actors/{actorId}/loadout",
            new { actionIds = new[] { "Might", "Fortitude" } });
        post.EnsureSuccessStatusCode();
        var resp = await _http.GetAsync($"/api/actors/{actorId}/auras");
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(2, doc.RootElement.GetProperty("equippedAuraIds").GetArrayLength());
        Assert.Contains("Might", doc.RootElement.GetProperty("equippedAuraIds").EnumerateArray().Select(e => e.GetString()));

        var enable = await _http.PostAsJsonAsync($"/api/actors/{actorId}/auras/enable", new { auraId = "Might" });
        enable.EnsureSuccessStatusCode();
        Assert.Equal(new[] { "Might" }, _store.GetUniqueActorAuraState(actorId)!.ActiveAuraIds);
    }

    static string RepoTuningDir() => Path.Combine(KeepverseRoots.Core(), "data", "tuning");
    static int GetFreeTcpPort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
