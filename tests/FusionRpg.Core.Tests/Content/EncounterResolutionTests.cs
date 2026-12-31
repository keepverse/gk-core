using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>
/// Parity with blueprint `encounter.test.ts`: zone selection paths, engine
/// switching, determinism, threat scaling and readable refusals.
/// </summary>
public class EncounterResolutionTests
{
    static FsmSnapshot Fsm() => new(
        SchemaVersion: 1,
        CampaignId: "campaign:1",
        CampaignState: FsmCampaignState.Active,
        ChatId: "chat-1",
        ChatSessionId: "session:1",
        ChatSessionState: FsmChatSessionState.SuspendedWhileMapActive,
        Authority: new FsmAuthorityView(FsmAuthorityKind.MapInstance, MapInstanceId: "map-1"),
        ActiveMapInstanceId: "map-1",
        MapInstanceState: FsmMapInstanceState.RunningVcmi,
        ActiveEncounterId: null,
        ClockTurn: 0);

    static PartyView Party(int active = 2, int levelMembers = 3) => new(
        "party:1", "campaign:1", 3,
        new[]
        {
            new PartyMemberView("char-1", "protagonist", true, "player", "available"),
            new PartyMemberView("char-2", "companion", true, "ai", "available"),
            new PartyMemberView("char-3", "npcAlly", false, "ai", "resting"),
        }.Take(levelMembers).ToArray(),
        ChatSessionId: "session:1",
        LeaderCharacterId: "char-1");

    static ForgeEncounterResolutionRequest BaseRequest(
        string requestId = "req:enc-1",
        string? sourceObjectRef = "object:goblin_camp",
        MapObservation? observation = null,
        EncounterHints? hints = null,
        string? engineHint = null,
        int? partyLevel = null,
        PartyView? party = null) => new(
            requestId,
            "map_instance",
            Fsm(),
            party ?? Party(),
            SourceRef: "map-1",
            SourceObjectRef: sourceObjectRef,
            MapObservation: observation ?? new MapObservation(
                1, "Maps/All for One", "vcmi",
                MapInstanceId: "map-1",
                SourceObject: new MapObjectObservation(
                    "object:goblin_camp", "monster", MonsterId: "monster:goblin", BiomeHint: "forest")),
            Hints: hints,
            EngineHint: engineHint,
            PartyLevel: partyLevel);

    [Fact]
    public async Task Resolve_selects_zone_by_source_object_and_builds_groups()
    {
        var engine = WorldForgeContentEngine.Create();
        var result = await engine.ResolveAsync(BaseRequest());
        Assert.True(result.Ok, result.Refusal?.Message);
        var spec = result.Value!;
        Assert.Equal("encounterZone:forest_deep", spec.ZoneRef.Id);
        Assert.Equal("biome:temperate_forest", spec.BiomeRef.Id);
        Assert.Equal(DangerTier.Moderate, spec.DangerTier);
        Assert.Equal(new LevelRange(2, 4), spec.LevelRange);
        Assert.True(spec.ThreatBudget > 0);
        Assert.True(spec.ThreatSpent > 0);
        Assert.Equal("rpg", spec.Engine);
        Assert.Equal("encounterDefinition:forest_ambush", spec.DefinitionRef!.Id);
        Assert.Equal("battlefieldTemplate:forest_clearing", spec.BattlefieldRef!.Id);
        Assert.Equal("resultPolicy:standard_victory", spec.ResultPolicyRef!.Id);
        Assert.Equal(
            new[] { "lootTable:common_cache", "lootTable:bandit_purse" },
            spec.LootTableRefs!.Select(r => r.Id));
        Assert.Matches(@"^seed:[0-9a-f]{24}$", spec.SeedRef);
        Assert.Matches(@"^sha256:[0-9a-f]{64}$", spec.SpecDigest);
        Assert.Equal(new[] { ContentStore.FixturePackPin }, spec.ContentPackPins);

        var partyParticipants = spec.Participants.Where(p => p.Side == "party").ToArray();
        Assert.Equal(2, partyParticipants.Length);
        Assert.Equal(new[] { "char-1", "char-2" }, partyParticipants.Select(p => p.SourceId));

        var enemies = spec.Participants.Where(p => p.Side == "enemy").ToArray();
        Assert.NotEmpty(enemies);
        Assert.All(enemies, e =>
        {
            Assert.True(e.ContentRef is not null);
            Assert.True(e.Count is >= 1 and <= 4);
        });
        var allowed = new HashSet<string> { "monster:goblin", "monster:wolf", "monster:orc_brute", "npc:bandit" };
        Assert.All(enemies, e => Assert.Contains(e.SourceId, allowed));

        var autoPaths = spec.AutoFilled.Select(a => a.Path).ToArray();
        Assert.Contains("seedRef", autoPaths);
        Assert.Contains("zoneRef", autoPaths);
        Assert.Contains("dangerTier", autoPaths);
        Assert.Contains("levelRange", autoPaths);
        Assert.Contains("partyLevel", autoPaths);
        Assert.Contains("threatBudget", autoPaths);

        foreach (var r in spec.Participants.Where(p => p.ContentRef is not null).Select(p => p.ContentRef!))
        {
            var read = await engine.ReadDocumentAsync(r);
            Assert.True(read.Ok, $"{r.Kind}/{r.Id}");
        }
    }

    [Fact]
    public async Task Resolve_solves_missing_observation_from_defaults()
    {
        var engine = WorldForgeContentEngine.Create();
        var request = new ForgeEncounterResolutionRequest(
            "req:enc-missing", "event_trigger", Fsm(), Party());
        var result = await engine.ResolveAsync(request);
        Assert.True(result.Ok, result.Refusal?.Message);
        var spec = result.Value!;
        Assert.Equal("encounterZone:forest_road", spec.ZoneRef.Id);
        Assert.Contains(spec.Participants, p => p.Side == "enemy");
        var autoPaths = spec.AutoFilled.Select(a => a.Path).ToArray();
        Assert.Contains("mapObservation", autoPaths);
        Assert.Contains("mapProfileRef", autoPaths);
        Assert.Contains("zoneRef", autoPaths);
        Assert.Contains("seedRef", autoPaths);
        Assert.Equal("rpg", spec.Engine);
    }

    [Fact]
    public async Task Resolve_selects_zone_by_hints_and_terrain()
    {
        var engine = WorldForgeContentEngine.Create();

        var byZone = await engine.ResolveAsync(BaseRequest(
            requestId: "req:enc-zonehint",
            hints: new EncounterHints(ZoneHint: "encounterZone:underground_depths"),
            observation: new MapObservation(1, "Maps/Unknown", "fixture")));
        Assert.True(byZone.Ok, byZone.Refusal?.Message);
        Assert.Equal("encounterZone:underground_depths", byZone.Value!.ZoneRef.Id);
        Assert.Equal("biome:underground", byZone.Value.BiomeRef.Id);
        Assert.Equal(DangerTier.High, byZone.Value.DangerTier);
        Assert.Equal(new LevelRange(3, 6), byZone.Value.LevelRange);

        var byBiome = await engine.ResolveAsync(BaseRequest(
            requestId: "req:enc-biomehint",
            sourceObjectRef: null,
            hints: new EncounterHints(Intent: "hunt", BiomeHint: "underground"),
            observation: new MapObservation(1, "Maps/Unknown", "fixture")));
        Assert.True(byBiome.Ok, byBiome.Refusal?.Message);
        Assert.Equal("encounterZone:underground_depths", byBiome.Value!.ZoneRef.Id);
        Assert.Equal("encounterDefinition:underground_hunt", byBiome.Value.DefinitionRef!.Id);

        var byTerrain = await engine.ResolveAsync(BaseRequest(
            requestId: "req:enc-terrain",
            sourceObjectRef: null,
            observation: new MapObservation(
                1, "Maps/All for One", "vcmi",
                Terrain: new MapTerrainObservation(Tags: new[] { "ridge", "rocks" }))));
        Assert.True(byTerrain.Ok, byTerrain.Refusal?.Message);
        Assert.Equal("encounterZone:hills_ridge", byTerrain.Value!.ZoneRef.Id);
    }

    [Fact]
    public async Task Resolve_engine_switch_and_determinism_and_scaling()
    {
        var engine = WorldForgeContentEngine.Create();

        var vcmi = await engine.ResolveAsync(BaseRequest(engineHint: "vcmi"));
        Assert.True(vcmi.Ok);
        Assert.Equal("vcmi", vcmi.Value!.Engine);

        var first = await engine.ResolveAsync(BaseRequest());
        var second = await engine.ResolveAsync(BaseRequest());
        Assert.Equal(first.Value!.SpecDigest, second.Value!.SpecDigest);
        Assert.Equal(first.Value.SeedRef, second.Value.SeedRef);

        var small = EncounterGroup.ComputeThreatBudget(DangerTier.Moderate, 1, 1);
        var big = EncounterGroup.ComputeThreatBudget(DangerTier.Moderate, 4, 5);
        Assert.True(big > small);
    }

    [Fact]
    public async Task Resolve_refuses_invalid_shapes_readably()
    {
        var engine = WorldForgeContentEngine.Create();

        var unknownZone = await engine.ResolveAsync(BaseRequest(
            hints: new EncounterHints(ZoneHint: "encounterZone:nope")));
        Assert.False(unknownZone.Ok);
        Assert.Equal("unknown_zone_hint", unknownZone.Refusal!.Code);

        var noParty = await engine.ResolveAsync(BaseRequest(party: Party(active: 0, levelMembers: 1) with
        {
            Members = new[] { new PartyMemberView("char-x", "protagonist", false, "player", "resting") },
        }));
        Assert.False(noParty.Ok);
        Assert.Equal("no_active_party_members", noParty.Refusal!.Code);

        var badIntent = await engine.ResolveAsync(BaseRequest(
            hints: new EncounterHints(Intent: "dance")));
        Assert.False(badIntent.Ok);
        Assert.Equal("invalid_encounter_intent", badIntent.Refusal!.Code);
    }
}
