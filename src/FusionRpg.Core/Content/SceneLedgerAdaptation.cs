using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2r pure scene-ledger writer adaptation projection and mechanical
/// checks: renderAdaptationInput budget/priority selection, dialogue issue
/// classification, label/secret leak scanning, invented cost/outcome/action/
/// POV semantic warnings and required-fact omission warnings. Structured input
/// only; D11 no model prose parsing beyond declared mechanical leak patterns.
/// </summary>
public static partial class SceneLedgerCore
{
    sealed class RenderCandidate
    {
        public string Type { get; init; } = "";
        public string Key { get; init; } = "";
        public string Line { get; init; } = "";
        public JsonNode Fact { get; init; } = new JsonObject();
        public int Priority { get; init; }
        public int Order { get; init; }
    }
    sealed class RenderOutput
    {
        public string Text { get; init; } = "";
        public JsonObject Facts { get; init; } = new();
        public JsonArray Omitted { get; init; } = new();
        public long Total { get; init; }
    }
    sealed class LabelMatch
    {
        public int Index { get; init; }
        public int Length { get; init; }
        public string Text { get; init; } = "";
        public int PatternIndex { get; init; }
    }

    static bool ContainsExcluded(JsonNode? value, List<string> excludedLower)
    {
        if (excludedLower.Count == 0) return false;
        var text = value is JsonValue sv && sv.TryGetValue<string>(out var s) ? s : CanonicalJson(value);
        if (text.Length == 0) return false;
        var lower = text.ToLowerInvariant();
        return excludedLower.Any(secret => lower.Contains(secret, StringComparison.Ordinal));
    }

    static double NormalizeMaxCharsForRender(JsonNode? value)
    {
        if (value is null) return N3DefaultMaxChars;
        var n = NumberOrUndefined(value);
        if (!n.HasValue || n.Value < 0) return N3DefaultMaxChars;
        return Math.Min(N3MaxCharsMax, Math.Floor(n.Value));
    }

    static string FormatCost(JsonNode? costNode)
    {
        if (costNode is not JsonObject cost) return "";
        var parts = new List<string>();
        if (cost.ContainsKey("minutes") && cost["minutes"] is JsonValue mv && mv.TryGetValue<double>(out var mins)
            && double.IsFinite(mins) && mins > 0)
            parts.Add(JsJson.Stringify(mv) + "m");
        if (cost.ContainsKey("items") && cost["items"] is JsonArray items)
            foreach (var itemNode in items)
                if (itemNode is JsonObject item)
                {
                    var refNode = GetOpt(item, "ref").Value;
                    if (IsNonEmptyStr(refNode))
                        parts.Add(Str(refNode) + "×" + FormatValue(GetOpt(item, "count").Value));
                }
        if (cost.ContainsKey("currency") && cost["currency"] is JsonArray currency)
            foreach (var itemNode in currency)
                if (itemNode is JsonObject item)
                {
                    var unitNode = GetOpt(item, "unit").Value;
                    if (IsNonEmptyStr(unitNode))
                        parts.Add(FormatValue(GetOpt(item, "amount").Value) + " " + Str(unitNode));
                }
        return string.Join(", ", parts);
    }

    static string JsPropTemplate(JsonObject obj, string key) =>
        obj.ContainsKey(key) ? JsToString(obj[key]) : "undefined";

    static string FormatEventLine(JsonObject eventObj)
    {
        var outcomeNode = GetOpt(eventObj, "outcome").Value;
        var description = IsNonEmptyStr(outcomeNode) ? Str(outcomeNode)!.Trim() : "";
        if (description.Length == 0)
        {
            var beforeOpt = GetOpt(eventObj, "before");
            var afterOpt = GetOpt(eventObj, "after");
            if (beforeOpt.Exists && afterOpt.Exists)
                description = FormatValue(beforeOpt.Value) + "→" + FormatValue(afterOpt.Value);
            else if (afterOpt.Exists) description = FormatValue(afterOpt.Value);
            else if (beforeOpt.Exists) description = FormatValue(beforeOpt.Value);
            else description = "changed";
        }
        var cost = FormatCost(GetOpt(eventObj, "cost").Value);
        return JsPropTemplate(eventObj, "kind") + ": " + description + (cost.Length > 0 ? $" ({cost})" : "");
    }

    static string FormatDialogueLine(JsonObject entry)
    {
        var nameNode = GetOpt(entry, "name").Value;
        var speakerName = IsNonEmptyStr(nameNode) ? Str(nameNode)!.Trim() : "";
        var idNode = GetOpt(entry, "speakerId").Value;
        var speakerId = IsNonEmptyStr(idNode) ? Str(idNode)!.Trim() : "";
        var speaker = speakerName.Length > 0 && speakerId.Length > 0 && speakerName != speakerId
            ? $"{speakerName} ({speakerId})"
            : speakerName.Length > 0 ? speakerName : speakerId.Length > 0 ? speakerId : "?";
        var source = entry.ContainsKey("sourceRef") && entry["sourceRef"] is JsonObject sr ? sr : null;
        var suffix = "";
        if (source is not null && source.ContainsKey("messageId"))
        {
            var msgNode = source["messageId"];
            var emptyString = msgNode is JsonValue sv && sv.TryGetValue<string>(out var ms) && ms == "";
            if (!emptyString)
            {
                var swipe = source.ContainsKey("swipeIndex") && source["swipeIndex"] is not null
                    ? JsToString(source["swipeIndex"]) : "0";
                suffix = $" (msg {JsToString(msgNode)}, swipe {swipe})";
            }
        }
        return $"dialogue {speaker}: {JsPropTemplate(entry, "text")}{suffix}";
    }

    public static JsonObject RenderAdaptationInput(JsonNode? ledgerNode, JsonNode? optsNode = null)
    {
        if (ledgerNode is not JsonObject ledger)
            return new JsonObject { ["text"] = "", ["facts"] = new JsonObject(), ["omitted"] = new JsonArray() };
        var options = optsNode as JsonObject ?? new JsonObject();
        var limit = NormalizeMaxCharsForRender(GetOpt(options, "maxChars").Value);
        var excludedLower = new List<string>();
        if (ledger.ContainsKey("excluded") && ledger["excluded"] is JsonArray excl)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in excl)
                if (IsNonEmptyStr(value)) set.Add(Str(value)!.Trim().ToLowerInvariant());
            excludedLower = set.ToList();
            excludedLower.Sort(StringComparer.Ordinal);
        }
        bool Safe(JsonNode? value) => !ContainsExcluded(value, excludedLower);
        var povNode = GetOpt(ledger, "povHolderId").Value;
        var pov = IsNonEmptyStr(povNode) ? Str(povNode)!.Trim() : "pc";
        var visibleEvents = new List<JsonObject>();
        if (ledger.ContainsKey("events") && ledger["events"] is JsonArray allEvents)
        {
            foreach (var eventNode in allEvents)
            {
                if (eventNode is not JsonObject ev) continue;
                var vis = Str(GetOpt(ev, "visibility").Value);
                if (vis == "excluded") continue;
                if (vis == "pov")
                {
                    var evPovNode = GetOpt(ev, "povHolderId").Value;
                    if (IsNonEmptyStr(evPovNode))
                    {
                        if (Str(evPovNode) != pov) continue;
                    }
                    else if (pov != "pc") continue;
                }
                visibleEvents.Add(ev);
            }
        }
        var allDialogue = ledger.ContainsKey("dialogue") && ledger["dialogue"] is JsonArray da ? da : new JsonArray();
        var knowledgeChanges = new List<JsonObject>();
        if (ledger.ContainsKey("knowledgeChanges") && ledger["knowledgeChanges"] is JsonArray kcs)
        {
            foreach (var changeNode in kcs)
            {
                if (changeNode is not JsonObject change) continue;
                if (!KnowledgeHolderAllowed(change.ContainsKey("holderId") ? change["holderId"] : null, pov)) continue;
                if (!IsNonEmptyStr(GetOpt(change, "factId").Value)) continue;
                knowledgeChanges.Add(change);
            }
        }
        var openThreadIds = new List<string>();
        if (ledger.ContainsKey("openThreadIds") && ledger["openThreadIds"] is JsonArray threadArr)
            foreach (var value in threadArr)
                if (IsNonEmptyStr(value)) openThreadIds.Add(Str(value)!.Trim());
        var requiredFacts = new List<JsonObject>();
        if (ledger.ContainsKey("requiredFacts") && ledger["requiredFacts"] is JsonArray factsArr)
            foreach (var factNode in factsArr)
                if (factNode is JsonObject fact && IsNonEmptyStr(GetOpt(fact, "text").Value)) requiredFacts.Add(fact);
        var fromTurn = IsJsNumberInteger(GetOpt(ledger, "fromTurn").Value) ? Num(GetOpt(ledger, "fromTurn").Value)!.Value : 0;
        var toTurn = IsJsNumberInteger(GetOpt(ledger, "toTurn").Value) ? Num(GetOpt(ledger, "toTurn").Value)!.Value : fromTurn;

        var candidates = new List<RenderCandidate>();
        var seq = 0;
        void PushCandidate(RenderCandidate? candidate)
        {
            if (candidate is null) return;
            var safety = new JsonObject { ["line"] = candidate.Line, ["fact"] = Clone(candidate.Fact) };
            if (!Safe(safety)) return;
            var key = candidate.Key.Length > 0 ? candidate.Key : $"item:{seq++}";
            candidates.Add(new RenderCandidate
            {
                Type = candidate.Type,
                Key = key,
                Line = candidate.Line,
                Fact = candidate.Fact,
                Priority = candidate.Priority,
                Order = candidate.Order,
            });
        }

        for (var index = 0; index < visibleEvents.Count; index++)
        {
            var eventObj = visibleEvents[index];
            var line = FormatEventLine(eventObj);
            var fact = new JsonObject();
            if (eventObj.ContainsKey("kind")) fact["kind"] = Clone(eventObj["kind"]);
            var actorNode = GetOpt(eventObj, "actorId").Value;
            if (IsNonEmptyStr(actorNode)) fact["actorId"] = Clone(actorNode);
            if (eventObj.ContainsKey("targetIds")) fact["targetIds"] = Clone(eventObj["targetIds"]);
            if (eventObj.ContainsKey("before")) fact["before"] = Clone(eventObj["before"]);
            if (eventObj.ContainsKey("after")) fact["after"] = Clone(eventObj["after"]);
            if (eventObj.ContainsKey("cost")) fact["cost"] = Clone(eventObj["cost"]);
            var outcomeNode = GetOpt(eventObj, "outcome").Value;
            if (IsNonEmptyStr(outcomeNode)) fact["outcome"] = Clone(outcomeNode);
            var priority = HasCost(eventObj.ContainsKey("cost") ? eventObj["cost"] : null) ? 1
                : IsNonEmptyStr(outcomeNode) ? 2 : 3;
            PushCandidate(new RenderCandidate
            {
                Type = "event", Key = $"event:{index}", Line = line, Fact = fact,
                Priority = priority, Order = index,
            });
        }
        for (var index = 0; index < allDialogue.Count; index++)
        {
            if (allDialogue[index] is not JsonObject entry) continue;
            var textNode = GetOpt(entry, "text").Value;
            if (!IsNonEmptyStr(textNode)) continue;
            var line = FormatDialogueLine(entry);
            var fact = new JsonObject { ["text"] = Clone(textNode) };
            var speakerNode = GetOpt(entry, "speakerId").Value;
            if (IsNonEmptyStr(speakerNode)) fact["speakerId"] = Clone(speakerNode);
            var nameNode = GetOpt(entry, "name").Value;
            if (IsNonEmptyStr(nameNode)) fact["name"] = Clone(nameNode);
            PushCandidate(new RenderCandidate
            {
                Type = "dialogue", Key = $"dialogue:{index}", Line = line, Fact = fact,
                Priority = 0, Order = index,
            });
        }
        for (var index = 0; index < requiredFacts.Count; index++)
        {
            var entry = requiredFacts[index];
            var text = Str(GetOpt(entry, "text").Value)!.Trim();
            var eventId = entry.ContainsKey("eventId") ? JsToString(entry["eventId"]) : "";
            var line = $"fact{(eventId.Length > 0 ? $" [{eventId}]" : "")}: {text}";
            var fact = new JsonObject { ["eventId"] = eventId, ["text"] = text };
            PushCandidate(new RenderCandidate
            {
                Type = "requiredFact", Key = $"required:{index}", Line = line, Fact = fact,
                Priority = 1, Order = index,
            });
        }
        for (var index = 0; index < knowledgeChanges.Count; index++)
        {
            var change = knowledgeChanges[index];
            var factId = Str(GetOpt(change, "factId").Value)?.Trim() ?? "";
            var viaNode = GetOpt(change, "via").Value;
            var via = IsNonEmptyStr(viaNode) ? $" via {Str(viaNode)!.Trim()}" : "";
            var line = $"knowledge: {factId}{via}";
            var holderOpt = GetOpt(change, "holderId");
            var viaOpt = GetOpt(change, "via");
            var fact = new JsonObject
            {
                ["factId"] = factId,
                ["holderId"] = holderOpt.Exists && holderOpt.Value is not null ? Clone(holderOpt.Value) : "pc",
                ["via"] = viaOpt.Exists && viaOpt.Value is not null ? Clone(viaOpt.Value) : "view",
            };
            PushCandidate(new RenderCandidate
            {
                Type = "knowledge", Key = $"knowledge:{index}", Line = line, Fact = fact,
                Priority = 3, Order = index,
            });
        }
        var safeThreads = new List<string>();
        foreach (var id in openThreadIds)
            if (Safe(JsonValue.Create(id))) safeThreads.Add(id);
        if (safeThreads.Count > 0)
        {
            var factArr = new JsonArray();
            foreach (var id in safeThreads) factArr.Add(id);
            PushCandidate(new RenderCandidate
            {
                Type = "threads", Key = "threads", Line = "threads: " + string.Join(", ", safeThreads),
                Fact = factArr, Priority = 3, Order = 0,
            });
        }

        int TypeOrder(string type) => type switch
        {
            "event" => 0, "dialogue" => 1, "requiredFact" => 2, "knowledge" => 3, "threads" => 4, _ => 5,
        };
        var canonicalCandidates = candidates
            .OrderBy(c => TypeOrder(c.Type))
            .ThenBy(c => c.Order)
            .ToList();

        var headerParts = new List<string>
        {
            $"SCENE_LEDGER (writer, pov={pov}): turn {NumberTemplate(fromTurn)}{(toTurn != fromTurn ? $"–{NumberTemplate(toTurn)}" : "")}",
        };
        var timeLabelNode = GetOpt(ledger, "timeLabel").Value;
        if (IsNonEmptyStr(timeLabelNode) && Safe(timeLabelNode)) headerParts.Add("time " + Str(timeLabelNode)!.Trim());
        var placeIdNode = GetOpt(ledger, "placeId").Value;
        if (IsNonEmptyStr(placeIdNode) && Safe(placeIdNode)) headerParts.Add("place " + Str(placeIdNode)!.Trim());
        var header = string.Join("; ", headerParts);

        RenderOutput BuildOutput(HashSet<string> chosenKeys)
        {
            var chosen = canonicalCandidates.Where(c => chosenKeys.Contains(c.Key)).ToList();
            var lines = new List<string>();
            var facts = new JsonObject
            {
                ["schemaVersion"] = SceneLedgerSchemaVersion,
                ["povHolderId"] = pov,
                ["fromTurn"] = NumNode(fromTurn),
                ["toTurn"] = NumNode(toTurn),
            };
            if (IsNonEmptyStr(placeIdNode) && Safe(placeIdNode)) facts["placeId"] = Str(placeIdNode)!.Trim();
            if (IsNonEmptyStr(timeLabelNode) && Safe(timeLabelNode)) facts["timeLabel"] = Str(timeLabelNode)!.Trim();
            if (IsJsNumberInteger(GetOpt(ledger, "clockMinutes").Value)) facts["clockMinutes"] = Clone(ledger["clockMinutes"]);
            var eventFacts = new JsonArray();
            var dialogueFacts = new JsonArray();
            var requiredFactFacts = new JsonArray();
            var knowledgeFacts = new JsonArray();
            JsonNode? threadsFact = null;
            foreach (var candidate in chosen)
            {
                if (candidate.Line.Length == 0) continue;
                lines.Add(candidate.Line);
                if (candidate.Type == "event") eventFacts.Add(Clone(candidate.Fact));
                else if (candidate.Type == "dialogue") dialogueFacts.Add(Clone(candidate.Fact));
                else if (candidate.Type == "requiredFact") requiredFactFacts.Add(Clone(candidate.Fact));
                else if (candidate.Type == "knowledge") knowledgeFacts.Add(Clone(candidate.Fact));
                else if (candidate.Type == "threads") threadsFact = Clone(candidate.Fact);
            }
            if (eventFacts.Count > 0) facts["events"] = eventFacts;
            if (dialogueFacts.Count > 0) facts["dialogue"] = dialogueFacts;
            if (knowledgeFacts.Count > 0) facts["knowledgeChanges"] = knowledgeFacts;
            if (threadsFact is not null) facts["openThreadIds"] = threadsFact;
            if (requiredFactFacts.Count > 0) facts["requiredFacts"] = requiredFactFacts;
            var textParts = new List<string>();
            if (header.Length > 0) textParts.Add(header);
            foreach (var line in lines) if (line.Length > 0) textParts.Add(line);
            var text = string.Join("\n", textParts);
            var omitted = new JsonArray();
            foreach (var candidate in canonicalCandidates)
                if (!chosenKeys.Contains(candidate.Key)) omitted.Add(candidate.Line);
            var total = (long)text.Length + CanonicalJson(facts).Length;
            return new RenderOutput { Text = text, Facts = facts, Omitted = omitted, Total = total };
        }

        var chosenSet = new HashSet<string>(StringComparer.Ordinal);
        var output = BuildOutput(chosenSet);
        if (output.Total > limit)
        {
            var omittedAll = new JsonArray();
            foreach (var candidate in canonicalCandidates) omittedAll.Add(candidate.Line);
            return new JsonObject
            {
                ["text"] = "",
                ["facts"] = new JsonObject(),
                ["omitted"] = omittedAll,
                ["skipped"] = true,
                ["skippedReason"] = "insufficient_max_chars",
                ["minimumChars"] = NumNode(output.Total),
                ["maxChars"] = NumNode(limit),
            };
        }
        var priorityOrder = canonicalCandidates
            .OrderBy(c => c.Priority)
            .ThenBy(c => TypeOrder(c.Type))
            .ThenBy(c => c.Order)
            .ToList();
        foreach (var candidate in priorityOrder)
        {
            chosenSet.Add(candidate.Key);
            var trial = BuildOutput(chosenSet);
            if (trial.Total <= limit) output = trial;
            else chosenSet.Remove(candidate.Key);
        }
        output = BuildOutput(chosenSet);
        return new JsonObject { ["text"] = output.Text, ["facts"] = output.Facts, ["omitted"] = output.Omitted };
    }

    // -- mechanical checks ---------------------------------------------------

    static JsonArray DialogueIssues(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        var issues = new JsonArray();
        var expectedCount = new Dictionary<string, int>(StringComparer.Ordinal);
        var actualCount = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in expected) expectedCount[line] = (expectedCount.TryGetValue(line, out var ec) ? ec : 0) + 1;
        foreach (var line in actual) actualCount[line] = (actualCount.TryGetValue(line, out var ac) ? ac : 0) + 1;
        var missing = new List<string>();
        var unexpected = new List<string>();
        foreach (var line in expected)
        {
            var seen = missing.Count(q => q == line);
            var available = actualCount.TryGetValue(line, out var avail) ? avail : 0;
            if (seen >= available) missing.Add(line);
        }
        foreach (var line in actual)
        {
            var seen = unexpected.Count(q => q == line);
            var allowed = expectedCount.TryGetValue(line, out var allow) ? allow : 0;
            if (seen >= allowed) unexpected.Add(line);
        }
        if (missing.Count == 0 && unexpected.Count == 0)
        {
            for (var i = 0; i < expected.Count; i++)
            {
                if (expected[i] != actual[i])
                {
                    issues.Add(new JsonObject
                    {
                        ["code"] = "dialogue_order",
                        ["quote"] = i < actual.Count ? actual[i] : expected[i],
                        ["severity"] = "error",
                    });
                    break;
                }
            }
            return issues;
        }
        var sameLength = actual.Count == expected.Count;
        if (sameLength && missing.Count > 0 && unexpected.Count > 0)
        {
            foreach (var line in unexpected)
                issues.Add(new JsonObject { ["code"] = "dialogue_changed", ["quote"] = line, ["severity"] = "error" });
            return issues;
        }
        if (actual.Count >= expected.Count)
        {
            foreach (var line in missing)
                issues.Add(new JsonObject { ["code"] = "dialogue_missing", ["quote"] = line, ["severity"] = "error" });
            foreach (var line in unexpected)
                issues.Add(new JsonObject { ["code"] = "dialogue_changed", ["quote"] = line, ["severity"] = "error" });
            return issues;
        }
        foreach (var line in missing)
            issues.Add(new JsonObject { ["code"] = "dialogue_missing", ["quote"] = line, ["severity"] = "error" });
        foreach (var line in unexpected)
            issues.Add(new JsonObject { ["code"] = "dialogue_changed", ["quote"] = line, ["severity"] = "error" });
        return issues;
    }

    public static JsonArray CheckDialogueIssues(JsonNode? sourceNode, JsonNode? proseNode, JsonNode? ledgerNode)
    {
        var expected = new List<string>();
        var source = sourceNode as JsonObject;
        if (source is not null && source.ContainsKey("beats") && source["beats"] is JsonArray beats)
        {
            foreach (var beatNode in beats)
            {
                if (beatNode is not JsonObject beat) continue;
                var textNode = GetOpt(beat, "text").Value;
                if (textNode is JsonValue sv && sv.TryGetValue<string>(out var text))
                    expected.AddRange(Quotes(text));
            }
        }
        else if (source is not null && source.ContainsKey("dialogue") && source["dialogue"] is JsonArray sourceDialogue)
        {
            foreach (var item in sourceDialogue)
            {
                if (item is JsonValue sv && sv.TryGetValue<string>(out var s))
                {
                    var q = Quotes(s);
                    if (q.Count > 0) expected.AddRange(q);
                    else expected.Add(s);
                }
                else if (item is JsonObject obj)
                {
                    var textNode = GetOpt(obj, "text").Value;
                    if (textNode is JsonValue tv && tv.TryGetValue<string>(out var text))
                        expected.AddRange(Quotes(text));
                }
            }
        }
        else if (ledgerNode is JsonObject ledger && ledger.ContainsKey("dialogue") && ledger["dialogue"] is JsonArray ledgerDialogue)
        {
            foreach (var entry in ledgerDialogue)
                if (entry is JsonObject obj)
                {
                    var textNode = GetOpt(obj, "text").Value;
                    if (textNode is JsonValue tv && tv.TryGetValue<string>(out var text)) expected.Add(text);
                }
        }
        var prose = proseNode is JsonValue pv && pv.TryGetValue<string>(out var ps) ? ps : "";
        var actual = Quotes(prose);
        return DialogueIssues(expected, actual);
    }

    static readonly Regex[] LabelPatterns = new Regex[]
    {
        new(@"\[[a-z][a-z0-9_-]*\s*:[^\]\n]{0,400}\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\[[a-z][a-z0-9_-]*\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\{\{[^{}\n]{0,120}\}\}", RegexOptions.CultureInvariant),
        new(@"\{\{\s*line\s*\d+\s*\}?\}?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\b(?:grid|tile|coord(?:inate)?s?|cell|node|fieldSite|toạ độ|tọa độ)\s*[:=#-]?\s*\(?\s*[a-z]?\d+(?:\s*[,;:/.-]\s*[a-z]?\d+)*\)?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\bgrid[-_][a-z]?\d+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\bp\d+(?:\.\d+)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\br\d+c\d+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\b[a-z]\s*[:=]\s*-?\d+\s*[,;]\s*[a-z]\s*[:=]\s*-?\d+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\b(?:npc|item|place|fact|flag|thread|clock|event|effect|sourceRef|stackId|messageId|swipeIndex|chatId|owner|eventId|branch|session)\s*:\s*[a-z0-9_.:/-]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
        new(@"\b(?:ev|rc):[a-z0-9_.:/-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
    };

    static List<LabelMatch> FindLabelMatches(string? prose)
    {
        if (string.IsNullOrEmpty(prose)) return new List<LabelMatch>();
        var matches = new List<LabelMatch>();
        for (var patternIndex = 0; patternIndex < LabelPatterns.Length; patternIndex++)
        {
            var regex = LabelPatterns[patternIndex];
            foreach (System.Text.RegularExpressions.Match match in regex.Matches(prose))
            {
                if (match.Length == 0) continue;
                matches.Add(new LabelMatch
                {
                    Index = match.Index, Length = match.Length, Text = match.Value, PatternIndex = patternIndex,
                });
            }
        }
        var sorted = matches
            .OrderBy(m => m.Index)
            .ThenByDescending(m => m.Length)
            .ThenBy(m => m.PatternIndex)
            .ToList();
        var selected = new List<LabelMatch>();
        var lastEnd = -1;
        foreach (var match in sorted)
        {
            if (match.Index < lastEnd) continue;
            selected.Add(match);
            lastEnd = match.Index + match.Length;
        }
        return selected;
    }

    static string SnippetAt(string text, int index, int length, int radius = 48)
    {
        var start = Math.Max(0, index - radius);
        var end = Math.Min(text.Length, index + length + radius);
        var body = Regex.Replace(text[start..end], @"\s+", " ").Trim();
        return (start > 0 ? "…" : "") + body + (end < text.Length ? "…" : "");
    }

    static string MaskSpans(string text, List<LabelMatch> matches)
    {
        if (matches.Count == 0) return text;
        var output = new System.Text.StringBuilder();
        var offset = 0;
        foreach (var match in matches)
        {
            if (match.Index < offset) continue;
            output.Append(text, offset, match.Index - offset);
            output.Append(' ', match.Length);
            offset = match.Index + match.Length;
        }
        output.Append(text, offset, text.Length - offset);
        return output.ToString();
    }

    static List<JsonObject> FindSecretLeaks(string text, JsonNode? excludedNode)
    {
        var issues = new List<JsonObject>();
        if (text.Length == 0 || excludedNode is not JsonArray excluded) return issues;
        var lowerText = text.ToLowerInvariant();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var leaks = new List<(int At, JsonObject Issue)>();
        foreach (var raw in excluded)
        {
            if (raw is not JsonValue sv || !sv.TryGetValue<string>(out var rawStr)) continue;
            var secret = rawStr.Trim();
            if (secret.Length == 0) continue;
            var lower = secret.ToLowerInvariant();
            if (!seen.Add(lower)) continue;
            var at = lowerText.IndexOf(lower, StringComparison.Ordinal);
            if (at < 0) continue;
            leaks.Add((at, new JsonObject
            {
                ["code"] = "secret_leak",
                ["quote"] = SnippetAt(text, at, secret.Length),
                ["severity"] = "warning",
            }));
        }
        return leaks
            .OrderBy(l => l.At)
            .ThenBy(l => Str(l.Issue["quote"]) ?? "", StringComparer.Ordinal)
            .Select(l => l.Issue)
            .ToList();
    }

    static readonly Regex CombiningMarks = new(@"\p{M}+", RegexOptions.CultureInvariant);
    static readonly Regex MultiSpace = new(@"\s+", RegexOptions.CultureInvariant);
    static string NormalizeForMatch(string? value)
    {
        var text = (value ?? "").Normalize(System.Text.NormalizationForm.FormD);
        text = CombiningMarks.Replace(text, "");
        text = text.Replace("đ", "d").Replace("Đ", "D").ToLowerInvariant();
        text = text.Replace("\u200B", "").Replace("\u200C", "").Replace("\u200D", "").Replace("\uFEFF", "");
        text = text.Replace('’', '\'').Replace('‘', '\'').Replace('`', '\'');
        text = text.Replace('“', '"').Replace('”', '"');
        text = text.Replace('–', '-').Replace('—', '-');
        return MultiSpace.Replace(text, " ").Trim();
    }

    static string CollectSemanticEvidence(JsonObject ledger)
    {
        var parts = new List<string>();
        void Push(JsonNode? value, int depth = 0)
        {
            if (depth > 5 || value is null) return;
            if (value is JsonValue sv && sv.TryGetValue<string>(out var s))
            {
                if (s.Trim().Length > 0) parts.Add(s);
                return;
            }
            if (value is JsonValue bv && bv.TryGetValue<bool>(out var b))
            {
                parts.Add(b ? "true" : "false");
                return;
            }
            if (value is JsonValue nv)
            {
                if (nv.TryGetValue<double>(out var d)) { parts.Add(JsJson.Stringify(nv)); return; }
                if (nv.TryGetValue<int>(out var i)) { parts.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture)); return; }
                if (nv.TryGetValue<long>(out var l)) { parts.Add(l.ToString(System.Globalization.CultureInfo.InvariantCulture)); return; }
            }
            if (value is JsonArray arr)
            {
                foreach (var item in arr) Push(item, depth + 1);
                return;
            }
            if (value is JsonObject obj)
            {
                foreach (var pair in obj)
                {
                    var key = pair.Key;
                    if (key is "sourceRef" or "excluded" or "secret") continue;
                    if (key is "id" or "eventId") continue;
                    Push(pair.Value, depth + 1);
                }
            }
        }
        if (ledger.ContainsKey("events") && ledger["events"] is JsonArray events)
            foreach (var evNode in events)
            {
                if (evNode is not JsonObject ev) continue;
                var vis = Str(GetOpt(ev, "visibility").Value);
                if (vis == "excluded" || vis == "pov") continue;
                if (ev.ContainsKey("before")) Push(ev["before"]);
                if (ev.ContainsKey("after")) Push(ev["after"]);
                if (ev.ContainsKey("cost")) Push(ev["cost"]);
                if (ev.ContainsKey("outcome")) Push(ev["outcome"]);
            }
        if (ledger.ContainsKey("dialogue") && ledger["dialogue"] is JsonArray dialogue)
            foreach (var entry in dialogue)
                if (entry is JsonObject obj && obj.ContainsKey("text")) Push(obj["text"]);
        if (ledger.ContainsKey("requiredFacts") && ledger["requiredFacts"] is JsonArray required)
            foreach (var fact in required)
                if (fact is JsonObject obj && obj.ContainsKey("text")) Push(obj["text"]);
        return NormalizeForMatch(string.Join(" | ", parts));
    }

    static (HashSet<double> Minutes, HashSet<double> CurrencyAmounts) CollectCostConstraints(JsonObject ledger)
    {
        var minutes = new HashSet<double>();
        var currencyAmounts = new HashSet<double>();
        if (ledger.ContainsKey("events") && ledger["events"] is JsonArray events)
            foreach (var evNode in events)
            {
                if (evNode is not JsonObject ev) continue;
                var vis = Str(GetOpt(ev, "visibility").Value);
                if (vis == "excluded" || vis == "pov") continue;
                if (!ev.ContainsKey("cost") || ev["cost"] is not JsonObject cost) continue;
                if (cost.ContainsKey("minutes") && cost["minutes"] is JsonValue mv && mv.TryGetValue<double>(out var mins) && double.IsFinite(mins))
                    minutes.Add(mins);
                if (cost.ContainsKey("currency") && cost["currency"] is JsonArray currency)
                    foreach (var entry in currency)
                        if (entry is JsonObject item && item.ContainsKey("amount") && item["amount"] is JsonValue av
                            && av.TryGetValue<double>(out var amount) && double.IsFinite(amount))
                            currencyAmounts.Add(amount);
            }
        return (minutes, currencyAmounts);
    }

    static readonly Regex CostRegex = new(
        @"(\d+(?:[.,]\d+)?)\s*(phút|phut|giờ|gio|tiếng|tieng|ngày|ngay|đồng|dong|xu|lượng|luong|coin|vàng|vang|bạc|bac)(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly (Regex Re, string[] Evidence)[] OutcomeRules = new[]
    {
        (new Regex(@"thành\s*công|thành\s*tựu|suôn\s*sẻ|success|succeeded", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "success", "succeeded", "thanh cong", "suon se", "ok" }),
        (new Regex(@"thất\s*bại|thất\s*bai|không\s*thành|failure|failed", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "failure", "failed", "that bai", "refused", "khong thanh" }),
        (new Regex(@"chiến\s*thắng|thắng\s*lợi|thắng\s*trận|victory|won", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "victory", "won", "chien thang", "thang tran", "thang loi" }),
        (new Regex(@"thua\s*trận|thất\s*thủ|đại\s*bại|defeat|lost", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "defeat", "lost", "thua tran", "that thu", "dai bai" }),
        (new Regex(@"thiệt\s*mạng|tử\s*vong|chết|dead|died|killed", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "death", "dead", "died", "killed", "thiet mang", "tu vong", "chet" }),
        (new Regex(@"hồi\s*phục|chữa\s*khỏi|khỏi\s*bệnh|healed|recovered", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "healed", "recovered", "hoi phuc", "chua khoi", "khoi benh" }),
        (new Regex(@"mở\s*được|phá\s*được|unlocked|opened", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "unlocked", "opened", "open", "unlock", "mo duoc", "pha duoc", "mo khoa" }),
    };
    static readonly (Regex Re, string[] Evidence)[] ActionRules = new[]
    {
        (new Regex(@"(?:mở|phá|bẻ|mo|pha|be)\s+(?:khóa|khoa)|unlock|pick\s*lock", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "mo khoa", "pha khoa", "be khoa", "unlock", "pick lock", "pick_lock", "lockpick", "open_lock" }),
        (new Regex(@"(?:tấn\s*công|tan\s*cong|chém|chem|bắn|ban|đâm|dam|giết|giet|hạ\s*gục|ha\s*guc|đánh\s*bại|danh\s*bai|tấn công|attack|strike|kill)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "tan cong", "chem", "ban", "dam", "giet", "ha guc", "danh bai", "attack", "strike", "kill", "hit", "damage" }),
        (new Regex(@"trộm|trom|lấy\s*cắp|lay\s*cap|ăn\s*cắp|an\s*cap|steal|stolen", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "trom", "lay cap", "an cap", "steal", "stolen" }),
        (new Regex(@"(?<![\p{L}])(?:mua|bán|ban|buy|sell|purchase)(?![\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "mua", "ban", "buy", "sell", "purchase", "econ" }),
        (new Regex(@"dịch\s*chuyển|dich\s*chuyen|niệm\s*chú|niem\s*chu|triệu\s*hồi|trieu\s*hoi|teleport|summon",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            new[] { "dich chuyen", "niem chu", "trieu hoi", "teleport", "summon" }),
    };

    static List<JsonObject> SemanticWarnings(string text, JsonObject ledger)
    {
        var issues = new List<JsonObject>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string code, string quote)
        {
            var key = code + "\u0000" + quote;
            if (!seen.Add(key)) return;
            issues.Add(new JsonObject { ["code"] = code, ["quote"] = quote, ["severity"] = "warning" });
        }
        var normalizedText = NormalizeForMatch(text);
        var evidence = CollectSemanticEvidence(ledger);
        var (minutes, currencyAmounts) = CollectCostConstraints(ledger);
        foreach (System.Text.RegularExpressions.Match match in CostRegex.Matches(text))
        {
            var raw = match.Value;
            var amountText = match.Groups[1].Value.Replace(',', '.');
            if (!double.TryParse(amountText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount) || !double.IsFinite(amount))
                continue;
            var unit = NormalizeForMatch(match.Groups[2].Value);
            var normalized = NormalizeForMatch(raw);
            if (evidence.Contains(normalized, StringComparison.Ordinal)) continue;
            var factor = unit == "phut" ? 1 : unit == "gio" || unit == "tieng" ? 60 : unit == "ngay" ? 1440 : 0;
            if (factor != 0)
            {
                if (minutes.Contains(amount * factor)) continue;
            }
            else if (currencyAmounts.Contains(amount)) continue;
            Add("invented_cost", SnippetAt(text, match.Index, raw.Length));
        }
        foreach (var rule in OutcomeRules)
        {
            if (rule.Evidence.Any(token => evidence.Contains(token, StringComparison.Ordinal))) continue;
            foreach (System.Text.RegularExpressions.Match match in rule.Re.Matches(text))
                Add("invented_outcome", SnippetAt(text, match.Index, match.Length));
        }
        foreach (var rule in ActionRules)
        {
            if (rule.Evidence.Any(token => evidence.Contains(token, StringComparison.Ordinal))) continue;
            foreach (System.Text.RegularExpressions.Match match in rule.Re.Matches(text))
                Add("invented_action", SnippetAt(text, match.Index, match.Length));
        }
        var povNode = GetOpt(ledger, "povHolderId").Value;
        var pov = IsNonEmptyStr(povNode) ? Str(povNode)!.Trim() : "pc";
        var forbidden = new List<string>();
        if (ledger.ContainsKey("knowledgeChanges") && ledger["knowledgeChanges"] is JsonArray changes)
            foreach (var changeNode in changes)
            {
                if (changeNode is not JsonObject change) continue;
                var factNode = GetOpt(change, "factId").Value;
                if (!IsNonEmptyStr(factNode)) continue;
                if (!KnowledgeHolderAllowed(change.ContainsKey("holderId") ? change["holderId"] : null, pov))
                    forbidden.Add(Str(factNode)!.Trim());
            }
        var forbiddenNormalized = forbidden
            .Select(term => NormalizeForMatch(term))
            .Where(term => term.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(term => term, StringComparer.Ordinal)
            .ToList();
        foreach (var term in forbiddenNormalized)
        {
            if (!normalizedText.Contains(term, StringComparison.Ordinal)) continue;
            var rawTerm = forbidden.FirstOrDefault(entry => NormalizeForMatch(entry) == term) ?? term;
            var at = text.ToLowerInvariant().IndexOf(rawTerm.ToLowerInvariant(), StringComparison.Ordinal);
            Add("pov_leak", at >= 0 ? SnippetAt(text, at, rawTerm.Length) : rawTerm);
        }
        return issues;
    }

    public static JsonArray CheckAdaptation(JsonNode? proseNode, JsonNode? ledgerNode, JsonNode? sourceNode, JsonNode? optionsNode = null)
    {
        var text = proseNode is JsonValue pv && pv.TryGetValue<string>(out var ps) ? ps : "";
        var ledger = ledgerNode as JsonObject ?? new JsonObject();
        var options = optionsNode as JsonObject ?? new JsonObject();
        var issues = new List<JsonObject>();
        var labelMatches = FindLabelMatches(text);
        foreach (var issueNode in CheckDialogueIssues(sourceNode, MaskSpans(text, labelMatches), ledger))
            if (issueNode is JsonObject issue) issues.Add((JsonObject)Clone(issue)!);
        var warnings = new List<JsonObject>();
        foreach (var match in labelMatches)
            warnings.Add(new JsonObject
            {
                ["code"] = "label_or_tag_leak",
                ["quote"] = SnippetAt(text, match.Index, match.Length),
                ["severity"] = "warning",
            });
        warnings.AddRange(FindSecretLeaks(text, ledger.ContainsKey("excluded") ? ledger["excluded"] : null));
        warnings.AddRange(SemanticWarnings(text, ledger));
        var checkRequiredFacts = StrictTrue(GetOpt(options, "checkRequiredFacts").Value)
            || StrictTrue(GetOpt(options, "requiredFacts").Value)
            || StrictTrue(GetOpt(options, "requiredFactMissing").Value);
        if (checkRequiredFacts && ledger.ContainsKey("requiredFacts") && ledger["requiredFacts"] is JsonArray facts)
        {
            var normalizedProse = NormalizeForMatch(text);
            foreach (var factNode in facts)
            {
                if (factNode is not JsonObject fact) continue;
                var factTextNode = GetOpt(fact, "text").Value;
                if (!IsNonEmptyStr(factTextNode)) continue;
                var factText = Str(factTextNode)!.Trim();
                var normalizedFact = NormalizeForMatch(factText);
                if (normalizedFact.Length == 0) continue;
                if (normalizedProse.Contains(normalizedFact, StringComparison.Ordinal)) continue;
                var issue = new JsonObject
                {
                    ["code"] = "required_fact_missing",
                    ["quote"] = $"thiếu “{factText}”",
                    ["severity"] = "warning",
                };
                if (fact.ContainsKey("eventId")) issue["eventId"] = JsToString(fact["eventId"]);
                issues.Add(issue);
            }
        }
        var sortedWarnings = warnings
            .OrderBy(w => Str(GetOpt(w, "code").Value) ?? "", StringComparer.Ordinal)
            .ThenBy(w => Str(GetOpt(w, "quote").Value) ?? "", StringComparer.Ordinal)
            .ToList();
        issues.AddRange(sortedWarnings);
        var output = new JsonArray();
        foreach (var issue in issues) output.Add(issue);
        return output;
    }
}
