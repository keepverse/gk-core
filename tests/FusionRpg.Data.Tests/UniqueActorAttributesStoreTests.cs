using FusionRpg.Core.Characters;
using FusionRpg.Data.Tests;
using Xunit;

namespace FusionRpg.Data.Tests;

public class UniqueActorAttributesStoreTests
{
    static CharacterAttributeRules Rules() =>
        new(1, 1, 1, 12, 3, 20, 2, 20, 11, 220, 250);

    static (DataTestStore Test, string ActorId, long PlayerId) CreateWithActor()
    {
        var test = DataTestStore.Create();
        var pid = test.Store.GetCurrentPlayerId();
        var actor = test.Store.CreateUniqueActor(pid, "plant", 3);
        return (test, actor.InstanceId, pid);
    }

    [Fact]
    public void Ensure_seeds_canonical_defaults_for_a_minted_actor()
    {
        var (test, actorId, _) = CreateWithActor();
        using var _t = test;
        var rules = Rules();
        var state = test.Store.EnsureUniqueActorAttributes(actorId, rules);

        Assert.NotNull(state);
        Assert.Equal(12, state!.Scores.Count);
        Assert.All(state.Scores.Values, v => Assert.Equal(1, v));
        Assert.Equal(12, state.UnspentPoints);
        Assert.Equal(22, state.HpMax);
        Assert.Equal(22, state.HpCurrent);
        Assert.Equal(1, state.Revision);

        var actor = test.Store.GetUniqueActor(actorId);
        Assert.NotNull(actor);
        Assert.Equal(1, actor!.Level);
        Assert.Equal(0, actor.Xp);
        Assert.NotNull(test.Store.GetUniqueActorAttributes(actorId));
    }

    [Fact]
    public void Allocate_persists_scores_unspent_hp_and_revision_across_reopen()
    {
        var (test, actorId, _) = CreateWithActor();
        using var _t = test;
        var rules = Rules();
        test.Store.EnsureUniqueActorAttributes(actorId, rules);

        var might = test.Store.AllocateUniqueActorAttribute(actorId, "Might", 2, 1, rules);
        Assert.True(might.Accepted);
        Assert.Equal(3, might.State!.Score("Might"));
        Assert.Equal(10, might.State.UnspentPoints);

        var vigor = test.Store.AllocateUniqueActorAttribute(actorId, "Vigor", 1, 2, rules);
        Assert.True(vigor.Accepted);
        Assert.Equal(2, vigor.State!.Score("Vigor"));
        Assert.Equal(24, vigor.State.HpMax);
        Assert.Equal(24, vigor.State.HpCurrent);
        Assert.Equal(9, vigor.State.UnspentPoints);
        Assert.Equal(3, vigor.State.Revision);

        using var second = test.Reopen();
        var reloaded = second.GetUniqueActorAttributes(actorId);
        Assert.NotNull(reloaded);
        Assert.Equal(3, reloaded!.Score("Might"));
        Assert.Equal(2, reloaded.Score("Vigor"));
        Assert.Equal(9, reloaded.UnspentPoints);
        Assert.Equal(24, reloaded.HpMax);
        Assert.Equal(24, reloaded.HpCurrent);
        Assert.Equal(3, reloaded.Revision);
        Assert.Equal(12, reloaded.Scores.Count);
    }

    [Fact]
    public void Allocate_refusals_leave_state_unchanged()
    {
        var (test, actorId, _) = CreateWithActor();
        using var _t = test;
        var rules = Rules();
        test.Store.EnsureUniqueActorAttributes(actorId, rules);

        Assert.False(test.Store.AllocateUniqueActorAttribute(actorId, "Strength", 1, 1, rules).Accepted);
        Assert.False(test.Store.AllocateUniqueActorAttribute(actorId, "Might", 0, 1, rules).Accepted);
        Assert.False(test.Store.AllocateUniqueActorAttribute(actorId, "Might", 13, 1, rules).Accepted);
        Assert.False(test.Store.AllocateUniqueActorAttribute(actorId, "Might", 1, 99, rules).Accepted);
        Assert.False(test.Store.AllocateUniqueActorAttribute("missing-actor", "Might", 1, null, rules).Accepted);

        var unchanged = test.Store.GetUniqueActorAttributes(actorId)!;
        Assert.Equal(1, unchanged.Score("Might"));
        Assert.Equal(12, unchanged.UnspentPoints);
        Assert.Equal(1, unchanged.Revision);
        Assert.Equal(22, unchanged.HpMax);
    }

    [Fact]
    public void Two_actors_have_independent_attribute_rows()
    {
        var (test, actorId, playerId) = CreateWithActor();
        using var _t = test;
        var rules = Rules();
        var other = test.Store.CreateUniqueActor(playerId, "plant", 4);
        test.Store.EnsureUniqueActorAttributes(actorId, rules);
        test.Store.EnsureUniqueActorAttributes(other.InstanceId, rules);

        Assert.True(test.Store.AllocateUniqueActorAttribute(actorId, "Agility", 3, 1, rules).Accepted);

        var first = test.Store.GetUniqueActorAttributes(actorId)!;
        var second = test.Store.GetUniqueActorAttributes(other.InstanceId)!;
        Assert.Equal(4, first.Score("Agility"));
        Assert.Equal(9, first.UnspentPoints);
        Assert.Equal(1, second.Score("Agility"));
        Assert.Equal(12, second.UnspentPoints);
        Assert.Equal(1, second.Revision);
    }

    [Fact]
    public void Award_xp_levels_up_grants_three_points_and_keeps_hp_rule()
    {
        var (test, actorId, _) = CreateWithActor();
        using var _t = test;
        var rules = Rules();
        test.Store.EnsureUniqueActorAttributes(actorId, rules);

        // 160 XP on the canonical curve: crosses level 1 (100) -> level 2 with 60 toward next; +3 points.
        var award = test.Store.AwardUniqueActorXp(actorId, 160);
        Assert.True(award.Ok, award.Reason);
        Assert.Equal(1, award.LevelsGained);

        var state = test.Store.GetUniqueActorAttributes(actorId)!;
        Assert.Equal(2, state.Revision);
        Assert.Equal(15, state.UnspentPoints);
        Assert.Equal(22, state.HpMax);

        var actor = test.Store.GetUniqueActor(actorId)!;
        Assert.Equal(2, actor.Level);
        Assert.Equal(60, actor.Xp);

        // Allocating Vigor after the level grant follows 20 + 2×Vigor.
        var alloc = test.Store.AllocateUniqueActorAttribute(actorId, "Vigor", 2, state.Revision, rules);
        Assert.True(alloc.Accepted);
        Assert.Equal(3, alloc.State!.Score("Vigor"));
        Assert.Equal(26, alloc.State.HpMax); // 20 + 2×3
        Assert.Equal(13, alloc.State.UnspentPoints);
    }

    [Fact]
    public void Minted_actor_is_seeded_when_the_rules_hub_is_configured()
    {
        // The assembly bootstrap configures CharacterAttributeRulesHub with the canonical rules;
        // never re-configure/reset it here (a parallel class may be reading it).
        var test = DataTestStore.Create();
        using var _t = test;
        Assert.True(CharacterAttributeRulesHub.IsConfigured);
        var pid = test.Store.GetCurrentPlayerId();
        var actor = test.Store.CreateUniqueActor(pid, "plant", 3);
        var state = test.Store.GetUniqueActorAttributes(actor.InstanceId);
        Assert.NotNull(state);
        Assert.Equal(12, state!.Scores.Count);
        Assert.Equal(12, state.UnspentPoints);
        Assert.Equal(22, state.HpMax);
        Assert.Equal(1, state.Revision);
    }
}
