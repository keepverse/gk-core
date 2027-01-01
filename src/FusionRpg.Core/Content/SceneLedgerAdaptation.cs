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

    /// <summary>
    /// W11 D11 correction (audit P1): dialogue issue classification over explicit
    /// structured quote lines supplied by the host/agent boundary; no prose/tag
    /// parsing in the deterministic core.
    /// </summary>
    public static JsonArray CompareDialogueLines(JsonArray expectedNode, JsonArray actualNode)
    {
        var expected = expectedNode.Select(n => Str(n) ?? "").ToList();
        var actual = actualNode.Select(n => Str(n) ?? "").ToList();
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

    /// <summary>
    /// W11 D11 correction (audit P1): merges structured dialogue errors with
    /// host-supplied warning findings (label/secret/semantic/required facts are
    /// computed at the host/agent boundary), sorting warnings by code then quote.
    /// </summary>
    public static JsonArray MergeAdaptationIssues(JsonArray? dialogueIssues, JsonArray? warnings)
    {
        var output = new JsonArray();
        if (dialogueIssues is not null)
            foreach (var issue in dialogueIssues)
                if (issue is not null) output.Add(Clone(issue));
        if (warnings is not null)
        {
            var sorted = warnings.OfType<JsonObject>()
                .OrderBy(w => Str(GetOpt(w, "code").Value) ?? "", StringComparer.Ordinal)
                .ThenBy(w => Str(GetOpt(w, "quote").Value) ?? "", StringComparer.Ordinal)
                .ToList();
            foreach (var warning in sorted) output.Add(Clone(warning));
        }
        return output;
    }
}
