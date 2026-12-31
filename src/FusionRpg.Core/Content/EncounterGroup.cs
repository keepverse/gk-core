using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>Monster pool item (blueprint `PoolItem`).</summary>
public sealed record PoolItem(
    StoredDocument Doc,
    ContentRef Ref,
    double Weight,
    double ThreatCost,
    int Level,
    int MinCount,
    int MaxCount,
    string SourceKind);

/// <summary>Chosen enemy group (blueprint `EnemyGroup`).</summary>
public sealed record EnemyGroup(PoolItem Pool, int Count);

/// <summary>Deterministic threat budget + weighted enemy-group decision tree (blueprint `encounter-group.ts`).</summary>
public static class EncounterGroup
{
    public static int ComputeThreatBudget(DangerTier dangerTier, int partySize, int partyLevel)
    {
        var baseBudget = ContentVocab.ThreatBudget(dangerTier);
        var sizeFactor = 1 + 0.35 * Math.Max(0, partySize - 1);
        var levelFactor = 1 + 0.15 * Math.Max(0, partyLevel - 1);
        return Math.Max(1, (int)Math.Round(baseBudget * sizeFactor * levelFactor));
    }

    public static ReadResult<IReadOnlyList<PoolItem>> ResolveMonsterPool(
        SnapshotLookup lookup, StoredDocument zoneDoc, JsonObject zoneData)
    {
        if (zoneData["monsterPool"] is not JsonArray rawPool || rawPool.Count == 0)
        {
            return ReadResult<IReadOnlyList<PoolItem>>.Refused(new Refusal(
                "invalid_encounter_zone",
                $"Encounter zone {zoneDoc.Id} has no monsterPool entries.",
                new Dictionary<string, JsonNode?> { ["zoneId"] = JsonValue.Create(zoneDoc.Id) }));
        }

        var pool = new List<PoolItem>();
        foreach (var entryNode in rawPool)
        {
            if (entryNode is not JsonObject entry)
            {
                return ReadResult<IReadOnlyList<PoolItem>>.Refused(new Refusal(
                    "invalid_encounter_zone",
                    $"Encounter zone {zoneDoc.Id} has a malformed monsterPool entry."));
            }
            var resolved = lookup.Local(entry["monsterRef"], new[] { "monster", "npc" }, $"zone {zoneDoc.Id} monsterPool");
            if (!resolved.Ok) return ReadResult<IReadOnlyList<PoolItem>>.Refused(resolved.Refusal!);
            var doc = resolved.Value!.Doc;
            var valid = lookup.Validate(doc, $"Monster template {doc.Id}");
            if (!valid.Ok) return ReadResult<IReadOnlyList<PoolItem>>.Refused(valid.Refusal!);
            var data = SnapshotLookup.DocData(doc);
            var level = ContentGuards.FiniteNumber(data["level"]);
            var threatCost = ContentGuards.FiniteNumber(data["threatCost"]);
            if (level is null || level < 1 || level.Value != Math.Truncate(level.Value)
                || threatCost is null || threatCost <= 0)
            {
                return ReadResult<IReadOnlyList<PoolItem>>.Refused(new Refusal(
                    "invalid_content_document",
                    $"Monster template {doc.Id} needs positive level and threatCost.",
                    new Dictionary<string, JsonNode?>
                    {
                        ["kind"] = JsonValue.Create(doc.Kind),
                        ["id"] = JsonValue.Create(doc.Id),
                    }));
            }
            var baseWeight = ContentGuards.FiniteNumber(entry["weight"]) is > 0 ? ContentGuards.FiniteNumber(entry["weight"])!.Value : 0;
            if (baseWeight <= 0)
            {
                return ReadResult<IReadOnlyList<PoolItem>>.Refused(new Refusal(
                    "invalid_encounter_zone",
                    $"Encounter zone {zoneDoc.Id} monsterPool entry has invalid weight."));
            }
            var templateMin = ContentGuards.IsPositiveInteger(data["minCount"]) ? (int)ContentGuards.FiniteNumber(data["minCount"])!.Value : 1;
            var templateMax = ContentGuards.IsPositiveInteger(data["maxCount"]) ? (int)ContentGuards.FiniteNumber(data["maxCount"])!.Value : 1;
            var minCount = ContentGuards.IsPositiveInteger(entry["minCount"]) ? (int)ContentGuards.FiniteNumber(entry["minCount"])!.Value : templateMin;
            var maxCount = ContentGuards.IsPositiveInteger(entry["maxCount"]) ? (int)ContentGuards.FiniteNumber(entry["maxCount"])!.Value : templateMax;
            if (minCount > maxCount)
            {
                return ReadResult<IReadOnlyList<PoolItem>>.Refused(new Refusal(
                    "invalid_encounter_zone",
                    $"Encounter zone {zoneDoc.Id} monsterPool entry has minCount > maxCount."));
            }
            pool.Add(new PoolItem(
                doc, resolved.Value.Ref, baseWeight, threatCost.Value,
                (int)level.Value, minCount, maxCount,
                doc.Kind == "npc" ? "npc" : "monster"));
        }
        return ReadResult<IReadOnlyList<PoolItem>>.Success(pool);
    }

    public static ReadResult<(IReadOnlyList<EnemyGroup> Groups, double Spent)> ChooseEnemyGroups(
        IReadOnlyList<PoolItem> pool, double threatBudget, int effectiveLevel, int partySize,
        int dangerRank, LevelRange levelRange, HashDeterministicRandom rng)
    {
        var weighted = pool.Select(item => item with
        {
            Weight = EffectiveMonsterWeight(item, effectiveLevel, dangerRank, partySize, levelRange),
        }).ToArray();
        var maxGroups = Math.Min(
            pool.Count,
            Math.Min(1 + (dangerRank >= 2 ? 1 : 0) + (partySize >= 3 ? 1 : 0), 3));

        var remaining = threatBudget;
        var spent = 0.0;
        var groups = new List<EnemyGroup>();
        var used = new HashSet<string>(StringComparer.Ordinal);

        for (var groupIndex = 0; groupIndex < maxGroups; groupIndex++)
        {
            var available = weighted.Where(item => !used.Contains(item.Doc.Id)).ToList();
            if (available.Count == 0) break;
            var candidates = available;
            var branchLabel = "standard";
            if (groupIndex == 0 && dangerRank >= 3)
            {
                var eliteRoll = rng.Roll01("encounter.group", $"elite-check:{groupIndex}");
                var elites = available.Where(item => item.Level >= effectiveLevel && item.Level >= 3).ToList();
                if (eliteRoll < 0.35 && elites.Count > 0)
                {
                    candidates = elites;
                    branchLabel = "elite";
                }
            }
            var pickRoll = rng.Roll01("encounter.group", $"pick:{groupIndex}:{branchLabel}");
            var picked = ForgeRandom.WeightedPick(candidates, item => item.Weight, pickRoll);
            if (picked is null) break;
            var item = picked.Value.Item;

            var shareBudget = remaining;
            if (groupIndex == 0 && maxGroups > 1)
                shareBudget = Math.Max(item.ThreatCost, Math.Ceiling(remaining * 0.65));
            var rawCount = Math.Floor(shareBudget / item.ThreatCost);
            var count = Math.Min(item.MaxCount, Math.Max(item.MinCount, (int)rawCount));
            if (groupIndex > 0)
            {
                var affordable = Math.Floor(remaining / item.ThreatCost);
                if (affordable < item.MinCount) break;
                count = Math.Min(item.MaxCount, Math.Max(item.MinCount, (int)affordable));
            }
            count = Math.Max(1, count);
            var cost = count * item.ThreatCost;
            remaining = Math.Max(0, remaining - Math.Min(remaining, cost));
            spent += cost;
            groups.Add(new EnemyGroup(item, count));
            used.Add(item.Doc.Id);
            if (remaining < weighted.Min(entry => entry.ThreatCost)) break;
        }

        if (groups.Count == 0)
        {
            return ReadResult<(IReadOnlyList<EnemyGroup>, double)>.Refused(new Refusal(
                "enemy_group_unresolved",
                "Could not build an enemy group from the encounter zone monster pool."));
        }
        return ReadResult<(IReadOnlyList<EnemyGroup>, double)>.Success((groups, spent));
    }

    public static double EffectiveMonsterWeight(
        PoolItem item, int effectiveLevel, int dangerRank, int partySize, LevelRange levelRange)
    {
        var factor = 1.0;
        var delta = Math.Max(-2, Math.Min(2, effectiveLevel - item.Level));
        factor *= Math.Max(0.2, 1 + 0.2 * delta);
        if (dangerRank <= 1 && item.Level > levelRange.Max) factor *= 0.35;
        if (dangerRank >= 3 && item.Level >= levelRange.Min) factor *= 1.25;
        factor *= 1 + 0.05 * Math.Max(0, partySize - 1);
        return item.Weight * factor;
    }
}
