using System.Text.Json.Nodes;

namespace FusionRpg.Contracts;

/// <summary>Reward grant (blueprint `RewardGrant` discriminated union flattened with kind).</summary>
public sealed record RewardGrant(
    string Kind,
    string Target,
    int? Amount = null,
    ContentRef? CurrencyRef = null,
    ContentRef? ItemRef = null,
    int? Quantity = null,
    string? Key = null,
    JsonNode? Value = null,
    string? TargetId = null);

/// <summary>Roll audit record (blueprint `RollRecord`).</summary>
public sealed record RollRecord(
    string Namespace,
    string Key,
    double Value,
    ContentRef? TableRef = null,
    string? Digest = null);

/// <summary>Reward resolution request (blueprint `RewardResolutionRequest`).</summary>
public sealed record RewardResolutionRequest(
    string RequestId,
    string EncounterId,
    string Outcome,
    string SpecDigest,
    PartyView Party,
    string? SeedRef = null,
    IReadOnlyList<string>? DefeatedRefs = null);

/// <summary>Forge-extended reward request (blueprint `WorldForgeRewardResolutionRequest`).</summary>
public sealed record ForgeRewardResolutionRequest(
    string RequestId,
    string EncounterId,
    string Outcome,
    string SpecDigest,
    PartyView Party,
    string? SeedRef = null,
    IReadOnlyList<string>? DefeatedRefs = null,
    ContentRef? ResultPolicyRef = null,
    IReadOnlyList<ContentRef>? LootTableRefs = null,
    int? PartyLevel = null,
    IReadOnlyList<ContentPackPin>? ContentPackPins = null);

/// <summary>Reward resolution (blueprint `RewardResolution`).</summary>
public sealed record RewardResolution(
    string Outcome,
    IReadOnlyList<RewardGrant> Grants,
    IReadOnlyList<RollRecord> Rolls,
    string RewardDigest,
    IReadOnlyList<AutoFilledField> AutoFilled,
    ContentRef? ResultPolicyRef = null);

/// <summary>Reward resolver port (blueprint `RewardResolverPort`).</summary>
public interface RewardResolverPort
{
    Task<ReadResult<RewardResolution>> ResolveRewardAsync(ForgeRewardResolutionRequest request);
}

/// <summary>Loot resolution request (blueprint `LootResolutionRequest`).</summary>
public sealed record LootResolutionRequest(
    string RequestId,
    string CampaignId,
    IReadOnlyList<ContentRef> TableRefs,
    string Outcome,
    string? SeedRef = null,
    IReadOnlyList<string>? DefeatedRefs = null,
    IReadOnlyList<ContentPackPin>? ContentPackPins = null);

/// <summary>Loot resolution (blueprint `LootResolution`).</summary>
public sealed record LootResolution(
    IReadOnlyList<RollRecord> Rolls,
    IReadOnlyList<RewardGrant> Grants,
    string Digest);

/// <summary>Loot table port (blueprint `LootTablePort`).</summary>
public interface LootTablePort
{
    Task<ReadResult<LootResolution>> ResolveLootAsync(LootResolutionRequest request);
}
/// <summary>W11 T11.5c canonical reward sheet/inventory mutation result.</summary>
public sealed record RewardSheetMutationResult(
    IReadOnlyList<string> AppliedCharacterIds,
    IReadOnlyDictionary<string, int> CharacterRevisions,
    IReadOnlyDictionary<string, int> InventoryRevisions);

public interface RewardSheetMutationPort
{
    Task<Refusal?> PreflightAsync(RewardApplyRequest request, OperationContext context);
    Task<MutationResult<RewardSheetMutationResult>> ApplyStoredAsync(
        string encounterId, string rewardDigest, OperationContext context);
}
