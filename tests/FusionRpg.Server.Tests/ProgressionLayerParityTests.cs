using FusionRpg.Contracts;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Actions.Eligibility;
using FusionRpg.Core.Actions.Rungs;
using FusionRpg.Core.Actions.Unlock;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Data;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Server.Tests;

/// <summary>
/// Owner Q1 (2026-12-30; Studio ADR-0048/0049): the unified character's numbers are the twelve
/// absolute attributes. The web squad builder (`WebMatchService.BuildSquad`) and the sheet
/// (`ActorSheetProjection.ProjectSheet`) read the SAME canonical attribute state, never aptitude
/// share/`P(Θ)`; side and owner empire do not change that. The old four-path aptitude-share parity
/// for unique actors is superseded (share is legacy spawn data for non-character paths only).
/// </summary>
public class ProgressionLayerParityTests : IDisposable
{
    readonly RpgStore _store;
    readonly WebMatchService _service;

    static ProgressionLayerParityTests()
    {
        UnlockTuningPolicy.Configure(new UnlockTuning(
            P1Milli: 1000, DeltaMilli: 1000, FloorMilli: 1000, HeldCap: 10, RungCap: 10, DiscardTaxCoeffMilli: 100));
        ActionFamilyMapPolicy.Configure(new Dictionary<string, IReadOnlyList<string>>());
    }

    public ProgressionLayerParityTests()
    {
        var tuningDir = Path.Combine(FindRepoRoot(), "data", "tuning");
        string Read(string name) => File.ReadAllText(Path.Combine(tuningDir, name));
        AptitudeTuningHub.Configure(AptitudeTuningLoader.Parse(LatestAptitudesText(tuningDir)));
        PowerTuningHub.Configure(PowerTuningLoader.Parse(Read("power-scale.v2.json")));
        SummoningTuningHub.Configure(SummoningTuningLoader.Parse(Read("summoning.v1.json")));
        FusionRpg.Core.Creatures.Contracts.ContractPolicy.Configure(
            FusionRpg.Core.Creatures.Contracts.ContractTuningLoader.Parse(Read("contracts.v1.json")));
        SoulEarnPolicy.Configure(SoulEarnTuningLoader.Parse(Read("souls.v1.json")));
        FusionRpg.Core.Creatures.Fusion.StarPolicy.Configure(
            FusionRpg.Core.Creatures.Fusion.FusionTuningLoader.Parse(Read("fusion.v2.json")));
        FusionRpg.Core.Progression.ProgressionTuningHub.Configure(
            FusionRpg.Core.Progression.ProgressionTuningLoader.Parse(Read("progression.v3.json")));
        FusionRpg.Core.Battle.BattleTuningHub.Configure(
            FusionRpg.Core.Battle.BattleTuningLoader.Parse(Read("battle.v5.json")));
        FusionRpg.Core.Battle.BattleRuleset.ConfigureResources(
            FusionRpg.Core.Battle.BattleResourceTuningLoader.Parse(Read("battle-resources.v1.json")));
        FusionRpg.Core.Actions.ActionTimingPolicy.Configure(
            FusionRpg.Core.Actions.ActionTimingTuningLoader.Parse(Read("action-timing.v1.json")));
        FusionRpg.Core.Stats.Derived.StatsTuningHub.Configure(
            FusionRpg.Core.Stats.Derived.StatsTuningLoader.Parse(Read("stats.v1.json")));
        CharacterAttributeRulesHub.Configure(CharacterAttributeRulesLoader.Parse(Read("character-attributes.v1.json")));
        CharacterXpTuningHub.Configure(CharacterXpTuningLoader.Parse(Read("character-xp.v1.json")));

        _store = RpgStore.InMemory();
        _store.Init();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        var provider = services.BuildServiceProvider();
        var hub = provider.GetRequiredService<IHubContext<RpgHub>>();
        _service = new WebMatchService(_store, hub);
    }

    static string LatestAptitudesText(string tuningDir)
    {
        var file = Directory.GetFiles(tuningDir, "aptitudes.v*.json")
            .OrderByDescending(f => f, StringComparer.Ordinal).First();
        return File.ReadAllText(file);
    }

    static string FindRepoRoot() => KeepverseRoots.Core();

    public void Dispose() => _store.Dispose();

    static readonly CreatureSpeciesDef PlantSpecies = CreatureSpeciesCatalog.All.First(
        s => s.Side == "plant" && s.DeployMode != CreatureDeployMode.HypnoAlly);
    static readonly CreatureSpeciesDef ZombieSpecies = CreatureSpeciesCatalog.All.First(
        s => s.Side == "zombie" && s.DeployMode != CreatureDeployMode.HypnoAlly);

    (long PlayerId, string InstanceId) Mint(CreatureSpeciesDef species, string suffix)
    {
        var playerId = _store.CreatePlayer("parity-" + suffix).Id;
        var (specimen, _) = _store.MintCreature(playerId, new CreatureMintSpec
        {
            SpeciesId = species.SpeciesId,
            Side = species.Side,
            GameTypeId = species.GameTypeId,
            Rarity = species.BaseRarity.ToId(),
            Variant = "normal",
            ElementPrimary = species.ElementPrimary.ToElementId(),
            ElementSecondary = species.ElementSecondary?.ToElementId(),
            TraitIds = new List<string> { species.TraitPool[0] },
            Origin = "test",
        });
        return (playerId, specimen.Actor.InstanceId);
    }

    static void AssertNoAptitudeShareSources(ActorSheetDto sheet)
    {
        foreach (var channel in sheet.Derived)
            Assert.DoesNotContain(channel.Contributions,
                c => c.SourceId.StartsWith("aptitude.", StringComparison.Ordinal));
    }

    static void AssertSquadAndSheetShareAbsoluteState(
        RpgStore store, WebMatchService service, long playerId, string instanceId)
    {
        var rules = CharacterAttributeRulesHub.Rules;
        var state = store.EnsureUniqueActorAttributes(instanceId, rules)!;

        var (ok, reason, squad, _) = service.BuildSquad(playerId, new[] { instanceId });
        Assert.True(ok, reason);
        var entry = Assert.Single(squad!);
        Assert.NotNull(entry.HubInputs);
        Assert.Null(entry.HubInputs!.Aptitude);
        Assert.NotNull(entry.HubInputs.CharacterAttributes);
        Assert.NotNull(entry.HubInputs.CharacterRules);
        Assert.Equal(state.Scores, entry.HubInputs.CharacterAttributes!.Scores);
        Assert.Equal(rules.HitSlope, entry.HubInputs.CharacterRules!.HitSlope);
        Assert.Equal(rules.MaxHp(state.Score("Vigor")), entry.MaxHp);
        Assert.Equal(state.Score("Might"), entry.Atk);
        Assert.Equal(state.Score("Fortitude"), entry.Defense);

        var sheet = ActorSheetProjection.ProjectSheet(store, store.GetUniqueActor(instanceId)!);
        AssertNoAptitudeShareSources(sheet);
        var power = sheet.Derived.Single(c => c.ChannelId == DerivedStatChannels.CombatPowerOmni);
        Assert.Equal(state.Score("Might"), power.Value);
        Assert.Contains(power.Contributions, c => c.SourceId == "attribute:Might");
        Assert.Equal(rules.MaxHp(state.Score("Vigor")),
            sheet.Derived.Single(c => c.ChannelId == DerivedStatChannels.ResourceMax("hp")).Value);
    }

    [Fact]
    public void Plant_unique_squad_and_sheet_read_the_same_absolute_attributes()
    {
        var (playerId, instanceId) = Mint(PlantSpecies, "plant");
        var current = _store.EnsureUniqueActorAttributes(instanceId, CharacterAttributeRulesHub.Rules)!;
        var allocated = _store.AllocateUniqueActorAttribute(
            instanceId, "Might", 3, current.Revision, CharacterAttributeRulesHub.Rules);
        Assert.True(allocated.Accepted, allocated.Message);

        AssertSquadAndSheetShareAbsoluteState(_store, _service, playerId, instanceId);
        // Allocated Might 4 must be what both paths actually read.
        Assert.Equal(4, _store.GetUniqueActorAttributes(instanceId)!.Score("Might"));
    }

    [Fact]
    public void Zombie_unique_squad_and_sheet_read_the_same_absolute_attributes()
    {
        var (playerId, instanceId) = Mint(ZombieSpecies, "zombie");
        var current = _store.EnsureUniqueActorAttributes(instanceId, CharacterAttributeRulesHub.Rules)!;
        var allocated = _store.AllocateUniqueActorAttribute(
            instanceId, "Vigor", 2, current.Revision, CharacterAttributeRulesHub.Rules);
        Assert.True(allocated.Accepted, allocated.Message);

        AssertSquadAndSheetShareAbsoluteState(_store, _service, playerId, instanceId);
        Assert.Equal(26, _store.GetUniqueActorAttributes(instanceId)!.HpMax); // 20 + 2×3
    }

    [Fact]
    public void Zomboss_owned_unique_uses_absolute_attributes_and_never_aptitude_pools()
    {
        // R23 ownership does not reopen the retired share path: even a Zomboss-owned specimen's
        // squad + sheet read its absolute attributes, never the human's or Zomboss's aptitude pool.
        AptitudePresetTuningHub.Configure(AptitudePresetTuningLoader.Parse(
            File.ReadAllText(Path.Combine(FindRepoRoot(), "data", "tuning", "aptitude-presets.v2.json"))));
        var (playerId, instanceId) = Mint(ZombieSpecies, "zomboss-owned");
        using (var db = FusionRpg.Data.Sqlite.SqliteConnectionFactory.Open(_store.HotPath))
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE rpg_unique_actors SET empire_id = $e WHERE instance_id = $i;";
            cmd.Parameters.AddWithValue("$e", FusionRpg.Core.Commanders.EmpireId.Zomboss.Value);
            cmd.Parameters.AddWithValue("$i", instanceId);
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }

        _store.SaveAllocation(AllocationScope.Commander, AptitudeEndpoints.ScopeKey(playerId),
            AptitudeAllocation.Single(AllocationScope.Commander, "Onslaught", 40));
        _store.SaveAllocation(AllocationScope.UniqueCreature, instanceId,
            AptitudeAllocation.Single(AllocationScope.UniqueCreature, "Vigor", 25));
        _store.ConfigureActorTheta((_, empire) =>
            empire == FusionRpg.Core.Commanders.EmpireId.Zomboss ? 100 : 0);
        var expectedPool = _store.CommanderPoolFor(new FusionRpg.Core.Saves.EmpireRef(
            new FusionRpg.Core.Saves.SaveId(playerId), FusionRpg.Core.Commanders.EmpireId.Zomboss)).Allocation;
        Assert.True(expectedPool.TotalForScope(AllocationScope.Commander) > 0,
            "a non-zero Theta must price a real Zomboss pool, or this proves nothing");

        AssertSquadAndSheetShareAbsoluteState(_store, _service, playerId, instanceId);
    }
}
