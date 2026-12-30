using FusionRpg.Core.Characters;
using FusionRpg.Data.Tests;
using Xunit;

namespace FusionRpg.Data.Tests;

public class CharacterCreationStoreTests
{
    static CharacterAttributeRules Rules() =>
        new(1, 1, 1, 12, 3, 20, 2, 20, 11, 220, 250);

    static CharacterCreationPlan Plan(int level = 1, int hp = 22) =>
        new(
            PresetId: "pc-default", Kind: "pc", DisplayName: "Aria", SpeciesId: null,
            Side: "plant", TypeId: 0, StartingLevel: level, StartingXp: 0,
            Allocation: new Dictionary<string, int>(StringComparer.Ordinal),
            UnspentPoints: 12 + 3 * (level - 1), HpCurrent: hp, HpMax: hp,
            Equipment: Array.Empty<CharacterPresetEquipment>(),
            Actions: Array.Empty<string>());

    [Fact]
    public void Blank_create_writes_one_actor_with_twelve_base_scores_hp_xp_and_unspent_budget()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.Create();
        var pid = test.Store.GetCurrentPlayerId();
        var outcome = test.Store.CreateUnifiedCharacter(pid, Plan(), "req-blank");
        Assert.True(outcome.Ok, outcome.RefusalMessage);
        Assert.False(outcome.Replayed);
        var actor = outcome.Actor!;
        Assert.Equal("Aria", actor.DisplayName);
        Assert.Equal(1, actor.Level);
        Assert.Equal(0, actor.Xp);
        var state = outcome.Attributes!;
        Assert.Equal(12, state.Scores.Count);
        Assert.All(state.Scores.Values, v => Assert.Equal(1, v));
        Assert.Equal(12, state.UnspentPoints);
        Assert.Equal(22, state.HpMax);
        Assert.Equal(22, state.HpCurrent);
        Assert.Equal(1, state.Revision);

        // Reopen persists one actor and the canonical attributes; no second store was touched.
        using var second = test.Reopen();
        var reread = second.GetUniqueActorAttributes(actor.InstanceId)!;
        Assert.Equal(12, reread.Scores.Count);
        Assert.Equal("Aria", second.GetUniqueActor(actor.InstanceId)!.DisplayName);
        Assert.Single(second.ListUniqueActors(pid).Items);
    }

    [Fact]
    public void Duplicate_request_id_is_idempotent_and_returns_same_actor()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.Create();
        var pid = test.Store.GetCurrentPlayerId();
        var first = test.Store.CreateUnifiedCharacter(pid, Plan(), "req-dup");
        var second = test.Store.CreateUnifiedCharacter(pid, Plan(), "req-dup");
        Assert.True(first.Ok && second.Ok);
        Assert.True(second.Replayed);
        Assert.Equal(first.Actor!.InstanceId, second.Actor!.InstanceId);
        Assert.Single(test.Store.ListUniqueActors(pid).Items);
    }

    [Fact]
    public void Allocation_preset_is_applied_and_unspent_reduced()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.Create();
        var pid = test.Store.GetCurrentPlayerId();
        var plan = Plan(level: 2, hp: 24) with
        {
            Allocation = new Dictionary<string, int>(StringComparer.Ordinal) { ["Might"] = 2, ["Vigor"] = 1 },
        };
        var outcome = test.Store.CreateUnifiedCharacter(pid, plan, "req-preset");
        Assert.True(outcome.Ok, outcome.RefusalMessage);
        var state = outcome.Attributes!;
        Assert.Equal(3, state.Score("Might"));
        Assert.Equal(2, state.Score("Vigor"));
        Assert.Equal(12, state.UnspentPoints);
        Assert.Equal(24, state.HpMax);
        Assert.Equal(24, state.HpCurrent);
    }

    [Fact]
    public void Idempotency_keys_are_scoped_by_player()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.Create();
        var firstPlayer = test.Store.GetCurrentPlayerId();
        var secondPlayer = test.Store.CreatePlayer("second-save").Id;
        var first = test.Store.CreateUnifiedCharacter(firstPlayer, Plan(), "same-key");
        var second = test.Store.CreateUnifiedCharacter(secondPlayer, Plan() with { DisplayName = "Other" }, "same-key");
        Assert.True(first.Ok && second.Ok);
        Assert.False(second.Replayed);
        Assert.NotEqual(first.Actor!.InstanceId, second.Actor!.InstanceId);
        Assert.Equal("Other", second.Actor.DisplayName);
    }

    [Fact]
    public void Fresh_studio_actor_can_be_named_once_then_rename_is_refused()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.Create();
        var pid = test.Store.GetCurrentPlayerId();
        var outcome = test.Store.CreateUnifiedCharacter(pid, Plan() with { DisplayName = "Adventurer" }, "req-fresh");
        var id = outcome.Actor!.InstanceId;
        Assert.True(test.Store.TryNameFreshStudioActor(id, "Aria"));
        Assert.Equal("Aria", test.Store.GetUniqueActor(id)!.DisplayName);

        Assert.True(test.Store.AllocateUniqueActorAttribute(id, "Might", 1, null, Rules()).Accepted);
        Assert.False(test.Store.TryNameFreshStudioActor(id, "Changed"));
        Assert.Equal("Aria", test.Store.GetUniqueActor(id)!.DisplayName);
    }
}
