using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Expeditions;
using FusionRpg.Core.Items;
using FusionRpg.Core.Stats.Derived;
using Xunit;

namespace FusionRpg.Core.Tests.Expeditions;

/// <summary>
/// D3: ExpeditionResolver — pure chain+events. Per-tick derived RNG streams make recall
/// pro-rating trivially exact: elapsed ticks resolve identically whether or not the tail runs.
/// </summary>
[Collection(ExpeditionsSequentialCollection.Name)]
public class ExpeditionResolverTests
{
    static List<BattleActorSetup> Squad(int n = 2, int level = 5) =>
        Enumerable.Range(0, n).Select(i => TestActors.Fighter($"squad:{i}", "squad", new ActorDefinition {
            SpeciesId = "test-species",
            TypeId = 10_001,
            Level = level,
            Hp = BattleRuleset.BaseHp(level),
            Atk = BattleRuleset.BaseAtk(level),
            Defense = BattleRuleset.BaseDefense(level),
        })).ToList();

    static string Hash(ExpeditionResolution resolution) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(resolution))));

    [Fact]
    public void Same_inputs_resolve_identically()
    {
        var a = ExpeditionResolver.Resolve("hunt-8h", Squad(), 77, elapsedTicks: 8);
        var b = ExpeditionResolver.Resolve("hunt-8h", Squad(), 77, elapsedTicks: 8);
        Assert.Equal(JsonSerializer.Serialize(a), JsonSerializer.Serialize(b));
    }

    [Fact]
    public void Recall_pro_rates_exactly_at_tick_boundaries()
    {
        var full = ExpeditionResolver.Resolve("forage-4h", Squad(3), 123, elapsedTicks: 8);
        var partial = ExpeditionResolver.Resolve("forage-4h", Squad(3), 123, elapsedTicks: 3);

        Assert.Equal(3, partial.Ticks.Count);
        Assert.Equal(
            JsonSerializer.Serialize(full.Ticks.Take(3)),
            JsonSerializer.Serialize(partial.Ticks));
        Assert.True(partial.Battles.Count <= full.Battles.Count);
        Assert.All(partial.Battles, b => Assert.True(b.TickIndex <= 3));

        var zero = ExpeditionResolver.Resolve("forage-4h", Squad(3), 123, elapsedTicks: 0);
        Assert.Empty(zero.Ticks);
        Assert.Empty(zero.Battles);
        Assert.Equal(0, zero.Rewards.EventSouls);
    }

    [Fact]
    public void Battle_chain_matches_the_tier_and_boss_lands_last()
    {
        foreach (var tier in ExpeditionTierCatalog.All)
        {
            var r = ExpeditionResolver.Resolve(tier.TierId, Squad(tier.SquadSlots), 9, tier.TickCount);
            var expected = tier.BattleCount + (tier.HasBossWave ? 1 : 0);
            Assert.Equal(expected, r.Battles.Count);
            Assert.All(r.Battles, b => Assert.True(WaveCatalog.IsKnown(b.Setup.WaveId)));
            if (tier.HasBossWave)
            {
                var boss = r.Battles.Last();
                Assert.True(boss.Boss);
                Assert.Equal(tier.TickCount, boss.TickIndex);
            }

            // Distinct per-battle seeds — one battle's rolls never shift another's.
            Assert.Equal(r.Battles.Count, r.Battles.Select(b => b.BattleSeed).Distinct().Count());
        }
    }

    [Fact]
    public void Wild_joins_respect_the_pool_rules()
    {
        // Sweep many seeds: every wild candidate must be summop-poolable — never capture-only,
        // never legendary (spec-expeditions.md §Never).
        for (ulong seed = 0; seed < 40; seed++)
        {
            var r = ExpeditionResolver.Resolve("warpath-20h", Squad(5), seed, 10);
            foreach (var tick in r.Ticks.Where(t => t.Kind == ExpeditionTickKinds.WildCreatureMet))
            {
                var species = CreatureSpeciesCatalog.Get(tick.WildSpeciesId!);
                Assert.NotEqual(CreatureAcquisition.CaptureOnly, species.Acquisition);
                Assert.NotEqual(CreatureRarity.Sunwoven, species.BaseRarity);
            }

            foreach (var join in r.Rewards.WildJoins)
                Assert.True(CreatureSpeciesCatalog.IsKnown(join.SpeciesId));
        }
    }

    [Fact]
    public void Souls_and_materials_are_bounded_and_validated()
    {
        var r = ExpeditionResolver.Resolve("warpath-20h", Squad(5), 4242, 10);
        Assert.True(r.Rewards.EventSouls >= 0);
        Assert.All(r.Rewards.Materials, m =>
        {
            Assert.True(CreatureMaterialCatalog.IsKnown(m.MaterialId), m.MaterialId);
            Assert.True(m.Qty > 0);
        });
        Assert.True(r.Rewards.SpecimenXpPerBattleWon > 0);
    }

    [Fact]
    public void Injury_debuffs_the_squad_for_later_battles()
    {
        // Find a seed whose timeline has an injury tick before a later battle, then assert the
        // injured member carries a power debuff in that battle's setup.
        for (ulong seed = 0; seed < 200; seed++)
        {
            var r = ExpeditionResolver.Resolve("warpath-20h", Squad(5), seed, 10);
            var injury = r.Ticks.FirstOrDefault(t => t.Kind == ExpeditionTickKinds.Injury);
            if (injury == null) continue;
            var laterBattle = r.Battles.FirstOrDefault(b => b.TickIndex > injury.TickIndex);
            if (laterBattle == null) continue;

            var member = laterBattle.Setup.Squad.Single(s => s.Key == injury.InjuredKey);
            var count = member.Actor.Moment.Injuries;
            Assert.True(count > 0, "the injured member must carry its injury into the later battle");
            var divisor = ExpeditionTuningHub.Tuning.EventRoll.InjuryPowerDivisor;
            Assert.Equal(count * -Math.Max(1.0, member.Actor.Who.Definition!.Atk / divisor), member.Actor.Derived.Get(DerivedStatChannels.CombatPowerOmni));
            return; // proven
        }

        Assert.Fail("no seed in 0..199 produced an injury before a later battle — timeline math is off");
    }

    [Fact]
    public void Unknown_tier_and_empty_squad_reject()
    {
        Assert.Throws<ArgumentException>(() => ExpeditionResolver.Resolve("no-tier", Squad(), 1, 1));
        Assert.Throws<ArgumentException>(() =>
            ExpeditionResolver.Resolve("scout-30m", new List<BattleActorSetup>(), 1, 1));
    }

    /// <summary>spec-rarity-migration.md §4, superseded by species-gear-chain T31 (E3a): the old
    /// `ShardCommon`/`ShardRare` string-literal consts this test used to pin are gone — replaced by
    /// <see cref="CreatureYieldTuningHub.ShardFor"/>, a rung-keyed lookup over
    /// <c>gk-core/data/tuning/creature-yield.v1.json</c>. The guard's own concern (a shard id silently pointing
    /// at a retired legacy id) is now enforced structurally at LOAD time
    /// (<see cref="CreatureYieldTuningLoader.Parse"/> throws unless every value is one of the 27
    /// issuable ids) rather than pinned per-constant here; this test re-asserts the SAME property
    /// against every rung the live hub actually serves, so a future edit to the tuning file cannot
    /// reintroduce a legacy id without this failing.</summary>
    [Fact]
    public void Expedition_shard_lookup_references_only_live_ids()
    {
        foreach (var rungId in RarityLadder.RungIds)
        {
            var value = CreatureYieldTuningHub.ShardFor(rungId);
            Assert.Contains(value, CreatureMaterialCatalog.All);
            Assert.DoesNotContain(value, LegacyCreatureRarityIds.ForwardMap.Keys.Select(id => "shard." + id));
        }
    }

    // These hash the whole resolution, fights included, so they move with the species roster, the base numbers and
    // the written form of a fight. Last moved when a fight began to record who takes part instead of their numbers;
    // every tick, reward and fight report stayed the same.
    const string ScoutHash = "19590BD7F7D6C1BC2282A75B56D67D1BE29644077F5B956ED0532D0AA4D137B4";
    const string ForageHash = "E0A8CEC6F653FD5176723C87813F498F5DAAA74C14B12E8A782C9CA5EE8F822C";
    const string HuntHash = "282F6F96CD5F23A1CEDE3EE8D021961D0E0E4E185AEAE5124A3BF093184D8A8B";
    const string WarpathHash = "77FB833CBD8ADC3E973EAD4E96259C004F6219A84403A87DA0DD837CE2F7CACC";

    [Fact]
    public void Tier_goldens_are_locked()
    {
        var actual =
            $"scout:{Hash(ExpeditionResolver.Resolve("scout-30m", Squad(2), 1001, 6))}\n" +
            $"forage:{Hash(ExpeditionResolver.Resolve("forage-4h", Squad(3), 2002, 8))}\n" +
            $"hunt:{Hash(ExpeditionResolver.Resolve("hunt-8h", Squad(4), 3003, 8))}\n" +
            $"warpath:{Hash(ExpeditionResolver.Resolve("warpath-20h", Squad(5), 4004, 10))}";
        var expected = $"scout:{ScoutHash}\nforage:{ForageHash}\nhunt:{HuntHash}\nwarpath:{WarpathHash}";
        Assert.Equal(expected, actual);
    }

    // ---- rank floor (spec-species-rank.md §6, creature-seed Task 10) -----------------------------------

    [Fact]
    public void The_shipped_bottom_floor_admits_exactly_what_the_two_rules_admit()
    {
        // The pass-through proof, read from the resolver's OWN public output: every wild creature it
        // meets clears the shipped floor, is never capture-exclusive and is never Sunwoven — so the
        // rank predicate narrowed nothing. (The tier goldens above are the byte-level half of the same
        // proof: they are coupled to the band's own contents, so a rank predicate that changed
        // membership would move all four hashes.)
        var met = new HashSet<string>(StringComparer.Ordinal);
        for (ulong seed = 1; seed <= 40; seed++)
            foreach (var tick in ExpeditionResolver.Resolve("hunt-8h", Squad(), seed, elapsedTicks: 8).Ticks)
                if (tick.WildSpeciesId is { } id) met.Add(id);

        Assert.NotEmpty(met);
        foreach (var id in met)
        {
            var species = CreatureSpeciesCatalog.Get(id)!;
            Assert.True(CreatureRankFloors.Passes(CreatureRankFloors.ExpeditionWildBand, species.Rank));
            Assert.NotEqual(CreatureAcquisition.CaptureOnly, species.Acquisition & CreatureAcquisition.CaptureOnly);
            Assert.NotEqual(CreatureRarity.Sunwoven, species.BaseRarity);
        }
    }

    [Fact]
    public void A_floor_that_empties_every_wild_band_refuses_by_name_rather_than_indexing_nothing()
    {
        // A balance pass CAN raise this floor above every ranked species the catalog holds — and the
        // old two-step fallback (band -> Chaff band) then had nothing left to index. Refusing loudly
        // names the fix instead of an IndexOutOfRange the caller cannot act on.
        CreatureRankFloors.Configure(new CreatureRankTuning(
            1, CreatureRarityLadder.All.Select(r => r.ToId()).ToList(), Array.Empty<CreatureRankCell>(),
            CreatureRankFloors.DeclaredGates.ToDictionary(g => g, _ => CreatureRank.Almanac.ToId(),
                                                          StringComparer.Ordinal)));
        try
        {
            var refusal = Assert.Throws<InvalidOperationException>(() =>
            {
                for (ulong seed = 1; seed <= 40; seed++)
                    ExpeditionResolver.Resolve("hunt-8h", Squad(), seed, elapsedTicks: 8);
            });
            Assert.Contains("expeditionWildBand", refusal.Message);
        }
        finally
        {
            CreatureRankFloors.ResetToUnconfigured();
        }
    }
}
