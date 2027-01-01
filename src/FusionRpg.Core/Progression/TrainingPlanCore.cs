using System.Text.Json.Nodes;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Progression;

/// <summary>
/// Shared progression/training pure core from snapshot progression.ts
/// (requirementsMissing, event matching, matchesTrainingItem, coinFamilyFor,
/// trainingStageFor, jobIdForCareer, planTrainingCore) — W10 T10.4b.
/// Reuses TrainingEligibility from availableTraining and W8 CoinPaymentCore.
/// </summary>
public static class TrainingPlanCore
{
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string Str0(JsonNode? node) => Str(node) ?? "";
    static string Trimmed(JsonNode? node) => Str0(node).Trim();
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static double Num0(JsonNode? node) => Num(node) ?? 0;
    static bool Truthy(JsonNode? node)
    {
        if (node is null) return false;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s)) return s.Length > 0;
            if (v.TryGetValue<double>(out var d)) return d != 0 && !double.IsNaN(d);
            if (v.TryGetValue<int>(out var i)) return i != 0;
            if (v.TryGetValue<long>(out var l)) return l != 0;
        }
        return true;
    }
    static string Key(string? value) => InventoryCore.NormalizeCharacterLookupName(value ?? "");
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;

    static string? ConfirmedEventActual(JsonObject ev)
    {
        if (ev["data"] is not JsonObject data) return null;
        foreach (var field in new[] { "value", "status", "outcome", "actionId", "kind" })
            if (data[field] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0) return s;
        return null;
    }

    static bool EventMatchesProgressionRef(string reference, string? value, JsonObject ev)
    {
        if (reference.Length == 0) return false;
        var refKey = Key(reference);
        var eventId = Str0(ev["eventId"]);
        var kind = Str0(ev["kind"]);
        if (refKey == Key(eventId) || refKey == Key(kind))
        {
            if (string.IsNullOrEmpty(value)) return true;
            var actual = ConfirmedEventActual(ev);
            if (actual is not null && Key(actual) == Key(value)) return true;
            if (ev["data"] is JsonObject data)
                foreach (var pair in data)
                    if (pair.Value is JsonValue ov && ov.TryGetValue<string>(out var s) && Key(s) == Key(value)) return true;
            return false;
        }
        if (kind == "knowledge.gained")
        {
            var data = ev["data"] as JsonObject;
            var factId = data is null ? "" : Trimmed(data["factId"]);
            if (factId.Length > 0 && (refKey == Key(factId) || refKey == $"fact:{Key(factId)}" || refKey == $"knowledge:{Key(factId)}" || refKey == $"knowledge.fact:{Key(factId)}"))
            {
                var stance = data!["stance"] is null ? "" : Trimmed(data["stance"]);
                return string.IsNullOrEmpty(value) || Key(stance.Length == 0 ? "knows" : stance) == Key(value);
            }
        }
        if (reference.EndsWith(".*", StringComparison.Ordinal) && kind.StartsWith(reference[..^1], StringComparison.Ordinal))
            return string.IsNullOrEmpty(value) || Key(Trimmed(JsonValue.Create(value))) == Key(ConfirmedEventActual(ev) ?? "");
        return false;
    }

    static string StripNpcPrefix(string value) => value.StartsWith("npc:", StringComparison.OrdinalIgnoreCase) ? value[4..] : value;

    public static List<string> ProgressionRequirementsMissing(JsonNode? requires, JsonNode? context)
    {
        var missing = new List<string>();
        if (requires is not JsonObject req) return missing;
        var ctx = context as JsonObject ?? new JsonObject();
        var events = OfType<JsonObject>(ctx["confirmedEvents"]);
        var facts = OfType<JsonObject>(ctx["facts"]);
        if (req["facts"] is JsonArray factReqs)
            foreach (var node in factReqs)
            {
                if (node is not JsonObject fact) continue;
                var found = facts.Any(entry =>
                    Key(Str0(entry["id"])) == Key(Str0(fact["id"]))
                    && (Trimmed(fact["source"]).Length == 0 || Str0(entry["source"]) == Str0(fact["source"]))
                    && (Trimmed(fact["holderId"]).Length == 0 || Trimmed(entry["holderId"]).Length == 0
                        || Key(Str0(entry["holderId"])) == Key(Str0(fact["holderId"]))));
                if (!found) missing.Add($"fact:{Str0(fact["id"])}");
            }
        if (req["obligations"] is JsonArray obligationReqs)
            foreach (var node in obligationReqs)
            {
                if (node is not JsonObject obligation) continue;
                var found = OfType<JsonObject>(ctx["obligations"]).Any(entry =>
                {
                    var reqId = Trimmed(obligation["id"]);
                    if (reqId.Length > 0 && Str(entry["id"]) != Str(obligation["id"])) return false;
                    var reqKind = Trimmed(obligation["kind"]);
                    if (reqKind.Length > 0 && Key(Str0(entry["kind"])) != Key(reqKind)) return false;
                    var reqStatus = Trimmed(obligation["status"]);
                    if (reqStatus.Length > 0 && Str(entry["status"]) != Str(obligation["status"])) return false;
                    if (obligation["partyInvolved"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && pb)
                    {
                        var sides = new HashSet<string>(StringComparer.Ordinal)
                        {
                            Key(Str0(entry["fromId"])), Key(Str0(entry["toId"])),
                        };
                        if (!sides.Contains("pc") && !sides.Contains("party")
                            && !sides.Any(side => side.StartsWith("pc:", StringComparison.Ordinal))) return false;
                    }
                    return true;
                });
                if (!found)
                    missing.Add($"obligation:{(!string.IsNullOrEmpty(Str(obligation["id"])) ? Str(obligation["id"]) : !string.IsNullOrEmpty(Str(obligation["kind"])) ? Str(obligation["kind"]) : !string.IsNullOrEmpty(Str(obligation["status"])) ? Str(obligation["status"]) : "any")}");
            }
        if (req["reputation"] is JsonArray reputationReqs)
            foreach (var node in reputationReqs)
            {
                if (node is not JsonObject reputation) continue;
                var npcId = Str(reputation["npcId"]);
                var npcClean = npcId is null ? null : StripNpcPrefix(npcId);
                var found = OfType<JsonObject>(ctx["reputation"]).Any(entry =>
                {
                    if (npcId is not null && Key(StripNpcPrefix(Str0(entry["npcId"]))) != Key(npcClean!)) return false;
                    var value = entry["value"] is null ? double.NaN : Num(entry["value"]) ?? double.NaN;
                    if (reputation.ContainsKey("min") && reputation["min"] is not null && value < Num0(reputation["min"])) return false;
                    if (reputation.ContainsKey("max") && reputation["max"] is not null && value > Num0(reputation["max"])) return false;
                    return true;
                });
                if (!found) missing.Add($"reputation:{(npcId ?? "any")}");
            }
        if (req["presence"] is JsonArray presenceReqs)
            foreach (var node in presenceReqs)
            {
                var presence = Str0(node);
                var present = OfType<JsonValue>(ctx["presence"]).Any(entry =>
                {
                    var text = entry.TryGetValue<string>(out var s) ? s : "";
                    return Key(text) == Key(presence) || Key(StripNpcPrefix(text)) == Key(StripNpcPrefix(presence));
                });
                if (!present) missing.Add($"presence:{presence}");
            }
        if (req["contracts"] is JsonArray contractReqs)
            foreach (var node in contractReqs)
            {
                if (node is not JsonObject contract) continue;
                var reqKind = Trimmed(contract["kind"]); var reqStatus = Trimmed(contract["status"]);
                var matching = OfType<JsonObject>(ctx["contracts"]).Count(entry =>
                    (reqKind.Length == 0 || Key(Str0(entry["kind"])) == Key(reqKind))
                    && (reqStatus.Length == 0 || Key(Str0(entry["status"])) == Key(reqStatus)));
                var needed = Math.Max(1, contract.ContainsKey("count") && contract["count"] is not null ? Num0(contract["count"]) : 1);
                if (matching < needed)
                    missing.Add($"contract:{(string.IsNullOrEmpty(reqKind) ? "*" : reqKind)}:{(string.IsNullOrEmpty(reqStatus) ? "*" : reqStatus)}");
            }
        if (req["body"] is JsonArray bodyReqs)
            foreach (var node in bodyReqs)
            {
                if (node is not JsonObject body) continue;
                var found = OfType<JsonObject>(ctx["body"]).Any(entry =>
                {
                    if (Trimmed(body["figureId"]).Length > 0 && Key(Str0(entry["figureId"])) != Key(Str0(body["figureId"]))) return false;
                    if (Trimmed(body["partId"]).Length > 0 && Key(Str0(entry["partId"])) != Key(Str0(body["partId"]))) return false;
                    if (body["statuses"] is JsonArray statuses && statuses.Count > 0)
                    {
                        var entryStatuses = entry["statuses"] is JsonArray arr
                            ? arr.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? Key(s) : "").ToList()
                            : entry["status"] is JsonValue sv && sv.TryGetValue<string>(out var status) && status.Length > 0
                                ? new List<string> { Key(status) } : new List<string>();
                        if (!statuses.All(st => entryStatuses.Contains(Key(Str0(st))))) return false;
                    }
                    return true;
                });
                if (!found) missing.Add($"body:{(!string.IsNullOrEmpty(Str(body["partId"])) ? Str(body["partId"]) : !string.IsNullOrEmpty(Str(body["figureId"])) ? Str(body["figureId"]) : "any")}");
            }
        if (req["items"] is JsonArray itemReqs)
            foreach (var node in itemReqs)
            {
                if (node is not JsonObject item) continue;
                var reference = Str0(item["ref"]);
                double have = 0;
                foreach (var stack in OfType<JsonObject>(ctx["items"]))
                {
                    if (!(Num0(stack["quantity"]) > 0)) continue;
                    var holder = stack["holder"];
                    if (Truthy(holder) && Str(holder) is string h && h.StartsWith("warehouse:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Str(stack["item"]) == reference || Key(Str0(stack["name"])) == Key(reference) || Key(Str(stack["item"]) ?? "") == Key(reference))
                        have += Num0(stack["quantity"]);
                }
                if (have < Num0(item["count"])) missing.Add($"item:{reference}");
            }
        if (req["achievements"] is JsonArray achievementReqs)
            foreach (var node in achievementReqs)
            {
                var achievement = Str0(node);
                if (!OfType<JsonValue>(ctx["achievements"]).Any(entry => Key(entry.TryGetValue<string>(out var s) ? s : "") == Key(achievement)))
                    missing.Add($"achievement:{achievement}");
            }
        if (req["events"] is JsonArray eventReqs)
            foreach (var node in eventReqs)
            {
                var reference = Str0(node);
                if (!events.Any(ev => EventMatchesProgressionRef(reference, null, ev))) missing.Add($"event:{reference}");
            }
        if (req.ContainsKey("minProgress") && req["minProgress"] is not null)
        {
            var minProgress = Num0(req["minProgress"]);
            var track = Str(req["trackId"]);
            double value;
            if (!string.IsNullOrEmpty(track))
                value = ctx["progress"] is JsonObject prog && prog.ContainsKey(track) ? Num0(prog[track]) : 0;
            else
            {
                value = 0;
                if (ctx["progress"] is JsonObject all)
                    foreach (var pair in all)
                    {
                        var n = Num(pair.Value);
                        if (n is not null && n.Value > value) value = n.Value;
                    }
            }
            if (value < minProgress) missing.Add($"progress:{(string.IsNullOrEmpty(track) ? "any" : track)}:{minProgress.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        }
        return missing;
    }

    static List<T> OfType<T>(JsonNode? node) where T : JsonNode =>
        node is JsonArray arr ? arr.OfType<T>().ToList() : new List<T>();

    public static bool MatchesTrainingItem(JsonObject stack, string reference)
    {
        if (Truthy(stack["broken"])) return false;
        double condition = 1;
        if (stack.ContainsKey("condition") && stack["condition"] is not null) condition = Num0(stack["condition"]);
        if (!(condition > 0)) return false;
        if (Str(stack["item"]) == reference) return true;
        return !reference.Contains('/') && !reference.StartsWith("coin:", StringComparison.Ordinal)
            && Key(Str0(stack["name"])) == Key(reference);
    }

    public static string JobIdForCareer(JsonObject config)
    {
        var jobId = Str(config["jobId"]);
        if (!string.IsNullOrEmpty(jobId))
        {
            var numbered = System.Text.RegularExpressions.Regex.Match(jobId, "^job(\\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return numbered.Success ? "career" + numbered.Groups[1].Value : jobId;
        }
        return Str0(config["id"]);
    }

    public static JsonObject? TrainingStageFor(JsonObject career, JsonObject build, JsonObject? definition, string? baseSkillId = null)
    {
        var stages = career["tiers"] is JsonArray tiers ? tiers.OfType<JsonObject>().ToList() : new List<JsonObject>();
        var ranks = definition?["resolution"]?["proficiencyTiers"] is JsonArray rankArr ? rankArr.OfType<JsonObject>().ToList() : new List<JsonObject>();
        var baseId = baseSkillId ?? (Str(career["skillId"]) ?? JobIdForCareer(career));
        foreach (var stage in stages)
        {
            var skillId = Str(stage["skillId"]); if (string.IsNullOrEmpty(skillId)) skillId = baseId;
            JsonNode? heldNode = build["skills"] is JsonObject skills && skills.ContainsKey(skillId!) ? skills[skillId!] : null;
            var held = heldNode is null ? "untrained" : Str0(heldNode);
            var target = Str(stage["toTier"]) ?? (Str(career["toTier"]) ?? "trained");
            var rank = ranks.FindIndex(r => Str(r["id"]) == target);
            var matches = rank < 0
                ? Key(held) != Key(target)
                : rank > ranks.FindIndex(r => Str(r["id"]) == held);
            if (matches) return stage;
        }
        return stages.Count > 0 ? stages[^1] : null;
    }

    public static JsonArray CoinFamilyFor(string unit, JsonArray? provided = null)
    {
        var normalizedUnit = Key(unit);
        var reference = unit.StartsWith("coin:", StringComparison.Ordinal) ? unit : $"coin:{unit}";
        if (provided is not null && provided.Count > 0)
        {
            var match = provided.OfType<JsonObject>().Any(coin =>
                Key(Str0(coin["item"])) == Key(reference) || Key(Str0(coin["item"])) == Key(unit) || Key(Str0(coin["name"])) == normalizedUnit);
            if (match) return (JsonArray)JsonNode.Parse(provided.ToJsonString())!;
        }
        return new JsonArray(new JsonObject
        {
            ["item"] = reference,
            ["name"] = unit.StartsWith("coin:", StringComparison.Ordinal) ? unit[5..] : unit,
            ["value"] = 1,
        });
    }

    static string Hex(uint value) => value.ToString("x", System.Globalization.CultureInfo.InvariantCulture);

    static JsonObject Refuse(string code, List<string>? missing = null)
    {
        var result = new JsonObject { ["ok"] = false, ["code"] = code };
        if (missing is not null) result["missing"] = new JsonArray(missing.Select(x => (JsonNode?)x).ToArray());
        return result;
    }

    static JsonObject JsonNumber(double? value) => new JsonObject { ["value"] = value };

    public static JsonObject Plan(JsonObject input, TrainingEligibility available) => PlanWithCareers(input, available.Careers);

    public static JsonObject PlanWithCareers(JsonObject input, JsonArray availableCareersJson)
    {
        var config = ProgressionConfigCore.ReadProgressionConfig(input["config"]);
        var careers = config["careers"] is JsonArray careerArr ? careerArr.OfType<JsonObject>().ToList() : new List<JsonObject>();
        if (careers.Count == 0) return Refuse("no_training_config");
        var wanted = Key(Trimmed(input["careerId"]));
        var careerConfig = careers.FirstOrDefault(c =>
            Key(Str0(c["id"])) == wanted
            || (Str(c["jobId"]) is string jobId && jobId.Length > 0 && Key(jobId) == wanted)
            || Key(JobIdForCareer(c)) == wanted);
        if (careerConfig is null) return Refuse("unknown_career");
        var jobId = JobIdForCareer(careerConfig);
        var availableCareers = availableCareersJson.OfType<JsonObject>().ToList();
        var availableCareer = availableCareers.FirstOrDefault(c => Key(Str0(c["id"])) == Key(jobId))
            ?? availableCareers.FirstOrDefault(c => c["job"] is JsonObject j && Key(Str0(j["name"])) == Key(jobId))
            ?? availableCareers.FirstOrDefault(c => Key(Str0(c["id"])) == Key(Str0(careerConfig["id"])));
        if (availableCareer is null) return Refuse("unknown_career");
        var tiers = careerConfig["tiers"] is JsonArray tierArr ? tierArr.OfType<JsonObject>().ToList() : new List<JsonObject>();
        var baseSkillId = Str(careerConfig["skillId"]) is string cs && cs.Length > 0 ? cs : Str0(availableCareer["id"]);
        JsonObject? selectedTier = null;
        if (tiers.Count > 0)
        {
            var tierId = Str(input["tierId"]);
            if (!string.IsNullOrEmpty(tierId))
            {
                selectedTier = tiers.FirstOrDefault(t => Key(Str0(t["id"])) == Key(tierId));
                if (selectedTier is null) return Refuse("unknown_career");
            }
            else
            {
                var buildObj = input["build"] as JsonObject ?? new JsonObject();
                selectedTier = TrainingStageFor(careerConfig, buildObj, input["definition"] as JsonObject, baseSkillId);
            }
        }
        var inventory = input["inventory"] as JsonArray ?? new JsonArray();
        var held = inventory.OfType<JsonObject>().Where(stack =>
            !Truthy(stack["holder"]) && Num0(stack["quantity"]) > 0 && !Truthy(stack["broken"])
            && (stack.ContainsKey("condition") && stack["condition"] is not null ? Num0(stack["condition"]) : 1) > 0).ToList();
        if (!(availableCareer["unlocked"] is JsonValue uv && uv.TryGetValue<bool>(out var unlocked) && unlocked))
            return Refuse("not_eligible");
        var supplied = availableCareer["supplied"] is JsonValue sv && sv.TryGetValue<bool>(out var sb) && sb;
        if (!supplied)
        {
            var heldNames = new HashSet<string>(held.Select(stack => Key(Str0(stack["name"]))), StringComparer.Ordinal);
            var job = availableCareer["job"] as JsonObject ?? new JsonObject();
            var tool = Str(job["tool"]); var material = Str(job["material"]);
            if (!string.IsNullOrEmpty(tool) && !heldNames.Contains(Key(tool))) return Refuse("missing_tool", new List<string> { tool });
            if (!string.IsNullOrEmpty(material) && !heldNames.Contains(Key(material))) return Refuse("missing_material", new List<string> { material });
            return Refuse("missing_supplies");
        }
        if (careerConfig.ContainsKey("requires") || (selectedTier is not null && selectedTier.ContainsKey("requires")))
        {
            var context = input["context"] is JsonObject c ? CloneObj(c) : new JsonObject();
            var progress = new JsonObject();
            if (context["progress"] is JsonObject cp) foreach (var pair in cp) progress[pair.Key] = Clone(pair.Value);
            if (input["live"] is JsonObject live && live["progress"] is JsonObject lp) foreach (var pair in lp) progress[pair.Key] = Clone(pair.Value);
            context["progress"] = progress;
            if (!context.ContainsKey("items") || context["items"] is null) context["items"] = Clone(inventory);
            var missing = ProgressionRequirementsMissing(careerConfig["requires"], context).Count
                + ProgressionRequirementsMissing(selectedTier?["requires"], context).Count;
            if (missing > 0) return Refuse("not_eligible");
        }
        var skillId = selectedTier is not null && !string.IsNullOrEmpty(Str(selectedTier["skillId"])) ? Str(selectedTier["skillId"])! : baseSkillId;
        var build = input["build"] as JsonObject ?? new JsonObject();
        JsonNode? currentTierNode = build["skills"] is JsonObject skills && skills.ContainsKey(skillId) ? skills[skillId] : null;
        var currentTier = currentTierNode is null ? null : Str0(currentTierNode);
        var practiceAmount = selectedTier is not null && selectedTier["practiceAmount"] is not null
            ? Num(selectedTier["practiceAmount"])
            : Num(careerConfig["practiceAmount"]);
        var targetTier = selectedTier is not null && Str(selectedTier["toTier"]) is string st && st.Length > 0
            ? st
            : Str(careerConfig["toTier"]) is string ct && ct.Length > 0 ? ct : "trained";
        var mode = "advance";
        string? tier = null;
        var trained = availableCareer["trained"] is JsonValue tv && tv.TryGetValue<bool>(out var tb) && tb;
        if (selectedTier is not null)
        {
            if (!string.IsNullOrEmpty(currentTier) && Key(currentTier) == Key(targetTier))
            {
                if (practiceAmount is null) return Refuse("not_allowed");
                mode = "practice";
            }
            else tier = targetTier;
        }
        else if (trained && practiceAmount is not null)
            mode = "practice";
        else tier = targetTier;
        bool AllowsSkill(JsonObject op)
        {
            var skillKey = Key(Str0(op["skill"]));
            var career = availableCareers.FirstOrDefault(c =>
                (c["job"] is JsonObject job && Key(Str0(job["name"])) == skillKey)
                || Key(Str0(c["id"])) == skillKey);
            if (career is null) return true;
            var careerUnlocked = career["unlocked"] is JsonValue uv2 && uv2.TryGetValue<bool>(out var ub) && ub;
            var careerTrained = career["trained"] is JsonValue tv2 && tv2.TryGetValue<bool>(out var tb2) && tb2;
            var opTierKey = Key(Str0(op["tier"]));
            return careerUnlocked && (careerTrained || opTierKey == "trained" || opTierKey == Key("Đã học"));
        }
        if (mode == "advance")
        {
            var allowed = AllowsSkill(new JsonObject { ["op"] = "advance", ["skill"] = skillId, ["tier"] = tier ?? "trained" });
            if (!allowed && !AllowsSkill(new JsonObject { ["op"] = "advance", ["skill"] = Str0(availableCareer["id"]), ["tier"] = tier ?? "trained" }))
                return Refuse("not_allowed");
        }
        JsonObject? training = selectedTier is not null && selectedTier["training"] is JsonObject tt ? tt : careerConfig["training"] as JsonObject;
        if (training is null) return Refuse("no_training_config");
        var minutes = Num0(training["minutes"]);
        var teacherId = Str(training["teacherId"]);
        if (!string.IsNullOrEmpty(teacherId))
        {
            var present = input["presentTeachers"] is JsonArray pt && pt.OfType<JsonValue>().Any(v => v.TryGetValue<string>(out var s) && s == teacherId);
            if (!present) return Refuse("teacher_missing", new List<string> { teacherId });
        }
        if (mode == "advance")
        {
            var ranks = input["definition"] is JsonObject def && def["resolution"] is JsonObject res && res["proficiencyTiers"] is JsonArray rankArr
                ? rankArr.OfType<JsonObject>().ToList() : new List<JsonObject>();
            var target = ranks.FindIndex(r => Str(r["id"]) == tier);
            if (currentTier == tier || (target >= 0 && ranks.FindIndex(r => Str(r["id"]) == currentTier) > target))
                return Refuse("not_allowed");
        }
        if (training["hours"] is JsonObject hours)
        {
            if (input["time"] is not JsonObject time || !(time["hour"] is JsonValue hv && hv.TryGetValue<double>(out var hourValue) && double.IsFinite(hourValue)))
                return Refuse("time_unavailable");
            var hour = Math.Truncate(hourValue);
            var fromHour = Num0(hours["fromHour"]); var toHour = Num0(hours["toHour"]);
            var inWindow = fromHour == toHour ? true : fromHour < toHour ? hour >= fromHour && hour < toHour : hour >= fromHour || hour < toHour;
            if (!inWindow) return Refuse("time_window");
        }
        if (input.ContainsKey("availableMinutes") && input["availableMinutes"] is not null && minutes > Num0(input["availableMinutes"]))
            return Refuse("insufficient_time");
        JsonObject? currencyResponse = null;
        var currencyConfig = training["currency"] as JsonObject;
        if (currencyConfig is not null)
        {
            var family = CoinFamilyFor(Str0(currencyConfig["unit"]), input["coinFamily"] as JsonArray);
            var paid = CoinPaymentCore.PayGameInventoryCoins(inventory, null, family, Num0(currencyConfig["amount"]));
            if (!paid.Ok) return Refuse("cannot_afford");
            currencyResponse = new JsonObject
            {
                ["unit"] = Clone(currencyConfig["unit"]), ["amount"] = Clone(currencyConfig["amount"]), ["family"] = family,
            };
        }
        var itemsConfig = training["items"] as JsonArray;
        if (itemsConfig is not null && itemsConfig.Count > 0)
        {
            var missing = new List<string>();
            foreach (var node in itemsConfig)
            {
                if (node is not JsonObject item) continue;
                var reference = Str0(item["ref"]);
                double count = 0;
                foreach (var stack in held)
                    if (MatchesTrainingItem(stack, reference)) count += Num0(stack["quantity"]);
                if (count < Num0(item["count"])) missing.Add(reference);
            }
            if (missing.Count > 0) return Refuse("missing_item", missing);
        }
        var requested = Str(input["requestId"]);
        var requestId = !string.IsNullOrEmpty(requested) && requested.Trim().Length > 0
            ? requested.Trim()
            : $"training:{Str0(careerConfig["id"])}:{minutes.ToString(System.Globalization.CultureInfo.InvariantCulture)}:{(tier ?? (practiceAmount is null ? "0" : practiceAmount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)))}";
        var hashInput = new JsonObject
        {
            ["requestId"] = requestId,
        };
        if (input.ContainsKey("cardName") && input["cardName"] is not null && Truthy(input["cardName"]))
            hashInput["cardName"] = Clone(input["cardName"]);
        hashInput["careerId"] = Str0(careerConfig["id"]);
        if (selectedTier is not null) hashInput["tierId"] = Clone(selectedTier["id"]);
        hashInput["skillId"] = skillId;
        hashInput["mode"] = mode;
        hashInput["tier"] = tier is null ? null : JsonValue.Create(tier);
        hashInput["amount"] = practiceAmount is null ? null : JsonValue.Create(practiceAmount.Value);
        hashInput["minutes"] = JsonValue.Create(minutes);
        hashInput["currency"] = training["currency"] is null ? null : Clone(training["currency"]);
        hashInput["items"] = training["items"] is null ? null : Clone(training["items"]);
        hashInput["teacherId"] = training["teacherId"] is null ? null : Clone(training["teacherId"]);
        var quoteHash = Hex(SimHash.String(JsJson.Stringify(hashInput)));
        var result = new JsonObject
        {
            ["ok"] = true,
            ["requestId"] = requestId,
            ["careerId"] = Str0(careerConfig["id"]),
        };
        if (selectedTier is not null) result["tierId"] = Clone(selectedTier["id"]);
        result["jobId"] = Str0(availableCareer["id"]);
        result["skillId"] = skillId;
        result["mode"] = mode;
        if (tier is not null) result["tier"] = tier;
        if (mode == "practice") result["amount"] = practiceAmount is null ? null : JsonValue.Create(practiceAmount.Value);
        result["minutes"] = JsonValue.Create(minutes);
        if (currencyResponse is not null) result["currency"] = currencyResponse;
        if (itemsConfig is not null && itemsConfig.Count > 0) result["items"] = Clone(itemsConfig);
        if (!string.IsNullOrEmpty(teacherId)) result["teacherId"] = teacherId;
        result["quoteHash"] = quoteHash;
        return result;
    }
}
