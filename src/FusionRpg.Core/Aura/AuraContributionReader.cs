using FusionRpg.Core.Characters;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;

namespace FusionRpg.Core.Aura;

/// <summary>Q2 / AE-2B.3: the ONE contributor turning active authored auras into ActorHub bound
/// derived atoms. Both the sheet projection and battle consume these atoms; labels are
/// <c>aura:{id}</c> (GG-49), values come from B4 absolute-attribute magnitude, never share/P(Theta).
/// The container binding path may override the channel list (world-buff container readable) but never
/// invents a magnitude of its own.</summary>
public static class AuraContributionReader
{
    /// <summary>Bound atoms for <paramref name="activeAuraIds"/> against one actor's absolute
    /// attributes/level. Optional <paramref name="channelsByAura"/> comes from a real world-buff
    /// container binding when present; otherwise the authored catalog channel list is used.</summary>
    public static IReadOnlyList<BoundDerivedAtom> BoundAtomsFor(
        int level,
        CharacterAttributeState attributes,
        IEnumerable<string> activeAuraIds,
        AuraTuning auraTuning,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? channelsByAura = null)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        if (activeAuraIds is null) return Array.Empty<BoundDerivedAtom>();
        if (auraTuning is null) throw new ArgumentNullException(nameof(auraTuning));
        var list = new List<BoundDerivedAtom>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in activeAuraIds)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var auraId = raw.Trim();
            if (!seen.Add(auraId)) continue;
            if (!AuraContentCatalog.IsKnown(auraId)) continue; // fail closed, not throw on stale saved id
            var row = AuraContentCatalog.Resolve(auraId);
            var channels = channelsByAura is not null
                && channelsByAura.TryGetValue(auraId, out var containerChannels)
                && containerChannels is { Count: > 0 }
                ? containerChannels
                : row.GrantChannels;
            if (channels.Count == 0) continue;
            var rung = AuraContentCatalog.RungForLevel(level);
            var score = attributes.Score(row.Scaling.AttributeId);
            for (var i = 0; i < channels.Count; i++)
            {
                var value = AuraMagnitude.ChannelValue(i, channels.Count, rung, score, row.Scaling, auraTuning);
                if (value == 0) continue;
                list.Add(new BoundDerivedAtom(
                    channels[i], DerivedModifierOp.Flat, value,
                    ContributionSourceIds.Aura(auraId)));
            }
        }
        return list;
    }
}
