using FusionRpg.Server.Bridges;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

[assembly: HostingStartup(typeof(FusionRpg.Server.Tests.OptionalBridgesTests.FixtureBridge))]

namespace FusionRpg.Server.Tests;

/// <summary>Bridges are optional: none installed, or a broken one, never stops the server.</summary>
public class OptionalBridgesTests
{
    public sealed record Marker;

    public sealed class FixtureBridge : IHostingStartup
    {
        public void Configure(IWebHostBuilder builder) => builder.ConfigureServices(s => s.AddSingleton<Marker>());
    }

    [Fact]
    public void No_bridges_directory_is_a_normal_server()
    {
        var log = new List<string>();

        OptionalBridges.LoadInto(WebApplication.CreateBuilder().WebHost,
            Path.Combine(AppContext.BaseDirectory, "no-such-bridges"), log.Add);

        Assert.Empty(log);
    }

    [Fact]
    public void A_bridge_that_cannot_load_is_reported_by_name_and_skipped()
    {
        var bridges = Directory.CreateTempSubdirectory("optional-bridges-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(bridges, "Broken.Bridge"));
            var log = new List<string>();

            OptionalBridges.LoadInto(WebApplication.CreateBuilder().WebHost, bridges, log.Add);

            var line = Assert.Single(log);
            Assert.Contains("Broken.Bridge was NOT loaded", line);
        }
        finally
        {
            Directory.Delete(bridges, recursive: true);
        }
    }

    [Fact]
    public void A_bridge_attaches_through_its_hosting_startup()
    {
        var builder = WebApplication.CreateBuilder();

        OptionalBridges.Start(typeof(OptionalBridgesTests).Assembly, builder.WebHost);

        Assert.NotNull(builder.Services.BuildServiceProvider().GetService<Marker>());
    }

    [Fact]
    public void An_assembly_that_is_not_a_bridge_is_refused()
    {
        var refused = Assert.Throws<InvalidOperationException>(() =>
            OptionalBridges.Start(typeof(OptionalBridges).Assembly, WebApplication.CreateBuilder().WebHost));

        Assert.Contains("HostingStartup", refused.Message);
    }
}
