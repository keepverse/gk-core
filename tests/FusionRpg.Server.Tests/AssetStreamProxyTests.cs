using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Keepverse.VcmiBridge;
using Xunit;

namespace FusionRpg.Server.Tests;

/// <summary>
/// Asset-stream proxy cache contract: first fetch streams from the upstream source
/// and stores the bytes in the player's cache dir; later fetches serve from cache
/// (even with the upstream stopped); `?nocache=1` re-fetches. The upstream here is
/// a local fake standing in for the live VCMI client — no game data involved.
/// </summary>
public class AssetStreamProxyTests : IAsyncLifetime
{
    static readonly byte[] FakePng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

    HttpListener _upstream = null!;
    WebApplication _app = null!;
    HttpClient _http = null!;
    string _cacheDir = null!;
    string? _prevAssetPort;
    string? _prevCache;
    int _upstreamHits;

    static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public async Task InitializeAsync()
    {
        _prevAssetPort = Environment.GetEnvironmentVariable("STORY_TELLER_ASSET_PORT");
        _prevCache = Environment.GetEnvironmentVariable("FUSIONRPG_ASSET_CACHE");
        _cacheDir = Directory.CreateDirectory(Path.Combine(
            Path.GetTempPath(), "asset-stream-tests", Guid.NewGuid().ToString("N"))).FullName;
        Environment.SetEnvironmentVariable("FUSIONRPG_ASSET_CACHE", _cacheDir);

        var upstreamPort = FreePort();
        Environment.SetEnvironmentVariable("STORY_TELLER_ASSET_PORT", upstreamPort.ToString());
        _upstream = new HttpListener();
        _upstream.Prefixes.Add($"http://127.0.0.1:{upstreamPort}/");
        _upstream.Start();
        _ = Task.Run(async () =>
        {
            while (_upstream.IsListening)
            {
                HttpListenerContext c;
                try { c = await _upstream.GetContextAsync(); }
                catch { break; }
                Interlocked.Increment(ref _upstreamHits);
                c.Response.ContentType = "image/png";
                await c.Response.OutputStream.WriteAsync(FakePng);
                c.Response.Close();
            }
        });

        var port = FreePort();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        _app = builder.Build();
        _app.MapAssetStreamProxy();
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        _upstream.Stop();
        Environment.SetEnvironmentVariable("STORY_TELLER_ASSET_PORT", _prevAssetPort);
        Environment.SetEnvironmentVariable("FUSIONRPG_ASSET_CACHE", _prevCache);
    }

    [Fact]
    public async Task Second_fetch_serves_from_cache_even_with_upstream_down()
    {
        var url = "/assets/vcmi/animations/CPKMAN/groups/2/frames/0.png";
        var first = await _http.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("miss", first.Headers.GetValues("X-Asset-Cache").Single());
        Assert.Equal(FakePng, await first.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, _upstreamHits);

        var second = await _http.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("hit", second.Headers.GetValues("X-Asset-Cache").Single());
        Assert.Equal(1, _upstreamHits);

        _upstream.Stop();
        var third = await _http.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);
        Assert.Equal("hit", third.Headers.GetValues("X-Asset-Cache").Single());
    }

    [Fact]
    public async Task Uncached_unknown_source_path_falls_through_not_to_upstream()
    {
        // Literal /assets/vcmi segment only: wwwroot-shaped paths must not be
        // swallowed by the proxy route.
        var res = await _http.GetAsync("/assets/some-bundle.js");
        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);
    }
}
