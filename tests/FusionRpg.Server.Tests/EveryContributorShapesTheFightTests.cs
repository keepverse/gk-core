using System.Text.Json;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Actors;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Creatures.Fusion;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.PassiveTree.State;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Data;
using FusionRpg.Data.Sqlite;
using FusionRpg.Data.Tests;
using FusionRpg.Core.Workspace;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Contracts;
using Keepverse.Actor;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FusionRpg.Server.Tests;

/// <summary>
/// An actor is made in one place. Every contributor the code holds is found by reflection and must pass
/// three things with a real save: the sheet and the fight hold the same actor, its gift is there, and
/// changing its data changes the fight. A new contributor fails here until it says how its data changes.
/// </summary>
public sealed class EveryContributorShapesTheFightTests : IDisposable
{
    readonly DataTestStore _box = DataTestStore.Create();
    readonly RpgStore _store;
    readonly WebMatchService _service;
    readonly long _player;
    readonly string _hero;

    public EveryContributorShapesTheFightTests()
    {
        string Tuning(string name) => File.ReadAllText(Path.Combine(KeepverseRoots.Core(), "data", "tuning", name));
        StarPolicy.Configure(FusionTuningLoader.Parse(Tuning("fusion.v2.json")));
        PassiveTreeTuningHub.Configure(PassiveTreeTuningLoader.Parse(Tuning(
            new DirectoryInfo(Path.Combine(KeepverseRoots.Core(), "data", "tuning")).GetFiles("passive-tree.v*.json").OrderBy(f => f.Name.Length).ThenBy(f => f.Name).Last().Name)));
        BattleTuningHub.Configure(BattleTuningLoader.Parse(Tuning("battle.v5.json")));
        FusionRpg.Core.Expeditions.ExpeditionTuningHub.Configure(FusionRpg.Core.Expeditions.ExpeditionTuningLoader.Parse(Tuning("expeditions.v2.json")));
        _store = _box.Store;
        var provider = new ServiceCollection().AddLogging().AddSignalR().Services.BuildServiceProvider();
        _service = new WebMatchService(_store, provider.GetRequiredService<IHubContext<RpgHub>>());

        _player = _store.CreatePlayer("one-hub").Id;
        var species = CreatureSpeciesCatalog.All[0];
        _hero = _store.MintCreature(_player, new CreatureMintSpec
        {
            SpeciesId = species.SpeciesId, Side = species.Side, GameTypeId = species.GameTypeId, Rarity = species.BaseRarity.ToId(),
            Variant = "normal", ElementPrimary = species.ElementPrimary.ToElementId(), TraitIds = new List<string>(), Origin = "test",
        }).Specimen.Actor.InstanceId;
        Sql("UPDATE rpg_unique_actors SET level = 12 WHERE instance_id = $id");
        _store.EnsureUniqueActorAttributes(_hero, CharacterAttributeRulesHub.Rules);
        Score("Vigor", 60);
        Score("Might", 30);
    }

    public void Dispose() => _box.Dispose();

    /// <summary>How the data of each contributor changes: in the save, or for the state of a fight, in the fight.</summary>
    Dictionary<string, (Action? Save, Func<BattleActorSetup, BattleActorSetup>? Fight)> Changes() => new()
    {
        ["level"] = (() => Sql("UPDATE rpg_unique_actors SET level = 30 WHERE instance_id = $id"), null),
        ["attributes"] = (() => Score("Might", 90), null),
        ["items"] = (() => Bind("item.proof", ContainerKind.Item, "weapon", AtomBindingSources.UniqueEquip), null),
        ["tree"] = (OpenNode, null),
        ["species"] = (() => Bind("trait.species-proof", ContainerKind.Trait, "trait.species-magnitude-proof", AtomBindingSources.CreatureMagnitude), null),
        ["traits"] = (() => Sql("UPDATE rpg_creature_profiles SET traits_json = '[\"critical-hunter\",\"berserker\"]' WHERE instance_id = $id"), null),
        ["bond"] = (() => Sql("UPDATE rpg_creature_profiles SET star = 5 WHERE instance_id = $id"), null),
        ["auras"] = (() => Assert.True(_store.SaveUniqueActorAuraState(_hero, new[] { "Might" }).Ok), null),
        ["actions"] = (Learn, null),
        ["battle"] = (null, s => s.At(s.Actor.Moment with { Injuries = 2 })),
    };

    [Fact]
    public void Every_contributor_shapes_the_sheet_and_the_fight_alike()
    {
        var channels = new ActorChannels();
        var found = typeof(ActorHost).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(IContributor<ActorSubject>).IsAssignableFrom(t))
            .Select(t => (IContributor<ActorSubject>)Activator.CreateInstance(t, channels)!).ToList();
        var failures = new List<string>();
        foreach (var giver in found)
            if (!Changes().ContainsKey(giver.Id)) failures.Add($"{giver.Id}: nobody says how its data changes");
        Assert.NotEmpty(found);

        foreach (var giver in found.Where(g => Changes().ContainsKey(g.Id)))
        {
            using var world = new EveryContributorShapesTheFightTests();
            failures.AddRange(world.Prove(giver).Select(f => $"{giver.Id}: {f}"));
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    IEnumerable<string> Prove(IContributor<ActorSubject> giver)
    {
        var (save, fight) = Changes()[giver.Id];
        var before = Fielded();
        save?.Invoke();
        var after = Fielded();

        // The sheet and the fighter are the same actor.
        var sheet = ActorSheetProjection.ProjectSheet(_store, _store.GetUniqueActor(_hero)!);
        foreach (var channel in sheet.Derived)
            if (channel.Value != after.Actor.Derived.Get(channel.ChannelId)) yield return $"the sheet says {channel.ChannelId} {channel.Value}, the fighter {after.Actor.Derived.Get(channel.ChannelId)}";
        if (!sheet.Actions.ActionLoadout.SequenceEqual(after.Actor.Resolved.Actions)) yield return "the sheet and the fighter know different actions";
        if (!Gifts(_store.Actors.Resolve(ActorRef.Saved(_hero))).SetEquals(Gifts(after.Actor))) yield return "the sheet and the fighter carry different gifts";

        // Its gift is in the actor that fights.
        if (fight is not null) after = fight(after);
        var gifts = giver.From(Subject(after)).Gifts;
        var changed = gifts.Except(giver.From(Subject(before)).Gifts).ToList();
        if (!changed.Any(g => g.Gives is not Gift.Refused)) yield return "the change gives nothing";
        if (gifts.Except(after.Actor.Resolved.Applied).Any()) yield return "a gift did not reach the fighter";

        // The fight goes another way.
        if (Story(before) == Story(after)) yield return "the fight is the same as before";
    }

    [Fact]
    public async Task A_match_logged_before_fights_recorded_who_takes_part_still_replays()
    {
        const string old = """
            {"WaveId":"rift-skirmish","Squad":[{"Key":"squad:0","Side":"squad","SpecimenId":"gone","SpeciesId":"peashooter","TypeId":10000,"Level":5,
             "MaxHp":300,"Atk":20,"Defense":5,"ChannelMods":[{"ChannelId":"combat.power.omni","Amount":3}]}],"Wave":[],"Reinforcements":[]}
            """;
        _store.AppendWebMatchLog(_player, "old-match", "web-old", old, 7UL, BattleRuleset.EngineVersion, 6, 1, "", "");

        var (ok, reason, outcome) = await _service.RunWebMatchAsync(_player, "old-match", "rift-skirmish", new[] { _hero });

        Assert.True(ok, reason);
        Assert.Equal("replay", reason);
        Assert.Contains(outcome!.Report.Actors, a => a.Key == "squad:0");
    }

    BattleActorSetup Fielded()
    {
        var (ok, reason, squad, _) = _service.BuildSquad(_player, new[] { _hero });
        Assert.True(ok, reason);
        return Assert.Single(squad!);
    }

    static ActorSubject Subject(BattleActorSetup fighter) => new(fighter.Actor.SavedParts.First(), null, Array.Empty<SavedActor>(), fighter.Actor.Moment);

    static HashSet<string> Gifts(GameActor actor) => actor.Resolved.Applied.Select(g => $"{g.Source} {g.Gives}").ToHashSet(StringComparer.Ordinal);

    /// <summary>Who hurt whom, and how it ended, over a few fights.</summary>
    string Story(BattleActorSetup hero) => string.Join("\n", Enumerable.Range(1, 6).Select(seed =>
    {
        var report = _service.Fight(new BattleSetup { WaveId = "rift-warband", Squad = new[] { hero }, Wave = WaveCatalog.Get("rift-warband").Enemies }, (ulong)seed, null);
        return report.Outcome + " " + string.Join(" ", report.Actors.Select(a => $"{a.Key}:{a.DamageDealt}/{a.HpRemaining}"));
    }));

    void Sql(string text, params (string Name, object Value)[] with)
    {
        using var db = SqliteConnectionFactory.Open(_store.HotPath);
        using var cmd = db.CreateCommand();
        cmd.CommandText = text;
        cmd.Parameters.AddWithValue("$id", _hero);
        foreach (var (name, value) in with) cmd.Parameters.AddWithValue(name, value);
        Assert.Equal(1, cmd.ExecuteNonQuery());
    }

    void Score(string attribute, int score)
    {
        var scores = _store.GetUniqueActorAttributes(_hero)!.Scores.ToDictionary(s => s.Key, s => s.Value);
        scores[attribute] = score;
        Sql("UPDATE rpg_unique_actor_attributes SET scores_json = $s WHERE instance_id = $id", ("$s", JsonSerializer.Serialize(scores)));
    }

    static void Ok(object answer) => Assert.True((bool)((dynamic)answer).IsOk, answer.ToString());

    void Content(string id, ContainerKind kind, string pars)
    {
        var atom = "atom." + id.Replace('.', '-');
        Ok(_store.UpsertAtom(new AtomRow { AtomId = atom + ".t1", KindId = "stat.modify", FamilyId = atom, Variant = "", Tier = 1, Name = id, ParamsJson = pars }));
        Ok(_store.UpsertContainer(new ContainerRow { ContainerId = id, Kind = kind, Atoms = new[] { new ContainerAtomRow(1, atom + ".t1") } }));
    }

    void Bind(string id, ContainerKind kind, string slot, string source)
    {
        Content(id, kind, """{"channel":"atk","op":"flat","amount":150}""");
        Ok(_store.ProduceAndBind(_store.GetContainer(id)!, _ => Array.Empty<string>(), 1, 20,
            FusionRpg.Core.Power.PowerTuningHub.Tuning, new OwnerScope(OwnerKind.UniqueActor, _hero), slot, 0, source, out _, out _));
    }

    void Learn()
    {
        Content("skill.proof", ContainerKind.Skill, """{"channel":"maxHp","op":"flat","amount":1}""");
        Ok(_store.UpsertAction(new ActionRow
        {
            ActionId = "skill.proof", Name = "proof", Kind = ActionKind.Skill, Rung = 1, ContainerId = "skill.proof", Grantable = true, Tags = new[] { ActionTag.Offensive },
        }));
        Ok(_store.UpsertGrant(new ActionGrantRow(OwnerKind.UniqueActor, _hero, "skill.proof", Source: "test")));
    }

    void OpenNode()
    {
        var imported = _store.ImportTreeCatalog(new[] { """
            { "treeId": "might", "category": "primary", "gateQuantity": "aptitude.Might@Commander", "shapeArchetype": "broad-and-flat",
              "tiers": 10, "branches": 2, "nodesPerTier": [2,2,2,2,2,2,2,2,2,2], "catalogVersion": 1, "enabled": true,
              "nodes": [ { "id": "skill.might-off-t1-n0", "branch": "off", "tier": 1, "nodeKey": "n0", "prereqNodeIds": [], "nodeClass": "magnitude",
                "affixIds": ["affix.a"], "budgetShareMilli": 18, "excludeProps": [], "exclusionForm": "None", "tagsJson": null, "enabled": true, "retiredAtRevision": null,
                "atoms": [ { "kindId": "stat.modify", "attachPoint": "Stat", "channelId": "atk", "op": "flat", "trigger": null, "whenJson": null,
                  "kMicro": 900000, "scaleAxis": "PTheta", "unitClass": "GameUnits", "soulCurveId": null } ] } ] }
            """ }, PassiveTreeTuningHub.Tuning);
        Assert.True(imported.Ok, string.Join("; ", imported.Refusals));
        var scope = RpgStore.CommanderScopeKey(_player);
        _store.SaveAllocation(AllocationScope.Commander, scope, AptitudeAllocation.Single(AllocationScope.Commander, "Might", 500));
        _store.SaveTreeNodeState(AllocationScope.Commander, scope, new Dictionary<string, long> { ["skill.might-off-t1-n0"] = 0 });
    }
}
