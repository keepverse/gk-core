namespace FusionRpg.Contracts;

/// <summary>
/// W10 character gateway contracts (blueprint <c>character.ts</c> /
/// <c>action-gateway.ts</c>): create_character action payload wrapper
/// <c>{ preset: ResolvedCharacterPreset }</c>, created view and projection.
/// </summary>
public sealed record CreateCharacterArgs(ResolvedCharacterPreset Preset);

public sealed record CreatedCharacterView(
    string CharacterId,
    string DisplayName,
    int Level,
    string? PartyId = null,
    ContentRef? ContentRef = null,
    string? ContentDigest = null,
    IReadOnlyList<AutoFilledField>? AutoFilled = null);

public sealed record CharacterProjectionView(
    string CharacterId,
    int Revision,
    string DisplayName,
    int? Level = null,
    string? ContentDigest = null,
    IReadOnlyList<AutoFilledField>? AutoFilled = null);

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
