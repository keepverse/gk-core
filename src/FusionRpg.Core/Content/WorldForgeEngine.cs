using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Composition root / facade for the headless content engine (blueprint
/// `WorldForgeContentEngine`): holds store + ledger, delegates to catalog,
/// world authoring and authoring services. No domain state of its own.
/// </summary>
public sealed class WorldForgeContentEngine :
    ContentCatalogPort,
    WorldForgeResolutionPort,
    WorldPresetAuthoringPort,
    ContentAuthoringPort,
    EncounterResolutionPort,
    LootTablePort,
    RewardResolverPort,
    BattlefieldResolverPort,
    MapProfileResolverPort,
    CharacterCreationContentResolverPort
{
    readonly ContentStore _store;
    readonly MutationLedger _ledger;
    readonly ContentCatalogService _catalog;
    readonly WorldPresetAuthoringService _worldAuthoring;
    readonly ContentAuthoringService _authoring;

    public WorldForgeContentEngine(ContentStore? store = null, MutationLedger? ledger = null)
    {
        _store = store ?? new ContentStore();
        _ledger = ledger ?? new MutationLedger();
        _catalog = new ContentCatalogService(_store);
        _worldAuthoring = new WorldPresetAuthoringService(_store, _ledger);
        _authoring = new ContentAuthoringService(_store, _ledger);
    }

    public ContentStore Store => _store;
    public MutationLedger Ledger => _ledger;

    public Task<ReadResult<ContentPackManifest>> ResolvePackAsync(ContentPackPin pin) =>
        _catalog.ResolvePackAsync(pin);

    public Task<ReadResult<ContentDocumentInfo>> ResolveDocumentAsync(ContentRef contentRef) =>
        _catalog.ResolveDocumentAsync(contentRef);

    public Task<ReadResult<ContentDocument>> ReadDocumentAsync(ContentRef contentRef) =>
        _catalog.ReadDocumentAsync(contentRef);

    public Task<ReadResult<IReadOnlyList<ContentDocumentInfo>>> ListDocumentsAsync(ContentListQuery query) =>
        _catalog.ListDocumentsAsync(query);

    public Task<ReadResult<WorldResolution>> ResolveWorldAsync(WorldPreset preset, ContentResolutionContext context) =>
        Task.FromResult(WorldResolver.ResolveWorldContent(_store, preset, context));

    public Task<MutationResult<WorldResolution>> CreateWorldPresetAsync(WorldPreset preset, OperationContext context) =>
        _worldAuthoring.CreateWorldPresetAsync(preset, context);

    public Task<ReadResult<ContentEditPreview>> PreviewEditAsync(ContentEditPlan plan, OperationContext context) =>
        _authoring.PreviewEditAsync(plan, context);

    public Task<MutationResult<ContentPackPin>> ApplyEditAsync(ContentEditPlan plan, string previewDigest, OperationContext context) =>
        _authoring.ApplyEditAsync(plan, previewDigest, context);

    /// <summary>Reverts the last applied edit snapshot (additive helper, blueprint `undoLastEdit`).</summary>
    public Task<MutationResult<ContentPackPin>> UndoLastEditAsync(OperationContext context) =>
        _authoring.UndoLastEditAsync(context);

    public Task<ReadResult<ForgeResolvedEncounterSpec>> ResolveAsync(ForgeEncounterResolutionRequest request) =>
        Task.FromResult(EncounterResolver.ResolveEncounterContent(_store, request));

    public Task<ReadResult<LootResolution>> ResolveLootAsync(LootResolutionRequest request) =>
        Task.FromResult(LootResolver.ResolveLootContent(_store, request));

    public Task<ReadResult<RewardResolution>> ResolveRewardAsync(ForgeRewardResolutionRequest request) =>
        Task.FromResult(RewardResolver.ResolveRewardContent(_store, request));

    public Task<ReadResult<BattlefieldResolution>> ResolveBattlefieldAsync(BattlefieldResolutionRequest request) =>
        Task.FromResult(BattlefieldResolver.ResolveBattlefieldContent(_store, request));

    public Task<ReadResult<MapProfileResolution>> ResolveMapProfileAsync(string mapRef, ContentResolutionContext context) =>
        Task.FromResult(MapProfileResolver.ResolveMapProfileContent(_store, mapRef, context));

    /// <summary>Map time scale from the resolved profile (blueprint `resolveMapTimeScale`).</summary>
    public Task<ReadResult<MapTimeScale>> ResolveMapTimeScaleAsync(string mapRef, ContentResolutionContext context) =>
        Task.FromResult(MapProfileResolver.ResolveMapTimeScale(_store, mapRef, context));

    public Task<ReadResult<ResolvedCharacterPreset>> ResolveCharacterPresetAsync(
        CharacterCreationPreset preset, ContentResolutionContext context) =>
        Task.FromResult(CharacterPresetResolver.ResolveCharacterPresetContent(_store, preset, context));

    public static WorldForgeContentEngine Create() => new();
}
