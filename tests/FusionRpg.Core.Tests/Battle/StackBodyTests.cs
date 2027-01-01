using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using System.Text.Json;
using FusionRpg.Core.Battle;
using Xunit;

namespace FusionRpg.Core.Tests.Battle;

/// <summary>
/// Stack body (register row 21, fantasy legion slice Wave 4): a null count is the
/// identity (serialization absent, scale ×1, heal unbounded by the stack rule);
/// with a count, living units derive from the pool, outgoing damage scales at the
/// one dispatch site, overflow kills whole units first, and heals never resurrect.
/// </summary>
public class StackBodyTests
{
    [Fact]
    public void Arithmetic_round_trips_and_bounds()
    {
        Assert.Equal(95, StackArithmetic.EffectivePool(10, 10, 5));
        Assert.Equal((10L, 5L), StackArithmetic.FromPool(95, 10));
        Assert.Equal((1L, 1L), StackArithmetic.FromPool(9, 10));
        Assert.Equal((0L, 0L), StackArithmetic.FromPool(0, 10));
        Assert.Equal((0L, 0L), StackArithmetic.FromPool(-3, 10));
        Assert.Equal(0, StackArithmetic.HealTop(10, 5, 99));
        Assert.Equal(3, StackArithmetic.HealTop(10, 5, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => StackArithmetic.EffectivePool(2, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => StackArithmetic.FromPool(10, 0));
    }

    [Fact]
    public void A_lone_body_is_identity()
    {
        var one = Actor("squad:0", "squad", 100, 5).Actor;
        Assert.Equal(1, StackBody.LivingUnits(50, one));
        Assert.Equal(0, StackBody.LivingUnits(0, one));
        Assert.Equal(-7, StackBody.ScaleOutgoing(50, one, -7));
        Assert.Equal(42, StackBody.BoundHeal(50, one, 42));
    }

    [Fact]
    public void Body_stack_living_scale_and_heal_bound()
    {
        var ten = Actor("squad:0", "squad", 10, 5, count: 10).Actor;
        Assert.Equal(100, ten.MaxHp);
        Assert.Equal(3, StackBody.LivingUnits(25, ten));
        Assert.Equal(-30, StackBody.ScaleOutgoing(25, ten, -10));
        Assert.Equal(5, StackBody.BoundHeal(25, ten, 999));
        Assert.Equal(0, StackBody.BoundHeal(0, ten, 999));
    }

    static BattleActorSetup Actor(string key, string side, long hp, long atk, long defense = 0, long count = 1) =>
        TestActors.Fighter(key, side, new ActorDefinition { SpeciesId = "test-species", TypeId = 1, Level = 1, Hp = hp, Atk = atk, Defense = defense }, count);

    static BattleSetup Setup(BattleActorSetup squad, BattleActorSetup wave) => new()
    {
        WaveId = "stack-body-test", Squad = new[] { squad }, Wave = new[] { wave },
    };

    [Fact]
    public void Stack_attacker_kills_in_fewer_rounds_than_the_same_single_unit()
    {
        // Same authored Atk and pool; only the count differs. The stack's per-hit
        // damage is ×10, so the same defender falls in strictly fewer rounds.
        BattleReport Fight(bool stacked) => BattleEngine.Resolve(Setup(
            stacked
                ? Actor("squad:0", "squad", 10, 10, count: 10)
                : Actor("squad:0", "squad", 100, 10),
            Actor("wave:0", "wave", 300, 0)), 42);

        var single = Fight(stacked: false);
        var stack = Fight(stacked: true);
        Assert.True(stack.Rounds < single.Rounds,
            $"stack rounds {stack.Rounds} should be < single rounds {single.Rounds}");
        var stackActor = stack.Actors.Single(a => a.Key == "squad:0");
        // The defender's authored Atk is 0 but derived channels still land chip damage;
        // what must hold is the pool identity: UnitsRemaining == ceil(HpRemaining / 10).
        Assert.Equal((stackActor.HpRemaining + 9) / 10, stackActor.UnitsRemaining);
        var singleActor = single.Actors.Single(a => a.Key == "squad:0");
        Assert.Null(singleActor.UnitsRemaining);
    }

    [Fact]
    public void Overflow_kills_whole_units_first_and_reports_remaining()
    {
        // Defender vastly out-damages the stack: result must satisfy
        // UnitsRemaining == ceil(HpRemaining / UnitHp) and never exceed the count.
        var report = BattleEngine.Resolve(Setup(
            Actor("squad:0", "squad", 10, 0, count: 10),
            Actor("wave:0", "wave", 10_000, 50)), 7);
        var a = report.Actors.Single(x => x.Key == "squad:0");
        Assert.NotNull(a.UnitsRemaining);
        var expected = a.HpRemaining <= 0 ? 0 : (a.HpRemaining + 9) / 10;
        Assert.Equal(expected, a.UnitsRemaining!.Value);
        Assert.InRange(a.UnitsRemaining.Value, 0, 10);
    }
}
