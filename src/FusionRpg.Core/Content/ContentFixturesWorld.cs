using System.Text.Json.Nodes;

namespace FusionRpg.Core.Content;

/// <summary>Fixture pack v0 world content (blueprint `fixture-world.ts`).</summary>
public static partial class ContentFixtures
{
    /// <summary>Blueprint `NON_VICTORY_OUTCOMES`.</summary>
    public static readonly IReadOnlyList<string> NonVictoryOutcomes =
        new[] { "defeat", "retreat", "surrender", "flee", "abandoned" };

    static FixtureDocumentSeed WSeed(string kind, string id, string title, JsonObject data) =>
        new(kind, id, data, title, 1);

    static JsonObject MonsterPoolEntry(string kind, string id, string version, int weight, int min, int max) =>
        J.Obj(("monsterRef", J.Ref(kind, id, version)), ("weight", J.N(weight)), ("minCount", J.N(min)), ("maxCount", J.N(max)));

    static JsonObject EncounterDefinition(string id, string title, string intent, string engine, string[] tags,
        string[] zoneIds, string[] biomeIds, string battlefieldId, string[] lootIds, int weight, string version)
    {
        var data = J.Obj(
            ("id", J.S(id)), ("title", J.S(title)), ("intent", J.S(intent)), ("engine", J.S(engine)),
            ("tags", J.Strs(tags)),
            ("zoneRefs", J.Arr(zoneIds.Select(z => (JsonNode?)J.Ref("encounterZone", z, version)).ToArray())),
            ("biomeRefs", J.Arr(biomeIds.Select(b => (JsonNode?)J.Ref("biome", b, version)).ToArray())),
            ("battlefieldTemplateRef", J.Ref("battlefieldTemplate", battlefieldId, version)),
            ("resultPolicyRef", J.Ref("resultPolicy", "resultPolicy:standard_victory", version)),
            ("lootTableRefs", J.Arr(lootIds.Select(l => (JsonNode?)J.Ref("lootTable", l, version)).ToArray())),
            ("weight", J.N(weight)));
        return data;
    }

    static JsonObject EncounterZone(string id, string title, string biomeId, string version, string dangerTier,
        int lvlMin, int lvlMax, string[] tags, string[] sourceObjects, JsonObject[] pool,
        string defaultDefId, string[] defIds, string battlefieldId, string[] lootIds) =>
        J.Obj(
            ("id", J.S(id)), ("title", J.S(title)),
            ("biomeRef", J.Ref("biome", biomeId, version)),
            ("dangerTier", J.S(dangerTier)),
            ("levelRange", J.Range(lvlMin, lvlMax)),
            ("tags", J.Strs(tags)),
            ("sourceObjectRefs", J.Strs(sourceObjects)),
            ("monsterPool", J.Arr(pool)),
            ("defaultEncounterDefinitionRef", J.Ref("encounterDefinition", defaultDefId, version)),
            ("encounterDefinitionRefs", J.Arr(defIds.Select(d => (JsonNode?)J.Ref("encounterDefinition", d, version)).ToArray())),
            ("battlefieldTemplateRef", J.Ref("battlefieldTemplate", battlefieldId, version)),
            ("lootTableRefs", J.Arr(lootIds.Select(l => (JsonNode?)J.Ref("lootTable", l, version)).ToArray())));

    static JsonObject Biome(string id, string title, string[] aliases, string[] tags, string dangerTier,
        int lvlMin, int lvlMax, string battlefieldId, string[] mapProfileIds, string[] zoneIds, string[] terrainTags, string version) =>
        J.Obj(
            ("id", J.S(id)), ("title", J.S(title)), ("aliases", J.Strs(aliases)), ("tags", J.Strs(tags)),
            ("defaultDangerTier", J.S(dangerTier)), ("defaultLevelRange", J.Range(lvlMin, lvlMax)),
            ("battlefieldTemplateRef", J.Ref("battlefieldTemplate", battlefieldId, version)),
            ("mapProfileRefs", J.Arr(mapProfileIds.Select(m => (JsonNode?)J.Ref("mapProfile", m, version)).ToArray())),
            ("encounterZoneRefs", J.Arr(zoneIds.Select(z => (JsonNode?)J.Ref("encounterZone", z, version)).ToArray())),
            ("terrainTags", J.Strs(terrainTags)));

    public static IReadOnlyList<FixtureDocumentSeed> CreateFixtureWorldSeeds(string version = FixturePackVersion)
    {
        var seeds = new List<FixtureDocumentSeed>();
        void Add(string kind, string id, string title, JsonObject data) => seeds.Add(WSeed(kind, id, title, data));
        void Def(string id, string title, JsonObject data) => Add("encounterDefinition", id, title, data);

        Def("encounterDefinition:forest_hunt", "Forest Hunt", EncounterDefinition(
            "encounterDefinition:forest_hunt", "Forest Hunt", "hunt", "rpg", new[] { "forest", "hunt" },
            new[] { "encounterZone:forest_road", "encounterZone:forest_deep" }, new[] { "biome:temperate_forest" },
            "battlefieldTemplate:forest_clearing", new[] { "lootTable:common_cache" }, 50, version));
        Def("encounterDefinition:forest_ambush", "Forest Ambush", EncounterDefinition(
            "encounterDefinition:forest_ambush", "Forest Ambush", "ambush", "rpg", new[] { "forest", "ambush" },
            new[] { "encounterZone:forest_deep" }, new[] { "biome:temperate_forest" },
            "battlefieldTemplate:forest_clearing", new[] { "lootTable:common_cache", "lootTable:bandit_purse" }, 40, version));
        Def("encounterDefinition:forest_travel", "Forest Travel", EncounterDefinition(
            "encounterDefinition:forest_travel", "Forest Travel", "travel", "rpg", new[] { "forest", "travel" },
            new[] { "encounterZone:forest_road" }, new[] { "biome:temperate_forest" },
            "battlefieldTemplate:forest_clearing", new[] { "lootTable:common_cache" }, 30, version));
        Def("encounterDefinition:hills_raid", "Hills Raid", EncounterDefinition(
            "encounterDefinition:hills_raid", "Hills Raid", "ambush", "rpg", new[] { "hills", "raid" },
            new[] { "encounterZone:hills_ridge" }, new[] { "biome:temperate_hills" },
            "battlefieldTemplate:hill_ridge", new[] { "lootTable:common_cache", "lootTable:orc_warband" }, 45, version));
        Def("encounterDefinition:underground_hunt", "Underground Hunt", EncounterDefinition(
            "encounterDefinition:underground_hunt", "Underground Hunt", "hunt", "rpg", new[] { "underground", "hunt" },
            new[] { "encounterZone:underground_depths" }, new[] { "biome:underground" },
            "battlefieldTemplate:cavern_mouth", new[] { "lootTable:underground_hoard" }, 50, version));
        Def("encounterDefinition:plains_travel", "Plains Travel", EncounterDefinition(
            "encounterDefinition:plains_travel", "Plains Travel", "travel", "rpg", new[] { "plains", "travel" },
            new[] { "encounterZone:plains_crossroads" }, new[] { "biome:temperate_plains" },
            "battlefieldTemplate:generic_field", new[] { "lootTable:common_cache", "lootTable:bandit_purse" }, 40, version));
        Def("encounterDefinition:vcmi_border_battle", "VCMI Border Battle", EncounterDefinition(
            "encounterDefinition:vcmi_border_battle", "VCMI Border Battle", "story", "vcmi", new[] { "hills", "garrison", "border", "vcmi" },
            new[] { "encounterZone:border_garrison" }, new[] { "biome:temperate_hills" },
            "battlefieldTemplate:hill_ridge", new[] { "lootTable:orc_warband" }, 30, version));

        foreach (var intent in new[] { "story", "travel", "hunt", "ambush" })
        {
            var id = $"encounterDefinition:generic_{intent}";
            var title = $"Generic {char.ToUpperInvariant(intent[0])}{intent[1..]} Encounter";
            var data = J.Obj(
                ("id", J.S(id)), ("title", J.S(title)), ("intent", J.S(intent)), ("engine", J.S("rpg")),
                ("tags", J.Strs("generic", intent)),
                ("battlefieldTemplateRef", J.Ref("battlefieldTemplate", "battlefieldTemplate:generic_field", version)),
                ("resultPolicyRef", J.Ref("resultPolicy", "resultPolicy:standard_victory", version)),
                ("lootTableRefs", J.Arr(J.Ref("lootTable", "lootTable:common_cache", version))),
                ("weight", J.N(10)));
            seeds.Add(WSeed("encounterDefinition", id, title, data));
        }

        void Zone(string id, string title, JsonObject data) => Add("encounterZone", id, title, data);

        Zone("encounterZone:forest_road", "Forest Road", EncounterZone(
            "encounterZone:forest_road", "Forest Road", "biome:temperate_forest", version, "low", 1, 3,
            new[] { "forest", "road", "patrol", "ambush", "temperate" },
            new[] { "object:roadside_wolves", "object:forest_bandits" },
            new[] {
                MonsterPoolEntry("monster", "monster:goblin", version, 45, 1, 3),
                MonsterPoolEntry("npc", "npc:bandit", version, 35, 1, 2),
                MonsterPoolEntry("monster", "monster:wolf", version, 20, 1, 2),
            },
            "encounterDefinition:forest_hunt",
            new[] { "encounterDefinition:forest_hunt", "encounterDefinition:forest_travel", "encounterDefinition:forest_ambush" },
            "battlefieldTemplate:forest_clearing", new[] { "lootTable:common_cache", "lootTable:bandit_purse" }));

        Zone("encounterZone:forest_deep", "Deep Forest", EncounterZone(
            "encounterZone:forest_deep", "Deep Forest", "biome:temperate_forest", version, "moderate", 2, 4,
            new[] { "forest", "deep", "ambush", "goblin", "temperate" },
            new[] { "object:goblin_camp", "object:deep_woods_lair" },
            new[] {
                MonsterPoolEntry("monster", "monster:goblin", version, 40, 2, 4),
                MonsterPoolEntry("monster", "monster:wolf", version, 25, 1, 3),
                MonsterPoolEntry("monster", "monster:orc_brute", version, 15, 1, 1),
                MonsterPoolEntry("npc", "npc:bandit", version, 20, 1, 2),
            },
            "encounterDefinition:forest_ambush",
            new[] { "encounterDefinition:forest_ambush", "encounterDefinition:forest_hunt" },
            "battlefieldTemplate:forest_clearing", new[] { "lootTable:common_cache", "lootTable:bandit_purse" }));

        Zone("encounterZone:hills_ridge", "Hills Ridge", EncounterZone(
            "encounterZone:hills_ridge", "Hills Ridge", "biome:temperate_hills", version, "moderate", 2, 5,
            new[] { "hills", "ridge", "patrol", "raid", "temperate" },
            new[] { "object:orc_raiders", "object:hills_warband" },
            new[] {
                MonsterPoolEntry("monster", "monster:wolf", version, 25, 1, 3),
                MonsterPoolEntry("monster", "monster:goblin", version, 20, 1, 3),
                MonsterPoolEntry("monster", "monster:orc_brute", version, 35, 1, 2),
                MonsterPoolEntry("npc", "npc:bandit", version, 20, 1, 2),
            },
            "encounterDefinition:hills_raid",
            new[] { "encounterDefinition:hills_raid", "encounterDefinition:generic_hunt" },
            "battlefieldTemplate:hill_ridge", new[] { "lootTable:common_cache", "lootTable:orc_warband" }));

        Zone("encounterZone:border_garrison", "Border Garrison", EncounterZone(
            "encounterZone:border_garrison", "Border Garrison", "biome:temperate_hills", version, "high", 3, 5,
            new[] { "hills", "garrison", "border", "vcmi" },
            new[] { "object:border_garrison" },
            new[] {
                MonsterPoolEntry("monster", "monster:orc_brute", version, 65, 1, 2),
                MonsterPoolEntry("npc", "npc:bandit", version, 35, 1, 2),
            },
            "encounterDefinition:vcmi_border_battle",
            new[] { "encounterDefinition:vcmi_border_battle" },
            "battlefieldTemplate:hill_ridge", new[] { "lootTable:orc_warband" }));

        Zone("encounterZone:underground_depths", "Underground Depths", EncounterZone(
            "encounterZone:underground_depths", "Underground Depths", "biome:underground", version, "high", 3, 6,
            new[] { "underground", "cave", "depths", "dark" },
            new[] { "object:cave_tunnel", "object:underground_gate" },
            new[] {
                MonsterPoolEntry("monster", "monster:giant_spider", version, 30, 1, 2),
                MonsterPoolEntry("monster", "monster:goblin", version, 20, 1, 3),
                MonsterPoolEntry("monster", "monster:orc_brute", version, 50, 1, 2),
            },
            "encounterDefinition:underground_hunt",
            new[] { "encounterDefinition:underground_hunt", "encounterDefinition:generic_hunt" },
            "battlefieldTemplate:cavern_mouth", new[] { "lootTable:underground_hoard" }));

        Zone("encounterZone:plains_crossroads", "Plains Crossroads", EncounterZone(
            "encounterZone:plains_crossroads", "Plains Crossroads", "biome:temperate_plains", version, "low", 1, 3,
            new[] { "plains", "road", "travel", "patrol" },
            new[] { "object:plains_bandits", "object:roadside_wolves" },
            new[] {
                MonsterPoolEntry("npc", "npc:bandit", version, 45, 1, 2),
                MonsterPoolEntry("monster", "monster:wolf", version, 35, 1, 2),
                MonsterPoolEntry("monster", "monster:goblin", version, 20, 1, 3),
            },
            "encounterDefinition:plains_travel",
            new[] { "encounterDefinition:plains_travel", "encounterDefinition:generic_hunt" },
            "battlefieldTemplate:generic_field", new[] { "lootTable:common_cache", "lootTable:bandit_purse" }));

        void BiomeSeed(string id, string title, JsonObject data) => Add("biome", id, title, data);

        BiomeSeed("biome:temperate_forest", "Temperate Forest", Biome(
            "biome:temperate_forest", "Temperate Forest",
            new[] { "temperate forest", "temperate_forest", "forest", "woodland", "woods" },
            new[] { "forest", "temperate", "woodland", "outdoor" }, "low", 1, 3,
            "battlefieldTemplate:forest_clearing", new[] { "mapProfile:all_for_one" },
            new[] { "encounterZone:forest_road", "encounterZone:forest_deep" },
            new[] { "trees", "underbrush", "dirt_path", "clearing" }, version));
        BiomeSeed("biome:temperate_hills", "Temperate Hills", Biome(
            "biome:temperate_hills", "Temperate Hills",
            new[] { "temperate hills", "temperate_hills", "hills", "hill country", "highlands" },
            new[] { "hills", "temperate", "outdoor", "ridge" }, "moderate", 2, 5,
            "battlefieldTemplate:hill_ridge", new[] { "mapProfile:all_for_one" },
            new[] { "encounterZone:hills_ridge", "encounterZone:border_garrison" },
            new[] { "slope", "rocks", "scrub", "ridge" }, version));
        BiomeSeed("biome:underground", "Underground Caverns", Biome(
            "biome:underground", "Underground Caverns",
            new[] { "underground", "cavern", "cave", "caves", "depths", "underground caverns" },
            new[] { "underground", "cave", "subterranean", "dark" }, "high", 3, 6,
            "battlefieldTemplate:cavern_mouth", Array.Empty<string>(),
            new[] { "encounterZone:underground_depths" },
            new[] { "cave_floor", "stalagmites", "dark" }, version));
        BiomeSeed("biome:temperate_plains", "Temperate Plains", Biome(
            "biome:temperate_plains", "Temperate Plains",
            new[] { "temperate plains", "temperate_plains", "plains", "meadow", "grassland", "open field" },
            new[] { "plains", "temperate", "outdoor", "road" }, "low", 1, 3,
            "battlefieldTemplate:generic_field", Array.Empty<string>(),
            new[] { "encounterZone:plains_crossroads" },
            new[] { "grass", "road", "open_field" }, version));

        var allForOneBindings = new[]
        {
            ("object:roadside_wolves", "encounterZone:forest_road"),
            ("object:forest_bandits", "encounterZone:forest_road"),
            ("object:goblin_camp", "encounterZone:forest_deep"),
            ("object:deep_woods_lair", "encounterZone:forest_deep"),
            ("object:orc_raiders", "encounterZone:hills_ridge"),
            ("object:hills_warband", "encounterZone:hills_ridge"),
            ("object:border_garrison", "encounterZone:border_garrison"),
        };
        JsonArray Bindings(IEnumerable<(string, string)> rows) =>
            J.Arr(rows.Select(b => (JsonNode?)J.Obj(
                ("sourceObjectRef", J.S(b.Item1)), ("zoneRef", J.Ref("encounterZone", b.Item2, version)))).ToArray());

        var allForOneZoneIds = new[]
        {
            "encounterZone:forest_road", "encounterZone:forest_deep",
            "encounterZone:hills_ridge", "encounterZone:border_garrison",
        };

        Add("mapProfile", "mapProfile:all_for_one", "All for One — Frontier Map Profile", J.Obj(
            ("id", J.S("mapProfile:all_for_one")), ("title", J.S("All for One — Frontier Map Profile")),
            ("mapRef", J.S("Maps/All for One")), ("mapRefAliases", J.Strs("maps/all for one")),
            ("fallback", J.B(false)),
            ("biomeRefs", J.Arr(J.Ref("biome", "biome:temperate_forest", version), J.Ref("biome", "biome:temperate_hills", version))),
            ("zoneRefs", J.Arr(allForOneZoneIds.Select(z => (JsonNode?)J.Ref("encounterZone", z, version)).ToArray())),
            ("defaultZoneRef", J.Ref("encounterZone", "encounterZone:forest_road", version)),
            ("objectZoneBindings", Bindings(allForOneBindings))));

        Add("mapProfile", "mapProfile:jared_haret", "Adventures of Jared Haret — Swift Map Profile", J.Obj(
            ("id", J.S("mapProfile:jared_haret")), ("title", J.S("Adventures of Jared Haret — Swift Map Profile")),
            ("mapRef", J.S("Maps/Adventures of Jared Haret")), ("fallback", J.B(false)), ("minutesPerDay", J.N(720)),
            ("biomeRefs", new JsonArray()),
            ("zoneRefs", J.Arr(allForOneZoneIds.Select(z => (JsonNode?)J.Ref("encounterZone", z, version)).ToArray())),
            ("defaultZoneRef", J.Ref("encounterZone", "encounterZone:forest_road", version)),
            ("objectZoneBindings", Bindings(allForOneBindings))));

        var genericBindings = allForOneBindings.Concat(new[]
        {
            ("object:cave_tunnel", "encounterZone:underground_depths"),
            ("object:underground_gate", "encounterZone:underground_depths"),
            ("object:plains_bandits", "encounterZone:plains_crossroads"),
        });

        Add("mapProfile", "mapProfile:generic_fallback", "Generic Map Profile (fallback)", J.Obj(
            ("id", J.S("mapProfile:generic_fallback")), ("title", J.S("Generic Map Profile (fallback)")),
            ("mapRef", J.S("*")), ("fallback", J.B(true)),
            ("biomeRefs", J.Arr(
                J.Ref("biome", "biome:temperate_forest", version), J.Ref("biome", "biome:temperate_hills", version),
                J.Ref("biome", "biome:underground", version), J.Ref("biome", "biome:temperate_plains", version))),
            ("zoneRefs", J.Arr(
                new[]
                {
                    "encounterZone:forest_road", "encounterZone:forest_deep", "encounterZone:hills_ridge",
                    "encounterZone:border_garrison", "encounterZone:underground_depths", "encounterZone:plains_crossroads",
                }.Select(z => (JsonNode?)J.Ref("encounterZone", z, version)).ToArray())),
            ("defaultZoneRef", J.Ref("encounterZone", "encounterZone:forest_road", version)),
            ("objectZoneBindings", Bindings(genericBindings))));

        return seeds;
    }
}
