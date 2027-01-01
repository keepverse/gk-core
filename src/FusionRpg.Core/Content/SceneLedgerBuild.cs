using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2q pure scene-ledger builder: selection, contexts, source revisions,
/// dialogue, snapshot deltas, structured raw tags, receipts, knowledge/threads/
/// required facts, F2 journal events, event id dedupe, place/time summary and
/// deterministic digest. Raw reply/text tags are not parsed (D11).
/// </summary>
public static partial class SceneLedgerCore
{
    sealed class TurnInfo
    {
        public JsonNode? Turn { get; init; }
        public double TurnNumber { get; init; }
        public List<SelItem> SelectedEntries { get; } = new();
    }

    public static JsonObject BuildSceneLedger(JsonNode? input)
    {
        var opts = input as JsonObject ?? new JsonObject();
        var turnsInput = opts.ContainsKey("turns") && opts["turns"] is JsonArray ta ? ta : new JsonArray();
        var selection = ResolveSelection(opts, turnsInput);
        var branchId = NullishTrim((opts, "branchId"), (opts, "branch"), (opts, "chatId"));
        var chatId = branchId;
        var gameNode = FirstNonNullNode((opts, "gameId"), (opts, "game"));
        string? gameId = IsNonEmptyStr(gameNode) ? Str(gameNode) : null;
        var stateRevisionDefault = IntegerOrUndefined(GetOpt(opts, "stateRevision").Value, 0) ?? 0;
        var excludedSet = new HashSet<string>(StringComparer.Ordinal);
        void AddSecret(string? value)
        {
            if (IsNonEmptyStr(value is null ? null : JsonValue.Create(value)))
                excludedSet.Add(value!.Trim());
        }
        if (opts.ContainsKey("excluded"))
        {
            if (opts["excluded"] is JsonArray exclArr)
                foreach (var value in exclArr)
                    if (IsNonEmptyStr(value)) excludedSet.Add(Str(value)!.Trim());
            else if (IsNonEmptyStr(opts["excluded"])) excludedSet.Add(Str(opts["excluded"])!.Trim());
        }
        var f2View = ResolveF2View(opts);
        var snapMap = NormalizeMap(GetOpt(opts, "snapshots").Value);
        var sanitizedSnaps = new JsonArray();
        foreach (var value in snapMap.Values)
        {
            var clean = SanitizeSnapshot(value, f2View.PlaceIds);
            if (clean is not null) sanitizedSnaps.Add(clean);
        }
        var resolveActor = ResolveCharacterResolver(sanitizedSnaps, FirstNonNullNode((opts, "people"), (opts, "worldPeople")));

        var turnInfoByNumber = new Dictionary<double, TurnInfo>();
        foreach (var entry in selection.TurnEntries)
        {
            if (!turnInfoByNumber.ContainsKey(entry.TurnNumber))
                turnInfoByNumber[entry.TurnNumber] = new TurnInfo { Turn = entry.Turn, TurnNumber = entry.TurnNumber };
        }
        var selectedTurnNumbers = new List<double>();
        foreach (var item in selection.Selected)
        {
            if (!turnInfoByNumber.TryGetValue(item.TurnNumber, out var info))
                turnInfoByNumber[item.TurnNumber] = info = new TurnInfo { Turn = item.Turn, TurnNumber = item.TurnNumber };
            info.SelectedEntries.Add(item);
            if (!selectedTurnNumbers.Contains(item.TurnNumber)) selectedTurnNumbers.Add(item.TurnNumber);
        }
        selectedTurnNumbers.Sort();
        var selectedEntriesByTurn = new Dictionary<double, List<SelItem>>();
        foreach (var turnNumber in selectedTurnNumbers)
        {
            var entries = turnInfoByNumber[turnNumber].SelectedEntries
                .OrderBy(i => i.OrderIndex)
                .ThenBy(i => i.Key, Comparer<string>.Create(CompareBlockKeys))
                .ToList();
            selectedEntriesByTurn[turnNumber] = entries;
        }

        var afterHits = new Dictionary<double, SceneSnapshotHit>();
        var beforeSnapshots = new Dictionary<double, JsonObject>();
        foreach (var turnNumber in selectedTurnNumbers)
        {
            var info = turnInfoByNumber[turnNumber];
            var entries = selectedEntriesByTurn[turnNumber];
            var extraSources = new JsonArray();
            foreach (var item in entries)
                if (item.Source is not null) extraSources.Add(Clone(item.Source));
            var after = FindSnapshotForTurn(info.Turn, snapMap, extraSources, f2View.PlaceIds);
            if (after is not null) afterHits[turnNumber] = after;
            if (turnInfoByNumber.TryGetValue(turnNumber - 1, out var beforeInfo))
            {
                var before = FindSnapshotForTurn(beforeInfo.Turn, snapMap, new JsonArray(), f2View.PlaceIds);
                if (before is not null) beforeSnapshots[turnNumber - 1] = before.Snapshot;
            }
        }

        long RevisionForTurn(double turnNumber)
        {
            if (afterHits.TryGetValue(turnNumber, out var record) && record is not null
                && record.Snapshot.ContainsKey("stateRevision")
                && IsJsNumberInteger(record.Snapshot["stateRevision"])
                && Num(record.Snapshot["stateRevision"]) is { } rev)
                return (long)rev;
            return (long)stateRevisionDefault;
        }

        SceneLedgerContext MakeCtx(JsonNode? source, double turnNumber)
        {
            var normalized = NormalizeSource(source) ?? new JsonObject { ["message"] = "", ["swipe"] = 0 };
            var ctx = new SceneLedgerContext
            {
                ChatId = chatId,
                MessageId = Str(normalized["message"]) ?? "",
                SwipeIndex = (long)(Num(normalized["swipe"]) ?? 0),
                Revision = RevisionForTurn(turnNumber),
                ResolveActorId = resolveActor,
                AddExcluded = AddSecret,
            };
            if (normalized.ContainsKey("hash") && normalized["hash"] is JsonValue hv && hv.TryGetValue<string>(out var hs))
                ctx.ContentHash = hs;
            return ctx;
        }

        var contexts = new Dictionary<string, SceneLedgerContext>(StringComparer.Ordinal);
        var primaryContextByTurn = new Dictionary<double, SceneLedgerContext>();
        foreach (var turnNumber in selectedTurnNumbers)
        {
            var info = turnInfoByNumber[turnNumber];
            var entries = selectedEntriesByTurn[turnNumber];
            var sources = new List<JsonObject>();
            var seenSource = new HashSet<string>(StringComparer.Ordinal);
            void AddSource(JsonNode? source)
            {
                var normalized = NormalizeSource(source);
                if (normalized is null) return;
                var key = SourceKey(normalized);
                if (!seenSource.Add(key)) return;
                sources.Add(normalized);
            }
            afterHits.TryGetValue(turnNumber, out var snapRecord);
            if (snapRecord is not null) AddSource(snapRecord.Source);
            foreach (var source in TurnSources(info.Turn)) AddSource(source);
            foreach (var item in entries) AddSource(item.Source);
            foreach (var source in sources)
            {
                var ctx = MakeCtx(source, turnNumber);
                ctx.Turn = turnNumber;
                contexts[SourceKey(source)] = ctx;
            }
            JsonObject? primarySource = snapRecord?.Source ?? (sources.Count > 0 ? sources[^1] : null);
            var primary = MakeCtx(primarySource, turnNumber);
            primary.Turn = turnNumber;
            primaryContextByTurn[turnNumber] = primary;
        }

        var sourceRevisions = new JsonArray();
        var seenRevisions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var turnNumber in selectedTurnNumbers)
        {
            var info = turnInfoByNumber[turnNumber];
            var entries = selectedEntriesByTurn[turnNumber];
            var turnRevision = RevisionText(info.Turn);
            var sources = new List<JsonObject>();
            var seenSource = new HashSet<string>(StringComparer.Ordinal);
            void AddSource(JsonNode? source)
            {
                var normalized = NormalizeSource(source);
                if (normalized is null) return;
                var key = SourceKey(normalized);
                if (!seenSource.Add(key)) return;
                sources.Add(normalized);
            }
            foreach (var source in TurnSources(info.Turn)) AddSource(source);
            foreach (var item in entries) AddSource(item.Source);
            foreach (var source in sources)
            {
                var key = SourceKey(source);
                if (!seenRevisions.Add(key)) continue;
                sourceRevisions.Add(new JsonObject
                {
                    ["messageId"] = Str(source["message"]) ?? JsToString(source["message"]),
                    ["swipeIndex"] = Clone(source["swipe"]),
                    ["hash"] = source.ContainsKey("hash") && source["hash"] is JsonValue hv && hv.TryGetValue<string>(out var hs) ? hs : "",
                    ["turnRevision"] = turnRevision,
                });
            }
        }

        var internalEvents = new List<(double Turn, JsonObject Event)>();
        var dialogue = new JsonArray();
        foreach (var turnNumber in selectedTurnNumbers)
        {
            foreach (var item in selectedEntriesByTurn[turnNumber])
            {
                var block = item.Block;
                var speakerName = Str(GetOpt(block, "speaker").Value)?.Trim() ?? "";
                if (speakerName.Length == 0) continue;
                if (block["dialogue"] is not JsonArray dialogueLines) continue;
                var blockQuotes = dialogueLines.Select(n => Str(n)).Where(v => !string.IsNullOrEmpty(v)).Cast<string>().ToList();
                if (blockQuotes.Count == 0) continue;
                var ctx = MakeCtx(item.Source, turnNumber);
                var speakerId = resolveActor(speakerName);
                var baseKey = $"dlg:{ctx.MessageId}:{ctx.SwipeIndex}:{NumberTemplate(turnNumber)}:{item.BlockIndex}";
                for (var quoteIndex = 0; quoteIndex < blockQuotes.Count; quoteIndex++)
                {
                    var eventId = $"{baseKey}:{quoteIndex}";
                    var entry = new JsonObject();
                    if (!string.IsNullOrEmpty(speakerId)) entry["speakerId"] = speakerId;
                    entry["name"] = speakerName;
                    entry["text"] = blockQuotes[quoteIndex];
                    entry["sourceRef"] = MakeSourceRefCore(ctx, "studio", eventId);
                    dialogue.Add(entry);
                }
            }
        }

        JsonObject? latestSnapshot = null;
        foreach (var turnNumber in selectedTurnNumbers)
        {
            if (!afterHits.TryGetValue(turnNumber, out var record) || record is null) continue;
            latestSnapshot = record.Snapshot;
            if (!beforeSnapshots.TryGetValue(turnNumber - 1, out var beforeSnapshot)) continue;
            var descriptors = DiffSnapshots(beforeSnapshot, record.Snapshot, resolveActor);
            var ctx = MakeCtx(record.Source, turnNumber);
            foreach (var descNode in descriptors)
            {
                if (descNode is not JsonObject desc) continue;
                var kind = Str(GetOpt(desc, "kind").Value) ?? "action";
                var owner = kind is "ruleset" or "body" or "inventory" ? "ruleset" : "engine";
                var path = Str(GetOpt(desc, "path").Value) ?? "";
                var id = $"ev:{ctx.MessageId}:{ctx.SwipeIndex}:{owner}:{kind}:{Regex.Replace(path, @"\s+", "_")}";
                var spec = new JsonObject { ["id"] = id, ["kind"] = kind, ["owner"] = owner };
                if (desc.ContainsKey("actorId")) spec["actorId"] = Clone(desc["actorId"]);
                if (desc.ContainsKey("targetIds")) spec["targetIds"] = Clone(desc["targetIds"]);
                if (desc.ContainsKey("before")) spec["before"] = Clone(desc["before"]);
                if (desc.ContainsKey("after")) spec["after"] = Clone(desc["after"]);
                if (desc.ContainsKey("cost")) spec["cost"] = Clone(desc["cost"]);
                if (desc.ContainsKey("outcome")) spec["outcome"] = Clone(desc["outcome"]);
                spec["visibility"] = "public";
                internalEvents.Add((turnNumber, MakeEventCore(ctx, spec)));
            }
        }

        var rawTagMap = NormalizeMap(GetOpt(opts, "rawTags").Value);
        var processedRawKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var turnNumber in selectedTurnNumbers)
        {
            var info = turnInfoByNumber[turnNumber];
            var entries = selectedEntriesByTurn[turnNumber];
            var sources = new List<JsonObject>();
            var seenSource = new HashSet<string>(StringComparer.Ordinal);
            void AddSource(JsonNode? source)
            {
                var normalized = NormalizeSource(source);
                if (normalized is null) return;
                var key = SourceKey(normalized);
                if (!seenSource.Add(key)) return;
                sources.Add(normalized);
            }
            foreach (var source in TurnSources(info.Turn)) AddSource(source);
            foreach (var item in entries) AddSource(item.Source);
            foreach (var source in sources)
            {
                var key = SourceKey(source);
                if (!processedRawKeys.Add(key)) continue;
                if (!rawTagMap.TryGetValue(key, out var raw) || raw is null) continue;
                var ctx = MakeCtx(source, turnNumber);
                var events = ProcessResolvedTags(raw, ctx);
                foreach (var evNode in events)
                    if (evNode is JsonObject evObj) internalEvents.Add((turnNumber, (JsonObject)Clone(evObj)!));
            }
        }

        var receiptItems = FlattenReceipts(GetOpt(opts, "receipts").Value);
        var orderedReceipts = receiptItems
            .OrderBy(item =>
            {
                var idNode = FirstNonNullNode((item.Receipt, "receiptId"), (item.Receipt, "requestId"), (item.Receipt, "messageId"));
                return idNode is null ? "" : JsToString(idNode);
            }, StringComparer.Ordinal)
            .ToList();
        for (var index = 0; index < orderedReceipts.Count; index++)
        {
            var item = orderedReceipts[index];
            var receipt = item.Receipt;
            if (StrictFalse(GetOpt(receipt, "accepted").Value)) continue;
            var resultNode = GetOpt(receipt, "result").Value;
            if (IsNonEmptyStr(resultNode) && (Str(resultNode) ?? "").ToLowerInvariant() == "refused") continue;
            var ctx = ContextForReceipt(receipt, item.KeyHint, contexts, primaryContextByTurn);
            if (ctx is null) continue;
            var keyNode = FirstNonNullNode((receipt, "receiptId"), (receipt, "requestId"));
            var orderKey = keyNode is null ? NumberTemplate(index) : JsToString(keyNode);
            var events = ReceiptEventList(receipt, ctx, orderKey);
            foreach (var evNode in events)
                if (evNode is JsonObject evObj) internalEvents.Add((ctx.Turn ?? 0, (JsonObject)Clone(evObj)!));
        }

        string povHolderId;
        var phNode = GetOpt(opts, "povHolderId").Value;
        if (IsNonEmptyStr(phNode)) povHolderId = Str(phNode)!.Trim();
        else
        {
            var povNode = GetOpt(opts, "pov").Value;
            povHolderId = IsNonEmptyStr(povNode) ? Str(povNode)!.Trim() : "pc";
        }
        var knowledgeChanges = ProcessKnowledge(GetOpt(opts, "knowledge").Value, AddSecret, povHolderId);
        var openThreadIds = ProcessThreads(GetOpt(opts, "threads").Value, AddSecret);
        var requiredFacts = NormalizeRequiredFacts(GetOpt(opts, "requiredFacts").Value);

        if (selectedTurnNumbers.Count > 0 && primaryContextByTurn.TryGetValue(selectedTurnNumbers[^1], out var journalCtx) && f2View.Journal is not null)
        {
            var lastSelectedTurn = selectedTurnNumbers[^1];
            var journal = f2View.Journal;
            var storyRoot = $"ev:{journalCtx.MessageId}:{journalCtx.SwipeIndex}:story";
            if (journal["story"] is JsonArray objectives)
            {
                foreach (var objNode in objectives)
                {
                    if (objNode is not JsonObject objective) continue;
                    var progress = "";
                    if (objective.ContainsKey("progress") && objective["progress"] is JsonObject prog)
                        progress = " " + JsToString(prog["at"]) + "/" + JsToString(prog["goal"]);
                    var done = StrictTrue(GetOpt(objective, "done").Value);
                    var title = Str(GetOpt(objective, "title").Value) ?? "";
                    var outcome = title + (done ? " (done)" : progress.Length > 0 ? $" ({progress.Trim()})" : "");
                    var spec = new JsonObject
                    {
                        ["id"] = $"{storyRoot}:objective:{Str(GetOpt(objective, "flag").Value)}",
                        ["kind"] = "story",
                        ["owner"] = "story",
                        ["after"] = Clone(objective),
                        ["outcome"] = outcome,
                        ["visibility"] = "public",
                    };
                    internalEvents.Add((lastSelectedTurn, MakeEventCore(journalCtx, spec)));
                }
            }
            if (journal["clocks"] is JsonArray clocks)
            {
                foreach (var clockNode in clocks)
                {
                    if (clockNode is not JsonObject clock) continue;
                    var spec = new JsonObject
                    {
                        ["id"] = $"{storyRoot}:clock:{Str(GetOpt(clock, "flag").Value)}",
                        ["kind"] = "story",
                        ["owner"] = "story",
                        ["after"] = Clone(clock),
                        ["outcome"] = $"{Str(GetOpt(clock, "title").Value)} {JsToString(clock["filled"])}/{JsToString(clock["segments"])}{(StrictTrue(GetOpt(clock, "full").Value) ? " (full)" : "")}",
                        ["visibility"] = "public",
                    };
                    internalEvents.Add((lastSelectedTurn, MakeEventCore(journalCtx, spec)));
                }
            }
            if (journal["ending"] is JsonObject ending)
            {
                var spec = new JsonObject
                {
                    ["id"] = $"{storyRoot}:ending:{Str(GetOpt(ending, "id").Value)}",
                    ["kind"] = "story",
                    ["owner"] = "story",
                    ["after"] = Clone(ending),
                    ["outcome"] = $"ending {Str(GetOpt(ending, "title").Value)}",
                    ["visibility"] = "public",
                };
                internalEvents.Add((lastSelectedTurn, MakeEventCore(journalCtx, spec)));
            }
        }

        var sortedEvents = internalEvents
            .OrderBy(x => x.Turn)
            .ThenBy(x => Str(x.Event["sourceRef"] is JsonObject sr ? sr["messageId"] : null) ?? "", StringComparer.Ordinal)
            .ThenBy(x => Str(GetOpt(x.Event, "id").Value) ?? "", StringComparer.Ordinal)
            .ToList();
        var eventsArr = new JsonArray();
        var usedIds = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in sortedEvents)
        {
            var ev = item.Event;
            var id = Str(GetOpt(ev, "id").Value) ?? JsToString(ev["id"]);
            var count = (usedIds.TryGetValue(id, out var prev) ? prev : 0) + 1;
            usedIds[id] = count;
            if (count > 1)
            {
                var nextId = id + "~" + count;
                ev["id"] = nextId;
                if (ev["sourceRef"] is JsonObject sr) sr["eventId"] = nextId;
            }
            eventsArr.Add(ev);
        }

        double fromTurn = selectedTurnNumbers.Count > 0
            ? selectedTurnNumbers[0]
            : (IntegerOrUndefined(GetOpt(opts, "fromTurn").Value, 0) ?? 0);
        double toTurn = selectedTurnNumbers.Count > 0
            ? selectedTurnNumbers[^1]
            : (IntegerOrUndefined(GetOpt(opts, "toTurn").Value, 0) ?? 0);
        string? placeId = IsNonEmptyStr(GetOpt(opts, "placeId").Value) ? Str(opts["placeId"])!.Trim() : null;
        string? timeLabel = IsNonEmptyStr(GetOpt(opts, "timeLabel").Value) ? Str(opts["timeLabel"])!.Trim() : null;
        double? clockMinutes = IntegerOrUndefined(GetOpt(opts, "clockMinutes").Value, 0);
        if (latestSnapshot is not null)
        {
            if (IsNonEmptyStr(GetOpt(latestSnapshot, "placeId").Value))
                placeId = Str(latestSnapshot["placeId"])!.Trim();
            else if (IsNonEmptyStr(GetOpt(latestSnapshot, "location").Value))
            {
                var mapped = f2View.PlaceIdByName(Str(latestSnapshot["location"]));
                if (!string.IsNullOrEmpty(mapped)) placeId = mapped;
            }
            if (IsNonEmptyStr(GetOpt(latestSnapshot, "time").Value)) timeLabel = Str(latestSnapshot["time"]);
            else if (IsNonEmptyStr(GetOpt(latestSnapshot, "date").Value)) timeLabel = Str(latestSnapshot["date"]);
            if (latestSnapshot.ContainsKey("clockMinutes"))
                clockMinutes = Num(latestSnapshot["clockMinutes"]);
            else if (IsNonEmptyStr(GetOpt(latestSnapshot, "time").Value))
            {
                var parsed = ParseClockMinutes(Str(latestSnapshot["time"]));
                clockMinutes = parsed;
            }
        }
        if (string.IsNullOrEmpty(placeId) && f2View.Journal is not null && f2View.Journal["where"] is JsonArray whereList)
        {
            foreach (var nameNode in whereList)
            {
                if (!IsNonEmptyStr(nameNode)) continue;
                var mapped = f2View.PlaceIdByName(Str(nameNode));
                if (!string.IsNullOrEmpty(mapped)) { placeId = mapped; break; }
            }
        }
        string? povName = IsNonEmptyStr(GetOpt(opts, "povName").Value) ? Str(opts["povName"])!.Trim() : null;
        List<string>? omittedInput = null;
        if (opts.ContainsKey("omitted") && opts["omitted"] is JsonArray omittedArr)
        {
            omittedInput = new List<string>();
            foreach (var value in omittedArr)
                if (IsNonEmptyStr(value)) omittedInput.Add(Str(value)!.Trim());
        }

        var ledger = new JsonObject { ["schemaVersion"] = 1 };
        if (gameId is not null) ledger["gameId"] = gameId;
        ledger["chatId"] = chatId;
        ledger["branchId"] = branchId;
        ledger["fromTurn"] = NumNode(fromTurn);
        ledger["toTurn"] = NumNode(toTurn);
        ledger["povHolderId"] = povHolderId;
        if (povName is not null) ledger["povName"] = povName;
        if (!string.IsNullOrEmpty(placeId)) ledger["placeId"] = placeId;
        if (clockMinutes.HasValue) ledger["clockMinutes"] = NumNode(clockMinutes.Value);
        if (!string.IsNullOrEmpty(timeLabel)) ledger["timeLabel"] = timeLabel;
        ledger["sourceRevisions"] = sourceRevisions;
        ledger["events"] = eventsArr;
        ledger["dialogue"] = dialogue;
        if (knowledgeChanges.Count > 0) ledger["knowledgeChanges"] = knowledgeChanges;
        if (openThreadIds.Count > 0) ledger["openThreadIds"] = openThreadIds;
        if (requiredFacts.Count > 0) ledger["requiredFacts"] = requiredFacts;
        var excludedArr = new JsonArray();
        var excludedList = excludedSet.ToList();
        excludedList.Sort(StringComparer.Ordinal);
        foreach (var secret in excludedList) excludedArr.Add(secret);
        ledger["excluded"] = excludedArr;
        if (omittedInput is not null && omittedInput.Count > 0)
            ledger["omitted"] = new JsonArray(omittedInput.Select(s => (JsonNode?)s).ToArray());
        ledger["digest"] = LedgerDigest(ledger);
        return ledger;
    }
}
