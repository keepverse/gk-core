using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace FusionRpg.Server.Gateway;

/// <summary>
/// Minimal HTTP surface for the W4 gateway (T4.5): scope (requestId, campaign,
/// chat session) comes from headers/context — never from model payloads.
/// Writes exist only on these routes and only through the Action Gateway.
/// </summary>
public static class GatewayEndpoints
{
    public static void MapGatewayEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/gateway");

        g.MapPost("/attach-character", async (
            [FromBody] AttachCharacterArgs args,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<AttachCharacterArgs, AttachCharacterResult>(ActionName.AttachCharacter)
                {
                    ProposalId = $"{ctx.RequestId}:attach-character",
                    Payload = args,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/party", async (
            [FromBody] PartyCommandEnvelope envelope,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<PartyCommandEnvelope, PartyView>(ActionName.ManageParty)
                {
                    ProposalId = $"{ctx.RequestId}:manage-party",
                    Payload = envelope,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/encounter/request", async (
            [FromBody] RequestEncounterArgs args,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<RequestEncounterArgs, ProposedEncounterResult>(ActionName.RequestEncounter)
                {
                    ProposalId = $"{ctx.RequestId}:request-encounter",
                    Payload = args,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/encounter/end", async (
            [FromBody] EndEncounterArgs args,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<EndEncounterArgs, EncounterNodeView>(ActionName.EndEncounter)
                {
                    ProposalId = $"{ctx.RequestId}:end-encounter",
                    Payload = args,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/apply-combat-result", async (
            [FromBody] JsonElement body,
            ActionGateway gateway, HttpContext http) =>
        {
            if (!GatewayPayloadParsers.TryParseCombatResult(body, out var request, out var refusal))
                return RefusalResult(refusal!);
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<CombatResultApplyRequest, CombatResultApplyResult>(ActionName.ApplyCombatResult)
                {
                    ProposalId = $"{ctx.RequestId}:apply-combat-result",
                    Payload = request!,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/apply-rewards", async (
            [FromBody] JsonElement body,
            ActionGateway gateway, HttpContext http) =>
        {
            if (!GatewayPayloadParsers.TryParseRewards(body, out var request, out var refusal))
                return RefusalResult(refusal!);
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<RewardApplyRequest, RewardApplyResult>(ActionName.ApplyRewards)
                {
                    ProposalId = $"{ctx.RequestId}:apply-rewards",
                    Payload = request!,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/create-character", async (
            [FromBody] CreateCharacterArgs args,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<CreateCharacterArgs, CreatedCharacterView>(ActionName.CreateCharacter)
                {
                    ProposalId = $"{ctx.RequestId}:create-character",
                    Payload = args,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/allocate-attribute", async (
            [FromBody] AllocateCharacterAttributeArgs args,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<AllocateCharacterAttributeArgs, CharacterSheetView>(ActionName.AllocateCharacterAttribute)
                {
                    ProposalId = $"{ctx.RequestId}:allocate-attribute",
                    Payload = args,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapGet("/character-sheet-history", async (
            string? characterId, string? chatId,
            [FromServices] CharacterSheetHistoryReadPort history, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await history.ReadHistoryAsync(
                new CharacterSheetHistoryQuery(characterId, chatId),
                new ActionGatewayContext(ctx.RequestId, ctx.ChatId, ctx.ChatSessionId, ctx.CampaignId, ctx.EncounterId)
                    .ToOperationContext(OperationSource.Tool));
            return result.Ok
                ? Results.Ok(new { result = result.Value })
                : RefusalResult(result.Refusal!);
        });

        g.MapGet("/character-inventory", async (
            string? characterId, string? chatId,
            [FromServices] CharacterInventoryReadPort inventoryRead, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await inventoryRead.ReadInventoryAsync(
                new CharacterProjectionQuery(characterId, chatId),
                ctx.ToOperationContext(OperationSource.Tool));
            return result.Ok
                ? Results.Ok(new { result = result.Value })
                : RefusalResult(result.Refusal!);
        });

        g.MapGet("/party-experience/{sessionId}", async (
            string sessionId, [FromServices] FusionRpg.Data.Kernel.PartyExperienceStore store) =>
        {
            var state = store.Read(sessionId);
            return state is null ? Results.NotFound() : Results.Ok(new { result = state });
        });

        g.MapPost("/party-experience", async (
            [FromBody] JsonElement body, [FromServices] FusionRpg.Data.Kernel.PartyExperienceStore store, HttpContext http) =>
        {
            if (body.ValueKind != JsonValueKind.Object) return RefusalResult(new Refusal("invalid_payload", "state object is required"));
            var root = JsonNode.Parse(body.GetRawText()) as JsonObject;
            var state = root?["state"] as JsonObject ?? root;
            int? expected = root?["expectedRevision"] is JsonValue ev && ev.TryGetValue<int>(out var er) ? er : null;
            if (state is null) return RefusalResult(new Refusal("invalid_payload", "state object is required"));
            var ctx = ContextOf(http);
            var saved = store.Save(state, expected, ctx.ToOperationContext(OperationSource.Tool));
            return ResultOf(saved);
        });

        g.MapGet("/npc-trade/{campaignId}/{npcId}", async (
            string campaignId, string npcId, [FromServices] FusionRpg.Data.Kernel.NpcTradeHostService host) =>
        {
            var npc = host.ReadNpc(campaignId, npcId);
            return npc is null ? Results.NotFound() : Results.Ok(new { result = npc });
        });

        g.MapPost("/npc-trade", async (
            [FromBody] JsonElement body, [FromServices] FusionRpg.Data.Kernel.NpcTradeHostService host, HttpContext http) =>
        {
            if (body.ValueKind != JsonValueKind.Object) return RefusalResult(new Refusal("invalid_payload", "trade request object is required"));
            var request = JsonNode.Parse(body.GetRawText()) as JsonObject;
            if (request is null) return RefusalResult(new Refusal("invalid_payload", "trade request object is required"));
            var ctx = ContextOf(http);
            var result = host.ExecuteTrade(request, ctx.ToOperationContext(OperationSource.Tool));
            return Results.Ok(new { result });
        });

        g.MapPost("/apply-map-outcome", async (
            [FromBody] MapOutcome args,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<MapOutcome, MapOutcomeResult>(ActionName.ApplyMapOutcome)
                {
                    ProposalId = $"{ctx.RequestId}:apply-map-outcome",
                    Payload = args,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/propose-world-patch", async (
            [FromBody] WorldPatchActionRequest args,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<WorldPatchActionRequest, WorldPatchApplyResult>(ActionName.ProposeWorldPatch)
                {
                    ProposalId = $"{ctx.RequestId}:propose-world-patch",
                    Payload = args,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/propose-defeat-outcome", async (
            [FromBody] ProposeDefeatOutcomeRequest args,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
                {
                    ProposalId = $"{ctx.RequestId}:propose-defeat-outcome",
                    Payload = args,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/create-world-preset", async (
            [FromBody] WorldPreset preset,
            ActionGateway gateway, HttpContext http) =>
        {
            var ctx = ContextOf(http);
            var result = await gateway.ExecuteAsync(
                new ActionProposal<WorldPreset, WorldResolution>(ActionName.CreateWorldPreset)
                {
                    ProposalId = $"{ctx.RequestId}:create-world-preset",
                    Payload = preset,
                    Source = OperationSource.Tool,
                }, ctx);
            return ResultOf(result);
        });

        g.MapPost("/tool", async (
            [FromBody] ToolCallBody body,
            StoryToolGateway tools, HttpContext http) =>
        {
            var ctx = ToolContextOf(http, body);
            var result = await tools.ExecuteAsync(
                new StoryToolCall(body.ToolName ?? "", ParseArgs(body.ToolName, body.Args)), ctx);
            return result switch
            {
                StoryToolCallResult.Value value => Results.Ok(value.Payload),
                StoryToolCallResult.Proposed proposed => Results.Ok(new { receipt = proposed.Receipt }),
                StoryToolCallResult.Refused refused => Results.Json(new { error = refused.Refusal.Message, code = refused.Refusal.Code }, statusCode: 409),
                _ => Results.Problem("unknown tool result"),
            };
        });
    }

    public sealed record ToolCallBody(string? ToolName, JsonElement? Args);

    static ActionGatewayContext ContextOf(HttpContext http) => new(
        RequestId: Header(http, "X-Request-Id") ?? Guid.NewGuid().ToString("N"),
        ChatId: Header(http, "X-Chat-Id"),
        ChatSessionId: Header(http, "X-Chat-Session-Id"),
        CampaignId: Header(http, "X-Campaign-Id"),
        MapInstanceId: Header(http, "X-Map-Instance-Id"),
        EncounterId: Header(http, "X-Encounter-Id"));

    static ToolExecutionContext ToolContextOf(HttpContext http, ToolCallBody body)
    {
        // Scope comes from headers ONLY (M1 residual): payload campaign/session
        // fields must never widen the context — the gateway fail-closes on any
        // payload scope that disagrees with it. `body` is intentionally unused
        // for scope derivation.
        _ = body;
        return new ToolExecutionContext(
            Header(http, "X-Request-Id") ?? Guid.NewGuid().ToString("N"),
            OperationSource.Tool,
            Header(http, "X-Chat-Id"),
            Header(http, "X-Chat-Session-Id"),
            Header(http, "X-Campaign-Id"),
            Header(http, "X-Map-Instance-Id"),
            Header(http, "X-Encounter-Id"));
    }

    static string? Header(HttpContext http, string name) =>
        http.Request.Headers.TryGetValue(name, out var values) ? values.FirstOrDefault() : null;

    static StoryToolArgs ParseArgs(string? toolName, JsonElement? args) => toolName switch
    {
        "manage_party" => Parse<ManagePartyToolArgs>(args),
        "create_character" => Parse<CreateCharacterToolArgs>(args),
        "propose_encounter" => Parse<ProposeEncounterToolArgs>(args),
        "get_character_projection" => Parse<GetCharacterProjectionToolArgs>(args),
        "allocate_attribute" => Parse<AllocateAttributeToolArgs>(args),
        "propose_world_patch" => Parse<ProposeWorldPatchToolArgs>(args),
        "get_story_event" => Parse<GetStoryEventArgs>(args),
        "list_event_definitions" => Parse<ListEventDefinitionsArgs>(args),
        "propose_event_trigger" => Parse<ProposeEventTriggerArgs>(args),
        "propose_defeat_outcome" => Parse<ProposeDefeatOutcomeArgs>(args),
        "create_world_preset" => Parse<CreateWorldPresetToolArgs>(args),
        "list_content_options" => Parse<ListContentOptionsToolArgs>(args),
        "get_fsm_snapshot" => new GetFsmSnapshotToolArgs(),
        "get_party" => new GetPartyToolArgs(),
        "get_map_knowledge" => new GetMapKnowledgeToolArgs(),
        _ => new GetFsmSnapshotToolArgs(),
    };

    static readonly JsonSerializerOptions ToolArgsJson = new() { PropertyNameCaseInsensitive = true };

    static T Parse<T>(JsonElement? args) where T : StoryToolArgs =>
        args is null
            ? throw new ArgumentException("tool args are required")
            : JsonNode.Parse(args.Value.GetRawText())!.Deserialize<T>(ToolArgsJson)!;

    static IResult ResultOf<TResult>(MutationResult<TResult> result) =>
        result.Ok
            ? Results.Ok(new { result = result.Value, receipt = result.Receipt })
            : Results.Json(new { error = result.Refusal!.Message, code = result.Refusal.Code }, statusCode: 409);

    static IResult RefusalResult(Refusal refusal) =>
        Results.Json(new { error = refusal.Message, code = refusal.Code }, statusCode: 409);
}

/// <summary>Composition-root wiring for the gateway plane (kernel + stores + gateway + tools + director).</summary>
public static class GatewayRegistration
{
    public static void AddGatewayServices(this IServiceCollection services, string dataDir, bool inMemory)
    {
        var kernel = new DataKernel(new DataKernelOptions
        {
            Path = inMemory ? ":memory:" : System.IO.Path.Combine(dataDir, "gateway-kernel.db"),
        });
        var flow = new GameFlowStore(kernel);
        var forge = FusionRpg.Core.Content.WorldForgeContentEngine.Create();
        var combatResultApply = new FusionRpg.Data.Kernel.CombatResultApplicationStore(flow, kernel);
        var rewardApply = new FusionRpg.Data.Kernel.RewardApplicationStore(flow, kernel);
        // W10 P0 composition fix: the character gateway consumes the canonical RpgStore
        // registered by Program.cs. Never construct or register a second RpgStore here.
        services.AddSingleton(kernel);
        services.AddSingleton(flow);
        services.AddSingleton(forge);
        services.AddSingleton<CombatResultApplyPort>(combatResultApply);
        services.AddSingleton<RewardApplyPort>(rewardApply);
        services.AddSingleton<FusionRpg.Contracts.CombatResultSheetMutationPort>(sp =>
            new FusionRpg.Data.Kernel.CombatResultSheetMutationAdapter(
                sp.GetRequiredService<DataKernel>(),
                sp.GetRequiredService<FusionRpg.Data.RpgStore>(),
                sp.GetRequiredService<GameFlowStore>()));
        services.AddSingleton(sp => new FusionRpg.Data.Kernel.CharacterCarriedInventoryStore(
            sp.GetRequiredService<DataKernel>()));
        services.AddSingleton(sp => new FusionRpg.Data.Kernel.PartyExperienceStore(
            sp.GetRequiredService<DataKernel>()));
        services.AddSingleton(sp => new FusionRpg.Data.Kernel.NpcTradeHostService(
            sp.GetRequiredService<DataKernel>(),
            sp.GetRequiredService<FusionRpg.Data.Kernel.CharacterCarriedInventoryStore>(),
            sp.GetRequiredService<FusionRpg.Data.RpgStore>(),
            sp.GetRequiredService<GameFlowStore>()));
        services.AddSingleton<FusionRpg.Contracts.RewardSheetMutationPort>(sp =>
            new FusionRpg.Data.Kernel.RewardSheetMutationAdapter(
                sp.GetRequiredService<DataKernel>(),
                sp.GetRequiredService<FusionRpg.Data.RpgStore>(),
                sp.GetRequiredService<GameFlowStore>(),
                sp.GetRequiredService<FusionRpg.Data.Kernel.CharacterCarriedInventoryStore>()));
        services.AddSingleton<FusionRpg.Contracts.CharacterProvenanceStorePort>(
            sp => new FusionRpg.Data.Kernel.CharacterProvenanceStore(sp.GetRequiredService<DataKernel>()));
        services.AddSingleton(sp => new CharacterGatewayService(
            sp.GetRequiredService<FusionRpg.Data.RpgStore>(),
            sp.GetRequiredService<GameFlowStore>(),
            provenance: sp.GetRequiredService<FusionRpg.Contracts.CharacterProvenanceStorePort>(),
            inventory: sp.GetRequiredService<FusionRpg.Data.Kernel.CharacterCarriedInventoryStore>()));
        services.AddSingleton<FusionRpg.Contracts.CharacterCreationCommandPort>(sp => sp.GetRequiredService<CharacterGatewayService>());
        services.AddSingleton<FusionRpg.Contracts.CharacterProjectionReadPort>(sp => sp.GetRequiredService<CharacterGatewayService>());
        services.AddSingleton<FusionRpg.Contracts.CharacterSheetCommandPort>(sp => sp.GetRequiredService<CharacterGatewayService>());
        services.AddSingleton<FusionRpg.Contracts.CharacterSheetHistoryReadPort>(sp => sp.GetRequiredService<CharacterGatewayService>());
        services.AddSingleton<FusionRpg.Contracts.CharacterInventoryReadPort>(sp => sp.GetRequiredService<CharacterGatewayService>());
        services.AddSingleton(sp => new MapLifecycleService(sp.GetRequiredService<GameFlowStore>()));
        services.AddSingleton(sp => new MapGatewayService(
            sp.GetRequiredService<MapLifecycleService>(), sp.GetService<FusionRpg.Contracts.HeroRespawnPort>()));
        services.AddSingleton<FusionRpg.Contracts.MapDefeatOutcomePort>(sp => sp.GetRequiredService<MapGatewayService>());
        services.AddSingleton(sp => new ActionGateway(
            sp.GetRequiredService<GameFlowStore>(),
            sp.GetRequiredService<FusionRpg.Core.Content.WorldForgeContentEngine>(),
            sp.GetRequiredService<CombatResultApplyPort>(),
            sp.GetRequiredService<RewardApplyPort>(),
            sp.GetRequiredService<FusionRpg.Contracts.CharacterCreationCommandPort>(),
            sp.GetRequiredService<FusionRpg.Contracts.CharacterSheetCommandPort>(),
            sp.GetService<FusionRpg.Contracts.MapOutcomePort>(),
            sp.GetService<FusionRpg.Contracts.WorldPatchApplyPort>(),
            sp.GetService<FusionRpg.Contracts.MapDefeatOutcomePort>(),
            sp.GetRequiredService<FusionRpg.Contracts.CombatResultSheetMutationPort>(),
            sp.GetRequiredService<FusionRpg.Contracts.RewardSheetMutationPort>()));
        services.AddSingleton<ActionGatewayPort>(sp => sp.GetRequiredService<ActionGateway>());
        services.AddSingleton(sp => new StoryToolGateway(
            sp.GetRequiredService<ActionGateway>(),
            sp.GetRequiredService<GameFlowStore>(),
            forge: sp.GetRequiredService<FusionRpg.Core.Content.WorldForgeContentEngine>(),
            characterProjection: sp.GetRequiredService<FusionRpg.Contracts.CharacterProjectionReadPort>(),
            mapKnowledge: sp.GetService<FusionRpg.Contracts.MapKnowledgePort>()));
        services.AddSingleton<StoryToolGatewayPort>(sp => sp.GetRequiredService<StoryToolGateway>());
        services.AddSingleton(sp => new Director(sp.GetRequiredService<ActionGateway>()));
        services.AddSingleton<EventPolicyPort, DefaultEventPolicy>();
    }
}
