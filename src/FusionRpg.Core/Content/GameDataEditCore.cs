using System.Globalization;
using System.Text;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Content;

public sealed class GameDataEditOutcome
{
    public JsonObject? Patch { get; init; }
    public JsonArray? Issues { get; init; }
}

/// <summary>
/// State-editor data checks from snapshot <c>game-data-edit.service.ts</c> (W8 T8.5-5a):
/// sameGameDataValue, strict per-key checks (character cards, NPCs, journal,
/// player notes/world overview/story arc/plot twists/party arcs/session summaries)
/// and buildGameDataEditPatch. Ruleset sheet envelope parsing/remapping is a host/
/// W10 callback (changed sheet without ruleset refuses noRuleset; unchanged sheets
/// pass without ruleset); HUD widget save/storage routes stay host shell.
/// </summary>
public static class GameDataEditCore
{
    public const int MaxBytes = 256 * 1024;
    const int NameMax = 200;
    const int TextMax = 20000;
    const int ShortTextMax = 2000;
    const int ListMax = 200;
    const int PlayerNotesMax = 10000;
    static readonly HashSet<string> JournalEntryTypes = new(StringComparer.Ordinal)
    { "location", "npc", "combat", "quest", "item", "event", "note" };
    static readonly HashSet<string> QuestStatuses = new(StringComparer.Ordinal) { "active", "completed", "failed" };
    static readonly string[] SummaryTextFields = { "summary", "resumePoint", "partyDynamics", "partyState" };
    static readonly string[] SummaryListFields = { "keyDiscoveries", "characterMoments", "littleDetails", "npcUpdates" };

    sealed class Refusal : Exception
    {
        public JsonObject Issue { get; }
        public Refusal(JsonObject issue) : base(issue["reason"]?.ToString() ?? "") { Issue = issue; }
    }

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static JsonArray CloneArr(JsonArray arr) => (JsonArray)JsonNode.Parse(arr.ToJsonString())!;

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static bool IsRecord(JsonNode? node) => node is JsonObject;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }

    static bool Nullish(JsonNode? node) =>
        node is null || (node is JsonValue nv && nv.TryGetValue<double>(out var nd) && !double.IsFinite(nd));

    static bool DeepEqual(JsonNode? left, JsonNode? right)
    {
        var leftNull = Nullish(left);
        var rightNull = Nullish(right);
        if (leftNull || rightNull) return leftNull && rightNull;
        if (left is JsonObject lo && right is JsonObject ro)
        {
            if (lo.Count != ro.Count) return false;
            foreach (var pair in lo)
            {
                if (!ro.ContainsKey(pair.Key) || !DeepEqual(pair.Value, ro[pair.Key])) return false;
            }
            return true;
        }
        if (left is JsonArray la && right is JsonArray ra)
        {
            if (la.Count != ra.Count) return false;
            for (var i = 0; i < la.Count; i++)
                if (!DeepEqual(la[i], ra[i])) return false;
            return true;
        }
        if (left is JsonValue lv && right is JsonValue rv)
        {
            if (lv.TryGetValue<double>(out var ld) && rv.TryGetValue<double>(out var rd)) return ld == rd;
            if (lv.TryGetValue<int>(out var li) && rv.TryGetValue<int>(out var ri)) return li == ri;
            if (lv.TryGetValue<long>(out var ll) && rv.TryGetValue<long>(out var rl)) return ll == rl;
            if (lv.TryGetValue<bool>(out var lb) && rv.TryGetValue<bool>(out var rb)) return lb == rb;
            if (lv.TryGetValue<string>(out var ls) && rv.TryGetValue<string>(out var rs)) return ls == rs;
        }
        return JsJson.Stringify(left) == JsJson.Stringify(right);
    }

    public static bool SameGameDataValue(JsonNode? left, JsonNode? right) => DeepEqual(left, right);

    [DoesNotReturn]
    static JsonNode? Refuse(params (string Key, JsonValue? Value)[] pairs)
    {
        var issue = new JsonObject();
        foreach (var (key, value) in pairs) issue[key] = value is null ? null : JsonNode.Parse(value.ToJsonString());
        throw new Refusal(issue);
    }

    static JsonObject Record(JsonNode? value, string path)
    {
        if (value is not JsonObject obj) Refuse(new[] { ("reason", JsonValue.Create("shape")), ("path", JsonValue.Create(path)) });
        return (JsonObject)value!;
    }

    static JsonArray List(JsonNode? value, string path, int max = ListMax)
    {
        var arr = value as JsonArray;
        if (arr is null) { Refuse(new[] { ("reason", JsonValue.Create("shape")), ("path", JsonValue.Create(path)) }); arr = new JsonArray(); }
        if (arr.Count > max) Refuse(new[] { ("reason", JsonValue.Create("tooLong")), ("path", JsonValue.Create(path)), ("max", JsonValue.Create(max)) });
        return arr;
    }

    static string Text(JsonNode? value, string path, int max = TextMax)
    {
        var text = Str(value);
        if (text is null) Refuse(new[] { ("reason", JsonValue.Create("shape")), ("path", JsonValue.Create(path)) });
        if (text!.Length > max) Refuse(new[] { ("reason", JsonValue.Create("tooLong")), ("path", JsonValue.Create(path)), ("max", JsonValue.Create(max)) });
        return text;
    }

    static string? OptionalText(bool present, JsonNode? value, string path, int max = TextMax) =>
        !present ? null : Text(value, path, max);

    static JsonArray TextList(JsonNode? value, string path, int itemMax = ShortTextMax)
    {
        var list = List(value, path);
        var output = new JsonArray();
        for (var i = 0; i < list.Count; i++)
            output.Add(Text(list[i], $"{path}.{i}", itemMax));
        return output;
    }

    static string Name(JsonNode? value, string path)
    {
        var named = Text(value, path, NameMax);
        if (named.Trim().Length == 0) Refuse(new[] { ("reason", JsonValue.Create("shape")), ("path", JsonValue.Create(path)) });
        return named;
    }

    static string LookupName(string? value) => value is null ? "" : InventoryCore.NormalizeCharacterLookupName(value);
    static string LookupName(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? LookupName(s) : "";

    static void RequireSameNames(List<string> next, List<string> current, string path)
    {
        var left = next.Select(LookupName).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var right = current.Select(LookupName).OrderBy(x => x, StringComparer.Ordinal).ToList();
        if (left.SequenceEqual(right)) return;
        if (left.Count != right.Count)
            Refuse(new[] { ("reason", JsonValue.Create("partyChanged")), ("path", JsonValue.Create(path)) });
        var renamed = next.FirstOrDefault(item => !right.Contains(LookupName(item)));
        var pairs = new List<(string, JsonValue?)> { ("reason", JsonValue.Create("rename")), ("path", JsonValue.Create(path)) };
        if (!string.IsNullOrEmpty(renamed)) pairs.Add(("name", JsonValue.Create(renamed)));
        Refuse(pairs.ToArray());
    }

    static List<JsonObject> CurrentList(JsonNode? value) =>
        value is JsonArray arr ? arr.OfType<JsonObject>().ToList() : new List<JsonObject>();

    static string JsStringValue(JsonNode? value)
    {
        if (value is null) return "null";
        if (value is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsJson.NumberToString(d);
            if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
        }
        return "[object Object]";
    }

    static List<string> NormalizePartyLookupName(string value)
    {
        var sb = new StringBuilder();
        var prevSep = false;
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9') { sb.Append(ch); prevSep = false; }
            else if (!prevSep && sb.Length > 0) { sb.Append(' '); prevSep = true; }
        }
        return sb.ToString().Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    static string EncodeUriComponent(string value)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            var ch = (char)b;
            if (ch >= 'A' && ch <= 'Z' || ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9'
                || "-_.!~*'()".Contains(ch)) sb.Append(ch);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static string BuildPartyNpcId(string name)
    {
        var slug = string.Join("-", NormalizePartyLookupName(name));
        var encoded = EncodeUriComponent(name.Trim().ToLowerInvariant()).Replace("%", "");
        var sb = new StringBuilder();
        var sep = false;
        foreach (var ch in encoded)
        {
            if (ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9') { sb.Append(ch); sep = false; }
            else if (!sep && sb.Length > 0) { sb.Append('-'); sep = true; }
        }
        var encodedSlug = sb.ToString().Trim('-');
        return "npc:" + (!string.IsNullOrEmpty(slug) ? slug : !string.IsNullOrEmpty(encodedSlug) ? encodedSlug : "unknown");
    }

    static readonly Dictionary<string, string> Checks = new(StringComparer.Ordinal)
    {
        ["gameCharacterCards"] = "cards", ["gameNpcs"] = "npcs", ["gameJournal"] = "journal",
        ["gamePlayerNotes"] = "notes", ["gameWorldOverview"] = "overview", ["gameStoryArc"] = "storyArc",
        ["gamePlotTwists"] = "plotTwists", ["gamePartyArcs"] = "partyArcs", ["gamePreviousSessionSummaries"] = "sessionSummaries",
    };

    static JsonNode? CheckCards(JsonNode? value, JsonNode? current, Func<JsonObject, JsonNode?>? readSheet)
    {
        var cards = new List<JsonObject>();
        var rawCards = List(value, "");
        for (var i = 0; i < rawCards.Count; i++) cards.Add(CloneObj(Record(rawCards[i], i.ToString(CultureInfo.InvariantCulture))));
        var names = cards.Select((card, index) => Name(card.ContainsKey("name") ? card["name"] : null, $"{index}.name")).ToList();
        var before = CurrentList(current);
        RequireSameNames(names, before.Select(card => JsStringValue(card.ContainsKey("name") ? card["name"] : null)).ToList(), "");
        var output = new JsonArray();
        for (var index = 0; index < cards.Count; index++)
        {
            var card = cards[index];
            foreach (var field in new[] { "shortDescription", "class" })
                OptionalText(card.ContainsKey(field), card.ContainsKey(field) ? card[field] : null, $"{index}.{field}");
            foreach (var field in new[] { "abilities", "strengths", "weaknesses" })
                if (card.ContainsKey(field)) TextList(card[field], $"{index}.{field}");
            if (card.ContainsKey("extra"))
            {
                var extra = Record(card["extra"], $"{index}.extra");
                foreach (var pair in extra) Text(pair.Value, $"{index}.extra.{pair.Key}");
            }
            var name = names[index];
            var wasEntry = before.FirstOrDefault(item => LookupName(item.ContainsKey("name") ? item["name"] : null) == LookupName(name));
            var was = wasEntry is not null && wasEntry.ContainsKey("rulesetSheet") ? wasEntry["rulesetSheet"] : null;
            var sheetPresent = card.ContainsKey("rulesetSheet") && card["rulesetSheet"] is not null;
            if (!sheetPresent)
            {
                if (was is not null)
                    Refuse(new[] { ("reason", JsonValue.Create("sheetRemoved")), ("path", JsonValue.Create($"{index}.rulesetSheet")), ("name", JsonValue.Create(name)) });
                output.Add(card);
                continue;
            }
            if (SameGameDataValue(card["rulesetSheet"], was)) { output.Add(card); continue; }
            if (readSheet is null)
                Refuse(new[] { ("reason", JsonValue.Create("noRuleset")), ("path", JsonValue.Create($"{index}.rulesetSheet")), ("name", JsonValue.Create(name)) });
            var envelope = readSheet!(card["rulesetSheet"]!.AsObject());
            if (envelope is null)
                Refuse(new[] { ("reason", JsonValue.Create("sheet")), ("path", JsonValue.Create($"{index}.rulesetSheet")), ("name", JsonValue.Create(name)) });
            var updated = CloneObj(card);
            updated["rulesetSheet"] = Clone(envelope);
            output.Add(updated);
        }
        return output;
    }

    static JsonNode? CheckNpcs(JsonNode? value, JsonNode? current, JsonArray partyIds)
    {
        var before = CurrentList(current);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var raw = List(value, "", 1000);
        var output = new JsonArray();
        for (var index = 0; index < raw.Count; index++)
        {
            var npc = CloneObj(Record(raw[index], index.ToString(CultureInfo.InvariantCulture)));
            var id = Text(npc.ContainsKey("id") ? npc["id"] : null, $"{index}.id", NameMax);
            if (id.Trim().Length == 0) Refuse(new[] { ("reason", JsonValue.Create("shape")), ("path", JsonValue.Create($"{index}.id")) });
            if (!seen.Add(id)) Refuse(new[] { ("reason", JsonValue.Create("duplicateId")), ("path", JsonValue.Create($"{index}.id")) });
            var npcName = Name(npc.ContainsKey("name") ? npc["name"] : null, $"{index}.name");
            var sameId = before.FirstOrDefault(was => Str(was["id"]) == id);
            if (sameId is not null && LookupName(sameId["name"]) != LookupName(npcName))
                Refuse(new[] { ("reason", JsonValue.Create("rename")), ("path", JsonValue.Create($"{index}.name")), ("name", JsonValue.Create(Str(sameId["name"]) ?? npcName)) });
            if (sameId is null && before.Any(was => LookupName(was["name"]) == LookupName(npcName)))
                Refuse(new[] { ("reason", JsonValue.Create("idChanged")), ("path", JsonValue.Create($"{index}.id")), ("name", JsonValue.Create(npcName)) });
            foreach (var field in new[] { "emoji", "description", "location" })
            {
                var text = OptionalText(npc.ContainsKey(field), npc.ContainsKey(field) ? npc[field] : null, $"{index}.{field}");
                npc[field] = text ?? "";
            }
            npc["notes"] = !npc.ContainsKey("notes") ? new JsonArray() : TextList(npc["notes"], $"{index}.notes");
            var reputationNode = npc.ContainsKey("reputation") && npc["reputation"] is not null ? npc["reputation"] : JsonValue.Create(0);
            var reputation = Num(reputationNode);
            if (reputation is null || !double.IsFinite(reputation.Value))
                Refuse(new[] { ("reason", JsonValue.Create("shape")), ("path", JsonValue.Create($"{index}.reputation")) });
            npc["reputation"] = JsRound(Math.Min(100, Math.Max(-100, reputation.Value)));
            output.Add(npc);
        }
        var gone = before.FirstOrDefault(was =>
            !seen.Contains(JsStringValue(was["id"]))
            && partyIds.Any(pid => Str(pid) == BuildPartyNpcId(JsStringValue(was.ContainsKey("name") ? was["name"] : null))));
        if (gone is not null)
            Refuse(new[] { ("reason", JsonValue.Create("partyChanged")), ("path", JsonValue.Create("")), ("name", JsonValue.Create(JsStringValue(gone.ContainsKey("name") ? gone["name"] : null))) });
        return output;
    }

    static double JsRound(double value) => Math.Floor(value + 0.5);

    static JsonNode? CheckJournal(JsonNode? value)
    {
        var journal = CloneObj(Record(value, ""));
        var entriesInput = journal.ContainsKey("entries") && journal["entries"] is not null ? journal["entries"] : new JsonArray();
        var entries = List(entriesInput, "entries", 5000);
        var entriesOut = new JsonArray();
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = CloneObj(Record(entries[index], $"entries.{index}"));
            var type = Str(entry.ContainsKey("type") ? entry["type"] : null);
            if (type is null || !JournalEntryTypes.Contains(type))
                Refuse(new[] { ("reason", JsonValue.Create("shape")), ("path", JsonValue.Create($"entries.{index}.type")) });
            Text(entry.ContainsKey("title") ? entry["title"] : null, $"entries.{index}.title", ShortTextMax);
            Text(entry.ContainsKey("content") ? entry["content"] : null, $"entries.{index}.content");
            entriesOut.Add(entry);
        }
        journal["entries"] = entriesOut;

        var questsInput = journal.ContainsKey("quests") && journal["quests"] is not null ? journal["quests"] : new JsonArray();
        var quests = List(questsInput, "quests", 1000);
        var questsOut = new JsonArray();
        for (var index = 0; index < quests.Count; index++)
        {
            var quest = CloneObj(Record(quests[index], $"quests.{index}"));
            Text(quest.ContainsKey("id") ? quest["id"] : null, $"quests.{index}.id", NameMax);
            Name(quest.ContainsKey("name") ? quest["name"] : null, $"quests.{index}.name");
            var status = Str(quest.ContainsKey("status") ? quest["status"] : null);
            if (status is null || !QuestStatuses.Contains(status))
                Refuse(new[] { ("reason", JsonValue.Create("shape")), ("path", JsonValue.Create($"quests.{index}.status")) });
            Text(quest.ContainsKey("description") && quest["description"] is not null ? quest["description"] : JsonValue.Create(""), $"quests.{index}.description");
            if (quest.ContainsKey("objectives") && quest["objectives"] is not null)
                TextList(quest["objectives"], $"quests.{index}.objectives");
            questsOut.Add(quest);
        }
        journal["quests"] = questsOut;

        journal["locations"] = TextList(journal.ContainsKey("locations") && journal["locations"] is not null ? journal["locations"] : new JsonArray(), "locations");

        var npcLogInput = journal.ContainsKey("npcLog") && journal["npcLog"] is not null ? journal["npcLog"] : new JsonArray();
        var npcLog = List(npcLogInput, "npcLog", 1000);
        var npcLogOut = new JsonArray();
        for (var index = 0; index < npcLog.Count; index++)
        {
            var line = CloneObj(Record(npcLog[index], $"npcLog.{index}"));
            Text(line.ContainsKey("npcName") ? line["npcName"] : null, $"npcLog.{index}.npcName", NameMax);
            TextList(line.ContainsKey("interactions") && line["interactions"] is not null ? line["interactions"] : new JsonArray(), $"npcLog.{index}.interactions");
            npcLogOut.Add(line);
        }
        journal["npcLog"] = npcLogOut;

        var invLogInput = journal.ContainsKey("inventoryLog") && journal["inventoryLog"] is not null ? journal["inventoryLog"] : new JsonArray();
        var invLog = List(invLogInput, "inventoryLog", 5000);
        var invLogOut = new JsonArray();
        for (var index = 0; index < invLog.Count; index++)
            invLogOut.Add(CloneObj(Record(invLog[index], $"inventoryLog.{index}")));
        journal["inventoryLog"] = invLogOut;
        return journal;
    }

    static JsonNode? CheckPartyArcs(JsonNode? value, JsonNode? current)
    {
        var raw = List(value, "");
        var arcs = new List<JsonObject>();
        for (var i = 0; i < raw.Count; i++) arcs.Add(CloneObj(Record(raw[i], i.ToString(CultureInfo.InvariantCulture))));
        var names = arcs.Select((arc, index) => Name(arc.ContainsKey("name") ? arc["name"] : null, $"{index}.name")).ToList();
        RequireSameNames(names, CurrentList(current).Select(arc => JsStringValue(arc.ContainsKey("name") ? arc["name"] : null)).ToList(), "");
        var output = new JsonArray();
        for (var index = 0; index < arcs.Count; index++)
        {
            var arc = arcs[index];
            Text(arc.ContainsKey("arc") ? arc["arc"] : null, $"{index}.arc", ShortTextMax);
            Text(arc.ContainsKey("goal") && arc["goal"] is not null ? arc["goal"] : JsonValue.Create(""), $"{index}.goal", ShortTextMax);
            OptionalText(arc.ContainsKey("resolution"), arc.ContainsKey("resolution") ? arc["resolution"] : null, $"{index}.resolution", ShortTextMax);
            if (arc.ContainsKey("completed") && arc["completed"] is not null && (arc["completed"] is not JsonValue cv || !cv.TryGetValue<bool>(out _)))
                Refuse(new[] { ("reason", JsonValue.Create("shape")), ("path", JsonValue.Create($"{index}.completed")) });
            output.Add(arc);
        }
        return output;
    }

    static JsonNode? CheckSessionSummaries(JsonNode? value, JsonNode? current)
    {
        var before = CurrentList(current);
        var raw = List(value, "", 1000);
        if (raw.Count != before.Count)
            Refuse(new[] { ("reason", JsonValue.Create("sessionsChanged")), ("path", JsonValue.Create("")) });
        var words = SummaryTextFields.Concat(SummaryListFields).Append("nextSessionRequest").ToHashSet(StringComparer.Ordinal);
        var output = new JsonArray();
        for (var index = 0; index < raw.Count; index++)
        {
            var summary = CloneObj(Record(raw[index], index.ToString(CultureInfo.InvariantCulture)));
            var was = before[index];
            JsonObject Rest(JsonObject entry)
            {
                var copy = new JsonObject();
                foreach (var pair in entry)
                    if (!words.Contains(pair.Key)) copy[pair.Key] = Clone(pair.Value);
                return copy;
            }
            if (!SameGameDataValue(Rest(summary), Rest(was)))
                Refuse(new[] { ("reason", JsonValue.Create("sessionsChanged")), ("path", JsonValue.Create(index.ToString(CultureInfo.InvariantCulture))) });
            foreach (var field in SummaryTextFields)
                Text(summary.ContainsKey(field) && summary[field] is not null ? summary[field] : JsonValue.Create(""), $"{index}.{field}");
            if (JsStringValue(summary.ContainsKey("summary") && summary["summary"] is not null ? summary["summary"] : JsonValue.Create("")).Trim().Length == 0)
                Refuse(new[] { ("reason", JsonValue.Create("emptySummary")), ("path", JsonValue.Create($"{index}.summary")) });
            foreach (var field in SummaryListFields)
                TextList(summary.ContainsKey(field) && summary[field] is not null ? summary[field] : new JsonArray(), $"{index}.{field}");
            if (summary.ContainsKey("nextSessionRequest") && summary["nextSessionRequest"] is not null)
                Text(summary["nextSessionRequest"], $"{index}.nextSessionRequest");
            output.Add(summary);
        }
        return output;
    }

    public static GameDataEditOutcome BuildGameDataEditPatch(
        JsonObject fresh, JsonArray edits, JsonObject? ruleset = null, Func<JsonObject, JsonNode?>? readSheet = null)
    {
        var stale = new JsonArray();
        var staleAny = false;
        foreach (var node in edits)
        {
            if (node is not JsonObject edit) continue;
            var key = Str(edit["key"]) ?? "";
            var expected = edit.ContainsKey("expected") ? edit["expected"] : null;
            var freshValue = fresh.ContainsKey(key) ? fresh[key] : null;
            if (!SameGameDataValue(expected, freshValue))
            {
                stale.Add(new JsonObject { ["key"] = key, ["reason"] = "stale" });
                staleAny = true;
            }
        }
        if (staleAny) return new GameDataEditOutcome { Issues = stale };
        var patch = new JsonObject();
        var issues = new JsonArray();
        JsonArray partyIds = fresh.ContainsKey("gamePartyCharacterIds") && fresh["gamePartyCharacterIds"] is JsonArray pia
            ? (JsonArray)pia : new JsonArray();
        foreach (var node in edits)
        {
            if (node is not JsonObject edit) continue;
            var key = Str(edit["key"]) ?? "";
            try
            {
                var value = edit.ContainsKey("value") && edit["value"] is not null ? edit["value"] : null;
                var json = JsJson.Stringify(value);
                if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
                    Refuse(new[] { ("reason", JsonValue.Create("tooLarge")), ("max", JsonValue.Create(MaxBytes)) });
                var current = fresh.ContainsKey(key) ? fresh[key] : null;
                var kind = Checks.GetValueOrDefault(key);
                JsonNode? result = kind switch
                {
                    "cards" => CheckCards(value, current, readSheet),
                    "npcs" => CheckNpcs(value, current, partyIds),
                    "journal" => CheckJournal(value),
                    "notes" => Text(value, "", PlayerNotesMax),
                    "overview" => Text(value, ""),
                    "storyArc" => value is null ? null : Text(value, ""),
                    "plotTwists" => TextList(value, "", ShortTextMax),
                    "partyArcs" => CheckPartyArcs(value, current),
                    "sessionSummaries" => CheckSessionSummaries(value, current),
                    _ => throw new InvalidOperationException("Unknown editable key"),
                };
                patch[key] = result;
            }
            catch (Refusal refusal)
            {
                var issue = new JsonObject { ["key"] = key };
                foreach (var pair in refusal.Issue) issue[pair.Key] = Clone(pair.Value);
                issues.Add(issue);
            }
        }
        return issues.Count > 0
            ? new GameDataEditOutcome { Issues = issues }
            : new GameDataEditOutcome { Patch = patch };
    }
}
