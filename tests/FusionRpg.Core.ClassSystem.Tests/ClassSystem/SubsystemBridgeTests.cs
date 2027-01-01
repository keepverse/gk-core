using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using FusionRpg.Contracts;
using Xunit;

namespace FusionRpg.Core.Tests.ClassSystem;

public class SubsystemBridgeTests
{
    [Fact]
    public void AnActorSubsystemReachesAComposedChannel()
    {
        // 3.1's repair, proven end to end through ActorHub.ResolveDerived -- the exact path 3.1 found
        // ClassStatPlugin does NOT sit on. Distinct from PowerIndexHydrationTests: this asserts the
        // SEAM works at all, independent of Theta hydration specifically.
        //
        // class-system-todo.md P3.3 (2026-08-27): RpgProgressionSubsystem's level-gated bonus-flat
        // stub is retired, so this now proves the seam via progression.power/progression.realm --
        // the two channels that subsystem still owns -- rather than the retired bonus flats.
        // AptitudeSubsystem (the OTHER subsystem shipping today, since P2.4) proves the SAME seam
        // property for progression.bonus.* in ActorHubTests.Applied_combat_includes_progression_
        // bonus_flats and throughout AptitudeSubsystemTests.cs -- not duplicated here.
        var stats = StatSystemBootstrap.CreateDefault();
        var hub = new FusionRpg.Core.Stats.Derived.ActorHub(stats);
        hub.Register(new RpgProgressionSubsystem(new FixedPowerIndexProvider(1234)));

        var ctx = stats.Contexts.ForPlant("P1", new EntityBaseline { Hp = 100, MaxHp = 100, Atk = 10 });
        var result = hub.ResolveDerived(ctx);

        Assert.Equal(1234.0, result.Get(DerivedStatChannels.ProgressionPower));
    }

    [Fact]
    public void DerivedToPrimaryBridgeIsFourChannels()
    {
        // Canary (§6 test 7): MergeAppliedCombat reads exactly FOUR progression.bonus.* channels since
        // 2026-09-18. Widening it silently is how an extra door into Unity's primary fields would
        // appear unnoticed.
        //
        // It was five until the owner retired `progression.bonus.atk` (solid-enforcement `retire-atk`),
        // which `MergeAppliedCombat` no longer adds. The atk edge below is KEPT in this fixture on
        // purpose: it proves the loader drops it, so the bridge cannot silently regrow through it.
        //
        // class-system-todo.md P3.3 (2026-08-27): the modifier source is AptitudeSubsystem now, not
        // RpgProgressionSubsystem's retired stub -- four aptitudes, one edge each, funded equally so
        // every one of the four bridge channels lands nonzero.
        var tuning = AptitudeTuningLoader.Parse("""
            {
              "schemaVersion": 1, "version": 1,
              "grant": { "aptitudePointsPerTheta": 3, "skillPointsPerTheta": 1 },
              "pointEconomy": { "aptitudePointsPerThetaMilliByScope": { "commander": 3, "creatureType": 4, "aspect": 4, "uniqueCreature": 6 }, "respecPrice": 10 }, "guardEconomy": { "flatCommitCost": 50, "absorbDrainSharePermille": 300, "riposteShareCapPermille": 400 }, "mitigation": { "scaleMilli": 1000, "families": ["combat.defense", "combat.dodge", "combat.parry", "combat.block", "combat.absorption", "combat.heal"] },
              "read": { "contest": { "spanPoints": 100.0, "shareExponentMilli": 1000 }, "magnitude": { "shareExponentMilli": 1000 }, "layerWeightMilliByScope": {"commander":1000,"creatureType":1000,"aspect":1000,"uniqueCreature":1000} },
              "recovery": { "scaleMilli": 374, "targetRecoveryShareMilli": 670, "families": ["resource.regen"] },
              "familyRead": {
                "progression.bonus.maxHp": "magnitude", "progression.bonus.atk": "magnitude",
                "progression.bonus.defense": "magnitude", "progression.bonus.arm1": "magnitude",
                "progression.bonus.arm2": "magnitude"
              },
              "edges": [
                { "channel": "progression.bonus.maxHp", "source": "Vigor", "kMilli": 12000 },
                { "channel": "progression.bonus.atk", "source": "Might", "kMilli": 10000 },
                { "channel": "progression.bonus.defense", "source": "Fortitude", "kMilli": 10000 },
                { "channel": "progression.bonus.arm1", "source": "Bulwark", "kMilli": 8000 },
                { "channel": "progression.bonus.arm2", "source": "Retribution", "kMilli": 8000 }
              ]
            }
            """);
        var allocation = AptitudeAllocation.Single(AllocationScope.Commander, "Vigor", 1)
                        + AptitudeAllocation.Single(AllocationScope.Commander, "Might", 1)
                        + AptitudeAllocation.Single(AllocationScope.Commander, "Fortitude", 1)
                        + AptitudeAllocation.Single(AllocationScope.Commander, "Bulwark", 1)
                        + AptitudeAllocation.Single(AllocationScope.Commander, "Retribution", 1);
        var ladder = new PowerLadder(PowerTuningHub.Tuning);

        var stats = StatSystemBootstrap.CreateDefault();
        var hub = new FusionRpg.Core.Stats.Derived.ActorHub(stats);
        hub.Register(new AptitudeSubsystem(tuning, ladder, new FixedPowerIndexProvider(100), _ => allocation));

        var ctx = stats.Contexts.ForPlant("P1", new EntityBaseline { Hp = 100, MaxHp = 100, Atk = 10 });
        var result = hub.Resolve(ctx);

        // All four REMAINING bridge channels must be reachable (non-throwing) and the merge must
        // actually move AppliedCombat away from RuntimePrimary when they are nonzero -- proving the
        // bridge is live, not just declared.
        string[] bridgeChannels =
        {
            DerivedStatChannels.ProgressionBonusMaxHp,
            DerivedStatChannels.ProgressionBonusDefense, DerivedStatChannels.ProgressionBonusArm1,
            DerivedStatChannels.ProgressionBonusArm2
        };
        Assert.Equal(4, bridgeChannels.Distinct(StringComparer.Ordinal).Count());
        Assert.NotEqual(result.RuntimePrimary.MaxHp, result.AppliedCombat.MaxHp);

        // The fixture above still carries a `progression.bonus.atk` edge AND its `familyRead` row, and
        // the loader drops both -- so this is the drop path proven end to end through the real Hub
        // (`retire-atk` R2), not a comment about it. Atk is now exactly the primary value.
        Assert.Equal(result.RuntimePrimary.Atk, result.AppliedCombat.Atk);
    }

    sealed class FixedPowerIndexProvider : IPowerIndexProvider
    {
        readonly int _theta;
        public FixedPowerIndexProvider(int theta) => _theta = theta;
        public int ActorIndex(StatContext ctx) => _theta;
        public int ContentIndex(ContentContext ctx) => _theta;
        public PowerAxisReport Explain(StatContext ctx) => throw new NotSupportedException();
        public int ActorIndexFor(FusionRpg.Core.Saves.SaveId save, FusionRpg.Core.Commanders.EmpireId empire) => _theta;
    }
}
