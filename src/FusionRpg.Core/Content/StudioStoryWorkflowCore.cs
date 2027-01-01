using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2s pure chapters/candidates/native-scene helpers: material selection
/// and adaptation summary, N3 candidate view/draftAdaptation, row extra/public
/// visibility, quoted body, native range and source revision matching. Host fs,
/// writer/LLM, HTTP/native-source and dynamic snapshot imports stay Studio shell.
/// </summary>
public static partial class SceneLedgerCore
{
    static bool StrictOptEquals(Opt a, Opt b)
    {
        if (!a.Exists && !b.Exists) return true;
        if (a.Exists != b.Exists) return false;
        return StrictNodeEqual(a.Value, b.Value);
    }

    public static JsonArray ChapterMaterial(JsonObject? srcNode, JsonObject? storeNode, JsonNode? refsNode)
    {
        var src = srcNode ?? new JsonObject();
        var store = storeNode ?? new JsonObject();
        if (refsNode is not JsonArray refs || refs.Count == 0)
            throw new SceneLedgerValidationException("Chọn các cảnh cho chương.");
        var output = new JsonArray();
        double previous = 0;
        foreach (var refNode in refs)
        {
            var reference = refNode as JsonObject ?? new JsonObject();
            var idNode = GetOpt(reference, "id").Value;
            JsonObject? row = null;
            if (idNode is not null && store.ContainsKey(JsToString(idNode)) && store[JsToString(idNode)] is JsonObject ro)
                row = ro;
            var hidden = row is null || Truthy(GetOpt(row, "hidden").Value);
            var revEqual = row is not null && StrictOptEquals(GetOpt(row, "revision"), GetOpt(reference, "revision"));
            var sessionEqual = row is not null && StrictOptEquals(GetOpt(row, "session"), GetOpt(src, "session"));
            var branchEqual = row is not null && StrictOptEquals(GetOpt(row, "branch"), GetOpt(src, "branch"));
            if (row is null || hidden || !revEqual || !sessionEqual || !branchEqual)
                throw new SceneLedgerValidationException("Nguồn đã đổi hoặc không thuộc nhánh này.");
            var fromNum = NumberOrUndefined(GetOpt(row, "from").Value);
            if (!fromNum.HasValue || !(fromNum.Value > previous))
                throw new SceneLedgerValidationException("Chọn các cảnh theo thời gian, không chồng lượt.");
            var toOpt = GetOpt(row, "to");
            previous = NumberOrUndefined(toOpt.Value) ?? double.NaN;
            var beats = new JsonArray();
            if (row.ContainsKey("blocks") && row["blocks"] is JsonArray blocks)
            {
                foreach (var blockNode in blocks)
                {
                    var block = blockNode as JsonObject ?? new JsonObject();
                    var keyNode = GetOpt(block, "key").Value;
                    var keyText = keyNode is null ? "" : JsToString(keyNode);
                    var beat = new JsonObject();
                    if (block.ContainsKey("turn")) beat["turn"] = Clone(block["turn"]);
                    if (block.ContainsKey("key")) beat["key"] = Clone(block["key"]);
                    if (block.ContainsKey("text")) beat["text"] = Clone(block["text"]);
                    var speakerNode = GetOpt(block, "speaker").Value;
                    if (Truthy(speakerNode)) beat["name"] = Clone(speakerNode);
                    var summaryNode = GetOpt(reference, "summary").Value;
                    string? summaryStr = summaryNode is JsonValue sv && sv.TryGetValue<string>(out var ss) ? ss : null;
                    var mode = summaryStr is not null && summaryStr.Contains(keyText, StringComparison.Ordinal) ? "summary" : "full";
                    beat["mode"] = mode;
                    beat["speaker"] = keyText.EndsWith(".0", StringComparison.Ordinal) ? "player" : "world";
                    beats.Add(beat);
                }
            }
            var source = new JsonObject
            {
                ["id"] = Clone(GetOpt(reference, "id").Value),
                ["revision"] = Clone(GetOpt(reference, "revision").Value),
                ["from"] = Clone(GetOpt(row, "from").Value),
                ["to"] = Clone(GetOpt(row, "to").Value),
                ["beats"] = beats,
            };
            output.Add(source);
        }
        return output;
    }

    public static JsonObject ChapterAdaptationSummary(JsonNode? issuesNode, JsonNode? ledgerDigestsNode)
    {
        var list = issuesNode as JsonArray ?? new JsonArray();
        int errorCount = 0, warningCount = 0;
        foreach (var issue in list)
        {
            var severity = issue is JsonObject obj ? Str(GetOpt(obj, "severity").Value) : null;
            if (severity == "error") errorCount++;
            else warningCount++;
        }
        var digests = ledgerDigestsNode as JsonArray ?? new JsonArray();
        JsonNode? ledgerDigest = null;
        if (digests.Count == 1) ledgerDigest = Clone(digests[0]);
        else if (digests.Count > 1) ledgerDigest = StudioOriginCore.Digest(digests);
        var checkedObj = new JsonObject
        {
            ["ledgerDigest"] = ledgerDigest,
            ["issueCount"] = list.Count,
            ["issues"] = Clone(list),
            ["severityCounts"] = new JsonObject { ["error"] = errorCount, ["warning"] = warningCount },
        };
        return new JsonObject { ["checked"] = checkedObj };
    }

    public static bool N3EnabledFor(JsonNode? srcNode)
    {
        var wrapper = new JsonObject();
        if (srcNode is JsonObject src && src.ContainsKey("extensions") && src["extensions"] is not null)
            wrapper["extensions"] = Clone(src["extensions"]);
        else wrapper["extensions"] = new JsonObject();
        return N3FlagEnabled(wrapper);
    }

    static string JsJoinText(JsonObject block)
    {
        if (block.ContainsKey("text"))
        {
            var node = block["text"];
            if (node is null) return "";
            if (node is JsonValue sv && sv.TryGetValue<string>(out var s)) return s;
            if (node is JsonValue bv && bv.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (node is JsonValue) return JsJson.Stringify(node);
            if (node is JsonArray arr) return string.Join(",", arr.Select(item => item is null ? "" : JsToString(item)));
            return "[object Object]";
        }
        return "";
    }

    public static JsonObject DraftAdaptation(JsonNode? draftNode, JsonNode? srcNode)
    {
        var draft = draftNode as JsonObject;
        var ledgerNode = draft is not null && draft.ContainsKey("ledger") ? draft["ledger"] : null;
        if (ledgerNode is null || !Truthy(ledgerNode))
            return new JsonObject
            {
                ["issues"] = new JsonArray(),
                ["adaptation"] = null,
                ["writerInput"] = null,
                ["snapshot"] = new JsonObject { ["present"] = false },
            };
        var ledger = ledgerNode as JsonObject ?? new JsonObject();
        var cfg = N3Config(srcNode);
        var blocks = draft!.ContainsKey("blocks") && draft["blocks"] is JsonArray ba ? ba : new JsonArray();
        var beats = new JsonArray();
        var proseParts = new List<string>();
        foreach (var blockNode in blocks)
        {
            var block = blockNode as JsonObject ?? new JsonObject();
            var beat = new JsonObject();
            var originalOpt = GetOpt(block, "original");
            if (originalOpt.Value is JsonValue ov && ov.TryGetValue<string>(out var os))
                beat["text"] = os;
            else if (block.ContainsKey("text"))
                beat["text"] = Clone(block["text"]);
            if (block.ContainsKey("turn")) beat["turn"] = Clone(block["turn"]);
            var speakerNode = GetOpt(block, "speaker").Value;
            if (Truthy(speakerNode)) beat["speaker"] = Clone(speakerNode);
            beats.Add(beat);
            proseParts.Add(JsJoinText(block));
        }
        var prose = string.Join("\n\n", proseParts);
        var source = new JsonObject { ["beats"] = beats };
        var options = new JsonObject { ["checkRequiredFacts"] = Clone(cfg["checkRequiredFacts"]) };
        var issues = CheckAdaptation(JsonValue.Create(prose), ledger, source, options);
        int errorCount = 0, warningCount = 0;
        foreach (var issueNode in issues)
        {
            var severity = issueNode is JsonObject io ? Str(GetOpt(io, "severity").Value) : null;
            if (severity == "error") errorCount++;
            else warningCount++;
        }
        var writer = RenderAdaptationInput(ledger, new JsonObject { ["maxChars"] = Clone(cfg["maxChars"]) });
        JsonNode? ledgerDigest;
        var draftDigest = GetOpt(draft, "ledgerDigest");
        if (draftDigest.Exists && draftDigest.Value is not null)
            ledgerDigest = Clone(draftDigest.Value);
        else if (ledger.ContainsKey("digest") && ledger["digest"] is JsonValue dv && dv.TryGetValue<string>(out var ds))
            ledgerDigest = ds;
        else ledgerDigest = null;
        var snapshotKinds = new HashSet<string>(StringComparer.Ordinal) { "time", "move", "ruleset", "body" };
        var eventsHaveSnapshot = false;
        if (ledger.ContainsKey("events") && ledger["events"] is JsonArray events)
            foreach (var ev in events)
            {
                if (ev is JsonObject eo && snapshotKinds.Contains(Str(GetOpt(eo, "kind").Value) ?? ""))
                {
                    eventsHaveSnapshot = true;
                    break;
                }
            }
        var snapshotPresent = Truthy(GetOpt(ledger, "placeId").Value)
            || Truthy(GetOpt(ledger, "timeLabel").Value)
            || IsJsNumberInteger(GetOpt(ledger, "clockMinutes").Value)
            || eventsHaveSnapshot;
        var adaptation = new JsonObject
        {
            ["checked"] = new JsonObject
            {
                ["ledgerDigest"] = ledgerDigest,
                ["issueCount"] = issues.Count,
                ["issues"] = Clone(issues),
                ["severityCounts"] = new JsonObject { ["error"] = errorCount, ["warning"] = warningCount },
            },
        };
        var writerInput = new JsonObject
        {
            ["maxChars"] = Clone(cfg["maxChars"]),
            ["text"] = Clone(writer["text"]),
            ["facts"] = Clone(writer["facts"]),
            ["omitted"] = Clone(writer["omitted"]),
            ["excluded"] = ledger.ContainsKey("excluded") && ledger["excluded"] is JsonArray ex ? Clone(ex) : new JsonArray(),
        };
        if (Truthy(GetOpt(writer, "skipped").Value))
        {
            writerInput["skipped"] = true;
            writerInput["skippedReason"] = Clone(writer["skippedReason"]);
            writerInput["minimumChars"] = Clone(writer["minimumChars"]);
        }
        return new JsonObject
        {
            ["issues"] = issues,
            ["adaptation"] = adaptation,
            ["writerInput"] = writerInput,
            ["snapshot"] = new JsonObject { ["present"] = snapshotPresent },
        };
    }

    static JsonObject ParseJsonObjectOrEmpty(string? text)
    {
        if (text is null) return new JsonObject();
        var input = text.Length == 0 ? "{}" : text;
        try
        {
            var parsed = JsonNode.Parse(input);
            return parsed is JsonObject obj ? obj : new JsonObject();
        }
        catch
        {
            return new JsonObject();
        }
    }

    public static JsonObject RowExtra(JsonNode? rowNode)
    {
        if (rowNode is not JsonObject row) return new JsonObject();
        var extraNode = GetOpt(row, "extra").Value;
        if (extraNode is JsonValue sv && sv.TryGetValue<string>(out var text))
            return ParseJsonObjectOrEmpty(text);
        if (extraNode is JsonObject obj) return (JsonObject)Clone(obj)!;
        return new JsonObject();
    }

    public static bool PublicRow(JsonNode? rowNode)
    {
        if (rowNode is not JsonObject row) return false;
        var role = Str(GetOpt(row, "role").Value);
        if (role != "user" && role != "assistant") return false;
        if (!Truthy(GetOpt(row, "id").Value)) return false;
        if (GetOpt(row, "content").Value is not JsonValue cv || !cv.TryGetValue<string>(out _)) return false;
        var extraNode = GetOpt(row, "extra").Value;
        if (extraNode is JsonValue sv && sv.TryGetValue<string>(out var text))
        {
            var input = text.Length == 0 ? "{}" : text;
            try { extraNode = JsonNode.Parse(input); }
            catch { return false; }
        }
        if (extraNode is JsonObject extra)
            foreach (var field in new[] { "hiddenFromUser", "commandOnly", "isPrivate", "isOoc", "private", "whisperTarget" })
                if (Truthy(GetOpt(extra, field).Value)) return false;
        return true;
    }

    public static string QuotedBody(string raw, string content)
    {
        (string Left, string Right)[] pairs = new[]
        {
            ("“", "”"), ("«", "»"), ("\"", "\""), ("「", "」"), ("『", "』"),
        };
        foreach (var (left, right) in pairs)
        {
            var text = left + content + right;
            if (raw.Contains(text, StringComparison.Ordinal)) return text;
        }
        return content;
    }

    public static JsonNode NativeRange(JsonNode? srcNode, JsonNode? fromNode, JsonNode? toNode)
    {
        var src = srcNode as JsonObject ?? new JsonObject();
        var from = Num(fromNode);
        var to = Num(toNode);
        var turnsNode = GetOpt(src, "turns").Value;
        int length;
        if (turnsNode is JsonArray arr) length = arr.Count;
        else if (turnsNode is JsonValue sv && sv.TryGetValue<string>(out var s)) length = s.Length;
        else length = -1;
        if (!from.HasValue || !to.HasValue || !IsJsNumberInteger(fromNode) || !IsJsNumberInteger(toNode)
            || from.Value < 1 || to.Value < from.Value || length < 0 || to.Value > length)
            throw new SceneLedgerValidationException("Chọn các lượt đã chơi trong nhánh này.");
        var start = (int)from.Value - 1;
        var end = (int)to.Value;
        if (turnsNode is JsonArray array)
        {
            var output = new JsonArray();
            for (var i = start; i < end && i < array.Count; i++) output.Add(Clone(array[i]));
            return output;
        }
        var text = Str(turnsNode) ?? "";
        var take = Math.Max(0, Math.Min(end, text.Length) - Math.Min(start, text.Length));
        return JsonValue.Create(text.Substring(Math.Min(start, text.Length), take))!;
    }

    public static bool SameSources(JsonNode? currentNode, JsonNode? draftsNode)
    {
        if (draftsNode is not JsonArray drafts) return false;
        var current = currentNode as JsonArray ?? new JsonArray();
        foreach (var draftNode in drafts)
        {
            if (draftNode is not JsonObject draft) return false;
            if (!draft.ContainsKey("evidence") || draft["evidence"] is not JsonArray evidence) return false;
            foreach (var factNode in evidence)
            {
                if (factNode is not JsonObject fact) return false;
                var turnVal = NumberOrUndefined(GetOpt(fact, "turn").Value);
                JsonObject? currentEntry = null;
                if (turnVal.HasValue)
                {
                    var idxD = turnVal.Value - 1;
                    if (idxD >= 0 && Math.Floor(idxD) == idxD && idxD < current.Count)
                        currentEntry = current[(int)idxD] as JsonObject;
                }
                var curRev = currentEntry is not null ? GetOpt(currentEntry, "revision") : new Opt(false, null);
                var factRev = GetOpt(fact, "revision");
                if (!StrictOptEquals(curRev, factRev)) return false;
            }
        }
        return true;
    }
}
