using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data;
using FusionRpg.Data.Kernel;

namespace FusionRpg.Server;

/// <summary>
/// W10 host adapter over the canonical creation/sheet owners: materializes a
/// resolved content preset through RpgStore.CreateUnifiedCharacter (idempotent
/// by requestId) and reads a bounded character projection from the same store.
/// </summary>
public sealed class CharacterGatewayService : CharacterCreationCommandPort, CharacterProjectionReadPort, CharacterSheetCommandPort
{
    readonly RpgStore _store;
    readonly GameFlowStore? _flow;
    readonly long? _defaultPlayerId;

    public CharacterGatewayService(RpgStore store, GameFlowStore? flow = null, long? defaultPlayerId = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _flow = flow;
        _defaultPlayerId = defaultPlayerId;
    }

    static Refusal Refuse(string code, string message) => new(code, message);

    public Task<MutationResult<CreatedCharacterView>> CreateCharacterAsync(
        ResolvedCharacterPreset preset, OperationContext context)
    {
        if (preset is null)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("invalid_request", "create_character requires a resolved preset")));
        var displayName = (preset.DisplayName ?? "").Trim();
        if (displayName.Length == 0)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("invalid_name", "character displayName is required")));
        if (displayName.Length > 80)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("invalid_name", "displayName must be at most 80 characters")));
        var level = preset.Level >= 1 ? preset.Level : 1;
        long playerId;
        try
        {
            playerId = _defaultPlayerId ?? _store.GetCurrentPlayerId();
        }
        catch
        {
            playerId = 0;
        }
        var plan = new CharacterCreationPlan(
            PresetId: preset.PresetRef?.Id,
            Kind: "pc",
            DisplayName: displayName,
            SpeciesId: null,
            Side: "plant",
            TypeId: 0,
            StartingLevel: level,
            StartingXp: 0,
            Allocation: new Dictionary<string, int>(StringComparer.Ordinal),
            UnspentPoints: 0,
            HpCurrent: 0,
            HpMax: 0,
            Equipment: Array.Empty<CharacterPresetEquipment>(),
            Actions: Array.Empty<string>());
        var outcome = _store.CreateUnifiedCharacter(playerId, plan, context.RequestId);
        if (!outcome.Ok || outcome.Actor is null)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse(outcome.RefusalCode ?? "create_failed", outcome.RefusalMessage ?? "character creation failed")));
        var actor = outcome.Actor;
        var view = new CreatedCharacterView(
            CharacterId: actor.InstanceId,
            DisplayName: outcome.Replayed && !string.IsNullOrWhiteSpace(actor.DisplayName) ? actor.DisplayName : displayName,
            Level: (int)Math.Max(1, actor.Level),
            PartyId: null,
            ContentRef: preset.PresetRef,
            ContentDigest: preset.ContentDigest,
            AutoFilled: preset.AutoFilled);
        var receipt = new ReceiptRef(
            $"rc:create_character:{actor.InstanceId}:{context.RequestId}",
            context.RequestId,
            preset.ContentDigest ?? "",
            null);
        var result = outcome.Replayed
            ? MutationResult<CreatedCharacterView>.Replayed(view, receipt)
            : MutationResult<CreatedCharacterView>.Committed(view, receipt);
        return Task.FromResult(result);
    }

    string? ResolveActorId(string? explicitId, OperationContext context)
    {
        var actorId = explicitId?.Trim();
        if (string.IsNullOrEmpty(actorId) && _flow is not null && !string.IsNullOrWhiteSpace(context.ChatSessionId))
        {
            var party = _flow.GetPartyForChat(context.ChatSessionId!);
            actorId = party?.LeaderCharacterId
                ?? party?.Members.FirstOrDefault(m => m.Active)?.CharacterId
                ?? party?.Members.FirstOrDefault()?.CharacterId;
        }
        return string.IsNullOrEmpty(actorId) ? null : actorId;
    }

    static CharacterSheetSummary SummaryOf(CharacterAttributeState state) =>
        new(state.Revision, new Dictionary<string, int>(state.Scores, StringComparer.Ordinal),
            state.UnspentPoints, state.HpCurrent, state.HpMax);

    public Task<ReadResult<CharacterProjectionView>> ReadCharacterProjectionAsync(
        CharacterProjectionQuery query, OperationContext context)
    {
        var actorId = ResolveActorId(query.CharacterId, context);
        if (string.IsNullOrEmpty(actorId))
            return Task.FromResult(ReadResult<CharacterProjectionView>.Refused(
                Refuse("character_not_found", "No character id or chat party member available for projection")));
        var actor = _store.GetUniqueActor(actorId);
        if (actor is null)
            return Task.FromResult(ReadResult<CharacterProjectionView>.Refused(
                Refuse("character_not_found", $"Character \"{actorId}\" not found")));
        var attrs = _store.GetUniqueActorAttributes(actorId);
        var view = new CharacterProjectionView(
            CharacterId: actor.InstanceId,
            Revision: attrs?.Revision ?? 1,
            DisplayName: string.IsNullOrWhiteSpace(actor.DisplayName) ? actor.InstanceId : actor.DisplayName!,
            Level: (int)Math.Max(1, actor.Level),
            ContentDigest: null,
            AutoFilled: null,
            Sheet: attrs is null ? null : SummaryOf(attrs));
        return Task.FromResult(ReadResult<CharacterProjectionView>.Success(view));
    }

    public Task<MutationResult<CharacterSheetView>> AllocateAttributeAsync(
        AllocateCharacterAttributeArgs args, OperationContext context)
    {
        if (args is null || string.IsNullOrWhiteSpace(args.AttributeId))
            return Task.FromResult(MutationResult<CharacterSheetView>.Refused(Refuse("invalid_request", "attributeId is required")));
        var actorId = ResolveActorId(args.CharacterId, context);
        if (string.IsNullOrEmpty(actorId))
            return Task.FromResult(MutationResult<CharacterSheetView>.Refused(Refuse("character_not_found", "No character id or chat party member available for allocation")));
        if (!CharacterAttributeRulesHub.IsConfigured)
            return Task.FromResult(MutationResult<CharacterSheetView>.Refused(Refuse("rules_unconfigured", "character attribute rules are not configured")));
        var result = _store.AllocateUniqueActorAttribute(
            actorId, args.AttributeId, args.Points, args.ExpectedRevision, CharacterAttributeRulesHub.Rules);
        if (!result.Accepted || result.State is null)
            return Task.FromResult(MutationResult<CharacterSheetView>.Refused(
                Refuse(result.Code, result.Message), ReceiptFor(result.State, actorId, context)));
        var state = result.State;
        var view = new CharacterSheetView(
            actorId, state.Revision, new Dictionary<string, int>(state.Scores, StringComparer.Ordinal),
            state.UnspentPoints, state.HpCurrent, state.HpMax);
        return Task.FromResult(MutationResult<CharacterSheetView>.Committed(
            view, ReceiptFor(state, actorId, context)!));
    }

    static ReceiptRef? ReceiptFor(CharacterAttributeState? state, string actorId, OperationContext context)
    {
        if (state is null) return null;
        return new ReceiptRef(
            $"rc:allocate_attribute:{actorId}:{context.RequestId}",
            context.RequestId,
            $"sheet:{state.Revision}",
            null);
    }
}
