using System.Text.Json;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Actions.Eligibility;
using FusionRpg.Core.Actions.Rungs;
using FusionRpg.Core.Actions.Unlock;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Effects.Atoms.Power;
using FusionRpg.Core.Items;
using FusionRpg.Core.Items.Grants;
using FusionRpg.Core.Power;
using FusionRpg.Core.Saves;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Stats.Derived.Subsystems;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Data;
using FusionRpg.Data.Sqlite;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Server.Tests;

/// <summary>
/// standing-compose (T9) — <c>ProjectStanding</c> must price every Hub combat writer
/// <see cref="CombatPowerMembership"/> includes (aptitude, star/loyalty, ...), not equip+tree atoms
/// alone (the former HF-standing gap). Bootstrap mirrors <see cref="EquippedHubParityTests"/>'s own
/// established in-memory summon fixture.
/// </summary>
public class ProjectStandingTests : IDisposable
{
    readonly RpgStore _store;
    readonly WebMatchService _service;
    static readonly PowerTuning MintTuning = PowerTuning.Build(
        1, 1, 80_000, 0, 20, 680, 1000, 25000, 250, 1000, 5000, 5000, 25000);

    static ProjectStandingTests()
    {
        UnlockTuningPolicy.Configure(new UnlockTuning(
            P1Milli: 1000, DeltaMilli: 1000, FloorMilli: 1000, HeldCap: 10, RungCap: 10, DiscardTaxCoeffMilli: 100));
        ActionFamilyMapPolicy.Configure(new Dictionary<string, IReadOnlyList<string>>());
    }

    public ProjectStandingTests()
    {
        var tuningDir = Path.Combine(FindRepoRoot(), "data", "tuning");
        string Read(string name) => File.ReadAllText(Path.Combine(tuningDir, name));
        PowerTuningHub.Configure(PowerTuningLoader.Parse(Read("power-scale.v2.json")));
        AptitudeTuningHub.Configure(AptitudeTuningLoader.Parse(LatestAptitudesText(tuningDir)));
        CharacterAttributeRulesHub.Configure(CharacterAttributeRulesLoader.Parse(Read("character-attributes.v1.json")));
        CharacterXpTuningHub.Configure(CharacterXpTuningLoader.Parse(Read("character-xp.v1.json")));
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
            .OrderByDescending(f => f, StringComparer.Ordinal)
            .First();
        return File.ReadAllText(file);
    }

    static string FindRepoRoot()
    {
        return KeepverseRoots.Core();
    }

    public void Dispose() => _store.Dispose();

    (long PlayerId, string InstanceId) SummonOneSpecimen(string correlationSuffix, ulong rngSeed)
    {
        var playerId = _store.CreatePlayer("standing-test-" + correlationSuffix).Id;
        _store.AwardSouls(playerId, 10_000, SoulEarnPolicy.Reasons.Seed, "test-bankroll");
        var (ok, reason, outcome) = _store.ExecuteSummon(
            playerId, SummonBannerCatalog.StandardRift, 1, "c-standing-" + correlationSuffix, rngSeed, focusElementId: null);
        Assert.True(ok, reason);
        return (playerId, Assert.Single(outcome!.Specimens).Profile.InstanceId);
    }

    [Fact]
    public void Trait_is_read_time_on_sheet_standing_and_squad_with_no_deploy_double_count()
    {
        var (playerId, instanceId) = SummonOneSpecimen("trait-label", rngSeed: 11);
        void SetTraits(string[] traits)
        {
            using var db = SqliteConnectionFactory.Open(_store.HotPath);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE rpg_creature_profiles SET traits_json = $t WHERE instance_id = $id;";
            cmd.Parameters.AddWithValue("$t", JsonSerializer.Serialize(traits));
            cmd.Parameters.AddWithValue("$id", instanceId);
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }
        SetTraits(Array.Empty<string>());
        var baseline = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(instanceId)!);
        Assert.Empty(baseline.Traits);
        Assert.DoesNotContain(baseline.Derived.SelectMany(c => c.Contributions),
            c => c.SourceId == "trait:critical-hunter");

        // Seed the trait's deployed-binding container to prove deploy reconciliation still writes a
        // creature-trait binding; the sheet must read the profile trait once, not that binding.
        Assert.True(_store.UpsertAtom(new AtomRow
        {
            AtomId = "atom.critical-hunter.t1",
            KindId = "stat.derived",
            FamilyId = "atom.critical-hunter",
            Variant = "", Tier = 1, Name = "Critical Hunter",
            ParamsJson = "{\"channel\":\"combat.crit.rate.omni\",\"op\":\"flat\",\"amount\":150}",
        }).IsOk);
        Assert.True(_store.UpsertContainer(new ContainerRow
        {
            ContainerId = "trait.critical-hunter", Kind = ContainerKind.Trait,
            Atoms = new[] { new ContainerAtomRow(1, "atom.critical-hunter.t1") },
        }).IsOk);

        // AC-2.2.1/2.2.2: minted (never deployed) actor already shows the trait row and its Hub
        // contribution in Derived + Standing with the canonical trait:{id} label.
        SetTraits(new[] { "critical-hunter" });
        var readTime = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(instanceId)!);
        var traitRow = Assert.Single(readTime.Traits);
        Assert.Equal("critical-hunter", traitRow.TraitId);
        Assert.Equal("Critical Hunter", traitRow.DisplayName);
        Assert.False(string.IsNullOrWhiteSpace(traitRow.Reading));
        var rowContribution = Assert.Single(traitRow.Contributions);
        Assert.Equal("trait:critical-hunter", rowContribution.SourceId);
        Assert.Equal("Trait · critical-hunter", rowContribution.Label);
        Assert.Equal(150, rowContribution.Value);

        var crit = Assert.Single(readTime.Derived, c => c.ChannelId == DerivedStatChannels.CombatCritRateOmni);
        var sheetContribution = Assert.Single(crit.Contributions, c => c.SourceId == "trait:critical-hunter");
        Assert.Equal("Trait · critical-hunter", sheetContribution.Label);
        Assert.DoesNotContain(readTime.Derived.SelectMany(c => c.Contributions),
            c => c.SourceId.StartsWith("equip:critical-hunter", StringComparison.Ordinal));
        Assert.True(readTime.Standing.Offense > baseline.Standing.Offense,
            $"expected trait to price into Standing: before={baseline.Standing.Offense} after={readTime.Standing.Offense}");

        // AC-2.2.3: deploying writes the binding but the sheet still reads exactly one contribution.
        var deploy = _store.TryBeginUniqueDeploy(instanceId, "corr-trait-label");
        Assert.True(deploy.Ok, deploy.Reason);
        var deployed = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(instanceId)!);
        var deployedCrit = Assert.Single(deployed.Derived, c => c.ChannelId == DerivedStatChannels.CombatCritRateOmni);
        Assert.Single(deployedCrit.Contributions, c => c.SourceId == "trait:critical-hunter");
        Assert.Equal(readTime.Standing.Offense, deployed.Standing.Offense);

        // Species-magnitude binding on the same owner is still attributed to the species, never equip:.
        var speciesId = _store.GetCreatureProfile(instanceId)!.SpeciesId;
        var magnitudeContainerId = $"trait.species-magnitude-{speciesId}";
        Assert.True(_store.UpsertAtom(new AtomRow
        {
            AtomId = "atom.species-magnitude-attribution.t1",
            KindId = "stat.derived",
            FamilyId = "atom.species-magnitude-attribution",
            Variant = "", Tier = 1, Name = "Species Magnitude Attribution",
            ParamsJson = "{\"channel\":\"combat.power.omni\",\"op\":\"flat\",\"amount\":250}",
        }).IsOk);
        Assert.True(_store.UpsertContainer(new ContainerRow
        {
            ContainerId = magnitudeContainerId, Kind = ContainerKind.Trait,
            Atoms = new[] { new ContainerAtomRow(1, "atom.species-magnitude-attribution.t1") },
        }).IsOk);
        var produced = _store.ProduceAndBind(
            _store.GetContainer(magnitudeContainerId)!,
            _ => Array.Empty<string>(), rollSeed: 7, thetaContent: 40, PowerTuningHub.Tuning,
            new OwnerScope(OwnerKind.UniqueActor, instanceId),
            slot: magnitudeContainerId, priority: 0,
            source: AtomBindingSources.CreatureMagnitude, out _, out _);
        Assert.True(produced.IsOk, produced.ToString());
        var bound = EquippedBoundAtoms.DerivedFromStore(_store, instanceId);
        Assert.Contains(bound, b => b.SourceId == $"species-magnitude:{speciesId}");
        Assert.DoesNotContain(bound, b => b.SourceId.StartsWith("equip:", StringComparison.Ordinal));
        Assert.DoesNotContain(bound, b => b.SourceId == "trait:critical-hunter");

        // AC-2.1.3/2.2.3 battle squad: trait id travels to BattleTraitSubsystem (same source id),
        // BoundAtoms carries only the non-trait attributed atoms, so battle never double counts.
        var (ok, reason, squad, _) = _service.BuildSquad(playerId, new[] { instanceId });
        Assert.True(ok, reason);
        var setup = Assert.Single(squad!);
        Assert.Contains("critical-hunter", setup.TraitIds);
        Assert.Contains(setup.HubInputs!.BoundAtoms!, b => b.SourceId == $"species-magnitude:{speciesId}");
        Assert.DoesNotContain(setup.HubInputs.BoundAtoms!, b => b.SourceId == "trait:critical-hunter");
        Assert.DoesNotContain(setup.HubInputs.BoundAtoms!, b => b.SourceId.StartsWith("equip:", StringComparison.Ordinal));
    }

    [Fact]
    public void Sheet_aura_section_lists_authored_rows_equipped_active_upkeep_and_owning_gate()
    {
        var actorId = _store.CreateUniqueActor(_store.GetCurrentPlayerId(), "plant", 1).InstanceId;
        var scope = new OwnerScope(OwnerKind.Entity, actorId);
        Assert.True(_store.SetLoadout(scope, new[] { "Might" }, id => AuraContentCatalog.IsKnown(id), () => false).Ok);
        Assert.True(_store.SaveUniqueActorAuraState(actorId, new[] { "Might" }).Ok);

        var sheet = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(actorId)!);
        Assert.Equal(AuraContentCatalog.All.Count, sheet.Auras.Count);
        var might = sheet.Auras.Single(a => a.AuraId == "Might");
        Assert.True(might.Equipped);
        Assert.True(might.Active);
        Assert.Equal("active", might.State);
        Assert.Equal("ally", might.ScopeRelation);
        Assert.Equal("Might Aura", might.DisplayName);
        Assert.Equal("qi", Assert.Single(might.Upkeep).ResourceId);
        Assert.Equal(1000, might.PerScoreMilli);
        Assert.Contains(actorId, might.OwningGateId);
        Assert.Contains("Might", sheet.Actions.ActionLoadout);

        var fortitude = sheet.Auras.Single(a => a.AuraId == "Fortitude");
        Assert.False(fortitude.Equipped);
        Assert.False(fortitude.Active);
        Assert.Equal("locked", fortitude.State);
        var focus = sheet.Auras.Single(a => a.AuraId == "Focus");
        Assert.True(focus.IsReversed);
        Assert.Equal("self", focus.ScopeRelation);
    }

    [Fact]
    public void Battle_BuildSquad_sameSide_Ally_aura_reaches_teammates_and_sheet_has_own_aura()
    {
        var playerId = _store.CreatePlayer("aura-b3-sidewide").Id;
        _store.AwardSouls(playerId, 100_000, SoulEarnPolicy.Reasons.Seed, "aura-bank");
        var a = Assert.Single(_store.ExecuteSummon(playerId, SummonBannerCatalog.StandardRift, 1,
            "c-aura-b3-a", 31, focusElementId: null).Outcome!.Specimens).Profile.InstanceId;
        var b = Assert.Single(_store.ExecuteSummon(playerId, SummonBannerCatalog.StandardRift, 1,
            "c-aura-b3-b", 32, focusElementId: null).Outcome!.Specimens).Profile.InstanceId;

        var sheetBefore = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(a)!);
        Assert.True(_store.SaveUniqueActorAuraState(a, new[] { "Might" }).Ok);
        Assert.True(_store.SaveUniqueActorAuraState(b, new[] { "Fortitude" }).Ok);
        var sheetAfter = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(a)!);

        var omni = sheetAfter.Derived.Single(c => c.ChannelId == DerivedStatChannels.CombatPowerOmni);
        var auraContrib = Assert.Single(omni.Contributions, c => c.SourceId == "aura:Might");
        Assert.Equal("Aura · Might", auraContrib.Label);
        Assert.True(auraContrib.Value > 0);
        Assert.True(sheetAfter.Standing.Offense > sheetBefore.Standing.Offense);

        var (ok, reason, squad, _) = _service.BuildSquad(playerId, new[] { a, b });
        Assert.True(ok, reason);
        var setupA = squad!.Single(s => s.SpecimenId == a);
        var setupB = squad.Single(s => s.SpecimenId == b);
        // Side-wide Ally: each teammate receives the other's aura atoms through the same source ids;
        // own aura is present exactly once and self-scope Focus never propagates.
        Assert.Contains(setupA.HubInputs!.BoundAtoms!, x => x.SourceId == "aura:Might");
        Assert.Contains(setupA.HubInputs.BoundAtoms!, x => x.SourceId == "aura:Fortitude");
        Assert.Contains(setupB.HubInputs!.BoundAtoms!, x => x.SourceId == "aura:Might");
        Assert.Contains(setupB.HubInputs.BoundAtoms!, x => x.SourceId == "aura:Fortitude");

        // Battle compose sees the same aura value as the sheet.
        var bareSetup = setupA with { HubInputs = setupA.HubInputs with { BoundAtoms = Array.Empty<BoundDerivedAtom>() } };
        var bare = BattleHubCompose.Compose(bareSetup);
        var buffed = BattleHubCompose.Compose(setupA);
        Assert.Equal(bare.Get(DerivedStatChannels.CombatPowerOmni, 0) + auraContrib.Value,
            buffed.Get(DerivedStatChannels.CombatPowerOmni, 0), 6);
    }

    [Fact]
    public void Sheet_sections_carry_identity_progression_attributes_equipment_actions_paths_roles()
    {
        var (playerId, instanceId) = SummonOneSpecimen("sections", rngSeed: 21);
        var rules = CharacterAttributeRulesHub.Rules;

        // Allocate absolute points, then level through the production XP path.
        var s0 = _store.GetUniqueActorAttributes(instanceId)!;
        Assert.True(_store.AllocateUniqueActorAttribute(instanceId, "Might", 2, s0.Revision, rules).Accepted);
        var s1 = _store.GetUniqueActorAttributes(instanceId)!;
        Assert.True(_store.AllocateUniqueActorAttribute(instanceId, "Vigor", 2, s1.Revision, rules).Accepted);
        var award = _store.AwardUniqueActorXp(instanceId, 150);
        Assert.True(award.Ok, award.Reason);

        // Equipment assignment + a real granted skill in the actor's action loadout.
        _store.SaveAssignment(instanceId, ItemRole.ArmamentPrimary, EquipRefKinds.Rolled, "item-sections-1");
        const string actionId = "skill.sections-probe";
        var atomId = "atom.sections-probe.t1";
        Assert.True(_store.UpsertAtom(new AtomRow
        {
            AtomId = atomId, KindId = "stat.modify", FamilyId = "atom.sections-probe",
            Variant = "", Tier = 1, Name = actionId,
            ParamsJson = "{\"channel\":\"maxHp\",\"op\":\"flat\",\"amount\":1}",
        }).IsOk);
        Assert.True(_store.UpsertContainer(new ContainerRow
        {
            ContainerId = actionId + "-container", Kind = ContainerKind.Skill,
            Atoms = new[] { new ContainerAtomRow(0, atomId) },
        }).IsOk);
        Assert.True(_store.UpsertAction(new ActionRow
        {
            ActionId = actionId, Name = actionId, Kind = ActionKind.Skill, Rung = 1,
            ContainerId = actionId + "-container", Grantable = true,
            Tags = new[] { ActionTag.Offensive },
        }).IsOk);
        Assert.True(_store.UpsertGrant(new ActionGrantRow(
            OwnerKind.UniqueActor, instanceId, actionId, Source: "sections-test")).IsOk);
        var entityScope = new OwnerScope(OwnerKind.Entity, instanceId);
        Assert.True(_store.SetLoadout(entityScope, new[] { actionId }, id => id == actionId, () => false).Ok);

        // Commander role feeds the Roles/context section.
        var empire = new EmpireRef(new SaveId(playerId), _store.HumanEmpireOf(playerId));
        Assert.True(_store.GrantCommanderRole(empire, instanceId).Ok);

        var actor = _store.GetUniqueActor(instanceId)!;
        var profile = _store.GetCreatureProfile(instanceId)!;
        var sheet = ActorSheetProjection.ProjectSheet(_store, actor);

        // Identity + Progression
        Assert.NotNull(sheet.Identity);
        Assert.Equal(actor.InstanceId, sheet.Identity.InstanceId);
        Assert.Equal(profile.Rarity, sheet.Identity.Rarity);
        Assert.Equal(profile.Rank, sheet.Identity.Rank);
        Assert.Equal(profile.RankDisplayName, sheet.Identity.RankDisplayName);
        Assert.Equal(profile.Variant, sheet.Identity.Variant);
        Assert.Equal(profile.Origin, sheet.Identity.Origin);
        Assert.Equal(profile.Star, sheet.Identity.Star);
        Assert.Equal(profile.Promoted, sheet.Identity.Promoted);
        Assert.Equal(profile.TraitIds.Count, sheet.Identity.Traits.Count);
        Assert.Equal(actor.Level, sheet.Progression.Level);
        Assert.Equal(actor.Xp, sheet.Progression.Xp);
        Assert.Equal(CharacterXpTuningHub.Tuning.XpToNext((int)actor.Level), sheet.Progression.XpToNext);
        Assert.Equal(26, sheet.Progression.HpMax); // 20 + 2×Vigor(3)
        Assert.Equal(26, sheet.Progression.HpCurrent);
        Assert.Equal(11, sheet.Progression.UnspentAttributePoints);
        Assert.Equal(sheet.Progression.HpMax, sheet.HpMax);
        Assert.Equal(sheet.Progression.UnspentAttributePoints, sheet.UnspentAttributePoints);

        // Attributes: all twelve absolute scores + budget/level grants.
        Assert.Equal(CharacterAttributeIds.All.Count, sheet.Attributes.Scores.Count);
        Assert.Equal(12, CharacterAttributeIds.All.Count);
        Assert.Equal(3, sheet.Attributes.Scores["Might"]);
        Assert.Equal(3, sheet.Attributes.Scores["Vigor"]);
        Assert.Equal(1, sheet.Attributes.Scores["Precision"]);
        Assert.Equal(1, sheet.Attributes.BaseScore);
        Assert.Equal(12, sheet.Attributes.CreationPoints);
        Assert.Equal(3, sheet.Attributes.PointsPerLevel);
        Assert.Equal(15, sheet.Attributes.TotalPoints); // 12 + 3×(2−1)
        Assert.Equal(11, sheet.Attributes.UnspentPoints);

        // Equipment slots/refs/loadout + compiled mods field.
        var slot = Assert.Single(sheet.Equipment.Slots);
        Assert.Equal(ItemRoles.Id(ItemRole.ArmamentPrimary), slot.Slot);
        Assert.Equal(EquipRefKinds.Rolled, slot.RefKind);
        Assert.Equal("item-sections-1", slot.RefId);
        Assert.Equal("item-sections-1", slot.ItemInstanceId);
        Assert.Contains(slot.Slot, sheet.Equipment.Loadout);
        Assert.NotNull(sheet.Equipment.ModsJson);

        // Actions loadout (shared helper with Battle BuildSquad).
        Assert.Contains(actionId, sheet.Actions.ActionLoadout);

        // Paths: species bloodline fields + owned-tree summary shape present.
        Assert.Equal(profile.SpeciesId, sheet.Paths.SpeciesId);
        Assert.Equal(profile.Rank, sheet.Paths.Rank);
        Assert.NotNull(sheet.Paths.Trees);

        // Roles/context labels.
        Assert.True(sheet.Roles.IsCommander);
        Assert.Equal(empire.Empire.Value, sheet.Roles.CommanderEmpireId);
        Assert.Contains("commander", sheet.Roles.ContextLabels);
        Assert.False(string.IsNullOrWhiteSpace(sheet.Roles.RoleLabel));
    }

    [Fact]
    public void Roles_context_labels_include_durable_lawn_and_studio_facts()
    {
        var actorId = _store.CreateUniqueActor(_store.GetCurrentPlayerId(), "plant", 1).InstanceId;
        Assert.True(_store.BindStudioSessionActor("session-context-test", actorId));
        var deploy = _store.TryBeginUniqueDeploy(actorId, "corr-context-test");
        Assert.True(deploy.Ok, deploy.Reason);
        var sheet = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(actorId)!);
        Assert.Contains("lawn", sheet.Roles.ContextLabels);
        Assert.Contains("studio", sheet.Roles.ContextLabels);
        Assert.Equal(actorId, sheet.InstanceId);
    }

    [Fact]
    public void Absolute_attribute_points_on_a_combat_channel_raise_Standing()
    {
        var (_, instanceId) = SummonOneSpecimen("attribute", rngSeed: 1);
        var bare = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(instanceId)!);

        // Q1: the character's numbers are the twelve absolute attributes. Allocating Might raises
        // combat.power.omni and therefore Offense; nothing about pure Might raises Utility/Economy.
        var current = _store.GetUniqueActorAttributes(instanceId)!;
        var allocated = _store.AllocateUniqueActorAttribute(
            instanceId, "Might", 3, current.Revision, CharacterAttributeRulesHub.Rules);
        Assert.True(allocated.Accepted, allocated.Message);
        var geared = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(instanceId)!);

        Assert.True(geared.Standing.Offense > bare.Standing.Offense,
            $"expected Offense to rise: bare={bare.Standing.Offense} geared={geared.Standing.Offense}");
        Assert.Equal(bare.Standing.Utility, geared.Standing.Utility);
        Assert.Equal(bare.Standing.Economy, geared.Standing.Economy);
    }

    [Fact]
    public void Base_absolute_attributes_set_sheet_hp_and_power()
    {
        var (_, instanceId) = SummonOneSpecimen("base-attrs", rngSeed: 2);
        var actor = _store.GetUniqueActor(instanceId)!;
        var sheet = ActorSheetProjection.ProjectSheet(_store, actor);
        var attrs = _store.GetUniqueActorAttributes(instanceId);
        Assert.NotNull(attrs);

        var maxHp = sheet.ResourcePools.Single(p => p.ResourceId == "hp").Max;
        Assert.Equal(22, maxHp); // 20 + 2×Vigor(base 1)
        var power = sheet.Derived.Single(d => d.ChannelId == DerivedStatChannels.CombatPowerOmni).Value;
        Assert.Equal(1, power); // Might base 1
        Assert.True(sheet.Standing.Offense > 0);
    }

    [Fact]
    public void Focus_allocation_reaches_a_cooldown_channel_in_Standing()
    {
        // skill.cooldown.* is combat-support membership; absolute Focus maps to cooldown channels,
        // so allocating Focus must move a Standing axis (never silently dropped).
        var (_, instanceId) = SummonOneSpecimen("cooldown", rngSeed: 4);
        var bare = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(instanceId)!);

        var current = _store.GetUniqueActorAttributes(instanceId)!;
        var allocated = _store.AllocateUniqueActorAttribute(
            instanceId, "Focus", 4, current.Revision, CharacterAttributeRulesHub.Rules);
        Assert.True(allocated.Accepted, allocated.Message);
        var geared = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(instanceId)!);

        var moved = geared.Standing.Offense != bare.Standing.Offense
            || geared.Standing.Survivability != bare.Standing.Survivability
            || geared.Standing.Control != bare.Standing.Control
            || geared.Standing.Utility != bare.Standing.Utility;
        Assert.True(moved, "a funded Focus cooldown attribute must move some Standing axis");
    }

    void UpsertRolledContainer(string containerId, string atomFamily, string channel, long amount)
    {
        var atomId = AtomRow.DeriveId(atomFamily, "", 1);
        var upsertAtom = _store.UpsertAtom(new AtomRow
        {
            AtomId = atomId, KindId = "stat.derived",
            FamilyId = atomFamily, Variant = "", Tier = 1, Name = atomFamily,
            ParamsJson = $"{{\"channel\":\"{channel}\",\"op\":\"flat\",\"amount\":{amount}}}",
        });
        Assert.True(upsertAtom.IsOk, upsertAtom.ToString());
        var upsertContainer = _store.UpsertContainer(new ContainerRow
        {
            ContainerId = containerId, Kind = ContainerKind.Item,
            Atoms = new[] { new ContainerAtomRow(1, atomId) },
        });
        Assert.True(upsertContainer.IsOk, upsertContainer.ToString());
    }

    string EquipRolled(string specimenId, long playerId, string containerId, ulong rngSeed)
    {
        var container = _store.GetContainer(containerId)!;
        var atoms = _store.ListAtoms().ToDictionary(a => a.AtomId, StringComparer.Ordinal);
        var r = Instantiator.TryInstantiate(container,
            id => atoms.TryGetValue(id, out var a) ? a : null, _store.GetAffix, 1, 20, MintTuning, out var inst);
        Assert.True(r.IsOk, r.ToString());
        var itemInstanceId = _store.SaveInstance(inst!);
        _store.SaveItem(new RpgItemRow { InstanceId = itemInstanceId, PlayerId = playerId.ToString(), AcquiredUtc = "2026-01-01T00:00:00Z" });
        _store.SaveAssignment(specimenId, ItemRole.ArmamentPrimary, EquipRefKinds.Rolled, itemInstanceId);
        return itemInstanceId;
    }

    [Fact]
    public void Active_aura_is_priced_exactly_once_in_Standing()
    {
        var actorId = _store.CreateUniqueActor(_store.GetCurrentPlayerId(), "plant", 1).InstanceId;
        var actor = _store.GetUniqueActor(actorId)!;
        var before = ActorSheetProjection.ProjectSheet(_store, actor);
        Assert.True(_store.SaveUniqueActorAuraState(actorId, new[] { "Might" }).Ok);
        var after = ActorSheetProjection.ProjectSheet(_store, actor);
        var row = AuraContentCatalog.Resolve("Might");
        var value = AuraMagnitude.ComputeForAura(
            row, (int)actor.Level, _store.GetUniqueActorAttributes(actorId)!, AuraTuningHub.Tuning);
        var expected = ActorPowerCache.Compose(new[]
        {
            new AtomRow
            {
                AtomId = "standing-aura-expected", KindId = "stat.derived",
                FamilyId = "standing-aura-expected", Variant = "", Tier = 1, Name = "expected",
                ParamsJson = $"{{\"channel\":\"{DerivedStatChannels.CombatPowerOmni}\",\"op\":\"flat\",\"amount\":{value}}}",
            },
        });
        Assert.Equal(expected.Offense, after.Standing.Offense - before.Standing.Offense);
    }

    [Fact]
    public void Species_magnitude_binding_is_priced_exactly_once_in_Standing()
    {
        var actorId = _store.CreateUniqueActor(_store.GetCurrentPlayerId(), "plant", 1).InstanceId;
        var actor = _store.GetUniqueActor(actorId)!;
        var before = ActorSheetProjection.ProjectSheet(_store, actor);
        Assert.True(_store.UpsertAtom(new AtomRow
        {
            AtomId = "atom.standing-species-mag.t1", KindId = "stat.derived",
            FamilyId = "atom.standing-species-mag", Variant = "", Tier = 1, Name = "Species Mag",
            ParamsJson = $"{{\"channel\":\"{DerivedStatChannels.CombatPowerFire}\",\"op\":\"flat\",\"amount\":250}}",
        }).IsOk);
        var slot = "trait.species-magnitude-test-species";
        Assert.True(_store.UpsertContainer(new ContainerRow
        {
            ContainerId = slot, Kind = ContainerKind.Trait,
            Atoms = new[] { new ContainerAtomRow(1, "atom.standing-species-mag.t1") },
        }).IsOk);
        var produced = _store.ProduceAndBind(
            _store.GetContainer(slot)!, _ => Array.Empty<string>(), rollSeed: 7, thetaContent: 40,
            PowerTuningHub.Tuning, new OwnerScope(OwnerKind.UniqueActor, actorId),
            slot: slot, priority: 0, source: AtomBindingSources.CreatureMagnitude, out _, out _);
        Assert.True(produced.IsOk, produced.ToString());
        var after = ActorSheetProjection.ProjectSheet(_store, actor);
        var expected = ActorPowerCache.Compose(new[]
        {
            new AtomRow
            {
                AtomId = "standing-species-expected", KindId = "stat.derived",
                FamilyId = "standing-species-expected", Variant = "", Tier = 1, Name = "expected",
                ParamsJson = $"{{\"channel\":\"{DerivedStatChannels.CombatPowerFire}\",\"op\":\"flat\",\"amount\":250}}",
            },
        });
        Assert.Equal(expected.Offense, after.Standing.Offense - before.Standing.Offense);
    }

    [Fact]
    public void Equipped_gear_is_priced_exactly_once_in_Standing()
    {
        // The residual synthetics T9 adds skip any contribution whose SourceId is equip:-prefixed,
        // specifically to prevent this: without that skip, an equipped atom would count once as its
        // own real AtomRow (below) AND again as a "residual" Hub contribution, doubling its price.
        // Base absolute attributes are constant across both reads, so the delta is the equip price.
        const long amount = 40;
        UpsertRolledContainer("item.standing-double-count", "atom.standing-double-count", DerivedStatChannels.CombatPowerFire, amount);

        var (playerId, specimenId) = SummonOneSpecimen("double-count", rngSeed: 5);
        var bare = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(specimenId)!);
        EquipRolled(specimenId, playerId, "item.standing-double-count", rngSeed: 5);
        var (ok, reason, _, _) = _service.BuildSquad(playerId, new[] { specimenId });
        Assert.True(ok, reason);

        var geared = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(specimenId)!);
        // Independently priced: exactly the one equip atom, nothing folded twice.
        var expected = ActorPowerCache.Compose(new[]
        {
            new AtomRow
            {
                AtomId = "standing-double-count-expected", KindId = "stat.derived",
                FamilyId = "standing-double-count-expected", Variant = "", Tier = 1, Name = "expected",
                ParamsJson = $"{{\"channel\":\"{DerivedStatChannels.CombatPowerFire}\",\"op\":\"flat\",\"amount\":{amount}}}",
            },
        });

        Assert.Equal(expected.Offense, geared.Standing.Offense - bare.Standing.Offense);
    }
}
