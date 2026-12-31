using System.Net;
using System.Net.Http.Json;
using FusionRpg.Contracts;
using FusionRpg.Core.StudioSheet;
using FusionRpg.Core.Workspace;
using FusionRpg.Data;
using FusionRpg.Data.Tests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FusionRpg.Server.Tests;

// File-backed store (DataTestStore.CreateFileBacked) behind the endpoints: DiskSemantics by the
// substrate guard, excluded from the local fast profile but still run in CI/full.
[Trait("Category", "DiskSemantics")]
public class StudioWorldBagEndpointsTests : IAsyncLifetime
{
    DataTestStore _testStore = null!;
    RpgStore _store = null!;
    WebApplication _app = null!;
    HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        _testStore = DataTestStore.CreateFileBacked();
        _store = _testStore.Store;
        StudioKeepversePackHub.Configure(StudioKeepversePackLoader.Load(FixturePackRoot()));

        var port = GetFreeTcpPort();
        var baseUrl = $"http://127.0.0.1:{port}";
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_store);
        builder.WebHost.UseUrls(baseUrl);
        _app = builder.Build();
        _app.MapStudioWorldBag();
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(baseUrl) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        _testStore.Dispose();
    }

    [Fact]
    public async Task CreateSheet_makesEmptyBag_worldFillAndLootSurviveRestart()
    {
        // AE-4.3: world/bag key by the unified UniqueActor instanceId; seed that actor first.
        var actorId = _store.CreateUniqueActor(_store.GetCurrentPlayerId(), "plant", 0).InstanceId;
        // W5: the legacy Studio sheet endpoint is gone; the session actor's bag is created via the
        // unified session binding/ensure path (bag keyed by the unified actor id).
        _store.BindStudioSessionActor("session-a", actorId);
        _store.EnsureStudioBag("session-a", actorId);

        var empty = await _http.GetFromJsonAsync<StudioBagStateDto>($"/api/studio/sessions/session-a/bags/{actorId}");
        Assert.NotNull(empty);
        Assert.Empty(empty!.Items);
        Assert.Equal(1, empty.Revision);

        var world = await _http.PostAsJsonAsync("/api/studio/sessions/session-a/world", new
        {
            startingNodeId = "home",
            sourceRevision = 2,
            nodes = new object[] { new { id = "home", name = "Home" }, new { id = "gate" } },
        });
        world.EnsureSuccessStatusCode();
        var worldReceipt = await world.Content.ReadFromJsonAsync<StudioWorldReceiptDto>();
        Assert.True(worldReceipt!.Accepted);
        Assert.Equal("Maps/All for One", worldReceipt.World!.Nodes[0].MapRef);

        var added = await _http.PostAsJsonAsync($"/api/studio/sessions/session-a/bags/{actorId}/add", new
        {
            itemId = "keepverse.item.earth-tablet",
            quantity = 1,
            expectedRevision = 1,
        });
        added.EnsureSuccessStatusCode();

        await _app.StopAsync();
        _http.Dispose();
        _store = _testStore.Reopen();
        var port = GetFreeTcpPort();
        var baseUrl = $"http://127.0.0.1:{port}";
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_store);
        builder.WebHost.UseUrls(baseUrl);
        _app = builder.Build();
        _app.MapStudioWorldBag();
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(baseUrl) };

        var bag = await _http.GetFromJsonAsync<StudioBagStateDto>($"/api/studio/sessions/session-a/bags/{actorId}");
        Assert.Equal("keepverse.item.earth-tablet", bag!.Items.Single().ItemId);
        var loadedWorld = await _http.GetFromJsonAsync<StudioWorldStateDto>("/api/studio/sessions/session-a/world");
        Assert.Equal(2, loadedWorld!.Nodes.Count);
        var other = await _http.GetAsync("/api/studio/sessions/session-b/bags/pc-1");
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    static string FixturePackRoot()
    {
        var dir = new DirectoryInfo(KeepverseRoots.Core());
        var fixture = Path.Combine(dir.FullName, "tests", "FusionRpg.Core.Tests", "StudioSheet", "fixtures", "keepverse");
        if (Directory.Exists(fixture)) return fixture;
        throw new InvalidOperationException("keepverse fixture pack missing");
    }

    static int GetFreeTcpPort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
