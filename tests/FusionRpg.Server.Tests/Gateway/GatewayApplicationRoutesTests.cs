using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data.Kernel;
using FusionRpg.Server.Gateway;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FusionRpg.Server.Tests.Gateway;

/// <summary>
/// T6.4 HTTP surface proof: the real `/api/gateway/apply-combat-result` and
/// `/api/gateway/apply-rewards` routes accept blueprint-shaped JSON (string
/// autoFill strategies, nested grants/rolls/refs), enforce fail-closed scope
/// from headers, reject unknown forged fields with `invalid_payload`, and
/// persist the application records.
/// </summary>
public class GatewayApplicationRoutesTests : IAsyncLifetime
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "gk-gateway-routes-" + Guid.NewGuid().ToString("N"));
    DataKernel _kernel = null!;
    GameFlowStore _flow = null!;
    WorldForgeContentEngine _forge = null!;
    CombatResultApplicationStore _combatApply = null!;
    RewardApplicationStore _rewardApply = null!;
    ActionGateway _gateway = null!;
    StoryToolGateway _tools = null!;
    WebApplication _app = null!;
    HttpClient _http = null!;

    static readonly string Digest = "sha256:" + new string('1', 64);

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _kernel = new DataKernel(new DataKernelOptions { Path = Path.Combine(_dir, "routes.db") });
        _flow = new GameFlowStore(_kernel);
        _forge = WorldForgeContentEngine.Create();
        _combatApply = new CombatResultApplicationStore(_flow, _kernel);
        _rewardApply = new RewardApplicationStore(_flow, _kernel);
        _gateway = new ActionGateway(_flow, _forge, _combatApply, _rewardApply);
        _tools = new StoryToolGateway(_gateway, _flow, forge: _forge);

        _flow.ApplyCommands(
            new GameFlowCommand[]
            {
                new GameFlowCommand.CreateCampaign("camp-1"),
                new GameFlowCommand.ActivateCampaign("camp-1"),
                new GameFlowCommand.CreateChatSession("sess-1", "camp-1", new ChatRef("chat-1")),
            },
            new GameFlowCommitOptions { RequestId = "routes-setup" });

        var port = GetFreeTcpPort();
        var baseUrl = $"http://127.0.0.1:{port}";
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_gateway);
        builder.Services.AddSingleton(_tools);
        builder.WebHost.UseUrls(baseUrl);
        _app = builder.Build();
        _app.MapGatewayEndpoints();
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(baseUrl) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        _kernel.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"kernel temp cleanup (io) failed for {_dir}: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.Error.WriteLine($"kernel temp cleanup (access) failed for {_dir}: {ex.Message}");
        }
    }

    void SeedEncounter(string encounterId, bool end = false)
    {
        Assert.IsType<GameFlowCommitResult.Committed>(_flow.ApplyCommand(
            new GameFlowCommand.RequestEncounter(
                encounterId, "camp-1", EncounterSourceKind.ChatSession,
                ChatSessionId: "sess-1", SourceRef: "sess-1", SpecDigest: Digest),
            new GameFlowCommitOptions { RequestId = $"seed-{encounterId}" }));
        if (end)
        {
            Assert.IsType<GameFlowCommitResult.Committed>(_flow.ApplyCommand(
                new GameFlowCommand.EndEncounter(encounterId, "result-1"),
                new GameFlowCommitOptions { RequestId = $"end-{encounterId}" }));
        }
    }

    HttpRequestMessage Request(string path, object body, string requestId, string? encounterId = null, string? campaignId = "camp-1")
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Add("X-Request-Id", requestId);
        req.Headers.Add("X-Chat-Id", "chat-1");
        req.Headers.Add("X-Chat-Session-Id", "sess-1");
        if (campaignId is not null) req.Headers.Add("X-Campaign-Id", campaignId);
        if (encounterId is not null) req.Headers.Add("X-Encounter-Id", encounterId);
        return req;
    }

    static async Task<JsonElement> BodyOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Apply_combat_result_route_commits_blueprint_json_and_replays()
    {
        SeedEncounter("enc-http-combat");
        var body = new
        {
            encounterId = "enc-http-combat",
            campaignId = "camp-1",
            outcome = "ended",
            specDigest = Digest,
            combatants = new[]
            {
                new
                {
                    characterId = "hero-1",
                    combatantId = "hero-1",
                    expectedRevision = 2,
                    changes = new[] { new { path = "/hp/current", value = 7 } },
                },
            },
            resultRef = "result-http-1",
        };

        var first = await _http.SendAsync(Request("/api/gateway/apply-combat-result", body, "http-combat-1", "enc-http-combat"));
        var firstBody = await BodyOf(first);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("ended", _flow.GetState().Encounters["enc-http-combat"].State.ToString().ToLowerInvariant());
        Assert.Equal("hero-1", firstBody.GetProperty("result").GetProperty("appliedCharacterIds")[0].GetString());
        Assert.Equal(JsonValueKind.Object, firstBody.GetProperty("receipt").ValueKind);
        var record = _kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-http-combat");
        Assert.NotNull(record);
        Assert.Equal(1, record!.Revision);

        var replay = await _http.SendAsync(Request("/api/gateway/apply-combat-result", body, "http-combat-1", "enc-http-combat"));
        var replayBody = await BodyOf(replay);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("hero-1", replayBody.GetProperty("result").GetProperty("appliedCharacterIds")[0].GetString());
        Assert.Equal(1, _kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-http-combat")!.Revision);
    }

    [Fact]
    public async Task Apply_rewards_route_accepts_blueprint_autofill_strategy_and_persists_resolution()
    {
        SeedEncounter("enc-http-rewards", end: true);
        var rewardDigest = "sha256:" + new string('c', 64);
        var body = new
        {
            encounterId = "enc-http-rewards",
            outcome = "victory",
            resolution = new
            {
                outcome = "victory",
                grants = new object[]
                {
                    new { kind = "xp", target = "party", amount = 25 },
                    new { kind = "flag", target = "campaign", key = "won", value = true },
                },
                rolls = new object[]
                {
                    new { @namespace = "loot", key = "table:1", value = 0.25 },
                },
                rewardDigest,
                resultPolicyRef = new { kind = "resultPolicy", id = "resultPolicy:standard_victory", version = "0.1.0" },
                autoFilled = new object[]
                {
                    new { path = "partyLevel", strategy = "policy-fallback" },
                    new
                    {
                        path = "resultPolicyRef",
                        strategy = "content-default",
                        sourceRef = new { kind = "resultPolicy", id = "resultPolicy:standard_victory", version = "0.1.0" },
                    },
                },
            },
        };

        var response = await _http.SendAsync(Request("/api/gateway/apply-rewards", body, "http-reward-1", "enc-http-rewards"));
        var parsed = await BodyOf(response);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(parsed.GetProperty("result").GetProperty("applied").GetBoolean());
        Assert.Equal(rewardDigest, parsed.GetProperty("result").GetProperty("rewardDigest").GetString());

        var record = _kernel.GetRecord(RewardApplicationStore.KindName, $"enc-http-rewards:{rewardDigest}");
        Assert.NotNull(record);
        var resolution = record!.Data!["resolution"]!;
        Assert.Equal(2, ((JsonArray)resolution["grants"]!).Count);
        var autoFilled = (JsonArray)resolution["autoFilled"]!;
        Assert.Equal("policy-fallback", autoFilled[0]!["strategy"]!.GetValue<string>());
        Assert.Equal("content-default", autoFilled[1]!["strategy"]!.GetValue<string>());
        Assert.Equal(1, record.Revision);

        // Replay through the route keeps the stored result and record revision.
        var replay = await _http.SendAsync(Request("/api/gateway/apply-rewards", body, "http-reward-2", "enc-http-rewards"));
        var replayBody = await BodyOf(replay);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(rewardDigest, replayBody.GetProperty("result").GetProperty("rewardDigest").GetString());
        Assert.Equal(1, _kernel.GetRecord(RewardApplicationStore.KindName, $"enc-http-rewards:{rewardDigest}")!.Revision);
    }

    [Fact]
    public async Task Routes_fail_closed_on_missing_scope_headers_and_write_nothing()
    {
        SeedEncounter("enc-http-scope", end: true);
        var rewardDigest = "sha256:" + new string('d', 64);
        var body = new
        {
            encounterId = "enc-http-scope",
            outcome = "victory",
            resolution = new
            {
                outcome = "victory",
                grants = Array.Empty<object>(),
                rolls = Array.Empty<object>(),
                rewardDigest,
                autoFilled = Array.Empty<object>(),
            },
        };

        // Missing X-Encounter-Id: blueprint scopeRefs require context encounterId equality.
        var rewards = await _http.SendAsync(Request("/api/gateway/apply-rewards", body, "http-scope-reward", encounterId: null));
        var rewardsBody = await BodyOf(rewards);
        Assert.Equal(HttpStatusCode.Conflict, rewards.StatusCode);
        Assert.Equal("scope_mismatch", rewardsBody.GetProperty("code").GetString());
        Assert.Null(_kernel.GetRecord(RewardApplicationStore.KindName, $"enc-http-scope:{rewardDigest}"));

        SeedEncounter("enc-http-scope-combat");
        var combatBody = new
        {
            encounterId = "enc-http-scope-combat",
            campaignId = "camp-1",
            outcome = "ended",
            specDigest = Digest,
            combatants = new[] { new { characterId = "hero-1", expectedRevision = 1, changes = Array.Empty<object>() } },
        };
        var combat = await _http.SendAsync(Request("/api/gateway/apply-combat-result", combatBody,
            "http-scope-combat", "enc-http-scope-combat", campaignId: null));
        var combatResponse = await BodyOf(combat);
        Assert.Equal(HttpStatusCode.Conflict, combat.StatusCode);
        Assert.Equal("scope_mismatch", combatResponse.GetProperty("code").GetString());
        Assert.Equal(EncounterState.Active, _flow.GetState().Encounters["enc-http-scope-combat"].State);
        Assert.Null(_kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-http-scope-combat"));
    }

    [Fact]
    public async Task Routes_refuse_unknown_fields_with_invalid_payload()
    {
        SeedEncounter("enc-http-forged", end: true);
        var body = new
        {
            encounterId = "enc-http-forged",
            outcome = "victory",
            seed = 123,
            resolution = new
            {
                outcome = "victory",
                grants = Array.Empty<object>(),
                rolls = Array.Empty<object>(),
                rewardDigest = "sha256:" + new string('e', 64),
                autoFilled = Array.Empty<object>(),
            },
        };
        var response = await _http.SendAsync(Request("/api/gateway/apply-rewards", body, "http-forged-1", "enc-http-forged"));
        var parsed = await BodyOf(response);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("invalid_payload", parsed.GetProperty("code").GetString());
        Assert.Contains("payload.seed: unknown field", parsed.GetProperty("error").GetString());
        Assert.Null(_kernel.GetRecord(RewardApplicationStore.KindName, "enc-http-forged:sha256:" + new string('e', 64)));

        var combatBody = new
        {
            encounterId = "enc-http-forged",
            campaignId = "camp-1",
            outcome = "ended",
            specDigest = Digest,
            combatants = new[] { new { characterId = "hero-1", expectedRevision = 1, changes = Array.Empty<object>(), forged = 99 } },
        };
        var combat = await _http.SendAsync(Request("/api/gateway/apply-combat-result", combatBody, "http-forged-2", "enc-http-forged"));
        var combatParsed = await BodyOf(combat);
        Assert.Equal(HttpStatusCode.Conflict, combat.StatusCode);
        Assert.Equal("invalid_payload", combatParsed.GetProperty("code").GetString());
        Assert.Null(_kernel.GetRecord(CombatResultApplicationStore.KindName, "enc-http-forged"));
    }

    static int GetFreeTcpPort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
