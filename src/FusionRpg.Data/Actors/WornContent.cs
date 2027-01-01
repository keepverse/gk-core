using FusionRpg.Core.Battle;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Items;
using FusionRpg.Core.Items.Sockets;
using FusionRpg.Core.Stats.Derived;

namespace FusionRpg.Data;

/// <summary>Everything bound to a saved actor that gives it something: worn items with their sockets,
/// combinations and titles, and the magnitudes its species was born with. Each line keeps its source.</summary>
static class WornContent
{
    public static IReadOnlyList<EquippedAtomInput> Of(RpgStore store, string specimenId)
    {
        var roleToItem = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in store.ListAssignments(specimenId))
            roleToItem[ItemRoles.Id(a.Role)] = a.RefId;

        var resolution = store.ResolveBindings(
            new OwnerScope(OwnerKind.UniqueActor, specimenId),
            new BindContext(RuntimeId.Battle));

        if (resolution.AtomsByBinding is null || resolution.AtomsByBinding.Count == 0)
            return Array.Empty<EquippedAtomInput>();

        var inputs = new List<EquippedAtomInput>();
        // Socket rows by host instance, resolved lazily per host and cached for the call: an insert
        // binding's InstanceId is the gem's own instance (never the host's), so the socket index for
        // its SourceId comes from re-reading the host's rows here, at resolve time — never persisted
        // (§8.1: contributions are ephemeral per resolve, never a SQLite ledger).
        var socketsByHost = new Dictionary<string, IReadOnlyList<SocketSlot>>(StringComparer.Ordinal);
        // SSH4.7 (spec-combo-bind §3): the host's CURRENT combination targets, resolved lazily per host
        // with the ONE evaluator the projection uses. A binding is recognised only while its id is one of
        // these — a word that stopped firing contributes nothing, and no private fold of combat numbers
        // is introduced (guard-actor-hub).
        var combosByHost = new Dictionary<string, IReadOnlyList<ComboBindTarget>>(StringComparer.Ordinal);
        foreach (var binding in resolution.Bindings)
        {
            if (!resolution.AtomsByBinding.TryGetValue(binding.BindingId, out var atoms)) continue;

            // Q4 / AE-2.2: creature-trait bindings are deploy-reconciled leftovers; traits now
            // contribute read-time from profile.TraitIds in the traits contributor, so
            // reading the binding here would double count. Skip that source entirely.
            if (string.Equals(binding.Source, AtomBindingSources.CreatureTrait, StringComparison.Ordinal))
                continue;
            if (string.Equals(binding.Source, AtomBindingSources.CreatureMagnitude, StringComparison.Ordinal))
            {
                var speciesId = SpeciesIdForMagnitudeBinding(store, specimenId, binding);
                if (string.IsNullOrWhiteSpace(speciesId)) continue;
                var speciesSource = ContributionSourceIds.SpeciesMagnitude(speciesId);
                foreach (var atom in atoms)
                    inputs.Add(new EquippedAtomInput("species", speciesId, atom,
                        SourceIdOverride: speciesSource));
                continue;
            }
            if (!IsEquipSource(binding.Source)) continue;

            var role = string.IsNullOrWhiteSpace(binding.Slot) ? "unknown" : binding.Slot!;
            if (!roleToItem.TryGetValue(role, out var itemRef))
                itemRef = binding.InstanceId;

            // A combination binding: the id is deterministic (`cmb:{host}#c{circuit}:{containerId}`),
            // carries the host's role, and is recognised ONLY against the host's current targets.
            if (!string.Equals(binding.InstanceId, itemRef, StringComparison.Ordinal)
                && binding.InstanceId.StartsWith("cmb:", StringComparison.Ordinal))
            {
                if (!combosByHost.TryGetValue(itemRef, out var combos))
                {
                    if (!socketsByHost.TryGetValue(itemRef, out var hostSockets))
                        socketsByHost[itemRef] = hostSockets = store.GetSockets(itemRef);
                    combosByHost[itemRef] = combos = store.ComboTargetsFor(itemRef, hostSockets);
                }
                var target = combos.FirstOrDefault(t =>
                    string.Equals(t.ComboInstanceId, binding.InstanceId, StringComparison.Ordinal));
                if (target.ComboInstanceId is null) continue;   // no current target: contributes nothing
                foreach (var atom in atoms)
                    inputs.Add(new EquippedAtomInput(
                        role, itemRef, atom, SocketIndex: null,
                        ComboId: target.Result.ComboId, Circuit: target.Circuit));
                continue;
            }
            int? socketIndex = null;
            if (!string.Equals(binding.InstanceId, itemRef, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(binding.Slot))
            {
                // Either an insert (the binding id carries the gem's instance while the slot carries
                // the host's role) or a stale host binding (re-equipped since the last materialize,
                // reaped on the next). The two are distinguished by the host's own socket rows, never
                // guessed: a matching socket mints the insert id with its index; anything else keeps
                // the exact pre-T21 behavior below (Equip mint against the mapped ref), so no existing
                // flow changes shape. Skipping a socketless match would drop a real number; inventing
                // an Equip mint for a real insert would misattribute one — the lookup avoids both.
                if (!socketsByHost.TryGetValue(itemRef, out var sockets))
                    socketsByHost[itemRef] = sockets = store.GetSockets(itemRef);
                var match = sockets.FirstOrDefault(s =>
                    string.Equals(s.InsertInstanceId, binding.InstanceId, StringComparison.Ordinal));
                if (match.InsertInstanceId is { Length: > 0 })
                {
                    socketIndex = match.Index;
                }
                else if (IsGemInstance(store, binding.InstanceId))
                {
                    // A stale insert binding: socketed after the last materialize emptied (or moved)
                    // the socket, reaped on the next. Skipped, not Equip-minted — attributing the
                    // gem's atoms to the host would be the wrong-but-plausible defect the Insert arm
                    // exists to prevent, and skipping self-heals at the next reconcile.
                    continue;
                }
                // Otherwise a stale host binding (re-equipped since the last materialize): keep the
                // exact pre-T21 Equip mint below, misattribution and all — changing it is a separate
                // program's reconciliation decision, not this module's.
            }
            foreach (var atom in atoms)
                inputs.Add(new EquippedAtomInput(role, itemRef, atom, socketIndex));
        }

        return inputs;
    }

    /// <summary>Whether an instance id names a gem (insert) rather than equipment: resolved through
    /// the instance's container kind, never guessed from id shape. Slow path only — called solely
    /// for bindings that matched neither their host ref nor any socket row.</summary>
    static bool IsGemInstance(RpgStore store, string instanceId)
    {
        var instance = store.GetInstance(instanceId);
        var container = instance is null ? null : store.GetContainer(instance.ContainerId);
        return container is not null && container.Kind == FusionRpg.Core.Effects.Atoms.ContainerKind.Gem;
    }

    /// <summary>Equip-family source tags: the equipment reconciler (<c>unique-equip</c>), item
    /// module 4's runtime projection (<c>equip-assign</c>) and the existing actor-title equip path
    /// (<c>title:{instanceId}</c>, slot <c>title-N</c>) all mint <c>equip:{role}:{itemRef}</c> labels
    /// (TitleHubReachTests pins the title contract). Trait and species-magnitude bindings are
    /// deliberately excluded and routed above.</summary>
    static bool IsEquipSource(string? source) =>
        string.Equals(source, AtomBindingSources.UniqueEquip, StringComparison.Ordinal)
        || string.Equals(source, AtomBindingSources.EquipAssign, StringComparison.Ordinal)
        || (source is not null && source.StartsWith(AtomBindingSources.TitlePrefix, StringComparison.Ordinal));

    static string SpeciesIdForMagnitudeBinding(RpgStore store, string specimenId, BindingRow binding)
    {
        var speciesId = store.GetCreatureProfile(specimenId)?.SpeciesId;
        if (!string.IsNullOrWhiteSpace(speciesId)) return speciesId.Trim();
        const string prefix = "trait.species-magnitude-";
        if (binding.Slot is not null && binding.Slot.StartsWith(prefix, StringComparison.Ordinal)
            && binding.Slot.Length > prefix.Length)
            return binding.Slot[prefix.Length..].Trim();
        return "";
    }
}
