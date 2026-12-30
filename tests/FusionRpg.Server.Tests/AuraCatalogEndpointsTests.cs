using System.Net.Http.Json;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using FusionRpg.Data.Tests;

namespace FusionRpg.Server.Tests;

/// <summary>aura-skill T18c: GET /api/auras exposes the real, shipped AuraContentCatalog (T16) so the
/// web surface can render every equipped-or-gated slot, not just the per-player subset -- including
/// each aura's real upkeep cost, read live from `RpgStore.ListCosts` (never fabricated).</summary>
[Trait("VerificationId", "server.aura-catalog")]
public class AuraCatalogEndpointsTests : IAsyncLifetime
{
    DataTestStore _testStore = null!;
    RpgStore _store = null!;
    WebApplication _app = null!;
    HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;

        var port = GetFreeTcpPort();
        var baseUrl = $"http://127.0.0.1:{port}";
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_store);
        builder.WebHost.UseUrls(baseUrl);
        _app = builder.Build();
        _app.UseDeveloperExceptionPage();
        _app.MapAuraCatalog();
        await _app.StartAsync();

        _http = new HttpClient { BaseAddress = new Uri(baseUrl) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        _testStore.Dispose();
    }

    [Fact]
    public async Task Get_returnsEveryRealCatalogAura()
    {
        var resp = await _http.GetAsync("/api/auras");
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<CatalogDto>();
        Assert.NotNull(body);
        Assert.Equal(AuraContentCatalog.All.Count, body!.Items.Count);
        Assert.Contains(body.Items, i => i.AuraId == "Might" && i.AptitudeId == "Might");
    }

    [Fact]
    public async Task Get_returnsAuthoredContent_fields_and_scope_not_a_StoreCostOverride()
    {
        // AE-2B.1: /api/auras reads the authored aura-content.v1.json rows.
        var resp = await _http.GetAsync("/api/auras");
        var body = await resp.Content.ReadFromJsonAsync<CatalogDto>();
        Assert.NotNull(body);
        var might = Assert.Single(body!.Items, i => i.AuraId == "Might");
        Assert.Equal("Might", might.AptitudeId);
        Assert.Equal("Might Aura", might.DisplayName);
        Assert.Equal("combat.power.omni", might.GrantChannels.Single());
        Assert.Equal("ally", might.Scope.Relation);
        Assert.Equal(1000, might.Scaling.PerScoreMilli);
        var upkeep = Assert.Single(might.Upkeep);
        Assert.Equal("qi", upkeep.ResourceId);
        Assert.Equal(1, upkeep.AmountMin);
        Assert.Equal(1, upkeep.AmountMax);
        Assert.Equal("PerTick", upkeep.When);

        var focus = Assert.Single(body.Items, i => i.AuraId == "Focus");
        Assert.True(focus.IsReversed);
        Assert.Equal("self", focus.Scope.Relation);
        Assert.Empty(focus.GrantChannels);
        Assert.Empty(focus.ContestChannels);
    }

    [Fact]
    public async Task Get_authored_upkeep_survives_store_cost_side_data_and_is_the_same_for_all_twelve()
    {
        // Legacy rpg_action_cost rows are not the authored aura definition; content data is.
        var upsert = _store.UpsertCost(new ActionCostRow("Might", "stamina", ValueSpec.Of(5), ActionCostTiming.PerTick));
        Assert.True(upsert.IsOk, upsert.ToString());
        var resp = await _http.GetAsync("/api/auras");
        var body = await resp.Content.ReadFromJsonAsync<CatalogDto>();
        Assert.NotNull(body);
        Assert.Equal(12, body!.Items.Count);
        Assert.All(body.Items, i => Assert.Equal("qi", Assert.Single(i.Upkeep).ResourceId));
        var might = Assert.Single(body.Items, i => i.AuraId == "Might");
        Assert.Equal(1, Assert.Single(might.Upkeep).AmountMin);
    }

    sealed class CatalogDto
    {
        public List<AuraCatalogItemDto> Items { get; set; } = new();
    }

    sealed class AuraCatalogItemDto
    {
        public string AuraId { get; set; } = "";
        public string AptitudeId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Icon { get; set; } = "";
        public string Reading { get; set; } = "";
        public string AttributeId { get; set; } = "";
        public string ContainerId { get; set; } = "";
        public string Slot { get; set; } = "";
        public int MaxActive { get; set; }
        public ScopeDto Scope { get; set; } = new();
        public List<string> GrantChannels { get; set; } = new();
        public List<string> ContestChannels { get; set; } = new();
        public bool IsReversed { get; set; }
        public ScalingDto Scaling { get; set; } = new();
        public List<UpkeepDto> Upkeep { get; set; } = new();
    }
    sealed class ScopeDto { public string Relation { get; set; } = ""; public string Where { get; set; } = ""; public string Host { get; set; } = ""; public string Who { get; set; } = ""; }
    sealed class ScalingDto { public string AttributeId { get; set; } = ""; public int PerScoreMilli { get; set; } }

    sealed class UpkeepDto
    {
        public string ResourceId { get; set; } = "";
        public int AmountMin { get; set; }
        public int AmountMax { get; set; }
        public string When { get; set; } = "";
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
