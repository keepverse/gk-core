using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data;
using FusionRpg.Data.Kernel;
using FusionRpg.Data.Tests;
using FusionRpg.Server.Gateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

public class HostResidueRouteScopeTests : IAsyncLifetime
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-host-routes-" + Guid.NewGuid().ToString("N"));
    DataTestStore _testStore = null!;
    RpgStore _store = null!;
    DataKernel _kernel = null!;
    GameFlowStore _flow = null!;
    PartyExperienceStore _party = null!;
    ProgressionHostService _progression = null!;
    NpcTradeHostService _trade = null!;
    WebApplication _app = null!;
    HttpClient _http = null!;
    string _actor = "";

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
        var port = GetFreePort();
        var baseUrl = $"http://127.0.0.1:{port}";
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Environment.EnvironmentName = "Development";
        builder.WebHost.UseUrls(baseUrl);
        builder.Services.AddSingleton(_store);
        builder.Services.AddGatewayServices(_dir, inMemory: false);
        _app = builder.Build();
        _app.UseDeveloperExceptionPage();
        _kernel = _app.Services.GetRequiredService<DataKernel>();
        _flow = _app.Services.GetRequiredService<GameFlowStore>();
        _party = _app.Services.GetRequiredService<PartyExperienceStore>();
        _progression = _app.Services.GetRequiredService<ProgressionHostService>();
        _trade = _app.Services.GetRequiredService<NpcTradeHostService>();
        var actor = _store.CreateUniqueActor(_store.GetCurrentPlayerId(), "plant", 1);
        _actor = actor.InstanceId;
        _flow.ApplyCommands(new GameFlowCommand[]
        {
            new GameFlowCommand.CreateCampaign("camp-1"),
            new GameFlowCommand.ActivateCampaign("camp-1"),
            new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
            new GameFlowCommand.AttachCharacterToSession("sess-1", _actor),
        }, new GameFlowCommitOptions { RequestId = "host-routes-setup" });
        _app.MapGatewayEndpoints();
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(baseUrl) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        _kernel.Dispose();
        _testStore.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    static int GetFreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    static async Task AssertStatus(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{response.StatusCode} != {expected}: {text}");
    }

    async Task<HttpResponseMessage> Send(HttpMethod method, string path, JsonNode? body = null,
        string? session = "sess-1", string? campaign = "camp-1")
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Add("X-Request-Id", Guid.NewGuid().ToString("N"));
        if (session is not null) req.Headers.Add("X-Chat-Session-Id", session);
        if (campaign is not null) req.Headers.Add("X-Campaign-Id", campaign);
        if (body is not null) req.Content = JsonContent.Create(body);
        return await _http.SendAsync(req);
    }

    [Fact]
    public async Task Party_experience_progression_and_class_tree_routes_require_scope_headers_and_membership()
    {
        var state = new JsonObject
        {
            ["sessionId"] = "sess-1", ["chatId"] = "chat-1",
            ["partyCharacterIds"] = new JsonArray(_actor),
        };
        var noHeaders = await Send(HttpMethod.Post, "/api/gateway/party-experience", state, null, null);
        await AssertStatus(noHeaders, HttpStatusCode.Conflict);
        Assert.Contains("scope_mismatch", await noHeaders.Content.ReadAsStringAsync());
        var wrongSession = await Send(HttpMethod.Post, "/api/gateway/party-experience", state, "sess-other", "camp-1");
        await AssertStatus(wrongSession, HttpStatusCode.Conflict);
        var wrongCampaign = await Send(HttpMethod.Post, "/api/gateway/party-experience", state, "sess-1", "camp-2");
        await AssertStatus(wrongCampaign, HttpStatusCode.Conflict);

        var saved = await Send(HttpMethod.Post, "/api/gateway/party-experience", state);
        await AssertStatus(saved, HttpStatusCode.OK);
        var got = await Send(HttpMethod.Get, "/api/gateway/party-experience/sess-1");
        await AssertStatus(got, HttpStatusCode.OK);
        var gotNoHeaders = await Send(HttpMethod.Get, "/api/gateway/party-experience/sess-1", null, null, null);
        await AssertStatus(gotNoHeaders, HttpStatusCode.Conflict);

        var fold = new JsonObject
        {
            ["sessionId"] = "sess-1", ["characterId"] = _actor,
            ["input"] = new JsonObject
            {
                ["config"] = new JsonObject { ["practice"] = new JsonArray() },
                ["events"] = new JsonArray(),
            },
        };
        var foldNoHeaders = await Send(HttpMethod.Post, "/api/gateway/progression-fold", fold, null, null);
        await AssertStatus(foldNoHeaders, HttpStatusCode.Conflict);
        var foldWrongCampaign = await Send(HttpMethod.Post, "/api/gateway/progression-fold", fold, "sess-1", "camp-2");
        await AssertStatus(foldWrongCampaign, HttpStatusCode.Conflict);
        var folded = await Send(HttpMethod.Post, "/api/gateway/progression-fold", fold);
        await AssertStatus(folded, HttpStatusCode.OK);

        var catalog = (JsonObject)JsonNode.Parse("""
        {"classes":{"warrior":{"label":"Warrior","skills":[{"id":"slash","label":"Slash"}]}}}
        """)!;
        var classBody = new JsonObject
        {
            ["sessionId"] = "sess-1", ["characterId"] = _actor,
            ["input"] = new JsonObject { ["primary"] = "warrior" }, ["classCatalog"] = catalog,
        };
        var classNoHeaders = await Send(HttpMethod.Post, "/api/gateway/party-experience/class-tree", classBody, null, null);
        await AssertStatus(classNoHeaders, HttpStatusCode.Conflict);
        var badClassBody = (JsonObject)classBody.DeepClone();
        badClassBody["classCatalog"] = new JsonObject();
        var classBad = await Send(HttpMethod.Post, "/api/gateway/party-experience/class-tree", badClassBody);
        await AssertStatus(classBad, HttpStatusCode.Conflict);
        Assert.Contains("invalid_payload", await classBad.Content.ReadAsStringAsync());
        var classValid = await Send(HttpMethod.Post, "/api/gateway/party-experience/class-tree", classBody);
        await AssertStatus(classValid, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Npc_trade_routes_require_scope_headers_and_matching_campaign()
    {
        var getNoHeaders = await Send(HttpMethod.Get, "/api/gateway/npc-trade/camp-1/npc:bach", null, null, null);
        await AssertStatus(getNoHeaders, HttpStatusCode.Conflict);
        Assert.Contains("scope_mismatch", await getNoHeaders.Content.ReadAsStringAsync());
        var getWrongCampaign = await Send(HttpMethod.Get, "/api/gateway/npc-trade/camp-1/npc:bach", null, "sess-1", "camp-2");
        await AssertStatus(getWrongCampaign, HttpStatusCode.Conflict);

        var npcData = new JsonObject
        {
            ["id"] = "npc:bach", ["campaignId"] = "camp-1", ["name"] = "Bach",
            ["coins"] = new JsonObject { ["cp"] = 10, ["sp"] = 0, ["gp"] = 0, ["pp"] = 0 },
            ["inventory"] = new JsonArray(), ["baseSlots"] = 10, ["baseWeight"] = 20,
            ["trade"] = new JsonObject { ["accepts"] = new JsonArray(), ["buyMargin"] = 1, ["sellMarkup"] = 1 },
        };
        var put = _trade.PutNpc("camp-1", "npc:bach", npcData, null,
            new OperationContext("put-npc", OperationSource.Tool, ChatId: "chat-1", ChatSessionId: "sess-1", CampaignId: "camp-1"));
        Assert.True(put.Ok, put.Refusal?.Message);
        var got = await Send(HttpMethod.Get, "/api/gateway/npc-trade/camp-1/npc:bach");
        await AssertStatus(got, HttpStatusCode.OK);

        var tradeBody = new JsonObject
        {
            ["kind"] = "buy", ["campaignId"] = "camp-1", ["characterId"] = _actor,
            ["npcId"] = "npc:bach", ["requestId"] = "route-trade-1",
        };
        var postNoHeaders = await Send(HttpMethod.Post, "/api/gateway/npc-trade", tradeBody, null, null);
        await AssertStatus(postNoHeaders, HttpStatusCode.Conflict);
        var postWrongCampaign = await Send(HttpMethod.Post, "/api/gateway/npc-trade", tradeBody, "sess-1", "camp-2");
        await AssertStatus(postWrongCampaign, HttpStatusCode.Conflict);
    }
}
