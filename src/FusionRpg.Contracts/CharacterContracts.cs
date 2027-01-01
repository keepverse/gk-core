using System.Text.Json.Nodes;

namespace FusionRpg.Contracts;

/// <summary>
/// W10 character gateway contracts (blueprint <c>character.ts</c> /
/// <c>action-gateway.ts</c>): create_character action payload wrapper
/// <c>{ preset: ResolvedCharacterPreset }</c>, created view and projection.
/// </summary>
public sealed record CreateCharacterArgs(
    ResolvedCharacterPreset Preset,
    JsonObject? RulesetDefinition = null,
    JsonObject? ItemBookCatalog = null,
    JsonObject? StartingGear = null);

public sealed record CreatedCharacterView(
    string CharacterId,
    string DisplayName,
    int Level,
    string? PartyId = null,
    ContentRef? ContentRef = null,
    string? ContentDigest = null,
    IReadOnlyList<AutoFilledField>? AutoFilled = null,
    IReadOnlyList<ContentRef>? SelectedContentRefs = null,
    JsonObject? SheetEnvelope = null,
    JsonObject? StartingGear = null,
    JsonObject? ItemBook = null);

public sealed record CharacterSheetSummary(
    int Revision,
    IReadOnlyDictionary<string, int> Scores,
    int UnspentPoints,
    int HpCurrent,
    int HpMax);

public sealed record CharacterProjectionView(
    string CharacterId,
    int Revision,
    string DisplayName,
    int? Level = null,
    string? ContentDigest = null,
    IReadOnlyList<AutoFilledField>? AutoFilled = null,
    CharacterSheetSummary? Sheet = null,
    IReadOnlyList<ContentRef>? SelectedContentRefs = null,
    ContentRef? ContentRef = null);

/// <summary>Durable creation provenance keyed by canonical actor id (W11 T11.5b).</summary>
public sealed record CharacterProvenanceSnapshot(
    ContentRef? ContentRef,
    string? ContentDigest,
    IReadOnlyList<AutoFilledField>? AutoFilled,
    IReadOnlyList<ContentRef>? SelectedContentRefs);

public interface CharacterProvenanceStorePort
{
    Task<MutationResult<CharacterProvenanceSnapshot>> SaveAsync(
        string actorId, CharacterProvenanceSnapshot snapshot, OperationContext context);
    Task<CharacterProvenanceSnapshot?> ReadAsync(string actorId);
}

/// <summary>W10 T10.5e canonical absolute-attribute sheet CAS payload.</summary>
public sealed record AllocateCharacterAttributeArgs(
    string? CharacterId,
    string AttributeId,
    int Points,
    int? ExpectedRevision = null);

public sealed record CharacterSheetView(
    string CharacterId,
    int Revision,
    IReadOnlyDictionary<string, int> Scores,
    int UnspentPoints,
    int HpCurrent,
    int HpMax);

public sealed record CharacterProjectionQuery(string? CharacterId = null, string? ChatId = null);

public interface CharacterCreationCommandPort
{
    Task<MutationResult<CreatedCharacterView>> CreateCharacterAsync(
        ResolvedCharacterPreset preset, OperationContext context);
}

public interface CharacterProjectionReadPort
{
    Task<ReadResult<CharacterProjectionView>> ReadCharacterProjectionAsync(
        CharacterProjectionQuery query, OperationContext context);
}

public interface CharacterSheetCommandPort
{
    Task<MutationResult<CharacterSheetView>> AllocateAttributeAsync(
        AllocateCharacterAttributeArgs args, OperationContext context);
}
/// <summary>W11 T11.5e canonical sheet revision history host contract.</summary>
public sealed record CharacterSheetHistoryEntry(
    int Revision,
    IReadOnlyDictionary<string, int> Scores,
    int UnspentPoints,
    int HpCurrent,
    int HpMax,
    string? RequestId);

public sealed record CharacterSheetHistoryView(
    string CharacterId,
    IReadOnlyList<CharacterSheetHistoryEntry> Entries);

public sealed record CharacterSheetHistoryQuery(string? CharacterId = null, string? ChatId = null);

public interface CharacterSheetHistoryReadPort
{
    Task<ReadResult<CharacterSheetHistoryView>> ReadHistoryAsync(
        CharacterSheetHistoryQuery query, OperationContext context);
}
/// <summary>W11 T11.5e canonical carried-inventory read contract.</summary>
public sealed record CharacterInventoryItemView(
    string Id,
    string Name,
    int Quantity,
    ContentRef? ItemRef);

public sealed record CharacterInventoryView(
    string CharacterId,
    int Revision,
    IReadOnlyList<CharacterInventoryItemView> Items,
    IReadOnlyDictionary<string, double>? Coins);

public interface CharacterInventoryReadPort
{
    Task<ReadResult<CharacterInventoryView>> ReadInventoryAsync(
        CharacterProjectionQuery query, OperationContext context);
}
