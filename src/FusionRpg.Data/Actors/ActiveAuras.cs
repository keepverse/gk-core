using FusionRpg.Core.Actors;
using System.Text.Json;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Effects.Atoms.Power;
using FusionRpg.Core.Stats.Derived.Subsystems;
using FusionRpg.Data;

namespace FusionRpg.Data;

/// <summary>The auras a saved actor has switched on, with the channels its bound aura content grants.</summary>
static class ActiveAuras
{
    public static IReadOnlyList<SavedAura> Of(RpgStore store, string instanceId)
    {
        var active = store.GetUniqueActorAuraState(instanceId)?.ActiveAuraIds;
        if (active is not { Count: > 0 }) return Array.Empty<SavedAura>();
        var channels = ReadContainerChannels(store, instanceId);
        return active.Select(id => new SavedAura(id, channels.TryGetValue(id, out var own) ? own : Array.Empty<string>())).ToList();
    }

    /// <summary>Make the authored world-buff container path readable: read any active container
    /// binding on the actor owner (source aura) and extract its stat.derived channel list. This proves
    /// the container is reachable through the ordinary binding pipeline; magnitude still comes from
    /// the authored scaling formula, never a raw externalRef number.</summary>
    static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadContainerChannels(RpgStore store, string instanceId)
    {
        var owner = new OwnerScope(OwnerKind.UniqueActor, instanceId);
        var bindings = store.ListBindings(owner)
            .Where(b => string.Equals(b.Source, AtomBindingSources.Aura, StringComparison.Ordinal))
            .ToList();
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
