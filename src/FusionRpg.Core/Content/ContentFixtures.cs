using System.Text.Json.Nodes;

namespace FusionRpg.Core.Content;

/// <summary>Tiny JsonNode builders for fixture data (keeps ported literals readable).</summary>
internal static class J
{
    public static JsonObject Obj(params (string Key, JsonNode? Value)[] entries)
    {
        var obj = new JsonObject();
        foreach (var (key, value) in entries) obj[key] = value;
        return obj;
    }

    public static JsonArray Arr(params JsonNode?[] items)
    {
        var arr = new JsonArray();
        foreach (var item in items) arr.Add(item);
        return arr;
    }

    public static JsonArray Strs(params string[] items) => Arr(items.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray());

    public static JsonValue S(string value) => JsonValue.Create(value)!;
    public static JsonValue N(int value) => JsonValue.Create(value)!;
    public static JsonValue B(bool value) => JsonValue.Create(value)!;

    /// <summary>Content ref literal `{kind,id,version}` (blueprint `ref()` helper).</summary>
    public static JsonObject Ref(string kind, string id, string version) =>
        Obj(("kind", S(kind)), ("id", S(id)), ("version", S(version)));

    public static JsonObject Range(int min, int max) => Obj(("min", N(min)), ("max", N(max)));
}

/// <summary>
/// Built-in deterministic fixture pack v0 (blueprint `fixture-*.ts`): hand-authored
/// ids/numbers, no copied external text; references are content-local and
/// re-bound against the active snapshot by resolvers.
/// </summary>
public static partial class ContentFixtures
{
    public const string FixturePackId = "pack:dss-world-forge-fixture-v0";
    public const string FixturePackVersion = "0.1.0";
    public const string FixturePackLicense =
        "CC-BY-4.0 OR AGPL-3.0-only (original fixture content authored for Dynamic Story Studio)";
    public const string FixturePackProvenance =
        "Built-in deterministic fixture content pack v0 (hand-authored ids/numbers for world-forge-engine; no external bestiary text)";

    public static IReadOnlyList<FixtureDocumentSeed> CreateFixturePackSeeds(string version = FixturePackVersion) =>
        CreateFixtureBaseSeeds(version).Concat(CreateFixtureWorldSeeds(version)).ToArray();

    static FixtureDocumentSeed Seed(string kind, string id, string title, JsonObject data) =>
        new(kind, id, data, title, 1);

    static JsonObject StatBlock(int level, int hp, int ac, int speed, int perception,
        int fort, int reflex, int will, int str, int dex, int con, int intel, int wis, int cha,
        string size, string[] traits, JsonArray strikes, JsonObject special, JsonArray? otherSpeeds = null)
    {
        var block = J.Obj(
            ("level", J.N(level)), ("hp", J.N(hp)), ("ac", J.N(ac)), ("speedFeet", J.N(speed)));
        if (otherSpeeds is not null) block["otherSpeeds"] = otherSpeeds;
        block["perception"] = J.N(perception);
        block["saves"] = J.Obj(("fortitude", J.N(fort)), ("reflex", J.N(reflex)), ("will", J.N(will)));
        block["abilities"] = J.Obj(
            ("str", J.N(str)), ("dex", J.N(dex)), ("con", J.N(con)),
            ("int", J.N(intel)), ("wis", J.N(wis)), ("cha", J.N(cha)));
        block["size"] = J.S(size);
        block["traits"] = J.Strs(traits);
        block["strikes"] = strikes;
        block["specialAbilities"] = J.Arr(special);
        return block;
    }

    static JsonObject Strike(string name, string attackType, int bonus, string[] traits, string formula, string damageType, JsonObject? range = null)
    {
        var strike = J.Obj(
            ("name", J.S(name)), ("attackType", J.S(attackType)), ("attackBonus", J.N(bonus)),
            ("traits", J.Strs(traits)));
        if (range is not null) strike["range"] = range;
        strike["damage"] = J.Arr(J.Obj(("formula", J.S(formula)), ("type", J.S(damageType))));
        return strike;
    }

    static JsonObject Special(string name, string description) =>
        J.Obj(("name", J.S(name)), ("description", J.S(description)), ("automation", J.S("text")));

    static JsonObject Monster(string id, string title, int level, int threatCost, int baseCount, int minCount, int maxCount,
        string[] tags, string creatureType, JsonObject statBlock, JsonObject? extra = null)
    {
        var monster = J.Obj(
            ("id", J.S(id)), ("title", J.S(title)), ("level", J.N(level)), ("threatCost", J.N(threatCost)),
            ("baseCount", J.N(baseCount)), ("minCount", J.N(minCount)), ("maxCount", J.N(maxCount)),
            ("tags", J.Strs(tags)), ("creatureType", J.S(creatureType)), ("statBlock", statBlock));
        if (extra is not null)
        {
            foreach (var (key, value) in extra) monster[key] = value?.DeepCloneCompat();
        }
        return monster;
    }

    public static IReadOnlyList<FixtureDocumentSeed> CreateFixtureBaseSeeds(string version = FixturePackVersion)
    {
        var seeds = new List<FixtureDocumentSeed>();
        void Add(string kind, string id, string title, JsonObject data) => seeds.Add(Seed(kind, id, title, data));

        void Item(string id, string title, string rarity, string kind, int value) =>
            Add("item", id, title, J.Obj(
                ("id", J.S(id)), ("title", J.S(title)), ("rarity", J.S(rarity)), ("kind", J.S(kind)), ("value", J.N(value))));

        Item("item:healing_potion", "Healing Potion", "common", "consumable", 8);
        Item("item:wolf_pelt", "Wolf Pelt", "common", "loot", 5);
        Item("item:iron_scrap", "Iron Scrap", "common", "loot", 3);
        Item("item:orc_tusk", "Orc Tusk", "uncommon", "loot", 6);

        Add("currency", "currency:gold", "Gold", J.Obj(
            ("id", J.S("currency:gold")), ("title", J.S("Gold")), ("symbol", J.S("gp"))));

        void Option(string kind, string id, string title, string[] aliases, string[] tags,
            string? description = null, (string Kind, string Id)[]? suggested = null)
        {
            var data = J.Obj(
                ("id", J.S(id)), ("title", J.S(title)), ("aliases", J.Strs(aliases)), ("tags", J.Strs(tags)));
            if (description is not null) data["description"] = J.S(description);
            if (suggested is not null)
                data["suggestedBackgroundRefs"] = J.Arr(suggested.Select(s => (JsonNode?)J.Ref(s.Kind, s.Id, version)).ToArray());
            Add(kind, id, title, data);
        }

        Option("ancestry", "ancestry:human", "Human", new[] { "human", "humans", "versatile" }, new[] { "versatile", "adaptive" }, "Adaptable frontier settlers.");
        Option("ancestry", "ancestry:elf", "Elf", new[] { "elf", "elven", "wood elf" }, new[] { "woodland", "perceptive" }, "Long-lived woodland kin with keen senses.");
        Option("ancestry", "ancestry:dwarf", "Dwarf", new[] { "dwarf", "dwarven", "mountain dwarf" }, new[] { "mountain", "stout" }, "Stonewise delvers and craftsfolk.");

        Option("class", "class:fighter", "Fighter", new[] { "fighter", "warrior", "soldier", "knight" }, new[] { "martial", "frontline" },
            suggested: new[] {("background", "background:soldier")});
        Option("class", "class:ranger", "Ranger", new[] { "ranger", "hunter", "tracker", "archer" }, new[] { "woodland", "ranged", "scout" },
            suggested: new[] {("background", "background:scout")});
        Option("class", "class:rogue", "Rogue", new[] { "rogue", "thief", "scoundrel" }, new[] { "stealth", "skirmish" },
            suggested: new[] {("background", "background:scout")});
        Option("class", "class:wizard", "Wizard", new[] { "wizard", "mage", "scholar", "spellcaster" }, new[] { "arcane", "spellcaster" },
            suggested: new[] {("background", "background:scholar")});

        Option("background", "background:scout", "Scout", new[] { "scout", "trailblazer", "outlander", "guide" }, new[] { "forest", "hills" });
        Option("background", "background:soldier", "Soldier", new[] { "soldier", "mercenary", "guard", "veteran" }, new[] { "military" });
        Option("background", "background:scholar", "Scholar", new[] { "scholar", "sage", "acolyte", "student" }, new[] { "arcane", "lore" });
        Option("background", "background:outlander", "Outlander", new[] { "outlander", "wanderer", "pilgrim" }, new[] { "frontier" });

        Add("monster", "monster:goblin", "Goblin", Monster("monster:goblin", "Goblin", 1, 8, 2, 1, 4,
            new[] { "goblinoid", "forest", "hills", "temperate" }, "humanoid",
            StatBlock(1, 16, 17, 25, 5, 4, 7, 3, 1, 3, 0, -1, 1, -1, "small", new[] { "goblinoid", "humanoid" },
                J.Arr(Strike("Notched Blade", "melee", 7, new[] { "agile", "finesse" }, "1d6+1", "slashing")),
                Special("Goblin Scuttle", "Steps aside after an ally engages a nearby foe."))));

        Add("monster", "monster:wolf", "Wolf", Monster("monster:wolf", "Wolf", 1, 10, 1, 1, 3,
            new[] { "beast", "forest", "hills", "temperate" }, "animal",
            StatBlock(1, 18, 16, 35, 5, 6, 7, 4, 2, 3, 1, -2, 2, -2, "medium", new[] { "animal" },
                J.Arr(Strike("Jaws", "melee", 6, new[] { "finesse" }, "1d6+2", "piercing")),
                Special("Pack Attack", "Hits harder against a foe already engaged by an ally."))));

        Add("monster", "monster:orc_brute", "Orc Brute", Monster("monster:orc_brute", "Orc Brute", 3, 18, 1, 1, 2,
            new[] { "orc", "hills", "underground", "brute" }, "humanoid",
            StatBlock(3, 45, 18, 25, 6, 10, 6, 7, 4, 0, 2, -1, 1, 0, "medium", new[] { "humanoid", "orc" },
                J.Arr(Strike("Greataxe", "melee", 10, new[] { "shove" }, "1d12+4", "slashing")),
                Special("Brute Charge", "Charges through a line to shove a foe aside."))));

        Add("monster", "monster:giant_spider", "Giant Spider", Monster("monster:giant_spider", "Giant Spider", 2, 12, 1, 1, 2,
            new[] { "beast", "underground", "cave" }, "vermin",
            StatBlock(2, 28, 17, 25, 7, 8, 9, 5, 2, 3, 1, -2, 1, -2, "medium", new[] { "beast" },
                J.Arr(
                    Strike("Fangs", "melee", 8, new[] { "finesse" }, "1d8+2", "piercing"),
                    Strike("Web Spinner", "ranged", 7, new[] { "reload" }, "1d4", "bludgeoning",
                        J.Obj(("incrementFeet", J.N(30)), ("maxFeet", J.N(60))))),
                Special("Web Sense", "Senses vibrations through webs touching its body."),
                otherSpeeds: J.Arr(J.Obj(("type", J.S("climb")), ("valueFeet", J.N(25)))))));

        Add("npc", "npc:bandit", "Bandit", Monster("npc:bandit", "Bandit", 1, 9, 1, 1, 3,
            new[] { "bandit", "humanoid", "forest", "hills", "road" }, "humanoid",
            StatBlock(1, 15, 16, 25, 4, 5, 6, 4, 2, 2, 1, 0, 1, 1, "medium", new[] { "humanoid" },
                J.Arr(Strike("Short Sword", "melee", 6, new[] { "agile" }, "1d6+2", "slashing")),
                Special("Quick Draw", "Draws a light weapon while moving into position.")),
            J.Obj(("npcRole", J.S("skirmisher")), ("aliases", J.Strs("bandit", "brigand", "outlaw")))));

        void Battlefield(string id, string title, JsonObject grid, int capacity, string[] tags) =>
            Add("battlefieldTemplate", id, title, J.Obj(
                ("id", J.S(id)), ("title", J.S(title)), ("grid", grid), ("capacity", J.N(capacity)), ("tags", J.Strs(tags))));

        Battlefield("battlefieldTemplate:forest_clearing", "Forest Clearing",
            J.Obj(("width", J.N(12)), ("height", J.N(9)), ("cellSizeFeet", J.N(5)),
                ("cells", J.Arr(
                    J.Obj(("x", J.N(5)), ("y", J.N(4)), ("terrain", J.S("difficult")), ("cover", J.S("standard"))),
                    J.Obj(("x", J.N(6)), ("y", J.N(4)), ("terrain", J.S("blocked"))),
                    J.Obj(("x", J.N(5)), ("y", J.N(3)), ("cover", J.S("lesser"))),
                    J.Obj(("x", J.N(6)), ("y", J.N(5)), ("terrain", J.S("difficult")))))),
            8, new[] { "forest", "clearing", "outdoor", "trees" });
        Battlefield("battlefieldTemplate:hill_ridge", "Hill Ridge",
            J.Obj(("width", J.N(14)), ("height", J.N(10)), ("cellSizeFeet", J.N(5))), 10, new[] { "hills", "ridge", "outdoor", "slope", "rocks" });
        Battlefield("battlefieldTemplate:cavern_mouth", "Cavern Mouth",
            J.Obj(("width", J.N(11)), ("height", J.N(11)), ("cellSizeFeet", J.N(5))), 8, new[] { "underground", "cave", "cavern", "dark" });
        Battlefield("battlefieldTemplate:generic_field", "Generic Field",
            J.Obj(("width", J.N(10)), ("height", J.N(10)), ("cellSizeFeet", J.N(5))), 8, new[] { "generic", "outdoor", "field", "plains", "road" });

        JsonObject LootEntry(int weight, string kind, string? itemId = null, string? currencyId = null,
            JsonNode? quantity = null, JsonNode? amount = null, string? key = null, JsonNode? value = null)
        {
            var entry = J.Obj(("weight", J.N(weight)), ("kind", J.S(kind)));
            if (itemId is not null) entry["itemRef"] = J.Ref("item", itemId, version);
            if (currencyId is not null) entry["currencyRef"] = J.Ref("currency", currencyId, version);
            if (quantity is not null) entry["quantity"] = quantity;
            if (amount is not null) entry["amount"] = amount;
            if (key is not null) entry["key"] = J.S(key);
            if (value is not null) entry["value"] = value;
            return entry;
        }

        void LootTable(string id, string title, JsonObject[] entries) =>
            Add("lootTable", id, title, J.Obj(
                ("id", J.S(id)), ("title", J.S(title)), ("rollsPerResolution", J.N(1)), ("entries", J.Arr(entries))));

        LootTable("lootTable:common_cache", "Common Cache", new[] {
            LootEntry(45, "currency", currencyId: "currency:gold", amount: J.Range(4, 10)),
            LootEntry(25, "item", itemId: "item:healing_potion", quantity: J.N(1)),
            LootEntry(20, "item", itemId: "item:wolf_pelt", quantity: J.N(1)),
            LootEntry(10, "flag", key: "loot.common_cache", value: J.B(true)),
        });
        LootTable("lootTable:bandit_purse", "Bandit Purse", new[] {
            LootEntry(55, "currency", currencyId: "currency:gold", amount: J.Range(5, 12)),
            LootEntry(20, "item", itemId: "item:healing_potion", quantity: J.N(1)),
            LootEntry(25, "item", itemId: "item:iron_scrap", quantity: J.Range(1, 2)),
        });
        LootTable("lootTable:orc_warband", "Orc Warband", new[] {
            LootEntry(40, "currency", currencyId: "currency:gold", amount: J.Range(8, 16)),
            LootEntry(35, "item", itemId: "item:orc_tusk", quantity: J.N(1)),
            LootEntry(25, "item", itemId: "item:healing_potion", quantity: J.N(1)),
        });
        LootTable("lootTable:underground_hoard", "Underground Hoard", new[] {
            LootEntry(45, "currency", currencyId: "currency:gold", amount: J.Range(10, 20)),
            LootEntry(30, "item", itemId: "item:iron_scrap", quantity: J.Range(1, 3)),
            LootEntry(25, "item", itemId: "item:orc_tusk", quantity: J.N(1)),
        });

        void ResultPolicy(string id, string title, string? outcome, int baseXp, int xpPerMember, int xpPerLevel,
            int currency, int currencyPerMember, JsonArray lootRefs, JsonArray guaranteed, JsonArray flags)
        {
            var data = J.Obj(("id", J.S(id)), ("title", J.S(title)));
            if (outcome is not null) data["outcome"] = J.S(outcome);
            data["baseXp"] = J.N(baseXp);
            data["xpPerPartyMember"] = J.N(xpPerMember);
            data["xpPerLevel"] = J.N(xpPerLevel);
            data["currency"] = J.N(currency);
            data["currencyPerPartyMember"] = J.N(currencyPerMember);
            data["currencyRef"] = J.Ref("currency", "currency:gold", version);
            data["lootTableRefs"] = lootRefs;
            data["flags"] = flags;
            if (guaranteed.Count > 0) data["guaranteedItems"] = guaranteed;
            Add("resultPolicy", id, title, data);
        }

        ResultPolicy("resultPolicy:standard_victory", "Standard Victory Policy", "victory", 30, 15, 10, 15, 5,
            J.Arr(J.Ref("lootTable", "lootTable:common_cache", version)),
            J.Arr(J.Obj(("itemRef", J.Ref("item", "item:healing_potion", version)), ("quantity", J.N(1)))),
            J.Arr(J.Obj(("key", J.S("encounter.victory")), ("value", J.B(true)), ("target", J.S("party")))));
        ResultPolicy("resultPolicy:standard_defeat", "Standard Defeat Policy", "defeat", 0, 0, 0, 0, 0,
            new JsonArray(), new JsonArray(), new JsonArray());
        ResultPolicy("resultPolicy:no_reward", "No-Reward Policy", null, 0, 0, 0, 0, 0,
            new JsonArray(), new JsonArray(), new JsonArray());

        void Preset(string id, string title, string name, string concept, string ancestry, string cls, string background,
            string[] aliases, string[] tones) =>
            Add("characterPreset", id, title, J.Obj(
                ("id", J.S(id)), ("title", J.S(title)), ("name", J.S(name)), ("concept", J.S(concept)),
                ("level", J.N(1)), ("ancestryId", J.S(ancestry)), ("classId", J.S(cls)), ("backgroundId", J.S(background)),
                ("selectedContentRefs", J.Arr(
                    J.Ref("ancestry", ancestry, version), J.Ref("class", cls, version), J.Ref("background", background, version))),
                ("aliases", J.Strs(aliases)), ("tones", J.Strs(tones))));

        Preset("characterPreset:ranger", "Ranger", "Ranger", "Woodland hunter and tracker",
            "ancestry:elf", "class:ranger", "background:scout", new[] { "ranger", "hunter", "tracker", "archer" }, new[] { "wild", "heroic" });
        Preset("characterPreset:fighter", "Fighter", "Fighter", "Frontline warrior and veteran",
            "ancestry:human", "class:fighter", "background:soldier", new[] { "fighter", "warrior", "soldier", "knight" }, new[] { "heroic", "stern" });
        Preset("characterPreset:rogue", "Rogue", "Rogue", "Stealthy scoundrel and scout",
            "ancestry:human", "class:rogue", "background:scout", new[] { "rogue", "thief", "scoundrel" }, new[] { "sly", "grim" });
        Preset("characterPreset:wizard", "Wizard", "Wizard", "Arcane scholar and spellcaster",
            "ancestry:elf", "class:wizard", "background:scholar", new[] { "wizard", "mage", "scholar", "spellcaster" }, new[] { "studious", "mystic" });

        return seeds;
    }
}

internal static class JsonNodeCloneCompat
{
    public static JsonNode? DeepCloneCompat(this JsonNode? node) =>
        node is null ? null : FusionRpg.Contracts.CanonicalJson.DeepClone(node);
}
