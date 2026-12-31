using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>
/// Parity for blueprint reward-loot / battlefield / map-profile / qi suites:
/// exact grant arithmetic (xp 60/45, currency 25), grid growth, fallback
/// profiles, prose→preset mapping, deterministic field, authoring edits.
/// </summary>
public class RewardBattlefieldQiTests
{
    static PartyView Party(int activeCount = 2) => new(
        "party:1", "campaign:1", 3,
        new[]
        {
            new PartyMemberView("char-1", "protagonist", true, "player", "available"),
            new PartyMemberView("char-2", "companion", true, "ai", "available"),
            new PartyMemberView("char-3", "npcAlly", false, "ai", "resting"),
        }.Select((m, i) => i < activeCount ? m with { Active = true } : m with { Active = false }).ToArray(),
        ChatSessionId: "session:1",
        LeaderCharacterId: "char-1");

    static ForgeRewardResolutionRequest RewardRequest(
        string outcome = "victory", string seedRef = "seed:reward-fixed", PartyView? party = null, int? partyLevel = null) => new(
            "req:reward-1", "encounter:1", outcome, "sha256:spec-digest-fixture",
            party ?? Party(), SeedRef: seedRef, PartyLevel: partyLevel);

    [Fact]
    public async Task Victory_reward_grants_deterministic_xp_currency_items_flags()
    {
        var engine = WorldForgeContentEngine.Create();
        var a = await engine.ResolveRewardAsync(RewardRequest());
        var b = await engine.ResolveRewardAsync(RewardRequest());
        Assert.True(a.Ok, a.Refusal?.Message);
        Assert.Equal(a.Value!.RewardDigest, b.Value!.RewardDigest);

        var reward = a.Value;
        Assert.Equal("victory", reward.Outcome);
        Assert.Equal("resultPolicy:standard_victory", reward.ResultPolicyRef!.Id);
        Assert.Matches(@"^sha256:[0-9a-f]{64}$", reward.RewardDigest);

        var kinds = reward.Grants.Select(g => g.Kind).ToHashSet();
        Assert.Contains("xp", kinds);
        Assert.Contains("currency", kinds);
        Assert.Contains("item", kinds);
        Assert.Contains("flag", kinds);
        Assert.NotEmpty(reward.Rolls);

        // 2 active at level 1: xp = 30 + 15*2 = 60; currency = 15 + 5*2 = 25 (blueprint suite).
        Assert.Equal(60, reward.Grants.First(g => g.Kind == "xp").Amount);
        var currency = reward.Grants.First(g => g.Kind == "currency");
        Assert.Equal(25, currency.Amount);
        Assert.Equal("currency:gold", currency.CurrencyRef!.Id);
        Assert.Contains(reward.Grants, g => g.Kind == "item" && g.ItemRef!.Id == "item:healing_potion");
        Assert.Contains(reward.Grants, g => g.Kind == "flag" && g.Key == "encounter.victory");
        Assert.All(reward.Rolls, roll =>
        {
            Assert.True(roll.Value is >= 0 and < 1);
            Assert.StartsWith("loot", roll.Namespace);
            Assert.Equal("lootTable", roll.TableRef!.Kind);
        });
        Assert.Contains(reward.AutoFilled, e => e.Path == "resultPolicyRef");
        Assert.DoesNotContain(reward.AutoFilled, e => e.Path == "seedRef");

        var solo = await engine.ResolveRewardAsync(RewardRequest(party: Party(activeCount: 1)));
        Assert.Equal(45, solo.Value!.Grants.First(g => g.Kind == "xp").Amount);

        var otherSeed = await engine.ResolveRewardAsync(RewardRequest(seedRef: "seed:reward-b"));
        Assert.NotEqual(reward.RewardDigest, otherSeed.Value!.RewardDigest);
    }

    [Fact]
    public async Task Non_victory_outcomes_grant_nothing()
    {
        var engine = WorldForgeContentEngine.Create();
        foreach (var outcome in new[] { "defeat", "retreat", "surrender", "flee", "abandoned" })
        {
            var result = await engine.ResolveRewardAsync(RewardRequest(outcome));
            Assert.True(result.Ok, $"{outcome}: {result.Refusal?.Message}");
            Assert.Equal(outcome, result.Value!.Outcome);
            Assert.Empty(result.Value.Grants);
            Assert.Empty(result.Value.Rolls);
            Assert.NotNull(result.Value.ResultPolicyRef);
        }
        var defeat = await engine.ResolveRewardAsync(RewardRequest("defeat"));
        Assert.Equal("resultPolicy:standard_defeat", defeat.Value!.ResultPolicyRef!.Id);
        var retreat = await engine.ResolveRewardAsync(RewardRequest("retreat"));
        Assert.Equal("resultPolicy:no_reward", retreat.Value!.ResultPolicyRef!.Id);
    }

    [Fact]
    public async Task Loot_port_resolves_victory_only_and_validates_refs()
    {
        var engine = WorldForgeContentEngine.Create();
        var tableRef = new ContentRef("lootTable", "lootTable:common_cache", ContentStore.FixturePackPin.Version);
        var victory = await engine.ResolveLootAsync(new LootResolutionRequest(
            "req:loot-1", "campaign:1", new[] { tableRef }, "victory", SeedRef: "seed:loot-1"));
        Assert.True(victory.Ok, victory.Refusal?.Message);
        Assert.NotEmpty(victory.Value!.Grants);
        Assert.NotEmpty(victory.Value.Rolls);
        Assert.All(victory.Value.Rolls, r => Assert.Equal("loot", r.Namespace));

        var defeat = await engine.ResolveLootAsync(new LootResolutionRequest(
            "req:loot-2", "campaign:1", new[] { tableRef }, "defeat", SeedRef: "seed:loot-1"));
        Assert.True(defeat.Ok);
        Assert.Empty(defeat.Value!.Grants);

        var unknown = await engine.ResolveLootAsync(new LootResolutionRequest(
            "req:loot-3", "campaign:1",
            new[] { new ContentRef("lootTable", "lootTable:nope", ContentStore.FixturePackPin.Version) },
            "victory"));
        Assert.False(unknown.Ok);
        Assert.Equal("unknown_loot_table", unknown.Refusal!.Code);

        var badOutcome = await engine.ResolveLootAsync(new LootResolutionRequest(
            "req:loot-4", "campaign:1", new[] { tableRef }, "partied-out"));
        Assert.Equal("invalid_outcome", badOutcome.Refusal!.Code);
    }

    [Fact]
    public async Task Battlefield_picks_templates_grows_grid_and_is_deterministic()
    {
        var engine = WorldForgeContentEngine.Create();
        var version = ContentStore.FixturePackPin.Version;
        BattlefieldResolutionRequest Base(string id = "req:bf-1", int party = 2, int enemy = 4,
            ContentRef? zone = null, ContentRef? biome = null, BattlefieldHints? hints = null, ContentRef? template = null) =>
            new(id, party, enemy,
                EncounterId: "encounter:1", MapInstanceId: "map-1",
                ZoneRef: zone, BiomeRef: biome, SeedRef: "seed:bf-fixed", Hints: hints, TemplateRef: template);
        var forestDeep = new ContentRef("encounterZone", "encounterZone:forest_deep", version);

        var a = await engine.ResolveBattlefieldAsync(Base(zone: forestDeep));
        var b = await engine.ResolveBattlefieldAsync(Base(zone: forestDeep));
        Assert.True(a.Ok, a.Refusal?.Message);
        Assert.Equal(a.Value!.Digest, b.Value!.Digest);
        Assert.Equal("battlefieldTemplate:forest_clearing", a.Value.TemplateRef!.Id);
        Assert.Equal(5, a.Value.Grid.CellSizeFeet);
        Assert.Equal(12, a.Value.Grid.Width);
        Assert.Equal(9, a.Value.Grid.Height);
        Assert.Contains(a.Value.AutoFilled, e => e.Path == "templateRef");

        var large = await engine.ResolveBattlefieldAsync(Base("req:bf-large", party: 6, enemy: 12, zone: forestDeep));
        Assert.Equal(18, large.Value!.Grid.Width);
        Assert.Equal(15, large.Value.Grid.Height);

        var byBiome = await engine.ResolveBattlefieldAsync(Base(
            "req:bf-biome", biome: new ContentRef("biome", "biome:underground", version)));
        Assert.Equal("battlefieldTemplate:cavern_mouth", byBiome.Value!.TemplateRef!.Id);
        Assert.Equal(11, byBiome.Value.Grid.Width);

        var byTerrain = await engine.ResolveBattlefieldAsync(Base(
            "req:bf-terrain", hints: new BattlefieldHints(TerrainTags: new[] { "ridge", "rocks" })));
        Assert.Equal("battlefieldTemplate:hill_ridge", byTerrain.Value!.TemplateRef!.Id);

        var byExplicit = await engine.ResolveBattlefieldAsync(Base(
            "req:bf-explicit", zone: forestDeep,
            template: new ContentRef("battlefieldTemplate", "battlefieldTemplate:generic_field", version)));
        Assert.Equal("battlefieldTemplate:generic_field", byExplicit.Value!.TemplateRef!.Id);

        var fallback = await engine.ResolveBattlefieldAsync(Base("req:bf-fallback"));
        Assert.Equal("battlefieldTemplate:generic_field", fallback.Value!.TemplateRef!.Id);
        Assert.Contains(fallback.Value.AutoFilled, e => e.Path == "templateRef" && e.Strategy == AutoFillStrategy.PolicyFallback);

        var empty = await engine.ResolveBattlefieldAsync(Base("req:bf-empty", party: 0, enemy: 0, zone: forestDeep));
        Assert.False(empty.Ok);
        Assert.Equal("empty_battlefield", empty.Refusal!.Code);
    }

    [Fact]
    public async Task Map_profile_binding_fallback_and_time_scale()
    {
        var engine = WorldForgeContentEngine.Create();
        var ctx = new ContentResolutionContext("req:map-1", CampaignId: "campaign:1");

        var exact = await engine.ResolveMapProfileAsync("Maps/All for One", ctx);
        Assert.True(exact.Ok, exact.Refusal?.Message);
        Assert.Equal("mapProfile:all_for_one", exact.Value!.ProfileRef.Id);
        Assert.Empty(exact.Value.AutoFilled);

        var unknown = await engine.ResolveMapProfileAsync("Maps/Nowhere", ctx);
        Assert.Equal("mapProfile:generic_fallback", unknown.Value!.ProfileRef.Id);
        Assert.Contains(unknown.Value.AutoFilled, e => e.Path == "profileRef" && e.Strategy == AutoFillStrategy.PolicyFallback);

        var standard = await engine.ResolveMapTimeScaleAsync("Maps/All for One", ctx);
        Assert.Equal(1440, standard.Value!.MinutesPerDay);
        var swift = await engine.ResolveMapTimeScaleAsync("Maps/Adventures of Jared Haret", ctx);
        Assert.Equal(720, swift.Value!.MinutesPerDay);
        Assert.Equal(30, MapTimeScales.MinutesPerRound(swift.Value));

        var calendar = MapTimeScales.CalendarAt(1440 + 720, MapTimeScales.Standard);
        Assert.Equal(1, calendar.DayIndex);
        Assert.Equal(2, calendar.DayNumber);
        Assert.Equal(12, calendar.HourOfDay);
    }

    [Fact]
    public void Qi_density_prose_field_and_sites()
    {
        // Prose → preset (blueprint suite cases, Vietnamese phrases verbatim).
        Assert.Equal("barren", QiDensity.ResolveQiDensityPreset("nơi này khô cằn, hầu như không có gì").Value!.Id);
        Assert.Equal("rich", QiDensity.ResolveQiDensityPreset("Linh khí dày đặc, cỏ cây tốt tươi").Value!.Id);
        Assert.Equal("ordinary", QiDensity.ResolveQiDensityPreset("một nơi bình thường").Value!.Id);
        Assert.Equal("ordinary", QiDensity.ResolveQiDensityPreset("whatever the wind says").Value!.Id);

        var tile = QiDensity.TileQiLevelFor("ordinary", new[] { "spirit_vein" });
        Assert.Equal(1.5, tile.Value!.YieldMultiplier);
        Assert.Equal("rich", tile.Value.Level);

        // W3 provider table now reads the same catalogue (single source).
        Assert.Equal(240, QiZoneProvider.Presets[QiPresetId.Rich].Capacity);
        Assert.Equal(3, QiZoneProvider.Presets[QiPresetId.Blessed].YieldMultiplier);

        // Field determinism + bands.
        var seed = QiField.QiSeedFromString("map:all-for-one");
        var gridA = QiField.Grid(seed, 16, 16);
        var gridB = QiField.Grid(seed, 16, 16);
        Assert.Equal(gridA, gridB);
        Assert.Contains("absent", gridA);
        Assert.Equal("absent", QiField.BandForStrength(0.1));
        Assert.Equal("blessed", QiField.BandForStrength(0.9));
        Assert.Equal("ordinary", QiField.BandForStrength(0.55));

        var plain = QiField.CellAt(new QiFieldCellInput(seed, 3, 3, 16, 16));
        var veined = QiField.CellAt(new QiFieldCellInput(seed, 3, 3, 16, 16, VeinBonus: 0.5));
        Assert.Equal(plain.Value, veined.Value);
        Assert.True(veined.Strength > plain.Strength);

        // Sites: tile-anchored match grants tags + kind band; expired does not.
        var site = new QiSiteInstance("site-1", "spirit_spring", ZoneId: "zone-a", X: 5, Y: 2, Radius: 1, ExpiresAtTurn: 10);
        var inside = QiSites.ResolveStandingEnvironment(
            Array.Empty<string>(), null, new[] { site }, new HeroTileLike(5, ZoneId: "zone-a", Y: 2), nowTurn: 3);
        Assert.Equal("blessed", inside.FieldBand);
        Assert.Contains("water", inside.TerrainTags);
        Assert.Equal(1, inside.SiteTags["site:spirit_spring"]);

        var expired = QiSites.ResolveStandingEnvironment(
            Array.Empty<string>(), null, new[] { site }, new HeroTileLike(5, ZoneId: "zone-a", Y: 2), nowTurn: 10);
        Assert.Null(expired.FieldBand);
        Assert.Empty(expired.SiteTags);
    }

    [Fact]
    public async Task Audit_fixes_hostile_shapes_refuse_cells_return_theme_autofills()
    {
        // Major-1: wrong-typed title must refuse readably, never throw.
        var hostile = new JsonObject
        {
            ["id"] = "biome:bad",
            ["title"] = 123,
            ["aliases"] = new JsonArray(),
            ["tags"] = new JsonArray(),
            ["defaultDangerTier"] = "low",
            ["defaultLevelRange"] = new JsonObject { ["min"] = 1, ["max"] = 2 },
            ["battlefieldTemplateRef"] = new JsonObject { ["kind"] = "battlefieldTemplate", ["id"] = "battlefieldTemplate:generic_field", ["version"] = "0.1.0" },
            ["mapProfileRefs"] = new JsonArray(),
            ["encounterZoneRefs"] = new JsonArray(),
        };
        var errors = ContentValidation.ValidateDocument("biome", "biome:bad", hostile);
        Assert.Contains(errors, e => e.Contains("title: required non-empty string"));

        // Authoring title edit with numeric value refuses by name.
        var engine = WorldForgeContentEngine.Create();
        var pin = ContentStore.FixturePackPin;
        var badPlan = new ContentEditPlan(pin, pin.Digest, new[]
        {
            new ContentEdit("replace", "/documents/biome/biome:temperate_forest/title", JsonValue.Create(42)),
        });
        var badPreview = await engine.PreviewEditAsync(badPlan, new OperationContext("req:audit-1", OperationSource.GmMachine));
        Assert.False(badPreview.Ok);
        Assert.Equal("invalid_content_edit", badPreview.Refusal!.Code);

        // Major-2: forest_clearing template cells survive into the resolution.
        var version = pin.Version;
        var battlefield = await engine.ResolveBattlefieldAsync(new BattlefieldResolutionRequest(
            "req:audit-bf", 2, 4, EncounterId: "encounter:1",
            ZoneRef: new ContentRef("encounterZone", "encounterZone:forest_deep", version),
            SeedRef: "seed:bf-fixed"));
        Assert.True(battlefield.Ok, battlefield.Refusal?.Message);
        Assert.Equal(4, battlefield.Value!.Grid.Cells!.Count);
        Assert.Contains(battlefield.Value.Grid.Cells, c => c.Terrain == "difficult" && c.Cover == "standard");

        // Minor-3: whitespace theme auto-fills generic-fantasy instead of refusing.
        var themed = await engine.ResolveWorldAsync(
            new WorldPreset("ThemeLess March", "  "),
            new ContentResolutionContext("req:audit-theme", CampaignId: "campaign:1", SeedRef: "seed:theme"));
        Assert.True(themed.Ok, themed.Refusal?.Message);
        Assert.Contains(themed.Value!.AutoFilled, a => a.Path == "theme" && a.Strategy == AutoFillStrategy.RulesDefault);

        // Minor-4: observation without mapRef auto-fills and resolves via fallback profile.
        var encounter = await engine.ResolveAsync(new ForgeEncounterResolutionRequest(
            "req:audit-obs", "event_trigger",
            new FsmSnapshot(SchemaVersion: 1, CampaignId: "campaign:1", CampaignState: FsmCampaignState.Active),
            Party(),
            MapObservation: new MapObservation(1, null, "fixture")));
        Assert.True(encounter.Ok, encounter.Refusal?.Message);
        Assert.Contains(encounter.Value!.AutoFilled, a => a.Path == "mapObservation.mapRef");
    }

    [Fact]
    public async Task Authoring_preview_apply_undo_roundtrip()
    {
        var engine = WorldForgeContentEngine.Create();
        var pin = ContentStore.FixturePackPin;
        var plan = new ContentEditPlan(pin, pin.Digest, new[]
        {
            new ContentEdit("replace", "/documents/biome/biome:temperate_forest/data/defaultDangerTier", JsonValue.Create("moderate")),
        });
        var preview = await engine.PreviewEditAsync(plan, new OperationContext("req:edit-1", OperationSource.GmMachine));
        Assert.True(preview.Ok, preview.Refusal?.Message);
        Assert.Equal(pin.Digest, preview.Value!.BaseDigest);
        Assert.NotEqual(pin.Digest, preview.Value.PreviewDigest);
        Assert.Contains("/documents/biome/biome:temperate_forest/data/defaultDangerTier", preview.Value.ChangedPaths);

        var applied = await engine.ApplyEditAsync(plan, preview.Value.PreviewDigest,
            new OperationContext("req:edit-2", OperationSource.GmMachine));
        Assert.True(applied.Ok, applied.Refusal?.Message);
        Assert.Equal(MutationStatus.Committed, applied.Status);
        Assert.Equal("0.1.1", applied.Value!.Version);

        var now = await engine.ReadDocumentAsync(new ContentRef("biome", "biome:temperate_forest", "0.1.1"));
        Assert.Equal("moderate", ((JsonObject)now.Value!.Data!)["defaultDangerTier"]!.GetValue<string>());

        var undo = await engine.UndoLastEditAsync(new OperationContext("req:edit-3", OperationSource.GmMachine));
        Assert.True(undo.Ok);
        Assert.Equal("0.1.0", undo.Value!.Version);

        var stalePlan = new ContentEditPlan(pin, pin.Digest, Array.Empty<ContentEdit>());
        var stalePreview = await engine.PreviewEditAsync(stalePlan, new OperationContext("req:edit-4", OperationSource.GmMachine));
        Assert.True(stalePreview.Ok);
    }
}
