using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.Time;

namespace FusionRpg.Core.Actions;

public sealed record ActionQuote(string ChatId, string RequestId, string Head, string QuoteId);

public sealed record ActionStampBody(string? QuoteId = null, string? RequestId = null, string? ExpectedHead = null, double? ExpectedRevision = null);

public sealed record ActionStampResult(
    bool Ok,
    bool Replayed = false,
    double ExpectedRevision = 0,
    string? ReceiptId = null,
    string? Code = null,
    string? Message = null,
    double? CurrentRevision = null);

public sealed record ActionHeadInput(
    string ChatId,
    double Revision,
    double AppliedMinute,
    double? BranchLife = null,
    string? ActorId = null,
    JsonNode? Rights = null,
    JsonNode? Path = null,
    JsonNode? Inventory = null,
    JsonNode? Flags = null,
    JsonNode? Branch = null,
    JsonNode? Swipe = null,
    JsonNode? World = null,
    JsonNode? Economy = null);

/// <summary>
/// Reproducible action quotes and stamp validation from snapshot
/// <c>ext/action-quote.service.ts</c> + shared <c>epoch.ts computeActionHead</c> (W8 T8.2f-1).
/// The digest identifies a proposal, never authorizes an effect; callers recompute costs
/// under the chat lock. Golden near-vectors executed from snapshot TS under Node 25.
/// </summary>
public static class ActionQuoteCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static JsonNode? Prop(JsonObject? obj, string key)
    {
        if (obj is null) return null;
        return obj.TryGetPropertyValue(key, out var v) ? v : null;
    }

    static double NumOr(JsonNode? node, double fallback) =>
        node is JsonValue v && (v.TryGetValue<double>(out var d) || TryLong(v, out d)) && double.IsFinite(d) ? d : fallback;

    static bool TryLong(JsonValue v, out double d)
    {
        if (v.TryGetValue<long>(out var l)) { d = l; return true; }
        if (v.TryGetValue<int>(out var i)) { d = i; return true; }
        d = 0;
        return false;
    }

    static bool IsTruthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when (v.TryGetValue<double>(out var d) || TryLong(v, out d)) => d != 0 && !double.IsNaN(d),
        _ => true,
    };

    /// <summary>Immutable head: changes on rights, path, items, flags, swipe or branch change even when no minute passes.</summary>
    public static string ComputeActionHead(ActionHeadInput input)
    {
        var material = new JsonObject
        {
            ["chatId"] = input.ChatId,
            ["branchLife"] = input.BranchLife is double bl && double.IsFinite(bl) ? bl : 0,
            ["revision"] = double.IsFinite(input.Revision) ? input.Revision : null,
            ["appliedMinute"] = double.IsFinite(input.AppliedMinute) ? input.AppliedMinute : null,
            ["actorId"] = input.ActorId ?? "",
            ["rights"] = Clone(input.Rights),
            ["path"] = Clone(input.Path),
            ["inventory"] = Clone(input.Inventory),
            ["flags"] = Clone(input.Flags),
            ["branch"] = Clone(input.Branch),
            ["swipe"] = Clone(input.Swipe),
            ["world"] = Clone(input.World),
            ["economy"] = Clone(input.Economy),
        };
        var inventory = material["inventory"];
        return $"h:{SimHash.String(JsJson.Stringify(material)):x}:{SimHash.String(JsJson.Stringify(inventory ?? null)):x}";
    }

    static JsonArray BuildPath(JsonObject meta)
    {
        var path = new JsonArray
        {
            Clone(Prop(meta, "gameWorldWalk")),
            Clone(Prop(meta, "gameTownSpot")),
        };
        var here = Places.HerePlaceId(meta);
        path.Add(here is null ? null : JsonValue.Create(here));
        foreach (var key in new[] { "gameTransitStop", "gameDungeonMap", "gameDungeonWalk", "gameTownVisit", "gameMap" })
            path.Add(Clone(Prop(meta, key)));
        return path;
    }

    /// <summary>Authoritative inputs from chat metadata (same field order/lists as blueprint).</summary>
    public static string ActionHeadForMeta(string chatId, JsonObject meta)
    {
        var sim = meta["gameSim"] as JsonObject;
        var branchLife = NumOr(Prop(sim, "branchLife"), 0);
        var revision = NumOr(Prop(sim, "revision"), 0);
        var appliedNode = Prop(sim, "appliedMinute");
        double appliedMinute;
        if (appliedNode is not null)
        {
            appliedMinute = appliedNode is JsonValue av && (av.TryGetValue<double>(out var adm) || TryLong(av, out adm)) ? adm : double.NaN;
        }
        else
        {
            appliedMinute = GameTimeMinutesOfMeta(meta);
        }

        JsonArray Set(params string[] keys)
        {
            var array = new JsonArray();
            foreach (var key in keys)
            {
                var value = meta.TryGetPropertyValue(key, out var node) ? node : null;
                array.Add(Clone(value));
            }
            return array;
        }

        var swipeFirst = Prop(meta, "gameActiveSwipe") ?? Prop(meta, "activeSwipeIndex");
        var swipe = new JsonArray
        {
            Clone(swipeFirst),
            NumOr(Prop(sim, "swipeRevision"), 0),
        };
        var inventory = Prop(meta, "gameInventory");
        if (inventory is null) inventory = new JsonArray();

        return ComputeActionHead(new ActionHeadInput(
            chatId,
            revision,
            appliedMinute,
            branchLife,
            null,
            Set("gameExtensions", "gameStudioSandbox", "gameActiveState", "gameOverlays", "gameDefeat",
                "gameSituation", "gameDead", "gameGrid", "gameGridObserved", "gameUnfinishedScenes",
                "gameWorldRegionDelta", "gameSurvival"),
            BuildPath(meta),
            inventory,
            Set("gameStory", "gameKnownFacts", "gameSkipRules", "gameTime", "gameActionLibrary", "gamePlaceTags",
                "gameWeather", "gameContracts", "gameNpcs", "gameRuleset", "gameConditions", "gameCharacterCards",
                "gameObligations"),
            Prop(meta, "gameWorldRegions"),
            swipe,
            Prop(meta, "gameWorld"),
            Prop(meta, "gameEconomy")));
    }

    static double GameTimeMinutesOfMeta(JsonObject meta) => GameClock.GameTimeMinutesFromMeta(meta);

    static string EntryString(JsonNode? value)
    {
        if (value is null) return "";
        if (value is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsJson.NumberToString(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (value is JsonArray) return "";
        return "[object Object]";
    }

    static JsonArray SortedEntries(JsonObject? obj)
    {
        var entries = new List<(string Key, JsonNode? Value, string SortKey)>();
        if (obj is not null)
        {
            foreach (var pair in obj)
            {
                var copy = Clone(pair.Value);
                var text = copy is null ? "" : EntryString(copy);
                entries.Add((pair.Key, copy, $"{pair.Key},{text}"));
            }
        }
        var sorted = entries.OrderBy(e => e.SortKey, StringComparer.Ordinal).ToList();
        var array = new JsonArray();
        foreach (var entry in sorted)
        {
            array.Add(new JsonArray(entry.Key, entry.Value));
        }
        return array;
    }

    public static string ActionIntent(string key, JsonObject? slots = null, JsonObject? reference = null,
        string? intentHash = null, string? targetId = null, bool forceNarrate = false)
    {
        var canonical = new JsonArray
        {
            key,
            intentHash,
            targetId,
            SortedEntries(slots),
            SortedEntries(reference),
            forceNarrate,
        };
        return Sha256Hex.Of(JsJson.Stringify(canonical));
    }

    static string QuoteIdFor(string chatId, string head, double expectedRevision, string requestId, string intent, double limit)
    {
        var array = new JsonArray
        {
            chatId,
            head,
            expectedRevision,
            requestId,
            intent,
            limit,
        };
        return $"q:{JsJson.NumberToString(limit)}:{Sha256Hex.Of(JsJson.Stringify(array))}";
    }

    public static ActionQuote IssueActionQuote(string chatId, JsonObject meta, string intent, double maxMinutes, string? requestId = null)
    {
        requestId ??= Guid.NewGuid().ToString();
        var head = ActionHeadForMeta(chatId, meta);
        var sim = meta["gameSim"] as JsonObject;
        var expectedRevision = NumOr(Prop(sim, "revision"), 0);
        return new ActionQuote(chatId, requestId, head, QuoteIdFor(chatId, head, expectedRevision, requestId, intent, maxMinutes));
    }

    static double? JsNumberOrNull(JsonNode? node)
    {
        if (node is JsonValue v && (v.TryGetValue<double>(out var d) || TryLong(v, out d))) return d;
        return null;
    }

    static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && Math.Floor(value) == value && Math.Abs(value) <= 9007199254740991;

    public static ActionStampResult ValidateActionStamp(
        string chatId, JsonObject meta, ActionStampBody body, string intent, double minutes)
    {
        var requestId = body.RequestId;
        var quoteId = body.QuoteId;
        var head = body.ExpectedHead;
        if (string.IsNullOrEmpty(requestId) || requestId.Trim().Length == 0
            || string.IsNullOrEmpty(quoteId) || string.IsNullOrEmpty(head)
            || (body.ExpectedRevision is double revisionBody && !IsSafeInteger(revisionBody)))
            return new ActionStampResult(false, Code: "stale_revision", Message: "A complete quote is required");

        var sim = meta["gameSim"] as JsonObject;
        var simBranchLife = NumOr(Prop(sim, "branchLife"), 0);
        JsonObject? prior = null;
        if (Prop(sim, "recentRequests") is JsonArray recent)
        {
            foreach (var item in recent)
            {
                if (item is not JsonObject r) continue;
                if (r["requestId"] is not JsonValue rv || !rv.TryGetValue<string>(out var rid) || rid != requestId) continue;
                var actorNode = r["actorId"];
                if (IsTruthy(actorNode)) continue;
                if (NumOr(r["branchLife"], 0) != simBranchLife) continue;
                prior = r;
                break;
            }
        }

        var currentHead = ActionHeadForMeta(chatId, meta);
        if (prior is null && head != currentHead)
            return new ActionStampResult(false, Code: "stale_revision", Message: "Request a new quote");

        double expectedRevision;
        if (body.ExpectedRevision is double bodyRevision) expectedRevision = bodyRevision;
        else if (prior is not null && JsNumberOrNull(prior["expectedRevision"]) is double priorRevision) expectedRevision = priorRevision;
        else expectedRevision = NumOr(Prop(sim, "revision"), 0);

        var parts = quoteId!.Split(':');
        var limit = parts.Length > 1 ? JsJson.ParseJsNumber(parts[1]) : double.NaN;
        if (!IsSafeInteger(limit) || limit < 0
            || QuoteIdFor(chatId, head!, expectedRevision, requestId!, intent, limit) != quoteId)
            return new ActionStampResult(false, Code: "conflict", Message: "Quote does not match this request");

        if (prior is not null)
        {
            var priorIntent = prior["intentHash"] is JsonValue piv && piv.TryGetValue<string>(out var pi) ? pi : null;
            if (priorIntent != intent)
                return new ActionStampResult(false, Code: "conflict", Message: "Request content changed");
            var receiptId = prior["receiptId"] is JsonValue rv2 && rv2.TryGetValue<string>(out var rc) ? rc : null;
            return new ActionStampResult(true, Replayed: true, ExpectedRevision: expectedRevision, ReceiptId: receiptId);
        }

        if (Prop(sim, "recentRequests") is JsonArray allRequests)
        {
            foreach (var item in allRequests)
            {
                if (item is JsonObject r && r["requestId"] is JsonValue rv && rv.TryGetValue<string>(out var rid) && rid == requestId)
                    return new ActionStampResult(false, Code: "stale_revision", Message: "Request belongs to another actor or branch");
            }
        }

        var simRevision = JsNumberOrNull(Prop(sim, "revision"));
        var currentRevision = sim["revision"] is null ? 0.0 : NumOr(sim["revision"], 0);
        if (expectedRevision != currentRevision)
            return new ActionStampResult(false, Code: "stale_revision", Message: "Request a new quote",
                CurrentRevision: simRevision);

        if (minutes > limit)
            return new ActionStampResult(false, Code: "bad_proposal", Message: "Quote limit exceeded");

        return new ActionStampResult(true, Replayed: false, ExpectedRevision: expectedRevision);
    }
}
