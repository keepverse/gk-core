using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Progression;

/// <summary>
/// Progression config normalization and validation issues from snapshot
/// <c>packages/shared/src/features/ext/progression.ts</c> (W10 T10.4a):
/// <c>readProgressionConfig</c> (tolerant runtime reader dropping malformed rows)
/// and <c>progressionConfigIssues</c> (authoring/compileRules validation messages).
/// Pure JSON, no I/O or randomness.
/// </summary>
public static class ProgressionConfigCore
{
    public static readonly string[] PracticeSources = { "check", "action", "challenge", "downtime", "fight" };
    public static readonly string[] PracticeOn = { "success", "failure", "any" };
    static readonly string[] FactSources = { "story", "studioFacts", "settingEvidence", "prose", "worldgen" };
    static readonly string[] ObligationStatuses = { "open", "fulfilled", "broken", "expired" };
    static readonly string[] AchievementKinds = { "attainment", "skill", "event" };

    static string Trimmed(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";

    static bool IsRecord(JsonNode? node) => node is JsonObject;

    static long? IntValue(JsonNode? node, long min, long max)
    {
        if (node is not JsonValue v || !v.TryGetValue<double>(out var d)) return null;
        if (!double.IsFinite(d) || Math.Floor(d) != d || d < min || d > max) return null;
        return (long)d;
    }

    static string Key(string? value) => InventoryCore.NormalizeCharacterLookupName(value ?? "");

    static bool ValidText(string value)
    {
        foreach (var c in value)
            if (c <= 0x1f || c == 0x7f || c == '[' || c == ']') return false;
        return true;
    }

    static bool ValidTierId(string value)
    {
        if (value.Length < 1 || value.Length > 80) return false;
        foreach (var c in value)
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' || c == '_' || c == ':' || c == '-'))
                return false;
        return true;
    }

    static List<string>? ReadTextList(JsonNode? raw, int maxItems = 32)
    {
        if (raw is not JsonArray arr) return null;
        var list = new List<string>();
        foreach (var node in arr)
        {
            var entry = Trimmed(node);
            if (entry.Length == 0 || entry.Length > 160 || !ValidText(entry)) continue;
            list.Add(entry);
        }
        if (list.Count > maxItems) list = list.Take(maxItems).ToList();
        if (list.Count == 0) return null;
        return list.Distinct(StringComparer.Ordinal).ToList();
    }

    static JsonObject? ReadRequirements(JsonNode? raw)
    {
        if (raw is not JsonObject obj) return null;
        var req = new JsonObject();
        var trackId = Trimmed(obj["trackId"]);
        if (trackId.Length > 0) req["trackId"] = trackId;
        if (IntValue(obj["minProgress"], 0, 9999) is long minProgress) req["minProgress"] = minProgress;
        if (obj["facts"] is JsonArray factsRaw)
        {
            var facts = new JsonArray();
            foreach (var node in factsRaw.TakeWhile(_ => facts.Count < 32))
            {
                if (node is not JsonObject entry) continue;
                var id = Trimmed(entry["id"]);
                if (id.Length == 0) continue;
                var sourceTrimmed = Trimmed(entry["source"]);
                var source = FactSources.Contains(sourceTrimmed) ? sourceTrimmed : null;
                var holderTrimmed = Trimmed(entry["holderId"]);
                var holderId = holderTrimmed.Length > 0 ? holderTrimmed : null;
                var fact = new JsonObject { ["id"] = id };
                if (source is not null) fact["source"] = source;
                if (holderId is not null) fact["holderId"] = holderId;
                facts.Add(fact);
                if (facts.Count == 32) break;
            }
            if (facts.Count > 0) req["facts"] = facts;
        }
        if (obj["obligations"] is JsonArray obligationsRaw)
        {
            var obligations = new JsonArray();
            foreach (var node in obligationsRaw)
            {
                if (node is not JsonObject entry) continue;
                var id = Trimmed(entry["id"]); var kind = Trimmed(entry["kind"]);
                var status = Trimmed(entry["status"]);
                var validStatus = ObligationStatuses.Contains(status) ? status : null;
                var partyInvolved = entry["partyInvolved"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && pb;
                if (id.Length == 0 && kind.Length == 0 && validStatus is null && !partyInvolved) continue;
                var o = new JsonObject();
                if (id.Length > 0) o["id"] = id;
                if (kind.Length > 0) o["kind"] = kind;
                if (validStatus is not null) o["status"] = validStatus;
                if (partyInvolved) o["partyInvolved"] = true;
                obligations.Add(o);
                if (obligations.Count == 16) break;
            }
            if (obligations.Count > 0) req["obligations"] = obligations;
        }
        if (obj["reputation"] is JsonArray reputationRaw)
        {
            var reputation = new JsonArray();
            foreach (var node in reputationRaw)
            {
                if (node is not JsonObject entry) continue;
                var npcId = Trimmed(entry["npcId"]);
                long? TruncNumber(JsonNode? n)
                {
                    if (n is JsonValue nv && nv.TryGetValue<double>(out var d) && double.IsFinite(d)) return (long)Math.Truncate(d);
                    return null;
                }
                var min = TruncNumber(entry["min"]); var max = TruncNumber(entry["max"]);
                if (npcId.Length == 0 && min is null && max is null) continue;
                var r = new JsonObject();
                if (npcId.Length > 0) r["npcId"] = npcId;
                if (min is not null) r["min"] = min;
                if (max is not null) r["max"] = max;
                reputation.Add(r);
                if (reputation.Count == 16) break;
            }
            if (reputation.Count > 0) req["reputation"] = reputation;
        }
        if (obj.ContainsKey("presence") && ReadTextList(obj["presence"], 32) is { Count: > 0 } presence)
            req["presence"] = new JsonArray(presence.Select(x => (JsonNode?)x).ToArray());
        if (obj["contracts"] is JsonArray contractsRaw)
        {
            var contracts = new JsonArray();
            foreach (var node in contractsRaw)
            {
                if (node is not JsonObject entry) continue;
                var kind = Trimmed(entry["kind"]); var status = Trimmed(entry["status"]);
                var count = IntValue(entry["count"], 1, 999);
                if (kind.Length == 0 && status.Length == 0 && count is null) continue;
                var c = new JsonObject();
                if (kind.Length > 0) c["kind"] = kind;
                if (status.Length > 0) c["status"] = status;
                if (count is not null) c["count"] = count;
                contracts.Add(c);
                if (contracts.Count == 16) break;
            }
            if (contracts.Count > 0) req["contracts"] = contracts;
        }
        if (obj["body"] is JsonArray bodyRaw)
        {
            var body = new JsonArray();
            foreach (var node in bodyRaw)
            {
                if (node is not JsonObject entry) continue;
                var figureId = Trimmed(entry["figureId"]); var partId = Trimmed(entry["partId"]);
                var statuses = ReadTextList(entry["statuses"], 12);
                if (figureId.Length == 0 && partId.Length == 0 && statuses is null) continue;
                var b = new JsonObject();
                if (figureId.Length > 0) b["figureId"] = figureId;
                if (partId.Length > 0) b["partId"] = partId;
                if (statuses is not null) b["statuses"] = new JsonArray(statuses.Select(x => (JsonNode?)x).ToArray());
                body.Add(b);
                if (body.Count == 16) break;
            }
            if (body.Count > 0) req["body"] = body;
        }
        if (obj["items"] is JsonArray itemsRaw)
        {
            var items = new JsonArray();
            foreach (var node in itemsRaw)
            {
                if (node is not JsonObject entry) continue;
                var reference = Trimmed(entry["ref"]);
                var count = IntValue(entry["count"], 1, 999999);
                if (reference.Length == 0 || count is null) continue;
                items.Add(new JsonObject { ["ref"] = reference, ["count"] = count });
                if (items.Count == 16) break;
            }
            if (items.Count > 0) req["items"] = items;
        }
        if (obj.ContainsKey("achievements") && ReadTextList(obj["achievements"], 32) is { Count: > 0 } achievements)
            req["achievements"] = new JsonArray(achievements.Select(x => (JsonNode?)x).ToArray());
        if (obj.ContainsKey("events") && ReadTextList(obj["events"], 32) is { Count: > 0 } events)
            req["events"] = new JsonArray(events.Select(x => (JsonNode?)x).ToArray());
        return req.Count > 0 ? req : null;
    }

    static JsonObject? ReadReward(JsonNode? raw)
    {
        if (raw is not JsonObject obj) return null;
        var reward = new JsonObject();
        if (obj["items"] is JsonArray itemsRaw)
        {
            var items = new JsonArray();
            foreach (var node in itemsRaw)
            {
                if (node is not JsonObject entry) continue;
                var reference = Trimmed(entry["ref"]);
                var count = IntValue(entry["count"], 1, 999999);
                if (reference.Length == 0 || count is null) continue;
                items.Add(new JsonObject { ["ref"] = reference, ["count"] = count });
                if (items.Count == 16) break;
            }
            if (items.Count > 0) reward["items"] = items;
        }
        if (obj["currency"] is JsonObject currency)
        {
            var unit = Trimmed(currency["unit"]);
            var amount = IntValue(currency["amount"], 1, 1_000_000_000);
            if (unit.Length > 0 && amount is not null)
                reward["currency"] = new JsonObject { ["unit"] = unit, ["amount"] = amount };
        }
        var attainmentId = Trimmed(obj["attainmentId"]);
        if (attainmentId.Length > 0 && attainmentId.Length <= 120 && ValidText(attainmentId))
            reward["attainmentId"] = attainmentId;
        return reward.Count > 0 ? reward : null;
    }

    static JsonObject? ReadTrainingConfig(JsonNode? raw)
    {
        if (raw is not JsonObject obj) return null;
        if (IntValue(obj["minutes"], 0, 100000) is not long minutes) return null;
        var training = new JsonObject { ["minutes"] = minutes };
        if (obj["currency"] is JsonObject currency)
        {
            var unit = Trimmed(currency["unit"]);
            var amount = IntValue(currency["amount"], 1, 1_000_000_000);
            if (unit.Length > 0 && amount is not null)
                training["currency"] = new JsonObject { ["unit"] = unit, ["amount"] = amount };
        }
        if (obj["items"] is JsonArray itemsRaw)
        {
            var items = new JsonArray();
            foreach (var node in itemsRaw)
            {
                if (node is not JsonObject item) continue;
                var reference = Trimmed(item["ref"]);
                var count = IntValue(item["count"], 1, 999999);
                if (reference.Length == 0 || count is null) continue;
                items.Add(new JsonObject { ["ref"] = reference, ["count"] = count });
            }
            if (items.Count > 0) training["items"] = items;
        }
        var teacherId = Trimmed(obj["teacherId"]);
        if (teacherId.Length > 0) training["teacherId"] = teacherId;
        if (obj["hours"] is JsonObject hours)
        {
            var fromHour = IntValue(hours["fromHour"], 0, 24);
            var toHour = IntValue(hours["toHour"], 0, 24);
            if (fromHour is not null && toHour is not null)
                training["hours"] = new JsonObject { ["fromHour"] = fromHour, ["toHour"] = toHour };
        }
        return training;
    }

    public static JsonObject ReadProgressionConfig(JsonNode? raw)
    {
        if (raw is not JsonObject obj) return new JsonObject();
        var config = new JsonObject();
        if (obj["practice"] is JsonArray practiceRaw)
        {
            var practice = new JsonArray();
            foreach (var node in practiceRaw)
            {
                if (node is not JsonObject entry) continue;
                var trackId = Trimmed(entry["trackId"]);
                var source = Trimmed(entry["source"]);
                var amount = IntValue(entry["amount"], 1, 99);
                if (trackId.Length == 0 || !PracticeSources.Contains(source) || amount is null) continue;
                var onRaw = Trimmed(entry["on"]);
                var on = PracticeOn.Contains(onRaw) ? onRaw : null;
                long? perDayMax = null;
                if (entry.ContainsKey("perDayMax"))
                {
                    perDayMax = IntValue(entry["perDayMax"], 1, 9999);
                    if (perDayMax is null) continue;
                }
                var match = Trimmed(entry["match"]);
                var rule = new JsonObject { ["trackId"] = trackId, ["source"] = source, ["amount"] = amount };
                if (on is not null) rule["on"] = on;
                if (perDayMax is not null) rule["perDayMax"] = perDayMax;
                if (match.Length > 0) rule["match"] = match;
                practice.Add(rule);
            }
            if (practice.Count > 0) config["practice"] = practice;
        }
        if (obj["careers"] is JsonArray careersRaw)
        {
            var careers = new JsonArray();
            foreach (var node in careersRaw)
            {
                if (node is not JsonObject entry) continue;
                var id = Trimmed(entry["id"]);
                if (id.Length == 0) continue;
                var career = new JsonObject { ["id"] = id };
                var labelKey = Trimmed(entry["labelKey"]);
                if (labelKey.Length > 0) career["labelKey"] = labelKey;
                var jobId = Trimmed(entry["jobId"]);
                if (jobId.Length > 0) career["jobId"] = jobId;
                var skillId = Trimmed(entry["skillId"]);
                if (skillId.Length > 0) career["skillId"] = skillId;
                var toTier = Trimmed(entry["toTier"]);
                if (toTier.Length > 0) career["toTier"] = toTier;
                if (entry.ContainsKey("practiceAmount") && IntValue(entry["practiceAmount"], 1, 99) is long practiceAmount)
                    career["practiceAmount"] = practiceAmount;
                if (ReadRequirements(entry["requires"]) is { } requires) career["requires"] = requires;
                if (ReadTrainingConfig(entry["training"]) is { } training) career["training"] = training;
                if (entry["tiers"] is JsonArray tiersRaw)
                {
                    var tiers = new JsonArray();
                    foreach (var tierNode in tiersRaw)
                    {
                        if (tierNode is not JsonObject tierRaw) continue;
                        var tierId = Trimmed(tierRaw["id"]);
                        if (tierId.Length == 0 || !ValidTierId(tierId)) continue;
                        var tier = new JsonObject { ["id"] = tierId };
                        var tierLabelKey = Trimmed(tierRaw["labelKey"]);
                        if (tierLabelKey.Length > 0) tier["labelKey"] = tierLabelKey;
                        var tierToTier = Trimmed(tierRaw["toTier"]);
                        if (tierToTier.Length > 0) tier["toTier"] = tierToTier;
                        var tierJobId = Trimmed(tierRaw["jobId"]);
                        if (tierJobId.Length > 0) tier["jobId"] = tierJobId;
                        var tierSkillId = Trimmed(tierRaw["skillId"]);
                        if (tierSkillId.Length > 0) tier["skillId"] = tierSkillId;
                        if (tierRaw.ContainsKey("practiceAmount") && IntValue(tierRaw["practiceAmount"], 1, 99) is long tierPractice)
                            tier["practiceAmount"] = tierPractice;
                        if (ReadRequirements(tierRaw["requires"]) is { } tierRequires) tier["requires"] = tierRequires;
                        if (ReadTrainingConfig(tierRaw["training"]) is { } tierTraining) tier["training"] = tierTraining;
                        tiers.Add(tier);
                    }
                    if (tiers.Count > 0) career["tiers"] = tiers;
                }
                careers.Add(career);
            }
            if (careers.Count > 0) config["careers"] = careers;
        }
        if (obj["achievements"] is JsonArray achievementsRaw)
        {
            var achievements = new JsonArray();
            foreach (var node in achievementsRaw)
            {
                if (node is not JsonObject entry || entry["when"] is not JsonObject when) continue;
                var id = Trimmed(entry["id"]);
                var kind = Trimmed(when["kind"]);
                var reference = Trimmed(when["ref"]);
                if (id.Length == 0 || reference.Length == 0 || !AchievementKinds.Contains(kind)) continue;
                var value = Trimmed(when["value"]);
                var whenObj = new JsonObject { ["kind"] = kind, ["ref"] = reference };
                if (value.Length > 0) whenObj["value"] = value;
                var achievement = new JsonObject { ["id"] = id, ["when"] = whenObj };
                var labelKey = Trimmed(entry["labelKey"]);
                if (labelKey.Length > 0) achievement["labelKey"] = labelKey;
                if (entry["hidden"] is JsonValue hv && hv.TryGetValue<bool>(out var hidden) && hidden) achievement["hidden"] = true;
                if (ReadRequirements(entry["requires"]) is { } requires) achievement["requires"] = requires;
                if (ReadReward(entry["reward"]) is { } reward) achievement["reward"] = reward;
                achievements.Add(achievement);
            }
            if (achievements.Count > 0) config["achievements"] = achievements;
        }
        if (obj["thresholds"] is JsonArray thresholdsRaw)
        {
            var thresholds = new JsonArray();
            foreach (var node in thresholdsRaw)
            {
                if (node is not JsonObject entry) continue;
                var trackId = Trimmed(entry["trackId"]);
                var at = IntValue(entry["at"], 1, 99);
                if (trackId.Length == 0 || at is null) continue;
                var threshold = new JsonObject { ["trackId"] = trackId, ["at"] = at };
                var label = Trimmed(entry["label"]); var toTier = Trimmed(entry["toTier"]); var careerId = Trimmed(entry["careerId"]);
                if (label.Length > 0) threshold["label"] = label;
                if (toTier.Length > 0) threshold["toTier"] = toTier;
                if (careerId.Length > 0) threshold["careerId"] = careerId;
                thresholds.Add(threshold);
            }
            if (thresholds.Count > 0) config["thresholds"] = thresholds;
        }
        if (obj["autoAdvance"] is JsonValue av && av.TryGetValue<bool>(out var autoAdvance))
            config["autoAdvance"] = autoAdvance;
        return config;
    }

    static void AddRequirementsIssues(JsonObject parent, string field, string path, List<string> issues)
    {
        if (!parent.ContainsKey(field)) return;
        if (parent[field] is not JsonObject raw)
        {
            issues.Add($"{path} must be an object");
            return;
        }
        if (raw.ContainsKey("trackId") && Trimmed(raw["trackId"]).Length == 0) issues.Add($"{path}.trackId must be a string");
        if (raw.ContainsKey("minProgress") && IntValue(raw["minProgress"], 0, 9999) is null)
            issues.Add($"{path}.minProgress must be an integer 0..9999");
        foreach (var key in new[] { "facts", "obligations", "reputation", "presence", "contracts", "body", "items", "achievements", "events" })
            if (raw.ContainsKey(key) && raw[key] is not JsonArray) issues.Add($"{path}.{key} must be an array");
        if (raw["items"] is JsonArray items)
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i] as JsonObject;
                if (item is null || Trimmed(item["ref"]).Length == 0 || IntValue(item["count"], 1, 999999) is null)
                    issues.Add($"{path}.items[{i}] needs ref and positive count");
            }
        if (raw["events"] is JsonArray events)
            for (var i = 0; i < events.Count; i++)
                if (Trimmed(events[i]).Length == 0) issues.Add($"{path}.events[{i}] must be a non-empty string");
    }

    static void AddRewardIssues(JsonObject parent, string field, string path, List<string> issues)
    {
        if (!parent.ContainsKey(field)) return;
        if (parent[field] is not JsonObject raw)
        {
            issues.Add($"{path} must be an object");
            return;
        }
        if (raw.ContainsKey("items"))
        {
            if (raw["items"] is not JsonArray items) issues.Add($"{path}.items must be an array");
            else
                for (var i = 0; i < items.Count; i++)
                {
                    var item = items[i] as JsonObject;
                    if (item is null || Trimmed(item["ref"]).Length == 0 || IntValue(item["count"], 1, 999999) is null)
                        issues.Add($"{path}.items[{i}] needs ref and positive count");
                }
        }
        if (raw.ContainsKey("currency"))
        {
            var currency = raw["currency"] as JsonObject;
            if (currency is null || Trimmed(currency["unit"]).Length == 0 || IntValue(currency["amount"], 1, 1_000_000_000) is null)
                issues.Add($"{path}.currency needs unit and positive integer amount");
        }
        if (raw.ContainsKey("attainmentId") && Trimmed(raw["attainmentId"]).Length == 0)
            issues.Add($"{path}.attainmentId must be a string");
    }

    public static List<string> ProgressionConfigIssues(JsonNode? raw, IReadOnlyList<string>? availableSkillIds = null)
    {
        var issues = new List<string>();
        if (raw is null) return issues;
        if (raw is not JsonObject obj)
        {
            issues.Add("progression must be an object");
            return issues;
        }
        HashSet<string>? skillIds = null;
        if (availableSkillIds is not null)
        {
            skillIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in availableSkillIds)
            {
                var k = Key(id);
                if (k.Length > 0) skillIds.Add(k);
            }
        }
        bool KnownSkill(string trackId) => skillIds is null || skillIds.Contains(Key(trackId));

        if (obj.ContainsKey("practice"))
        {
            if (obj["practice"] is not JsonArray practice) issues.Add("progression.practice must be an array");
            else
                for (var i = 0; i < practice.Count; i++)
                {
                    if (practice[i] is not JsonObject entry) { issues.Add($"progression.practice[{i}] must be an object"); continue; }
                    var trackId = Trimmed(entry["trackId"]);
                    if (trackId.Length == 0) issues.Add($"progression.practice[{i}].trackId is required");
                    else if (!KnownSkill(trackId)) issues.Add($"progression.practice[{i}].trackId names unknown skill {trackId}");
                    if (!PracticeSources.Contains(Trimmed(entry["source"]))) issues.Add($"progression.practice[{i}].source is invalid");
                    if (IntValue(entry["amount"], 1, 99) is null) issues.Add($"progression.practice[{i}].amount must be an integer 1..99");
                    if (entry.ContainsKey("on") && !PracticeOn.Contains(Trimmed(entry["on"]))) issues.Add($"progression.practice[{i}].on is invalid");
                    if (entry.ContainsKey("perDayMax") && IntValue(entry["perDayMax"], 1, 9999) is null)
                        issues.Add($"progression.practice[{i}].perDayMax must be a positive integer");
                }
        }
        if (obj.ContainsKey("careers"))
        {
            if (obj["careers"] is not JsonArray careers) issues.Add("progression.careers must be an array");
            else
                for (var i = 0; i < careers.Count; i++)
                {
                    if (careers[i] is not JsonObject entry) { issues.Add($"progression.careers[{i}] must be an object"); continue; }
                    if (Trimmed(entry["id"]).Length == 0) issues.Add($"progression.careers[{i}].id is required");
                    if (entry.ContainsKey("skillId") && Trimmed(entry["skillId"]).Length == 0) issues.Add($"progression.careers[{i}].skillId must be a string");
                    if (entry.ContainsKey("jobId") && Trimmed(entry["jobId"]).Length == 0) issues.Add($"progression.careers[{i}].jobId must be a string");
                    if (entry.ContainsKey("practiceAmount") && IntValue(entry["practiceAmount"], 1, 99) is null)
                        issues.Add($"progression.careers[{i}].practiceAmount must be an integer 1..99");
                    AddRequirementsIssues(entry, "requires", $"progression.careers[{i}].requires", issues);
                    if (entry.ContainsKey("tiers"))
                    {
                        if (entry["tiers"] is not JsonArray tiers) issues.Add($"progression.careers[{i}].tiers must be an array");
                        else
                        {
                            var seenTiers = new HashSet<string>(StringComparer.Ordinal);
                            for (var ti = 0; ti < tiers.Count; ti++)
                            {
                                if (tiers[ti] is not JsonObject tier) { issues.Add($"progression.careers[{i}].tiers[{ti}] must be an object"); continue; }
                                var tierId = Trimmed(tier["id"]);
                                if (tierId.Length == 0) issues.Add($"progression.careers[{i}].tiers[{ti}].id is required");
                                else if (seenTiers.Contains(tierId.ToLowerInvariant())) issues.Add($"progression.careers[{i}].tiers[{ti}].id is duplicated");
                                else seenTiers.Add(tierId.ToLowerInvariant());
                                if (tier.ContainsKey("practiceAmount") && IntValue(tier["practiceAmount"], 1, 99) is null)
                                    issues.Add($"progression.careers[{i}].tiers[{ti}].practiceAmount must be an integer 1..99");
                                if (tier.ContainsKey("training"))
                                {
                                    if (tier["training"] is not JsonObject training)
                                        issues.Add($"progression.careers[{i}].tiers[{ti}].training must be an object");
                                    else
                                    {
                                        if (IntValue(training["minutes"], 0, 100000) is null)
                                            issues.Add($"progression.careers[{i}].tiers[{ti}].training.minutes must be a non-negative integer");
                                        if (training.ContainsKey("currency"))
                                        {
                                            var cur = training["currency"] as JsonObject;
                                            if (cur is null || Trimmed(cur["unit"]).Length == 0 || IntValue(cur["amount"], 1, 1_000_000_000) is null)
                                                issues.Add($"progression.careers[{i}].tiers[{ti}].training.currency needs unit and positive integer amount");
                                        }
                                        if (training.ContainsKey("items") && training["items"] is not JsonArray)
                                            issues.Add($"progression.careers[{i}].tiers[{ti}].training.items must be an array");
                                        if (training.ContainsKey("hours"))
                                        {
                                            var hrs = training["hours"] as JsonObject;
                                            if (hrs is null || IntValue(hrs["fromHour"], 0, 24) is null || IntValue(hrs["toHour"], 0, 24) is null)
                                                issues.Add($"progression.careers[{i}].tiers[{ti}].training.hours must be 0..24");
                                        }
                                    }
                                }
                                AddRequirementsIssues(tier, "requires", $"progression.careers[{i}].tiers[{ti}].requires", issues);
                            }
                        }
                    }
                    if (entry.ContainsKey("training"))
                    {
                        if (entry["training"] is not JsonObject training)
                        {
                            issues.Add($"progression.careers[{i}].training must be an object");
                            continue;
                        }
                        if (IntValue(training["minutes"], 0, 100000) is null)
                            issues.Add($"progression.careers[{i}].training.minutes must be a non-negative integer");
                        if (training.ContainsKey("currency"))
                        {
                            var cur = training["currency"] as JsonObject;
                            if (cur is null || Trimmed(cur["unit"]).Length == 0 || IntValue(cur["amount"], 1, 1_000_000_000) is null)
                                issues.Add($"progression.careers[{i}].training.currency needs unit and positive integer amount");
                        }
                        if (training.ContainsKey("items"))
                        {
                            if (training["items"] is not JsonArray items)
                                issues.Add($"progression.careers[{i}].training.items must be an array");
                            else
                                for (var ii = 0; ii < items.Count; ii++)
                                {
                                    var item = items[ii] as JsonObject;
                                    if (item is null || Trimmed(item["ref"]).Length == 0 || !ValidText(Trimmed(item["ref"])) || IntValue(item["count"], 1, 999999) is null)
                                        issues.Add($"progression.careers[{i}].training.items[{ii}] needs ref and positive integer count");
                                }
                        }
                        if (training.ContainsKey("teacherId") && Trimmed(training["teacherId"]).Length == 0)
                            issues.Add($"progression.careers[{i}].training.teacherId must be a string");
                        if (training.ContainsKey("hours"))
                        {
                            var hrs = training["hours"] as JsonObject;
                            if (hrs is null || IntValue(hrs["fromHour"], 0, 24) is null || IntValue(hrs["toHour"], 0, 24) is null)
                                issues.Add($"progression.careers[{i}].training.hours must be 0..24");
                        }
                    }
                }
        }
        if (obj.ContainsKey("achievements"))
        {
            if (obj["achievements"] is not JsonArray achievements) issues.Add("progression.achievements must be an array");
            else
                for (var i = 0; i < achievements.Count; i++)
                {
                    var entry = achievements[i] as JsonObject;
                    var when = entry?["when"] as JsonObject;
                    if (entry is null || when is null) { issues.Add($"progression.achievements[{i}] needs when"); continue; }
                    if (Trimmed(entry["id"]).Length == 0) issues.Add($"progression.achievements[{i}].id is required");
                    if (!AchievementKinds.Contains(Trimmed(when["kind"]))) issues.Add($"progression.achievements[{i}].when.kind is invalid");
                    if (Trimmed(when["ref"]).Length == 0) issues.Add($"progression.achievements[{i}].when.ref is required");
                    AddRequirementsIssues(entry, "requires", $"progression.achievements[{i}].requires", issues);
                    AddRewardIssues(entry, "reward", $"progression.achievements[{i}].reward", issues);
                }
        }
        if (obj.ContainsKey("thresholds"))
        {
            if (obj["thresholds"] is not JsonArray thresholds) issues.Add("progression.thresholds must be an array");
            else
                for (var i = 0; i < thresholds.Count; i++)
                {
                    if (thresholds[i] is not JsonObject entry) { issues.Add($"progression.thresholds[{i}] must be an object"); continue; }
                    var trackId = Trimmed(entry["trackId"]);
                    if (trackId.Length == 0) issues.Add($"progression.thresholds[{i}].trackId is required");
                    else if (!KnownSkill(trackId)) issues.Add($"progression.thresholds[{i}].trackId names unknown skill {trackId}");
                    if (IntValue(entry["at"], 1, 99) is null) issues.Add($"progression.thresholds[{i}].at must be an integer 1..99");
                    if (entry.ContainsKey("toTier") && Trimmed(entry["toTier"]).Length == 0)
                        issues.Add($"progression.thresholds[{i}].toTier must be a non-empty string");
                    if (entry.ContainsKey("careerId") && Trimmed(entry["careerId"]).Length == 0)
                        issues.Add($"progression.thresholds[{i}].careerId must be a non-empty string");
                }
        }
        if (obj.ContainsKey("autoAdvance") && !(obj["autoAdvance"] is JsonValue av && av.TryGetValue<bool>(out _)))
            issues.Add("progression.autoAdvance must be boolean");
        return issues;
    }
}
