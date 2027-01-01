using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using FusionRpg.Core.Workspace;
using Xunit;

namespace FusionRpg.E2E.Tests;

/// <summary>
/// Keepverse runs without the fusion pack ("Keepverse vision", decisions/repo-tooling.md): a real server
/// process, in a directory outside the workspace that holds the binaries, the tuning and
/// <c>packs/fantasy</c>, and no fusion data at all.
///
/// <para>A separate process because the catalogs are process-wide: an in-process host would find them
/// already configured from the fusion pack by another test, and pass for the wrong reason.</para>
/// </summary>
[Trait("Category", "DiskSemantics")]
public sealed class PackOnlyBootTests : IAsyncLifetime
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "pack-only-boot-" + Guid.NewGuid().ToString("N"));
    readonly StringBuilder _log = new();
    Process? _server;

    public Task InitializeAsync()
    {
        var bin = AppContext.BaseDirectory;
        foreach (var file in Directory.EnumerateFiles(bin)) CopyInto(bin, file);
        foreach (var sub in new[] { "runtimes", Path.Combine("data", "tuning") })
            foreach (var file in Files(Path.Combine(bin, sub))) CopyInto(bin, file);

        var packs = Path.Combine(KeepverseRoots.Workspace(), "gk-data");
        foreach (var file in Files(Path.Combine(packs, "packs", "fantasy"))) CopyInto(packs, file);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_server is { } server)
        {
            if (!server.HasExited) server.Kill(entireProcessTree: true);
            await server.WaitForExitAsync();
            server.Dispose();
        }
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task The_server_boots_and_fights_on_the_fantasy_pack_alone()
    {
        using var client = await StartAsync();

        var battle = await client.PostAsJsonAsync("/api/legion/battle", new
        {
            squad = new[] { new { unitId = "fantasy.spearman", count = 40 } },
            wave = new[] { new { unitId = "fantasy.bowman", count = 30 } },
            seed = 7,
        });
        Assert.True(battle.IsSuccessStatusCode, await battle.Content.ReadAsStringAsync());
        Assert.Contains("victorSide", await battle.Content.ReadAsStringAsync());

        // The save opened on the pack's own registries.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/commanders/1")).StatusCode);

        // A feature the pack does not ship says so, instead of failing inside an unconfigured catalog.
        var delve = await client.GetAsync("/api/delve/domains/1");
        Assert.Equal(HttpStatusCode.NotFound, delve.StatusCode);
        var body = await delve.Content.ReadAsStringAsync();
        Assert.Contains("feature-not-in-pack", body);
        Assert.Contains("data/seed/dungeon", body);
    }

    [Fact]
    public async Task Web_scripts_are_served_and_a_missing_asset_is_a_404_not_the_page()
    {
        var assets = Directory.CreateDirectory(Path.Combine(_dir, "wwwroot", "assets")).FullName;
        File.WriteAllText(Path.Combine(_dir, "wwwroot", "index.html"), "<html></html>");
        File.WriteAllText(Path.Combine(assets, "probe.js"), "// served");
        using var client = await StartAsync();

        Assert.Equal("// served", await client.GetStringAsync("/assets/probe.js"));
        Assert.Equal("<html></html>", await client.GetStringAsync("/legion"));
        // Art of a bridge that is not installed: the web client keeps its placeholders on a 404.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/assets/vcmi/catalog")).StatusCode);
    }

    [Fact]
    public async Task A_corpus_the_pack_declares_but_does_not_ship_stops_the_boot_by_name()
    {
        var manifest = Path.Combine(_dir, "packs", "fantasy", "pack.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace(
            "\"corpora\": [", "\"corpora\": [ { \"path\": \"data/seed/not-shipped\" },", StringComparison.Ordinal));

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(StartAsync);

        Assert.Contains("data/seed/not-shipped", refused.Message);
    }

    async Task<HttpClient> StartAsync()
    {
        var url = "http://127.0.0.1:" + FreePort();
        var start = new ProcessStartInfo(DotnetHost())
        {
            WorkingDirectory = _dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(_dir, "FusionRpg.Server.dll"));
        foreach (var key in start.Environment.Keys.Where(k =>
                     k.StartsWith("KEEPVERSE_", StringComparison.Ordinal)
                     || k.StartsWith("FUSIONRPG_", StringComparison.Ordinal)).ToList())
            start.Environment.Remove(key);
        // No pack is named on purpose: fantasy is what a server with no configuration loads.
        start.Environment["FUSIONRPG_NO_BROWSER"] = "1";
        start.Environment["FUSIONRPG_URLS"] = url;

        _server = Process.Start(start)!;
        _server.OutputDataReceived += Record;
        _server.ErrorDataReceived += Record;
        _server.BeginOutputReadLine();
        _server.BeginErrorReadLine();

        var client = new HttpClient { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(30) };
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(90))
        {
            if (_server.HasExited)
            {
                await _server.WaitForExitAsync(); // drains the redirected output
                break;
            }
            if (await IsUpAsync(client)) return client;
            await Task.Delay(200);
        }

        client.Dispose();
        lock (_log) throw new InvalidOperationException("the server did not come up:\n" + _log);
    }

    static async Task<bool> IsUpAsync(HttpClient client)
    {
        try { return (await client.GetAsync("/health")).IsSuccessStatusCode; }
        catch (HttpRequestException) { return false; } // not listening yet
    }

    void Record(object _, DataReceivedEventArgs line)
    {
        lock (_log) _log.AppendLine(line.Data);
    }

    void CopyInto(string root, string file)
    {
        var target = Path.Combine(_dir, Path.GetRelativePath(root, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target);
    }

    static IEnumerable<string> Files(string dir) =>
        Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories) : Array.Empty<string>();

    /// <summary>The dotnet that launched this test run, when it says so.</summary>
    static string DotnetHost() => Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";

    static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }
}
