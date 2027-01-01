using System.Text.Json.Nodes;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.5e structured Marinara class-tree overlay (canonical replacement for
/// the retired relative snapshot class/skill subsystem). Applies structured
/// primary/class/carried/equipment/companion changes to a card progression
/// object using a structured class catalog; no prose/tag parsing.
/// </summary>
public static class MarinaraClassTreeCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static bool Truthy(JsonNode? node)
    {
        if (node is null) return false;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s)) return s.Length > 0;
            if (v.TryGetValue<double>(out var d)) return d != 0 && !double.IsNaN(d);
            if (v.TryGetValue<int>(out var i)) return i != 0;
            return true;
        }
        return true;
    }
    static JsonObject Result(string? refusal, JsonObject progression, JsonObject patch, List<string> dropped) => new()
    {
        ["refusal"] = refusal,
        ["patch"] = refusal is null ? patch : new JsonObject(),
        ["progression"] = refusal is null ? progression : null,
        ["dropped"] = new JsonArray(dropped.Select(s => (JsonNode?)s).ToArray()),
    };

    public static JsonObject ChangeClassTree(
        JsonObject? currentProgression, JsonObject input, JsonObject classCatalog)
    {
        var dropped = new List<string>();
        var current = currentProgression is null ? null : CloneObj(currentProgression);
        var classes = classCatalog["classes"] as JsonObject ?? new JsonObject();
        JsonObject? ClassOf(string? id) => id is not null && classes.ContainsKey(id) && classes[id] is JsonObject co ? co : null;
        List<string> LearnedSkills(JsonObject state)
        {
            var list = new List<string>();
            if (state["classLevels"] is JsonObject levels)
                foreach (var pair in levels)
                {
                    if (ClassOf(pair.Key)?["skills"] is not JsonArray skills) continue;
                    foreach (var s in skills.OfType<JsonObject>())
                        if (Str(s["id"]) is string id && id.Length > 0 && !list.Contains(id)) list.Add(id);
                }
            return list;
        }
        List<string> UsableSkillIds(JsonObject state, JsonObject? catalogClass = null)
        {
            var list = new List<string>();
            var active = ClassOf(Str(state["activeClass"]));
            if (active?["skills"] is JsonArray skills)
                foreach (var s in skills.OfType<JsonObject>())
                    if (Str(s["id"]) is string id && id.Length > 0 && !list.Contains(id)) list.Add(id);
            if (state["carried"] is JsonArray carried)
                foreach (var n in carried)
                    if (Str(n) is string id && id.Length > 0 && !list.Contains(id)) list.Add(id);
            return list;
        }
        string SkillLabel(string id)
        {
            foreach (var c in classes.Select(p => p.Value).OfType<JsonObject>())
                if (c["skills"] is JsonArray skills)
                    foreach (var s in skills.OfType<JsonObject>())
                        if (Str(s["id"]) == id) return Str(s["label"]) ?? id;
            return id;
        }
        if (current is not null && Truthy(current["fallen"]))
            return Result("This party member has fallen.", current, new JsonObject(), dropped);
        var primaryInput = Str(input["primary"]);
        if (Truthy(input["primary"]) && primaryInput is not null)
        {
            var fresh = current is null
                || ((Num(current["level"]) ?? 1) == 1 && (Num(current["xp"]) ?? 0) == 0
                    && (current["classLevels"] is JsonObject lv ? lv.Count : 0) <= 1);
            if (!fresh)
                return Result("Their main tree is set once they have gained experience in it.", current ?? new JsonObject(), new JsonObject(), dropped);
            if (ClassOf(primaryInput) is null)
                return Result("That class change is not allowed.", current ?? new JsonObject(), new JsonObject(), dropped);
            if (current is null || Str(current["primary"]) != primaryInput)
            {
                var freshState = new JsonObject
                {
                    ["gameId"] = input.ContainsKey("chatId") ? Clone(input["chatId"]) : null,
                    ["primary"] = primaryInput,
                    ["activeClass"] = primaryInput,
                    ["level"] = 1,
                    ["xp"] = 0,
                    ["classLevels"] = new JsonObject { [primaryInput] = 1 },
                    ["carried"] = new JsonArray(),
                    ["equipment"] = new JsonObject(),
                };
                if (current is not null)
                {
                    foreach (var keep in new[] { "row", "equipment", "companions", "activeCompanion", "pendingCompanion" })
                        if (current.ContainsKey(keep)) freshState[keep] = Clone(current[keep]);
                }
                current = freshState;
            }
        }
        if (current is null)
            return Result("This party member has no MRPG class yet. Pick their main tree, or they get one on their first fight.", new JsonObject(), new JsonObject(), dropped);
        if (input.ContainsKey("row"))
        {
            if (input["row"] is not null) current["row"] = Clone(input["row"]);
            else current.Remove("row");
        }
        if (Truthy(current["fallen"]))
            return Result("This party member has fallen.", current, new JsonObject(), dropped);
        if (Truthy(input["activeCompanion"]) || Truthy(input["releaseCompanion"]))
        {
            if (Str(input["activeState"]) == "combat" || Str(current["activeState"]) == "combat")
                return Result("Companions are swapped outside battle.", current, new JsonObject(), dropped);
            var companions = current["companions"] as JsonArray ?? new JsonArray();
            var target = Str(input["releaseCompanion"]) ?? Str(input["activeCompanion"]);
            if (target is null || !companions.Any(n => Str(n) == target))
                return Result("No such companion.", current, new JsonObject(), dropped);
            if (Truthy(input["releaseCompanion"]))
            {
                var nextCompanions = new JsonArray(companions.Where(n => Str(n) != target).Select(n => Clone(n)).ToArray());
                current["companions"] = nextCompanions;
                if (Str(current["activeCompanion"]) == target) current.Remove("activeCompanion");
            }
            if (Truthy(input["activeCompanion"])) current["activeCompanion"] = target;
        }
        var beforeUsable = UsableSkillIds(current);
        var requestedClass = Str(input["classId"]);
        if (!string.IsNullOrEmpty(requestedClass) && requestedClass != Str(current["activeClass"]))
        {
            var targetClass = ClassOf(requestedClass);
            if (targetClass is null)
                return Result("That class change is not allowed.", current, new JsonObject(), dropped);
            if (current["classLevels"] is not JsonObject classLevels) current["classLevels"] = classLevels = new JsonObject();
            if (!classLevels.ContainsKey(requestedClass))
                classLevels[requestedClass] = 1;
            current["activeClass"] = requestedClass;
        }
        var activeId = Str(current["activeClass"]);
        var activeClass = ClassOf(activeId);
        var keptTraits = new HashSet<string>(StringComparer.Ordinal);
        var activeSkills = activeClass?["skills"] as JsonArray;
        if (activeSkills is not null)
            foreach (var s in activeSkills.OfType<JsonObject>())
                if (Truthy(s["trait"]) && Str(s["id"]) is string id) keptTraits.Add(id);
        var allLearned = LearnedSkills(current);
        var requestedCarried = input["carried"] is JsonArray ca
            ? ca.Select(Str).Where(s => s is not null).Cast<string>().ToList()
            : (current["carried"] is JsonArray oldCarried ? oldCarried.Select(Str).Where(s => s is not null).Cast<string>().ToList() : new List<string>());
        var carried = new List<string>();
        if (requestedClass is not null && requestedClass != Str(beforeUsable.Count > 0 ? current["activeClass"] : current["primary"]) && input.ContainsKey("classId"))
        {
            // Class changed: a skill carried from another class whose trait is kept by the new class is redundant.
        }
        foreach (var id in requestedCarried)
        {
            if (!allLearned.Contains(id)) continue;
            var own = activeSkills is not null && activeSkills.OfType<JsonObject>().Any(s => Str(s["id"]) == id);
            if (own) continue;
            var traitOf = false;
            foreach (var c in classes.Select(p => p.Value).OfType<JsonObject>())
                if (c["skills"] is JsonArray clsSkills)
                    foreach (var sk in clsSkills.OfType<JsonObject>())
                        if (Str(sk["id"]) == id && sk["trait"]?.ToJsonString() == "true") traitOf = true;
            if (traitOf) continue;
            if (carried.Contains(id)) continue;
            carried.Add(id);
        }
        current["carried"] = new JsonArray(carried.Select(s => (JsonNode?)s).ToArray());
        var afterIds = new HashSet<string>(UsableSkillIds(current), StringComparer.Ordinal);
        foreach (var id in beforeUsable)
            if (!afterIds.Contains(id))
                dropped.Add(SkillLabel(id));
        if (input["equipment"] is JsonObject requestedEquipment)
        {
            var allowed = activeClass?["allowedEquipment"] as JsonArray;
            if (allowed is not null)
                foreach (var pair in requestedEquipment)
                    if (pair.Value is not null && Str(pair.Value) is string item && !allowed.Any(n => Str(n) == item))
                        return Result("That class change is not allowed.", current, new JsonObject(), dropped);
            current["equipment"] = CloneObj(requestedEquipment);
        }
        var outcome = new JsonObject
        {
            ["primary"] = Clone(current["primary"]),
            ["activeClass"] = Clone(current["activeClass"]),
            ["classLevels"] = Clone(current["classLevels"]),
            ["carried"] = new JsonArray(carried.Select(s => (JsonNode?)s).ToArray()),
            ["equipment"] = current.ContainsKey("equipment") ? Clone(current["equipment"]) : new JsonObject(),
        };
        return Result(null, current, outcome, dropped);
    }
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
}
