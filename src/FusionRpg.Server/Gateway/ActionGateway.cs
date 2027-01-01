using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Core.GameFlow;
using FusionRpg.Core.MapBridge;
using FusionRpg.Data.Kernel;

namespace FusionRpg.Server.Gateway;

/// <summary>
/// Server command layer (D8): the single execution boundary proposals cross
/// into canonical domains. Implemented actions delegate to the game-flow
/// host on the W2 kernel (W3); deferred registry entries refuse by name with
/// their owning wave. There is no second executor path anywhere in Server.
/// </summary>
public sealed class ActionGateway : ActionGatewayPort
{
    readonly GameFlowStore _flow;
    readonly WorldForgeContentEngine _forge;
    readonly CombatResultApplyPort? _combatResultApply;
    readonly RewardApplyPort? _rewardApply;
    readonly CharacterCreationCommandPort? _characterCreation;
    readonly CharacterSheetCommandPort? _characterSheet;
    readonly MapOutcomePort? _mapOutcome;
    readonly WorldPatchApplyPort? _worldPatch;
    readonly MapDefeatOutcomePort? _mapDefeat;
    readonly CombatResultSheetMutationPort? _combatSheetMutation;
    readonly RewardSheetMutationPort? _rewardSheetMutation;

    public ActionGateway(
        GameFlowStore flow,
        WorldForgeContentEngine? forge = null,
        CombatResultApplyPort? combatResultApply = null,
        RewardApplyPort? rewardApply = null,
        CharacterCreationCommandPort? characterCreation = null,
        CharacterSheetCommandPort? characterSheet = null,
        MapOutcomePort? mapOutcome = null,
        WorldPatchApplyPort? worldPatch = null,
        MapDefeatOutcomePort? mapDefeat = null,
        CombatResultSheetMutationPort? combatSheetMutation = null,
        RewardSheetMutationPort? rewardSheetMutation = null)
    {
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _forge = forge ?? WorldForgeContentEngine.Create();
        _combatResultApply = combatResultApply;
        _rewardApply = rewardApply;
        _characterCreation = characterCreation;
        _characterSheet = characterSheet;
        _mapOutcome = mapOutcome;
        _worldPatch = worldPatch;
        _mapDefeat = mapDefeat;
        _combatSheetMutation = combatSheetMutation;
        _rewardSheetMutation = rewardSheetMutation;
    }

    public Task<MutationResult<TResult>> ExecuteAsync<TArgs, TResult>(
        ActionProposal<TArgs, TResult> proposal, ActionGatewayContext context)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(context);
        return ExecuteCore(proposal, context);
    }

    async Task<MutationResult<TResult>> ExecuteCore<TArgs, TResult>(
        ActionProposal<TArgs, TResult> proposal, ActionGatewayContext context)
    {
        if (string.IsNullOrWhiteSpace(proposal.ProposalId))
            return Refused<TResult>("invalid_request", "proposalId must be a non-empty string");
        if (string.IsNullOrWhiteSpace(context.RequestId))
            return Refused<TResult>("invalid_request", "requestId must be a non-empty string");
        if (proposal.Payload is null)
            return Refused<TResult>("invalid_request", "proposal payload is required");

        if (DeferredActions.OwnerWaveOf(proposal.Action) is { } ownerWave)
        {
            return Refused<TResult>("action_not_wired",
                $"Action \"{ActionNames.Of(proposal.Action)}\" is not wired yet; its domain port lands in {ownerWave}",
                ("action", ActionNames.Of(proposal.Action)), ("ownerWave", ownerWave));
        }

        return proposal.Action switch
        {
            ActionName.AttachCharacter => Attach<TResult>(proposal, (AttachCharacterArgs)(object)proposal.Payload!, context),
            ActionName.ManageParty => ManageParty<TResult>(proposal, (PartyCommandEnvelope)(object)proposal.Payload!, context),
            ActionName.RequestEncounter => RequestEncounter<TResult>(proposal, (RequestEncounterArgs)(object)proposal.Payload!, context),
            ActionName.EndEncounter => EndEncounter<TResult>(proposal, (EndEncounterArgs)(object)proposal.Payload!, context),
            ActionName.CreateWorldPreset => CreateWorldPreset<TResult>(proposal, (WorldPreset)(object)proposal.Payload!, context),
            ActionName.CreateCharacter => CreateCharacter<TResult>(proposal, (CreateCharacterArgs)(object)proposal.Payload!, context),
            ActionName.AllocateCharacterAttribute => AllocateCharacterAttribute<TResult>(proposal, (AllocateCharacterAttributeArgs)(object)proposal.Payload!, context),
            ActionName.ApplyCombatResult => ApplyCombatResult<TResult>(proposal, (CombatResultApplyRequest)(object)proposal.Payload!, context),
            ActionName.ApplyRewards => ApplyRewards<TResult>(proposal, (RewardApplyRequest)(object)proposal.Payload!, context),
            ActionName.ApplyMapOutcome => ApplyMapOutcome<TResult>(proposal, (MapOutcome)(object)proposal.Payload!, context),
            ActionName.ProposeWorldPatch => ProposeWorldPatch<TResult>(proposal, (WorldPatchActionRequest)(object)proposal.Payload!, context),
            ActionName.ProposeDefeatOutcome => ProposeDefeatOutcome<TResult>(proposal, (ProposeDefeatOutcomeRequest)(object)proposal.Payload!, context),
            _ => Refused<TResult>("invalid_request", $"Unknown action \"{ActionNames.Of(proposal.Action)}\""),
        };
    }

    MutationResult<TResult> CreateCharacter<TResult>(ActionProposalBase proposal, CreateCharacterArgs args, ActionGatewayContext context)
    {
        if (_characterCreation is null)
            return Refused<TResult>("domain_port_unavailable",
                "domain port \"characterCreation\" is unavailable for create_character",
                ("action", ActionNames.Of(ActionName.CreateCharacter)), ("port", "characterCreation"));
        if (args.Preset is null || string.IsNullOrWhiteSpace(args.Preset.DisplayName))
            return Refused<TResult>("invalid_payload", "create_character requires a resolved preset with displayName");
        var result = _characterCreation is CharacterGatewayService concrete
            ? concrete.CreateCharacterAsync(args, context.ToOperationContext(proposal.Source)).GetAwaiter().GetResult()
            : _characterCreation.CreateCharacterAsync(args.Preset, context.ToOperationContext(proposal.Source)).GetAwaiter().GetResult();
        if (!result.Ok) return MutationResult<TResult>.Refused(result.Refusal!, result.Receipt);
        var value = (TResult)(object)result.Value!;
        return result.Status == MutationStatus.Replayed
            ? MutationResult<TResult>.Replayed(value, result.Receipt!)
            : MutationResult<TResult>.Committed(value, result.Receipt!);
    }

    MutationResult<TResult> AllocateCharacterAttribute<TResult>(
        ActionProposalBase proposal, AllocateCharacterAttributeArgs args, ActionGatewayContext context)
    {
        if (_characterSheet is null)
            return Refused<TResult>("domain_port_unavailable",
                "domain port \"characterSheet\" is unavailable for allocate_character_attribute",
                ("action", ActionNames.Of(ActionName.AllocateCharacterAttribute)), ("port", "characterSheet"));
        if (args is null || string.IsNullOrWhiteSpace(args.AttributeId))
            return Refused<TResult>("invalid_payload", "allocate_character_attribute requires attributeId");
        if (args.Points <= 0)
            return Refused<TResult>("invalid_payload", "allocate_character_attribute requires positive points");
        var result = _characterSheet.AllocateAttributeAsync(
            args, context.ToOperationContext(proposal.Source)).GetAwaiter().GetResult();
        if (!result.Ok) return MutationResult<TResult>.Refused(result.Refusal!, result.Receipt);
        var value = (TResult)(object)result.Value!;
        return result.Status == MutationStatus.Replayed
            ? MutationResult<TResult>.Replayed(value, result.Receipt!)
            : MutationResult<TResult>.Committed(value, result.Receipt!);
    }

    static MutationResult<TResult> FromDomainResult<TDomain, TResult>(MutationResult<TDomain> result)
    {
        if (!result.Ok) return MutationResult<TResult>.Refused(result.Refusal!, result.Receipt);
        var value = (TResult)(object)result.Value!;
        return result.Status == MutationStatus.Replayed
            ? MutationResult<TResult>.Replayed(value, result.Receipt!)
            : MutationResult<TResult>.Committed(value, result.Receipt!);
    }

    static JsonNode? CloneNode(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    MutationResult<TResult> ApplyMapOutcome<TResult>(
        ActionProposalBase proposal, MapOutcome outcome, ActionGatewayContext context)
    {
        if (_mapOutcome is null)
            return Refused<TResult>("domain_port_unavailable",
                "domain port \"mapOutcome\" is unavailable for apply_map_outcome",
                ("action", ActionNames.Of(ActionName.ApplyMapOutcome)), ("port", "mapOutcome"));
        if (outcome is null || string.IsNullOrWhiteSpace(outcome.MapInstanceId) || !MapLifecycleCore.IsValidOutcomeKind(outcome.Outcome))
            return Refused<TResult>("invalid_payload", "apply_map_outcome requires mapInstanceId and outcome cleared|defeated|fled|abandoned|unchanged");
        if (string.IsNullOrWhiteSpace(context.CampaignId))
            return Refused<TResult>("scope_mismatch", "context campaignId is required for apply_map_outcome (fail closed)");
        if (string.IsNullOrWhiteSpace(context.MapInstanceId))
            return Refused<TResult>("scope_mismatch", "context mapInstanceId is required for apply_map_outcome (fail closed)");
        if (context.MapInstanceId != outcome.MapInstanceId)
            return ScopeMismatch<TResult>("mapInstanceId", context.MapInstanceId, outcome.MapInstanceId);
        if (!string.IsNullOrWhiteSpace(outcome.EncounterId)
            && (string.IsNullOrWhiteSpace(context.EncounterId) || context.EncounterId != outcome.EncounterId))
            return Refused<TResult>("scope_mismatch",
                $"payload encounterId \"{outcome.EncounterId}\" does not match context encounterId \"{context.EncounterId ?? "(missing)"}\" (fail closed)");
        var result = _mapOutcome.ApplyOutcomeAsync(outcome, context.ToOperationContext(proposal.Source))
            .GetAwaiter().GetResult();
        return FromDomainResult<MapOutcomeResult, TResult>(result);
    }

    static IReadOnlyDictionary<string, JsonNode?>? RefusalDetailsOf(JsonObject refused)
    {
        if (refused["refusal"] is not JsonObject refusal || refusal["details"] is not JsonObject details) return null;
        return details.ToDictionary(pair => pair.Key, pair => pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString()));
    }

    MutationResult<TResult> ProposeWorldPatch<TResult>(
        ActionProposalBase proposal, WorldPatchActionRequest request, ActionGatewayContext context)
    {
        if (string.IsNullOrWhiteSpace(context.CampaignId) || string.IsNullOrWhiteSpace(context.ChatId)
            || string.IsNullOrWhiteSpace(context.MapInstanceId))
            return Refused<TResult>("scope_mismatch",
                "propose_world_patch requires context campaignId, chatId and mapInstanceId (fail closed)");
        var operationContext = context.ToOperationContext(proposal.Source);
        var validated = WorldPatchCore.ValidateAuthoringProposal(operationContext, request?.Ops);
        if (!(validated["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var valid) && valid))
        {
            var refusal = validated["refusal"] as JsonObject ?? new JsonObject();
            var details = RefusalDetailsOf(validated);
            return MutationResult<TResult>.Refused(
                new Refusal(StrOf(refusal["code"]), StrOf(refusal["message"]), details), null);
        }
        // Bridge preflight contract: map exists/running, campaign matches, no active encounter
        // on the map/chat, and map authority (when bound) is the map instance holder.
        var flowState = _flow.GetState();
        if (!flowState.MapInstances.TryGetValue(context.MapInstanceId!, out var map))
            return Refused<TResult>("map_not_found", $"Map instance \"{context.MapInstanceId}\" not found");
        if (map.CampaignId != context.CampaignId)
            return Refused<TResult>("campaign_mismatch",
                $"Map instance \"{context.MapInstanceId}\" belongs to campaign \"{map.CampaignId}\", not \"{context.CampaignId}\"");
        if (map.State != FsmMapInstanceState.RunningVcmi)
            return Refused<TResult>("map_not_ready",
                $"VCMI map runtime is not active (state {MapLifecycleCore.Wire(map.State)})",
                ("mapInstanceId", context.MapInstanceId));
        var activeEncounter = flowState.Encounters.Values.FirstOrDefault(entry =>
            entry.State == EncounterState.Active
            && (entry.MapInstanceId == context.MapInstanceId
                || (context.ChatSessionId is not null && entry.ChatSessionId == context.ChatSessionId)));
        if (activeEncounter is not null)
            return Refused<TResult>("encounter_active",
                $"Cannot apply a VCMI world patch while encounter \"{activeEncounter.Id}\" is active",
                ("encounterId", activeEncounter.Id));
        if (context.ChatSessionId is not null && flowState.Authorities.TryGetValue(context.ChatSessionId, out var binding)
            && binding.Holder is not AuthorityHolder.MapInstance)
            return Refused<TResult>("authority_not_map", "Map authority is not held by the map instance",
                ("holder", binding.Holder.Kind.ToString().ToLowerInvariant()));
        if (_worldPatch is null)
            return Refused<TResult>("domain_port_unavailable",
                "domain port \"worldPatch\" is unavailable for propose_world_patch (optional gk-vcmi bridge not loaded)",
                ("action", ActionNames.Of(ActionName.ProposeWorldPatch)), ("port", "worldPatch"));
        var ops = request?.Ops as JsonArray ?? new JsonArray();
        var opList = ops.OfType<JsonObject>().Select(o => (JsonObject)JsonNode.Parse(o.ToJsonString())!).ToList();
        var hashInput = new JsonObject
        {
            ["action"] = "apply_world_patch",
            ["source"] = "world_sim",
            ["expectedRevision"] = proposal.ExpectedRevision is long er ? JsonValue.Create(er) : null,
            ["payload"] = new JsonObject
            {
                ["chatId"] = context.ChatId,
                ["ops"] = JsonNode.Parse(ops.ToJsonString()),
            },
        };
        var intentHash = WorldPatchCore.HashIntent(hashInput);
        var bridgeRequest = new WorldPatchValidatedRequest(
            context.RequestId, "apply_world_patch", "world_sim", context.ChatId!, context.MapInstanceId!,
            opList, intentHash, proposal.ExpectedRevision);
        var applied = _worldPatch.ApplyWorldPatchAsync(bridgeRequest, operationContext).GetAwaiter().GetResult();
        return FromDomainResult<WorldPatchApplyResult, TResult>(applied);
    }

    MutationResult<TResult> ProposeDefeatOutcome<TResult>(
        ActionProposalBase proposal, ProposeDefeatOutcomeRequest request, ActionGatewayContext context)
    {
        if (_mapDefeat is null)
            return Refused<TResult>("domain_port_unavailable",
                "domain port \"mapDefeat\" is unavailable for propose_defeat_outcome",
                ("action", ActionNames.Of(ActionName.ProposeDefeatOutcome)), ("port", "mapDefeat"));
        if (request is null || string.IsNullOrWhiteSpace(request.DefeatEventId))
            return Refused<TResult>("invalid_payload", "propose_defeat_outcome requires defeatEventId");
        if (string.IsNullOrWhiteSpace(context.CampaignId) || string.IsNullOrWhiteSpace(context.ChatSessionId))
            return Refused<TResult>("scope_mismatch",
                "propose_defeat_outcome requires context campaignId and chatSessionId (fail closed)");
        if (request.Outcome == DefeatOutcome.SuspendMap && string.IsNullOrWhiteSpace(context.MapInstanceId))
            return Refused<TResult>("scope_mismatch",
                "suspend_map defeat outcome requires context mapInstanceId (fail closed)");
        var result = _mapDefeat.ApplyDefeatOutcomeAsync(request, context.ToOperationContext(proposal.Source))
            .GetAwaiter().GetResult();
        return FromDomainResult<ProposeDefeatOutcomeResult, TResult>(result);
    }

    static string StrOf(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    MutationResult<TResult> CreateWorldPreset<TResult>(ActionProposalBase proposal, WorldPreset preset, ActionGatewayContext context)
    {
        // The forge authoring service is synchronous internally (completed tasks);
        // blocking here keeps the gateway's single-writer switch arm uniform.
        var result = _forge.CreateWorldPresetAsync(preset, context.ToOperationContext(proposal.Source)).GetAwaiter().GetResult();
        if (!result.Ok)
        {
            return MutationResult<TResult>.Refused(result.Refusal!, result.Receipt);
        }
        var value = (object)result.Value!;
        return result.Status == MutationStatus.Replayed
            ? MutationResult<TResult>.Replayed((TResult)value, result.Receipt!)
            : MutationResult<TResult>.Committed((TResult)value, result.Receipt!);
    }

    MutationResult<TResult> Attach<TResult>(ActionProposalBase proposal, AttachCharacterArgs args, ActionGatewayContext context)
    {
        if (string.IsNullOrWhiteSpace(args.ChatSessionId) || string.IsNullOrWhiteSpace(args.CharacterId))
            return Refused<TResult>("invalid_request", "attach_character requires chatSessionId and characterId");
        // Scope fail-closed (blueprint primitives.ts): payload scope must match context,
        // and the target session's own campaign must match a context campaign too.
        if (context.ChatSessionId is not null && context.ChatSessionId != args.ChatSessionId)
            return ScopeMismatch<TResult>("chatSessionId", context.ChatSessionId, args.ChatSessionId);
        if (context.CampaignId is not null && _flow.GetChatSession(args.ChatSessionId) is { } targetSession
            && targetSession.CampaignId != context.CampaignId)
            return ScopeMismatch<TResult>("campaignId", context.CampaignId, targetSession.CampaignId);
        var result = _flow.ApplyCommand(
            new GameFlowCommand.AttachCharacterToSession(args.ChatSessionId, args.CharacterId),
            CommitOptions(context, proposal, GameFlowStore.ChatSessionKind, args.ChatSessionId));
        return result switch
        {
            GameFlowCommitResult.Committed committed => Ok<TResult>(
                new AttachCharacterResult(
                    args.ChatSessionId,
                    args.CharacterId,
                    committed.State.ChatSessions[args.ChatSessionId].CharacterIds),
                committed.Receipt, committed.Status),
            GameFlowCommitResult.Refused refused => Refused<TResult>(refused.Refusal, refused.Receipt),
            _ => Refused<TResult>("invalid_request", "unknown commit result"),
        };
    }

    static MutationResult<TResult> ScopeMismatch<TResult>(string field, string contextValue, string payloadValue) =>
        Refused<TResult>("scope_mismatch",
            $"payload {field} \"{payloadValue}\" does not match context {field} \"{contextValue}\" (fail closed)",
            (field, payloadValue), ("context" + field, contextValue));

    MutationResult<TResult> ManageParty<TResult>(ActionProposalBase proposal, PartyCommandEnvelope envelope, ActionGatewayContext context)
    {
        if (string.IsNullOrWhiteSpace(envelope.PartyId))
            return Refused<TResult>("invalid_request", "manage_party requires partyId");
        if (envelope.Kind == PartyCommandKind.CreateParty && string.IsNullOrWhiteSpace(envelope.CampaignId))
            return Refused<TResult>("invalid_request", "createParty requires campaignId");
        if (envelope.Kind != PartyCommandKind.CreateParty && envelope.Kind != PartyCommandKind.SetFormation && string.IsNullOrWhiteSpace(envelope.CharacterId))
            return Refused<TResult>("invalid_request", "manage_party requires characterId for this command");
        var command = envelope.Kind switch
        {
            PartyCommandKind.CreateParty => (GameFlowCommand)new GameFlowCommand.CreateParty(
                envelope.PartyId, envelope.CampaignId!, envelope.ChatSessionId, envelope.LeaderCharacterId),
            PartyCommandKind.InviteMember => new GameFlowCommand.InviteMember(
                envelope.PartyId, envelope.CharacterId!, ParseRole(envelope.Role), envelope.Active ?? true),
            PartyCommandKind.DismissMember => new GameFlowCommand.DismissMember(
                envelope.PartyId, envelope.CharacterId!),
            PartyCommandKind.SetMemberActive => new GameFlowCommand.SetMemberActive(
                envelope.PartyId, envelope.CharacterId!, envelope.Active ?? true),
            PartyCommandKind.SetLeader => new GameFlowCommand.SetLeader(
                envelope.PartyId, envelope.CharacterId!),
            PartyCommandKind.SetFormation => new GameFlowCommand.SetFormation(
                envelope.PartyId, envelope.Slots ?? Array.Empty<string?>()),
            PartyCommandKind.SetControlMode => new GameFlowCommand.SetControlMode(
                envelope.PartyId, envelope.CharacterId!, ParseMode(envelope.Mode)),
            _ => null,
        };
        if (command is null) return Refused<TResult>("invalid_request", "unknown party command kind");

        // Scope fail-closed for EVERY party kind (M1 residual): payload scope
        // must match context, and the target party's own campaign/session must
        // match context too — a camp-1 context must never mutate a camp-2 party
        // even when the envelope itself carries no scope fields.
        if (context.CampaignId is not null && envelope.CampaignId is not null && envelope.CampaignId != context.CampaignId)
            return ScopeMismatch<TResult>("campaignId", context.CampaignId, envelope.CampaignId);
        if (context.ChatSessionId is not null && envelope.ChatSessionId is not null && envelope.ChatSessionId != context.ChatSessionId)
            return ScopeMismatch<TResult>("chatSessionId", context.ChatSessionId, envelope.ChatSessionId);
        if (envelope.Kind != PartyCommandKind.CreateParty && _flow.GetParty(envelope.PartyId) is { } targetParty)
        {
            if ((context.CampaignId is not null && targetParty.CampaignId != context.CampaignId)
                || (envelope.CampaignId is not null && targetParty.CampaignId != envelope.CampaignId))
                return ScopeMismatch<TResult>("campaignId", context.CampaignId ?? envelope.CampaignId!, targetParty.CampaignId);
            if (targetParty.ChatSessionId is not null
                && ((context.ChatSessionId is not null && targetParty.ChatSessionId != context.ChatSessionId)
                    || (envelope.ChatSessionId is not null && targetParty.ChatSessionId != envelope.ChatSessionId)))
                return ScopeMismatch<TResult>("chatSessionId", context.ChatSessionId ?? envelope.ChatSessionId!, targetParty.ChatSessionId);
        }
        var result = _flow.ApplyCommand(command, CommitOptions(context, proposal, GameFlowStore.PartyKind, envelope.PartyId));
        return result switch
        {
            GameFlowCommitResult.Committed committed => _flow.GetParty(envelope.PartyId) is { } party
                ? Ok<TResult>(ToView(party), committed.Receipt, committed.Status)
                : Refused<TResult>("not_found", $"Party \"{envelope.PartyId}\" not found after commit"),
            GameFlowCommitResult.Refused refused => Refused<TResult>(refused.Refusal, refused.Receipt),
            _ => Refused<TResult>("invalid_request", "unknown commit result"),
        };
    }

    MutationResult<TResult> RequestEncounter<TResult>(ActionProposalBase proposal, RequestEncounterArgs args, ActionGatewayContext context)
    {
        if (string.IsNullOrWhiteSpace(args.EncounterId) || string.IsNullOrWhiteSpace(args.CampaignId))
            return Refused<TResult>("invalid_request", "request_encounter requires encounterId and campaignId");
        var sourceKind = ParseSourceKind(args.SourceKind);
        if (sourceKind is null)
            return Refused<TResult>("invalid_request", "request_encounter sourceKind must be visual_novel|event_trigger|map_instance|chat_session|standalone");

        // Scope fail-closed: payload scope must match context when both are present;
        // absent payload scope falls back to the context (host-derived), never the reverse.
        if (context.CampaignId is not null && args.CampaignId != context.CampaignId)
            return ScopeMismatch<TResult>("campaignId", context.CampaignId, args.CampaignId);
        if (context.ChatSessionId is not null && args.ChatSessionId is not null && args.ChatSessionId != context.ChatSessionId)
            return ScopeMismatch<TResult>("chatSessionId", context.ChatSessionId, args.ChatSessionId);
        if (context.MapInstanceId is not null && args.MapInstanceId is not null && args.MapInstanceId != context.MapInstanceId)
            return ScopeMismatch<TResult>("mapInstanceId", context.MapInstanceId, args.MapInstanceId);

        var command = new GameFlowCommand.RequestEncounter(
            args.EncounterId,
            args.CampaignId,
            sourceKind.Value,
            args.ChatSessionId ?? context.ChatSessionId,
            args.MapInstanceId ?? context.MapInstanceId,
            args.SourceRef,
            args.SpecDigest);
        var result = _flow.ApplyCommand(command, CommitOptions(context, proposal, GameFlowStore.EncounterKind, args.EncounterId));
        return result switch
        {
            GameFlowCommitResult.Committed committed => Ok<TResult>(
                new ProposedEncounterResult(
                    proposal.ProposalId,
                    args.EncounterId,
                    ToView(committed.State.Encounters[args.EncounterId])),
                committed.Receipt, committed.Status),
            GameFlowCommitResult.Refused refused => Refused<TResult>(refused.Refusal, refused.Receipt),
            _ => Refused<TResult>("invalid_request", "unknown commit result"),
        };
    }

    MutationResult<TResult> EndEncounter<TResult>(ActionProposalBase proposal, EndEncounterArgs args, ActionGatewayContext context)
    {
        if (string.IsNullOrWhiteSpace(args.EncounterId))
            return Refused<TResult>("invalid_request", "end_encounter requires encounterId");
        GameFlowCommand command = args.State switch
        {
            "ended" => new GameFlowCommand.EndEncounter(args.EncounterId, args.ResultRef),
            "abandoned" => new GameFlowCommand.AbandonEncounter(args.EncounterId, args.Reason),
            _ => null!,
        };
        if (command is null)
            return Refused<TResult>("invalid_request", "end_encounter state must be ended|abandoned");

        // Target-scope fail-closed: the encounter's own campaign/session must
        // match the context when the context carries them.
        if (_flow.GetState().Encounters.TryGetValue(args.EncounterId, out var targetEncounter))
        {
            if (context.CampaignId is not null && targetEncounter.CampaignId != context.CampaignId)
                return ScopeMismatch<TResult>("campaignId", context.CampaignId, targetEncounter.CampaignId);
            if (context.ChatSessionId is not null && targetEncounter.ChatSessionId is not null
                && targetEncounter.ChatSessionId != context.ChatSessionId)
                return ScopeMismatch<TResult>("chatSessionId", context.ChatSessionId, targetEncounter.ChatSessionId);
        }

        var result = _flow.ApplyCommand(command, CommitOptions(context, proposal, GameFlowStore.EncounterKind, args.EncounterId));
        return result switch
        {
            GameFlowCommitResult.Committed committed => Ok<TResult>(
                ToView(committed.State.Encounters[args.EncounterId]), committed.Receipt, committed.Status),
            GameFlowCommitResult.Refused refused => Refused<TResult>(refused.Refusal, refused.Receipt),
            _ => Refused<TResult>("invalid_request", "unknown commit result"),
        };
    }

    MutationResult<TResult> ApplyCombatResult<TResult>(
        ActionProposalBase proposal, CombatResultApplyRequest request, ActionGatewayContext context)
    {
        if (_combatResultApply is null)
            return Refused<TResult>("domain_port_unavailable",
                "domain port \"combatResultApply\" is unavailable for apply_combat_result",
                ("action", ActionNames.Of(ActionName.ApplyCombatResult)), ("port", "combatResultApply"));
        if (string.IsNullOrWhiteSpace(request.EncounterId) || string.IsNullOrWhiteSpace(request.CampaignId))
            return Refused<TResult>("invalid_payload", "apply_combat_result requires encounterId and campaignId");
        // Scope fail-closed: blueprint scopeRefs require context encounterId and campaignId
        // to match the payload; a missing context ref is a mismatch (never skipped).
        if (context.EncounterId != request.EncounterId)
            return ScopeMismatch<TResult>("encounterId", context.EncounterId ?? "(missing)", request.EncounterId);
        if (context.CampaignId != request.CampaignId)
            return ScopeMismatch<TResult>("campaignId", context.CampaignId ?? "(missing)", request.CampaignId);
        var opContext = context.ToOperationContext(proposal.Source);
        if (_combatSheetMutation is not null)
        {
            var preflight = _combatSheetMutation.PreflightAsync(request, opContext).GetAwaiter().GetResult();
            if (preflight is not null)
                return MutationResult<TResult>.Refused(preflight);
        }
        var result = _combatResultApply.ApplyCombatResultAsync(
            request, opContext).GetAwaiter().GetResult();
        if (!result.Ok) return MutationResult<TResult>.Refused(result.Refusal!, result.Receipt);
        if (_combatSheetMutation is not null)
        {
            var sheet = _combatSheetMutation.ApplyStoredAsync(request.EncounterId, opContext).GetAwaiter().GetResult();
            if (!sheet.Ok)
                return MutationResult<TResult>.Refused(sheet.Refusal!, result.Receipt);
        }
        var value = (TResult)(object)result.Value!;
        return result.Status == MutationStatus.Replayed
            ? MutationResult<TResult>.Replayed(value, result.Receipt!)
            : MutationResult<TResult>.Committed(value, result.Receipt!);
    }

    MutationResult<TResult> ApplyRewards<TResult>(
        ActionProposalBase proposal, RewardApplyRequest request, ActionGatewayContext context)
    {
        if (_rewardApply is null)
            return Refused<TResult>("domain_port_unavailable",
                "domain port \"rewardApply\" is unavailable for apply_rewards",
                ("action", ActionNames.Of(ActionName.ApplyRewards)), ("port", "rewardApply"));
        if (string.IsNullOrWhiteSpace(request.EncounterId))
            return Refused<TResult>("invalid_payload", "apply_rewards requires encounterId");
        // Scope fail-closed: blueprint scopeRefs for apply_rewards require context encounterId
        // to equal the payload encounterId; a missing context ref is a mismatch.
        if (context.EncounterId != request.EncounterId)
            return ScopeMismatch<TResult>("encounterId", context.EncounterId ?? "(missing)", request.EncounterId);
        var opContext = context.ToOperationContext(proposal.Source);
        if (_rewardSheetMutation is not null)
        {
            var preflight = _rewardSheetMutation.PreflightAsync(request, opContext).GetAwaiter().GetResult();
            if (preflight is not null)
                return MutationResult<TResult>.Refused(preflight);
        }
        var result = _rewardApply.ApplyRewardsAsync(
            request, opContext).GetAwaiter().GetResult();
        if (!result.Ok) return MutationResult<TResult>.Refused(result.Refusal!, result.Receipt);
        if (_rewardSheetMutation is not null)
        {
            var sheet = _rewardSheetMutation.ApplyStoredAsync(
                request.EncounterId, request.Resolution.RewardDigest, opContext).GetAwaiter().GetResult();
            if (!sheet.Ok)
                return MutationResult<TResult>.Refused(sheet.Refusal!, result.Receipt);
        }
        var value = (TResult)(object)result.Value!;
        return result.Status == MutationStatus.Replayed
            ? MutationResult<TResult>.Replayed(value, result.Receipt!)
            : MutationResult<TResult>.Committed(value, result.Receipt!);
    }

    static GameFlowCommitOptions CommitOptions(
        ActionGatewayContext context, ActionProposalBase proposal, string primaryKind, string primaryId) => new()
    {
        RequestId = context.RequestId,
        IntentHash = null,
        // Optimistic concurrency (Major 2): the proposal's expectedRevision is
        // authoritative for its primary record — stale writers lose the CAS.
        ExpectedRevisionKey = $"{primaryKind}:{primaryId}",
        ExpectedRevision = proposal.ExpectedRevision
            ?? (proposal is ActionProposal<PartyCommandEnvelope, PartyView> partyProposal
                ? partyProposal.Payload?.ExpectedRevision
                : null),
    };

    static PartyMemberRole ParseRole(string? raw) => raw switch
    {
        "protagonist" => PartyMemberRole.Protagonist,
        "npcAlly" => PartyMemberRole.NpcAlly,
        _ => PartyMemberRole.Companion,
    };

    static PartyControlMode ParseMode(string? raw) => raw == "player" ? PartyControlMode.Player : PartyControlMode.Ai;

    static EncounterSourceKind? ParseSourceKind(string? raw) => raw switch
    {
        "visual_novel" => EncounterSourceKind.VisualNovel,
        "event_trigger" => EncounterSourceKind.EventTrigger,
        "map_instance" => EncounterSourceKind.MapInstance,
        "chat_session" => EncounterSourceKind.ChatSession,
        "standalone" => EncounterSourceKind.Standalone,
        _ => null,
    };

    static PartyView ToView(PartyNode party) => GatewayViews.PartyViewOf(party);

    static EncounterNodeView ToView(EncounterNode encounter) => new(
        encounter.Id,
        encounter.CampaignId,
        encounter.State switch
        {
            EncounterState.Active => "active",
            EncounterState.Ended => "ended",
            _ => "abandoned",
        },
        encounter.ReturnHolder.Kind switch
        {
            FsmAuthorityKind.Marinara => "marinara",
            FsmAuthorityKind.MapInstance => "mapInstance",
            _ => "none",
        },
        encounter.ChatSessionId,
        encounter.MapInstanceId,
        encounter.ResultRef);

    static MutationResult<TResult> Ok<TResult>(object value, Receipt receipt, string? status = null) =>
        status == "replayed"
            ? MutationResult<TResult>.Replayed((TResult)value, ToRef(receipt))
            : MutationResult<TResult>.Committed((TResult)value, ToRef(receipt));

    static MutationResult<TResult> Refused<TResult>(string code, string message, params (string Key, object? Value)[] details)
    {
        IReadOnlyDictionary<string, JsonNode?>? map = null;
        if (details.Length > 0)
        {
            var dict = new Dictionary<string, JsonNode?>();
            foreach (var (key, value) in details)
                dict[key] = value?.ToString() is { } s ? JsonValue.Create(s) : null;
            map = dict;
        }
        return MutationResult<TResult>.Refused(new Refusal(code, message, map), null);
    }

    static MutationResult<TResult> Refused<TResult>(GameFlowRefusal refusal, Receipt? receipt) =>
        MutationResult<TResult>.Refused(
            new Refusal(refusal.Code, refusal.Message, refusal.Details),
            receipt is null ? null : ToRef(receipt));

    static ReceiptRef ToRef(Receipt receipt) => new(receipt.ReceiptId, receipt.RequestId, receipt.IntentHash, receipt.Profile);
}
