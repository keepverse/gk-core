using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Characters;

/// <summary>
/// Training eligibility core from snapshot <c>training.ts</c> availableTraining
/// (W10 T10.2b): trait/career unlock/supply checks, sheet advance allows gate and
/// GM guidance lines. planTraining/planTrainingCore layered costs wait on the
/// shared progression model (T10.4).
/// </summary>
public sealed class TrainingEligibility
{
    public JsonArray Traits { get; init; } = new();
    public JsonArray Careers { get; init; } = new();
    public List<string> Locked { get; init; } = new();

    internal JsonArray Steps { get; init; } = new();
    internal List<string> Acquired { get; init; } = new();
    internal HashSet<string> Flags { get; init; } = new();
    internal Func<JsonObject, bool> Eligible { get; init; } = _ => false;
    internal List<CareerState> CareerStates { get; init; } = new();

    internal sealed class CareerState
    {
        public string Id { get; init; } = "";
        public JsonObject Job { get; init; } = new();
        public bool Unlocked { get; init; }
        public bool Trained { get; init; }
        public bool Supplied { get; init; }
    }

    public bool Allows(JsonObject op)
    {
        if (op.ContainsKey("field"))
        {
            var fieldKey = Key(TrainingCore.Str(op["field"]));
            if (fieldKey == "attainments" || fieldKey == Key("Thành tựu"))
            {
                var requested = TrainingCore.ListParse(op.ContainsKey("to") ? TrainingCore.Str(op["to"]) : null);
                if (requested.Count != Acquired.Count + 1 || !Acquired.Select((id, i) => requested[i] == id).All(x => x))
                    return false;
                var last = requested[^1];
                JsonObject? step = null;
                foreach (var node in Steps)
                {
                    if (node is JsonObject candidate && TrainingCore.Str(candidate["id"]) == last) { step = candidate; break; }
                }
                return step is not null && !Flags.Contains(last) && Eligible(step);
            }
        }
        if (op.ContainsKey("skill"))
        {
            var skillKey = Key(TrainingCore.Str(op["skill"]));
            var career = CareerStates.FirstOrDefault(c =>
                Key(TrainingCore.Str(c.Job["name"])) == skillKey || Key(c.Id) == skillKey);
            if (career is not null)
            {
                var tierKey = Key(TrainingCore.Str(op["tier"]));
                return career.Unlocked && (career.Trained || tierKey == "trained" || tierKey == Key("Đã học"));
            }
        }
        return true;
    }

    public JsonArray Guidance(string message)
    {
        var lines = new JsonArray();
        foreach (var node in Traits)
            if (node is JsonObject trait)
                lines.Add($"Active trait: {TrainingCore.Str(trait["name"])} — {TrainingCore.Str(trait["effect"])}");
        var messageKey = Key(message);
        foreach (var node in Steps)
        {
            if (node is not JsonObject step) continue;
            var stepId = TrainingCore.Str(step["id"]);
            if (stepId is null || !Eligible(step) || Flags.Contains(stepId)) continue;
            var term = TrainingCore.Str(step["term"]) ?? "";
            if (!messageKey.Contains(Key(term), StringComparison.Ordinal)) continue;
            var target = string.Join(",", Acquired.Append(stepId));
            lines.Add($"Only if the scene establishes actual mastery of {term}, record [sheet: op=\"advance\" field=\"attainments\" to=\"{target}\"]. A wish or attempt alone grants nothing.");
        }
        foreach (var career in CareerStates)
        {
            if (!career.Unlocked) continue;
            var obj = new JsonObject
            {
                ["career"] = TrainingCore.Str(career.Job["name"]) ?? "",
                ["trained"] = career.Trained,
            };
            if (career.Job.ContainsKey("tool")) obj["tool"] = Clone(career.Job["tool"]);
            if (career.Job.ContainsKey("material")) obj["material"] = Clone(career.Job["material"]);
            obj["supplied"] = career.Supplied;
            lines.Add(JsJson.Stringify(obj));
        }
        return lines;
    }

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static string Key(string? value) => InventoryCore.NormalizeCharacterLookupName(value ?? "");
}

public static class TrainingCore
{
    internal static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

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

    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string Key(string? value) => InventoryCore.NormalizeCharacterLookupName(value ?? "");

    internal static List<string> ListParse(string? raw)
    {
        if (raw is null) return new List<string>();
        return raw.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
    }

    static List<string> StrList(JsonNode? node, string? key = null)
    {
        if (key is not null)
        {
            if (node is not JsonObject obj || !obj.ContainsKey(key)) return new List<string>();
            node = obj[key];
        }
        if (node is JsonArray arr)
            return arr.Select(Str).Where(s => s is not null).Select(s => s!).ToList();
        return new List<string>();
    }

    static List<JsonObject> ObjList(JsonNode? node, string? key = null)
    {
        if (key is not null)
        {
            if (node is not JsonObject obj || !obj.ContainsKey(key)) return new List<JsonObject>();
            node = obj[key];
        }
        if (node is JsonArray arr)
            return arr.OfType<JsonObject>().ToList();
        return new List<JsonObject>();
    }

    public static TrainingEligibility AvailableTraining(JsonObject rules, JsonObject build, JsonArray inventory)
    {
        var player = Str(rules.ContainsKey("player") ? rules["player"] : null);
        var fields = build["fields"] as JsonObject ?? new JsonObject();
        string Actor(string? value) => !string.IsNullOrEmpty(player) && value == player ? "hero" : value ?? "";
        var fBody = Str(fields.ContainsKey("body") ? fields["body"] : null);
        var rBody = Str(rules.ContainsKey("body") ? rules["body"] : null);
        var body = Actor(!string.IsNullOrEmpty(fBody) ? fBody : rBody);
        var fDriver = Str(fields.ContainsKey("driver") ? fields["driver"] : null);
        var rDriver = Str(rules.ContainsKey("driver") ? rules["driver"] : null);
        var driver = Actor(!string.IsNullOrEmpty(fDriver) ? fDriver : rDriver);
        var acquired = ListParse(!fields.ContainsKey("attainments") ? null : Str(fields["attainments"]));
        var flags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in StrList(rules, "start")) flags.Add(value);
        var sources = StrList(rules, "sources");
        var steps = ObjList(rules, "milestones");
        var stepNodes = new JsonArray(steps.Select(s => (JsonNode?)CloneObj(s)).ToArray());

        bool Eligible(JsonObject req)
        {
            var source = Str(req["source"]);
            if (source is null || !sources.Contains(source)) return false;
            var reqBody = Str(req["body"]);
            if (!string.IsNullOrEmpty(reqBody) && reqBody != body) return false;
            var reqDriver = Str(req["driver"]);
            if (!string.IsNullOrEmpty(reqDriver) && reqDriver != driver) return false;
            foreach (var need in StrList(req, "need"))
                if (!flags.Contains(need)) return false;
            foreach (var unless in StrList(req, "unless"))
                if (flags.Contains(unless)) return false;
            return true;
        }

        foreach (var id in acquired)
        {
            var step = steps.FirstOrDefault(s => Str(s["id"]) == id);
            if (step is not null && Eligible(step)) flags.Add(id);
        }

        var traitObjects = ObjList(rules, "traits").Where(Eligible).ToList();
        var traits = new JsonArray(traitObjects.Select(t => (JsonNode?)CloneObj(t)).ToArray());

        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in inventory.OfType<JsonObject>())
        {
            if (Truthy(item.ContainsKey("holder") ? item["holder"] : null)) continue;
            if (!(Num(item.ContainsKey("quantity") ? item["quantity"] : null) is double q && q > 0)) continue;
            if (Truthy(item.ContainsKey("broken") ? item["broken"] : null)) continue;
            double condition = 1;
            if (item.ContainsKey("condition") && item["condition"] is not null)
                condition = Num(item["condition"]) ?? 0;
            if (!(condition > 0)) continue;
            held.Add(Key(Str(item["name"])));
        }

        var careersJson = new JsonArray();
        var locked = new List<string>();
        var careerStates = new List<TrainingEligibility.CareerState>();
        var jobs = ObjList(rules, "jobs");
        for (var i = 0; i < jobs.Count; i++)
        {
            var job = jobs[i];
            var id = "career" + (i + 1);
            var unlocked = Eligible(job)
                && (!Truthy(job.ContainsKey("trait") ? job["trait"] : null)
                    || traitObjects.Any(t => Str(t["name"]) == Str(job["trait"])));
            var skills = build["skills"] as JsonObject;
            var skillValue = skills is not null && skills.ContainsKey(id) ? skills[id] : null;
            var trained = Truthy(skillValue) && Str(skillValue) != "untrained";
            var supplied = true;
            foreach (var field in new[] { "tool", "material" })
            {
                var needed = job.ContainsKey(field) ? job[field] : null;
                if (!Truthy(needed)) continue;
                var name = Str(needed);
                if (name is null || !held.Contains(Key(name))) { supplied = false; break; }
            }
            if (!unlocked || !supplied) locked.Add(id);
            careersJson.Add(new JsonObject
            {
                ["id"] = id,
                ["job"] = CloneObj(job),
                ["unlocked"] = unlocked,
                ["trained"] = trained,
                ["supplied"] = supplied,
            });
            careerStates.Add(new TrainingEligibility.CareerState
            {
                Id = id, Job = job, Unlocked = unlocked, Trained = trained, Supplied = supplied,
            });
        }

        return new TrainingEligibility
        {
            Traits = traits,
            Careers = careersJson,
            Locked = locked,
            Steps = stepNodes,
            Acquired = acquired,
            Flags = flags,
            Eligible = Eligible,
            CareerStates = careerStates,
        };
    }
}
