using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

public sealed class RulesCompileException : Exception
{
    public RulesCompileException(string message) : base(message) { }
}

/// <summary>
/// W11 T11.5 rules compiler from Studio srcs/rpg/rules.mjs compileRules:
/// custom sheet input + optional system progression config validates and emits
/// the compiled ruleset definition + sheet build. Pure validation/compilation;
/// error messages preserve snapshot parity (host/localizable).
/// </summary>
public static class RulesCompilerCore
{
    static readonly Regex BadLabel = new(@"[\u0000-\u001f\u007f\u0085\u2028\u2029\[\]]|\{\{|\}\}", RegexOptions.CultureInvariant);
    static readonly Regex JobNumbered = new("^job(\\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static void Check(bool condition, string message)
    {
        if (!condition) throw new RulesCompileException(message);
    }

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static bool IsObject(JsonNode? node) => node is JsonObject;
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
            return true;
        }
        return true;
    }
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static bool TryInt(JsonNode? node, out long value)
    {
        value = 0;
        var n = Num(node);
        if (n is null || !double.IsFinite(n.Value) || Math.Floor(n.Value) != n.Value) return false;
        if (n.Value < long.MinValue || n.Value > long.MaxValue) return false;
        value = (long)n.Value;
        return true;
    }
    static bool TrySafeInt(JsonNode? node, out long value)
    {
        value = 0;
        if (!TryInt(node, out value)) return false;
        return Math.Abs(value) <= 9007199254740991L;
    }

    static string Label(JsonNode? value, string what, int max = 80)
    {
        var text = Str(value)?.Trim().Normalize(NormalizationForm.FormC) ?? "";
        Check(text.Length > 0 && text.Length <= max && !BadLabel.IsMatch(text),
            $"Kiểm tra {what}. Dùng một dòng tối đa {max} ký tự, bỏ ngoặc vuông và mã lệnh.");
        return text;
    }

    sealed record ProgressionValidation(bool Present, bool Practice, bool Careers);

    static ProgressionValidation ValidateProgression(JsonObject system, JsonArray skills, HashSet<string> skillKeys)
    {
        var raw = system.ContainsKey("progression") && system["progression"] is not null ? system["progression"]
            : system.ContainsKey("progressionConfig") && system["progressionConfig"] is not null ? system["progressionConfig"] : null;
        if (raw is null) return new(false, false, false);
        Check(raw is JsonObject, "Kiểm tra cấu hình tiến triển: cần một đối tượng.");
        var prog = (JsonObject)raw!;

        string Text(JsonNode? value, string what, int max = 120) => Label(value, "cấu hình tiến triển " + what, max);
        string OptionalText(JsonNode? value, string what, int max = 120) =>
            value is null || (value is JsonValue sv && sv.TryGetValue<string>(out var s) && s.Length == 0) ? "" : Text(value, what, max);
        string CheckTrack(JsonNode? value, string what)
        {
            var track = Text(value, what);
            Check(skillKeys.Contains(track.ToLowerInvariant()),
                $"Kiểm tra cấu hình tiến triển: {what} không khớp kỹ năng trên phiếu ({track}).");
            return track;
        }
        void Requirements(JsonNode? node, bool present, string path)
        {
            if (!present) return;
            Check(node is JsonObject, $"Kiểm tra cấu hình tiến triển: {path} cần một đối tượng.");
            var requirements = (JsonObject)node!;
            if (requirements.ContainsKey("trackId")) CheckTrack(requirements["trackId"], path + ".trackId");
            if (requirements.ContainsKey("minProgress"))
            {
                var ok = TryInt(requirements["minProgress"], out var mp) && mp >= 0 && mp <= 9999;
                Check(ok, $"Kiểm tra cấu hình tiến triển: {path}.minProgress không hợp lệ.");
            }
            foreach (var listKey in new[] { "facts", "obligations", "reputation", "presence", "contracts", "body", "items", "achievements", "events" })
            {
                if (!requirements.ContainsKey(listKey)) continue;
                Check(requirements[listKey] is JsonArray arr && arr.Count <= 64,
                    $"Kiểm tra cấu hình tiến triển: {path}.{listKey} cần mảng tối đa 64 mục.");
            }
            if (requirements["items"] is JsonArray items)
                for (var j = 0; j < items.Count; j++)
                {
                    if (items[j] is not JsonObject item) throw new RulesCompileException($"Kiểm tra cấu hình tiến triển: {path}.items mục không hợp lệ.");
                    Text(item["ref"], path + ".items.ref");
                    Check(TryInt(item["count"], out var count) && count >= 1 && count <= 999999,
                        $"Kiểm tra cấu hình tiến triển: {path}.items cần count nguyên dương.");
                }
            if (requirements["facts"] is JsonArray facts)
                for (var j = 0; j < facts.Count; j++)
                {
                    if (facts[j] is not JsonObject fact) throw new RulesCompileException($"Kiểm tra cấu hình tiến triển: {path}.facts#{j + 1} không hợp lệ.");
                    Text(fact["id"], path + ".facts[" + j + "].id");
                }
            if (requirements["obligations"] is JsonArray obligations)
                for (var j = 0; j < obligations.Count; j++)
                {
                    if (obligations[j] is not JsonObject obligation) throw new RulesCompileException($"Kiểm tra cấu hình tiến triển: {path}.obligations#{j + 1} không hợp lệ.");
                    if (obligation.ContainsKey("id")) OptionalText(obligation["id"], path + ".obligations[" + j + "].id");
                    if (obligation.ContainsKey("kind")) OptionalText(obligation["kind"], path + ".obligations[" + j + "].kind");
                }
            if (requirements["events"] is JsonArray events)
                foreach (var eventRef in events) OptionalText(eventRef, path + ".events");
        }

        void Reward(JsonNode? node, bool present, string path)
        {
            if (!present) return;
            Check(node is JsonObject, $"Kiểm tra cấu hình tiến triển: {path} cần một đối tượng.");
            var reward = (JsonObject)node!;
            if (reward.ContainsKey("currency"))
            {
                Check(reward["currency"] is JsonObject, $"Kiểm tra cấu hình tiến triển: {path}.currency không hợp lệ.");
                var currency = (JsonObject)reward["currency"]!;
                Text(currency["unit"], path + ".currency.unit");
                Check(TryInt(currency["amount"], out var amount) && amount >= 1 && amount <= 1_000_000_000,
                    $"Kiểm tra cấu hình tiến triển: {path}.currency.amount không hợp lệ.");
            }
            if (reward.ContainsKey("items"))
            {
                Check(reward["items"] is JsonArray items && items.Count <= 20,
                    $"Kiểm tra cấu hình tiến triển: {path}.items tối đa 20 mục.");
                var arr = (JsonArray)reward["items"]!;
                for (var j = 0; j < arr.Count; j++)
                {
                    if (arr[j] is not JsonObject item) throw new RulesCompileException($"Kiểm tra cấu hình tiến triển: {path}.items#{j + 1} không hợp lệ.");
                    Text(item["ref"], path + ".items[" + j + "].ref");
                    Check(TryInt(item["count"], out var count) && count >= 1 && count <= 999999,
                        $"Kiểm tra cấu hình tiến triển: {path}.items cần count nguyên dương.");
                }
            }
            if (reward.ContainsKey("attainmentId")) OptionalText(reward["attainmentId"], path + ".attainmentId");
        }

        void Training(JsonNode? node, string label)
        {
            Check(node is JsonObject, label + " cần training hợp lệ.");
            var t = (JsonObject)node!;
            Check(TryInt(t["minutes"], out var minutes) && minutes >= 0 && minutes <= 100000, label + " cần minutes nguyên không âm.");
            if (t.ContainsKey("currency"))
            {
                Check(t["currency"] is JsonObject, label + " cần currency hợp lệ.");
                var currency = (JsonObject)t["currency"]!;
                Text(currency["unit"], label + ".currency.unit");
                Check(TryInt(currency["amount"], out var amount) && amount >= 1 && amount <= 1_000_000_000,
                    label + " cần currency.amount nguyên dương.");
            }
            if (t.ContainsKey("items"))
            {
                Check(t["items"] is JsonArray items && items.Count <= 20, label + " cần items tối đa 20 mục.");
                var arr = (JsonArray)t["items"]!;
                for (var j = 0; j < arr.Count; j++)
                {
                    if (arr[j] is not JsonObject item) throw new RulesCompileException($"{label} item #{j + 1} không hợp lệ.");
                    Text(item["ref"], label + ".items[" + j + "].ref");
                    Check(TryInt(item["count"], out var count) && count >= 1 && count <= 999999,
                        $"{label} item #{j + 1} cần count nguyên dương.");
                }
            }
            if (t.ContainsKey("teacherId")) OptionalText(t["teacherId"], label + ".teacherId");
            if (t.ContainsKey("hours"))
            {
                var hoursOk = t["hours"] is JsonObject hours
                    && TryInt(hours["fromHour"], out var from) && from >= 0 && from <= 24
                    && TryInt(hours["toHour"], out var to) && to >= 0 && to <= 24;
                Check(hoursOk, label + " cần hours fromHour/toHour 0..24.");
            }
        }

        var practice = false; var careers = false;
        if (prog.ContainsKey("practice"))
        {
            Check(prog["practice"] is JsonArray p && p.Count <= 64,
                "Kiểm tra cấu hình tiến triển: practice cần mảng tối đa 64 mục.");
            var arr = (JsonArray)prog["practice"]!;
            for (var i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not JsonObject row) throw new RulesCompileException($"Mục practice #{i + 1} không hợp lệ.");
                CheckTrack(row["trackId"], "practice[" + i + "].trackId");
                Check(new[] { "check", "action", "challenge", "downtime", "fight" }.Contains(Str(row["source"]) ?? ""),
                    $"Mục practice #{i + 1} cần source hợp lệ.");
                Check(TryInt(row["amount"], out var amount) && amount >= 1 && amount <= 99,
                    $"Mục practice #{i + 1} cần amount nguyên 1..99.");
                Check(!row.ContainsKey("on") || row["on"] is null || new[] { "success", "failure", "any" }.Contains(Str(row["on"]) ?? ""),
                    $"Mục practice #{i + 1} có on không hợp lệ.");
                Check(!row.ContainsKey("perDayMax") || (TryInt(row["perDayMax"], out var pdm) && pdm >= 1 && pdm <= 9999),
                    $"Mục practice #{i + 1} có perDayMax không hợp lệ.");
                if (row.ContainsKey("match")) OptionalText(row["match"], "practice[" + i + "].match");
                practice = true;
            }
        }
        if (prog.ContainsKey("careers"))
        {
            Check(prog["careers"] is JsonArray c && c.Count <= 32,
                "Kiểm tra cấu hình tiến triển: careers cần mảng tối đa 32 mục.");
            var arr = (JsonArray)prog["careers"]!;
            for (var i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not JsonObject row) throw new RulesCompileException($"Mục career #{i + 1} không hợp lệ.");
                Text(row["id"], "careers[" + i + "].id");
                if (row.ContainsKey("jobId"))
                {
                    var jobId = Text(row["jobId"], "careers[" + i + "].jobId");
                    var match = JobNumbered.Match(jobId);
                    var mapped = match.Success ? "career" + match.Groups[1].Value : jobId;
                    Check(skillKeys.Contains(jobId.ToLowerInvariant()) || skillKeys.Contains(mapped.ToLowerInvariant()),
                        $"Kiểm tra cấu hình tiến triển: careers[{i}].jobId không khớp nghề trên phiếu ({jobId}).");
                }
                if (row.ContainsKey("skillId")) CheckTrack(row["skillId"], "careers[" + i + "].skillId");
                if (row.ContainsKey("labelKey")) OptionalText(row["labelKey"], "careers[" + i + "].labelKey");
                if (row.ContainsKey("toTier")) OptionalText(row["toTier"], "careers[" + i + "].toTier");
                if (row.ContainsKey("practiceAmount") && !(TryInt(row["practiceAmount"], out var pa) && pa >= 1 && pa <= 99))
                    throw new RulesCompileException($"Mục career #{i + 1} có practiceAmount không hợp lệ.");
                Requirements(row.ContainsKey("requires") ? row["requires"] : null, row.ContainsKey("requires"), "careers[" + i + "].requires");
                if (row.ContainsKey("tiers"))
                {
                    Check(row["tiers"] is JsonArray t && t.Count <= 16, $"Mục career #{i + 1} cần tiers tối đa 16 tầng.");
                    var tiers = (JsonArray)row["tiers"]!;
                    var seenTierIds = new HashSet<string>(StringComparer.Ordinal);
                    for (var j = 0; j < tiers.Count; j++)
                    {
                        if (tiers[j] is not JsonObject tier) throw new RulesCompileException($"Mục career #{i + 1} tầng #{j + 1} không hợp lệ.");
                        var tierId = Text(tier["id"], $"careers[{i}].tiers[{j}].id");
                        Check(!seenTierIds.Contains(tierId.ToLowerInvariant()), $"Mục career #{i + 1} bị trùng tier id ({tierId}).");
                        seenTierIds.Add(tierId.ToLowerInvariant());
                        if (tier.ContainsKey("labelKey")) OptionalText(tier["labelKey"], $"careers[{i}].tiers[{j}].labelKey");
                        if (tier.ContainsKey("toTier")) OptionalText(tier["toTier"], $"careers[{i}].tiers[{j}].toTier");
                        if (tier.ContainsKey("skillId")) CheckTrack(tier["skillId"], $"careers[{i}].tiers[{j}].skillId");
                        if (tier.ContainsKey("practiceAmount") && !(TryInt(tier["practiceAmount"], out var tpa) && tpa >= 1 && tpa <= 99))
                            throw new RulesCompileException($"Mục career #{i + 1} tầng #{j + 1} có practiceAmount không hợp lệ.");
                        Requirements(tier.ContainsKey("requires") ? tier["requires"] : null, tier.ContainsKey("requires"), $"careers[{i}].tiers[{j}].requires");
                        if (tier.ContainsKey("training")) Training(tier["training"], $"Học nghề #{i + 1} tầng #{j + 1}");
                    }
                }
                if (row.ContainsKey("training"))
                {
                    Training(row["training"], $"Học nghề #{i + 1}");
                    careers = true;
                }
            }
        }
        if (prog.ContainsKey("achievements"))
        {
            Check(prog["achievements"] is JsonArray a && a.Count <= 128, "Kiểm tra cấu hình tiến triển: achievements cần mảng tối đa 128 mục.");
            var arr = (JsonArray)prog["achievements"]!;
            for (var i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not JsonObject row || row["when"] is not JsonObject when)
                    throw new RulesCompileException($"Thành tựu #{i + 1} cần when hợp lệ.");
                Text(row["id"], "achievements[" + i + "].id");
                Check(new[] { "attainment", "skill", "event" }.Contains(Str(when["kind"]) ?? ""), $"Thành tựu #{i + 1} có when.kind không hợp lệ.");
                Text(when["ref"], "achievements[" + i + "].when.ref");
                if (when.ContainsKey("value")) OptionalText(when["value"], "achievements[" + i + "].when.value");
                if (row.ContainsKey("labelKey")) OptionalText(row["labelKey"], "achievements[" + i + "].labelKey");
                Check(!row.ContainsKey("hidden") || row["hidden"] is JsonValue hv && hv.TryGetValue<bool>(out _),
                    $"Thành tựu #{i + 1} có hidden không hợp lệ.");
                Requirements(row.ContainsKey("requires") ? row["requires"] : null, row.ContainsKey("requires"), "achievements[" + i + "].requires");
                Reward(row.ContainsKey("reward") ? row["reward"] : null, row.ContainsKey("reward"), "achievements[" + i + "].reward");
            }
        }
        if (prog.ContainsKey("thresholds"))
        {
            Check(prog["thresholds"] is JsonArray t && t.Count <= 64, "Kiểm tra cấu hình tiến triển: thresholds cần mảng tối đa 64 mục.");
            var arr = (JsonArray)prog["thresholds"]!;
            for (var i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not JsonObject row) throw new RulesCompileException($"Ngưỡng #{i + 1} không hợp lệ.");
                CheckTrack(row["trackId"], "thresholds[" + i + "].trackId");
                Check(TryInt(row["at"], out var at) && at >= 1 && at <= 99, $"Ngưỡng #{i + 1} cần at nguyên 1..99.");
                if (row.ContainsKey("toTier")) OptionalText(row["toTier"], "thresholds[" + i + "].toTier");
                if (row.ContainsKey("careerId")) OptionalText(row["careerId"], "thresholds[" + i + "].careerId");
            }
        }
        Check(!prog.ContainsKey("autoAdvance") || prog["autoAdvance"] is JsonValue av && av.TryGetValue<bool>(out _),
            "Kiểm tra cấu hình tiến triển: autoAdvance cần boolean.");
        return new(true, practice, careers);
    }

    public static JsonNode? CompileRules(JsonObject? input, JsonObject? system = null)
    {
        if (input is null) return null;
        var attributesNode = input.ContainsKey("attributes") ? input["attributes"] : null;
        var professionsNode = input.ContainsKey("professions") ? input["professions"] : new JsonArray();
        var resourcesNode = input.ContainsKey("resources") ? input["resources"] : new JsonArray();
        var attrArr = attributesNode as JsonArray;
        Check(attrArr is not null && attrArr.Count >= 1 && attrArr.Count <= 20,
            "Phiếu tùy chỉnh của Studio cần từ 1 đến 20 thuộc tính.");
        var profArr = professionsNode as JsonArray;
        var profValid = profArr is not null && profArr.Count <= 120;
        var resArr = resourcesNode as JsonArray;
        Check(profValid && resArr is not null && resArr.Count <= 60,
            "Marinara nhận tối đa 120 kỹ năng nghề và 60 nguồn tài nguyên trên phiếu này.");
        var physique = Truthy(input.ContainsKey("physique") ? input["physique"] : null)
            ? Label(input["physique"], "thể chất", 120) : "";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string Name(JsonObject row, string what)
        {
            var value = Label(row.ContainsKey("name") ? row["name"] : null, what);
            var key = value.ToLowerInvariant();
            Check(!seen.Contains(key), $"Trùng tên trên phiếu nhân vật. Kiểm tra {value}.");
            seen.Add(key);
            return value;
        }

        var abilities = new JsonArray();
        var abilityIds = new List<string>();
        var build = new JsonObject
        {
            ["abilities"] = new JsonObject(),
            ["skills"] = new JsonObject(),
            ["bonuses"] = new JsonObject(),
            ["fields"] = physique.Length > 0 ? new JsonObject { ["physique"] = physique } : new JsonObject(),
        };
        var buildAbilities = (JsonObject)build["abilities"]!;
        var buildSkills = (JsonObject)build["skills"]!;
        var buildBonuses = (JsonObject)build["bonuses"]!;
        var buildFields = (JsonObject)build["fields"]!;
        for (var i = 0; i < attrArr.Count; i++)
        {
            if (attrArr[i] is not JsonObject row) throw new RulesCompileException("Kiểm tra tên thuộc tính. Dùng một dòng tối đa 80 ký tự, bỏ ngoặc vuông và mã lệnh.");
            var title = Name(row, "tên thuộc tính");
            var id = "attr" + (i + 1);
            Check(TrySafeInt(row["value"], out var value), $"Điểm {title} cần là số nguyên.");
            buildAbilities[id] = value;
            abilityIds.Add(id);
            abilities.Add(new JsonObject
            {
                ["id"] = id, ["label"] = title, ["min"] = -9007199254740991L, ["max"] = 9007199254740991L, ["default"] = 0,
            });
        }

        var skills = new JsonArray();
        var skillKeys = new HashSet<string>(StringComparer.Ordinal);
        var careerRows = new List<JsonObject>();
        var schemes = new List<JsonObject>();
        for (var i = 0; i < profArr!.Count; i++)
        {
            if (profArr[i] is not JsonObject row) throw new RulesCompileException("Kiểm tra nghề. Dùng một dòng tối đa 80 ký tự, bỏ ngoặc vuông và mã lệnh.");
            var title = Name(row, "nghề");
            var id = "job" + (i + 1);
            string? ability = null;
            if (TryInt(row.ContainsKey("attribute") ? row["attribute"] : null, out var attrIndex)
                && attrIndex >= 0 && attrIndex < abilityIds.Count) ability = abilityIds[(int)attrIndex];
            Check(!string.IsNullOrEmpty(ability), $"Chọn thuộc tính cho {title}.");
            Check(TryInt(row["bonus"], out var bonus) && bonus >= -20 && bonus <= 40,
                $"Marinara nhận điểm bổ sung của {title} là số nguyên từ −20 đến 40.");
            buildSkills[id] = "trained";
            buildBonuses[id] = bonus;
            skills.Add(new JsonObject { ["id"] = id, ["label"] = title, ["ability"] = ability });
        }
        var careerSkills = new JsonArray();
        if (system is not null && system.ContainsKey("jobs") && system["jobs"] is JsonArray jobs && Truthy(system["jobs"]))
        {
            for (var i = 0; i < jobs.Count; i++)
            {
                if (jobs[i] is not JsonObject job) throw new RulesCompileException("Nghề thiếu thuộc tính trên phiếu.");
                var jobAttr = Str(job.ContainsKey("attribute") ? job["attribute"] : null);
                Check(jobAttr is not null && abilityIds.Contains(jobAttr), "Nghề thiếu thuộc tính trên phiếu.");
                var id = "career" + (i + 1);
                var label = Name(job, "nghề");
                var skill = new JsonObject { ["id"] = id, ["label"] = label, ["ability"] = jobAttr, ["untrained"] = "refuse" };
                careerSkills.Add(skill);
                skills.Add(Clone(skill));
                buildSkills[id] = "untrained";
                careerRows.Add(job);
            }
        }

        var pools = new JsonArray();
        for (var i = 0; i < resArr!.Count; i++)
        {
            if (resArr[i] is not JsonObject row) throw new RulesCompileException("Kiểm tra tài nguyên. Dùng một dòng tối đa 80 ký tự, bỏ ngoặc vuông và mã lệnh.");
            var title = Name(row, "tài nguyên");
            Check(TrySafeInt(row["capacity"], out var capacity) && capacity > 0, $"Sức chứa {title} cần là số nguyên dương.");
            pools.Add(new JsonObject { ["id"] = "pool" + (i + 1), ["label"] = title, ["max"] = new JsonObject { ["const"] = capacity } });
        }

        // skillKeys includes base skills + career skills (ids and labels normalized lower).
        foreach (var node in skills)
            if (node is JsonObject skill)
            {
                foreach (var field in new[] { "id", "label" })
                    if (Str(skill[field]) is string value)
                        skillKeys.Add(value.Normalize(NormalizationForm.FormC).Trim().ToLowerInvariant());
            }

        var firstAbilityLabel = abilities[0]!["label"]!.GetValue<string>();
        var schema = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["version"] = 1,
            ["name"] = $"Studio · {(firstAbilityLabel.Length <= 54 ? firstAbilityLabel : firstAbilityLabel[..54])} · {skills.Count} nghề",
            ["coverage"] = new JsonObject
            {
                ["checks"] = true, ["saves"] = false, ["sheet"] = true, ["resources"] = pools.Count > 0,
                ["rests"] = false, ["combat"] = false,
                ["summary"] = "Kiểm tra bằng một xúc xắc 20 mặt cộng điểm thuộc tính và điểm nghề liên quan.",
            },
            ["resolution"] = new JsonObject
            {
                ["kind"] = "dice-sum",
                ["dice"] = new JsonObject { ["count"] = 1, ["sides"] = 20 },
                ["abilityModifier"] = new JsonObject { ["op"] = "identity" },
                ["proficiencyTiers"] = new JsonArray(
                    new JsonObject { ["id"] = "untrained", ["label"] = "Chưa học" },
                    new JsonObject { ["id"] = "trained", ["label"] = "Đã học", ["flat"] = 0 }),
                ["advantage"] = false,
                ["difficultyLadder"] = new JsonArray(
                    new JsonObject { ["label"] = "Dễ", ["dc"] = 8 },
                    new JsonObject { ["label"] = "Vừa", ["dc"] = 12 },
                    new JsonObject { ["label"] = "Khó", ["dc"] = 16 },
                    new JsonObject { ["label"] = "Rất khó", ["dc"] = 20 }),
            },
            ["sheet"] = new JsonObject
            {
                ["version"] = 1,
                ["sections"] = new JsonArray(new JsonObject { ["id"] = "profile", ["label"] = "Hồ sơ" }),
                ["abilities"] = abilities,
                ["skills"] = skills,
                ["fields"] = new JsonArray(new JsonObject
                {
                    ["id"] = "physique", ["label"] = "Thể chất", ["type"] = "text", ["maxLength"] = 120, ["section"] = "profile",
                }),
                ["live"] = new JsonObject { ["pools"] = pools },
            },
            ["gm"] = new JsonObject
            {
                ["checkGuidance"] = "Khi kết quả còn bất định, gọi kiểm tra nghề hoặc thuộc tính phù hợp và chờ kết quả của trò chơi.",
                ["sheetGuidance"] = "Dùng phiếu của đúng nhân vật. Chỉ điều chỉnh tài nguyên khi có căn cứ trong cảnh. Tên thể chất tự nó không cấp điểm thưởng.",
                ["sheetSummary"] = new JsonObject { ["fields"] = new JsonArray("physique") },
            },
        };
        var sheetObj = (JsonObject)schema["sheet"]!;
        var fieldsArr = (JsonArray)sheetObj["fields"]!;
        var gmSummaryFields = (JsonArray)((JsonObject)((JsonObject)schema["gm"]!)["sheetSummary"]!)["fields"]!;
        if (system is not null)
        {
            fieldsArr.Add(new JsonObject { ["id"] = "attainments", ["label"] = "Thành tựu", ["type"] = "text", ["maxLength"] = 500, ["section"] = "profile" });
            foreach (var pair in new[] { ("body", "Thân thể"), ("driver", "Người điều khiển") })
            {
                var id = pair.Item1; var title = pair.Item2;
                fieldsArr.Add(new JsonObject { ["id"] = id, ["label"] = title, ["type"] = "text", ["maxLength"] = 120, ["section"] = "profile" });
                if (system.ContainsKey(id) && Truthy(system[id]))
                {
                    var sysVal = system[id];
                    var player = system.ContainsKey("player") ? system["player"] : null;
                    buildFields[id] = sysVal is JsonValue sv && sv.TryGetValue<string>(out var ss) && ss == "hero" && Truthy(player)
                        ? Clone(player) : Clone(sysVal);
                }
            }
            sheetObj["advancement"] = new JsonObject
            {
                ["fields"] = new JsonArray("attainments"),
                ["skills"] = careerRows.Count > 0,
                ["text"] = "Add a milestone to the comma-separated list only when it has been achieved in play. Train a career only after the character has actually learned it. Preserve previous achievements.",
            };
            gmSummaryFields.Add("attainments");
            var progression = ValidateProgression(system, skills, skillKeys);
            if (careerRows.Count > 0 || progression.Practice || progression.Careers)
            {
                sheetObj["progress"] = new JsonObject();
                var tiers = (JsonArray)((JsonObject)schema["resolution"]!)["proficiencyTiers"]!;
                if (!tiers.OfType<JsonObject>().Any(t => Str(t["id"]) == "practised"))
                    tiers.Add(new JsonObject { ["id"] = "practised", ["label"] = "Thành thạo", ["flat"] = 0 });
                if (progression.Present)
                    ((JsonObject)sheetObj["advancement"]!)["skills"] = true;
            }
        }
        var compiledId = "dss-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsJson.Stringify(schema)))).ToLowerInvariant()[..24];
        var definition = new JsonObject { ["id"] = compiledId };
        foreach (var schemaPair in schema) definition[schemaPair.Key] = Clone(schemaPair.Value);
        return new JsonObject
        {
            ["definition"] = definition,
            ["id"] = "local/" + compiledId,
            ["sheet"] = new JsonObject { ["v"] = 1, ["build"] = build },
        };
    }
}
