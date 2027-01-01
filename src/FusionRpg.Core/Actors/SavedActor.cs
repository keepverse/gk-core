using FusionRpg.Core.Battle;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.PassiveTree.Resolve;
using FusionRpg.Core.Stats.Derived;

namespace FusionRpg.Core.Actors;

/// <summary>Everything a save holds that shapes one actor, system by system. Nothing here is optional: a
/// store that has no data for a system says so with an empty list.</summary>
public sealed record SavedActor(
    string Id, string SpeciesId, int TypeId, int Level,
    ElementTypeId? ElementPrimary, ElementTypeId? ElementSecondary, long AttackIntervalMs,
    CharacterAttributeState Attributes,
    IReadOnlyList<EquippedAtomInput> Items,
    IReadOnlyList<TreeLine> Tree,
    IReadOnlyList<string> TraitIds, int Star, int Loyalty,
    IReadOnlyList<ProjectedLayerRow> SpeciesLayers,
    IReadOnlyList<SavedAura> Auras,
    IReadOnlyList<string> ActionIds);

/// <summary>An aura switched on, and the channels its content grants.</summary>
public sealed record SavedAura(string AuraId, IReadOnlyList<string> Channels);

/// <summary>Where saved actors come from. An unknown id throws: it must never look like a bare actor.</summary>
public interface ISavedActors
{
    SavedActor Load(string actorId);
}

/// <summary>The saved actors of a fight that was written down. Also the source of a fight that has none.</summary>
public sealed class RecordedActors : ISavedActors
{
    readonly Dictionary<string, SavedActor> _byId;

    public RecordedActors(IEnumerable<SavedActor> actors) =>
        _byId = actors.ToDictionary(a => a.Id, StringComparer.Ordinal);

    public SavedActor Load(string actorId) => _byId.TryGetValue(actorId, out var actor)
        ? actor
        : throw new KeyNotFoundException($"no saved actor '{actorId}'");
}
