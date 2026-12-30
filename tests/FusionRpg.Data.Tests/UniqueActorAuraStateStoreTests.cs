using FusionRpg.Core.Effects.Atoms;
using Xunit;

namespace FusionRpg.Data.Tests;

/// <summary>Q2 / AE-2B.2: actor-owned aura state is durable per instanceId with revision and
/// survives reopen; actors never share state; legacy player-scope aura bindings can be withdrawn.</summary>
public class UniqueActorAuraStateStoreTests
{
    [Fact]
    public void Save_read_reopen_and_actor_isolation()
    {
        using var test = DataTestStore.Create();
        var store = test.Store;
        var playerId = store.GetCurrentPlayerId();
        var a = store.CreateUniqueActor(playerId, "plant", 1);
        var b = store.CreateUniqueActor(playerId, "zombie", 2);

        var initialA = store.GetUniqueActorAuraState(a.InstanceId);
        Assert.NotNull(initialA);
        Assert.Empty(initialA!.ActiveAuraIds);
        Assert.Equal(0, initialA.Revision);

        var saved = store.SaveUniqueActorAuraState(a.InstanceId, new[] { "Might" }, expectedRevision: 0);
        Assert.True(saved.Ok);
        Assert.Equal(1, saved.State!.Revision);
        Assert.Equal(new[] { "Might" }, saved.State.ActiveAuraIds);

        var stateB = store.GetUniqueActorAuraState(b.InstanceId)!;
        Assert.Empty(stateB.ActiveAuraIds);
        Assert.Equal(0, stateB.Revision);

        using var reopened = test.Reopen();
        var afterReopen = reopened.GetUniqueActorAuraState(a.InstanceId)!;
        Assert.Equal(new[] { "Might" }, afterReopen.ActiveAuraIds);
        Assert.Equal(1, afterReopen.Revision);

        // Stale revision is refused by name, never silently overwritten.
        var stale = reopened.SaveUniqueActorAuraState(a.InstanceId, new[] { "Fortitude" }, expectedRevision: 0);
        Assert.False(stale.Ok);
        Assert.Equal("stale_revision", stale.Reason);
        Assert.Equal(new[] { "Might" }, reopened.GetUniqueActorAuraState(a.InstanceId)!.ActiveAuraIds);

        // Duplicate ids and unknown actors are refused.
        Assert.Equal("duplicate_aura_id",
            store.SaveUniqueActorAuraState(a.InstanceId, new[] { "Might", "Might" }).Reason);
        Assert.Equal("not_found", store.SaveUniqueActorAuraState("missing", new[] { "Might" }).Reason);
    }

    [Fact]
    public void Legacy_player_scope_aura_bindings_are_withdrawn_by_the_migration_cleanup()
    {
        using var test = DataTestStore.Create();
        var store = test.Store;
        var playerId = store.GetCurrentPlayerId();
        var owner = new OwnerScope(OwnerKind.Player, playerId.ToString());
        Assert.True(store.UpsertAtom(new AtomRow
        {
            AtomId = "atom.legacy-aura-check.t1", KindId = "stat.derived",
            FamilyId = "atom.legacy-aura-check", Variant = "", Tier = 1, Name = "Legacy Aura Check",
            ParamsJson = "{\"channel\":\"combat.power.omni\",\"op\":\"flat\",\"amount\":1}",
        }).IsOk);
        Assert.True(store.UpsertContainer(new ContainerRow
        {
            ContainerId = "world-buff.aura-legacy-check", Kind = ContainerKind.WorldBuff,
            Atoms = new[] { new ContainerAtomRow(1, "atom.legacy-aura-check.t1") },
        }).IsOk);
        var tuning = FusionRpg.Core.Power.PowerTuning.Build(
            1, 1, 80_000, 0, 20, 680, 1000, 25000, 250, 1000, 5000, 5000, 25000);
        var bindLegacy = store.ProduceAndBind(
            store.GetContainer("world-buff.aura-legacy-check")!, _ => Array.Empty<string>(),
            rollSeed: 0, thetaContent: 20, tuning, owner, slot: null, priority: 0,
            source: "aura", out _, out _);
        Assert.True(bindLegacy.IsOk, bindLegacy.ToString());
        var bindOther = store.ProduceAndBind(
            store.GetContainer("world-buff.aura-legacy-check")!, _ => Array.Empty<string>(),
            rollSeed: 0, thetaContent: 20, tuning, owner, slot: null, priority: 0,
            source: "other-feature", out _, out _);
        Assert.True(bindOther.IsOk, bindOther.ToString());

        Assert.Equal(1, store.WithdrawLegacyPlayerAuraBindings());
        Assert.DoesNotContain(store.ListBindings(owner), b => b.Source == "aura");
        Assert.Contains(store.ListBindings(owner), b => b.Source == "other-feature");
        Assert.Equal(0, store.WithdrawLegacyPlayerAuraBindings());
    }
}
