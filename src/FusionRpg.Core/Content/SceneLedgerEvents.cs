using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

public sealed class SceneLedgerContext
{
    public string ChatId { get; set; } = "";
    public string MessageId { get; set; } = "";
    public long SwipeIndex { get; set; }
    public long Revision { get; set; }
    public string? ContentHash { get; set; }
    public Func<string, string?>? ResolveActorId { get; set; }
    public Action<string>? AddExcluded { get; set; }
    public double? Turn { get; set; }
    public SceneLedgerContext WithRevision(long revision) => new()
    {
        ChatId = ChatId,
        MessageId = MessageId,
        SwipeIndex = SwipeIndex,
        Revision = revision,
        ContentHash = ContentHash,
        ResolveActorId = ResolveActorId,
        AddExcluded = AddExcluded,
        Turn = Turn,
    };
}

/// <summary>
/// W11 T11.2o pure scene-ledger structured event and tag processors: event
/// building/sanitizing normalized cost/currency, inventory/check/story/sheet/
/// clock structured tags, and resolved-tag dispatch. Raw reply/text tag parsing
/// is DROP per D11: string/reply/text inputs return no events.
/// </summary>
public static partial class SceneLedgerCore
{
    static readonly HashSet<string> EventKindSet = new(StringComparer.Ordinal)
    {
        "time", "move", "ruleset", "inventory", "fight", "action", "check", "story", "body", "econ",
    };
    static readonly HashSet<string> EventOwnerSet = new(StringComparer.Ordinal)
    {
        "studio", "ruleset", "engine", "story",
    };

    static Opt SanitizePlain(JsonNode? value, int depth = 0)
    {
        if (value is null) return new Opt(true, null);
        if (value is JsonValue) return new Opt(true, Clone(value));
        if (depth > 6) return new Opt(false, null);
        if (value is JsonArray arr)
        {
            var output = new JsonArray();
            foreach (var item in arr)
            {
                var clean = SanitizePlain(item, depth + 1);
                if (clean.Exists) output.Add(Clone(clean.Value));
            }
            return new Opt(true, output);
        }
        if (value is JsonObject obj)
        {
            var output = new JsonObject();
            foreach (var key in obj.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal))
            {
                var clean = SanitizePlain(obj[key], depth + 1);
                if (clean.Exists) output[key] = Clone(clean.Value);
            }
            return new Opt(true, output);
        }
        return new Opt(false, null);
    }

    static JsonNode? FirstNonNullNode(params (JsonObject? Obj, string Key)[] candidates)
    {
        foreach (var (obj, key) in candidates)
        {
            if (obj is null || !obj.ContainsKey(key) || obj[key] is null) continue;
            return obj[key];
        }
        return null;
    }
    static string NullishTrim(params (JsonObject? Obj, string Key)[] candidates)
    {
        foreach (var (obj, key) in candidates)
        {
            if (obj is null || !obj.ContainsKey(key) || obj[key] is null) continue;
            return Str(obj[key])?.Trim() ?? "";
        }
        return "";
    }
    static string JsRawString(JsonNode? node) => JsToString(node);
    static JsonNode NumNode(double value) => JsonValue.Create(value);
    static bool StrictTrue(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    static bool StrictFalse(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && !b;
    static bool StrictStringEq(JsonNode? node, string text) => node is JsonValue v && v.TryGetValue<string>(out var s) && s == text;

    static JsonNode? NormalizeCostNode(JsonNode? costNode)
    {
        if (costNode is not JsonObject cost) return null;
        var output = new JsonObject();
        var minutes = NumberOrUndefined(GetOpt(cost, "minutes").Value);
        if (minutes.HasValue && minutes.Value > 0) output["minutes"] = NumNode(minutes.Value);
        if (cost.ContainsKey("items") && cost["items"] is JsonArray items)
        {
            var rows = new JsonArray();
            foreach (var itemNode in items)
            {
                if (itemNode is not JsonObject item) continue;
                var refText = NullishTrim((item, "ref"), (item, "item"), (item, "id"));
                var count = NumberOrUndefined(GetOpt(item, "count").Value);
                if (refText.Length == 0 || !count.HasValue || count.Value < 0) continue;
                rows.Add(new JsonObject { ["ref"] = refText, ["count"] = NumNode(count.Value) });
            }
            if (rows.Count > 0) output["items"] = rows;
        }
        if (cost.ContainsKey("currency") && cost["currency"] is JsonArray currency)
        {
            var rows = new JsonArray();
            foreach (var itemNode in currency)
            {
                if (itemNode is not JsonObject item) continue;
                var unit = Str(GetOpt(item, "unit").Value)?.Trim() ?? "";
                var amount = NumberOrUndefined(GetOpt(item, "amount").Value);
                if (unit.Length == 0 || !amount.HasValue) continue;
                rows.Add(new JsonObject { ["unit"] = unit, ["amount"] = NumNode(amount.Value) });
            }
            if (rows.Count > 0) output["currency"] = rows;
        }
        return output.Count > 0 ? output : null;
    }
    public static JsonNode? NormalizeCost(JsonNode? costNode) => NormalizeCostNode(costNode);
    public static bool HasCost(JsonNode? cost) => cost is JsonObject obj && obj.Count > 0;

    static JsonArray? ParseCurrencyArray(string? price)
    {
        if (price is null) return null;
        var match = Regex.Match(price, @"^\s*(\d+(?:[.,]\d+)?)\s*(.*?)\s*$");
        if (!match.Success) return null;
        var amountText = match.Groups[1].Value.Replace(',', '.');
        if (!double.TryParse(amountText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount) || !double.IsFinite(amount))
            return null;
        var unitRaw = match.Groups[2].Value;
        var unit = (unitRaw.Length > 0 ? unitRaw : "coin").Trim();
        return new JsonArray(new JsonObject { ["unit"] = unit, ["amount"] = NumNode(amount) });
    }
    public static JsonArray? ParseCurrency(JsonNode? priceNode) => ParseCurrencyArray(Str(priceNode));

    static JsonObject MakeSourceRefCore(SceneLedgerContext ctx, string owner, string? eventId, double? revisionArg = null)
    {
        var rev = revisionArg.HasValue && Math.Floor(revisionArg.Value) == revisionArg.Value
            && Math.Abs(revisionArg.Value) <= 9007199254740991 ? (long)revisionArg.Value : ctx.Revision;
        var source = new JsonObject
        {
            ["chatId"] = ctx.ChatId,
            ["messageId"] = ctx.MessageId,
            ["swipeIndex"] = ctx.SwipeIndex,
            ["owner"] = owner,
        };
        if (!string.IsNullOrEmpty(eventId)) source["eventId"] = eventId;
        source["revision"] = rev;
        if (ctx.ContentHash is not null) source["contentHash"] = ctx.ContentHash;
        return source;
    }
    public static JsonObject MakeSourceRef(SceneLedgerContext ctx, string owner, string? eventId, double? revision = null) =>
        MakeSourceRefCore(ctx, owner, eventId, revision);

    static JsonArray? NormalizeTargetIdsNode(JsonNode? value)
    {
        if (value is not JsonArray arr) return null;
        var values = arr.Select(item => Str(item) ?? "").ToList();
        var sorted = UniqSorted(values);
        if (sorted.Count == 0) return null;
        return new JsonArray(sorted.Select(v => (JsonNode?)v).ToArray());
    }
    public static JsonArray? NormalizeTargetIds(JsonNode? value) => NormalizeTargetIdsNode(value);

    static JsonObject MakeEventCore(SceneLedgerContext ctx, JsonObject spec)
    {
        var rawKind = Str(GetOpt(spec, "kind").Value);
        var kind = rawKind is not null && EventKindSet.Contains(rawKind) ? rawKind : "action";
        var rawOwner = Str(GetOpt(spec, "owner").Value);
        var owner = rawOwner is not null && EventOwnerSet.Contains(rawOwner) ? rawOwner : "ruleset";
        var idOpt = GetOpt(spec, "id");
        string? eventId = null;
        if (idOpt.Exists && idOpt.Value is not null)
        {
            var s = JsToString(idOpt.Value);
            eventId = s.Length > 0 ? s : null;
        }
        double? revision = null;
        var revOpt = GetOpt(spec, "revision");
        if (revOpt.Exists && Num(revOpt.Value) is { } rv && Math.Floor(rv) == rv) revision = rv;
        var sourceRef = MakeSourceRefCore(ctx, owner, eventId, revision);
        var ev = new JsonObject();
        if (idOpt.Exists) ev["id"] = Clone(idOpt.Value);
        ev["kind"] = kind;
        ev["sourceRef"] = sourceRef;
        var actorOpt = GetOpt(spec, "actorId");
        if (IsNonEmptyStr(actorOpt.Value)) ev["actorId"] = Str(actorOpt.Value)!.Trim();
        var targetIds = NormalizeTargetIdsNode(GetOpt(spec, "targetIds").Value);
        if (targetIds is not null) ev["targetIds"] = targetIds;
        var beforeOpt = GetOpt(spec, "before");
        if (beforeOpt.Exists)
        {
            var cleaned = SanitizePlain(beforeOpt.Value);
            if (cleaned.Exists) ev["before"] = Clone(cleaned.Value);
        }
        var afterOpt = GetOpt(spec, "after");
        if (afterOpt.Exists)
        {
            var cleaned = SanitizePlain(afterOpt.Value);
            if (cleaned.Exists) ev["after"] = Clone(cleaned.Value);
        }
        var costOpt = GetOpt(spec, "cost");
        if (costOpt.Value is JsonObject)
        {
            var cost = NormalizeCostNode(costOpt.Value);
            if (cost is not null) ev["cost"] = cost;
        }
        var outcomeOpt = GetOpt(spec, "outcome");
        if (IsNonEmptyStr(outcomeOpt.Value)) ev["outcome"] = Str(outcomeOpt.Value)!.Trim();
        var visibility = Str(GetOpt(spec, "visibility").Value);
        ev["visibility"] = visibility is "excluded" or "gm" or "secret" ? "excluded"
            : visibility == "pov" ? "pov" : "public";
        return ev;
    }
    public static JsonObject MakeEvent(SceneLedgerContext ctx, JsonObject spec) => MakeEventCore(ctx, spec);

    static string? ActorForWhoCore(JsonNode? who, SceneLedgerContext ctx)
    {
        if (IsNonEmptyStr(who))
        {
            var result = ctx.ResolveActorId?.Invoke(Str(who)!);
            return string.IsNullOrEmpty(result) ? null : result;
        }
        return "pc";
    }
    public static string? ActorForWho(JsonNode? who, SceneLedgerContext ctx) => ActorForWhoCore(who, ctx);

    static JsonObject? EventSpec(JsonObject? after = null, string? actorId = null, JsonNode? targetIds = null,
        Opt? before = null, Opt? afterOpt = null, JsonNode? cost = null, string? outcome = null, string visibility = "public")
    {
        var spec = new JsonObject();
        return spec;
    }
    static JsonObject BuildEventSpec(string id, string kind, string owner, string? actorId,
        JsonNode? after, JsonNode? cost, string outcome, string visibility = "public", Opt? beforeOpt = null)
    {
        var spec = new JsonObject { ["id"] = id, ["kind"] = kind, ["owner"] = owner };
        if (!string.IsNullOrEmpty(actorId)) spec["actorId"] = actorId;
        if (beforeOpt is { Exists: true } bo) spec["before"] = Clone(bo.Value);
        if (after is not null) spec["after"] = Clone(after);
        if (cost is not null) spec["cost"] = Clone(cost);
        spec["outcome"] = outcome;
        spec["visibility"] = visibility;
        return spec;
    }

    public static JsonObject? ProcessInventoryTag(JsonObject? tag, SceneLedgerContext ctx, string tagId)
    {
        if (tag is null) return null;
        if (StrictFalse(GetOpt(tag, "ok").Value)) return null;
        var result = (Str(GetOpt(tag, "result").Value) ?? "").Trim().ToLowerInvariant();
        if (result.Length > 0 && result != "ok") return null;
        if (!StrictTrue(GetOpt(tag, "ok").Value) && result != "ok") return null;
        var action = (Str(GetOpt(tag, "action").Value) ?? "").Trim().ToLowerInvariant();
        var item = NullishTrim((tag, "item"), (tag, "name"));
        if (action.Length == 0 || item.Length == 0) return null;
        var countRaw = NumberOrUndefined(GetOpt(tag, "count").Value);
        var count = countRaw.HasValue && countRaw.Value >= 0 ? countRaw.Value : 1;
        var now = IntegerOrUndefined(GetOpt(tag, "now").Value, 0);
        var econ = action is "buy" or "sell" or "pay" or "earn" or "inspect";
        var kind = econ ? "econ" : "inventory";
        var after = new JsonObject
        {
            ["action"] = action,
            ["item"] = item,
            ["count"] = NumNode(count),
        };
        if (now.HasValue) after["now"] = NumNode(now.Value);
        foreach (var field in new[] { "who", "to", "price", "seller", "stock", "revealed", "found", "note" })
        {
            var opt = GetOpt(tag, field);
            if (!opt.Exists || opt.Value is null) continue;
            if (opt.Value is JsonValue sv && sv.TryGetValue<string>(out var s) && s == "") continue;
            var clean = SanitizePlain(opt.Value);
            if (clean.Exists) after[field] = Clone(clean.Value);
        }
        JsonObject? cost = null;
        if (action is "remove" or "use" or "give" or "sell" or "take")
            cost = new JsonObject
            {
                ["items"] = new JsonArray(new JsonObject { ["ref"] = item, ["count"] = NumNode(count) }),
            };
        var priceNode = GetOpt(tag, "price").Value;
        var priceString = Str(priceNode);
        if (action is "buy" or "pay" && IsNonEmptyStr(priceNode))
        {
            var currency = ParseCurrencyArray(priceString);
            if (currency is not null)
            {
                if (cost is null) cost = new JsonObject { ["currency"] = currency };
                else cost["currency"] = currency;
            }
        }
        string outcome;
        var priceNonEmpty = IsNonEmptyStr(priceNode);
        var priceText = priceNonEmpty ? priceString!.Trim() : "";
        var nowText = now.HasValue ? $" (now {NumberTemplate(now.Value)})" : "";
        var nowPlain = now.HasValue ? $" now {NumberTemplate(now.Value)}" : "";
        if (action is "remove" or "use" or "give" or "sell" or "take")
        {
            outcome = $"{action} {item} -{NumberTemplate(count)}{nowText}{(priceNonEmpty ? $" price {priceText}" : "")}";
        }
        else if (action == "buy")
        {
            outcome = $"buy {item} ×{NumberTemplate(count)}{(priceNonEmpty ? $" ({priceText})" : "")}{nowPlain}";
        }
        else if (action is "pay" or "earn")
        {
            var priceTruthy = Truthy(priceNode);
            outcome = $"{action} {(priceNonEmpty ? priceText : item)}{(priceTruthy ? "" : $" ×{NumberTemplate(count)}")}{nowPlain}";
        }
        else if (action == "inspect")
        {
            var foundNode = GetOpt(tag, "found").Value;
            var sellerNode = GetOpt(tag, "seller").Value;
            outcome = $"inspect {item}{(IsNonEmptyStr(foundNode) ? $" → {Str(foundNode)!.Trim()}" : "")}{(IsNonEmptyStr(sellerNode) ? $" ({Str(sellerNode)!.Trim()})" : "")}";
        }
        else
        {
            outcome = $"{action} {item} +{NumberTemplate(count)}{nowText}";
        }
        var actorId = ActorForWhoCore(GetOpt(tag, "who").Value, ctx);
        var id = $"ev:{ctx.MessageId}:{ctx.SwipeIndex}:{kind}:{tagId}";
        var spec = BuildEventSpec(id, kind, "ruleset", actorId, after, cost, outcome);
        return MakeEventCore(ctx, spec);
    }

    static JsonArray ParseRollsNode(JsonNode? value)
    {
        var output = new JsonArray();
        void AddNum(JsonNode? node)
        {
            var n = NumberOrUndefined(node);
            if (n.HasValue) output.Add(NumNode(n.Value));
        }
        if (value is JsonArray arr)
        {
            foreach (var item in arr) AddNum(item);
            return output;
        }
        if (value is JsonValue sv && sv.TryGetValue<string>(out var text))
        {
            foreach (var part in Regex.Split(text, @"[|,;]")) AddNum(JsonValue.Create(part));
            return output;
        }
        AddNum(value);
        return output;
    }
    public static JsonArray ParseRolls(JsonNode? value) => ParseRollsNode(value);

    static JsonObject? ProcessCheckTagCore(JsonObject? tag, SceneLedgerContext ctx, string tagId, bool requireResolvedResult)
    {
        if (tag is null) return null;
        if (StrictFalse(GetOpt(tag, "ok").Value)) return null;
        var resultObj = tag.ContainsKey("resolvedResult") && tag["resolvedResult"] is JsonObject ro ? ro : null;
        bool HasKey(JsonObject obj, string key) => obj.ContainsKey(key);
        var hasExplicitOutcome = HasKey(tag, "result") || HasKey(tag, "outcome") || HasKey(tag, "success")
            || (resultObj is not null && (HasKey(resultObj, "result") || HasKey(resultObj, "outcome") || HasKey(resultObj, "success")));
        if (requireResolvedResult && resultObj is null && !StrictTrue(GetOpt(tag, "ok").Value)
            && !StrictTrue(GetOpt(tag, "resolved").Value) && !hasExplicitOutcome) return null;
        var data = resultObj ?? tag;
        var skill = NullishTrim((data, "skill"), (tag, "skill"));
        if (skill.Length == 0) return null;
        var dc = NumberOrUndefined(FirstNonNullNode((data, "dc"), (tag, "dc")));
        var total = NumberOrUndefined(FirstNonNullNode((data, "total"), (tag, "total")));
        var modifier = NumberOrUndefined(FirstNonNullNode((data, "modifier"), (tag, "modifier")));
        var usedRoll = NumberOrUndefined(FirstNonNullNode((data, "usedRoll"), (data, "used"), (tag, "used"), (tag, "usedRoll")));
        var rolls = ParseRollsNode(FirstNonNullNode((data, "rolls"), (tag, "rolls")));
        // outcomeLabel chain: data.result ?? data.outcome ?? tag.result ?? tag.outcome ?? (tag.success !== undefined ? tag.success : data.success)
        JsonNode? labelNode = FirstNonNullNode((data, "result"), (data, "outcome"), (tag, "result"), (tag, "outcome"));
        if (labelNode is null)
        {
            if (tag.ContainsKey("success")) labelNode = tag["success"];
            else if (data.ContainsKey("success")) labelNode = data["success"];
        }
        if (labelNode is JsonValue lv && lv.TryGetValue<bool>(out var lb))
            labelNode = JsonValue.Create(lb ? "success" : "failure");
        bool LabelEmpty(JsonNode? node) => node is null || (node is JsonValue sv2 && sv2.TryGetValue<string>(out var ss) && ss == "");
        if (LabelEmpty(labelNode))
        {
            var successNode = FirstNonNullNode((data, "success"), (tag, "success"));
            if (successNode is JsonValue suv && suv.TryGetValue<bool>(out var sb))
                labelNode = JsonValue.Create(sb ? "success" : "failure");
        }
        if (LabelEmpty(labelNode) && total.HasValue && dc.HasValue)
            labelNode = JsonValue.Create(total.Value >= dc.Value ? "success" : "failure");
        if (LabelEmpty(labelNode)) return null;
        var outcomeLabel = JsToString(labelNode);
        if (outcomeLabel.ToLowerInvariant() == "refused") return null;
        var after = new JsonObject
        {
            ["skill"] = skill,
        };
        if (dc.HasValue) after["dc"] = NumNode(dc.Value);
        if (total.HasValue) after["total"] = NumNode(total.Value);
        after["result"] = outcomeLabel;
        if (rolls.Count > 0) after["rolls"] = rolls;
        if (usedRoll.HasValue) after["usedRoll"] = NumNode(usedRoll.Value);
        if (modifier.HasValue) after["modifier"] = NumNode(modifier.Value);
        var resolutionNode = FirstNonNullNode((data, "resolution"), (tag, "resolution"));
        if (IsNonEmptyStr(resolutionNode)) after["resolution"] = JsToString(resolutionNode);
        var diceNode = FirstNonNullNode((data, "dice"), (tag, "dice"));
        if (IsNonEmptyStr(diceNode)) after["dice"] = JsToString(diceNode);
        var minutes = NumberOrUndefined(FirstNonNullNode((tag, "minutes"), (data, "minutes")));
        JsonNode? cost = minutes.HasValue && minutes.Value > 0 ? new JsonObject { ["minutes"] = NumNode(minutes.Value) } : null;
        var actorId = ActorForWhoCore(FirstNonNullNode((data, "who"), (tag, "who")), ctx);
        var id = $"ev:{ctx.MessageId}:{ctx.SwipeIndex}:check:{tagId}";
        var before = new JsonObject { ["skill"] = skill };
        if (dc.HasValue) before["dc"] = NumNode(dc.Value);
        var outcome = $"{skill} {outcomeLabel}{(dc.HasValue ? $" (dc {FormatValue(NumNode(dc.Value))})" : "")}";
        var spec = new JsonObject { ["id"] = id, ["kind"] = "check", ["owner"] = "ruleset" };
        if (!string.IsNullOrEmpty(actorId)) spec["actorId"] = actorId;
        spec["before"] = before;
        spec["after"] = after;
        if (cost is not null) spec["cost"] = cost;
        spec["outcome"] = outcome;
        spec["visibility"] = "public";
        return MakeEventCore(ctx, spec);
    }
    public static JsonObject? ProcessCheckTag(JsonObject? tag, SceneLedgerContext ctx, string tagId, bool requireResolvedResult = false) =>
        ProcessCheckTagCore(tag, ctx, tagId, requireResolvedResult);

    static JsonObject? ProcessStoryEntryCore(JsonObject? entry, SceneLedgerContext ctx, string tagId, bool requireOk)
    {
        if (entry is null) return null;
        if (StrictFalse(GetOpt(entry, "ok").Value)) return null;
        var resultText = GetOpt(entry, "result").Value;
        if (IsNonEmptyStr(resultText) && (Str(resultText) ?? "").ToLowerInvariant() != "ok") return null;
        if (requireOk && (Str(resultText)?.ToLowerInvariant() != "ok") && StrictTrue(GetOpt(entry, "requireOkResult").Value)) return null;
        var after = new JsonObject();
        var eventNode = GetOpt(entry, "event").Value;
        if (IsNonEmptyStr(eventNode)) after["event"] = Str(eventNode)!.Trim();
        var setOpt = GetOpt(entry, "set");
        if (setOpt.Value is JsonArray setArr)
        {
            var arr = new JsonArray();
            foreach (var pairNode in setArr)
            {
                if (pairNode is JsonArray pair)
                {
                    var first = pair.Count > 0 ? JsToString(pair[0]) : "undefined";
                    var secondClean = pair.Count > 1 ? SanitizePlain(pair[1]) : new Opt(false, null);
                    var pairOut = new JsonArray(first);
                    if (secondClean.Exists) pairOut.Add(Clone(secondClean.Value));
                    arr.Add(pairOut);
                }
                else arr.Add(Clone(pairNode));
            }
            after["set"] = arr;
        }
        else if (setOpt.Value is JsonObject setObj)
        {
            var arr = new JsonArray();
            foreach (var key in setObj.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal))
            {
                var clean = SanitizePlain(setObj[key]);
                arr.Add(new JsonArray(key, clean.Exists ? Clone(clean.Value) : null));
            }
            after["set"] = arr;
        }
        var showOpt = GetOpt(entry, "show");
        if (showOpt.Value is JsonArray showArr)
        {
            var arr = new JsonArray();
            foreach (var item in showArr) arr.Add(JsToString(item));
            after["show"] = arr;
        }
        else if (IsNonEmptyStr(showOpt.Value))
        {
            var parts = Str(showOpt.Value)!.Split(';').Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
            if (parts.Count > 0) after["show"] = new JsonArray(parts.Select(v => (JsonNode?)v).ToArray());
        }
        foreach (var field in new[] { "fight", "ending", "music", "spend", "held", "by" })
        {
            var opt = GetOpt(entry, field);
            if (!opt.Exists || opt.Value is null) continue;
            if (opt.Value is JsonValue sv && sv.TryGetValue<string>(out var s) && s == "") continue;
            var clean = SanitizePlain(opt.Value);
            if (clean.Exists) after[field] = Clone(clean.Value);
        }
        foreach (var field in new[] { "seasons", "acts", "exposure" })
        {
            var opt = GetOpt(entry, field);
            if (!opt.Exists || opt.Value is null) continue;
            var clean = SanitizePlain(opt.Value);
            if (clean.Exists) after[field] = Clone(clean.Value);
        }
        if (after.Count == 0) return null;
        var partsList = new List<string>();
        if (IsNonEmptyStr(GetOpt(after, "event").Value)) partsList.Add("event " + Str(after["event"]));
        if (GetOpt(after, "set") is { Exists: true, Value: JsonNode setNode } && Truthy(setNode))
        {
            var pairs = new List<string>();
            if (setNode is JsonArray sa)
            {
                foreach (var pairNode in sa)
                {
                    if (pairNode is JsonArray pair)
                    {
                        var key = pair.Count > 0 ? JsToString(pair[0]) : "";
                        var valueText = pair.Count > 1 ? FormatValue(pair[1]) : "—";
                        pairs.Add($"{key}={valueText}");
                    }
                    else if (pairNode is JsonValue sv3 && sv3.TryGetValue<string>(out var str))
                    {
                        var key = str.Length > 0 ? str[..1] : "undefined";
                        var valueText = str.Length > 1 ? FormatValue(JsonValue.Create(str.Substring(1, 1))) : "—";
                        pairs.Add($"{key}={valueText}");
                    }
                }
            }
            partsList.Add("set " + string.Join(";", pairs));
        }
        if (after.ContainsKey("show") && after["show"] is JsonArray showList && showList.Count > 0)
            partsList.Add("show " + string.Join(",", showList.Select(x => JsToString(x))));
        foreach (var field in new[] { "fight", "ending", "music", "spend", "held" })
        {
            var opt = GetOpt(after, field);
            if (opt.Exists) partsList.Add($"{field} {FormatValue(opt.Value)}");
        }
        var id = $"ev:{ctx.MessageId}:{ctx.SwipeIndex}:story:{tagId}";
        var spec = new JsonObject
        {
            ["id"] = id,
            ["kind"] = "story",
            ["owner"] = "story",
            ["after"] = after,
            ["outcome"] = partsList.Count > 0 ? string.Join("; ", partsList) : "story changed",
            ["visibility"] = "public",
        };
        return MakeEventCore(ctx, spec);
    }
    public static JsonObject? ProcessStoryEntry(JsonObject? entry, SceneLedgerContext ctx, string tagId, bool requireOk = false) =>
        ProcessStoryEntryCore(entry, ctx, tagId, requireOk);

    static JsonObject? ProcessSheetTagCore(JsonObject? tag, SceneLedgerContext ctx, string tagId, bool fromRaw)
    {
        if (tag is null) return null;
        if (StrictFalse(GetOpt(tag, "ok").Value)) return null;
        var resultOpt = GetOpt(tag, "result");
        if (IsNonEmptyStr(resultOpt.Value) && (Str(resultOpt.Value) ?? "").ToLowerInvariant() != "ok") return null;
        if (!fromRaw)
        {
            if (!Truthy(GetOpt(tag, "ok").Value) && !StrictStringEq(resultOpt.Value, "ok")) return null;
        }
        else
        {
            if ((Str(resultOpt.Value) ?? "").Trim().ToLowerInvariant() != "ok") return null;
        }
        var op = NullishTrim((tag, "op"), (tag, "name"), (tag, "command"));
        var after = new JsonObject();
        foreach (var field in new[] { "sheet", "who", "now", "summary", "op" })
        {
            var node = GetOpt(tag, field).Value;
            if (IsNonEmptyStr(node)) after[field] = Str(node)!.Trim();
        }
        if (after.Count == 0) return null;
        string? afterNow = Str(after["now"]);
        string text = afterNow ?? Str(after["summary"]) ?? Str(after["op"]) ?? "sheet changed";
        var outcome = op == "rest" && IsNonEmptyStr(after["now"]) ? $"rest {afterNow}" : text;
        var minutesSource = (afterNow ?? "") + " " + (Str(after["summary"]) ?? "");
        var match = Regex.Match(minutesSource, @"(\d+)\s*(?:m|min|mins|minutes?|phút)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        double? minutes = null;
        if (match.Success && double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)) minutes = parsed;
        JsonNode? cost = minutes.HasValue && minutes.Value > 0 ? new JsonObject { ["minutes"] = NumNode(minutes.Value) } : null;
        var actorId = ActorForWhoCore(FirstNonNullNode((tag, "who"), (after, "who")), ctx);
        var kind = op == "rest" ? "action" : "ruleset";
        var id = $"ev:{ctx.MessageId}:{ctx.SwipeIndex}:{kind}:{tagId}";
        var spec = new JsonObject { ["id"] = id, ["kind"] = kind, ["owner"] = "ruleset" };
        if (!string.IsNullOrEmpty(actorId)) spec["actorId"] = actorId;
        spec["after"] = after;
        if (cost is not null) spec["cost"] = cost;
        spec["outcome"] = outcome;
        spec["visibility"] = "public";
        return MakeEventCore(ctx, spec);
    }
    public static JsonObject? ProcessSheetTag(JsonObject? tag, SceneLedgerContext ctx, string tagId, bool fromRaw = false) =>
        ProcessSheetTagCore(tag, ctx, tagId, fromRaw);

    static JsonObject? ProcessClockTagCore(JsonObject? tag, SceneLedgerContext ctx, string tagId, bool fromRaw)
    {
        if (tag is null) return null;
        if (StrictFalse(GetOpt(tag, "ok").Value)) return null;
        var resultNode = GetOpt(tag, "result").Value;
        if (fromRaw && (Str(resultNode) ?? "").Trim().ToLowerInvariant() != "ok") return null;
        if (!fromRaw && IsNonEmptyStr(resultNode) && (Str(resultNode) ?? "").ToLowerInvariant() != "ok") return null;
        if (!fromRaw && !StrictTrue(GetOpt(tag, "ok").Value) && !StrictStringEq(resultNode, "ok")) return null;
        var name = NullishTrim((tag, "name"), (tag, "clock"));
        if (name.Length == 0) return null;
        var after = new JsonObject { ["name"] = name };
        foreach (var field in new[] { "op", "tick", "size", "clear", "now", "filled" })
        {
            var opt = GetOpt(tag, field);
            if (!opt.Exists || opt.Value is null) continue;
            if (opt.Value is JsonValue sv && sv.TryGetValue<string>(out var s) && s == "") continue;
            var clean = SanitizePlain(opt.Value);
            if (clean.Exists) after[field] = Clone(clean.Value);
        }
        var outcome = $"clock {name}";
        var nowOpt = GetOpt(tag, "now");
        if (IsNonEmptyStr(nowOpt.Value)) outcome += " " + Str(nowOpt.Value)!.Trim();
        else if (GetOpt(tag, "filled").Exists && GetOpt(tag, "size").Exists)
            outcome += $" {FormatValue(GetOpt(tag, "filled").Value)}/{FormatValue(GetOpt(tag, "size").Value)}";
        else if (IsNonEmptyStr(GetOpt(tag, "op").Value)) outcome += " " + Str(GetOpt(tag, "op").Value)!.Trim();
        var id = $"ev:{ctx.MessageId}:{ctx.SwipeIndex}:ruleset:{tagId}";
        var spec = new JsonObject
        {
            ["id"] = id,
            ["kind"] = "ruleset",
            ["owner"] = "ruleset",
            ["after"] = after,
            ["outcome"] = outcome,
            ["visibility"] = "public",
        };
        return MakeEventCore(ctx, spec);
    }
    public static JsonObject? ProcessClockTag(JsonObject? tag, SceneLedgerContext ctx, string tagId, bool fromRaw = false) =>
        ProcessClockTagCore(tag, ctx, tagId, fromRaw);

    public static JsonArray ProcessResolvedTags(JsonNode? value, SceneLedgerContext ctx)
    {
        var events = new JsonArray();
        void Push(JsonNode? ev) { if (ev is not null) events.Add(ev); }
        if (IsNonEmptyStr(value))
        {
            // D11: raw reply/text tags are never parsed in the deterministic core.
            return events;
        }
        if (value is JsonArray arr)
        {
            for (var index = 0; index < arr.Count; index++)
            {
                if (arr[index] is not JsonObject item) continue;
                var kindHint = NullishTrim((item, "tag"), (item, "type"), (item, "kind"), (item, "tagName")).ToLowerInvariant();
                if (kindHint == "inventory" || (item.ContainsKey("item") && item.ContainsKey("action")))
                {
                    if (StrictTrue(GetOpt(item, "ok").Value) || StrictStringEq(GetOpt(item, "result").Value, "ok"))
                        Push(ProcessInventoryTag(item, ctx, $"inventory:{index}"));
                }
                else if (kindHint == "skill_check" || kindHint == "skill-check" || item.ContainsKey("resolvedResult")
                    || (item.ContainsKey("skill") && (item.ContainsKey("dc") || item.ContainsKey("result"))))
                {
                    Push(ProcessCheckTagCore(item, ctx, $"check:{index}", false));
                }
                else if (kindHint == "story" || Truthy(GetOpt(item, "set").Value) || Truthy(GetOpt(item, "show").Value) || Truthy(GetOpt(item, "event").Value))
                {
                    Push(ProcessStoryEntryCore(item, ctx, $"story:{index}", false));
                }
                else if (kindHint == "sheet" || Truthy(GetOpt(item, "op").Value)
                    || ((item.ContainsKey("summary") || item.ContainsKey("now")) && item.ContainsKey("ok") && !item.ContainsKey("size") && !item.ContainsKey("filled")))
                {
                    Push(ProcessSheetTagCore(item, ctx, $"sheet:{index}", false));
                }
                else if (kindHint == "clock" || (item.ContainsKey("name") && (item.ContainsKey("filled") || item.ContainsKey("size") || item.ContainsKey("now"))))
                {
                    Push(ProcessClockTagCore(item, ctx, $"clock:{index}", false));
                }
            }
            return events;
        }
        if (value is not JsonObject obj) return events;
        if (IsNonEmptyStr(GetOpt(obj, "raw").Value)) return events;
        if (IsNonEmptyStr(GetOpt(obj, "reply").Value)) return events;
        if (IsNonEmptyStr(GetOpt(obj, "text").Value)
            && !(obj.ContainsKey("inventoryUpdates") && obj["inventoryUpdates"] is JsonArray)
            && !(obj.ContainsKey("skillChecks") && obj["skillChecks"] is JsonArray))
            return events;

        JsonNode? inventoryList = FirstNonNullNode((obj, "inventoryUpdates"), (obj, "inventory"), (obj, "inventoryTags"));
        if (inventoryList is JsonArray invArr)
            for (var index = 0; index < invArr.Count; index++)
                if (invArr[index] is JsonObject tag) Push(ProcessInventoryTag(tag, ctx, $"inventory:{index}"));
        JsonNode? checkList = FirstNonNullNode((obj, "skillChecks"), (obj, "checks"));
        if (checkList is JsonArray checkArr)
            for (var index = 0; index < checkArr.Count; index++)
                if (checkArr[index] is JsonObject tag) Push(ProcessCheckTagCore(tag, ctx, $"check:{index}", true));
        JsonNode? storyList = FirstNonNullNode((obj, "storyLedger"), (obj, "storyEntries"), (obj, "story"));
        if (storyList is JsonArray storyArr)
            for (var index = 0; index < storyArr.Count; index++)
                if (storyArr[index] is JsonObject entry) Push(ProcessStoryEntryCore(entry, ctx, $"story:{index}", false));
        JsonNode? sheetList = FirstNonNullNode((obj, "sheetCommands"), (obj, "sheetTags"), (obj, "sheet"));
        if (sheetList is JsonArray sheetArr)
            for (var index = 0; index < sheetArr.Count; index++)
                if (sheetArr[index] is JsonObject tag) Push(ProcessSheetTagCore(tag, ctx, $"sheet:{index}", false));
        JsonNode? clockList = FirstNonNullNode((obj, "clockCommands"), (obj, "clockTags"), (obj, "clocks"));
        if (clockList is JsonArray clockArr)
            for (var index = 0; index < clockArr.Count; index++)
                if (clockArr[index] is JsonObject tag) Push(ProcessClockTagCore(tag, ctx, $"clock:{index}", false));
        JsonNode? resolvedList = FirstNonNullNode((obj, "resolvedTags"), (obj, "tags"));
        if (resolvedList is JsonArray resolvedArr)
        {
            var nested = ProcessResolvedTags(resolvedArr, ctx);
            foreach (var ev in nested) events.Add(ev is null ? null : Clone(ev));
        }
        if (obj.ContainsKey("item") && obj.ContainsKey("action")
            && (StrictTrue(GetOpt(obj, "ok").Value) || StrictStringEq(GetOpt(obj, "result").Value, "ok")))
            Push(ProcessInventoryTag(obj, ctx, "inventory:0"));
        if (obj.ContainsKey("resolvedResult") && obj["resolvedResult"] is JsonObject)
            Push(ProcessCheckTagCore(obj, ctx, "check:0", true));
        return events;
    }
}
