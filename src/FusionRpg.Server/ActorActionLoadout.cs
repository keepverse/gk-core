using FusionRpg.Core.Actions;
using FusionRpg.Core.Actions.Loadout;
using FusionRpg.Core.Actions.Unlock;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Items.Grants;
using FusionRpg.Data;

namespace FusionRpg.Server;

/// <summary>The ONE read of an actor's equipped action loadout (shared by web squad build and the
/// unified actor sheet projection, AE-2.4). Reads both grant lifetimes and applies auto-equip when no
/// loadout row exists; never a second copy of the selection logic.</summary>
public static class ActorActionLoadout
{
    public static IReadOnlyList<string> HeldActionIdsFor(string instanceId, RpgStore store)
    {
        var unlockLadderGrants = new OwnerScope(OwnerKind.UniqueActor, instanceId);
        var entityScope = new OwnerScope(OwnerKind.Entity, instanceId);
        return store.ListGrants(unlockLadderGrants)
            .Concat(store.ListGrants(entityScope))
            .Select(g => store.GetAction(g.ActionId))
            .Where(a => a is { Kind: ActionKind.Skill })
            .Select(a => a!.ActionId)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();
    }

    public static IReadOnlyList<string> EquippedActionIdsFor(string instanceId, RpgStore store)
    {
        // Two grant sources, two lifetimes, both real. UniqueActor carries the durable unlock-ladder
        // grant (action-grant-owner-kind-durability, fixed 2026-09-07 — a specimen's hard-earned grant
        // must survive a session boundary). Entity carries an ITEM's granted action
        // (EquippedGrantProjection.GrantFor, module 19) — the opposite lifetime is deliberate:
        // unequipping the item must make the action disappear, and the boot sweep's
        // ClearSessionScopedBindings() already clears every `entity:` binding on a session boundary.
        // Reading only one scope silently drops the other grant source, so both are read and merged.
        var unlockLadderGrants = new OwnerScope(OwnerKind.UniqueActor, instanceId);
        var entityScope = new OwnerScope(OwnerKind.Entity, instanceId);

        var candidates = store.ListGrants(unlockLadderGrants)
            .Concat(store.ListGrants(entityScope))
            .Select(g => store.GetAction(g.ActionId))
            .Where(a => a is { Kind: ActionKind.Skill })
            .Select(a => new AutoEquipCandidate(a!.ActionId, a.Rung))
            .Distinct()
            .ToList();

        return store.GetLoadoutOrAutoEquip(entityScope, candidates);
    }
}
