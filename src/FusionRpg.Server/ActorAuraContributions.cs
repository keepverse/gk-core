using System.Text.Json;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Effects.Atoms.Power;
using FusionRpg.Core.Stats.Derived.Subsystems;
using FusionRpg.Data;

namespace FusionRpg.Server;

/// <summary>Q2 / AE-2B.3: server adapter between durable active-aura state (B2), the world-buff
/// container binding (content pipeline), and the one Core AuraContributionReader/ActorHub path.</summary>
public static class ActorAuraContributions
{
    public static IReadOnlyList<BoundDerivedAtom> BoundAtomsFor(RpgStore store, string instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) return Array.Empty<BoundDerivedAtom>();
        var actor = store.GetUniqueActor(instanceId);
        if (actor is null) return Array.Empty<BoundDerivedAtom>();
        var active = store.GetUniqueActorAuraState(instanceId)?.ActiveAuraIds;
        if (active is not { Count: > 0 }) return Array.Empty<BoundDerivedAtom>();

        var rules = CharacterAttributeRulesHub.Rules;
        var attributes = store.GetUniqueActorAttributes(instanceId)
            ?? CharacterAttributeSheetEngine.Create(instanceId, (int)Math.Max(1, actor.Level), rules);
        var containerChannels = ReadContainerChannels(store, instanceId);
        return AuraContributionReader.BoundAtomsFor(
            (int)Math.Max(1, actor.Level), attributes, active, AuraTuningHub.Tuning, containerChannels);
    }

    /// <summary>Side-wide Ally scope (AE-2B.3.4): battle squad actors receive active Ally auras of
    /// their same-side teammates; Self auras stay on their owner only. Own active auras arrive via
    /// EquippedBoundAtoms.DerivedFromStore, so only OTHER actors' Ally auras are appended here.</summary>
    public static IReadOnlyList<BoundDerivedAtom> SideWideAllyAtomsFor(
        RpgStore store, string ownerInstanceId, IReadOnlyList<string> sameSideActorIds)
    {
        if (sameSideActorIds is null || sameSideActorIds.Count == 0) return Array.Empty<BoundDerivedAtom>();
        var list = new List<BoundDerivedAtom>();
        foreach (var otherId in sameSideActorIds)
        {
            if (string.IsNullOrWhiteSpace(otherId)
                || string.Equals(otherId, ownerInstanceId, StringComparison.Ordinal)) continue;
            var other = store.GetUniqueActor(otherId);
            if (other is null) continue;
            var active = store.GetUniqueActorAuraState(otherId)?.ActiveAuraIds;
            if (active is not { Count: > 0 }) continue;
            var allyRows = active
                .Where(AuraContentCatalog.IsKnown)
                .Select(AuraContentCatalog.Resolve)
                .Where(r => r.Scope.IsAlly)
                .Select(r => r.AuraId)
                .ToList();
            if (allyRows.Count == 0) continue;
            var rules = CharacterAttributeRulesHub.Rules;
            var attrs = store.GetUniqueActorAttributes(otherId)
                ?? CharacterAttributeSheetEngine.Create(otherId, (int)Math.Max(1, other.Level), rules);
            var containerChannels = ReadContainerChannels(store, otherId);
            list.AddRange(AuraContributionReader.BoundAtomsFor(
                (int)Math.Max(1, other.Level), attrs, allyRows, AuraTuningHub.Tuning, containerChannels));
        }
        return list;
    }

    /// <summary>Make the authored world-buff container path readable: read any active container
    /// binding on the actor owner (source aura) and extract its stat.derived channel list. This proves
    /// the container is reachable through the ordinary binding pipeline; magnitude still comes from
    /// the authored scaling formula, never a raw externalRef number.</summary>
    static IReadOnlyDictionary<string, IReadOnlyList<string>>? ReadContainerChannels(RpgStore store, string instanceId)
    {
        var owner = new OwnerScope(OwnerKind.UniqueActor, instanceId);
        var bindings = store.ListBindings(owner)
            .Where(b => string.Equals(b.Source, AuraBindingProducer.Source, StringComparison.Ordinal))
            .ToList();
        if (bindings.Count == 0) return null;
        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            var instance = store.GetInstance(binding.InstanceId);
            if (instance is null) continue;
            var auraId = AuraContentCatalog.AuraIdForContainer(instance.ContainerId);
            if (string.IsNullOrWhiteSpace(auraId)) continue;
            var container = store.GetContainer(instance.ContainerId);
            if (container is null || container.Kind is not (ContainerKind.WorldBuff or ContainerKind.Skill))
                continue;
            var channels = new List<string>();
            foreach (var atomRef in container.Atoms.OrderBy(a => a.Seq))
            {
                var atom = store.GetAtom(atomRef.AtomId);
                if (atom is null || !string.Equals(atom.KindId, "stat.derived", StringComparison.Ordinal)) continue;
                string? channel = null;
                try
                {
                    using var doc = JsonDocument.Parse(atom.ParamsJson);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object
                        && doc.RootElement.TryGetProperty("channel", out var chEl)
                        && chEl.ValueKind == JsonValueKind.String)
                        channel = chEl.GetString();
                }
                catch (JsonException) { continue; }
                if (!string.IsNullOrEmpty(channel) && !channels.Contains(channel, StringComparer.Ordinal))
                    channels.Add(channel);
            }
            if (channels.Count > 0) map[auraId] = channels;
        }
        return map;
    }
}
