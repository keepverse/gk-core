using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Content document schema validation + dangling-reference diagnostics,
/// ported 1:1 from blueprint `validation.ts` (issue strings preserved).
/// Operates on JsonNode document bodies.
/// </summary>
public static class ContentValidation
{
    static bool NonEmpty(string? value) => !string.IsNullOrWhiteSpace(value);
    static string? Str(JsonObject o, string f) => o[f]?.GetValue<string>();
    static bool RefShape(JsonNode? node, out ContentRef? r) => ContentGuards.IsContentRefShape(node, out r);
    static bool IsPositiveInteger(JsonNode? node) => ContentGuards.IsPositiveInteger(node);
    static bool IsPositiveNumber(JsonNode? node) => ContentGuards.FiniteNumber(node) is > 0;
    static bool IsNonNegativeNumber(JsonNode? node) => ContentGuards.FiniteNumber(node) is >= 0;
    static bool IsInteger(JsonNode? node) =>
        ContentGuards.FiniteNumber(node) is { } d && d.Equals(Math.Truncate(d));

    public static IReadOnlyList<string> ValidateDocument(string kind, string docId, JsonNode? data)
    {
        var errors = new List<string>();
        if (data is not JsonObject obj)
            return new[] { $"documents/{kind}/{docId}/data: document body must be a JSON object" };

        var idValue = Str(obj, "id");
        if (string.IsNullOrEmpty(idValue))
            errors.Add($"documents/{kind}/{docId}/data/id: required non-empty string");
        else if (idValue != docId)
            errors.Add($"documents/{kind}/{docId}/data/id: \"{idValue}\" must match the document id \"{docId}\"");

        void Push(string message) => errors.Add($"documents/{kind}/{docId}/data/{message}");

        if (!NonEmpty(Str(obj, "title"))) Push("title: required non-empty string");

        switch (kind)
        {
            case "biome":
            {
                if (!ContentGuards.IsStringArray(obj["aliases"])) Push("aliases: required string array");
                if (!ContentGuards.IsStringArray(obj["tags"])) Push("tags: required string array");
                if (!ContentGuards.IsDangerTier(Str(obj, "defaultDangerTier"))) Push("defaultDangerTier: invalid danger tier");
                if (!IsLevelRange(obj["defaultLevelRange"])) Push("defaultLevelRange: invalid level range");
                if (!RefShape(obj["battlefieldTemplateRef"], out _)) Push("battlefieldTemplateRef: required content ref");
                CheckRefArray(obj["mapProfileRefs"], "mapProfileRefs", new[] { "mapProfile" }, Push);
                CheckRefArray(obj["encounterZoneRefs"], "encounterZoneRefs", new[] { "encounterZone" }, Push);
                if (obj["terrainTags"] is not null && !ContentGuards.IsStringArray(obj["terrainTags"]))
                    Push("terrainTags: must be a string array when present");
                break;
            }
            case "encounterZone":
            {
                if (!RefShape(obj["biomeRef"], out _)) Push("biomeRef: required content ref");
                if (!ContentGuards.IsDangerTier(Str(obj, "dangerTier"))) Push("dangerTier: invalid danger tier");
                if (!IsLevelRange(obj["levelRange"])) Push("levelRange: invalid level range");
                if (!ContentGuards.IsStringArray(obj["tags"])) Push("tags: required string array");
                if (!ContentGuards.IsStringArray(obj["sourceObjectRefs"])) Push("sourceObjectRefs: required string array");
                if (obj["monsterPool"] is not JsonArray pool || pool.Count == 0)
                {
                    Push("monsterPool: required non-empty array");
                }
                else
                {
                    for (var i = 0; i < pool.Count; i++)
                    {
                        if (pool[i] is not JsonObject entry) { Push($"monsterPool/{i}: must be an object"); continue; }
                        if (!RefShape(entry["monsterRef"], out var mr)) Push($"monsterPool/{i}/monsterRef: required content ref");
                        else if (mr!.Kind is not ("monster" or "npc")) Push($"monsterPool/{i}/monsterRef/kind: must be \"monster\" or \"npc\"");
                        if (!IsPositiveNumber(entry["weight"])) Push($"monsterPool/{i}/weight: required positive number");
                        CheckCountRange(entry, $"monsterPool/{i}", Push);
                    }
                }
                OptionalRef(obj["defaultEncounterDefinitionRef"], "defaultEncounterDefinitionRef", new[] { "encounterDefinition" }, Push);
                OptionalRefArray(obj["encounterDefinitionRefs"], "encounterDefinitionRefs", new[] { "encounterDefinition" }, Push);
                OptionalRef(obj["battlefieldTemplateRef"], "battlefieldTemplateRef", new[] { "battlefieldTemplate" }, Push);
                OptionalRef(obj["resultPolicyRef"], "resultPolicyRef", new[] { "resultPolicy" }, Push);
                OptionalRefArray(obj["lootTableRefs"], "lootTableRefs", new[] { "lootTable" }, Push);
                break;
            }
            case "mapProfile":
            {
                if (!NonEmpty(Str(obj, "mapRef"))) Push("mapRef: required non-empty string");
                if (obj["fallback"] is not null && CanonicalJson.KindOfPublic(obj["fallback"]) is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False))
                    Push("fallback: must be boolean when present");
                var fallbackTrue = obj["fallback"]?.GetValue<bool>() == true;
                if (fallbackTrue && Str(obj, "mapRef") != "*" && !NonEmpty(Str(obj, "mapRef")))
                    Push("mapRef: fallback profiles need mapRef \"*\" or a non-empty mapRef");
                CheckRefArray(obj["biomeRefs"], "biomeRefs", new[] { "biome" }, Push);
                CheckRefArray(obj["zoneRefs"], "zoneRefs", new[] { "encounterZone" }, Push);
                if (!RefShape(obj["defaultZoneRef"], out _)) Push("defaultZoneRef: required content ref");
                if (obj["objectZoneBindings"] is not JsonArray bindings)
                {
                    Push("objectZoneBindings: required array");
                }
                else
                {
                    for (var i = 0; i < bindings.Count; i++)
                    {
                        if (bindings[i] is not JsonObject binding) { Push($"objectZoneBindings/{i}: must be an object"); continue; }
                        if (!NonEmpty(Str(binding, "sourceObjectRef"))) Push($"objectZoneBindings/{i}/sourceObjectRef: required non-empty string");
                        if (!RefShape(binding["zoneRef"], out _)) Push($"objectZoneBindings/{i}/zoneRef: required content ref");
                    }
                }
                if (obj["mapRefAliases"] is not null && !ContentGuards.IsStringArray(obj["mapRefAliases"]))
                    Push("mapRefAliases: must be a string array when present");
                if (obj["minutesPerDay"] is not null)
                {
                    if (ContentGuards.FiniteNumber(obj["minutesPerDay"]) is not { } mpd)
                    {
                        Push("minutesPerDay: must be a number divisible by 24 when present");
                    }
                    else
                    {
                        var scale = MapTimeScales.MakeMapTimeScale(mpd);
                        if (!scale.Ok) Push($"minutesPerDay: {scale.Refusal!.Message}");
                    }
                }
                break;
            }
            case "monster":
            case "npc":
            {
                if (!IsPositiveInteger(obj["level"])) Push("level: required positive integer");
                if (!IsPositiveNumber(obj["threatCost"])) Push("threatCost: required positive number");
                if (!ContentGuards.IsStringArray(obj["tags"])) Push("tags: required string array");
                if (obj["baseCount"] is not null && !IsPositiveInteger(obj["baseCount"]))
                    Push("baseCount: must be a positive integer when present");
                CheckCountRange(obj, "", Push);
                if (obj["aliases"] is not null && !ContentGuards.IsStringArray(obj["aliases"]))
                    Push("aliases: must be a string array when present");
                ValidateMonsterStatBlock(obj, Push);
                ValidateMonsterProvenance(obj, Push);
                break;
            }
            case "encounterDefinition":
            {
                if (!ContentVocab.IsEncounterIntent(Str(obj, "intent"))) Push("intent: invalid encounter intent");
                if (!ContentVocab.IsEncounterEngine(Str(obj, "engine"))) Push("engine: must be \"rpg\" or \"vcmi\"");
                if (obj["tags"] is not null && !ContentGuards.IsStringArray(obj["tags"]))
                    Push("tags: must be a string array when present");
                if (obj["weight"] is not null && !IsPositiveNumber(obj["weight"]))
                    Push("weight: must be positive when present");
                OptionalRefArray(obj["zoneRefs"], "zoneRefs", new[] { "encounterZone" }, Push);
                OptionalRefArray(obj["biomeRefs"], "biomeRefs", new[] { "biome" }, Push);
                OptionalRef(obj["battlefieldTemplateRef"], "battlefieldTemplateRef", new[] { "battlefieldTemplate" }, Push);
                OptionalRef(obj["resultPolicyRef"], "resultPolicyRef", new[] { "resultPolicy" }, Push);
                OptionalRefArray(obj["lootTableRefs"], "lootTableRefs", new[] { "lootTable" }, Push);
                break;
            }
            case "battlefieldTemplate":
            {
                if (obj["grid"] is not JsonObject grid)
                {
                    Push("grid: required object");
                }
                else
                {
                    if (!IsPositiveInteger(grid["width"])) Push("grid/width: required positive integer");
                    if (!IsPositiveInteger(grid["height"])) Push("grid/height: required positive integer");
                    if (!IsPositiveNumber(grid["cellSizeFeet"])) Push("grid/cellSizeFeet: required positive number");
                    if (grid["cells"] is not null)
                    {
                        if (grid["cells"] is not JsonArray cells)
                        {
                            Push("grid/cells: must be an array when present");
                        }
                        else
                        {
                            var terrains = new[] { "normal", "difficult", "greater-difficult", "blocked" };
                            var covers = new[] { "none", "lesser", "standard", "greater" };
                            var gw = ContentGuards.FiniteNumber(grid["width"]);
                            var gh = ContentGuards.FiniteNumber(grid["height"]);
                            for (var i = 0; i < cells.Count; i++)
                            {
                                if (cells[i] is not JsonObject cell) { Push($"grid/cells/{i}: must be an object"); continue; }
                                var cx = ContentGuards.FiniteNumber(cell["x"]);
                                var cy = ContentGuards.FiniteNumber(cell["y"]);
                                if (cx is null || cy is null || cx.Value != Math.Truncate(cx.Value) || cy.Value != Math.Truncate(cy.Value))
                                {
                                    Push($"grid/cells/{i}: x/y must be integers");
                                }
                                else if (gw is > 0 && gh is > 0 && (cx < 0 || cy < 0 || cx >= gw || cy >= gh))
                                {
                                    Push($"grid/cells/{i}: out of grid bounds");
                                }
                                if (cell["terrain"] is not null && !terrains.Contains(cell["terrain"]!.ToJsonString().Trim('"')))
                                    Push($"grid/cells/{i}/terrain: unsupported terrain");
                                if (cell["cover"] is not null && !covers.Contains(cell["cover"]!.ToJsonString().Trim('"')))
                                    Push($"grid/cells/{i}/cover: unsupported cover");
                            }
                        }
                    }
                }
                if (obj["capacity"] is not null && !IsPositiveInteger(obj["capacity"]))
                    Push("capacity: must be a positive integer when present");
                if (!ContentGuards.IsStringArray(obj["tags"])) Push("tags: required string array");
                break;
            }
            case "lootTable":
            {
                if (obj["rollsPerResolution"] is not null && !IsPositiveInteger(obj["rollsPerResolution"]))
                    Push("rollsPerResolution: must be a positive integer when present");
                if (obj["entries"] is not JsonArray entries || entries.Count == 0)
                {
                    Push("entries: required non-empty array");
                }
                else
                {
                    for (var i = 0; i < entries.Count; i++) ValidateLootEntry(entries[i], $"entries/{i}", Push);
                }
                break;
            }
            case "resultPolicy":
            {
                if (obj["outcome"] is not null && !ContentVocab.IsEncounterOutcome(Str(obj, "outcome")))
                    Push("outcome: invalid encounter outcome when present");
                if (!IsNonNegativeNumber(obj["baseXp"])) Push("baseXp: required non-negative number");
                if (!IsNonNegativeNumber(obj["xpPerPartyMember"])) Push("xpPerPartyMember: required non-negative number");
                if (!IsNonNegativeNumber(obj["xpPerLevel"])) Push("xpPerLevel: required non-negative number");
                if (!IsNonNegativeNumber(obj["currency"])) Push("currency: required non-negative number");
                if (!IsNonNegativeNumber(obj["currencyPerPartyMember"])) Push("currencyPerPartyMember: required non-negative number");
                if (!RefShape(obj["currencyRef"], out _)) Push("currencyRef: required content ref");
                CheckRefArray(obj["lootTableRefs"], "lootTableRefs", new[] { "lootTable" }, Push);
                if (obj["flags"] is not JsonArray flags)
                {
                    Push("flags: required array");
                }
                else
                {
                    for (var i = 0; i < flags.Count; i++)
                    {
                        if (flags[i] is not JsonObject flag || !NonEmpty(Str(flag, "key")))
                        {
                            Push($"flags/{i}/key: required non-empty string");
                            continue;
                        }
                        if (!ContentGuards.IsJsonValue(flag["value"])) Push($"flags/{i}/value: required JSON value");
                        var target = Str(flag, "target");
                        if (flag["target"] is not null && target is not ("party" or "character" or "campaign"))
                            Push($"flags/{i}/target: invalid flag target");
                    }
                }
                if (obj["guaranteedItems"] is not null)
                {
                    if (obj["guaranteedItems"] is not JsonArray guaranteed)
                    {
                        Push("guaranteedItems: must be an array when present");
                    }
                    else
                    {
                        for (var i = 0; i < guaranteed.Count; i++)
                        {
                            if (guaranteed[i] is not JsonObject entry || !RefShape(entry["itemRef"], out _))
                            {
                                Push($"guaranteedItems/{i}/itemRef: required content ref");
                                continue;
                            }
                            if (!IsPositiveInteger(entry["quantity"]))
                                Push($"guaranteedItems/{i}/quantity: required positive integer");
                        }
                    }
                }
                break;
            }
            case "characterPreset":
            {
                if (!NonEmpty(Str(obj, "name"))) Push("name: required non-empty string");
                if (!NonEmpty(Str(obj, "concept"))) Push("concept: required non-empty string");
                if (!IsPositiveInteger(obj["level"])) Push("level: required positive integer");
                foreach (var field in new[] { "ancestryId", "classId", "backgroundId" })
                    if (!NonEmpty(Str(obj, field))) Push($"{field}: required non-empty string");
                CheckRefArray(obj["selectedContentRefs"], "selectedContentRefs", null, Push);
                if (obj["aliases"] is not null && !ContentGuards.IsStringArray(obj["aliases"]))
                    Push("aliases: must be a string array when present");
                if (obj["tones"] is not null && !ContentGuards.IsStringArray(obj["tones"]))
                    Push("tones: must be a string array when present");
                break;
            }
            case "ancestry":
            case "class":
            case "background":
            {
                if (!ContentGuards.IsStringArray(obj["aliases"])) Push("aliases: required string array");
                if (obj["tags"] is not null && !ContentGuards.IsStringArray(obj["tags"]))
                    Push("tags: must be a string array when present");
                OptionalRefArray(obj["suggestedBackgroundRefs"], "suggestedBackgroundRefs", new[] { "background" }, Push);
                break;
            }
            case "item":
            case "currency":
                break;
            case "world":
            {
                if (!NonEmpty(Str(obj, "name"))) Push("name: required non-empty string");
                if (!NonEmpty(Str(obj, "theme"))) Push("theme: required non-empty string");
                if (!ContentGuards.IsDangerTier(Str(obj, "dangerTier"))) Push("dangerTier: invalid danger tier");
                if (!ContentGuards.IsWorldScale(Str(obj, "scale"))) Push("scale: invalid world scale");
                if (!ContentGuards.IsStringArray(obj["biomeIds"])) Push("biomeIds: required string array");
                break;
            }
        }

        return errors;
    }

    static bool IsLevelRange(JsonNode? node) =>
        node is JsonObject obj
        && IsPositiveInteger(obj["min"])
        && IsPositiveInteger(obj["max"])
        && ContentGuards.FiniteNumber(obj["min"]) <= ContentGuards.FiniteNumber(obj["max"]);

    static void CheckRefArray(JsonNode? value, string field, IReadOnlyList<string>? allowedKinds, Action<string> push)
    {
        if (value is not JsonArray arr)
        {
            push($"{field}: required array");
            return;
        }
        for (var i = 0; i < arr.Count; i++)
        {
            if (!RefShape(arr[i], out var r))
            {
                push($"{field}/{i}: required content ref");
                continue;
            }
            if (allowedKinds is not null && !allowedKinds.Contains(r!.Kind, StringComparer.Ordinal))
                push($"{field}/{i}/kind: expected {string.Join(" or ", allowedKinds)}");
        }
    }

    static void OptionalRefArray(JsonNode? value, string field, IReadOnlyList<string> allowedKinds, Action<string> push)
    {
        if (value is null) return;
        CheckRefArray(value, field, allowedKinds, push);
    }

    static void OptionalRef(JsonNode? value, string field, IReadOnlyList<string> allowedKinds, Action<string> push)
    {
        if (value is null) return;
        if (!RefShape(value, out var r)) push($"{field}: must be a content ref when present");
        else if (!allowedKinds.Contains(r!.Kind, StringComparer.Ordinal))
            push($"{field}/kind: expected {string.Join(" or ", allowedKinds)}");
    }

    static void CheckCountRange(JsonObject record, string prefix, Action<string> push)
    {
        var min = record["minCount"];
        var max = record["maxCount"];
        var label = prefix.Length > 0 ? prefix + "/" : "";
        if (min is not null && !IsPositiveInteger(min)) push($"{label}minCount: must be a positive integer when present");
        if (max is not null && !IsPositiveInteger(max)) push($"{label}maxCount: must be a positive integer when present");
        if (IsPositiveInteger(min) && IsPositiveInteger(max)
            && ContentGuards.FiniteNumber(min) > ContentGuards.FiniteNumber(max))
            push($"{label}minCount: must be <= maxCount");
    }

    static void ValidateMonsterProvenance(JsonObject data, Action<string> push)
    {
        if (data["license"] is not null && !NonEmpty(Str(data, "license")))
            push("license: must be a non-empty string when present");
        if (data["override"] is not null && !NonEmpty(Str(data, "override")))
            push("override: must be a non-empty string when present");
        if (data["automation"] is not null && !ContentVocab.ContentAutomationLevels.Contains(Str(data, "automation") ?? "", StringComparer.Ordinal))
            push("automation: must be \"full\", \"partial\" or \"text\" when present");
        if (data["provenance"] is null) return;
        if (data["provenance"] is not JsonObject provenance)
        {
            push("provenance: must be an object when present");
            return;
        }
        if (!NonEmpty(Str(provenance, "source"))) push("provenance/source: required non-empty string");
        foreach (var field in new[] { "sourceId", "sourcePack", "sourceDigest", "automationNote" })
            if (provenance[field] is not null && !NonEmpty(Str(provenance, field)))
                push($"provenance/{field}: must be a non-empty string when present");
        foreach (var field in new[] { "imported", "skipped" })
            if (provenance[field] is not null && !ContentGuards.IsStringArray(provenance[field]))
                push($"provenance/{field}: must be a string array when present");
    }

    static void ValidateMonsterStatBlock(JsonObject data, Action<string> push)
    {
        if (data["statBlock"] is null) return;
        if (data["statBlock"] is not JsonObject block)
        {
            push("statBlock: must be an object when present");
            return;
        }
        if (!IsPositiveInteger(block["level"])) push("statBlock/level: required positive integer");
        if (!IsPositiveInteger(block["hp"])) push("statBlock/hp: required positive integer");
        if (!IsPositiveInteger(block["ac"])) push("statBlock/ac: required positive integer");
        var speedOk = block["speedFeet"] is not null
            && ContentGuards.FiniteNumber(block["speedFeet"]) is { } sp
            && sp >= 0 && sp.Equals(Math.Truncate(sp));
        if (!speedOk) push("statBlock/speedFeet: required non-negative integer");
        if (!IsInteger(block["perception"])) push("statBlock/perception: required integer modifier");
        if (block["otherSpeeds"] is not null)
        {
            if (block["otherSpeeds"] is not JsonArray speeds)
            {
                push("statBlock/otherSpeeds: must be an array when present");
            }
            else
            {
                for (var i = 0; i < speeds.Count; i++)
                {
                    if (speeds[i] is not JsonObject speed) { push($"statBlock/otherSpeeds/{i}: must be an object"); continue; }
                    if (!NonEmpty(Str(speed, "type"))) push($"statBlock/otherSpeeds/{i}/type: required non-empty string");
                    if (!IsPositiveInteger(speed["valueFeet"])) push($"statBlock/otherSpeeds/{i}/valueFeet: required positive integer");
                }
            }
        }
        if (block["saves"] is not null)
        {
            if (block["saves"] is not JsonObject saves) push("statBlock/saves: must be an object when present");
            else foreach (var save in new[] { "fortitude", "reflex", "will" })
                if (!IsInteger(saves[save])) push($"statBlock/saves/{save}: required integer modifier");
        }
        if (block["abilities"] is not null)
        {
            if (block["abilities"] is not JsonObject abilities) push("statBlock/abilities: must be an object when present");
            else foreach (var ability in new[] { "str", "dex", "con", "int", "wis", "cha" })
                if (!IsInteger(abilities[ability])) push($"statBlock/abilities/{ability}: required integer modifier");
        }
        if (block["size"] is not null && !ContentVocab.MonsterSizes.Contains(Str(block, "size") ?? "", StringComparer.Ordinal))
            push($"statBlock/size: must be one of {string.Join(", ", ContentVocab.MonsterSizes)}");
        if (block["traits"] is not null && !ContentGuards.IsStringArray(block["traits"]))
            push("statBlock/traits: must be a string array when present");
        if (block["rarity"] is not null && !NonEmpty(Str(block, "rarity")))
            push("statBlock/rarity: must be a non-empty string when present");
        if (block["strikes"] is not JsonArray strikes)
        {
            push("statBlock/strikes: required array");
        }
        else
        {
            for (var i = 0; i < strikes.Count; i++) ValidateMonsterStrike(strikes[i], $"statBlock/strikes/{i}", push);
        }
        if (block["specialAbilities"] is not null)
        {
            if (block["specialAbilities"] is not JsonArray specials)
            {
                push("statBlock/specialAbilities: must be an array when present");
            }
            else
            {
                for (var i = 0; i < specials.Count; i++)
                {
                    var label = $"statBlock/specialAbilities/{i}";
                    if (specials[i] is not JsonObject ability) { push($"{label}: must be an object"); continue; }
                    if (!NonEmpty(Str(ability, "name"))) push($"{label}/name: required non-empty string");
                    if (ability["description"] is null || CanonicalJson.KindOfPublic(ability["description"]) != System.Text.Json.JsonValueKind.String)
                        push($"{label}/description: required string");
                    if (ability["traits"] is not null && !ContentGuards.IsStringArray(ability["traits"]))
                        push($"{label}/traits: must be a string array when present");
                    if (Str(ability, "automation") != "text")
                        push($"{label}/automation: must be \"text\" (special abilities are prose-only)");
                }
            }
        }
    }

    static void ValidateMonsterStrike(JsonNode? strikeNode, string label, Action<string> push)
    {
        if (strikeNode is not JsonObject strike)
        {
            push($"{label}: must be an object");
            return;
        }
        if (!NonEmpty(Str(strike, "name"))) push($"{label}/name: required non-empty string");
        var attackType = Str(strike, "attackType");
        if (attackType is not ("melee" or "ranged")) push($"{label}/attackType: must be \"melee\" or \"ranged\"");
        if (strike["attackBonus"] is not null && !IsInteger(strike["attackBonus"]))
            push($"{label}/attackBonus: must be an integer when present");
        if (!ContentGuards.IsStringArray(strike["traits"])) push($"{label}/traits: required string array");
        if (strike["range"] is not null)
        {
            if (strike["range"] is not JsonObject range)
            {
                push($"{label}/range: must be an object when present");
            }
            else
            {
                var hasIncrement = range["incrementFeet"] is not null;
                var hasMax = range["maxFeet"] is not null;
                if (!hasIncrement && !hasMax) push($"{label}/range: needs incrementFeet or maxFeet");
                if (hasIncrement && !IsPositiveInteger(range["incrementFeet"]))
                    push($"{label}/range/incrementFeet: must be a positive integer when present");
                if (hasMax && !IsPositiveInteger(range["maxFeet"]))
                    push($"{label}/range/maxFeet: must be a positive integer when present");
                if (IsPositiveInteger(range["incrementFeet"]) && IsPositiveInteger(range["maxFeet"])
                    && ContentGuards.FiniteNumber(range["maxFeet"]) < ContentGuards.FiniteNumber(range["incrementFeet"]))
                    push($"{label}/range/maxFeet: must be >= incrementFeet");
            }
        }
        if (strike["damage"] is not JsonArray damage || damage.Count == 0)
        {
            push($"{label}/damage: required non-empty array");
        }
        else
        {
            for (var i = 0; i < damage.Count; i++)
            {
                var damageLabel = $"{label}/damage/{i}";
                if (damage[i] is not JsonObject dmg) { push($"{damageLabel}: must be an object"); continue; }
                if (!NonEmpty(Str(dmg, "formula"))) push($"{damageLabel}/formula: required non-empty dice formula string");
                if (!NonEmpty(Str(dmg, "type"))) push($"{damageLabel}/type: required non-empty damage type");
            }
        }
    }

    static void ValidateLootEntry(JsonNode? entryNode, string path, Action<string> push)
    {
        if (entryNode is not JsonObject entry)
        {
            push($"{path}: entry must be an object");
            return;
        }
        if (!IsPositiveNumber(entry["weight"])) push($"{path}/weight: required positive number");
        var kind = Str(entry, "kind");
        if (kind is not ("item" or "currency" or "flag"))
        {
            push($"{path}/kind: must be \"item\", \"currency\" or \"flag\"");
            return;
        }
        if (kind == "item")
        {
            if (!RefShape(entry["itemRef"], out var ir) || ir!.Kind != "item") push($"{path}/itemRef: required item ref");
            ValidateLootAmount(entry["quantity"], $"{path}/quantity", push, "quantity");
        }
        else if (kind == "currency")
        {
            if (!RefShape(entry["currencyRef"], out var cr) || cr!.Kind != "currency") push($"{path}/currencyRef: required currency ref");
            ValidateLootAmount(entry["amount"], $"{path}/amount", push, "amount");
        }
        else
        {
            if (!NonEmpty(Str(entry, "key"))) push($"{path}/key: required non-empty string");
            if (entry["value"] is not null && !ContentGuards.IsJsonValue(entry["value"]))
                push($"{path}/value: must be a JSON value when present");
        }
    }

    static void ValidateLootAmount(JsonNode? value, string path, Action<string> push, string label)
    {
        if (value is null) return;
        if (CanonicalJson.KindOfPublic(value) == System.Text.Json.JsonValueKind.Number)
        {
            var number = ContentGuards.FiniteNumber(value);
            if (number is null || !(number > 0) && !(number >= 0))
                push($"{path}: {label} must be a non-negative number or range");
            if (number is null || number < 1 || !IsPositiveInteger(value))
                push($"{path}: {label} number must be a positive integer");
            return;
        }
        if (value is not JsonObject range || !IsPositiveInteger(range["min"]) || !IsPositiveInteger(range["max"]))
        {
            push($"{path}: {label} range must be {{ min, max }} positive integers");
            return;
        }
        if (ContentGuards.FiniteNumber(range["min"]) > ContentGuards.FiniteNumber(range["max"]))
            push($"{path}: {label} range min must be <= max");
    }

    /// <summary>Dangling-reference diagnostics (blueprint `collectUnresolvedRefs`).</summary>
    public static IReadOnlyList<string> CollectUnresolvedRefs(
        IReadOnlySet<string> documentKeys, string kind, string docId, JsonNode? data)
    {
        var warnings = new List<string>();
        void Walk(JsonNode? value, string path)
        {
            if (value is JsonArray arr)
            {
                for (var i = 0; i < arr.Count; i++) Walk(arr[i], $"{path}/{i}");
                return;
            }
            if (value is not JsonObject obj) return;
            if (ContentGuards.IsContentRefShape(obj, out var r))
            {
                if (!ContentKinds.IsContentKind(r!.Kind))
                {
                    warnings.Add($"documents/{kind}/{docId}/data/{path}: unknown reference kind \"{r.Kind}\"");
                }
                else if (r.Kind != "world" && !documentKeys.Contains(ContentModel.DocumentKey(r.Kind, r.Id)))
                {
                    warnings.Add($"documents/{kind}/{docId}/data/{path}: unresolved reference {r.Kind}/{r.Id}");
                }
                return;
            }
            foreach (var key in obj.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal))
                Walk(obj[key], path.Length == 0 ? key : $"{path}/{key}");
        }

        if (data is not null) Walk(data, "");
        return warnings;
    }

    public static bool IsKnownContentKind(string kind) => ContentKinds.IsContentKind(kind);
}
