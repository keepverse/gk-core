using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.5d canonical ruleset/content helpers: definition validation,
/// canonical sheet envelope read/create, item-book projection and structured
/// starting-gear resolution (W10 StartingGearCore ledger + item refs). Relative
/// ruleset sheet ops/layers DROP under ADR-0063; item-condition wear/repair
/// works on canonical inventory stack condition fields.
/// </summary>
public static class RulesetContentCore
{
    static JsonNode? Clone(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static bool IsObj(JsonNode? n) => n is JsonObject;

    public static JsonArray ValidateDefinition(JsonNode? raw)
    {
        var issues = new JsonArray();
        void Add(string msg) => issues.Add(msg);
        if (raw is not JsonObject def) { Add("definition must be an object"); return issues; }
        if (Str(def["id"]) is not { } id || id.Length == 0) Add("definition.id is required");
        if (Num(def["schemaVersion"]) is not 1) Add("definition.schemaVersion must be 1");
        if (Num(def["version"]) is not > 0) Add("definition.version must be positive");
        if (Str(def["name"]) is not { } name || name.Trim().Length == 0) Add("definition.name is required");
        if (!IsObj(def["coverage"])) Add("definition.coverage must be an object");
        if (!IsObj(def["resolution"])) Add("definition.resolution must be an object");
        if (!IsObj(def["sheet"])) Add("definition.sheet must be an object");
        else
        {
            var sheet = (JsonObject)def["sheet"]!;
            if (Num(sheet["version"]) is not > 0) Add("definition.sheet.version must be positive");
            if (sheet["abilities"] is not JsonArray) Add("definition.sheet.abilities must be an array");
            if (sheet["skills"] is not JsonArray) Add("definition.sheet.skills must be an array");
        }
        if (!IsObj(def["gm"])) Add("definition.gm must be an object");
        return issues;
    }

    public static JsonObject? CreateSheetEnvelope(JsonObject? definition, JsonObject? build)
    {
        if (definition is null) return null;
        var sheet = definition["sheet"] as JsonObject;
        var version = Num(sheet?["version"]);
        if (!version.HasValue || version.Value <= 0) return null;
        var v = (int)version.Value;
        return new JsonObject
        {
            ["v"] = v,
            ["build"] = build is null ? new JsonObject
            {
                ["abilities"] = new JsonObject(), ["skills"] = new JsonObject(),
                ["bonuses"] = new JsonObject(), ["fields"] = new JsonObject(),
            } : CloneObj(build),
        };
    }

    public static JsonObject? ReadSheetEnvelope(JsonObject? definition, JsonNode? raw)
    {
        if (definition is null || raw is not JsonObject envelope) return null;
        var sheet = definition["sheet"] as JsonObject;
        var version = Num(sheet?["version"]);
        if (!version.HasValue) return null;
        if (Num(envelope["v"]) != version.Value) return null;
        if (envelope["build"] is not JsonObject build) return null;
        return new JsonObject { ["v"] = (int)version.Value, ["build"] = CloneObj(build) };
    }

    public static JsonObject BuildItemBook(JsonNode? catalog)
    {
        var entries = new JsonArray();
        var byId = new JsonObject();
        void AddEntry(JsonObject source)
        {
            var id = Str(source["item"]) ?? Str(source["id"]) ?? "";
            if (id.Length == 0 || byId.ContainsKey(id)) return;
            var entry = new JsonObject
            {
                ["item"] = id,
                ["name"] = Str(source["name"]) ?? id,
            };
            if (Str(source["category"]) is string category) entry["category"] = category;
            if (source["slots"] is JsonObject slots) entry["slots"] = CloneObj(slots);
            if (source["service"] is JsonValue sv && sv.TryGetValue<bool>(out var service) && service) entry["service"] = true;
            entries.Add(CloneObj(entry));
            byId[id] = entry;
        }
        if (catalog is JsonArray arr)
            foreach (var node in arr.OfType<JsonObject>()) AddEntry(node);
        else if (catalog is JsonObject obj)
        {
            if (obj["entries"] is JsonArray list) foreach (var node in list.OfType<JsonObject>()) AddEntry(node);
            else foreach (var pair in obj)
                if (pair.Value is JsonObject item) AddEntry(item);
        }
        return new JsonObject { ["entries"] = entries, ["byId"] = byId };
    }

    static JsonObject RefuseGear(string reason, string detail) => new()
    {
        ["ok"] = false, ["reason"] = reason, ["detail"] = detail,
    };

    public static JsonObject ResolveStartingGear(
        JsonObject? definition, JsonObject? itemBook, JsonObject selection)
    {
        var gearId = Str(selection["gear"]) ?? "";
        var gearRows = definition?["items"] is JsonObject items && items["startingGear"] is JsonArray sg ? sg : new JsonArray();
        JsonObject? gear = gearRows.OfType<JsonObject>().FirstOrDefault(g => Str(g["id"]) == gearId);
        if (gear is null) return RefuseGear("unknown-gear", $"No starting gear \"{gearId}\"");
        var bookById = itemBook?["byId"] as JsonObject ?? new JsonObject();
        var bookEntries = itemBook?["entries"] as JsonArray ?? new JsonArray();
        var choicesInput = selection["choices"] as JsonArray ?? new JsonArray();
        var gearChoices = gear["choices"] as JsonArray ?? new JsonArray();
        if (choicesInput.Count != gearChoices.Count)
            return RefuseGear("choice", $"\"{Str(gear["label"]) ?? gearId}\" asks {gearChoices.Count} choices");
        var lines = new List<(string Key, JsonObject Line)>();
        var baseLines = gear["lines"] as JsonArray ?? new JsonArray();
        for (var i = 0; i < baseLines.Count; i++)
            if (baseLines[i] is JsonObject line) lines.Add((i.ToString(System.Globalization.CultureInfo.InvariantCulture), line));
        for (var ci = 0; ci < gearChoices.Count; ci++)
        {
            if (gearChoices[ci] is not JsonObject choice) continue;
            var options = choice["options"] as JsonArray ?? new JsonArray();
            if (options.Count == 0) continue;
            var pickNode = choicesInput[ci];
            if (pickNode is not JsonValue pv || !pv.TryGetValue<double>(out var pd)
                || !double.IsFinite(pd) || Math.Floor(pd) != pd || pd < 0 || pd >= options.Count)
                return RefuseGear("choice", $"Choose one of \"{Str(choice["label"]) ?? ci.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"");
            var option = options[(int)pd] as JsonObject;
            if (option is null) return RefuseGear("choice", $"Choose one of \"{Str(choice["label"]) ?? ci.ToString(System.Globalization.CultureInfo.InvariantCulture)}\"");
            var optionLines = option["lines"] as JsonArray ?? new JsonArray();
            for (var li = 0; li < optionLines.Count; li++)
                if (optionLines[li] is JsonObject line)
                    lines.Add(($"{ci}.{li}", line));
        }
        var offered = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var e in bookEntries.OfType<JsonObject>())
        {
            if (e["service"] is JsonValue sv && sv.TryGetValue<bool>(out var service) && service) continue;
            var item = Str(e["item"]);
            if (!string.IsNullOrEmpty(item)) offered[item!] = e;
        }
        var adds = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var drops = new List<string>();
        void Add(string key, JsonObject next)
        {
            if (adds.TryGetValue(key, out var before))
            {
                before["count"] = (Num(before["count"]) ?? 0) + (Num(next["count"]) ?? 0);
                if (next["equip"]?.GetValue<bool>() == true) before["equip"] = true;
            }
            else adds[key] = CloneObj(next);
        }
        var picks = selection["picks"] as JsonObject ?? new JsonObject();
        foreach (var (key, line) in lines)
        {
            if (line.ContainsKey("oneOf") && line["oneOf"] is JsonArray oneOf)
            {
                var refs = oneOf.Select(Str).Where(s => s is not null).Cast<string>().ToList();
                var offeredRefs = refs.Where(r => offered.ContainsKey(r)).ToList();
                if (offeredRefs.Count == 0)
                {
                    var knownNames = new List<string>();
                    foreach (var r in refs)
                    {
                        if (!bookById.ContainsKey(r) || bookById[r] is not JsonObject known)
                            return RefuseGear("unknown-item", $"An item of line {key} is not in this ruleset");
                        knownNames.Add(Str(known["name"]) ?? r);
                    }
                    drops.Add(string.Join(" or ", knownNames));
                    continue;
                }
                var picked = Str(picks[key]);
                JsonObject? chosen = picked is not null && refs.Contains(picked) && offered.ContainsKey(picked)
                    ? offered[picked!] : null;
                if (chosen is null) return RefuseGear("pick", $"Pick one of the list for line {key}");
                var item = Str(chosen["item"]) ?? "";
                var add = new JsonObject
                {
                    ["item"] = item, ["name"] = Str(chosen["name"]) ?? item,
                    ["count"] = Num(line["count"]) ?? 1,
                };
                if (line["equip"] is JsonValue ev && ev.TryGetValue<bool>(out var eq) && eq) add["equip"] = true;
                Add(item, add);
            }
            else if (Str(line["item"]) is string lineItem)
            {
                if (offered.TryGetValue(lineItem, out var entry))
                {
                    var add = new JsonObject
                    {
                        ["item"] = lineItem, ["name"] = Str(entry["name"]) ?? lineItem,
                        ["count"] = Num(line["count"]) ?? 1,
                    };
                    if (line["equip"] is JsonValue ev && ev.TryGetValue<bool>(out var eq) && eq) add["equip"] = true;
                    Add(lineItem, add);
                }
                else if (bookById.ContainsKey(lineItem) && bookById[lineItem] is JsonObject known)
                    drops.Add(Str(known["name"]) ?? lineItem);
                else return RefuseGear("unknown-item", $"No item \"{lineItem}\" in this ruleset");
            }
            else if (Str(line["coins"]) is string coinId)
            {
                var units = definition?["items"] is JsonObject defItems && defItems["currencies"] is JsonArray fams
                    ? fams.OfType<JsonObject>().SelectMany(f => f["units"] is JsonArray u ? u.OfType<JsonObject>() : Enumerable.Empty<JsonObject>())
                        .FirstOrDefault(u => Str(u["id"]) == coinId)
                    : null;
                if (units is null)
                {
                    drops.Add(coinId);
                    continue;
                }
                var count = Num(line["count"]) ?? 0;
                if (Str(line["roll"]) is string roll && !line.ContainsKey("count"))
                {
                    var itemId = InventoryCore.GameInventoryCoinRef(coinId);
                    Add($"{itemId}:{key}", new JsonObject
                    {
                        ["item"] = itemId, ["name"] = Str(units["label"]) ?? coinId,
                        ["count"] = 0, ["rolled"] = roll,
                    });
                    continue;
                }
                if (count <= 0) continue;
                var coinItem = InventoryCore.GameInventoryCoinRef(coinId);
                Add(coinItem, new JsonObject
                {
                    ["item"] = coinItem, ["name"] = Str(units["label"]) ?? coinId, ["count"] = count,
                });
            }
            else if (Str(line["name"]) is string plainName)
            {
                var count = Num(line["count"]) ?? 1;
                Add("name:" + plainName.ToLowerInvariant(), new JsonObject { ["name"] = plainName, ["count"] = count });
            }
        }
        if (adds.Count == 0) return RefuseGear("empty", $"Nothing of \"{Str(gear["label"]) ?? gearId}\" is in this game");
        return new JsonObject
        {
            ["ok"] = true,
            ["gear"] = CloneObj(gear),
            ["adds"] = new JsonArray(adds.Values.Select(a => (JsonNode?)CloneObj(a)).ToArray()),
            ["dropped"] = new JsonArray(drops.Select(d => (JsonNode?)d).ToArray()),
        };
    }

    public static JsonObject ApplyItemCondition(JsonObject item, int wearDelta = 0, int? repairAmount = null)
    {
        var result = CloneObj(item);
        var max = Num(item["conditionMax"]) is double m && m > 0 ? Math.Min(1_000_000, Math.Floor(m)) : 100;
        var current = Num(item["condition"]) is double c ? Math.Max(0, Math.Min(max, Math.Truncate(c))) : max;
        current = Math.Max(0, current - Math.Max(0, wearDelta));
        if (repairAmount is int repair && repair > 0) current = Math.Min(max, current + repair);
        result["conditionMax"] = max;
        result["condition"] = current;
        if (current <= 0) result["broken"] = true;
        else result.Remove("broken");
        return result;
    }
}
