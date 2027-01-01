using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

public sealed class SceneReceiptEntry
{
    public JsonObject Receipt { get; init; } = new();
    public string? KeyHint { get; init; }
}

public sealed class SceneSnapshotHit
{
    public JsonObject Snapshot { get; init; } = new();
    public JsonObject Source { get; init; } = new();
}

public sealed class SceneF2View
{
    public JsonObject PlaceIds { get; init; } = new();
    public Func<string, string?> PlaceIdByName { get; init; } = _ => null;
    public JsonObject? Journal { get; init; }
}

/// <summary>
/// W11 T11.2p pure scene-ledger structured receipt, knowledge/thread,
/// F2 snapshot view, sanitizer, character resolver and required facts helpers.
/// </summary>
public static partial class SceneLedgerCore
{
    static string? GetNonEmptyStr(JsonObject? obj, string key)
    {
        if (obj is null || !obj.ContainsKey(key)) return null;
        var s = Str(obj[key]);
        return s is not null && s.Trim().Length > 0 ? s : null;
    }
    static bool IsJsNumberInteger(JsonNode? node)
    {
        if (node is not JsonValue v) return false;
        double? n = null;
        if (v.TryGetValue<double>(out var d)) n = d;
        else if (v.TryGetValue<int>(out var i)) n = i;
        else if (v.TryGetValue<long>(out var l)) n = l;
        return n.HasValue && double.IsFinite(n.Value) && Math.Floor(n.Value) == n.Value;
    }
    public static JsonNode? SanitizePlainFixture(JsonNode? value)
    {
        var clean = SanitizePlain(value);
        return clean.Exists ? Clone(clean.Value) : null;
    }

    public static bool LooksLikeReceipt(JsonNode? objNode)
    {
        if (objNode is not JsonObject obj) return false;
        return obj.ContainsKey("events") && obj["events"] is JsonArray
            || IsNonEmptyStr(GetOpt(obj, "receiptId").Value)
            || obj.ContainsKey("sourceRef") && obj["sourceRef"] is JsonObject
            || obj.ContainsKey("action") && (obj.ContainsKey("outcome") || obj.ContainsKey("price")
                || obj.ContainsKey("received") || obj.ContainsKey("paid"))
            || obj.ContainsKey("messageId") && (obj.ContainsKey("kind") || obj.ContainsKey("outcome"));
    }

    public static List<SceneReceiptEntry> FlattenReceipts(JsonNode? input)
    {
        var list = new List<SceneReceiptEntry>();
        if (input is null) return list;
        void PushValue(string key, JsonNode? value)
        {
            if (value is JsonArray arr)
            {
                foreach (var item in arr)
                    if (item is JsonObject obj) list.Add(new SceneReceiptEntry { Receipt = obj, KeyHint = key });
            }
            else if (value is JsonObject obj) list.Add(new SceneReceiptEntry { Receipt = obj, KeyHint = key });
        }
        if (input is JsonArray arrInput)
        {
            foreach (var item in arrInput)
            {
                if (item is JsonArray nested)
                {
                    foreach (var sub in nested)
                        if (sub is JsonObject objNested) list.Add(new SceneReceiptEntry { Receipt = objNested });
                }
                else if (item is JsonObject objItem) list.Add(new SceneReceiptEntry { Receipt = objItem });
            }
        }
        else if (input is JsonObject objInput)
        {
            if (LooksLikeReceipt(objInput)) list.Add(new SceneReceiptEntry { Receipt = objInput });
            else
                foreach (var pair in objInput) PushValue(pair.Key, pair.Value);
        }
        return list;
    }

    static readonly Dictionary<string, string> ReceiptDomainMap = new(StringComparer.Ordinal)
    {
        ["sim"] = "time", ["weather"] = "time", ["w1"] = "time",
        ["move"] = "move", ["location"] = "move",
        ["ruleset"] = "ruleset", ["progress"] = "ruleset", ["career"] = "ruleset",
        ["achievement"] = "ruleset", ["training"] = "ruleset",
        ["inventory"] = "inventory", ["item"] = "inventory", ["loot"] = "inventory", ["harvest"] = "inventory",
        ["econ"] = "econ", ["market"] = "econ", ["contract"] = "econ",
        ["check"] = "check", ["action"] = "action", ["story"] = "story", ["body"] = "body",
        ["fight"] = "fight", ["combat"] = "fight",
    };
    public static string? MapReceiptKind(string? rawKind, JsonObject? record)
    {
        var lower = (rawKind ?? "").Trim().ToLowerInvariant();
        if (EventKindSet.Contains(lower)) return lower;
        if (ReceiptDomainMap.TryGetValue(lower, out var fullMapped)) return fullMapped;
        var domain = lower.Split('.')[0];
        if (ReceiptDomainMap.TryGetValue(domain, out var domainMapped)) return domainMapped;
        if (lower.Length == 0 && record is not null)
        {
            if (record.ContainsKey("action")) return "action";
            if (record.ContainsKey("skill")) return "check";
            if (record.ContainsKey("item")) return "inventory";
            if (record.ContainsKey("set") || record.ContainsKey("show")) return "story";
        }
        return null;
    }

    public static void CollectSecretStrings(JsonNode? value, Action<string> add)
    {
        if (value is JsonValue sv && sv.TryGetValue<string>(out var text))
        {
            if (text.Trim().Length > 0) add(text.Trim());
            return;
        }
        if (value is JsonArray arr)
        {
            foreach (var item in arr) CollectSecretStrings(item, add);
            return;
        }
        if (value is JsonObject obj)
            foreach (var pair in obj) CollectSecretStrings(pair.Value, add);
    }

    public static SceneLedgerContext? ContextForReceipt(
        JsonObject receipt,
        string? keyHint,
        IReadOnlyDictionary<string, SceneLedgerContext> contexts,
        IReadOnlyDictionary<double, SceneLedgerContext> primaryByTurn)
    {
        var sourceRef = receipt.ContainsKey("sourceRef") && receipt["sourceRef"] is JsonObject sr ? sr : null;
        var receiptSource = receipt.ContainsKey("source") && receipt["source"] is JsonObject rs ? rs : null;
        var messageNode = FirstNonNullNode(
            (sourceRef, "messageId"), (receipt, "messageId"), (receipt, "message_id"),
            (receiptSource, "message"), (receiptSource, "messageId"));
        var swipeNode = FirstNonNullNode(
            (sourceRef, "swipeIndex"), (receipt, "swipeIndex"), (receipt, "swipe"),
            (receiptSource, "swipe"), (receiptSource, "swipeIndex"));
        var swipe = IntegerOrUndefined(swipeNode, 0);
        if (messageNode is null && keyHint is not null && keyHint.Trim().Length > 0)
        {
            var split = keyHint.IndexOf(':');
            if (split > 0)
            {
                messageNode = JsonValue.Create(keyHint[..split]);
                if (!swipe.HasValue)
                    swipe = IntegerOrUndefined(JsonValue.Create(keyHint[(split + 1)..]), 0);
            }
            else messageNode = JsonValue.Create(keyHint);
        }
        if (messageNode is not null && JsToString(messageNode).Length > 0)
        {
            var key = JsToString(messageNode) + ":" + NumberTemplate(swipe ?? 0);
            return contexts.TryGetValue(key, out var found) ? found : null;
        }
        var turnNumber = IntegerOrUndefined(GetOpt(receipt, "turn").Value, 1)
            ?? IntegerOrUndefined(GetOpt(receipt, "turnNumber").Value, 1);
        if (turnNumber.HasValue)
            return primaryByTurn.TryGetValue(turnNumber.Value, out var primary) ? primary : null;
        return null;
    }

    public static JsonArray ProcessKnowledge(JsonNode? knowledge, Action<string>? addExcluded, string pov = "pc")
    {
        var changes = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        void AddChange(JsonObject? change)
        {
            if (change is null) return;
            var key = (Str(change["factId"]) ?? "") + "\u0000" + (Str(change["holderId"]) ?? "") + "\u0000" + (Str(change["via"]) ?? "");
            changes[key] = change;
        }
        void Handle(JsonObject entry, bool defaultAccessible, bool forceChange)
        {
            var access = ClassifyKnowledge(entry, defaultAccessible, pov);
            if (access is null) return;
            var accessible = access["accessible"]!.GetValue<bool>();
            if (accessible)
            {
                var visibility = NullishTrim((entry, "visibility"), (entry, "scope"), (entry, "pov")).ToLowerInvariant();
                var change = KnowledgeChangeFrom(entry, visibility is "public" or "*" ? "public" : pov);
                if (change is not null && KnowledgeHolderAllowed(Str(change["holderId"]), pov)
                    && (forceChange || entry.ContainsKey("factId") || entry.ContainsKey("id") || entry.ContainsKey("via")))
                    AddChange(change);
                else if (change is not null && !KnowledgeHolderAllowed(Str(change["holderId"]), pov))
                {
                    if (addExcluded is not null)
                        foreach (var secret in KnowledgeStrings(entry)) addExcluded(secret);
                }
            }
            else if (addExcluded is not null)
            {
                foreach (var secret in KnowledgeStrings(entry)) addExcluded(secret);
            }
        }
        if (knowledge is JsonArray karr)
        {
            foreach (var entryNode in karr)
                if (entryNode is JsonObject entry) Handle(entry, true, false);
        }
        else if (knowledge is JsonObject obj)
        {
            if (obj.ContainsKey("excluded") && obj["excluded"] is JsonArray excl)
                foreach (var value in excl)
                    if (IsNonEmptyStr(value)) addExcluded?.Invoke(Str(value)!.Trim());
            foreach (var listName in new[] { "entries", "facts", "items", "knowledge", "records" })
                if (obj.ContainsKey(listName) && obj[listName] is JsonArray list)
                    foreach (var entryNode in list)
                        if (entryNode is JsonObject entry) Handle(entry, true, false);
            foreach (var listName in new[] { "changes", "knowledgeChanges" })
                if (obj.ContainsKey(listName) && obj[listName] is JsonArray list)
                    foreach (var entryNode in list)
                        if (entryNode is JsonObject entry) Handle(entry, false, true);
            if (obj.ContainsKey("view") && obj["view"] is JsonObject view)
            {
                var nested = ProcessKnowledge(view, addExcluded, pov);
                foreach (var changeNode in nested)
                    if (changeNode is JsonObject change) AddChange(change);
            }
            if (obj.ContainsKey("byFact") && obj["byFact"] is JsonObject byFact)
                foreach (var pair in byFact)
                    if (pair.Value is JsonObject entry) Handle(entry, true, false);
        }
        var output = new JsonArray();
        foreach (var key in changes.Keys
            .OrderBy(k => Str(changes[k]["factId"]) ?? "", StringComparer.Ordinal)
            .ThenBy(k => Str(changes[k]["holderId"]) ?? "", StringComparer.Ordinal)
            .ThenBy(k => Str(changes[k]["via"]) ?? "", StringComparer.Ordinal))
            output.Add(Clone(changes[key]));
        return output;
    }

    public static List<string> KnowledgeStrings(JsonObject? entry)
    {
        var strings = new List<string>();
        if (entry is null) return strings;
        foreach (var field in new[] { "factId", "id", "secret", "text", "value", "content", "label", "name", "summary" })
        {
            var node = GetOpt(entry, field).Value;
            if (IsNonEmptyStr(node)) strings.Add(Str(node)!.Trim());
        }
        if (entry.ContainsKey("excluded") && entry["excluded"] is JsonArray excl)
            foreach (var value in excl)
                if (IsNonEmptyStr(value)) strings.Add(Str(value)!.Trim());
        return strings;
    }

    public static JsonObject? ClassifyKnowledge(JsonObject? entry, bool defaultAccessible = false, string pov = "pc")
    {
        if (entry is null) return null;
        var visibility = NullishTrim((entry, "visibility"), (entry, "scope"), (entry, "pov")).ToLowerInvariant();
        var holders = new List<string>();
        foreach (var scalarKey in new[] { "holderId", "holder", "owner" })
        {
            var node = GetOpt(entry, scalarKey).Value;
            if (node is JsonValue sv && sv.TryGetValue<string>(out var s)) holders.Add(s);
        }
        foreach (var arrKey in new[] { "holders", "known", "knownBy", "knownTo" })
        {
            if (!entry.ContainsKey(arrKey) || entry[arrKey] is not JsonArray arr) continue;
            foreach (var item in arr)
                if (item is JsonValue sv && sv.TryGetValue<string>(out var s)) holders.Add(s);
        }
        var secret = StrictTrue(GetOpt(entry, "secret").Value) || StrictTrue(GetOpt(entry, "hidden").Value)
            || StrictTrue(GetOpt(entry, "excluded").Value)
            || visibility is "secret" or "gm" or "hidden" or "private" or "gm-only";
        if (secret) return new JsonObject { ["accessible"] = false, ["secret"] = true };
        var viewerVisible = visibility == pov || visibility == "public" || visibility == "*"
            || (pov == "pc" && (visibility == "pc" || visibility == "player"));
        var viewerHolder = holders.Contains(pov) || holders.Contains("public") || holders.Contains("*")
            || (pov == "pc" && (holders.Contains("pc") || holders.Contains("party")));
        if (viewerVisible || viewerHolder)
            return new JsonObject { ["accessible"] = true, ["secret"] = false };
        if (defaultAccessible && holders.Count == 0 && visibility.Length == 0)
            return new JsonObject { ["accessible"] = true, ["secret"] = false };
        return new JsonObject { ["accessible"] = false, ["secret"] = false };
    }

    public static bool KnowledgeHolderAllowed(JsonNode? holder, string pov = "pc")
    {
        if (!IsNonEmptyStr(holder)) return true;
        var id = Str(holder)!.Trim();
        return id == pov || id == "public" || id == "*" || (pov == "pc" && (id == "pc" || id == "party"));
    }
    public static bool KnowledgeHolderAllowed(string? holder, string pov = "pc")
    {
        if (string.IsNullOrWhiteSpace(holder)) return true;
        var id = holder.Trim();
        return id == pov || id == "public" || id == "*" || (pov == "pc" && (id == "pc" || id == "party"));
    }

    public static JsonObject? KnowledgeChangeFrom(JsonObject? entry, string fallbackHolder = "pc")
    {
        if (entry is null) return null;
        var factId = NullishTrim((entry, "factId"), (entry, "id"));
        if (factId.Length == 0) return null;
        var holderRaw = NullishTrim((entry, "holderId"), (entry, "holder"));
        var holderId = holderRaw.Length > 0 ? holderRaw : fallbackHolder;
        var viaRaw = NullishTrim((entry, "via"), (entry, "source"), (entry, "viaKey"));
        var via = viaRaw.Length > 0 ? viaRaw : "view";
        return new JsonObject { ["factId"] = factId, ["holderId"] = holderId, ["via"] = via };
    }

    public static JsonArray ProcessThreads(JsonNode? threads, Action<string>? addExcluded)
    {
        var open = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<JsonNode?>();
        if (threads is JsonArray arr) items.AddRange(arr);
        else if (threads is JsonObject obj)
        {
            if (obj.ContainsKey("threads") && obj["threads"] is JsonArray ta) items.AddRange(ta);
            else if (obj.ContainsKey("entries") && obj["entries"] is JsonArray ea) items.AddRange(ea);
            else if (obj.ContainsKey("items") && obj["items"] is JsonArray ia) items.AddRange(ia);
            else if (IsNonEmptyStr(GetOpt(obj, "id").Value)) items.Add(obj);
        }
        var closedStatuses = new HashSet<string>(StringComparer.Ordinal)
        {
            "closed", "resolved", "done", "archived", "cancelled", "failed",
        };
        foreach (var node in items)
        {
            if (node is not JsonObject thread) continue;
            var nested = thread.ContainsKey("thread") && thread["thread"] is JsonObject tn ? tn : null;
            var id = NullishTrim((thread, "id"), (thread, "threadId"), (nested, "id"));
            var visibility = NullishTrim((thread, "visibility"), (nested, "visibility")).ToLowerInvariant();
            var revealed = visibility == "revealed" || StrictTrue(GetOpt(thread, "revealed").Value);
            var status = NullishTrim((thread, "status"), (thread, "state"), (nested, "status")).ToLowerInvariant();
            var openStatus = !StrictFalse(GetOpt(thread, "open").Value) && !closedStatuses.Contains(status);
            if (revealed && openStatus && id.Length > 0) open.Add(id);
            else if (visibility is "gm" or "secret" or "hidden"
                || StrictTrue(GetOpt(thread, "secret").Value) || StrictTrue(GetOpt(thread, "hidden").Value))
            {
                if (addExcluded is null) continue;
                foreach (var field in new[] { "id", "threadId", "title", "name", "summary" })
                {
                    var fieldNode = GetOpt(thread, field).Value;
                    if (IsNonEmptyStr(fieldNode)) addExcluded(Str(fieldNode)!.Trim());
                }
            }
        }
        var sorted = open.ToList();
        sorted.Sort(StringComparer.Ordinal);
        return new JsonArray(sorted.Select(s => (JsonNode?)s).ToArray());
    }

    public static Func<string, string?> ResolveCharacterResolver(JsonNode? snapshots, JsonNode? people)
    {
        var nameToIds = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void Add(string? name, string? id)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) return;
            var key = name.Trim().ToLowerInvariant();
            if (!nameToIds.TryGetValue(key, out var ids)) nameToIds[key] = ids = new HashSet<string>(StringComparer.Ordinal);
            ids.Add(id.Trim());
        }
        if (snapshots is JsonArray snapshotArr)
        {
            foreach (var snapshotNode in snapshotArr)
            {
                if (snapshotNode is not JsonObject snapshot) continue;
                if (!snapshot.ContainsKey("presentCharacters") || snapshot["presentCharacters"] is not JsonArray chars) continue;
                foreach (var charNode in chars)
                {
                    if (charNode is not JsonObject character) continue;
                    var cidNode = GetOpt(character, "characterId").Value;
                    Add(Str(GetOpt(character, "name").Value), Str(cidNode));
                }
            }
        }
        List<JsonNode?> peopleList;
        if (people is JsonArray pa) peopleList = pa.ToList();
        else if (people is JsonObject po)
        {
            if (po.ContainsKey("people") && po["people"] is JsonArray peopleArr) peopleList = peopleArr.ToList();
            else peopleList = po.Select(pair => pair.Value).ToList();
        }
        else peopleList = new();
        foreach (var personNode in peopleList)
        {
            if (personNode is not JsonObject person) continue;
            var nestedChar = person.ContainsKey("character") && person["character"] is JsonObject cn ? cn : null;
            var idNode = FirstNonNullNode((person, "characterId"), (person, "id"), (person, "npcId"), (nestedChar, "id"));
            Add(Str(GetOpt(person, "name").Value), Str(idNode));
        }
        return name =>
        {
            if (!IsNonEmptyStr(name is null ? null : JsonValue.Create(name))) return null;
            var key = name.Trim().ToLowerInvariant();
            if (!nameToIds.TryGetValue(key, out var ids) || ids.Count != 1) return null;
            return ids.First();
        };
    }

    public static JsonArray NormalizeRequiredFacts(JsonNode? input)
    {
        var map = new Dictionary<string, (string EventId, string Text)>(StringComparer.Ordinal);
        if (input is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is JsonValue sv && sv.TryGetValue<string>(out var textRaw))
                {
                    var text = textRaw.Trim();
                    if (text.Length > 0) map["\u0000" + text] = ("", text);
                }
                else if (item is JsonObject obj)
                {
                    var text = NullishTrim((obj, "text"), (obj, "fact"), (obj, "value"));
                    if (text.Length == 0) continue;
                    var eventNode = FirstNonNullNode((obj, "eventId"), (obj, "id"));
                    var eventId = eventNode is null ? "" : JsToString(eventNode);
                    map[eventId + "\u0000" + text] = (eventId, text);
                }
            }
        }
        var output = new JsonArray();
        foreach (var value in map.Values
            .OrderBy(v => v.EventId, StringComparer.Ordinal)
            .ThenBy(v => v.Text, StringComparer.Ordinal))
            output.Add(new JsonObject { ["eventId"] = value.EventId, ["text"] = value.Text });
        return output;
    }

    static JsonObject? UnwrapSnapshot(JsonNode? valueNode)
    {
        if (valueNode is not JsonObject value) return null;
        if (value.ContainsKey("snapshot") && value["snapshot"] is JsonObject snapshot
            && !value.ContainsKey("rulesetLive") && !value.ContainsKey("time")
            && !value.ContainsKey("location") && !value.ContainsKey("presentCharacters"))
            return snapshot;
        return value;
    }

    public static JsonObject? SanitizeSnapshot(JsonNode? raw, JsonObject? placeIds)
    {
        var source = UnwrapSnapshot(raw);
        if (source is null) return null;
        var output = new JsonObject();
        foreach (var field in new[] { "date", "time", "location", "weather", "temperature" })
        {
            var opt = GetOpt(source, field);
            if (!opt.Exists || opt.Value is null) continue;
            if (opt.Value is JsonValue sv && sv.TryGetValue<string>(out var s) && s == "") continue;
            var clean = SanitizePlain(opt.Value);
            if (clean.Exists) output[field] = Clone(clean.Value);
        }
        if (source.ContainsKey("presentCharacters") && source["presentCharacters"] is JsonArray presentArr)
        {
            var present = new JsonArray();
            foreach (var item in presentArr)
            {
                if (item is not JsonObject character) continue;
                var outChar = new JsonObject();
                var cidNode = FirstNonNullNode((character, "characterId"), (character, "id"));
                if (cidNode is not null && JsToString(cidNode).Length > 0) outChar["characterId"] = JsToString(cidNode);
                var nameNode = GetOpt(character, "name").Value;
                if (IsNonEmptyStr(nameNode)) outChar["name"] = Str(nameNode)!.Trim();
                if (character.ContainsKey("stats") && character["stats"] is JsonObject)
                {
                    var clean = SanitizePlain(character["stats"]);
                    if (clean.Exists) outChar["stats"] = Clone(clean.Value);
                }
                if (outChar.Count > 0) present.Add(outChar);
            }
            output["presentCharacters"] = present;
        }
        foreach (var field in new[] { "playerStats", "personaStats" })
        {
            if (source.ContainsKey(field) && source[field] is JsonObject)
            {
                var clean = SanitizePlain(source[field]);
                if (clean.Exists) output[field] = Clone(clean.Value);
            }
        }
        if (source.ContainsKey("rulesetLive") && source["rulesetLive"] is JsonObject liveObj)
        {
            var live = new JsonObject();
            foreach (var key in liveObj.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal))
            {
                if (liveObj[key] is not JsonObject valueObj) continue;
                var state = new JsonObject();
                foreach (var field in new[] { "pools", "tracks", "progress", "wounds", "conditions", "lowered", "raised", "abilities" })
                {
                    if (!valueObj.ContainsKey(field)) continue;
                    var clean = SanitizePlain(valueObj[field]);
                    if (clean.Exists) state[field] = Clone(clean.Value);
                }
                if (state.Count > 0) live[key] = state;
            }
            output["rulesetLive"] = live;
        }
        if (source.ContainsKey("rulesetClocks") && source["rulesetClocks"] is JsonArray clocksArr)
        {
            var clocks = new JsonArray();
            foreach (var clockNode in clocksArr)
            {
                if (clockNode is not JsonObject clock) continue;
                var nameNode = GetOpt(clock, "name").Value;
                if (!IsNonEmptyStr(nameNode)) continue;
                var size = IntegerOrUndefined(GetOpt(clock, "size").Value, 0);
                var filled = IntegerOrUndefined(GetOpt(clock, "filled").Value, 0);
                if (!size.HasValue || !filled.HasValue) continue;
                clocks.Add(new JsonObject
                {
                    ["name"] = Str(nameNode)!.Trim(),
                    ["size"] = NumNode(size.Value),
                    ["filled"] = NumNode(filled.Value),
                });
            }
            output["rulesetClocks"] = clocks;
        }
        var placeNode = GetOpt(source, "placeId").Value;
        if (IsNonEmptyStr(placeNode)) output["placeId"] = Str(placeNode)!.Trim();
        else if (IsNonEmptyStr(GetOpt(source, "location").Value) && placeIds is not null)
        {
            var location = Str(GetOpt(source, "location").Value)!.Trim();
            JsonNode? mapped = null;
            if (placeIds.ContainsKey(location) && placeIds[location] is not null) mapped = placeIds[location];
            else
            {
                var lowered = location.ToLowerInvariant();
                foreach (var pair in placeIds)
                {
                    if (pair.Key.Trim().ToLowerInvariant() == lowered)
                    {
                        mapped = pair.Value;
                        break;
                    }
                }
            }
            if (IsNonEmptyStr(mapped)) output["placeId"] = Str(mapped)!.Trim();
        }
        var stateRevision = IntegerOrUndefined(GetOpt(source, "stateRevision").Value, 0);
        if (stateRevision.HasValue) output["stateRevision"] = NumNode(stateRevision.Value);
        var clockMinutes = IntegerOrUndefined(GetOpt(source, "clockMinutes").Value, 0);
        if (clockMinutes.HasValue) output["clockMinutes"] = NumNode(clockMinutes.Value);
        return output;
    }

    public static Dictionary<string, JsonNode?> NormalizeMap(JsonNode? input)
    {
        var output = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        if (input is null) return output;
        if (input is JsonArray arr)
        {
            foreach (var itemNode in arr)
            {
                if (itemNode is not JsonObject item) continue;
                var itemSource = item.ContainsKey("source") && item["source"] is JsonObject isObj ? isObj : null;
                var messageNode = FirstNonNullNode((item, "messageId"), (item, "message"), (itemSource, "message"));
                var swipeNode = FirstNonNullNode((item, "swipeIndex"), (item, "swipe"), (itemSource, "swipe"));
                var swipe = IntegerOrUndefined(swipeNode, 0) ?? 0;
                if (messageNode is null) continue;
                var key = JsToString(messageNode) + ":" + NumberTemplate(swipe);
                output[key] = Clone(itemNode);
            }
            return output;
        }
        if (input is JsonObject obj)
            foreach (var pair in obj) output[pair.Key] = Clone(pair.Value);
        return output;
    }

    public static SceneSnapshotHit? FindSnapshotForTurn(
        JsonNode? turn, Dictionary<string, JsonNode?> snapMap, JsonNode? extraSources, JsonObject? placeIds)
    {
        var sources = new List<JsonObject>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddSource(JsonNode? source)
        {
            var normalized = NormalizeSource(source);
            if (normalized is null) return;
            var key = SourceKey(normalized);
            if (!seen.Add(key)) return;
            sources.Add(normalized);
        }
        var fromTurn = TurnSources(turn);
        for (var i = fromTurn.Count - 1; i >= 0; i--) AddSource(fromTurn[i]);
        if (extraSources is JsonArray extra)
            for (var i = extra.Count - 1; i >= 0; i--) AddSource(extra[i]);
        foreach (var source in sources)
        {
            var key = SourceKey(source);
            if (!snapMap.TryGetValue(key, out var raw) || raw is null) continue;
            var snapshot = SanitizeSnapshot(raw, placeIds);
            if (snapshot is null) continue;
            return new SceneSnapshotHit { Snapshot = snapshot, Source = source };
        }
        return null;
    }

    public static SceneF2View ResolveF2View(JsonObject? opts)
    {
        var f2 = opts is not null && opts.ContainsKey("f2") && opts["f2"] is JsonObject f2Obj ? f2Obj : new JsonObject();
        var buckets = new Dictionary<string, Dictionary<string, (string Id, string Name)>>(StringComparer.Ordinal);
        void AddPlaceMapping(JsonNode? nameNode, JsonNode? idNode)
        {
            if (!IsNonEmptyStr(nameNode) || !IsNonEmptyStr(idNode)) return;
            var name = Str(nameNode)!.Trim();
            var id = Str(idNode)!.Trim();
            var key = name.ToLowerInvariant();
            if (!buckets.TryGetValue(key, out var entries)) buckets[key] = entries = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
            entries[id] = (id, name);
        }
        void CollectPlaceMap(JsonNode? value)
        {
            if (value is JsonArray arr)
            {
                foreach (var item in arr)
                    if (item is JsonObject obj)
                        AddPlaceMapping(obj.ContainsKey("name") ? obj["name"] : null, obj.ContainsKey("id") ? obj["id"] : null);
                return;
            }
            if (value is JsonObject mapObj)
                foreach (var pair in mapObj)
                    if (IsNonEmptyStr(pair.Value)) AddPlaceMapping(pair.Key, pair.Value);
        }
        JsonNode? Child(JsonObject? obj, string key) => obj is not null && obj.ContainsKey(key) ? obj[key] : null;
        JsonNode? Path(JsonNode? obj, params string[] keys)
        {
            JsonNode? cur = obj;
            foreach (var k in keys)
            {
                if (cur is not JsonObject o || !o.ContainsKey(k)) return null;
                cur = o[k];
            }
            return cur;
        }
        var optsStory = Child(opts, "story") as JsonObject;
        var f2Story = Child(f2, "story") as JsonObject;
        var optsWorld = Child(opts, "world") as JsonObject;
        var f2World = Child(f2, "world") as JsonObject;
        var sources = new JsonNode?[]
        {
            Child(opts, "placeIds"),
            Child(f2, "placeIds"),
            Path(optsStory, "names", "places"),
            Path(f2Story, "names", "places"),
            Path(optsWorld, "world", "places"),
            Child(optsWorld, "places"),
            Path(f2World, "world", "places"),
            Child(f2World, "places"),
        };
        foreach (var source in sources) CollectPlaceMap(source);
        var placeIds = new JsonObject();
        foreach (var entries in buckets.Values)
        {
            if (entries.Count != 1) continue;
            var only = entries.Values.First();
            placeIds[only.Name] = only.Id;
        }
        if (opts is not null && opts.ContainsKey("placeIds") && opts["placeIds"] is JsonObject explicitPlaceIds)
            foreach (var pair in explicitPlaceIds)
                if (IsNonEmptyStr(JsonValue.Create(pair.Key)) && IsNonEmptyStr(pair.Value))
                    placeIds[pair.Key.Trim()] = Str(pair.Value)!.Trim();
        string? PlaceIdByName(string? name)
        {
            if (name is null || name.Trim().Length == 0) return null;
            var lower = name.Trim().ToLowerInvariant();
            if (buckets.TryGetValue(lower, out var entries) && entries.Count == 1) return entries.Values.First().Id;
            if (opts is not null && opts.ContainsKey("placeIds") && opts["placeIds"] is JsonObject explicitObj)
            {
                foreach (var pair in explicitObj)
                    if (IsNonEmptyStr(pair.Value) && pair.Key.Trim() == name.Trim())
                        return Str(pair.Value)!.Trim();
            }
            return null;
        }
        JsonObject? rawJournal = null;
        if (opts is not null && opts.ContainsKey("journal"))
        {
            var j = opts["journal"];
            if (j is JsonObject jo && jo.ContainsKey("journal") && jo["journal"] is not null) rawJournal = jo["journal"] as JsonObject;
            else rawJournal = j as JsonObject;
        }
        else if (f2.ContainsKey("journal"))
        {
            var j = f2["journal"];
            if (j is JsonObject jo && jo.ContainsKey("journal") && jo["journal"] is not null) rawJournal = jo["journal"] as JsonObject;
            else rawJournal = j as JsonObject;
        }
        JsonObject? journal = null;
        if (rawJournal is not null)
        {
            var where = new JsonArray();
            if (rawJournal.ContainsKey("where") && rawJournal["where"] is JsonArray whereArr)
                foreach (var item in whereArr)
                    if (IsNonEmptyStr(item)) { if (where.Count < 16) where.Add(Str(item)!.Trim()); }
            var story = new JsonArray();
            if (rawJournal.ContainsKey("story") && rawJournal["story"] is JsonArray storyArr)
                foreach (var item in storyArr)
                    if (item is JsonObject obj) { var clean = SanitizeJournalObjective(obj); if (clean is not null) story.Add(clean); }
            var clocks = new JsonArray();
            if (rawJournal.ContainsKey("clocks") && rawJournal["clocks"] is JsonArray clocksArr)
                foreach (var item in clocksArr)
                    if (item is JsonObject obj) { var clean = SanitizeJournalClock(obj); if (clean is not null) clocks.Add(clean); }
            var ending = rawJournal.ContainsKey("ending") && rawJournal["ending"] is JsonObject endingObj
                ? SanitizeJournalEnding(endingObj) : null;
            journal = new JsonObject
            {
                ["where"] = where,
                ["story"] = story,
                ["clocks"] = clocks,
                ["ending"] = ending,
            };
        }
        return new SceneF2View { PlaceIds = placeIds, Journal = journal, PlaceIdByName = PlaceIdByName };
    }

    static JsonObject? SanitizeJournalObjective(JsonObject item)
    {
        var flag = NullishTrim((item, "flag"), (item, "id"));
        if (flag.Length == 0) return null;
        var titleRaw = NullishTrim((item, "title"), (item, "name"));
        var title = titleRaw.Length > 0 ? titleRaw : flag;
        if (title.Length == 0) title = flag;
        var text = NullishTrim((item, "text"), (item, "description"));
        var done = StrictTrue(GetOpt(item, "done").Value);
        var progressOpt = GetOpt(item, "progress");
        JsonObject? progress = null;
        if (progressOpt.Value is JsonObject pgo && IsJsNumberInteger(GetOpt(pgo, "at").Value)
            && IsJsNumberInteger(GetOpt(pgo, "goal").Value) && Num(GetOpt(pgo, "goal").Value) is { } goal && goal > 0)
            progress = new JsonObject { ["at"] = Clone(pgo["at"]), ["goal"] = Clone(pgo["goal"]) };
        var output = new JsonObject { ["flag"] = flag, ["title"] = title };
        if (text.Length > 0) output["text"] = text;
        output["done"] = done;
        if (progress is not null) output["progress"] = progress;
        return output;
    }
    static JsonObject? SanitizeJournalClock(JsonObject item)
    {
        var flag = NullishTrim((item, "flag"), (item, "id"));
        if (flag.Length == 0) return null;
        var titleRaw = NullishTrim((item, "title"), (item, "name"));
        var title = titleRaw.Length > 0 ? titleRaw : flag;
        if (title.Length == 0) title = flag;
        var segments = IntegerOrUndefined(GetOpt(item, "segments").Value, 0);
        var filled = IntegerOrUndefined(GetOpt(item, "filled").Value, 0);
        if (!segments.HasValue || !filled.HasValue) return null;
        var text = Str(GetOpt(item, "text").Value)?.Trim() ?? "";
        var output = new JsonObject
        {
            ["flag"] = flag,
            ["title"] = title,
            ["segments"] = NumNode(segments.Value),
            ["filled"] = NumNode(Math.Min(segments.Value, filled.Value)),
            ["full"] = StrictTrue(GetOpt(item, "full").Value) || filled.Value >= segments.Value,
        };
        if (text.Length > 0) output["text"] = text;
        return output;
    }
    static JsonObject? SanitizeJournalEnding(JsonObject item)
    {
        var id = Str(GetOpt(item, "id").Value)?.Trim() ?? "";
        if (id.Length == 0) return null;
        var titleRaw = Str(GetOpt(item, "title").Value)?.Trim() ?? "";
        var title = titleRaw.Length > 0 ? titleRaw : id;
        if (title.Length == 0) title = id;
        var epilogue = Str(GetOpt(item, "epilogue").Value)?.Trim() ?? "";
        var output = new JsonObject { ["id"] = id, ["title"] = title };
        if (epilogue.Length > 0) output["epilogue"] = epilogue;
        return output;
    }

    public static JsonArray ReceiptEventList(JsonObject receipt, SceneLedgerContext ctx, string orderKey)
    {
        var events = new JsonArray();
        var sourceRef = receipt.ContainsKey("sourceRef") && receipt["sourceRef"] is JsonObject sr ? sr : null;
        var owner = GetNonEmptyStr(sourceRef, "owner") ?? GetNonEmptyStr(receipt, "owner") ?? "engine";
        var revision = IntegerOrUndefined(GetOpt(receipt, "stateRevision").Value, 0)
            ?? IntegerOrUndefined(sourceRef is not null ? GetOpt(sourceRef, "revision").Value : null, 0);
        var eventCtx = revision.HasValue ? ctx.WithRevision((long)revision.Value) : ctx;
        void CollectFrom(JsonNode? value)
        {
            if (eventCtx.AddExcluded is null) return;
            CollectSecretStrings(value, secret => { if (secret.Length <= 400) eventCtx.AddExcluded(secret); });
        }
        void AddFromData(JsonObject raw, string fallbackId)
        {
            var rawData = raw.ContainsKey("data") && raw["data"] is JsonObject rd ? rd : null;
            var kindNode = FirstNonNullNode((raw, "kind"), (raw, "type"), (rawData, "kind"));
            var kind = MapReceiptKind(kindNode is null ? null : Str(kindNode) ?? "", raw);
            if (kind is null) return;
            if (StrictFalse(GetOpt(raw, "accepted").Value) || StrictFalse(GetOpt(raw, "ok").Value)) return;
            var data = rawData ?? raw;
            Opt beforeOpt = raw.ContainsKey("before") ? GetOpt(raw, "before") : GetOpt(data, "before");
            Opt afterOpt;
            if (raw.ContainsKey("after")) afterOpt = GetOpt(raw, "after");
            else if (data.ContainsKey("after")) afterOpt = GetOpt(data, "after");
            else afterOpt = new Opt(false, null);
            if (!afterOpt.Exists && data.ContainsKey("now")) afterOpt = GetOpt(data, "now");
            JsonNode? outcomeNode = FirstNonNullNode((data, "outcome"), (raw, "outcome"), (data, "result"), (raw, "result"));
            if (outcomeNode is JsonValue ov && ov.TryGetValue<bool>(out var ob))
                outcomeNode = JsonValue.Create(ob ? "success" : "failure");
            if (kind == "check" && !afterOpt.Exists)
            {
                var checkAfter = new JsonObject();
                foreach (var field in new[] { "skill", "dc", "total", "outcome", "result", "rolls", "who", "usedRoll" })
                {
                    if (!data.ContainsKey(field)) continue;
                    var clean = SanitizePlain(data[field]);
                    if (clean.Exists) checkAfter[field] = Clone(clean.Value);
                }
                if (checkAfter.Count > 0) afterOpt = new Opt(true, checkAfter);
            }
            var minutes = NumberOrUndefined(FirstNonNullNode((data, "minutes"), (raw, "minutes")));
            JsonNode? cost = NormalizeCostNode(FirstNonNullNode((data, "cost"), (raw, "cost")));
            if (cost is null && minutes.HasValue && minutes.Value > 0)
                cost = new JsonObject { ["minutes"] = NumNode(minutes.Value) };
            var rawVisNode = FirstNonNullNode((data, "visibility"), (raw, "visibility"));
            var rawVis = Str(rawVisNode);
            string visibility;
            if (rawVis is not null)
            {
                var lower = rawVis.ToLowerInvariant();
                visibility = lower is "excluded" or "gm" or "secret" or "hidden" ? "excluded"
                    : lower == "pov" ? "pov" : "public";
            }
            else visibility = "public";
            var actorNode = FirstNonNullNode((raw, "actorId"), (data, "actorId"));
            var targetNode = FirstNonNullNode((raw, "targetIds"), (data, "targetIds"));
            string eventOwner = owner;
            if (raw.ContainsKey("sourceRef") && raw["sourceRef"] is JsonObject rawSr)
            {
                var srOwner = GetOpt(rawSr, "owner").Value;
                if (srOwner is not null) eventOwner = Str(srOwner) ?? "";
            }
            var spec = new JsonObject
            {
                ["id"] = fallbackId,
                ["kind"] = kind,
                ["owner"] = eventOwner,
            };
            if (actorNode is not null) spec["actorId"] = Clone(actorNode);
            if (targetNode is not null) spec["targetIds"] = Clone(targetNode);
            if (beforeOpt.Exists) spec["before"] = Clone(beforeOpt.Value);
            if (afterOpt.Exists) spec["after"] = Clone(afterOpt.Value);
            if (cost is not null) spec["cost"] = Clone(cost);
            if (outcomeNode is not null) spec["outcome"] = Clone(outcomeNode);
            spec["visibility"] = visibility;
            var ev = MakeEventCore(eventCtx, spec);
            if (visibility == "excluded")
            {
                if (beforeOpt.Exists) CollectFrom(beforeOpt.Value);
                if (afterOpt.Exists) CollectFrom(afterOpt.Value);
                if (outcomeNode is not null) CollectFrom(outcomeNode);
            }
            events.Add(ev);
        }

        if (receipt.ContainsKey("events") && receipt["events"] is JsonArray receiptEvents && receiptEvents.Count > 0)
        {
            for (var index = 0; index < receiptEvents.Count; index++)
            {
                if (receiptEvents[index] is not JsonObject evObj) continue;
                var rawId = FirstNonNullNode((evObj, "eventId"), (evObj, "id"));
                var key = rawId is null ? $"{orderKey}-{index}" : JsToString(rawId);
                var kindNode = GetOpt(evObj, "kind").Value;
                var kindForId = MapReceiptKind(kindNode is null ? null : Str(kindNode) ?? "", evObj) ?? "action";
                AddFromData(evObj, $"ev:{ctx.MessageId}:{ctx.SwipeIndex}:{kindForId}:{key}");
            }
            return events;
        }
        if (receipt.ContainsKey("event") && receipt["event"] is JsonObject singleEvent)
        {
            var kindNode = GetOpt(singleEvent, "kind").Value;
            var kindForId = MapReceiptKind(kindNode is null ? null : Str(kindNode) ?? "", singleEvent) ?? "action";
            var idNode = FirstNonNullNode((receipt, "receiptId"), (receipt, "requestId"));
            var idPart = idNode is null ? orderKey : JsToString(idNode);
            AddFromData(singleEvent, $"ev:{ctx.MessageId}:{ctx.SwipeIndex}:{kindForId}:{idPart}");
            return events;
        }
        var hasActionFields = receipt.ContainsKey("action") || receipt.ContainsKey("outcome") || receipt.ContainsKey("received")
            || receipt.ContainsKey("paid") || receipt.ContainsKey("price") || receipt.ContainsKey("kind");
        if (!hasActionFields) return events;
        var rawKindNode = FirstNonNullNode((receipt, "kind"), (receipt, "domain"));
        var rawKindText = rawKindNode is null ? "action" : (Str(rawKindNode) ?? "");
        var receiptKind = MapReceiptKind(rawKindText, receipt) ?? "action";
        var after = new JsonObject();
        foreach (var field in new[] { "action", "price", "outcome", "received", "paid", "item", "count", "skill", "dc", "total", "target" })
        {
            if (!receipt.ContainsKey(field)) continue;
            var clean = SanitizePlain(receipt[field]);
            if (clean.Exists) after[field] = Clone(clean.Value);
        }
        if (after.Count == 0) return events;
        JsonNode? outcomeVar;
        bool hasOutcome = false;
        if (receipt.ContainsKey("outcome"))
        {
            hasOutcome = true;
            outcomeVar = Clone(receipt["outcome"]);
            if (outcomeVar is JsonValue ov && ov.TryGetValue<bool>(out bool ob))
                outcomeVar = JsonValue.Create(ob ? "success" : "failure");
        }
        else if (receipt.ContainsKey("action"))
        {
            hasOutcome = true;
            outcomeVar = JsonValue.Create(JsToString(receipt["action"]));
        }
        else
        {
            hasOutcome = true;
            outcomeVar = JsonValue.Create("ok");
        }
        JsonNode? cost = NormalizeCostNode(GetOpt(receipt, "cost").Value);
        if (cost is null)
        {
            var paidNode = GetOpt(receipt, "paid").Value;
            if (paidNode is JsonObject || paidNode is JsonArray) cost = NormalizeCostNode(paidNode);
        }
        if (cost is null && IsNonEmptyStr(GetOpt(receipt, "price").Value))
        {
            var currency = ParseCurrencyArray(Str(GetOpt(receipt, "price").Value));
            if (currency is not null) cost = new JsonObject { ["currency"] = currency };
        }
        string receiptVisibility;
        var visNode = GetOpt(receipt, "visibility").Value;
        if (visNode is JsonValue vv && vv.TryGetValue<string>(out var visStr))
        {
            var lower = visStr.ToLowerInvariant();
            receiptVisibility = lower is "excluded" or "gm" or "secret" or "hidden" ? "excluded"
                : lower == "pov" ? "pov" : "public";
        }
        else receiptVisibility = "public";
        var receiptIdNode = FirstNonNullNode((receipt, "receiptId"), (receipt, "requestId"));
        var receiptIdPart = receiptIdNode is null ? orderKey : JsToString(receiptIdNode);
        var specOut = new JsonObject
        {
            ["id"] = $"ev:{ctx.MessageId}:{ctx.SwipeIndex}:{receiptKind}:{receiptIdPart}",
            ["kind"] = receiptKind,
            ["owner"] = owner,
        };
        if (receipt.ContainsKey("actorId")) specOut["actorId"] = Clone(receipt["actorId"]);
        if (receipt.ContainsKey("targetIds")) specOut["targetIds"] = Clone(receipt["targetIds"]);
        if (receipt.ContainsKey("before")) specOut["before"] = Clone(receipt["before"]);
        specOut["after"] = after;
        if (cost is not null) specOut["cost"] = Clone(cost);
        if (hasOutcome) specOut["outcome"] = Clone(outcomeVar);
        specOut["visibility"] = receiptVisibility;
        var evOut = MakeEventCore(eventCtx, specOut);
        if (receiptVisibility == "excluded")
        {
            if (receipt.ContainsKey("before")) CollectFrom(receipt["before"]);
            CollectFrom(after);
            if (hasOutcome) CollectFrom(outcomeVar);
        }
        events.Add(evOut);
        return events;
    }
}
