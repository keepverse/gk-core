using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;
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

    public ActionGateway(GameFlowStore flow) => _flow = flow ?? throw new ArgumentNullException(nameof(flow));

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
            _ => Refused<TResult>("invalid_request", $"Unknown action \"{ActionNames.Of(proposal.Action)}\""),
        };
    }

    MutationResult<TResult> Attach<TResult>(ActionProposalBase proposal, AttachCharacterArgs args, ActionGatewayContext context)
    {
        if (string.IsNullOrWhiteSpace(args.ChatSessionId) || string.IsNullOrWhiteSpace(args.CharacterId))
            return Refused<TResult>("invalid_request", "attach_character requires chatSessionId and characterId");
        var result = _flow.ApplyCommand(
            new GameFlowCommand.AttachCharacterToSession(args.ChatSessionId, args.CharacterId),
            CommitOptions(context, proposal));
        return result switch
        {
            GameFlowCommitResult.Committed committed => Ok<TResult>(
                new AttachCharacterResult(
                    args.ChatSessionId,
                    args.CharacterId,
                    committed.State.ChatSessions[args.ChatSessionId].CharacterIds),
                committed.Receipt),
            GameFlowCommitResult.Refused refused => Refused<TResult>(refused.Refusal, refused.Receipt),
            _ => Refused<TResult>("invalid_request", "unknown commit result"),
        };
    }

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

        var result = _flow.ApplyCommand(command, CommitOptions(context, proposal));
        return result switch
        {
            GameFlowCommitResult.Committed committed => _flow.GetParty(envelope.PartyId) is { } party
                ? Ok<TResult>(ToView(party), committed.Receipt)
                : Refused<TResult>("not_found", $"Party \"{envelope.PartyId}\" not found after commit"),
            GameFlowCommitResult.Refused refused => Refused<TResult>(refused.Refusal, refused.Receipt),
            _ => Refused<TResult>("invalid_request", "unknown commit result"),
        };
    }

    MutationResult<TResult> RequestEncounter<TResult>(ActionProposalBase proposal, RequestEncounterArgs args, ActionGatewayContext context)
    {
        if (string.IsNullOrWhiteSpace(args.EncounterId) || string.IsNullOrWhiteSpace(args.CampaignId))
            return Refused<TResult>("invalid_request", "request_encounter requires encounterId and campaignId");
        if (!Enum.TryParse<EncounterSourceKind>(args.SourceKind, ignoreCase: false, out _) && ParseSourceKind(args.SourceKind) is null)
            return Refused<TResult>("invalid_request", "request_encounter sourceKind must be visual_novel|event_trigger|map_instance|chat_session|standalone");

        var command = new GameFlowCommand.RequestEncounter(
            args.EncounterId,
            args.CampaignId,
            ParseSourceKind(args.SourceKind)!.Value,
            args.ChatSessionId ?? context.ChatSessionId,
            args.MapInstanceId ?? context.MapInstanceId,
            args.SourceRef,
            args.SpecDigest);
        var result = _flow.ApplyCommand(command, CommitOptions(context, proposal));
        return result switch
        {
            GameFlowCommitResult.Committed committed => Ok<TResult>(
                new ProposedEncounterResult(
                    proposal.ProposalId,
                    args.EncounterId,
                    ToView(committed.State.Encounters[args.EncounterId])),
                committed.Receipt),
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

        var result = _flow.ApplyCommand(command, CommitOptions(context, proposal));
        return result switch
        {
            GameFlowCommitResult.Committed committed => Ok<TResult>(
                ToView(committed.State.Encounters[args.EncounterId]), committed.Receipt),
            GameFlowCommitResult.Refused refused => Refused<TResult>(refused.Refusal, refused.Receipt),
            _ => Refused<TResult>("invalid_request", "unknown commit result"),
        };
    }

    static GameFlowCommitOptions CommitOptions(ActionGatewayContext context, ActionProposalBase proposal) => new()
    {
        RequestId = context.RequestId,
        IntentHash = null,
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

    static PartyView ToView(PartyNode party) => new(
        party.Id,
        party.CampaignId,
        party.Revision,
        party.Members.Select(m => new PartyMemberView(
            m.CharacterId, RoleName(m.Role), m.Active, ControlName(m.Control), StatusName(m.Status))).ToArray(),
        party.ChatSessionId,
        party.LeaderCharacterId,
        party.FormationSlots);

    static string RoleName(PartyMemberRole role) => role switch
    {
        PartyMemberRole.Protagonist => "protagonist",
        PartyMemberRole.Companion => "companion",
        _ => "npcAlly",
    };

    static string ControlName(PartyControlMode mode) => mode == PartyControlMode.Player ? "player" : "ai";

    static string StatusName(PartyMemberStatus status) => status switch
    {
        PartyMemberStatus.Available => "available",
        PartyMemberStatus.Resting => "resting",
        PartyMemberStatus.Downed => "downed",
        _ => "unavailable",
    };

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

    static MutationResult<TResult> Ok<TResult>(object value, Receipt receipt) =>
        MutationResult<TResult>.Committed((TResult)value, ToRef(receipt));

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
