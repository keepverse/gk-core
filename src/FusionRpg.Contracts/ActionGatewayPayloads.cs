namespace FusionRpg.Contracts;

/// <summary>
/// Payload/result pairs for the W4-implemented actions. Names mirror the
/// blueprint contracts (`party.ts`, `encounter.ts`, `character.ts`); the
/// remaining registry entries keep their blueprint names in the deferred
/// stubs (see <see cref="DeferredActions"/>).
/// </summary>
public sealed record AttachCharacterArgs(string ChatSessionId, string CharacterId);

public sealed record AttachCharacterResult(string ChatSessionId, string CharacterId, IReadOnlyList<string> CharacterIds);

public enum PartyCommandKind { CreateParty, InviteMember, DismissMember, SetMemberActive, SetLeader, SetFormation, SetControlMode }

/// <summary>Party command envelope (blueprint `PartyCommandEnvelope`): requestId lives only in OperationContext.</summary>
public sealed record PartyCommandEnvelope(
    long? ExpectedRevision,
    PartyCommandKind Kind,
    string PartyId,
    string? CampaignId = null,
    string? ChatSessionId = null,
    string? CharacterId = null,
    string? Role = null,
    bool? Active = null,
    string? Mode = null,
    IReadOnlyList<string?>? Slots = null,
    string? LeaderCharacterId = null);

public sealed record PartyMemberView(
    string CharacterId,
    string Role,
    bool Active,
    string Control,
    string Status);

public sealed record PartyView(
    string PartyId,
    string CampaignId,
    long Revision,
    IReadOnlyList<PartyMemberView> Members,
    string? ChatSessionId = null,
    string? LeaderCharacterId = null,
    IReadOnlyList<string?>? FormationSlots = null);

public sealed record RequestEncounterArgs(
    string EncounterId,
    string CampaignId,
    string SourceKind,
    string? ChatSessionId = null,
    string? MapInstanceId = null,
    string? SourceRef = null,
    string? SpecDigest = null);

public sealed record ProposedEncounterResult(
    string ProposalId,
    string EncounterId,
    EncounterNodeView Encounter);

public sealed record EndEncounterArgs(string EncounterId, string State, string? ResultRef = null, string? Reason = null);

public sealed record EncounterNodeView(
    string EncounterId,
    string CampaignId,
    string State,
    string ReturnHolderKind,
    string? ChatSessionId = null,
    string? MapInstanceId = null,
    string? ResultRef = null);
