using FusionRpg.Tests.Shared;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;

namespace FusionRpg.Core.Tests.ClassSystem;

/// <summary>class-system-todo.md P2.4 — AttributesGiver, the registered IContributor seam
/// (spec-aptitude-resolve.md §2), and its wiring through ActorHub.Register /
/// ActorHost.</summary>
public class AptitudeSubsystemTests
{
    static AptitudeTuning MightOnlyTuning() => AptitudeTuningLoader.Parse("""
        {
          "schemaVersion": 1, "version": 1,
          "grant": { "aptitudePointsPerTheta": 3, "skillPointsPerTheta": 1 },
          "pointEconomy": { "aptitudePointsPerThetaMilliByScope": { "commander": 3, "creatureType": 4, "aspect": 4, "uniqueCreature": 6 }, "respecPrice": 10 }, "guardEconomy": { "flatCommitCost": 50, "absorbDrainSharePermille": 300, "riposteShareCapPermille": 400 }, "mitigation": { "scaleMilli": 1000, "families": ["combat.defense", "combat.dodge", "combat.parry", "combat.block", "combat.absorption", "combat.heal"] },
          "read": { "contest": { "spanPoints": 100.0, "shareExponentMilli": 1000 }, "magnitude": { "shareExponentMilli": 1000 }, "layerWeightMilliByScope": {"commander":1000,"creatureType":1000,"aspect":1000,"uniqueCreature":1000} },
          "recovery": { "scaleMilli": 374, "targetRecoveryShareMilli": 670, "families": ["resource.regen"] },
          "familyRead": { "combat.power": "magnitude" },
          "edges": [ { "channel": "combat.power.omni", "source": "Might", "kMilli": 2200 } ]
        }
        """);

    static PowerLadder Ladder() => new(PowerTuningHub.Tuning);

    static readonly AptitudeAllocation MightOnly = AptitudeAllocation.Single(AllocationScope.Commander, "Might", 100);

    static double Power(LawnActorHost host, StatSide side = StatSide.Plant) =>
        host.ResolveDerived(new StatContext { Side = side, TypeId = 3, EntityKey = "E1" }).Get("combat.power.omni");

    static LawnActorHost Host(Func<AptitudeAllocation> points, Func<int>? index = null)
    {
        AptitudeTuningHub.Configure(MightOnlyTuning());
        return new TestLawnBoard { Points = _ => points(), Index = _ => index?.Invoke() ?? 0 }.Host();
    }

    [Fact]
    public void Points_move_the_channel_they_fund_at_the_boards_power_index()
    {
        Assert.Equal(0, Power(Host(() => AptitudeAllocation.Empty)));
        Assert.Equal(AptitudeReadFunctions.Magnitude(2200, 1.0, 1000, Ladder().Value(1000)), Power(Host(() => MightOnly, () => 1000)), 6);
    }

    [Fact]
    public void A_resolve_repeats_itself_and_follows_every_change_of_points_or_index()
    {
        var points = MightOnly;
        var index = 100;
        var host = Host(() => points, () => index);

        var first = Power(host);
        Assert.Equal(first, Power(host));
        Assert.Equal(first, Power(host, StatSide.Zombie));

        index = 1000;
        Assert.NotEqual(first, Power(host));
        index = 100;
        points += AptitudeAllocation.Single(AllocationScope.Commander, "Fortitude", 300);
        Assert.NotEqual(first, Power(host));
    }
}
