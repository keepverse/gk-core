using FusionRpg.Core.Actors;
using FusionRpg.Contracts;
using FusionRpg.Core.Commanders;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.World;
using FusionRpg.Data;
using FusionRpg.Data.Sqlite;
using Xunit;

namespace FusionRpg.Data.Tests;

/// <summary>What the save hands the actor host for a hero, whoever asks: a siege, a sheet or a squad. A unique
/// specimen brings its own absolute attributes and the species layers of its owner's empire, and never the
/// shares of a commander or a species.</summary>
[Trait("Category", "Heavy")]
public class SavedActorLoadTests : IDisposable
{
    readonly DataTestStore _testStore;
    readonly RpgStore _store;

    public SavedActorLoadTests()
    {
        _testStore = DataTestStore.Create();
        _store = _testStore.Store;
    }

    public void Dispose() => _testStore.Dispose();

    /// <summary>The same "latest published version, never a pinned literal" lookup the aptitudes path
    /// above uses — clamped to the one domain's own prefix so a publish cannot break this file.</summary>
    static string LatestTuningPath(string domain)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var tuningDir = Path.Combine(dir.FullName, "data", "tuning");
            if (Directory.Exists(tuningDir))
            {
                var best = Directory.GetFiles(tuningDir, domain + ".v*.json")
                    .Select(f => (Path: f, V: int.TryParse(
                        Path.GetFileNameWithoutExtension(f).Split(".v").Last(), out var v) ? v : -1))
                    .Where(x => x.V >= 0).OrderByDescending(x => x.V).FirstOrDefault();
                if (best.Path is not null) return best.Path;
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"could not find data/tuning/{domain}.v*.json above " + AppContext.BaseDirectory);
    }

    /// <summary>Stamps a bare test specimen as Zomboss-owned — the STATE save-identity's real mint
    /// leaves on `rpg_unique_actors.empire_id`, and the owner input `ProgressionLayerSelector` reads.</summary>
    void StampZombossOwned(string instanceId)
    {
        using var db = SqliteConnectionFactory.Open(_store.HotPath);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE rpg_unique_actors SET empire_id = $e WHERE instance_id = $i;";
        cmd.Parameters.AddWithValue("$e", EmpireId.Zomboss.Value);
        cmd.Parameters.AddWithValue("$i", instanceId);
        Assert.Equal(1, cmd.ExecuteNonQuery());
    }

    SavedActor Load(string instanceId) => ((ISavedActors)_store).Load(instanceId);

    [Fact]
    public void A_unique_specimen_carries_canonical_absolute_attributes_not_commander_or_species_share()
    {
        var player = _store.CreatePlayer("Owner");
        var actor = _store.CreateUniqueActor(player.Id, "plant", typeId: 0);

        // Legacy share allocations (species/unique/commander) must NOT reach the unified path; the
        // canonical absolute-attribute state does.
        _store.SaveAllocation(AllocationScope.CreatureType,
            SpeciesAllocation.ScopeKey(player.Id, EmpireId.Dave, "peashooter"),
            AptitudeAllocation.Single(AllocationScope.CreatureType, "Might", 500));
        _store.SaveAllocation(AllocationScope.UniqueCreature, actor.InstanceId,
            AptitudeAllocation.Single(AllocationScope.UniqueCreature, "Vigor", 40));
        _store.SaveAllocation(AllocationScope.Commander, $"player:{player.Id}",
            AptitudeAllocation.Single(AllocationScope.Commander, "Onslaught", 10));

        var rules = FusionRpg.Core.Characters.CharacterAttributeRulesHub.Rules;
        var state = _store.EnsureUniqueActorAttributes(actor.InstanceId, rules)!;
        var allocated = _store.AllocateUniqueActorAttribute(actor.InstanceId, "Might", 2, state.Revision, rules);
        Assert.True(allocated.Accepted, allocated.Message);

        var hero = Load(actor.InstanceId);

        Assert.Equal(3, hero.Attributes.Score("Might"));
        Assert.Equal(1, hero.Attributes.Score("Vigor"));
    }

    [Fact]
    public void A_specimen_with_no_empire_id_stamped_yet_still_gets_absolute_attributes()
    {
        // Ownership stamping does not change the absolute-attribute contract for a world member.
        var player = _store.CreatePlayer("Owner");
        var actor = _store.CreateUniqueActor(player.Id, "zombie", typeId: 0);
        var rules = FusionRpg.Core.Characters.CharacterAttributeRulesHub.Rules;
        var state = _store.EnsureUniqueActorAttributes(actor.InstanceId, rules)!;
        Assert.True(_store.AllocateUniqueActorAttribute(actor.InstanceId, "Vigor", 2, state.Revision, rules).Accepted);

        _store.SaveAllocation(AllocationScope.UniqueCreature, actor.InstanceId,
            AptitudeAllocation.Single(AllocationScope.UniqueCreature, "Vigor", 25));
        _store.SaveAllocation(AllocationScope.Commander, $"player:{player.Id}",
            AptitudeAllocation.Single(AllocationScope.Commander, "Onslaught", 999));

        var hero = Load(actor.InstanceId);

        Assert.Equal(3, hero.Attributes.Score("Vigor"));
        Assert.Equal(1, hero.Attributes.Score("Onslaught")); // share 999 ignored
    }

    // ---- species-progression step 6.2 (SP6.7) -----------------

    /// <summary>Mints a REAL specimen (unlike CreateUniqueActor's bare test seam above, MintCreature
    /// populates the creature profile GetCreatureProfile reads) and fuses it for real, mirroring
    /// SpeciesLayerTransportTests.cs's own Fuse helper: a seq-1 core atom (1a) + a seq-2 rolled pick
    /// atom (1b), a real materialised effect_instance, and a real ledger row.</summary>
    string MintAndFuse(long playerId, string speciesId, string pickChannel, long pickAmount, out string instanceId)
    {
        var species = CreatureSpeciesCatalog.Get(speciesId);
        var (specimen, _) = _store.MintCreature(playerId, new CreatureMintSpec
        {
            SpeciesId = species.SpeciesId, Side = species.Side, GameTypeId = species.GameTypeId,
            Rarity = species.BaseRarity.ToId(), Variant = "normal",
            ElementPrimary = species.ElementPrimary.ToElementId(),
            ElementSecondary = species.ElementSecondary?.ToElementId(),
            TraitIds = new List<string> { species.TraitPool[0] }, Origin = "summon",
        });
        instanceId = specimen.Actor.InstanceId;

        var coreAtomId = $"atom.{speciesId}-core.t1";
        Assert.True(_store.UpsertAtom(new AtomRow
        {
            AtomId = coreAtomId, KindId = "stat.derived", FamilyId = $"atom.{speciesId}-core", Tier = 1,
            Name = $"{speciesId} core", ParamsJson = """{"channel":"resource.max.stamina","op":"flat","amount":1}""",
        }).IsOk);
        Assert.True(_store.UpsertContainer(new ContainerRow
        {
            ContainerId = $"species-passive.{speciesId}", Kind = ContainerKind.SpeciesPassive,
            Atoms = new[] { new ContainerAtomRow(1, coreAtomId) },
        }).IsOk);

        var pickAtomId = $"atom.{speciesId}-pick.t1";
        Assert.True(_store.UpsertAtom(new AtomRow
        {
            AtomId = pickAtomId, KindId = "stat.derived", FamilyId = $"atom.{speciesId}-pick", Tier = 1,
            Name = $"{speciesId} pick", ParamsJson = $$"""{"channel":"{{pickChannel}}","op":"flat","amount":{{pickAmount}}}""",
        }).IsOk);

        var effectInstanceId = Guid.NewGuid().ToString("N");
        using (var raw = SqliteConnectionFactory.Open(_store.HotPath))
        {
            using (var cmd = raw.CreateCommand())
            {
                cmd.CommandText = """
                    INSERT INTO effect_instance
                      (instance_id, container_id, roll_seed, catalog_revision, created_utc, origin,
                       theta_content, content_scale_milli)
                    VALUES ($id, $c, 1, 0, $utc, 'test', 0, 0);
                    """;
                cmd.Parameters.AddWithValue("$id", effectInstanceId);
                cmd.Parameters.AddWithValue("$c", $"species-passive.{speciesId}");
                cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("o"));
                cmd.ExecuteNonQuery();
            }
            using (var cmd = raw.CreateCommand())
            {
                cmd.CommandText =
                    "INSERT INTO effect_instance_atom (instance_id, seq, atom_id, values_json, power_json) " +
                    "VALUES ($id, 2, $atom, '{}', NULL);";
                cmd.Parameters.AddWithValue("$id", effectInstanceId);
                cmd.Parameters.AddWithValue("$atom", pickAtomId);
                cmd.ExecuteNonQuery();
            }
        }

        var owner = new FusionRpg.Core.Saves.EmpireRef(
            new FusionRpg.Core.Saves.SaveId(playerId), _store.HumanEmpireOf(playerId));
        Assert.True(_store.AppendSpeciesMod(owner, speciesId, SpeciesModMechanism.FusionPick,
            correlationId: effectInstanceId, instanceId: effectInstanceId, catalogRevision: 0));
        return speciesId;
    }

    [Fact]
    public void A_world_turn_unique_carries_1a_and_1b_of_its_owner_empire()
    {
        var player = _store.CreatePlayer("Owner");
        var speciesId = MintAndFuse(player.Id, "peashooter", "combat.power.omni", 40, out var instanceId);

        var hero = Load(instanceId);

        Assert.Contains(hero.SpeciesLayers, r => r.SourceId == "species-base:peashooter" && r.Channel == "resource.max.stamina");
        Assert.Contains(hero.SpeciesLayers, r => r.SourceId == "species-player:peashooter:fusion-pick" && r.Channel == "combat.power.omni");
    }

    [Fact]
    public void A_world_turn_unique_that_never_fused_carries_no_species_layers()
    {
        var player = _store.CreatePlayer("Owner");
        var actor = _store.CreateUniqueActor(player.Id, "plant", typeId: 0);

        var hero = Load(actor.InstanceId);

        Assert.Empty(hero.SpeciesLayers);
    }

    // ---- ai-empire-species EP4.18 (R23) — the empire-keyed commander pool on the siege seam --------

    [Fact]
    public void A_zomboss_owned_siege_member_reads_absolute_attributes_not_commander_pools()
    {
        // Ownership (R23) never reopens the retired share path for a unified character: a
        // Zomboss-owned member composes its canonical absolute attributes, never commander pools.
        AptitudePresetTuningHub.Configure(AptitudePresetTuningLoader.Parse(
            File.ReadAllText(LatestTuningPath("aptitude-presets"))));
        var player = _store.CreatePlayer("Owner");
        var actor = _store.CreateUniqueActor(player.Id, "zombie", typeId: 0);
        StampZombossOwned(actor.InstanceId);
        _store.SaveAllocation(AllocationScope.UniqueCreature, actor.InstanceId,
            AptitudeAllocation.Single(AllocationScope.UniqueCreature, "Vigor", 25));
        _store.SaveAllocation(AllocationScope.Commander, $"player:{player.Id}",
            AptitudeAllocation.Single(AllocationScope.Commander, "Onslaught", 40));
        _store.ConfigureActorTheta((_, empire) => empire == EmpireId.Zomboss ? 100 : 0);

        var hero = Load(actor.InstanceId);

        Assert.Equal(1, hero.Attributes.Score("Might"));
        Assert.Equal(12, hero.Attributes.UnspentPoints);
    }

    [Fact]
    public void A_zomboss_owned_siege_member_with_no_theta_or_a_zero_budget_is_byte_identical_to_before_r23()
    {
        // No host Theta / zero budget no longer changes anything: the member composes absolute
        // attributes either way (legacy commander pool is not read).
        AptitudePresetTuningHub.Configure(AptitudePresetTuningLoader.Parse(
            File.ReadAllText(LatestTuningPath("aptitude-presets"))));
        var player = _store.CreatePlayer("Owner");
        var actor = _store.CreateUniqueActor(player.Id, "zombie", typeId: 0);
        StampZombossOwned(actor.InstanceId);
        _store.SaveAllocation(AllocationScope.UniqueCreature, actor.InstanceId,
            AptitudeAllocation.Single(AllocationScope.UniqueCreature, "Vigor", 25));
        _store.SaveAllocation(AllocationScope.Commander, $"player:{player.Id}",
            AptitudeAllocation.Single(AllocationScope.Commander, "Onslaught", 40));

        var unwired = Load(actor.InstanceId);
        _store.ConfigureActorTheta((_, _) => 0);
        var zeroBudget = Load(actor.InstanceId);

        Assert.Equal(unwired.Attributes.Scores, zeroBudget.Attributes.Scores);
        Assert.Equal(1, unwired.Attributes.Score("Might"));
    }
}

