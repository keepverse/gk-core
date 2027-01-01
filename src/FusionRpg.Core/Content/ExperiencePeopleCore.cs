using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.5d Experience people / companion-sheet helpers ported from snapshot
/// shared experience-people.ts: people selection over frozen world casts,
/// lore/images/minor capability, sheet level sum, companion sheet lookup/build
/// selection/named lookup, dressed NPC and Game Master companion prompt text.
/// Non-frozen computed world casts stay W13 world compiler content model.
/// </summary>
public static class ExperiencePeopleCore
{
    static readonly Regex PersonIdRegex = new(@"^(.+)-e?\d+$", RegexOptions.CultureInvariant);
    static readonly Regex SheetPrefixRegex = new(@"^[^/]+/", RegexOptions.CultureInvariant);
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
    static double JsNumber(JsonNode? node)
    {
        if (node is null) return 0;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
            if (v.TryGetValue<string>(out var s))
            {
                var trimmed = s.Trim();
                if (trimmed.Length == 0) return 0;
                if (double.TryParse(trimmed, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed)) return parsed;
                return double.NaN;
            }
        }
        return double.NaN;
    }

    public static JsonObject? StoryPerson(JsonObject? game, string personId)
    {
        if (game is null) return null;
        var match = PersonIdRegex.Match(personId);
        if (!match.Success) return null;
        var placeId = match.Groups[1].Value;
        if (game["frozen"] is not JsonObject frozen || frozen["casts"] is not JsonObject casts) return null;
        if (casts[placeId] is not JsonArray cast) return null;
        foreach (var node in cast)
            if (node is JsonObject person && Str(person["id"]) == personId) return person;
        return null;
    }

    public static JsonArray ExperiencePeopleIn(JsonObject? game, JsonObject? people)
    {
        var output = new JsonArray();
        if (people is null || people["people"] is not JsonArray arr) return output;
        foreach (var node in arr)
        {
            if (node is not JsonObject entry) continue;
            var person = StoryPerson(game, Str(entry["person"]) ?? "");
            if (person is null || !Truthy(person["named"])) continue;
            output.Add(new JsonObject { ["entry"] = Clone(entry), ["name"] = Clone(person["name"]) });
        }
        return output;
    }

    public static JsonArray ExperiencePeopleLore(JsonObject? game, JsonObject? people)
    {
        var output = new JsonArray();
        if (people is null) return output;
        foreach (var pairNode in ExperiencePeopleIn(game, people))
        {
            var pair = (JsonObject)pairNode!;
            var entry = (JsonObject)pair["entry"]!;
            var nameNode = pair["name"];
            var name = Str(nameNode) ?? "";
            var about = new List<string>();
            if (Truthy(entry.ContainsKey("description") ? entry["description"] : null))
                about.Add($"{name}: {(Str(entry["description"]) ?? "")}");
            if (Truthy(entry.ContainsKey("voice") ? entry["voice"] : null))
                about.Add($"How {name} speaks: {(Str(entry["voice"]) ?? "")}");
            if (about.Count > 0)
                output.Add(new JsonObject { ["name"] = name, ["keys"] = new JsonArray(name), ["content"] = string.Join("\n", about) });
            if (entry["lore"] is JsonArray loreArr)
            {
                for (var i = 0; i < loreArr.Count; i++)
                {
                    if (loreArr[i] is not JsonObject lore) continue;
                    var loreName = lore.ContainsKey("name") && lore["name"] is not null ? Clone(lore["name"]) : JsonValue.Create($"{name} ({i + 1})");
                    output.Add(new JsonObject
                    {
                        ["name"] = loreName,
                        ["keys"] = lore.ContainsKey("keys") ? Clone(lore["keys"]) : new JsonArray(),
                        ["content"] = lore.ContainsKey("content") ? Clone(lore["content"]) : null,
                    });
                }
            }
        }
        if (people["lore"] is JsonArray globalLore)
        {
            for (var i = 0; i < globalLore.Count; i++)
            {
                if (globalLore[i] is not JsonObject lore) continue;
                output.Add(new JsonObject
                {
                    ["name"] = lore.ContainsKey("name") && lore["name"] is not null ? Clone(lore["name"]) : JsonValue.Create($"Lore {i + 1}"),
                    ["keys"] = lore.ContainsKey("keys") ? Clone(lore["keys"]) : new JsonArray(),
                    ["content"] = lore.ContainsKey("content") ? Clone(lore["content"]) : null,
                });
            }
        }
        return output;
    }

    public static JsonArray ExperiencePeopleImages(JsonObject? people)
    {
        var output = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(JsonNode? node)
        {
            var s = Str(node);
            if (s is null || s.Length == 0) return;
            if (seen.Add(s)) output.Add(s);
        }
        if (people is not null && people["people"] is JsonArray arr)
            foreach (var node in arr)
            {
                if (node is not JsonObject person) continue;
                if (Truthy(person.ContainsKey("portrait") ? person["portrait"] : null)) Add(person["portrait"]);
                if (person["expressions"] is JsonObject exprs)
                    foreach (var pair in exprs) Add(pair.Value);
            }
        return new JsonArray(output.Select(s => (JsonNode?)s).ToArray());
    }

    public static int ExperiencePeopleMinor(JsonObject? people)
    {
        if (people is not null && people["people"] is JsonArray arr)
        {
            var anyCompanion = false;
            foreach (var node in arr)
            {
                if (node is not JsonObject person || person["companion"] is not JsonObject companion) continue;
                anyCompanion = true;
                if (Truthy(companion.ContainsKey("noncombatant") ? companion["noncombatant"] : null)) return 360;
            }
            if (anyCompanion) return 347;
        }
        return 346;
    }

    public static double ExperienceSheetLevel(JsonNode? build, JsonNode? levelFields)
    {
        var fields = build is JsonObject bo ? bo["fields"] as JsonObject : null;
        if (fields is null || levelFields is not JsonArray lv) return 0;
        double sum = 0;
        foreach (var fieldNode in lv)
        {
            var field = Str(fieldNode);
            if (field is null) continue;
            var value = fields.ContainsKey(field) ? JsNumber(fields[field]) : double.NaN;
            if (double.IsFinite(value) && value > 0) sum += value;
        }
        return sum;
    }

    public static JsonObject? ExperienceCompanionSheet(JsonObject? companion, string rulesetId)
    {
        if (companion is null || companion["sheets"] is not JsonObject sheets) return null;
        if (sheets.ContainsKey(rulesetId) && sheets[rulesetId] is JsonObject exact) return (JsonObject)Clone(exact)!;
        var bare = SheetPrefixRegex.Replace(rulesetId, "", 1);
        if (sheets.ContainsKey(bare) && sheets[bare] is JsonObject stripped) return (JsonObject)Clone(stripped)!;
        return null;
    }

    public static JsonNode? ExperienceCompanionBuild(JsonObject? sheet, double partyLevel)
    {
        if (sheet is null || sheet["builds"] is not JsonArray builds || builds.Count == 0) return null;
        JsonObject? last = null;
        foreach (var node in builds)
        {
            if (node is not JsonObject build) continue;
            var at = Num(build.ContainsKey("at") ? build["at"] : null);
            if (at.HasValue && at.Value <= partyLevel) last = build;
        }
        last ??= builds[0] as JsonObject;
        return last is null ? null : Clone(last);
    }

    public static JsonObject? ExperienceCompanionNamed(JsonObject? game, JsonObject? people, string name)
    {
        var wanted = name.Trim().ToLowerInvariant();
        foreach (var node in ExperiencePeopleIn(game, people))
        {
            var pair = (JsonObject)node!;
            var entry = (JsonObject)pair["entry"]!;
            if (!Truthy(entry.ContainsKey("companion") ? entry["companion"] : null)) continue;
            var entryName = Str(pair["name"]) ?? "";
            if (entryName.Trim().ToLowerInvariant() == wanted)
                return new JsonObject { ["entry"] = Clone(entry), ["name"] = Clone(pair["name"]) };
        }
        return null;
    }

    public static JsonNode ExperienceDressedNpc(JsonNode? npcNode, JsonObject? people)
    {
        if (npcNode is not JsonObject npc) return Clone(npcNode);
        var worldId = Str(npc.ContainsKey("worldId") ? npc["worldId"] : null);
        if (string.IsNullOrEmpty(worldId) || people is null || people["people"] is not JsonArray arr)
            return Clone(npc)!;
        JsonObject? entry = null;
        foreach (var node in arr)
            if (node is JsonObject person && Str(person["person"]) == worldId) { entry = person; break; }
        if (entry is null) return Clone(npc)!;
        var output = CloneObj(npc);
        var portrait = entry.ContainsKey("portrait") && Truthy(entry["portrait"]) && people["urls"] is JsonObject urls
            ? urls[Str(entry["portrait"])!] : null;
        if (Truthy(portrait) && !Truthy(npc.ContainsKey("avatarUrl") ? npc["avatarUrl"] : null))
            output["avatarUrl"] = Clone(portrait);
        if (entry.ContainsKey("description") && Truthy(entry["description"]))
        {
            var baseDesc = npc.ContainsKey("description") ? npc["description"] : null;
            output["description"] = (Str(entry["description"]) ?? "") + "\n\n" + (baseDesc is null ? "undefined" : (Str(baseDesc) ?? CoerceText(baseDesc)));
        }
        return output;
    }
    static string CoerceText(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsJson.NumberToString(d);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }

    public static string ExperienceCompanionsPromptText(JsonObject? game, JsonObject? people, JsonArray? party)
    {
        var companions = new List<(JsonObject Entry, string Name)>();
        foreach (var node in ExperiencePeopleIn(game, people))
        {
            var pair = (JsonObject)node!;
            var entry = (JsonObject)pair["entry"]!;
            if (Truthy(entry.ContainsKey("companion") ? entry["companion"] : null))
                companions.Add((entry, Str(pair["name"]) ?? ""));
        }
        if (companions.Count == 0) return "";
        var inParty = new HashSet<string>(StringComparer.Ordinal);
        if (party is not null)
            foreach (var n in party)
            {
                var name = Str(n);
                if (name is not null) inParty.Add(name.Trim().ToLowerInvariant());
            }
        var lines = new List<string>();
        foreach (var (entry, name) in companions)
        {
            var personId = Str(entry["person"]) ?? "";
            var match = PersonIdRegex.Match(personId);
            string? placeName = null;
            if (match.Success && game?["world"] is JsonObject world && world["places"] is JsonArray places)
            {
                var placeId = match.Groups[1].Value;
                foreach (var p in places)
                    if (p is JsonObject po && Str(po["id"]) == placeId) { placeName = Str(po["name"]); break; }
            }
            var companion = entry["companion"] as JsonObject ?? new JsonObject();
            var roleRaw = companion.ContainsKey("role") && Truthy(companion["role"]) ? ": " + (Str(companion["role"]) ?? CoerceText(companion["role"])) : "";
            var noncombatant = Truthy(companion.ContainsKey("noncombatant") ? companion["noncombatant"] : null)
                ? " (never fights; kept out of every fight)" : "";
            var role = roleRaw + noncombatant;
            var where = inParty.Contains(name.Trim().ToLowerInvariant())
                ? " (travelling with the party)"
                : placeName is not null ? $" (at {placeName})" : "";
            lines.Add($"- {name}{where}{role}");
        }
        const string header = "Companions this Experience offers. Only they may join the party: take one in with [party_change: character=\"Name\" change=\"add\"] once they agree to come, and let one go with change=\"remove\".";
        return header + "\n" + string.Join("\n", lines);
    }
}
