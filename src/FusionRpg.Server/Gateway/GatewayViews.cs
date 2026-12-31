using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;

namespace FusionRpg.Server.Gateway;

/// <summary>Shared read-only projections from game-flow nodes to gateway views.</summary>
public static class GatewayViews
{
    public static PartyView PartyViewOf(PartyNode party) => new(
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
}
