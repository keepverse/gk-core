using System.Text.Json.Nodes;

namespace FusionRpg.Core.Checkpoint;

/// <summary>Auto-checkpoint row seen by the prune selector.</summary>
public sealed record AutoCheckpointRow(string Id, string TriggerType, string CreatedAt);

/// <summary>
/// Pure checkpoint metadata helpers from snapshot <c>services/game/checkpoint.service.ts</c>
/// (W8 T8.2d-1, U3). The allow-list is generated from the shared feature registry
/// (80 keys; legacy V1 18 keys) and verified against the snapshot's compiled lifecycle.
/// </summary>
public static class CheckpointMetadata
{
    public const string CapturedKeysField = "__capturedKeys";
    public const int MaxAutoCheckpointsPerTrigger = 5;

    /// <summary><c>CHECKPOINT_GAME_METADATA_KEYS</c> in frozen declaration/key order (80 keys).</summary>
    public static readonly IReadOnlyList<string> CheckpointGameMetadataKeys = new[]
    {
        "gameCharacterCards", "gamePartyCharacterIds", "gamePartySheet", "gameNpcs", "gameJournal",
        "gamePlayerNotes", "gameInventory", "gameInventedItems", "gameLootedFights", "gameStartingGearTaken",
        "gameWorldOverview", "gameStoryArc", "gamePlotTwists", "gamePartyArcs", "gamePreviousSessionSummaries",
        "gameTime", "gameWeather", "gameMorale", "gameStory", "gameStorySpends", "gameWidgetState",
        "gameActionLibrary", "gameActionReceipt", "gameSurvival", "gameAffect", "gameWfe", "gameEnrichment",
        "gameIntelligence", "gameStudioFacts", "gamePromptBudget", "gameExtensions", "gameFeatureDefaultsVersion",
        "gameSim", "gameClimate", "gameActionLog", "gameBlueprint", "gameEconomy", "gameContracts",
        "gameContractsTurn", "gameProgression", "gameRulesetAdvancementBase", "gameTownVisit", "gameTownSpot",
        "gameWorldWalk", "gameBodyStatus", "gameBodyLegalTargets", "gameBodyCapabilities", "gameBodyInjuries",
        "gameBodyEvents", "gameAgenda", "gameAffectDeltas", "gameAffectSources", "gameAffectCarry",
        "gameItemRepairReceipts", "gameKnownFacts", "gameWorldRegions", "gameWorldRegionDelta",
        "gameNarrationPending", "gameAbsence", "gameSkip", "gameDefeat", "gameSituation", "gameDrama",
        "gameGrid", "gameOverlays", "gameWorldTemplate", "gameDead", "gameLifecycleReceipt", "gameRipening",
        "gameDramaCandidates", "gamePreset", "gameUnfinishedScenes", "gameTransitStop", "gameGridObserved",
        "gameWorldPlaceId", "gamePendingScene", "gameCadence", "gameAnswer", "gameRefusal", "enableCustomWidgets",
    };

    /// <summary><c>CHECKPOINT_GAME_METADATA_KEYS_V1</c>: keys captured before the State Editor fields (18 keys).</summary>
    public static readonly IReadOnlyList<string> CheckpointGameMetadataKeysV1 = new[]
    {
        "gameCharacterCards", "gamePartyCharacterIds", "gamePartySheet", "gameNpcs", "gameJournal",
        "gamePlayerNotes", "gameInventory", "gameInventedItems", "gameLootedFights", "gameStartingGearTaken",
        "gameWorldOverview", "gameStoryArc", "gamePlotTwists", "gamePartyArcs", "gamePreviousSessionSummaries",
        "gameTime", "gameWeather", "gameMorale",
    };

    /// <summary>Extension ledger engine types (<c>EXTENSION_ENGINE_TYPES</c> values, declaration order).</summary>
    public static readonly IReadOnlyList<string> ExtensionLedgerEngineTypes = new[]
    {
        "experience:marinara-engine.sim", "experience:marinara-engine.knowledge",
        "experience:marinara-engine.body", "experience:marinara-engine.loot",
        "experience:marinara-engine.check", "experience:marinara-engine.actions",
        "experience:marinara-engine.ecology", "experience:marinara-engine.epoch",
        "experience:marinara-engine.person", "experience:marinara-engine.natural",
        "experience:marinara-engine.society", "experience:marinara-engine.situation",
        "experience:marinara-engine.defeat", "experience:marinara-engine.regions",
        "experience:marinara-engine.sandbox", "experience:marinara-engine.history",
        "experience:marinara-engine.faction", "experience:marinara-engine.deck",
        "experience:marinara-engine.local-env",
    };

    // ── Extension flags (shared lifecycle extensionFlag/isExtensionEnabled) ──

    /// <summary>Absent flag = off; accepts full metadata (with <c>gameExtensions</c>) or the map alone.</summary>
    public static bool IsExtensionEnabled(JsonObject? source, string id)
    {
        if (source is null) return false;
        var map = source["gameExtensions"] is JsonObject ge ? ge : source;
        if (!map.TryGetPropertyValue(id, out var raw) || raw is null) return false;
        if (raw is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
        if (raw is JsonObject flag)
            return flag["enabled"] is JsonValue ev && ev.TryGetValue<bool>(out var enabled) && enabled;
        return false;
    }

    // ── Character ids / party sheet revision ────────────────────────────────

    /// <summary>A chat's characterIds column (JSON string or array) as unique non-empty strings.</summary>
    public static IReadOnlyList<string> ReadCheckpointCharacterIds(JsonNode? raw)
    {
        JsonNode? value = raw;
        if (raw is JsonValue rv && rv.TryGetValue<string>(out var text))
        {
            try
            {
                value = JsonNode.Parse(text);
            }
            catch
            {
                return Array.Empty<string>();
            }
        }
        if (value is not JsonArray array) return Array.Empty<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var output = new List<string>();
        foreach (var item in array)
        {
            if (item is not JsonValue iv || !iv.TryGetValue<string>(out var id)) continue;
            if (id.Trim().Length == 0) continue;
            if (seen.Add(id)) output.Add(id);
        }
        return output;
    }

    public static double GamePartySheetRevision(JsonObject metadata)
    {
        if (metadata["gamePartySheetRevision"] is JsonValue v && v.TryGetValue<double>(out var value)
            && double.IsFinite(value) && value >= 0 && Math.Floor(value) == value)
            return value;
        return 0;
    }

    // ── Captured game metadata ──────────────────────────────────────────────

    /// <summary>Allow-listed keys present in metadata, copied by value, plus the key list it covered.</summary>
    public static JsonObject CaptureGameMetadata(JsonObject metadata)
    {
        var captured = new JsonObject();
        foreach (var key in CheckpointGameMetadataKeys)
            if (metadata.TryGetPropertyValue(key, out var value))
                captured[key] = JsonRecord.Clone(value);
        captured[CapturedKeysField] = JsonArrayOf(CheckpointGameMetadataKeys);
        return captured;
    }

    static JsonArray JsonArrayOf(IEnumerable<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values) array.Add(value);
        return array;
    }

    /// <summary>Keys a capture covered: named ones filtered through today's list, or V1 when unnamed.</summary>
    static IReadOnlyList<string> CapturedKeys(JsonObject captured)
    {
        if (captured[CapturedKeysField] is not JsonArray named) return CheckpointGameMetadataKeysV1;
        var namedStrings = new HashSet<string>(
            named.OfType<JsonValue>()
                .Where(v => v.TryGetValue<string>(out _))
                .Select(v => { v.TryGetValue<string>(out var s); return s!; }),
            StringComparer.Ordinal);
        return CheckpointGameMetadataKeys.Where(namedStrings.Contains).ToList();
    }

    /// <summary>
    /// Metadata patch restoring a capture: captured keys put back, keys the capture never
    /// saw cleared when present now; party-sheet revision moves forward and the inventory
    /// turn telling record is dropped when those keys were restored.
    /// </summary>
    public static JsonObject BuildGameMetadataRestore(JsonObject captured, JsonObject current)
    {
        var patch = new JsonObject();
        foreach (var key in CapturedKeys(captured))
        {
            if (captured.TryGetPropertyValue(key, out var value))
            {
                patch[key] = JsonRecord.Clone(value);
            }
            else if (current.TryGetPropertyValue(key, out var currentValue) && currentValue is not null)
            {
                patch[key] = null;
            }
        }
        if (patch.ContainsKey("gamePartySheet"))
            patch["gamePartySheetRevision"] = GamePartySheetRevision(current) + 1;
        if (patch.ContainsKey("gameInventory"))
            patch["gameInventoryTurn"] = null;
        return patch;
    }

    // ── World edits capture ─────────────────────────────────────────────────

    /// <summary>Captured hand-edits layer <c>{ edits }</c> (null when no world). Optional premise for OPEN_WORLD.</summary>
    public static JsonObject? CaptureCheckpointWorldEdits(JsonObject metadata)
    {
        if (metadata["gameWorld"] is not JsonObject world) return null;
        var result = new JsonObject();
        world.TryGetPropertyValue("edits", out var rawEdits);
        result["edits"] = rawEdits is null ? null : JsonRecord.Clone(rawEdits);
        if (IsExtensionEnabled(metadata, "OPEN_WORLD")
            && world["brief"] is JsonObject brief
            && brief["premise"] is JsonValue pv && pv.TryGetValue<string>(out var premise))
            result["premise"] = premise;
        return result;
    }

    // ── WFE pair validation (checkpointWfePairProblem) ──────────────────────

    /// <summary>Returns "incomplete", "invalid", or null when the WFE/enrichment pair is coherent.</summary>
    public static string? CheckpointWfePairProblem(JsonObject captured)
    {
        var projectionPresent = captured.ContainsKey("gameWfe") && captured["gameWfe"] is not null;
        var pointerPresent = captured.ContainsKey("gameEnrichment") && captured["gameEnrichment"] is not null;
        if (!pointerPresent) return projectionPresent ? "incomplete" : null;
        if (captured["gameEnrichment"] is not JsonObject pointer) return "invalid";
        var validPointer = IsNumberOne(pointer["version"])
            && new[] { "finalDigest", "enrichmentDigest", "journalDigest", "packageRef" }.All(key =>
                pointer[key] is JsonValue pv && pv.TryGetValue<string>(out var s) && s.Length > 0);
        if (!validPointer) return "invalid";
        if (!projectionPresent) return null;
        if (captured["gameWfe"] is not JsonObject projection) return "invalid";
        var validProjection = IsNumberOne(projection["version"])
            && projection["lastSettledDay"] is JsonValue lv && lv.TryGetValue<double>(out var day) && double.IsFinite(day)
            && projection["grievances"] is JsonArray
            && projection["warCauses"] is JsonArray
            && projection["seeds"] is JsonArray;
        return validProjection ? null : "invalid";
    }

    static bool IsNumberOne(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<double>(out var d) && d == 1;

    // ── Auto-checkpoint prune selection (DB delete stays in the adapter) ─────

    /// <summary>
    /// Oldest auto-checkpoints beyond the per-trigger cap (manual never pruned). <paramref name="protectId"/>
    /// survives regardless of a same-millisecond createdAt tie; evicts down to the cap including it.
    /// </summary>
    public static IReadOnlyList<string> SelectAutoPruneOverflow(IReadOnlyList<AutoCheckpointRow> autoRows, string? protectId = null)
    {
        var order = new List<string>();
        var byTrigger = new Dictionary<string, List<AutoCheckpointRow>>(StringComparer.Ordinal);
        foreach (var row in autoRows)
        {
            if (row.TriggerType == "manual") continue;
            if (!byTrigger.TryGetValue(row.TriggerType, out var bucket))
            {
                bucket = new List<AutoCheckpointRow>();
                byTrigger[row.TriggerType] = bucket;
                order.Add(row.TriggerType);
            }
            bucket.Add(row);
        }

        var overflow = new List<string>();
        foreach (var trigger in order)
        {
            var bucket = byTrigger[trigger];
            if (bucket.Count <= MaxAutoCheckpointsPerTrigger) continue;
            // Newest first; createdAt ISO strings sort lexically, id breaks same-millisecond ties descending.
            var sorted = bucket.OrderBy(row => row, Comparer<AutoCheckpointRow>.Create((a, b) =>
                a.CreatedAt == b.CreatedAt
                    ? (string.CompareOrdinal(a.Id, b.Id) < 0 ? 1 : -1)
                    : (string.CompareOrdinal(a.CreatedAt, b.CreatedAt) < 0 ? 1 : -1))).ToList();
            var keep = new HashSet<string>(StringComparer.Ordinal);
            if (protectId is not null && sorted.Any(row => row.Id == protectId)) keep.Add(protectId);
            foreach (var row in sorted)
            {
                if (keep.Count >= MaxAutoCheckpointsPerTrigger) break;
                keep.Add(row.Id);
            }
            foreach (var row in sorted)
                if (!keep.Contains(row.Id)) overflow.Add(row.Id);
        }
        return overflow;
    }
}
