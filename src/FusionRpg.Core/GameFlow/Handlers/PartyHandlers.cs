using static FusionRpg.Core.GameFlow.GameFlowHelpers;
using static FusionRpg.Core.GameFlow.Handlers.CampaignHandlers;

namespace FusionRpg.Core.GameFlow.Handlers;

/// <summary>Party commands, ported 1:1 from blueprint `handlers/party.ts`.</summary>
public static class PartyHandlers
{
    static CommandResult? ValidateCampaignActive(GameFlowState state, string campaignId)
    {
        if (!state.Campaigns.TryGetValue(campaignId, out var campaign))
            return Refuse(GameFlowRefusalCodes.CampaignNotFound, $"Campaign \"{campaignId}\" not found",
                Details(("campaignId", campaignId)));
        if (campaign.State != FusionRpg.Contracts.FsmCampaignState.Active)
            return Refuse(GameFlowRefusalCodes.CampaignNotActive,
                $"Campaign \"{campaignId}\" is {CampaignStateName(campaign.State)}; must be active",
                Details(("campaignId", campaignId), ("state", CampaignStateName(campaign.State))));
        return null;
    }

    static CommandResult? ValidatePartyMutationContext(GameFlowState state, PartyNode party)
    {
        if (ValidateCampaignActive(state, party.CampaignId) is { } campaignError) return campaignError;
        var activeEncounter = ActiveEncounterForCampaign(state, party.CampaignId);
        if (activeEncounter is not null)
            return Refuse(GameFlowRefusalCodes.EncounterActive,
                $"Party mutations are locked while encounter \"{activeEncounter.Id}\" is active",
                Details(("campaignId", party.CampaignId), ("encounterId", activeEncounter.Id)));
        if (party.ChatSessionId is not null)
        {
            if (!state.ChatSessions.TryGetValue(party.ChatSessionId, out var session) || session.State == FusionRpg.Contracts.FsmChatSessionState.Closed)
                return Refuse(GameFlowRefusalCodes.SessionClosed,
                    $"Chat session \"{party.ChatSessionId}\" is closed or missing",
                    Details(("chatSessionId", party.ChatSessionId)));
        }
        return null;
    }

    static PartyMemberNode? FindMember(PartyNode party, string characterId) =>
        party.Members.FirstOrDefault(m => m.CharacterId == characterId);

    /// <summary>A party only holds its members while session/campaign is live (blueprint rule).</summary>
    static bool PartyIsLive(GameFlowState state, PartyNode party)
    {
        if (!state.Campaigns.TryGetValue(party.CampaignId, out var campaign) || campaign.State == FusionRpg.Contracts.FsmCampaignState.Ended)
            return false;
        if (party.ChatSessionId is not null)
            return state.ChatSessions.TryGetValue(party.ChatSessionId, out var session) && session.State != FusionRpg.Contracts.FsmChatSessionState.Closed;
        return true;
    }

    static PartyNode? LivePartyHoldingCharacter(GameFlowState state, string characterId) =>
        state.Parties.Values.FirstOrDefault(party => PartyIsLive(state, party) && FindMember(party, characterId) is not null);

    static IReadOnlyList<string?>? CleanupFormationSlots(PartyNode party)
    {
        if (party.FormationSlots is null) return null;
        var memberIds = party.Members.Select(m => m.CharacterId).ToHashSet(StringComparer.Ordinal);
        return party.FormationSlots.Select(slot => slot is null || memberIds.Contains(slot) ? slot : null).ToArray();
    }

    static string? ChooseLeader(PartyNode party)
    {
        var leader = party.LeaderCharacterId is not null ? FindMember(party, party.LeaderCharacterId) : null;
        if (leader is { Active: true }) return leader.CharacterId;
        return party.Members.FirstOrDefault(m => m.Active)?.CharacterId;
    }

    static CommandResult Accepted(GameFlowState next, PartyNode party, string action) =>
        new CommandResult.Accepted(next, new GameFlowEvent[]
        {
            new GameFlowEvent.PartyUpdated(party.Id, party.CampaignId, action),
        });

    public static CommandResult CreateParty(GameFlowState state, GameFlowCommand.CreateParty command)
    {
        if (!IsNonEmptyString(command.PartyId) || !IsNonEmptyString(command.CampaignId))
            return InvalidCommand("createParty requires non-empty partyId and campaignId");
        if (!IsOptionalString(command.ChatSessionId) || !IsOptionalString(command.LeaderCharacterId))
            return InvalidCommand("createParty optional refs must be strings");
        if (ValidateCampaignActive(state, command.CampaignId) is { } campaignError) return campaignError;
        var activeEncounter = ActiveEncounterForCampaign(state, command.CampaignId);
        if (activeEncounter is not null)
            return Refuse(GameFlowRefusalCodes.EncounterActive,
                $"Party mutations are locked while encounter \"{activeEncounter.Id}\" is active",
                Details(("campaignId", command.CampaignId), ("encounterId", activeEncounter.Id)));
        if (state.Parties.ContainsKey(command.PartyId))
            return Refuse(GameFlowRefusalCodes.PartyAlreadyExists, $"Party \"{command.PartyId}\" already exists",
                Details(("partyId", command.PartyId)));

        ChatSessionNode? session = null;
        if (command.ChatSessionId is not null)
        {
            if (!state.ChatSessions.TryGetValue(command.ChatSessionId, out session))
                return Refuse(GameFlowRefusalCodes.SessionNotFound, $"Chat session \"{command.ChatSessionId}\" not found",
                    Details(("chatSessionId", command.ChatSessionId)));
            if (session.State == FusionRpg.Contracts.FsmChatSessionState.Closed)
                return Refuse(GameFlowRefusalCodes.SessionClosed, $"Chat session \"{command.ChatSessionId}\" is closed",
                    Details(("chatSessionId", command.ChatSessionId)));
            if (session.CampaignId != command.CampaignId)
                return Refuse(GameFlowRefusalCodes.CampaignMismatch, $"Chat session \"{command.ChatSessionId}\" belongs to another campaign",
                    Details(("chatSessionId", command.ChatSessionId), ("campaignId", command.CampaignId)));
            if (state.Parties.Values.Any(party => PartyIsLive(state, party) && party.ChatSessionId == command.ChatSessionId))
                return Refuse(GameFlowRefusalCodes.PartyAlreadyExists, $"Chat session \"{command.ChatSessionId}\" already has a party",
                    Details(("chatSessionId", command.ChatSessionId)));
        }
        else if (state.Parties.Values.Any(party => PartyIsLive(state, party) && party.CampaignId == command.CampaignId && party.ChatSessionId is null))
        {
            return Refuse(GameFlowRefusalCodes.PartyAlreadyExists, $"Campaign \"{command.CampaignId}\" already has a campaign party",
                Details(("campaignId", command.CampaignId)));
        }

        if (command.LeaderCharacterId is not null)
        {
            if (string.IsNullOrWhiteSpace(command.LeaderCharacterId))
                return InvalidCommand("leaderCharacterId must be non-empty");
            if (session is not null && !session.CharacterIds.Contains(command.LeaderCharacterId))
                return Refuse(GameFlowRefusalCodes.PartyMemberNotAttached,
                    $"Character \"{command.LeaderCharacterId}\" is not attached to chat session \"{command.ChatSessionId}\"",
                    Details(("characterId", command.LeaderCharacterId), ("chatSessionId", command.ChatSessionId)));
            var busy = LivePartyHoldingCharacter(state, command.LeaderCharacterId);
            if (busy is not null)
                return Refuse(GameFlowRefusalCodes.CharacterBusy,
                    $"Character \"{command.LeaderCharacterId}\" is already in another party",
                    Details(("characterId", command.LeaderCharacterId), ("partyId", busy.Id)));
        }

        var party = new PartyNode(
            command.PartyId,
            command.CampaignId,
            1,
            command.LeaderCharacterId is null
                ? Array.Empty<PartyMemberNode>()
                : new[]
                {
                    new PartyMemberNode(command.LeaderCharacterId, PartyMemberRole.Protagonist, true, PartyControlMode.Player, PartyMemberStatus.Available),
                },
            command.ChatSessionId,
            command.LeaderCharacterId);
        var next = CloneState(state);
        var parties = Mutable(next.Parties);
        parties[command.PartyId] = party;
        return new CommandResult.Accepted(next with { Parties = parties },
            new GameFlowEvent[] { new GameFlowEvent.PartyCreated(command.PartyId, command.CampaignId) });
    }

    public static CommandResult InviteMember(GameFlowState state, GameFlowCommand.InviteMember command)
    {
        if (!IsNonEmptyString(command.PartyId) || !IsNonEmptyString(command.CharacterId))
            return InvalidCommand("inviteMember requires non-empty partyId and characterId");
        if (command.Role is not (PartyMemberRole.Protagonist or PartyMemberRole.Companion or PartyMemberRole.NpcAlly))
            return InvalidCommand("inviteMember role must be protagonist|companion|npcAlly");
        if (!state.Parties.TryGetValue(command.PartyId, out var party))
            return Refuse(GameFlowRefusalCodes.PartyNotFound, $"Party \"{command.PartyId}\" not found",
                Details(("partyId", command.PartyId)));
        if (ValidatePartyMutationContext(state, party) is { } ctxError) return ctxError;
        if (FindMember(party, command.CharacterId) is not null)
            return Refuse(GameFlowRefusalCodes.PartyMemberAlreadyExists,
                $"Character \"{command.CharacterId}\" is already in party \"{command.PartyId}\"",
                Details(("partyId", command.PartyId), ("characterId", command.CharacterId)));
        if (party.ChatSessionId is not null)
        {
            if (!state.ChatSessions.TryGetValue(party.ChatSessionId, out var session) || !session.CharacterIds.Contains(command.CharacterId))
                return Refuse(GameFlowRefusalCodes.PartyMemberNotAttached,
                    $"Character \"{command.CharacterId}\" is not attached to chat session \"{party.ChatSessionId}\"",
                    Details(("characterId", command.CharacterId), ("chatSessionId", party.ChatSessionId)));
        }
        var busyParty = LivePartyHoldingCharacter(state, command.CharacterId);
        if (busyParty is not null)
            return Refuse(GameFlowRefusalCodes.CharacterBusy,
                $"Character \"{command.CharacterId}\" is already in party \"{busyParty.Id}\"",
                Details(("partyId", busyParty.Id), ("characterId", command.CharacterId)));

        var next = CloneState(state);
        var parties = Mutable(next.Parties);
        var nextParty = parties[command.PartyId];
        var members = nextParty.Members.Concat(new[]
        {
            new PartyMemberNode(command.CharacterId, command.Role, command.Active,
                command.Role == PartyMemberRole.Protagonist ? PartyControlMode.Player : PartyControlMode.Ai,
                PartyMemberStatus.Available),
        }).ToArray();
        parties[command.PartyId] = nextParty with
        {
            Members = members,
            LeaderCharacterId = command.Active && nextParty.LeaderCharacterId is null ? command.CharacterId : nextParty.LeaderCharacterId,
            Revision = nextParty.Revision + 1,
        };
        return Accepted(next with { Parties = parties }, party, "inviteMember");
    }

    public static CommandResult DismissMember(GameFlowState state, GameFlowCommand.DismissMember command)
    {
        if (!IsNonEmptyString(command.PartyId) || !IsNonEmptyString(command.CharacterId))
            return InvalidCommand("dismissMember requires non-empty partyId and characterId");
        if (!state.Parties.TryGetValue(command.PartyId, out var party))
            return Refuse(GameFlowRefusalCodes.PartyNotFound, $"Party \"{command.PartyId}\" not found",
                Details(("partyId", command.PartyId)));
        if (ValidatePartyMutationContext(state, party) is { } ctxError) return ctxError;
        if (FindMember(party, command.CharacterId) is null)
            return Refuse(GameFlowRefusalCodes.PartyMemberNotFound,
                $"Character \"{command.CharacterId}\" is not in party \"{command.PartyId}\"",
                Details(("partyId", command.PartyId), ("characterId", command.CharacterId)));

        var next = CloneState(state);
        var parties = Mutable(next.Parties);
        var nextParty = parties[command.PartyId] with
        {
            Members = parties[command.PartyId].Members.Where(m => m.CharacterId != command.CharacterId).ToArray(),
        };
        if (nextParty.LeaderCharacterId == command.CharacterId)
            nextParty = nextParty with { LeaderCharacterId = ChooseLeader(nextParty) };
        var cleaned = CleanupFormationSlots(nextParty);
        parties[command.PartyId] = nextParty with
        {
            FormationSlots = cleaned ?? nextParty.FormationSlots,
            Revision = nextParty.Revision + 1,
        };
        return Accepted(next with { Parties = parties }, party, "dismissMember");
    }

    public static CommandResult SetMemberActive(GameFlowState state, GameFlowCommand.SetMemberActive command)
    {
        if (!IsNonEmptyString(command.PartyId) || !IsNonEmptyString(command.CharacterId))
            return InvalidCommand("setMemberActive requires non-empty partyId and characterId");
        if (!state.Parties.TryGetValue(command.PartyId, out var party))
            return Refuse(GameFlowRefusalCodes.PartyNotFound, $"Party \"{command.PartyId}\" not found",
                Details(("partyId", command.PartyId)));
        if (ValidatePartyMutationContext(state, party) is { } ctxError) return ctxError;
        if (FindMember(party, command.CharacterId) is null)
            return Refuse(GameFlowRefusalCodes.PartyMemberNotFound,
                $"Character \"{command.CharacterId}\" is not in party \"{command.PartyId}\"",
                Details(("partyId", command.PartyId), ("characterId", command.CharacterId)));

        var next = CloneState(state);
        var parties = Mutable(next.Parties);
        var nextParty = parties[command.PartyId];
        var members = nextParty.Members.Select(m => m.CharacterId == command.CharacterId ? m with { Active = command.Active } : m).ToArray();
        nextParty = nextParty with { Members = members };
        if (command.Active && nextParty.LeaderCharacterId is null)
            nextParty = nextParty with { LeaderCharacterId = command.CharacterId };
        else if (!command.Active && nextParty.LeaderCharacterId == command.CharacterId)
            nextParty = nextParty with { LeaderCharacterId = ChooseLeader(nextParty) };
        parties[command.PartyId] = nextParty with { Revision = nextParty.Revision + 1 };
        return Accepted(next with { Parties = parties }, party, "setMemberActive");
    }

    public static CommandResult SetLeader(GameFlowState state, GameFlowCommand.SetLeader command)
    {
        if (!IsNonEmptyString(command.PartyId) || !IsNonEmptyString(command.CharacterId))
            return InvalidCommand("setLeader requires non-empty partyId and characterId");
        if (!state.Parties.TryGetValue(command.PartyId, out var party))
            return Refuse(GameFlowRefusalCodes.PartyNotFound, $"Party \"{command.PartyId}\" not found",
                Details(("partyId", command.PartyId)));
        if (ValidatePartyMutationContext(state, party) is { } ctxError) return ctxError;
        var member = FindMember(party, command.CharacterId);
        if (member is null)
            return Refuse(GameFlowRefusalCodes.PartyMemberNotFound,
                $"Character \"{command.CharacterId}\" is not in party \"{command.PartyId}\"",
                Details(("partyId", command.PartyId), ("characterId", command.CharacterId)));
        if (!member.Active)
            return Refuse(GameFlowRefusalCodes.PartyLeaderInactive,
                $"Character \"{command.CharacterId}\" is not active in party \"{command.PartyId}\"",
                Details(("partyId", command.PartyId), ("characterId", command.CharacterId)));

        var next = CloneState(state);
        var parties = Mutable(next.Parties);
        parties[command.PartyId] = parties[command.PartyId] with
        {
            LeaderCharacterId = command.CharacterId,
            Revision = parties[command.PartyId].Revision + 1,
        };
        return Accepted(next with { Parties = parties }, party, "setLeader");
    }

    public static CommandResult SetFormation(GameFlowState state, GameFlowCommand.SetFormation command)
    {
        if (!IsNonEmptyString(command.PartyId))
            return InvalidCommand("setFormation requires non-empty partyId");
        if (command.Slots is null || command.Slots.Count > 12)
            return InvalidCommand("setFormation slots must be an array of at most 12 entries");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slot in command.Slots)
        {
            if (slot is null) continue;
            if (!IsNonEmptyString(slot)) return InvalidCommand("setFormation slots entries must be character ids or null");
            if (!seen.Add(slot)) return InvalidCommand($"setFormation duplicate slot \"{slot}\"");
        }
        if (!state.Parties.TryGetValue(command.PartyId, out var party))
            return Refuse(GameFlowRefusalCodes.PartyNotFound, $"Party \"{command.PartyId}\" not found",
                Details(("partyId", command.PartyId)));
        if (ValidatePartyMutationContext(state, party) is { } ctxError) return ctxError;
        foreach (var slot in seen)
        {
            var member = FindMember(party, slot);
            if (member is null || !member.Active)
                return Refuse(GameFlowRefusalCodes.PartyMemberNotFound,
                    $"Formation slot \"{slot}\" must be an active party member",
                    Details(("partyId", command.PartyId), ("characterId", slot)));
        }

        var next = CloneState(state);
        var parties = Mutable(next.Parties);
        parties[command.PartyId] = parties[command.PartyId] with
        {
            FormationSlots = command.Slots.ToArray(),
            Revision = parties[command.PartyId].Revision + 1,
        };
        return Accepted(next with { Parties = parties }, party, "setFormation");
    }

    public static CommandResult SetControlMode(GameFlowState state, GameFlowCommand.SetControlMode command)
    {
        if (!IsNonEmptyString(command.PartyId) || !IsNonEmptyString(command.CharacterId))
            return InvalidCommand("setControlMode requires non-empty partyId and characterId");
        if (command.Mode is not (PartyControlMode.Player or PartyControlMode.Ai))
            return InvalidCommand("setControlMode mode must be player|ai");
        if (!state.Parties.TryGetValue(command.PartyId, out var party))
            return Refuse(GameFlowRefusalCodes.PartyNotFound, $"Party \"{command.PartyId}\" not found",
                Details(("partyId", command.PartyId)));
        if (ValidatePartyMutationContext(state, party) is { } ctxError) return ctxError;
        if (FindMember(party, command.CharacterId) is null)
            return Refuse(GameFlowRefusalCodes.PartyMemberNotFound,
                $"Character \"{command.CharacterId}\" is not in party \"{command.PartyId}\"",
                Details(("partyId", command.PartyId), ("characterId", command.CharacterId)));

        var next = CloneState(state);
        var parties = Mutable(next.Parties);
        var nextParty = parties[command.PartyId];
        parties[command.PartyId] = nextParty with
        {
            Members = nextParty.Members.Select(m => m.CharacterId == command.CharacterId ? m with { Control = command.Mode } : m).ToArray(),
            Revision = nextParty.Revision + 1,
        };
        return Accepted(next with { Parties = parties }, party, "setControlMode");
    }
}
