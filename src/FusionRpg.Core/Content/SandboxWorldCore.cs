using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;
using System.Text.RegularExpressions;
using FusionRpg.Core.Content;

namespace FusionRpg.Core.Content;

public sealed class SandboxValidationException : Exception
{
    public SandboxValidationException(string message) : base(message) { }
}

/// <summary>
/// W11 T11.2k pure Studio sandbox-world.mjs core: cast validation/projection,
/// public roles, setting source, opening world composition (forge/nativeIntro/
/// starting regions/books state). Host run callback is unused (empty facts),
/// templates are passed by the host, and RO6 gameSetup payload stays Studio.
/// </summary>
public static class SandboxWorldCore
{
    static readonly Regex BadChoice = new(@"[|\[\]\p{Cc}]|\{\{|\}\}", RegexOptions.CultureInvariant);
    static void Check(bool condition, string message) { if (!condition) throw new SandboxValidationException(message); }
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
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
    static string Coerce(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return d.ToString("G15", System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return JsJson.Stringify(node);
    }
    static string CoerceProp(JsonObject o, string key) => o.ContainsKey(key) ? Coerce(o[key]) : "undefined";
    static void AddIfPresent(JsonObject target, JsonObject source, string key)
    {
        if (source.ContainsKey(key)) target[key] = Clone(source[key]);
    }
    static bool HasKnown(JsonObject fact, string role)
    {
        if (fact["known"] is not JsonArray known) return false;
        return known.OfType<JsonValue>().Any(v => v.TryGetValue<string>(out var s) && s == role);
    }
    static JsonArray Arr(JsonObject? o, string key) => o?[key] as JsonArray ?? new JsonArray();

    public static JsonObject SandboxCast(JsonObject origin)
    {
        var roles = new JsonObject();
        var names = new HashSet<string>(StringComparer.Ordinal);
        string Norm(string s) => s.Normalize(NormalizationForm.FormC).Trim().ToLowerInvariant();
        var player = origin.ContainsKey("player") ? origin["player"] : null;
        if (player is not null) names.Add(Norm(Coerce(player)));
        var facts = Arr(origin, "facts");
        foreach (var node in Arr(origin, "forge"))
        {
            var person = node as JsonObject;
            Check(person is not null, "Kiểm tra vai trong thế giới mở.");
            var idNode = person!.ContainsKey("id") ? person["id"] : null;
            var id = Str(idNode);
            Check(StudioOriginCore.KeyOk(id) && !roles.ContainsKey(id!) && id != "hero"
                && Truthy(person.ContainsKey("goal") ? person["goal"] : null)
                && Truthy(person.ContainsKey("place") ? person["place"] : null)
                && Truthy(person.ContainsKey("activity") ? person["activity"] : null)
                && Truthy(person.ContainsKey("voice") ? person["voice"] : null)
                && Truthy(person.ContainsKey("relation") ? person["relation"] : null)
                && Truthy(person.ContainsKey("role") ? person["role"] : null),
                "Kiểm tra vai trong thế giới mở.");
            var sourceNode = person.ContainsKey("source") ? person["source"] : null;
            var labelNode = person.ContainsKey("label") ? person["label"] : null;
            var source = Truthy(sourceNode) ? sourceNode : null;
            var label = labelNode;
            JsonNode? record = null;
            if (source is not null)
            {
                var fact = facts.OfType<JsonObject>().FirstOrDefault(f =>
                    f.ContainsKey("id") && f["id"] is not null && Clone(f["id"])!.ToJsonString() == Clone(source)!.ToJsonString()
                    && f.ContainsKey("value") && f["value"] is not null && Clone(f["value"])!.ToJsonString() == Clone(label)!.ToJsonString());
                record = fact?["evidence"] is JsonObject ev && ev.ContainsKey("record") ? ev["record"] : null;
            }
            Check(source is null || Truthy(record), "Chưa khớp danh tính gốc của " + CoerceProp(person, "label"));
            var identityText = Truthy(record) ? Coerce(record) : "forge-" + id;
            Check(!roles.Any(pair => pair.Value is JsonObject existing && existing.ContainsKey("identity")
                    && existing["identity"] is not null && Clone(existing["identity"])!.ToJsonString() == Clone(record ?? (JsonNode?)JsonValue.Create(identityText))!.ToJsonString()),
                "Trùng hồ sơ nhân vật.");
            var aliasList = new List<JsonNode?>();
            if (labelNode is not null) aliasList.Add(labelNode);
            if (person["aliases"] is JsonArray aliases) aliasList.AddRange(aliases.Select(a => Clone(a)));
            foreach (var aliasNode in aliasList)
            {
                var key = Norm(Coerce(aliasNode));
                Check(key.Length > 0 && !names.Contains(key), "Tên hoặc bí danh trùng nhau trong dàn vai.");
                names.Add(key);
            }
            var role = CloneObj(person);
            role["identity"] = Truthy(record) ? Clone(record) : JsonValue.Create(identityText);
            role["provenance"] = Truthy(record) ? "origin" : "world-forge";
            role["met"] = false;
            role["memory"] = StudioOriginCore.KnownFacts(facts, id!);
            role["prior"] = Clone(person.ContainsKey("activity") ? person["activity"] : null);
            roles[id!] = role;
        }
        return roles;
    }

    public static JsonObject PublicRole(JsonObject r)
    {
        var masked = Truthy(r.ContainsKey("masked") ? r["masked"] : null);
        var output = new JsonObject { ["id"] = Clone(r.ContainsKey("id") ? r["id"] : null) };
        var sourceKey = masked ? "alias" : "label";
        if (r.ContainsKey(sourceKey)) output["name"] = Clone(r[sourceKey]);
        output["role"] = masked ? (JsonNode?)JsonValue.Create("Chưa rõ thân phận") : Clone(r.ContainsKey("role") ? r["role"] : null);
        if (Truthy(r.ContainsKey("met") ? r["met"] : null) && Truthy(r.ContainsKey("lastSeen") ? r["lastSeen"] : null))
            output["lastSeen"] = Clone(r["lastSeen"]);
        return output;
    }

    public static JsonObject SettingSource(JsonObject origin, string? gameId)
    {
        var profile = origin["profile"] as JsonObject ?? new JsonObject();
        var facts = Arr(origin, "facts");
        var publicFacts = facts.OfType<JsonObject>().Where(f => HasKnown(f, "*") || HasKnown(f, "hero")).ToList();
        var inventory = Arr(profile, "inventory");
        var roles = new JsonArray();
        foreach (var pair in SandboxCast(origin))
        {
            var r = (JsonObject)pair.Value!;
            var pub = PublicRole(r);
            var outRole = CloneObj(pub);
            AddIfPresent(outRole, r, "place");
            outRole["known"] = Truthy(r.ContainsKey("known") ? r["known"] : null);
            if (!Truthy(r.ContainsKey("masked") ? r["masked"] : null))
            {
                AddIfPresent(outRole, r, "voice");
                AddIfPresent(outRole, r, "activity");
                AddIfPresent(outRole, r, "goal");
                if (r.ContainsKey("aliases"))
                {
                    var al = r["aliases"];
                    outRole["aliases"] = al is null ? new JsonArray() : Truthy(al) ? Clone(al) : new JsonArray();
                }
                else outRole["aliases"] = new JsonArray();
            }
            if (Truthy(r.ContainsKey("reachable") ? r["reachable"] : null))
            {
                var reach = r["reachable"];
                var item = inventory.OfType<JsonObject>().FirstOrDefault(i =>
                    i["id"] is not null && Clone(i["id"])!.ToJsonString() == Clone(reach)!.ToJsonString());
                if (item is not null && item.ContainsKey("name")) outRole["device"] = Clone(item["name"]);
            }
            var evidence = new JsonArray();
            var rid = r.ContainsKey("id") ? r["id"] : null;
            foreach (var f in publicFacts)
            {
                if (!(HasKnown(f, "*") || (rid is not null && f["known"] is JsonArray known
                    && known.OfType<JsonValue>().Any(v => v.TryGetValue<string>(out var s) && s == Str(rid))))) continue;
                var e = new JsonObject();
                AddIfPresent(e, f, "id");
                AddIfPresent(e, f, "kind");
                AddIfPresent(e, f, "value");
                evidence.Add(e);
            }
            outRole["evidence"] = evidence;
            var witnessId = r.ContainsKey("witness") ? r["witness"] : null;
            var witness = Truthy(witnessId) && facts.OfType<JsonObject>().Any(f =>
                f["id"] is not null && Clone(f["id"])!.ToJsonString() == Clone(witnessId)!.ToJsonString() && HasKnown(f, Str(rid) ?? ""));
            outRole["witness"] = witness;
            roles.Add(outRole);
        }
        var output = new JsonObject { ["gameId"] = Clone(gameId is null ? null : JsonValue.Create(gameId)) };
        output["roles"] = roles;
        output["player"] = Clone(origin.ContainsKey("player") ? origin["player"] : null);
        if (profile.ContainsKey("system") && Truthy(profile["system"]))
        {
            var system = profile["system"] is JsonObject so ? CloneObj(so) : new JsonObject();
            system["player"] = Clone(output["player"]);
            output["system"] = system;
        }
        var opening = new JsonObject
        {
            ["scene"] = Clone(profile.ContainsKey("scene") ? profile["scene"] : null),
        };
        var hero = profile["hero"] as JsonObject ?? new JsonObject();
        opening["condition"] = Clone(hero.ContainsKey("condition") ? hero["condition"] : null);
        var items = new JsonArray();
        foreach (var iNode in inventory.OfType<JsonObject>())
        {
            if (!Truthy(iNode["atScene"])) continue;
            var item = new JsonObject();
            AddIfPresent(item, iNode, "name");
            AddIfPresent(item, iNode, "place");
            if (iNode.ContainsKey("atScene")) item["at"] = Clone(iNode["atScene"]);
            AddIfPresent(item, iNode, "condition");
            items.Add(item);
        }
        opening["items"] = items;
        output["opening"] = opening;
        return output;
    }

    static void ValidateOpening(JsonObject origin)
    {
        var profile = origin["profile"] as JsonObject ?? new JsonObject();
        var facts = Arr(origin, "facts");
        var hero = profile["hero"] as JsonObject ?? new JsonObject();
        var player = origin.ContainsKey("player") ? origin["player"] : null;
        var heroOrigin = hero.ContainsKey("origin") ? hero["origin"] : null;
        Check(facts.OfType<JsonObject>().Any(f =>
            f["id"] is not null && Clone(f["id"])!.ToJsonString() == Clone(heroOrigin)!.ToJsonString()
            && f["value"] is not null && Clone(f["value"])!.ToJsonString() == Clone(player)!.ToJsonString()),
            "Chưa xác định đúng người chơi.");
        foreach (var item in Arr(profile, "inventory").OfType<JsonObject>())
        {
            var ev = item.ContainsKey("evidence") ? item["evidence"] : null;
            Check(facts.OfType<JsonObject>().Any(f =>
                f["id"] is not null && Clone(f["id"])!.ToJsonString() == Clone(ev)!.ToJsonString() && HasKnown(f, "hero")),
                "Thiếu nguồn vật mang theo.");
        }
    }

    static string NativeIntro(JsonObject profile, string opening)
    {
        var sceneNode = profile.ContainsKey("scene") ? profile["scene"] : null;
        var inventory = Arr(profile, "inventory").OfType<JsonObject>().ToList();
        var visible = inventory.Where(i => !Truthy(i["atScene"]) || (sceneNode is not null && i["atScene"] is not null && Clone(i["atScene"])!.ToJsonString() == Clone(sceneNode)!.ToJsonString())).ToList();
        var available = new List<JsonObject>();
        foreach (var c in Arr(profile, "choices").OfType<JsonObject>())
        {
            if (Truthy(c.ContainsKey("at") ? c["at"] : null)
                && (sceneNode is null || c["at"] is null || Clone(c["at"])!.ToJsonString() != Clone(sceneNode)!.ToJsonString())) continue;
            if (Truthy(c.ContainsKey("item") ? c["item"] : null)
                && !visible.Any(i => i["id"] is not null && c["item"] is not null && Clone(i["id"])!.ToJsonString() == Clone(c["item"])!.ToJsonString())) continue;
            available.Add(c);
        }
        string Label(JsonNode? value)
        {
            var s = Str(value);
            Check(s is not null && s.Trim().Length > 0 && !BadChoice.IsMatch(s), "Lựa chọn không hợp lệ trong thẻ Marinara.");
            return "\"" + s!.Trim() + "\"";
        }
        var text = available.Count > 0
            ? opening + "\n[choices: " + string.Join(" | ", available.Select(c => Label(c.ContainsKey("text") ? c["text"] : null))) + "]"
            : opening;
        Check(text.Length <= 8000, "Cảnh mở và thẻ vượt quá dung lượng gameIntro của Marinara.");
        return text;
    }

    static JsonArray StartingRegions(JsonObject profile)
    {
        var scene = profile.ContainsKey("scene") ? profile["scene"] : null;
        var names = new List<JsonNode?>();
        if (scene is not null) names.Add(scene);
        foreach (var node in Arr(profile, "places"))
        {
            if (node is null) continue;
            if (!names.Any(n => Clone(n)!.ToJsonString() == Clone(node)!.ToJsonString())) names.Add(Clone(node));
        }
        var regions = new JsonArray();
        for (var i = 0; i < names.Count; i++)
        {
            regions.Add(new JsonObject
            {
                ["id"] = "place_" + i,
                ["name"] = Clone(names[i]),
                ["type"] = "region",
                ["discovered"] = i == 0,
                ["connectedTo"] = new JsonArray(),
            });
        }
        foreach (var wayNode in Arr(profile, "ways"))
        {
            if (wayNode is not JsonArray { Count: >= 2 } way) throw new SandboxValidationException("Đường đi cần hai địa điểm khác nhau trong bản đồ.");
            var from = way[0]; var to = way[1];
            var ai = names.FindIndex(n => Clone(n)!.ToJsonString() == Clone(from)!.ToJsonString());
            var bi = names.FindIndex(n => Clone(n)!.ToJsonString() == Clone(to)!.ToJsonString());
            Check(ai >= 0 && bi >= 0 && ai != bi, "Đường đi cần hai địa điểm khác nhau trong bản đồ.");
            var a = (JsonObject)regions[ai]!;
            var b = (JsonObject)regions[bi]!;
            var aid = Str(a["id"])!; var bid = Str(b["id"])!;
            var aconn = (JsonArray)a["connectedTo"]!;
            var bconn = (JsonArray)b["connectedTo"]!;
            if (!aconn.Any(n => Str(n) == bid) && !bconn.Any(n => Str(n) == aid)) aconn.Add(bid);
        }
        return regions;
    }

    public static JsonObject OpeningWorld(JsonObject origin, JsonObject loreTemplate)
    {
        ValidateOpening(origin);
        var profile = origin["profile"] as JsonObject ?? new JsonObject();
        var facts = Arr(origin, "facts");
        var name = CoerceProp(origin, "name");
        var player = CoerceProp(origin, "player");
        var hero = profile["hero"] as JsonObject ?? new JsonObject();
        var cast = SandboxCast(origin);
        var contacts = cast.Where(pair => Truthy(((JsonObject)pair.Value!)["known"]))
            .Select(pair => (JsonObject)pair.Value!).ToList();
        var publicCast = contacts.Select(PublicRole).ToList();
        var charter = "**Standing Situation:**\n" + CoerceProp(profile, "standing") + " " + CoerceProp(hero, "bio") + "\n\n" +
            "**Tonal Mandate (binding behavioral directive — applies to every response):**\n" + CoerceProp(profile, "mandate");
        var castLines = publicCast.Select(r => CoerceProp(r, "name") + " | " + CoerceProp(r, "role")).ToList();
        var seed = new JsonObject
        {
            ["name"] = Clone(origin["name"]),
            ["player"] = Clone(origin["player"]),
            ["genre"] = Clone(profile["style"]),
            ["description"] = CoerceProp(hero, "bio") + " " + CoerceProp(hero, "stats"),
            ["world"] = Clone(profile["standing"]),
            ["places"] = Clone(profile["scene"]),
            ["opening"] = Clone(profile["opening"]),
            ["tension"] = charter,
            ["cast"] = castLines.Count > 0 ? string.Join("\n", castLines) : "Xung quanh | Chưa gặp ai",
        };
        var world = WorldForgeWorldCore.Forge(_ => null, new JsonObject { ["seed"] = seed }, loreTemplate);
        var npcs = new JsonArray();
        var sceneNode = profile["scene"];
        foreach (var r in contacts)
        {
            var placeNode = r.ContainsKey("place") ? r["place"] : null;
            if (placeNode is null || sceneNode is null || Clone(placeNode)!.ToJsonString() != Clone(sceneNode)!.ToJsonString()) continue;
            var pub = PublicRole(r);
            string description;
            if (Truthy(r.ContainsKey("masked") ? r["masked"] : null)) description = CoerceProp(pub, "role");
            else
            {
                var parts = new List<string>();
                if (Truthy(pub.ContainsKey("role") ? pub["role"] : null)) parts.Add(Coerce(pub["role"]));
                if (Truthy(r.ContainsKey("activity") ? r["activity"] : null)) parts.Add(Coerce(r["activity"]));
                description = string.Join(" · ", parts);
            }
            var c = new JsonObject();
            if (pub.ContainsKey("name")) c["name"] = Clone(pub["name"]);
            c["description"] = description;
            npcs.Add(WorldForgeWorldCore.NpcCard(c));
        }
        world["npcs"] = npcs;
        world["sandbox"] = true;
        if (Truthy(profile.ContainsKey("survival") ? profile["survival"] : null)) world["survival"] = Clone(profile["survival"]);
        world["nativeIntro"] = NativeIntro(profile, Str(world["opening"]) ?? "");
        var carried = new JsonArray();
        foreach (var i in Arr(profile, "inventory").OfType<JsonObject>())
            if (!Truthy(i["atScene"])) carried.Add(CoerceProp(i, "name").Trim());
        world["carried"] = carried;
        world["startingRegions"] = StartingRegions(profile);

        var remote = new List<string>();
        var inventory = Arr(profile, "inventory").OfType<JsonObject>().ToList();
        foreach (var r in contacts)
        {
            var placeNode = r.ContainsKey("place") ? r["place"] : null;
            if (placeNode is not null && sceneNode is not null && Clone(placeNode)!.ToJsonString() == Clone(sceneNode)!.ToJsonString()) continue;
            var reachNode = r.ContainsKey("reachable") ? r["reachable"] : null;
            JsonObject? device = null;
            if (Truthy(reachNode))
                device = inventory.FirstOrDefault(i => i["id"] is not null && reachNode is not null && Clone(i["id"])!.ToJsonString() == Clone(reachNode)!.ToJsonString() && !Truthy(i["atScene"]));
            var pub = PublicRole(r);
            var namePart = CoerceProp(pub, "name");
            var rolePart = CoerceProp(pub, "role");
            remote.Add(namePart + " (" + rolePart + ")" + (device is not null ? " via " + CoerceProp(device, "name") : ""));
        }
        var guidance = new List<string>
        {
            "At the opening only, " + player + " is in " + CoerceProp(profile, "scene") + ". " + CoerceProp(hero, "condition") + ".",
        };
        if (remote.Count > 0)
            guidance.Add("Absent contacts: " + string.Join(", ", remote) + ". Distinguish a remote voice from physical arrival. Track each person in one place until they move.");
        guidance.Add("Resolve the chosen attempt. Attribute dialogue to its speaker. Use only what each witness could observe or learn.");
        var rulesNode = profile.ContainsKey("rules") ? profile["rules"] : null;
        if (Truthy(rulesNode))
        {
            var resourcesNode = rulesNode is JsonObject ro && ro.ContainsKey("resources") ? ro["resources"] : null;
            var hasResources = resourcesNode is JsonArray ra && ra.Count > 0 || resourcesNode is JsonValue rv && rv.TryGetValue<string>(out var rs) && rs.Length > 0;
            if (!hasResources)
                guidance.Add("This sheet has no resource pools. Show physical consequences directly in the scene.");
            guidance.Add("For uncertain attempts use [skill_check: skill=\"sheet label\" dc=\"number\"]. Both skill and numeric dc are required. Pick the difficulty from the ladder. Omit who for a solo player check. Reserve who=\"party\" for multiple participants. Wait for the roll before describing success or failure.");
        }
        world["openingGuidance"] = string.Join(" ", guidance);
        if (Truthy(rulesNode))
        {
            JsonObject? system = null;
            if (profile.ContainsKey("system") && Truthy(profile["system"]))
            {
                system = profile["system"] is JsonObject so ? CloneObj(so) : new JsonObject();
                system["player"] = Clone(origin["player"]);
            }
            var compiled = RulesCompilerCore.CompileRules(rulesNode as JsonObject, system);
            if (compiled is not null) world["rules"] = compiled;
        }
        var books = (JsonArray)world["books"]!;
        var charBook = (JsonObject)books[1]!;
        var filtered = new JsonObject();
        var publicNames = publicCast.Where(r => r.ContainsKey("name") && r["name"] is not null).Select(r => Str(r["name"])).Where(n => n is not null).Cast<string>().ToHashSet(StringComparer.Ordinal);
        var entries = (JsonObject)charBook["entries"]!;
        foreach (var pair in entries)
        {
            var entry = pair.Value as JsonObject;
            var comment = entry is not null && entry.ContainsKey("comment") ? Str(entry["comment"]) : null;
            if (comment == player || (comment is not null && publicNames.Contains(comment)))
                filtered[pair.Key] = Clone(pair.Value);
        }
        charBook["entries"] = filtered;
        var standing = (JsonObject)books[2]!;
        standing["name"] = name + " · Thế giới mở";
        var originalEntries = (JsonObject)standing["entries"]!;
        var stateEntry = CloneObj((JsonObject)originalEntries["1"]!);
        stateEntry["uid"] = 0;
        stateEntry["displayIndex"] = 0;
        stateEntry["comment"] = "SANDBOX_STATE";
        standing["entries"] = new JsonObject { ["0"] = stateEntry };
        var knowledge = StudioOriginCore.KnownFacts(facts, "hero");
        var lines = knowledge.OfType<JsonObject>().Select(f =>
            "- " + (Str(f["kind"]) == "belief" ? "Belief: " : "") + CoerceProp(f, "value")).ToList();
        stateEntry["content"] = (CoerceProp(stateEntry, "content")) +
            "\n\nOpening knowledge of " + player + " (historical, superseded by play, not shared with other roles):\n" +
            string.Join("\n", lines);
        return world;
    }
}
