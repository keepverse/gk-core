using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data.Kernel;

namespace FusionRpg.Server.Gateway;

/// <summary>
/// Story-tool gateway (T4.3): writes are propose-only — every mutating tool
/// becomes an <see cref="ActionProposal{TArgs,TResult}"/> executed by the
/// Action Gateway, never a direct domain write. Read tools resolve scope
/// from the host context and read through the game-flow store / FSM snapshot.
/// </summary>
public sealed class StoryToolGateway : StoryToolGatewayPort
{
    readonly ActionGatewayPort _gateway;
    readonly GameFlowStore _flow;
    readonly Func<string, GameFlowState> _loadState;
    readonly WorldForgeContentEngine? _forge;
    readonly EncounterProposalFlow? _encounterProposal;
    readonly CharacterProjectionReadPort? _characterProjection;
    readonly MapObservationPort? _mapObservation;

    public StoryToolGateway(ActionGatewayPort gateway, GameFlowStore flow, Func<string, GameFlowState>? loadState = null, WorldForgeContentEngine? forge = null, CharacterProjectionReadPort? characterProjection = null, MapObservationPort? mapObservation = null)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _loadState = loadState ?? (id => _flow.GetState());
        _forge = forge;
        _encounterProposal = forge is null ? null : new EncounterProposalFlow(gateway, flow, forge);
        _characterProjection = characterProjection;
        _mapObservation = mapObservation;
    }

    public async Task<StoryToolCallResult> ExecuteAsync(StoryToolCall call, ToolExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(context);
        var gatewayContext = context.ToGatewayContext();

        switch (call.ToolName)
        {
            case "get_fsm_snapshot":
            {
                var state = _loadState(context.CampaignId ?? "");
                var snapshot = GameFlowFsmSnapshotReader.Read(state, context);
                return new StoryToolCallResult.Value(FsmSnapshotNode(snapshot));
            }
            case "get_party":
            {
                var party = _flow.GetPartyForChat(context.ChatSessionId ?? "");
                return party is null
                    ? new StoryToolCallResult.Value(null)
                    : new StoryToolCallResult.Value(PartyNodeOf(party));
            }
            case "get_map_knowledge":
            {
                if (_mapObservation is null)
                    return RefusedTool("domain_port_unavailable", "get_map_knowledge needs MapObservationPort (optional gk-vcmi bridge not loaded)");
                if (string.IsNullOrWhiteSpace(context.CampaignId))
                    return RefusedTool("invalid_args", "get_map_knowledge requires campaign scope");
                var observed = await _mapObservation.ObserveAsync(
                    new MapObservationQuery(context.CampaignId!, context.MapInstanceId),
                    gatewayContext.ToOperationContext(context.Source));
                if (!observed.Ok)
                    return RefusedTool(observed.Refusal!.Code, observed.Refusal.Message);
                var view = observed.Value!;
                var node = new JsonObject
                {
                    ["campaignId"] = context.CampaignId,
                    ["mapInstanceId"] = view.MapInstanceId,
                    ["known"] = true,
                    ["provider"] = view.Provider,
                };
                if (view.Digest is not null) node["digest"] = view.Digest;
                if (view.Snapshot is not null) node["snapshot"] = JsonNode.Parse(view.Snapshot.ToJsonString());
                return new StoryToolCallResult.Value(node);
            }
            case "apply_map_outcome" when call.Args is ApplyMapOutcomeToolArgs outcomeArgs:
            {
                if (string.IsNullOrWhiteSpace(outcomeArgs.Outcome))
                    return RefusedTool("invalid_args", "apply_map_outcome requires an outcome");
                if (string.IsNullOrWhiteSpace(context.CampaignId) || string.IsNullOrWhiteSpace(context.MapInstanceId))
                    return RefusedTool("invalid_args", "apply_map_outcome requires campaign and map scope");
                var proposal = new ActionProposal<MapOutcomeRequest, MapOutcomeResult>(ActionName.ApplyMapOutcome)
                {
                    ProposalId = $"{context.RequestId}:apply-map-outcome",
                    Payload = new MapOutcomeRequest(
                        context.CampaignId!, context.MapInstanceId!, outcomeArgs.Outcome.Trim(),
                        context.ChatSessionId, outcomeArgs.SaveRef),
                    Source = context.Source,
                };
                var result = await _gateway.ExecuteAsync(proposal, gatewayContext);
                return result.Ok
                    ? new StoryToolCallResult.Proposed(result.Receipt!)
                    : new StoryToolCallResult.Refused(result.Refusal!);
            }
            case "manage_party" when call.Args is ManagePartyToolArgs args:
            {
                if (string.IsNullOrWhiteSpace(args.Action))
                    return RefusedTool("invalid_request", "manage_party requires an action");
                var kind = args.Action switch
                {
                    "invite" => PartyCommandKind.InviteMember,
                    "dismiss" => PartyCommandKind.DismissMember,
                    "set_active" => PartyCommandKind.SetMemberActive,
                    "set_leader" => PartyCommandKind.SetLeader,
                    "set_formation" => PartyCommandKind.SetFormation,
                    _ => (PartyCommandKind?)null,
                };
                if (kind is null)
                    return RefusedTool("invalid_request", "manage_party action must be invite|dismiss|set_active|set_leader|set_formation");
                var party = _flow.GetPartyForChat(context.ChatSessionId ?? "");
                if (party is null)
                    return RefusedTool("party_not_found", "no party for this chat session");
                var envelope = new PartyCommandEnvelope(
                    ExpectedRevision: null,
                    Kind: kind.Value,
                    PartyId: party.Id,
                    CharacterId: args.Member,
                    Slots: args.Slot is null ? null : new string?[] { args.Member },
                    Active: args.Action == "set_active" ? true : null);
                var proposal = new ActionProposal<PartyCommandEnvelope, PartyView>(ActionName.ManageParty)
                {
                    ProposalId = $"{context.RequestId}:manage-party",
                    Payload = envelope,
                    Source = context.Source,
                };
                var result = await _gateway.ExecuteAsync(proposal, gatewayContext);
                return result.Ok
                    ? new StoryToolCallResult.Proposed(result.Receipt!)
                    : new StoryToolCallResult.Refused(result.Refusal!);
            }
            case "propose_encounter" when call.Args is ProposeEncounterToolArgs proposalArgs:
            {
                // T6.4: FSM/party scope → W5 EncounterResolutionPort → derived
                // encounter id → request_encounter through the Action Gateway.
                if (_encounterProposal is null)
                    return RefusedTool("action_not_wired",
                        "propose_encounter needs the encounter resolver/content engine (forge not composed)");
                var result = await _encounterProposal.ProposeAsync(proposalArgs, context);
                return result.Ok
                    ? new StoryToolCallResult.Proposed(result.Receipt!)
                    : new StoryToolCallResult.Refused(result.Refusal!);
            }
            case "create_character" when call.Args is CreateCharacterToolArgs charArgs:
            {
                foreach (var (field, raw) in new (string, string?)[] {
                    ("name", charArgs.Name), ("displayName", charArgs.DisplayName), ("concept", charArgs.Concept),
                    ("ancestryHint", charArgs.AncestryHint), ("classHint", charArgs.ClassHint), ("tone", charArgs.Tone) })
                {
                    if (raw is not null && raw.Length > 200)
                        return RefusedTool("invalid_args", $"args.{field}: expected string up to 200 chars");
                }
                if (charArgs.Name is not null && charArgs.Name.Trim().Length == 0)
                    return RefusedTool("invalid_args", "args.name: must be non-empty");
                ChatSessionNode? session = null;
                if (!string.IsNullOrWhiteSpace(context.ChatSessionId))
                {
                    session = _flow.GetChatSession(context.ChatSessionId!);
                    if (session is null)
                        return RefusedTool("chat_session_not_found", $"Chat session \"{context.ChatSessionId}\" not found");
                }
                else if (!string.IsNullOrWhiteSpace(context.ChatId))
                {
                    var matches = _flow.GetState().ChatSessions.Values.Where(s => s.ChatRef.ChatId == context.ChatId).ToList();
                    if (matches.Count == 0)
                        return RefusedTool("chat_session_not_found", $"No chat session for chat \"{context.ChatId}\"");
                    if (matches.Count > 1)
                        return RefusedTool("scope_mismatch", $"Chat \"{context.ChatId}\" belongs to multiple chat sessions (fail closed)");
                    session = matches[0];
                }
                else
                    return RefusedTool("chat_session_required", "create_character requires a chat session context");
                if (!string.IsNullOrWhiteSpace(context.ChatId) && session.ChatRef.ChatId != context.ChatId)
                    return RefusedTool("scope_mismatch",
                        $"context chatId \"{context.ChatId}\" does not match chat session chatId \"{session.ChatRef.ChatId}\" (fail closed)");
                if (!string.IsNullOrWhiteSpace(context.CampaignId) && session.CampaignId != context.CampaignId)
                    return RefusedTool("scope_mismatch",
                        $"context campaignId \"{context.CampaignId}\" does not match chat session campaignId \"{session.CampaignId}\" (fail closed)");
                if (_forge is null)
                    return RefusedTool("domain_port_unavailable", "create_character needs the content engine (forge not composed)");
                var displayName = charArgs.Name?.Trim() is { Length: > 0 } n ? n
                    : charArgs.DisplayName?.Trim() is { Length: > 0 } dn ? dn : "Adventurer";
                var presetSpec = new CharacterCreationPreset(
                    displayName, charArgs.Concept?.Trim(), charArgs.AncestryHint?.Trim(), charArgs.ClassHint?.Trim(), charArgs.Tone?.Trim());
                var resolvedPreset = await _forge.ResolveCharacterPresetAsync(
                    presetSpec, new ContentResolutionContext(
                        context.RequestId, context.CampaignId, context.ChatSessionId, context.MapInstanceId, context.SeedRef));
                if (!resolvedPreset.Ok)
                    return RefusedTool(resolvedPreset.Refusal!.Code, resolvedPreset.Refusal.Message);
                var proposal = new ActionProposal<CreateCharacterArgs, CreatedCharacterView>(ActionName.CreateCharacter)
                {
                    ProposalId = $"{context.RequestId}:create-character",
                    Payload = new CreateCharacterArgs(resolvedPreset.Value!),
                    Source = context.Source,
                };
                var created = await _gateway.ExecuteAsync(proposal, gatewayContext);
                if (!created.Ok || created.Receipt is null)
                    return RefusedTool(created.Refusal?.Code ?? "create_failed", created.Refusal?.Message ?? "character creation failed");
                var characterId = created.Value!.CharacterId;
                // W4 boundary: attachment/party writes go through existing gateway actions,
                // never a direct GameFlowStore write from a story tool.
                if (!session.CharacterIds.Contains(characterId))
                {
                    var attach = await _gateway.ExecuteAsync(
                        new ActionProposal<AttachCharacterArgs, AttachCharacterResult>(ActionName.AttachCharacter)
                        {
                            ProposalId = $"{context.RequestId}:attach",
                            Payload = new AttachCharacterArgs(session.Id, characterId),
                            Source = context.Source,
                        }, gatewayContext with { RequestId = $"{gatewayContext.RequestId}:attach" });
                    if (!attach.Ok)
                        return RefusedTool(attach.Refusal?.Code ?? "attach_failed",
                            attach.Refusal?.Message ?? "character attachment failed");
                }
                var party = _flow.GetPartyForChat(session.Id);
                if (party is not null)
                {
                    if (!party.Members.Any(m => m.CharacterId == characterId))
                    {
                        var invite = await _gateway.ExecuteAsync(
                            new ActionProposal<PartyCommandEnvelope, PartyView>(ActionName.ManageParty)
                            {
                                ProposalId = $"{context.RequestId}:invite-member",
                                Payload = new PartyCommandEnvelope(
                                    ExpectedRevision: null,
                                    Kind: PartyCommandKind.InviteMember,
                                    PartyId: party.Id,
                                    CharacterId: characterId,
                                    Active: true),
                                Source = context.Source,
                            }, gatewayContext with { RequestId = $"{gatewayContext.RequestId}:invite-member" });
                        if (!invite.Ok)
                            return RefusedTool(invite.Refusal?.Code ?? "party_invite_failed",
                                invite.Refusal?.Message ?? "party invite failed");
                    }
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(session.CampaignId))
                        return RefusedTool("campaign_missing", "chat session has no campaign for party creation");
                    var createParty = await _gateway.ExecuteAsync(
                        new ActionProposal<PartyCommandEnvelope, PartyView>(ActionName.ManageParty)
                        {
                            ProposalId = $"{context.RequestId}:create-party",
                            Payload = new PartyCommandEnvelope(
                                ExpectedRevision: null,
                                Kind: PartyCommandKind.CreateParty,
                                PartyId: $"party:{session.Id}",
                                CampaignId: session.CampaignId,
                                ChatSessionId: session.Id,
                                LeaderCharacterId: characterId),
                            Source = context.Source,
                        }, gatewayContext with { RequestId = $"{gatewayContext.RequestId}:create-party" });
                    if (!createParty.Ok)
                        return RefusedTool(createParty.Refusal?.Code ?? "party_create_failed",
                            createParty.Refusal?.Message ?? "party creation failed");
                }
                return new StoryToolCallResult.Proposed(created.Receipt);
            }
            case "create_world_preset" when call.Args is CreateWorldPresetToolArgs presetArgs:
            {
                // W5: wired through the Action Gateway like every other write tool.
                var proposal = new ActionProposal<WorldPreset, WorldResolution>(ActionName.CreateWorldPreset)
                {
                    ProposalId = $"{context.RequestId}:create-world-preset",
                    Payload = presetArgs.Preset,
                    Source = context.Source,
                };
                var result = await _gateway.ExecuteAsync(proposal, gatewayContext);
                return result.Ok
                    ? new StoryToolCallResult.Proposed(result.Receipt!)
                    : new StoryToolCallResult.Refused(result.Refusal!);
            }
            case "list_content_options" when call.Args is ListContentOptionsToolArgs listArgs:
            {
                if (_forge is null)
                    return RefusedTool("action_not_wired", "list_content_options needs the content catalog (forge engine not composed)");
                var listed = await _forge.ListDocumentsAsync(listArgs.Query);
                if (!listed.Ok) return new StoryToolCallResult.Refused(listed.Refusal!);
                var arr = new JsonArray();
                foreach (var info in listed.Value!)
                {
                    var node = new JsonObject
                    {
                        ["kind"] = info.Ref.Kind,
                        ["id"] = info.Ref.Id,
                        ["version"] = info.Ref.Version,
                        ["schemaVersion"] = info.SchemaVersion,
                    };
                    if (info.Ref.Digest is not null) node["digest"] = info.Ref.Digest;
                    if (info.Title is not null) node["title"] = info.Title;
                    arr.Add(node);
                }
                return new StoryToolCallResult.Value(arr);
            }
            case "propose_world_patch" when call.Args is ProposeWorldPatchToolArgs patchArgs:
            {
                if (string.IsNullOrWhiteSpace(patchArgs.PatchId))
                    return RefusedTool("invalid_args", "propose_world_patch requires patchId");
                if (string.IsNullOrWhiteSpace(context.CampaignId))
                    return RefusedTool("invalid_args", "propose_world_patch requires campaign scope");
                var mapId = !string.IsNullOrWhiteSpace(patchArgs.MapInstanceId) ? patchArgs.MapInstanceId : context.MapInstanceId;
                if (string.IsNullOrWhiteSpace(mapId))
                    return RefusedTool("invalid_args", "propose_world_patch requires mapInstanceId scope");
                var proposal = new ActionProposal<WorldPatchActionRequest, WorldPatchActionView>(ActionName.ProposeWorldPatch)
                {
                    ProposalId = $"{context.RequestId}:propose-world-patch",
                    Payload = new WorldPatchActionRequest(
                        context.CampaignId!, mapId!, patchArgs.PatchId.Trim(), patchArgs.Operations, patchArgs.BaseDigest),
                    Source = context.Source,
                };
                var result = await _gateway.ExecuteAsync(proposal, gatewayContext);
                return result.Ok
                    ? new StoryToolCallResult.Proposed(result.Receipt!)
                    : new StoryToolCallResult.Refused(result.Refusal!);
            }
            case "propose_world_patch":
                return RefusedTool("invalid_args", "propose_world_patch args are invalid");
            case "get_character_projection" when call.Args is GetCharacterProjectionToolArgs projectionArgs:
            {
                if (_characterProjection is null)
                    return RefusedTool("domain_port_unavailable", "get_character_projection needs the character projection read port");
                var read = await _characterProjection.ReadCharacterProjectionAsync(
                    new CharacterProjectionQuery(projectionArgs.CharacterId, context.ChatId),
                    gatewayContext.ToOperationContext(context.Source));
                if (!read.Ok)
                    return RefusedTool(read.Refusal!.Code, read.Refusal.Message);
                var view = read.Value!;
                var node = new JsonObject
                {
                    ["characterId"] = view.CharacterId,
                    ["revision"] = view.Revision,
                    ["displayName"] = view.DisplayName,
                };
                if (view.Level is int level) node["level"] = level;
                if (view.ContentDigest is not null) node["contentDigest"] = view.ContentDigest;
                if (view.AutoFilled is not null)
                {
                    var arr = new JsonArray();
                    foreach (var entry in view.AutoFilled)
                    {
                        var e = new JsonObject { ["path"] = entry.Path, ["strategy"] = entry.Strategy switch
                        {
                            AutoFillStrategy.ContentDefault => "content-default",
                            AutoFillStrategy.RulesDefault => "rules-default",
                            AutoFillStrategy.PartyScaling => "party-scaling",
                            AutoFillStrategy.SeededChoice => "seeded-choice",
                            _ => "policy-fallback",
                        } };
                        if (entry.SourceRef is not null)
                            e["sourceRef"] = new JsonObject { ["kind"] = entry.SourceRef.Kind, ["id"] = entry.SourceRef.Id, ["version"] = entry.SourceRef.Version, ["digest"] = entry.SourceRef.Digest };
                        if (entry.Digest is not null) e["digest"] = entry.Digest;
                        arr.Add(e);
                    }
                    node["autoFilled"] = arr;
                }
                if (view.Sheet is { } sheet)
                {
                    var scores = new JsonObject();
                    foreach (var pair in sheet.Scores) scores[pair.Key] = pair.Value;
                    node["sheet"] = new JsonObject
                    {
                        ["revision"] = sheet.Revision,
                        ["scores"] = scores,
                        ["unspentPoints"] = sheet.UnspentPoints,
                        ["hpCurrent"] = sheet.HpCurrent,
                        ["hpMax"] = sheet.HpMax,
                    };
                }
                return new StoryToolCallResult.Value(node);
            }
            case "allocate_attribute" when call.Args is AllocateAttributeToolArgs allocateArgs:
            {
                if (string.IsNullOrWhiteSpace(allocateArgs.AttributeId))
                    return RefusedTool("invalid_args", "allocate_attribute requires attributeId");
                if (allocateArgs.Points <= 0)
                    return RefusedTool("invalid_args", "allocate_attribute requires positive points");
                var proposal = new ActionProposal<AllocateCharacterAttributeArgs, CharacterSheetView>(ActionName.AllocateCharacterAttribute)
                {
                    ProposalId = $"{context.RequestId}:allocate-attribute",
                    Payload = new AllocateCharacterAttributeArgs(
                        allocateArgs.CharacterId, allocateArgs.AttributeId.Trim(), allocateArgs.Points, allocateArgs.ExpectedRevision),
                    Source = context.Source,
                };
                var result = await _gateway.ExecuteAsync(proposal, gatewayContext);
                return result.Ok
                    ? new StoryToolCallResult.Proposed(result.Receipt!)
                    : new StoryToolCallResult.Refused(result.Refusal!);
            }
            case "propose_defeat_outcome" when call.Args is ProposeDefeatOutcomeArgs defeatArgs:
            {
                if (string.IsNullOrWhiteSpace(context.CampaignId) || string.IsNullOrWhiteSpace(defeatArgs.DefeatEventId))
                    return RefusedTool("invalid_args", "propose_defeat_outcome requires campaign scope and defeatEventId");
                var proposal = new ActionProposal<ProposeDefeatOutcomeRequest, ProposeDefeatOutcomeResult>(ActionName.ProposeDefeatOutcome)
                {
                    ProposalId = $"{context.RequestId}:propose-defeat-outcome",
                    Payload = new ProposeDefeatOutcomeRequest(
                        context.CampaignId!, context.MapInstanceId, defeatArgs.DefeatEventId.Trim(),
                        defeatArgs.Outcome, defeatArgs.Reason, context.ChatSessionId),
                    Source = context.Source,
                };
                var result = await _gateway.ExecuteAsync(proposal, gatewayContext);
                return result.Ok
                    ? new StoryToolCallResult.Proposed(result.Receipt!)
                    : new StoryToolCallResult.Refused(result.Refusal!);
            }
            case "propose_defeat_outcome":
                return RefusedTool("invalid_args", "propose_defeat_outcome args are invalid");
            case "get_story_event":
            case "list_event_definitions":
            case "propose_event_trigger":
                return RefusedTool("action_not_wired", $"{call.ToolName} lands with the story-event domain (W8 snapshot services)");
            default:
                return RefusedTool("invalid_request", $"Unknown story tool \"{call.ToolName}\"");
        }
    }

    static StoryToolCallResult RefusedTool(string code, string message) =>
        new StoryToolCallResult.Refused(new Refusal(code, message));

    static JsonObject FsmSnapshotNode(FsmSnapshot snapshot) => new()
    {
        ["schemaVersion"] = snapshot.SchemaVersion,
        ["campaignId"] = snapshot.CampaignId,
        ["campaignState"] = snapshot.CampaignState?.ToString(),
        ["chatSessionId"] = snapshot.ChatSessionId,
        ["chatSessionState"] = snapshot.ChatSessionState?.ToString(),
        ["activeMapInstanceId"] = snapshot.ActiveMapInstanceId,
        ["clockTurn"] = snapshot.ClockTurn is null ? null : JsonValue.Create(snapshot.ClockTurn.Value),
    };

    static JsonObject PartyNodeOf(PartyNode party)
    {
        var members = new JsonArray();
        foreach (var member in party.Members)
        {
            members.Add(new JsonObject
            {
                ["characterId"] = member.CharacterId,
                ["role"] = member.Role.ToString(),
                ["active"] = member.Active,
                ["control"] = member.Control.ToString(),
                ["status"] = member.Status.ToString(),
            });
        }
        return new JsonObject
        {
            ["partyId"] = party.Id,
            ["campaignId"] = party.CampaignId,
            ["revision"] = party.Revision,
            ["members"] = members,
            ["leaderCharacterId"] = party.LeaderCharacterId is null ? null : JsonValue.Create(party.LeaderCharacterId),
        };
    }
}

/// <summary>
/// Reads the W1 <see cref="FsmSnapshot"/> projection from game-flow state —
/// the first real reader backing the snapshot port (T4.3).
/// </summary>
public static class GameFlowFsmSnapshotReader
{
    public static FsmSnapshot Read(GameFlowState state, ToolExecutionContext context)
    {
        ChatSessionNode? session = null;
        if (context.ChatSessionId is not null)
            state.ChatSessions.TryGetValue(context.ChatSessionId, out session);
        if (session is null && context.ChatId is not null)
        {
            // fall back to the session bound to this chat id, if any
            session = state.ChatSessions.Values.FirstOrDefault(s => s.ChatRef.ChatId == context.ChatId);
        }
        var campaignId = context.CampaignId ?? session?.CampaignId;
        CampaignNode? campaign = campaignId is not null && state.Campaigns.TryGetValue(campaignId, out var c) ? c : null;
        var binding = session is not null && state.Authorities.TryGetValue(session.Id, out var b) ? b : null;
        return new FsmSnapshot(
            SchemaVersion: 1,
            CampaignId: campaign?.Id ?? session?.CampaignId ?? context.CampaignId ?? "",
            CampaignState: campaign?.State,
            ChatId: session?.ChatRef.ChatId ?? context.ChatId,
            ChatSessionId: session?.Id ?? context.ChatSessionId,
            ChatSessionState: session?.State,
            Authority: binding is null ? null : AuthorityView(binding.Holder),
            ActiveMapInstanceId: session?.ActiveMapInstanceId,
            MapInstanceState: session?.ActiveMapInstanceId is { } mapId && state.MapInstances.TryGetValue(mapId, out var map) ? map.State : null,
            ActiveEncounterId: binding?.Holder is AuthorityHolder.Encounter enc ? enc.EncounterId : null,
            CurrentWorldNodeId: CurrentNodeOf(state, session),
            ClockTurn: campaign?.ClockTurn,
            AttachedCharacterIds: session?.CharacterIds);
    }

    static string? CurrentNodeOf(GameFlowState state, ChatSessionNode? session)
    {
        if (session is null) return null;
        var worldMap = state.WorldMaps.Values.FirstOrDefault(m => m.ChatSessionId == session.Id);
        return worldMap?.CurrentNodeId;
    }

    static FsmAuthorityView AuthorityView(AuthorityHolder holder) => holder switch
    {
        AuthorityHolder.MapInstance m => new FsmAuthorityView(FsmAuthorityKind.MapInstance, MapInstanceId: m.MapInstanceId),
        AuthorityHolder.Encounter e => new FsmAuthorityView(FsmAuthorityKind.Encounter, EncounterId: e.EncounterId),
        AuthorityHolder.Marinara => new FsmAuthorityView(FsmAuthorityKind.Marinara),
        AuthorityHolder.Suspended => new FsmAuthorityView(FsmAuthorityKind.Suspended),
        _ => new FsmAuthorityView(FsmAuthorityKind.None),
    };
}
