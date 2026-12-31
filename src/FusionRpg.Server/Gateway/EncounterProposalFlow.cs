using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data.Kernel;

namespace FusionRpg.Server.Gateway;

/// <summary>
/// T6.4 encounter proposal seam: prepares FSM/party scope from the host
/// context, resolves the encounter spec through the W5 EncounterResolutionPort,
/// derives the deterministic encounter id and requests the encounter through
/// the W4 Action Gateway. Read/precondition refusals mirror blueprint
/// `gm-machine/src/director-encounter.ts` + `director.ts proposeEncounter`.
/// </summary>
public sealed class EncounterProposalFlow
{
    static readonly HashSet<string> Intents = new(StringComparer.Ordinal) { "hunt", "travel", "ambush", "story" };

    readonly ActionGatewayPort _gateway;
    readonly GameFlowStore _flow;
    readonly EncounterResolutionPort _resolver;

    public EncounterProposalFlow(ActionGatewayPort gateway, GameFlowStore flow, EncounterResolutionPort resolver)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    }

    public async Task<MutationResult<ProposedEncounterResult>> ProposeAsync(
        ProposeEncounterToolArgs args, ToolExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(context.RequestId))
            return Refused("invalid_request", "requestId must be a non-empty string");
        if (args.Intent is not null && !Intents.Contains(args.Intent))
            return Refused("invalid_request",
                "Encounter intent must be one of \"hunt\", \"travel\", \"ambush\", \"story\"",
                ("intent", JsonValue.Create(args.Intent)));
        if (context.ChatSessionId is null && context.ChatId is null && context.CampaignId is null)
        {
            return Refused("encounter_scope_missing",
                "propose_encounter needs chatSessionId, chatId or campaignId in the operation context",
                ("requestId", JsonValue.Create(context.RequestId)));
        }

        var state = _flow.GetState();
        var fsm = GameFlowFsmSnapshotReader.Read(state, context);
        if (string.IsNullOrWhiteSpace(fsm.CampaignId) || !state.Campaigns.ContainsKey(fsm.CampaignId))
        {
            return Refused("campaign_not_found", $"Campaign \"{fsm.CampaignId}\" not found",
                ("campaignId", JsonValue.Create(fsm.CampaignId)));
        }
        if (context.CampaignId is not null && fsm.CampaignId != context.CampaignId)
            return ScopeMismatch("campaignId", context.CampaignId, fsm.CampaignId, "fsmSnapshot");
        if (context.ChatSessionId is not null && fsm.ChatSessionId is not null && fsm.ChatSessionId != context.ChatSessionId)
            return ScopeMismatch("chatSessionId", context.ChatSessionId, fsm.ChatSessionId, "fsmSnapshot");
        if (context.ChatId is not null && fsm.ChatId is not null && fsm.ChatId != context.ChatId)
            return ScopeMismatch("chatId", context.ChatId, fsm.ChatId, "fsmSnapshot");
        var activeMapInstanceId = fsm.ActiveMapInstanceId;
        if (context.MapInstanceId is not null && activeMapInstanceId is not null && context.MapInstanceId != activeMapInstanceId)
            return ScopeMismatch("mapInstanceId", context.MapInstanceId, activeMapInstanceId, "fsmSnapshot");

        var mapTriggered = context.MapInstanceId is not null || activeMapInstanceId is not null;
        var sourceKind = mapTriggered ? "map_instance" : "standalone";

        if (fsm.CampaignState is { } campaignState && campaignState != FsmCampaignState.Active)
        {
            return Refused("campaign_not_active",
                $"Campaign \"{fsm.CampaignId}\" is \"{StateName(campaignState)}\"; encounters require an active campaign",
                ("campaignId", JsonValue.Create(fsm.CampaignId)), ("campaignState", JsonValue.Create(StateName(campaignState))));
        }
        if (fsm.ChatSessionState == FsmChatSessionState.Closed)
        {
            return Refused("chat_session_closed", "Chat session is closed; cannot propose an encounter",
                ("chatSessionId", fsm.ChatSessionId is null ? null : JsonValue.Create(fsm.ChatSessionId)));
        }
        if (fsm.ActiveEncounterId is not null || fsm.Authority?.Kind == FsmAuthorityKind.Encounter)
        {
            var activeEncounterId = fsm.ActiveEncounterId ?? fsm.Authority?.EncounterId;
            return Refused("encounter_already_active",
                $"Encounter \"{activeEncounterId}\" is already active for campaign \"{fsm.CampaignId}\"",
                ("campaignId", JsonValue.Create(fsm.CampaignId)),
                ("activeEncounterId", activeEncounterId is null ? null : JsonValue.Create(activeEncounterId)));
        }
        if (mapTriggered)
        {
            if (activeMapInstanceId is null)
            {
                return Refused("map_not_active",
                    "A map-instance encounter was requested but the FSM snapshot has no active map instance",
                    ("campaignId", JsonValue.Create(fsm.CampaignId)));
            }
            if (fsm.MapInstanceState is FsmMapInstanceState.Suspended or FsmMapInstanceState.Completed or FsmMapInstanceState.Abandoned)
            {
                return Refused("map_not_active",
                    $"Map instance \"{activeMapInstanceId}\" is \"{StateName(fsm.MapInstanceState.Value)}\" and cannot start an encounter",
                    ("mapInstanceId", JsonValue.Create(activeMapInstanceId)),
                    ("mapInstanceState", JsonValue.Create(StateName(fsm.MapInstanceState.Value))));
            }
            if (fsm.Authority is not null && fsm.Authority.Kind != FsmAuthorityKind.MapInstance)
            {
                return Refused("map_authority_unavailable",
                    $"FSM authority is \"{AuthorityName(fsm.Authority.Kind)}\", not \"mapInstance\"; cannot start a map encounter",
                    ("authorityKind", JsonValue.Create(AuthorityName(fsm.Authority.Kind))),
                    ("mapInstanceId", JsonValue.Create(activeMapInstanceId)));
            }
            if (fsm.Authority?.MapInstanceId is not null && fsm.Authority.MapInstanceId != activeMapInstanceId)
            {
                return Refused("encounter_scope_mismatch",
                    $"FSM authority mapInstanceId \"{fsm.Authority.MapInstanceId}\" does not match activeMapInstanceId \"{activeMapInstanceId}\"",
                    ("field", JsonValue.Create("mapInstanceId")),
                    ("authorityMapInstanceId", JsonValue.Create(fsm.Authority.MapInstanceId)),
                    ("activeMapInstanceId", JsonValue.Create(activeMapInstanceId)));
            }
        }

        var chatSessionId = fsm.ChatSessionId ?? context.ChatSessionId;
        var partyNode = chatSessionId is not null ? _flow.GetPartyForChat(chatSessionId) : null;
        partyNode ??= state.Parties.Values.FirstOrDefault(p => p.CampaignId == fsm.CampaignId);
        if (partyNode is null)
        {
            return Refused("party_missing",
                $"No party found for chat session \"{chatSessionId ?? "(none)"}\" / campaign \"{fsm.CampaignId}\"; create or attach a party before proposing an encounter",
                ("campaignId", JsonValue.Create(fsm.CampaignId)),
                ("chatSessionId", chatSessionId is null ? null : JsonValue.Create(chatSessionId)));
        }
        if (partyNode.CampaignId != fsm.CampaignId)
        {
            return Refused("encounter_scope_mismatch",
                $"Party campaignId \"{partyNode.CampaignId}\" does not match FSM campaignId \"{fsm.CampaignId}\"",
                ("field", JsonValue.Create("campaignId")),
                ("partyCampaignId", JsonValue.Create(partyNode.CampaignId)),
                ("campaignId", JsonValue.Create(fsm.CampaignId)));
        }
        if (chatSessionId is not null && partyNode.ChatSessionId is not null && partyNode.ChatSessionId != chatSessionId)
        {
            return Refused("encounter_scope_mismatch",
                $"Party chatSessionId \"{partyNode.ChatSessionId}\" does not match FSM chatSessionId \"{chatSessionId}\"",
                ("field", JsonValue.Create("chatSessionId")),
                ("partyChatSessionId", JsonValue.Create(partyNode.ChatSessionId)),
                ("chatSessionId", JsonValue.Create(chatSessionId)));
        }

        var sourceRef = mapTriggered ? activeMapInstanceId : (chatSessionId ?? context.ChatId);
        var hints = args.Intent is null && args.Hint is null
            ? null
            : new EncounterHints(args.Intent, BiomeHint: args.Hint);
        var resolutionRequest = new ForgeEncounterResolutionRequest(
            context.RequestId,
            sourceKind,
            fsm,
            GatewayViews.PartyViewOf(partyNode),
            SourceRef: sourceRef,
            MapObservation: null,
            Hints: hints,
            SeedRef: context.SeedRef);
        var resolved = await _resolver.ResolveAsync(resolutionRequest);
        if (!resolved.Ok) return MutationResult<ProposedEncounterResult>.Refused(resolved.Refusal!, null);
        var spec = resolved.Value!;
        if (string.IsNullOrWhiteSpace(spec.SpecDigest) || string.IsNullOrWhiteSpace(spec.SeedRef))
        {
            return Refused("encounter_resolution_invalid",
                "Encounter resolver returned a spec without seedRef/specDigest; refusing to build a non-deterministic encounter",
                ("requestId", JsonValue.Create(context.RequestId)));
        }

        var encounterId = DeriveEncounterId(fsm.CampaignId, context.RequestId, spec.SpecDigest);
        var requestArgs = new RequestEncounterArgs(
            encounterId,
            fsm.CampaignId,
            sourceKind,
            ChatSessionId: chatSessionId,
            MapInstanceId: activeMapInstanceId,
            SourceRef: sourceRef,
            SpecDigest: spec.SpecDigest);
        var gatewayContext = new ActionGatewayContext(
            context.RequestId,
            context.ChatId,
            chatSessionId,
            fsm.CampaignId,
            activeMapInstanceId,
            encounterId,
            context.SeedRef);
        return await _gateway.ExecuteAsync(
            new ActionProposal<RequestEncounterArgs, ProposedEncounterResult>(ActionName.RequestEncounter)
            {
                ProposalId = $"{context.RequestId}:request-encounter",
                Payload = requestArgs,
                Source = context.Source,
            },
            gatewayContext);
    }

    /// <summary>Deterministic encounter identity: campaign + request + resolved spec digest (24 hex chars).</summary>
    public static string DeriveEncounterId(string campaignId, string requestId, string specDigest)
    {
        using var sha = SHA256.Create();
        var hex = Convert.ToHexString(sha.ComputeHash(
            Encoding.UTF8.GetBytes($"{campaignId}|{requestId}|{specDigest}"))).ToLowerInvariant();
        return $"encounter:{hex[..24]}";
    }

    static MutationResult<ProposedEncounterResult> ScopeMismatch(
        string field, string contextValue, string actualValue, string source) =>
        Refused("encounter_scope_mismatch",
            $"OperationContext.{field} \"{contextValue}\" does not match {source}.{field} \"{actualValue}\"",
            ("field", JsonValue.Create(field)),
            ("contextValue", JsonValue.Create(contextValue)),
            ("actualValue", JsonValue.Create(actualValue)),
            ("source", JsonValue.Create(source)));

    static MutationResult<ProposedEncounterResult> Refused(
        string code, string message, params (string Key, JsonNode? Value)[] details)
    {
        Dictionary<string, JsonNode?>? map = null;
        if (details.Length > 0)
        {
            map = new Dictionary<string, JsonNode?>();
            foreach (var (key, value) in details) map[key] = value;
        }
        return MutationResult<ProposedEncounterResult>.Refused(new Refusal(code, message, map), null);
    }

    static string StateName(FsmCampaignState state) => state switch
    {
        FsmCampaignState.Created => "created",
        FsmCampaignState.Active => "active",
        FsmCampaignState.Suspended => "suspended",
        _ => "ended",
    };

    static string StateName(FsmMapInstanceState state) => state switch
    {
        FsmMapInstanceState.Defined => "defined",
        FsmMapInstanceState.Preparing => "preparing",
        FsmMapInstanceState.RunningVcmi => "running_vcmi",
        FsmMapInstanceState.Suspended => "suspended",
        FsmMapInstanceState.Completed => "completed",
        _ => "abandoned",
    };

    static string AuthorityName(FsmAuthorityKind kind) => kind switch
    {
        FsmAuthorityKind.Marinara => "marinara",
        FsmAuthorityKind.MapInstance => "mapInstance",
        FsmAuthorityKind.Encounter => "encounter",
        FsmAuthorityKind.Suspended => "suspended",
        _ => "none",
    };
}
