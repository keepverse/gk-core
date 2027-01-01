using System.Text.Json.Nodes;

namespace FusionRpg.Core.Progression;

/// <summary>
/// W11 T11.5e canonical structured progression fold (no reply/prose tag parsing,
/// D11). Consumes structured practice events, normalized progression config and
/// structured context; returns deterministic progress/threshold/career/achievement
/// unlocks and reward grants. Relative live-sheet ops from the retired snapshot
/// ruleset model are DROP ADR-0063; canonical hosts apply rewards through
/// canonical sheet/inventory adapters.
/// </summary>
public static class ProgressionFoldCore
{
    const int AppliedMax = 500;
    const int DailyMaxKeys = 256;
    const int UnlockedMax = 256;
    const int PreservedMax = 128;
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static JsonArray CloneArr(JsonArray a) => (JsonArray)JsonNode.Parse(a.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static string Key(string? value) => FusionRpg.Core.WorldSim.InventoryCore.NormalizeCharacterLookupName(value ?? "");

    public static JsonObject Fold(
        JsonNode? configNode,
        JsonArray eventsInput,
        JsonObject? metaInput = null,
        JsonObject? buildInput = null,
        JsonArray? confirmedEvents = null,
        JsonObject? context = null,
        string? turnRef = null,
        double? atMinute = null,
        JsonArray? manualTracks = null,
        JsonObject? sourceRef = null)
    {
        var config = ProgressionConfigCore.ReadProgressionConfig(configNode);
        var meta = metaInput is null ? new JsonObject() : CloneObj(metaInput);
        var appliedIds = new List<string>();
        if (meta["appliedEventIds"] is JsonArray appliedArr)
            foreach (var n in appliedArr) if (Str(n) is string s && s.Length > 0) appliedIds.Add(s);
        var appliedSet = new HashSet<string>(appliedIds, StringComparer.Ordinal);
        var daily = new Dictionary<string, double>(StringComparer.Ordinal);
        if (meta["daily"] is JsonObject dailyObj)
            foreach (var p in dailyObj) if (Num(p.Value) is double d) daily[p.Key] = d;
        var unlocked = new JsonObject();
        if (meta["unlocked"] is JsonObject uObj) foreach (var p in uObj) unlocked[p.Key] = Clone(p.Value);
        var preservedList = new List<string>();
        if (meta["manualAdjustmentPreserved"] is JsonArray pm)
            foreach (var n in pm) if (Str(n) is string s && s.Length > 0) preservedList.Add(s);
        var preservedSet = new HashSet<string>(preservedList, StringComparer.Ordinal);
        var progress = new JsonObject();
        if (meta["progress"] is JsonObject progObj)
            foreach (var p in progObj) if (Num(p.Value) is double v) progress[p.Key] = v;
        else if (meta["live"] is JsonObject liveMeta && liveMeta["progress"] is JsonObject lp)
            foreach (var lpPair in lp) if (Num(lpPair.Value) is double lv) progress[lpPair.Key] = lv;
        var build = buildInput is null ? new JsonObject() : CloneObj(buildInput);
        var workingBuild = CloneObj(build);
        var changed = false;
        var applied = new JsonArray();
        var skipped = new JsonArray();
        var manualPreserved = new JsonArray();
        var thresholds = new JsonArray();
        var unlockedIds = new JsonArray();
        var careerUnlocks = new JsonArray();
        var rewards = new JsonArray();
        var emitted = new JsonArray();
        var confirmedIds = new HashSet<string>(StringComparer.Ordinal);
        if (confirmedEvents is not null)
            foreach (var n in confirmedEvents)
                if (Str(n) is string s) confirmedIds.Add(s);
        var manualSet = new HashSet<string>(StringComparer.Ordinal);
        if (manualTracks is not null)
            foreach (var n in manualTracks)
                if (Str(n) is string s) { manualSet.Add(Key(s)); }
        var ordered = eventsInput.OfType<JsonObject>()
            .Select(e => new
            {
                Event = e,
                EventId = Str(e["eventId"]) ?? "",
                AtMinute = Num(e["atMinute"]) ?? 0,
                TurnRef = Str(e["turnRef"]) ?? "",
            })
            .Where(e => e.EventId.Length > 0)
            .OrderBy(e => e.AtMinute)
            .ThenBy(e => e.TurnRef, StringComparer.Ordinal)
            .ThenBy(e => e.EventId, StringComparer.Ordinal)
            .ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var reachedCareerIds = new HashSet<string>(StringComparer.Ordinal);
        var lastAppliedId = "";
        var baseSourceRef = sourceRef is null ? new JsonObject() : CloneObj(sourceRef);
        void Emit(string kind, string eventId, double at, JsonObject data)
        {
            emitted.Add(new JsonObject
            {
                ["kind"] = kind,
                ["owner"] = "A4",
                ["eventId"] = eventId,
                ["atMinute"] = at,
                ["sourceRef"] = Clone(baseSourceRef),
                ["data"] = data,
            });
        }
        string Skill(string value) => Key(value);
        foreach (var item in ordered)
        {
            var ev = item.Event;
            if (!seen.Add(item.EventId))
            {
                skipped.Add(new JsonObject { ["eventId"] = item.EventId, ["reason"] = "duplicate" });
                continue;
            }
            if (appliedSet.Contains(item.EventId))
            {
                skipped.Add(new JsonObject { ["eventId"] = item.EventId, ["reason"] = "already_applied" });
                continue;
            }
            var trackRaw = Str(ev["trackId"]) ?? "";
            var trackKey = Skill(trackRaw);
            if (manualSet.Contains(trackKey))
            {
                appliedSet.Add(item.EventId);
                applied.Add(item.EventId);
                lastAppliedId = item.EventId;
                appliedIds.Remove(item.EventId);
                appliedIds.Add(item.EventId);
                preservedList.Remove(item.EventId);
                preservedList.Add(item.EventId);
                preservedSet.Add(item.EventId);
                manualPreserved.Add(trackRaw);
                changed = true;
                continue;
            }
            var source = Str(ev["source"]) ?? "";
            var dayBucket = (long)Math.Floor(Math.Max(0, item.AtMinute) / 1440);
            var dailyKey = $"{dayBucket}:{trackKey}:{source}";
            var usedToday = daily.GetValueOrDefault(dailyKey);
            var amount = Num(ev["amount"]) ?? 0;
            if (Num(ev["perDayMax"]) is double pdm)
            {
                var allowed = Math.Max(0, Math.Floor(pdm) - usedToday);
                if (allowed <= 0)
                {
                    skipped.Add(new JsonObject { ["eventId"] = item.EventId, ["reason"] = "daily_max" });
                    continue;
                }
                amount = Math.Min(amount, allowed);
            }
            if (!double.IsFinite(amount) || amount <= 0)
            {
                skipped.Add(new JsonObject { ["eventId"] = item.EventId, ["reason"] = "bad_amount" });
                continue;
            }
            var nextProgress = Num(progress.ContainsKey(trackRaw) ? progress[trackRaw] : null) ?? (Num(progress.ContainsKey(trackKey) ? progress[trackKey] : null) ?? 0);
            nextProgress += amount;
            progress[trackKey] = nextProgress;
            if (trackRaw.Length > 0 && trackRaw != trackKey) progress[trackRaw] = nextProgress;
            appliedSet.Add(item.EventId);
            applied.Add(item.EventId);
            lastAppliedId = item.EventId;
            appliedIds.Remove(item.EventId);
            appliedIds.Add(item.EventId);
            daily[dailyKey] = usedToday + amount;
            changed = true;
            Emit("progress.awarded", $"{item.EventId}:progress.awarded", item.AtMinute, new JsonObject
            {
                ["eventId"] = item.EventId,
                ["trackId"] = trackRaw,
                ["amount"] = amount,
                ["outcome"] = ev.ContainsKey("outcome") ? Clone(ev["outcome"]) : null,
                ["value"] = nextProgress,
                ["sourceReceiptId"] = ev.ContainsKey("sourceReceiptId") ? Clone(ev["sourceReceiptId"]) : null,
            });
            if (config["thresholds"] is JsonArray thresholdArr)
                foreach (var tNode in thresholdArr.OfType<JsonObject>())
                {
                    var thresholdTrack = Str(tNode["trackId"]) ?? "";
                    if (Skill(thresholdTrack) != trackKey) continue;
                    var at = Num(tNode["at"]) ?? 0;
                    if (nextProgress < at) continue;
                    var unlockKey = $"threshold:{trackKey}:{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                    if (unlocked.ContainsKey(unlockKey)) continue;
                    unlocked[unlockKey] = new JsonObject { ["atMinute"] = item.AtMinute, ["eventId"] = item.EventId };
                    thresholds.Add(unlockKey);
                    var careerId = Str(tNode["careerId"]);
                    if (!string.IsNullOrEmpty(careerId)) reachedCareerIds.Add(Key(careerId));
                    changed = true;
                    var data = new JsonObject
                    {
                        ["trackId"] = trackRaw,
                        ["at"] = at,
                        ["value"] = nextProgress,
                        ["eventId"] = item.EventId,
                    };
                    if (careerId is not null) data["careerId"] = careerId;
                    if (Str(tNode["toTier"]) is string toTier) data["toTier"] = toTier;
                    Emit("progress.threshold_reached",
                        $"{item.EventId}:progress.threshold_reached:{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                        item.AtMinute, data);
                }
        }
        var lastAt = atMinute ?? ordered.Select(e => e.AtMinute).DefaultIfEmpty(0).Max();
        var triggerEventId = lastAppliedId.Length > 0 ? lastAppliedId
            : (confirmedIds.Count > 0 ? confirmedIds.Last() : (turnRef ?? $"turn:{lastAt.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        var contextAttainments = new HashSet<string>(StringComparer.Ordinal);
        if (context?["attainments"] is JsonArray atts)
            foreach (var n in atts) if (Str(n) is string s) contextAttainments.Add(s);
        var contextEvents = new HashSet<string>(confirmedIds, StringComparer.Ordinal);
        foreach (var id in applied) if (Str(id) is string s) contextEvents.Add(s);
        if (context?["events"] is JsonArray ce)
            foreach (var n in ce) if (Str(n) is string s) contextEvents.Add(s);
        var snapshotAchievements = new HashSet<string>(StringComparer.Ordinal);
        if (context?["attainments"] is JsonArray ctxAtts)
            foreach (var n in ctxAtts) if (Str(n) is string sid) snapshotAchievements.Add(sid);
        if (context?["achievements"] is JsonArray ctxAch)
            foreach (var n in ctxAch) if (Str(n) is string sid) snapshotAchievements.Add(sid);

        List<string> RequirementKindsMissing(JsonNode? req, JsonObject progressSource, HashSet<string> achievementSource)
        {
            var missing = new List<string>();
            if (req is not JsonObject r) return missing;
            var ctxFacts = context?["facts"] as JsonArray;
            if (r["facts"] is JsonArray facts)
                foreach (var factNode in facts)
                {
                    if (factNode is not JsonObject freq) continue;
                    var id = Str(freq["id"]) ?? "";
                    var source = Str(freq["source"]);
                    var holder = Str(freq["holderId"]);
                    var found = false;
                    if (ctxFacts is not null)
                        foreach (var f in ctxFacts)
                        {
                            if (f is JsonValue fv && fv.TryGetValue<string>(out var fs) && Key(fs) == Key(id)) { found = true; break; }
                            if (f is not JsonObject fo) continue;
                            if (Key(Str(fo["id"]) ?? "") != Key(id)) continue;
                            if (!string.IsNullOrEmpty(source) && Str(fo["source"]) != source) continue;
                            if (!string.IsNullOrEmpty(holder) && Str(fo["holderId"]) is { } fh && Key(fh) != Key(holder)) continue;
                            found = true; break;
                        }
                    if (!found) missing.Add($"fact:{id}");
                }
            if (r["obligations"] is JsonArray obligations)
                foreach (var oNode in obligations.OfType<JsonObject>())
                {
                    var oid = Str(oNode["id"]); var okind = Str(oNode["kind"]); var ostatus = Str(oNode["status"]);
                    var partyInvolved = oNode["partyInvolved"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && pb;
                    var found = false;
                    if (context?["obligations"] is JsonArray ctxObs)
                        foreach (var cNode in ctxObs.OfType<JsonObject>())
                        {
                            if (!string.IsNullOrEmpty(oid) && Str(cNode["id"]) != oid) continue;
                            if (!string.IsNullOrEmpty(okind) && Key(Str(cNode["kind"]) ?? "") != Key(okind)) continue;
                            if (!string.IsNullOrEmpty(ostatus) && Str(cNode["status"]) != ostatus) continue;
                            if (partyInvolved)
                            {
                                var sides = new HashSet<string>(StringComparer.Ordinal)
                                {
                                    Key(Str(cNode["fromId"]) ?? ""), Key(Str(cNode["toId"]) ?? "")
                                };
                                if (!sides.Contains("pc") && !sides.Contains("party") && !sides.Any(side => side.StartsWith("pc:", StringComparison.Ordinal)))
                                    continue;
                            }
                            found = true; break;
                        }
                    if (!found) missing.Add($"obligation:{oid ?? okind ?? ostatus ?? "any"}");
                }
            if (r["reputation"] is JsonArray reputation)
                foreach (var repNode in reputation.OfType<JsonObject>())
                {
                    var npcId = Str(repNode["npcId"]) ?? "";
                    var min = Num(repNode["min"]); var max = Num(repNode["max"]);
                    static string StripNpcPrefix(string value)
                    {
                        var trimmed = value.Trim();
                        return trimmed.StartsWith("npc:", StringComparison.OrdinalIgnoreCase) ? trimmed[4..] : trimmed;
                    }
                    var found = false;
                    if (context?["reputation"] is JsonArray ctxRep)
                        foreach (var cNode in ctxRep.OfType<JsonObject>())
                        {
                            var entryNpc = Str(cNode["npcId"]) ?? "";
                            if (npcId.Length > 0 && Key(StripNpcPrefix(entryNpc)) != Key(StripNpcPrefix(npcId))) continue;
                            var value = Num(cNode["value"]);
                            if (!value.HasValue) continue;
                            if (min.HasValue && value.Value < min.Value) continue;
                            if (max.HasValue && value.Value > max.Value) continue;
                            found = true; break;
                        }
                    if (!found) missing.Add($"reputation:{(npcId.Length > 0 ? npcId : "any")}");
                }
            if (r["presence"] is JsonArray presence)
                foreach (var pNode in presence)
                {
                    var required = Str(pNode) ?? "";
                    if (required.Length == 0) continue;
                    static string StripNpcPrefix2(string value)
                    {
                        var trimmed = value.Trim();
                        return trimmed.StartsWith("npc:", StringComparison.OrdinalIgnoreCase) ? trimmed[4..] : trimmed;
                    }
                    var found = false;
                    if (context?["presence"] is JsonArray ctxPresence)
                        foreach (var entry in ctxPresence)
                        {
                            var present = Str(entry);
                            if (present is null) continue;
                            if (Key(present) == Key(required)
                                || Key(StripNpcPrefix2(present)) == Key(StripNpcPrefix2(required))) { found = true; break; }
                        }
                    if (!found) missing.Add($"presence:{required}");
                }
            if (r["contracts"] is JsonArray contracts)
                foreach (var cNode in contracts.OfType<JsonObject>())
                {
                    var kind = Str(cNode["kind"]); var status = Str(cNode["status"]);
                    var count = Num(cNode["count"]) ?? 1;
                    var matching = 0;
                    if (context?["contracts"] is JsonArray ctxContracts)
                        foreach (var entry in ctxContracts.OfType<JsonObject>())
                        {
                            if (!string.IsNullOrEmpty(kind) && Key(Str(entry["kind"]) ?? "") != Key(kind)) continue;
                            if (!string.IsNullOrEmpty(status) && Key(Str(entry["status"]) ?? "") != Key(status)) continue;
                            matching++;
                        }
                    if (matching < Math.Max(1, (int)count)) missing.Add($"contract:{kind ?? "*"}:{status ?? "*"}");
                }
            if (r["body"] is JsonArray body)
                foreach (var bNode in body.OfType<JsonObject>())
                {
                    var figureId = Str(bNode["figureId"]); var partId = Str(bNode["partId"]);
                    var requiredStatuses = (bNode["statuses"] as JsonArray)?.Select(Str).Where(v => v is not null).Cast<string>().ToList();
                    var found = false;
                    if (context?["body"] is JsonArray ctxBody)
                        foreach (var entry in ctxBody.OfType<JsonObject>())
                        {
                            if (!string.IsNullOrEmpty(figureId) && Key(Str(entry["figureId"]) ?? "") != Key(figureId)) continue;
                            if (!string.IsNullOrEmpty(partId) && Key(Str(entry["partId"]) ?? "") != Key(partId)) continue;
                            if (requiredStatuses is { Count: > 0 })
                            {
                                var statuses = new HashSet<string>(StringComparer.Ordinal);
                                if (entry["statuses"] is JsonArray sa)
                                    foreach (var sn in sa) if (Str(sn) is string sv) statuses.Add(Key(sv));
                                if (entry["status"] is JsonValue sv2 && sv2.TryGetValue<string>(out var s2)) statuses.Add(Key(s2));
                                if (!requiredStatuses.All(status => statuses.Contains(Key(status)))) continue;
                            }
                            found = true; break;
                        }
                    if (!found) missing.Add($"body:{(partId ?? figureId ?? "any")}");
                }
            if (r["items"] is JsonArray items)
                foreach (var iNode in items.OfType<JsonObject>())
                {
                    var reference = Str(iNode["ref"]) ?? "";
                    var requiredCount = Num(iNode["count"]) ?? 1;
                    var have = 0d;
                    if (context?["items"] is JsonArray ctxItems)
                        foreach (var stack in ctxItems.OfType<JsonObject>())
                        {
                            var quantity = Num(stack["quantity"]) ?? 0;
                            if (quantity <= 0) continue;
                            var holder = Str(stack["holder"]) ?? "";
                            if (holder.StartsWith("warehouse:", StringComparison.OrdinalIgnoreCase)) continue;
                            var stackItem = Str(stack["item"]) ?? "";
                            var stackName = Str(stack["name"]) ?? "";
                            if (stackItem == reference || Key(stackName) == Key(reference) || Key(stackItem) == Key(reference))
                                have += quantity;
                        }
                    if (have < requiredCount) missing.Add($"item:{reference}");
                }
            if (r["achievements"] is JsonArray achievements)
                foreach (var aNode in achievements)
                {
                    var id = Str(aNode) ?? "";
                    if (id.Length > 0 && !achievementSource.Contains(id)) missing.Add($"achievement:{id}");
                }
            if (r["events"] is JsonArray evReqs)
                foreach (var eNode in evReqs)
                {
                    var reference = Str(eNode) ?? "";
                    if (reference.Length == 0) continue;
                    var found = contextEvents.Contains(reference) || confirmedIds.Contains(reference);
                    if (!found && context?["events"] is JsonArray eventObjects)
                        foreach (var ceNode in eventObjects)
                        {
                            if (ceNode is JsonValue evv && evv.TryGetValue<string>(out var evs))
                            {
                                if (evs == reference) { found = true; break; }
                            }
                            else if (ceNode is JsonObject ceObj)
                            {
                                var ceId = Str(ceObj["id"]) ?? Str(ceObj["eventId"]) ?? "";
                                var kind = Str(ceObj["kind"]) ?? "";
                                if (ceId == reference || (reference.EndsWith(".*", StringComparison.Ordinal)
                                    && kind.StartsWith(reference[..^1], StringComparison.Ordinal)))
                                { found = true; break; }
                            }
                        }
                    if (!found) missing.Add($"event:{reference}");
                }
            if (r.ContainsKey("minProgress") && Num(r["minProgress"]) is double minProgress)
            {
                var track = Str(r["trackId"]);
                double value;
                if (!string.IsNullOrEmpty(track))
                    value = Num(progressSource.ContainsKey(track) ? progressSource[track] : null)
                        ?? Num(progressSource.ContainsKey(Skill(track)) ? progressSource[Skill(track)] : null) ?? 0;
                else
                    value = progressSource.Count == 0 ? 0 : progressSource.Max(pair => Num(pair.Value) ?? 0);
                if (value < minProgress) missing.Add($"progress:{(string.IsNullOrEmpty(track) ? "any" : track)}:{minProgress}");
            }
            return missing;
        }
        bool RequirementsMet(JsonNode? req, JsonObject? progressOverride = null, HashSet<string>? achievementOverride = null)
        {
            if (req is null) return true;
            var prog = progressOverride ?? progress;
            var ach = achievementOverride ?? snapshotAchievements;
            return RequirementKindsMissing(req, prog, ach).Count == 0;
        }
        bool AchievementWhen(JsonNode? when, string trackId)
        {
            if (when is not JsonObject w) return false;
            var kind = Str(w["kind"]) ?? "";
            var reference = Str(w["ref"]) ?? "";
            var value = Str(w["value"]);
            if (kind == "event") return contextEvents.Contains(reference);
            if (kind == "attainment") return snapshotAchievements.Contains(reference);
            if (kind == "skill")
            {
                var current = Num(progress.ContainsKey(reference) ? progress[reference] : null) ?? (Num(progress.ContainsKey(Skill(reference)) ? progress[Skill(reference)] : null) ?? 0);
                if (value is not null && double.TryParse(value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var threshold))
                    return current >= threshold;
                return current > 0;
            }
            return false;
        }
        if (config["achievements"] is JsonArray achievementArr)
            foreach (var aNode in achievementArr.OfType<JsonObject>())
            {
                var id = Str(aNode["id"]) ?? "";
                if (id.Length == 0 || unlocked.ContainsKey(id)) continue;
                if (!AchievementWhen(aNode["when"], "")) continue;
                if (!RequirementsMet(aNode["requires"])) continue;
                unlocked[id] = new JsonObject { ["atMinute"] = lastAt, ["eventId"] = triggerEventId };
                unlockedIds.Add(id);
                changed = true;
                if (aNode["reward"] is JsonObject reward)
                {
                    var r = CloneObj(reward);
                    rewards.Add(r);
                    Emit("achievement.unlocked", $"achievement:{id}:{triggerEventId}", lastAt,
                        new JsonObject { ["id"] = id, ["reward"] = Clone(reward) });
                }
                else Emit("achievement.unlocked", $"achievement:{id}:{triggerEventId}", lastAt, new JsonObject { ["id"] = id });
            }
        if (config["careers"] is JsonArray careerArr)
            foreach (var careerNode in careerArr.OfType<JsonObject>())
            {
                var id = Str(careerNode["id"]) ?? "";
                if (id.Length == 0) continue;
                var tiers = (careerNode["tiers"] as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
                if (tiers.Count > 0)
                {
                    var previousUnlocked = true;
                    foreach (var tier in tiers)
                    {
                        var tierId = Str(tier["id"]) ?? "";
                        var unlockKey = $"career:{id}:{tierId}";
                        if (unlocked.ContainsKey(unlockKey)) { previousUnlocked = true; continue; }
                        if (!previousUnlocked) break;
                        var hasRequirements = careerNode["requires"] is JsonObject || tier["requires"] is JsonObject;
                        if (!hasRequirements && !reachedCareerIds.Contains(Key(id))) break;
                        if (!RequirementsMet(careerNode["requires"], progress, snapshotAchievements)
                            || !RequirementsMet(tier["requires"], progress, snapshotAchievements)) break;
                        unlocked[unlockKey] = new JsonObject { ["atMinute"] = lastAt, ["eventId"] = triggerEventId };
                        changed = true;
                        var skillId = Str(tier["skillId"]) ?? Str(careerNode["skillId"]) ?? Str(tier["jobId"]) ?? Str(careerNode["jobId"]) ?? id;
                        careerUnlocks.Add($"{id}:{tierId}");
                        Emit("career.unlocked", $"career:{id}:{tierId}:{triggerEventId}", lastAt,
                            new JsonObject { ["id"] = id, ["careerId"] = id, ["tier"] = tierId, ["skillId"] = skillId });
                        break;
                    }
                    continue;
                }
                var singleKey = $"career:{id}";
                if (unlocked.ContainsKey(singleKey)) continue;
                var activated = careerNode["requires"] is JsonObject || reachedCareerIds.Contains(Key(id));
                if (!activated) continue;
                if (!RequirementsMet(careerNode["requires"], progress, snapshotAchievements)) continue;
                unlocked[singleKey] = new JsonObject { ["atMinute"] = lastAt, ["eventId"] = triggerEventId };
                careerUnlocks.Add(id);
                changed = true;
                var singleSkillId = Str(careerNode["skillId"]) ?? Str(careerNode["jobId"]) ?? id;
                Emit("career.unlocked", $"career:{id}:{triggerEventId}", lastAt,
                    new JsonObject { ["id"] = id, ["careerId"] = id, ["skillId"] = singleSkillId });
            }
        var dailyFinal = new JsonObject();
        foreach (var p in daily.OrderBy(p => p.Key, StringComparer.Ordinal).TakeLast(DailyMaxKeys))
            dailyFinal[p.Key] = p.Value;
        VarTrim(appliedIds, AppliedMax, out var appliedFinal);
        VarTrim(preservedList, PreservedMax, out var preservedFinal);
        if (appliedFinal.Count > 0) meta["appliedEventIds"] = new JsonArray(appliedFinal.Select(s => (JsonNode?)s).ToArray());
        else meta.Remove("appliedEventIds");
        if (dailyFinal.Count > 0) meta["daily"] = dailyFinal; else meta.Remove("daily");
        var unlockedFinal = new JsonObject();
        var uKeys = unlocked.Select(p => p.Key).ToList();
        foreach (var key in uKeys.TakeLast(UnlockedMax)) unlockedFinal[key] = Clone(unlocked[key]);
        if (unlockedFinal.Count > 0) meta["unlocked"] = unlockedFinal; else meta.Remove("unlocked");
        if (preservedFinal.Count > 0) meta["manualAdjustmentPreserved"] = new JsonArray(preservedFinal.Select(s => (JsonNode?)s).ToArray());
        else meta.Remove("manualAdjustmentPreserved");
        meta["progress"] = Clone(progress);
        meta["dirty"] = changed;
        return new JsonObject
        {
            ["live"] = new JsonObject { ["progress"] = Clone(progress) },
            ["meta"] = meta,
            ["events"] = emitted,
            ["applied"] = applied,
            ["skipped"] = skipped,
            ["manualAdjustmentPreserved"] = new JsonArray(manualPreserved.Select(n => Str(n)).Where(v => v is not null).Distinct().Select(v => (JsonNode?)v).ToArray()),
            ["thresholds"] = thresholds,
            ["unlocked"] = unlockedIds,
            ["rewards"] = rewards,
            ["careerUnlocks"] = careerUnlocks,
            ["build"] = workingBuild,
            ["changed"] = changed,
        };
    }

    static void VarTrim(List<string> list, int max, out List<string> result)
    {
        result = list.Count <= max ? new List<string>(list) : list.Skip(list.Count - max).ToList();
    }
}
