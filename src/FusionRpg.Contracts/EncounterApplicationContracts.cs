using System.Text.Json.Nodes;

namespace FusionRpg.Contracts;

/// <summary>
/// End-of-encounter combat result apply contracts (blueprint
/// `CombatResultApplyRequest` / `CombatantResultChange`, rpg-contracts/combat.ts).
/// The combat runtime status is `ended` or `abandoned`; policy outcomes belong
/// to the reward resolution / end command.
/// </summary>
public sealed record CombatantResultChange(
    string CharacterId,
    long ExpectedRevision,
    IReadOnlyList<JsonObject> Changes,
    string? CombatantId = null);

public sealed record CombatResultApplyRequest(
    string EncounterId,
    string CampaignId,
    string Outcome,
    string SpecDigest,
    IReadOnlyList<CombatantResultChange> Combatants,
    string? ResultRef = null);

public sealed record CombatResultApplyResult(IReadOnlyList<string> AppliedCharacterIds);

/// <summary>Canonical combat-result apply port (blueprint `CombatResultApplyPort`).</summary>
public interface CombatResultApplyPort
{
    Task<MutationResult<CombatResultApplyResult>> ApplyCombatResultAsync(
        CombatResultApplyRequest request, OperationContext context);
}

/// <summary>Reward apply request/result (blueprint `RewardApplyRequest` / `RewardApplyResult`).</summary>
public sealed record RewardApplyRequest(
    string EncounterId,
    string Outcome,
    RewardResolution Resolution);

public sealed record RewardApplyResult(bool Applied, string RewardDigest);

/// <summary>Canonical reward apply port (blueprint `RewardApplyPort`).</summary>
public interface RewardApplyPort
{
    Task<MutationResult<RewardApplyResult>> ApplyRewardsAsync(
        RewardApplyRequest request, OperationContext context);
}
/// <summary>W11 T11.5c canonical combat-result sheet mutation result.</summary>
public sealed record CombatResultSheetMutationResult(
    IReadOnlyList<string> AppliedCharacterIds,
    IReadOnlyDictionary<string, int> CharacterRevisions);

public interface CombatResultSheetMutationPort
{
    Task<Refusal?> PreflightAsync(CombatResultApplyRequest request, OperationContext context);
    Task<MutationResult<CombatResultSheetMutationResult>> ApplyStoredAsync(
        string encounterId, OperationContext context);
}
