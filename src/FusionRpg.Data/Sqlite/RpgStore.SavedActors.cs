using FusionRpg.Core.Actors;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Saves;

namespace FusionRpg.Data;

public sealed partial class RpgStore : ISavedActors
{
    /// <summary>The one place a saved actor is resolved: sheet, squad, siege and audit all ask it.</summary>
    public ActorHost Actors => new(this);

    public static string CommanderScopeKey(long playerId) => $"player:{playerId}";

    /// <summary>Reads everything the save holds about one actor. Worn items are projected first, so a broken or
    /// out-levelled item counts the same for every reader.</summary>
    SavedActor ISavedActors.Load(string actorId)
    {
        var actor = GetUniqueActor(actorId) ?? throw new KeyNotFoundException($"no saved actor '{actorId}'");
        var level = (int)Math.Max(1, actor.Level);
        var rules = CharacterAttributeRulesHub.Rules;
        MaterializeRolledEquipRuntime(actorId, level);
        var profile = GetCreatureProfile(actorId);
        var species = profile is not null && CreatureSpeciesCatalog.IsConfigured && CreatureSpeciesCatalog.IsKnown(profile.SpeciesId)
            ? CreatureSpeciesCatalog.Get(profile.SpeciesId) : null;
        var speciesId = profile?.SpeciesId ?? "";
        var empire = SpecimenOwnerEmpire(actorId)?.Empire ?? HumanEmpireOf(actor.PlayerId);
        return new SavedActor(
            actorId, speciesId, species?.CreatureTypeId ?? actor.TypeId, level,
            species?.ElementPrimary, species?.ElementSecondary, species?.AttackIntervalMs ?? 0,
            EnsureUniqueActorAttributes(actorId, rules) ?? CharacterAttributeSheetEngine.Create(actorId, level, rules),
            WornContent.Of(this, actorId),
            OpenTreeNodes.Of(this, actor.PlayerId),
            profile?.TraitIds ?? new List<string>(), profile?.Star ?? 0, GetContract(actorId)?.Loyalty ?? 0,
            string.IsNullOrWhiteSpace(speciesId)
                ? Array.Empty<Core.Creatures.Layers.ProjectedLayerRow>()
                : SpeciesLayersForSpecimen(new EmpireRef(new SaveId(actor.PlayerId), empire), speciesId),
            ActiveAuras.Of(this, actorId),
            ActorActionLoadout.EquippedActionIdsFor(actorId, this));
    }
}
