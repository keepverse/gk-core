using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Encounter snapshot v1 validation (blueprint `encounter-snapshot-validate.ts`
/// + `contracts/validate-pin.ts`): pure JSON-shape validation returning issue
/// strings verbatim. Operates on the persisted JsonNode document.
/// </summary>
public static class EncounterSnapshotValidation
{
    public const int SchemaVersion = 1;

    static readonly HashSet<string> KnownSnapshotFields = new(StringComparer.Ordinal)
    {
        "schemaVersion", "encounterId", "profilePin", "combatContractDigest", "contentPins",
        "combatants", "order", "round", "turn", "seq", "seed", "rngSeq", "processedRequestIds",
        "pendingPrompt", "log", "result", "context",
    };
    static readonly HashSet<string> KnownContextFields = new(StringComparer.Ordinal)
    {
        "campaignId", "chatSessionId", "mapInstanceId", "sourceKind", "sourceRef",
        "status", "grid", "objectives", "reactionDepth", "policyOutcome",
    };
    static readonly HashSet<string> KnownCombatantFields = new(StringComparer.Ordinal)
    {
        "id", "characterId", "name", "side", "position", "size", "footprint", "reachFeet",
        "character", "revision", "initiative", "stats", "conditions", "pools", "resources",
        "dying", "wounded", "appliedChanges",
    };
    static readonly HashSet<string> KnownPoolFields = new(StringComparer.Ordinal)
    {
        "unitBalances", "ledgerPools", "movementPool", "statusTrackers",
    };
    static readonly HashSet<string> ProfilePinKeys = new(StringComparer.Ordinal)
    {
        "rulesetId", "profileVersion", "profileDigest", "runtimeVersion", "contentPins",
    };
    static readonly HashSet<string> CreatureSizes = new(StringComparer.Ordinal)
        { "tiny", "small", "medium", "large", "huge", "gargantuan" };
    static readonly HashSet<string> Statuses = new(StringComparer.Ordinal)
        { "preparing", "active", "ended", "abandoned" };
    static readonly HashSet<string> PolicyOutcomes = new(StringComparer.Ordinal)
        { "victory", "defeat", "retreat", "surrender", "flee", "abandoned" };
    static readonly HashSet<string> TerrainKinds = new(StringComparer.Ordinal)
        { "normal", "difficult", "greater-difficult", "blocked" };
    static readonly HashSet<string> CoverKinds = new(StringComparer.Ordinal)
        { "none", "lesser", "standard", "greater" };

    static bool NonEmpty(string? v) => !string.IsNullOrEmpty(v);
    static string? Str(JsonObject o, string f) => ContentGuards.Str(o, f);
    static bool IsFinite(JsonNode? n) => ContentGuards.FiniteNumber(n) is not null;
    static bool IsSafeInteger(JsonNode? n)
    {
        var d = ContentGuards.FiniteNumber(n);
        return d is not null && d.Value.Equals(Math.Truncate(d.Value)) && Math.Abs(d.Value) <= 9007199254740991;
    }
    static bool IsNonNegativeInteger(JsonNode? n) => IsSafeInteger(n) && ContentGuards.FiniteNumber(n) >= 0;
    static bool IsPosition(JsonNode? n) => n is JsonObject o && IsSafeInteger(o["x"]) && IsSafeInteger(o["y"]);

    static void Issue(List<string> issues, string message) => issues.Add(message);

    static void ValidatePosition(List<string> issues, JsonNode? value, string path)
    {
        if (!IsPosition(value)) Issue(issues, $"{path} must have integer x and y");
    }

    static void ValidateCharacterSnapshot(List<string> issues, JsonNode? value, string path)
    {
        if (value is not JsonObject o || !NonEmpty(Str(o, "id")))
        {
            Issue(issues, $"{path} must be an object with a non-empty id");
            return;
        }
        if (o.ContainsKey("values") && o["values"] is not JsonObject)
            Issue(issues, $"{path}.values must be an object when present");
        if (o.ContainsKey("extensions") && o["extensions"] is not JsonObject)
            Issue(issues, $"{path}.extensions must be an object when present");
        if (o.ContainsKey("applied") && o["applied"] is not JsonArray)
            Issue(issues, $"{path}.applied must be an array when present");
    }

    static void ValidateStats(List<string> issues, JsonNode? value, string path)
    {
        if (value is not JsonObject o)
        {
            Issue(issues, $"{path} must be an object");
            return;
        }
        if (o["hp"] is not JsonObject hp
            || !IsFinite(hp["current"]) || !IsFinite(hp["max"]) || !IsFinite(hp["temp"]))
        {
            Issue(issues, $"{path}.hp must contain finite current/max/temp");
        }
        foreach (var key in new[] { "ac", "speedFeet", "level", "perception" })
        {
            if (!IsFinite(o[key])) Issue(issues, $"{path}.{key} must be a finite number");
        }
        if (o.ContainsKey("size") && (ContentGuards.Str(o, "size") is null || !CreatureSizes.Contains(Str(o, "size")!)))
            Issue(issues, $"{path}.size is unsupported");
    }

    static void ValidateUnitBalances(List<string> issues, JsonNode? value, string path)
    {
        if (value is not JsonObject o)
        {
            Issue(issues, $"{path} must be an object");
            return;
        }
        foreach (var (id, balance) in o)
        {
            if (!NonEmpty(id) || balance is not JsonObject b || !IsFinite(b["current"]) || !IsFinite(b["max"]))
                Issue(issues, $"{path}.{id} must contain finite current/max");
        }
    }

    static void ValidateLedgerPools(List<string> issues, JsonNode? value, string path)
    {
        if (value is not JsonObject o)
        {
            Issue(issues, $"{path} must be an object");
            return;
        }
        foreach (var (id, balance) in o)
        {
            if (!NonEmpty(id) || balance is not JsonObject b || !IsFinite(b["current"])
                || (b["max"] is not null && !IsFinite(b["max"])))
            {
                Issue(issues, $"{path}.{id} must contain a finite current and optional finite max");
            }
        }
    }

    static void ValidateIdEntries(List<string> issues, JsonNode? value, string path)
    {
        if (value is not JsonArray arr)
        {
            Issue(issues, $"{path} must be an array");
            return;
        }
        for (var i = 0; i < arr.Count; i++)
        {
            if (arr[i] is not JsonObject e || !NonEmpty(Str(e, "id")))
                Issue(issues, $"{path}[{i}] must have a non-empty id");
        }
    }

    static void ValidateAppliedChanges(List<string> issues, JsonNode? value, string path)
    {
        if (value is not JsonArray arr)
        {
            Issue(issues, $"{path} must be an array");
            return;
        }
        for (var i = 0; i < arr.Count; i++)
        {
            if (arr[i] is not JsonObject e || Str(e, "type") is null)
                Issue(issues, $"{path}[{i}] must be a change record with string type");
        }
    }

    static void ValidateCombatant(List<string> issues, JsonNode? value, int index)
    {
        var path = $"combatants[{index}]";
        if (value is not JsonObject o)
        {
            Issue(issues, $"{path} must be an object");
            return;
        }
        foreach (var key in o.Select(kv => kv.Key))
        {
            if (!KnownCombatantFields.Contains(key)) Issue(issues, $"{path} has unknown field \"{key}\"");
        }
        if (!NonEmpty(Str(o, "id"))) Issue(issues, $"{path}.id must be non-empty");
        if (!NonEmpty(Str(o, "characterId"))) Issue(issues, $"{path}.characterId must be non-empty");
        if (!NonEmpty(Str(o, "name"))) Issue(issues, $"{path}.name must be non-empty");
        if (!NonEmpty(Str(o, "side"))) Issue(issues, $"{path}.side must be non-empty");
        ValidatePosition(issues, o["position"], $"{path}.position");
        if (Str(o, "size") is null || !CreatureSizes.Contains(Str(o, "size")!))
            Issue(issues, $"{path}.size is unsupported");
        if (o["footprint"] is not JsonArray footprint || footprint.Count == 0)
        {
            Issue(issues, $"{path}.footprint must be a non-empty array");
        }
        else
        {
            for (var ci = 0; ci < footprint.Count; ci++)
                ValidatePosition(issues, footprint[ci], $"{path}.footprint[{ci}]");
        }
        var reach = ContentGuards.FiniteNumber(o["reachFeet"]);
        if (reach is null || reach < 0 || reach > 500)
            Issue(issues, $"{path}.reachFeet must be a finite number between 0 and 500");
        ValidateCharacterSnapshot(issues, o["character"], $"{path}.character");
        if (o["character"] is JsonObject character && NonEmpty(Str(o, "characterId"))
            && Str(character, "id") != Str(o, "characterId"))
        {
            Issue(issues, $"{path}.character.id must equal characterId");
        }
        if (!IsNonNegativeInteger(o["revision"])) Issue(issues, $"{path}.revision must be a non-negative integer");
        if (!IsFinite(o["initiative"])) Issue(issues, $"{path}.initiative must be finite");
        ValidateStats(issues, o["stats"], $"{path}.stats");
        ValidateIdEntries(issues, o["conditions"], $"{path}.conditions");
        if (o["pools"] is not JsonObject pools)
        {
            Issue(issues, $"{path}.pools must be an object");
        }
        else
        {
            foreach (var key in pools.Select(kv => kv.Key))
            {
                if (!KnownPoolFields.Contains(key)) Issue(issues, $"{path}.pools has unknown field \"{key}\"");
            }
            ValidateUnitBalances(issues, pools["unitBalances"], $"{path}.pools.unitBalances");
            ValidateLedgerPools(issues, pools["ledgerPools"], $"{path}.pools.ledgerPools");
            if (pools.ContainsKey("movementPool"))
            {
                if (pools["movementPool"] is not JsonObject pool
                    || !IsNonNegativeInteger(pool["current"]) || !IsNonNegativeInteger(pool["max"]))
                {
                    Issue(issues, $"{path}.pools.movementPool must have non-negative integer current and max");
                }
                else
                {
                    foreach (var key in pool.Select(kv => kv.Key))
                    {
                        if (key is not ("current" or "max"))
                            Issue(issues, $"{path}.pools.movementPool has unknown field \"{key}\"");
                    }
                    if (ContentGuards.FiniteNumber(pool["current"]) > ContentGuards.FiniteNumber(pool["max"]))
                        Issue(issues, $"{path}.pools.movementPool.current must be <= max");
                }
            }
            if (pools.ContainsKey("statusTrackers"))
            {
                if (pools["statusTrackers"] is not JsonObject trackers)
                {
                    Issue(issues, $"{path}.pools.statusTrackers must be an object");
                }
                else
                {
                    foreach (var (trackerId, entry) in trackers)
                    {
                        if (!NonEmpty(trackerId) || !IsSafeInteger(entry))
                            Issue(issues, $"{path}.pools.statusTrackers[\"{trackerId}\"] must be an integer");
                    }
                }
            }
        }
        ValidateIdEntries(issues, o["resources"], $"{path}.resources");
        if (!IsNonNegativeInteger(o["dying"])) Issue(issues, $"{path}.dying must be a non-negative integer");
        if (!IsNonNegativeInteger(o["wounded"])) Issue(issues, $"{path}.wounded must be a non-negative integer");
        ValidateAppliedChanges(issues, o["appliedChanges"], $"{path}.appliedChanges");
    }

    static void ValidateOrder(List<string> issues, JsonNode? value)
    {
        if (value is not JsonArray arr)
        {
            Issue(issues, "order must be an array");
            return;
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < arr.Count; i++)
        {
            if (arr[i] is not JsonObject e || !NonEmpty(Str(e, "combatantId")) || !IsFinite(e["initiative"]))
            {
                Issue(issues, $"order[{i}] must contain combatantId and finite initiative");
                continue;
            }
            var combatantId = Str(e, "combatantId")!;
            if (!seen.Add(combatantId))
                Issue(issues, $"order[{i}] duplicates combatantId \"{combatantId}\"");
            if (e.ContainsKey("active") && CanonicalJson.KindOfPublic(e["active"]) is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False))
                Issue(issues, $"order[{i}].active must be boolean when present");
        }
    }

    static void ValidateProcessedRequests(List<string> issues, JsonNode? value)
    {
        if (value is not JsonObject o)
        {
            Issue(issues, "processedRequestIds must be an object");
            return;
        }
        foreach (var (requestId, entry) in o)
        {
            if (!NonEmpty(requestId) || entry is not JsonObject e || string.IsNullOrEmpty(Str(e, "type")))
                Issue(issues, $"processedRequestIds[\"{requestId}\"] must contain a non-empty type");
        }
    }

    static void ValidatePrompt(List<string> issues, JsonNode? value)
    {
        if (value is null) return;
        if (value is not JsonObject o)
        {
            Issue(issues, "pendingPrompt must be an object or null");
            return;
        }
        if (!NonEmpty(Str(o, "promptId"))) Issue(issues, "pendingPrompt.promptId must be non-empty");
        if (!NonEmpty(Str(o, "trigger"))) Issue(issues, "pendingPrompt.trigger must be non-empty");
        if (!NonEmpty(Str(o, "sourceCombatantId"))) Issue(issues, "pendingPrompt.sourceCombatantId must be non-empty");
        if (o.ContainsKey("targetId") && !NonEmpty(Str(o, "targetId")))
            Issue(issues, "pendingPrompt.targetId must be non-empty when present");
        if (o.ContainsKey("sourcePosition")) ValidatePosition(issues, o["sourcePosition"], "pendingPrompt.sourcePosition");
        if (!IsNonNegativeInteger(o["depth"])) Issue(issues, "pendingPrompt.depth must be a non-negative integer");
        if (o["options"] is not JsonArray options || options.Count == 0)
        {
            Issue(issues, "pendingPrompt.options must be a non-empty array");
            return;
        }
        for (var i = 0; i < options.Count; i++)
        {
            if (options[i] is not JsonObject option
                || !NonEmpty(Str(option, "optionId")) || !NonEmpty(Str(option, "combatantId"))
                || !NonEmpty(Str(option, "actionId")) || !NonEmpty(Str(option, "label"))
                || CanonicalJson.KindOfPublic(option["requiresTarget"]) is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False))
            {
                Issue(issues, $"pendingPrompt.options[{i}] must contain optionId/combatantId/actionId/label and boolean requiresTarget");
            }
        }
    }

    static void ValidateLog(List<string> issues, JsonNode? value)
    {
        if (value is not JsonArray arr)
        {
            Issue(issues, "log must be an array");
            return;
        }
        for (var i = 0; i < arr.Count; i++)
        {
            if (arr[i] is not JsonObject e || !IsSafeInteger(e["seq"]) || !NonEmpty(Str(e, "type")))
                Issue(issues, $"log[{i}] must contain integer seq and non-empty type");
        }
    }

    static void ValidateResult(List<string> issues, JsonNode? value, JsonNode? rawEncounterId)
    {
        if (value is not JsonObject o)
        {
            Issue(issues, "result must be an object when present");
            return;
        }
        var rawIdText = rawEncounterId is not null
            && CanonicalJson.KindOfPublic(rawEncounterId) == System.Text.Json.JsonValueKind.String
            ? rawEncounterId.GetValue<string>() : null;
        if (!NonEmpty(Str(o, "campaignId"))) Issue(issues, "result.campaignId must be non-empty");
        if (!NonEmpty(Str(o, "encounterId")) || rawIdText is null || Str(o, "encounterId") != rawIdText)
            Issue(issues, "result.encounterId must match snapshot encounterId");
        var outcome = Str(o, "outcome");
        if (outcome is not ("ended" or "abandoned")) Issue(issues, "result.outcome must be ended or abandoned");
        if (!IsNonNegativeInteger(o["round"])) Issue(issues, "result.round must be a non-negative integer");
        if (!IsSafeInteger(o["seed"])) Issue(issues, "result.seed must be a safe integer");
        if (o["combatants"] is not JsonArray) Issue(issues, "result.combatants must be an array");
        ValidateLog(issues, o["log"]);
    }

    static void ValidateGrid(List<string> issues, JsonNode? value)
    {
        if (value is not JsonObject o)
        {
            Issue(issues, "context.grid must be an object");
            return;
        }
        var width = ContentGuards.FiniteNumber(o["width"]);
        var height = ContentGuards.FiniteNumber(o["height"]);
        if (!IsSafeInteger(o["width"]) || width < 1 || width > 200)
            Issue(issues, "context.grid.width must be an integer between 1 and 200");
        if (!IsSafeInteger(o["height"]) || height < 1 || height > 200)
            Issue(issues, "context.grid.height must be an integer between 1 and 200");
        var cellSize = ContentGuards.FiniteNumber(o["cellSizeFeet"]);
        if (cellSize is null || cellSize <= 0) Issue(issues, "context.grid.cellSizeFeet must be positive");
        if (!NonEmpty(Str(o, "diagonalRule"))) Issue(issues, "context.grid.diagonalRule must be non-empty");
        var diagonal = Str(o, "diagonalAlgorithm");
        if (diagonal is not ("equal" or "alternating-5-10-5"))
            Issue(issues, "context.grid.diagonalAlgorithm is unsupported");
        if (o["cells"] is not JsonObject cells)
        {
            Issue(issues, "context.grid.cells must be an object");
        }
        else
        {
            foreach (var (key, cellNode) in cells)
            {
                if (cellNode is not JsonObject cell || !IsSafeInteger(cell["x"]) || !IsSafeInteger(cell["y"]))
                {
                    Issue(issues, $"context.grid.cells[\"{key}\"] must contain integer x and y");
                    continue;
                }
                var cx = ContentGuards.FiniteNumber(cell["x"])!.Value;
                var cy = ContentGuards.FiniteNumber(cell["y"])!.Value;
                if ((IsSafeInteger(o["width"]) && (cx < 0 || cx >= width!.Value))
                    || (IsSafeInteger(o["height"]) && (cy < 0 || cy >= height!.Value)))
                {
                    Issue(issues, $"context.grid.cells[\"{key}\"] is out of bounds");
                }
                var terrain = Str(cell, "terrain");
                if (cell["terrain"] is not null && (terrain is null || !TerrainKinds.Contains(terrain)))
                    Issue(issues, $"context.grid.cells[\"{key}\"].terrain is unsupported");
                var cover = Str(cell, "cover");
                if (cell["cover"] is not null && (cover is null || !CoverKinds.Contains(cover)))
                    Issue(issues, $"context.grid.cells[\"{key}\"].cover is unsupported");
            }
        }
        if (o.ContainsKey("terrainCosts"))
        {
            if (o["terrainCosts"] is not JsonObject costs)
            {
                Issue(issues, "context.grid.terrainCosts must be an object when present");
            }
            else
            {
                foreach (var (terrain, cost) in costs)
                {
                    var costText = cost is not null && CanonicalJson.KindOfPublic(cost) == System.Text.Json.JsonValueKind.String
                        ? cost.GetValue<string>() : null;
                    var costOk = costText == "blocked" || (IsFinite(cost) && ContentGuards.FiniteNumber(cost) > 0);
                    if (!TerrainKinds.Contains(terrain) || !costOk)
                        Issue(issues, $"context.grid.terrainCosts.{terrain} is invalid");
                }
            }
        }
    }

    static void ValidateContext(List<string> issues, JsonNode? value)
    {
        if (value is not JsonObject o)
        {
            Issue(issues, "context must be an object");
            return;
        }
        foreach (var key in o.Select(kv => kv.Key))
        {
            if (!KnownContextFields.Contains(key)) Issue(issues, $"context has unknown field \"{key}\"");
        }
        if (!NonEmpty(Str(o, "campaignId"))) Issue(issues, "context.campaignId must be non-empty");
        if (o.ContainsKey("chatSessionId") && !NonEmpty(Str(o, "chatSessionId")))
            Issue(issues, "context.chatSessionId must be non-empty");
        if (o.ContainsKey("mapInstanceId") && !NonEmpty(Str(o, "mapInstanceId")))
            Issue(issues, "context.mapInstanceId must be non-empty");
        if (!NonEmpty(Str(o, "sourceKind"))) Issue(issues, "context.sourceKind must be non-empty");
        if (o.ContainsKey("sourceRef") && !NonEmpty(Str(o, "sourceRef")))
            Issue(issues, "context.sourceRef must be non-empty");
        var status = Str(o, "status");
        if (status is null || !Statuses.Contains(status)) Issue(issues, "context.status is invalid");
        ValidateGrid(issues, o["grid"]);
        if (o["objectives"] is not JsonArray objectives)
        {
            Issue(issues, "context.objectives must be an array");
        }
        else
        {
            for (var i = 0; i < objectives.Count; i++)
            {
                if (objectives[i] is not JsonObject objective || !NonEmpty(Str(objective, "type")))
                    Issue(issues, $"context.objectives[{i}] must be an object with non-empty type");
            }
        }
        if (!IsNonNegativeInteger(o["reactionDepth"]))
            Issue(issues, "context.reactionDepth must be a non-negative integer");
        var policyOutcome = Str(o, "policyOutcome");
        if (o.ContainsKey("policyOutcome") && (policyOutcome is null || !PolicyOutcomes.Contains(policyOutcome)))
            Issue(issues, "context.policyOutcome is invalid");
    }

    static void ValidateContentPins(List<string> issues, JsonNode? value)
    {
        if (value is not JsonArray arr)
        {
            Issue(issues, "contentPins must be an array when present");
            return;
        }
        for (var i = 0; i < arr.Count; i++)
        {
            var digestOk = arr[i] is JsonObject pin && Str(pin, "digest") is { } d
                && System.Text.RegularExpressions.Regex.IsMatch(d, "^sha256:[0-9a-f]{64}$");
            if (arr[i] is not JsonObject pinObj || !NonEmpty(Str(pinObj, "id")) || !NonEmpty(Str(pinObj, "version")) || !digestOk)
                Issue(issues, $"contentPins[{i}] must contain id/version and sha256 digest");
            if (arr[i] is JsonObject p2 && p2.ContainsKey("integrity") && Str(p2, "integrity") is null)
                Issue(issues, $"contentPins[{i}].integrity must be a string when present");
        }
    }

    static void ValidateProfilePin(List<string> issues, JsonNode? pin)
    {
        if (pin is not JsonObject o)
        {
            Issue(issues, "profilePin is required");
            return;
        }
        foreach (var key in o.Select(kv => kv.Key))
        {
            if (!ProfilePinKeys.Contains(key)) Issue(issues, $"profilePin: unknown profile pin field \"{key}\"");
        }
        if (!NonEmpty(Str(o, "rulesetId"))) Issue(issues, "profilePin: profilePin.rulesetId must be non-empty");
        if (!NonEmpty(Str(o, "profileVersion"))) Issue(issues, "profilePin: profilePin.profileVersion must be non-empty");
        var digest = Str(o, "profileDigest");
        if (digest is null || !System.Text.RegularExpressions.Regex.IsMatch(digest, "^sha256:[0-9a-f]{64}$"))
            Issue(issues, "profilePin: profilePin.profileDigest must be sha256:<64 hex>");
        if (!NonEmpty(Str(o, "runtimeVersion"))) Issue(issues, "profilePin: profilePin.runtimeVersion must be non-empty");
        if (o.ContainsKey("contentPins"))
        {
            if (o["contentPins"] is not JsonArray pins)
            {
                Issue(issues, "profilePin: profilePin.contentPins must be an array");
            }
            else
            {
                for (var i = 0; i < pins.Count; i++)
                {
                    if (pins[i] is not JsonObject entry || !NonEmpty(Str(entry, "id")) || !NonEmpty(Str(entry, "version")))
                        Issue(issues, $"profilePin: profilePin.contentPins[{i}] requires id/version");
                }
            }
        }
    }

    /// <summary>Full v1 snapshot validation (blueprint `validateEncounterSnapshotV1`).</summary>
    public static IReadOnlyList<string> ValidateEncounterSnapshotV1(JsonNode? data)
    {
        var issues = new List<string>();
        if (data is not JsonObject o) return new[] { "snapshot must be an object" };
        foreach (var key in o.Select(kv => kv.Key))
        {
            if (!KnownSnapshotFields.Contains(key)) Issue(issues, $"snapshot has unknown field \"{key}\"");
        }
        var schemaVersion = ContentGuards.FiniteNumber(o["schemaVersion"]);
        if (schemaVersion != SchemaVersion) Issue(issues, $"schemaVersion must be {SchemaVersion}");
        if (!NonEmpty(Str(o, "encounterId"))) Issue(issues, "encounterId must be non-empty");
        ValidateProfilePin(issues, o["profilePin"]);
        var contractDigest = Str(o, "combatContractDigest");
        if (contractDigest is null || !System.Text.RegularExpressions.Regex.IsMatch(contractDigest, "^sha256:[0-9a-f]{64}$"))
            Issue(issues, "combatContractDigest must be sha256:<64 hex>");
        if (o.ContainsKey("contentPins")) ValidateContentPins(issues, o["contentPins"]);
        if (o["combatants"] is not JsonArray combatants || combatants.Count == 0)
        {
            Issue(issues, "combatants must be a non-empty array");
        }
        else
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < combatants.Count; i++)
            {
                ValidateCombatant(issues, combatants[i], i);
                if (combatants[i] is JsonObject c && NonEmpty(Str(c, "id")))
                {
                    var combatantId = Str(c, "id")!;
                    if (!seen.Add(combatantId))
                        Issue(issues, $"combatants[{i}] duplicates id \"{combatantId}\"");
                }
            }
        }
        ValidateOrder(issues, o["order"]);
        if (!IsNonNegativeInteger(o["round"])) Issue(issues, "round must be a non-negative integer");
        if (!(o.ContainsKey("turn") && o["turn"] is null) && !NonEmpty(Str(o, "turn")))
            Issue(issues, "turn must be null or a non-empty combatant id");
        if (!IsNonNegativeInteger(o["seq"])) Issue(issues, "seq must be a non-negative integer");
        if (!IsSafeInteger(o["seed"])) Issue(issues, "seed must be a safe integer");
        if (!IsNonNegativeInteger(o["rngSeq"])) Issue(issues, "rngSeq must be a non-negative integer");
        ValidateProcessedRequests(issues, o["processedRequestIds"]);
        ValidatePrompt(issues, o["pendingPrompt"]);
        ValidateLog(issues, o["log"]);
        if (o.ContainsKey("result")) ValidateResult(issues, o["result"], o["encounterId"]);
        ValidateContext(issues, o["context"]);
        return issues;
    }
}
