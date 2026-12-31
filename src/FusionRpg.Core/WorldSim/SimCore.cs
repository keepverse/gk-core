using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record AppliedTickEventsState(int Version, IReadOnlyList<string> EventIds);

public sealed class EngineSourceRef
{
    public string Owner { get; set; } = "";
    public string? EffectId { get; set; }
    public double Revision { get; set; }
    public string? TurnKey { get; set; }
    public SimAnchor? Anchor { get; set; }
}

public sealed record SimAnchor(string MessageId, double SwipeIndex);

public sealed class EngineEvent
{
    public string EventId { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Owner { get; set; } = "";
    public EngineSourceRef SourceRef { get; set; } = new();
    public double AtMinute { get; set; }
    public JsonObject? Data { get; set; }
}

public sealed class GameSimState
{
    public int Version { get; set; } = 1;
    public double Seed { get; set; }
    public string SeedSource { get; set; } = "chat";
    public double Serial { get; set; }
    public double Revision { get; set; }
    public double AppliedMinute { get; set; }
    public string? Head { get; set; }
    public double? BranchLife { get; set; }
    public double? SwipeRevision { get; set; }
    public double? SeedVersion { get; set; }
    public string? RulesVersion { get; set; }
    public string? PackDigest { get; set; }
    public List<JsonObject>? RecentRequests { get; set; }
    public List<JsonObject>? RecentReceipts { get; set; }
    public JsonObject? LastReceipt { get; set; }

    public GameSimState Clone()
    {
        static JsonObject? C(JsonObject? obj) => obj is null ? null : JsonNode.Parse(obj.ToJsonString())!.AsObject();
        return new GameSimState
        {
            Version = Version, Seed = Seed, SeedSource = SeedSource, Serial = Serial, Revision = Revision,
            AppliedMinute = AppliedMinute, Head = Head, BranchLife = BranchLife, SwipeRevision = SwipeRevision,
            SeedVersion = SeedVersion, RulesVersion = RulesVersion, PackDigest = PackDigest,
            RecentRequests = RecentRequests?.Select(C).ToList(),
            RecentReceipts = RecentReceipts?.Select(C).ToList(),
            LastReceipt = C(LastReceipt),
        };
    }
}

public sealed class GameStateView
{
    public GameSimState Sim { get; set; } = new();
    public string? PlaceId { get; set; }
    public JsonNode? Weather { get; set; }
    public JsonNode? Climate { get; set; }
    public JsonNode? Survival { get; set; }
    public JsonNode? Inventory { get; set; }
    public JsonNode? Economy { get; set; }
    public JsonNode? Contracts { get; set; }
    public JsonNode? World { get; set; }
    public JsonNode? Story { get; set; }
}

public sealed class SimReceipt
{
    public string ReceiptId { get; set; } = "";
    public string Owner { get; set; } = "";
    public string RequestId { get; set; } = "";
    public string IntentHash { get; set; } = "";
    public string ActionKey { get; set; } = "";
    public double Serial { get; set; }
    public double StateRevision { get; set; }
    public bool Accepted { get; set; }
    public string Cause { get; set; } = "";
    public double FromMinute { get; set; }
    public double ToMinute { get; set; }
    public double AppliedMinute { get; set; }
    public List<EngineEvent> Events { get; set; } = new();
    public List<JsonObject> Rolls { get; set; } = new();
    public JsonArray? Children { get; set; }
    public string? ParentReceiptId { get; set; }
    public string? StateDigest { get; set; }
    public double? SeedVersion { get; set; }
    public string? RulesVersion { get; set; }
    public string? PackDigest { get; set; }
    public string Digest { get; set; } = "";
}

public sealed record SimRollContext(double Seed, double Serial, string Owner, string Purpose, double Index);
public sealed record SimRollAddress(string Domain, string Part, IReadOnlyList<JsonNode?> Keys);

public sealed class SimRollInput
{
    public double Seed { get; set; }
    public double Serial { get; set; }
    public string Owner { get; set; } = "";
    public string? Channel { get; set; }
    public Func<SimRollContext, string>? ChannelFn { get; set; }
    public string Purpose { get; set; } = "";
    public double? Index { get; set; }
    public double? Sides { get; set; }
    public SimRollAddress? Address { get; set; }
    public double? SeedVersion { get; set; }
}

public sealed record SplitSimResult(GameSimState Metadata, IReadOnlyList<JsonObject> Receipts);

public sealed record RemovedSwipe(string MessageId, long Index);

/// <summary>
/// F1 gameSim pure core helpers from snapshot <c>shared/features/ext/sim.ts</c>
/// (W8 T8.3-3b-1, U3), excluding <c>advanceSim</c> (T8.3-3b-2). One time gate,
/// serial/revision, idempotency, receipts and ticks. No I/O, no wall clock, no RNG.
/// </summary>
public static class SimCore
{
    public const string SimGameType = "experience:marinara-engine.sim";
    public const int MaxBoundarySteps = 64;
    public const int MaxSim2TickBudget = 8192;
    public const double MaxCatchupMinutes = 365 * 1440;
    public const int MaxRecentRequests = 32;
    public const string AppliedTickEventsKey = "gameAppliedTickEvents";
    public const int AppliedTickEventsMax = 256;

    static readonly string[] Causes = { "turn", "action", "travel", "rest", "god", "legacy", "absence", "montage" };
    public static IReadOnlyList<string> AdvanceCauses => Causes;

    static double JsRound(double value) => Math.Floor(value + 0.5);
    static double JsTrunc(double value) => Math.Truncate(value);

    static string JsNum(double value) =>
        Math.Floor(value) == value && Math.Abs(value) < 1e15
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);

    static JsonNode? CloneNode(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static uint ToUint32(double value)
    {
        if (!double.IsFinite(value)) return 0;
        var abs = Math.Abs(JsTrunc(value));
        var mod = abs % 4294967296.0;
        return (uint)mod;
    }

    static string JsString(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsJson.NumberToString(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
        }
        if (node is JsonArray) return "";
        return "[object Object]";
    }

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        _ => true,
    };

    static bool HasNumber(JsonNode? node, out double value)
    {
        value = double.NaN;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out value)) return true;
            if (v.TryGetValue<long>(out var l)) { value = l; return true; }
            if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        }
        return false;
    }

    // ── Applied tick events marker ──────────────────────────────────────────

    public static IReadOnlyList<string> ReadAppliedTickEventIds(JsonNode? raw)
    {
        JsonNode? source = raw is JsonObject obj && obj.TryGetPropertyValue("eventIds", out var ids) ? ids : null;
        if (source is not JsonArray array) return Array.Empty<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var output = new List<string>();
        foreach (var item in array)
        {
            if (item is not JsonValue v || !v.TryGetValue<string>(out var id)) continue;
            var trimmed = id.Trim();
            if (trimmed.Length == 0) continue;
            if (seen.Add(trimmed)) output.Add(trimmed);
        }
        return output;
    }

    public static AppliedTickEventsState? AppendAppliedTickEvents(JsonNode? raw, IEnumerable<string?> eventIds)
    {
        var next = ReadAppliedTickEventIds(raw).ToList();
        var seen = new HashSet<string>(next, StringComparer.Ordinal);
        var changed = false;
        foreach (var rawId in eventIds)
        {
            var id = rawId is null ? "" : rawId.Trim();
            if (id.Length == 0 || seen.Contains(id)) continue;
            next.Add(id);
            seen.Add(id);
            changed = true;
        }
        if (!changed) return null;
        var bounded = next.Count > AppliedTickEventsMax ? next.Skip(next.Count - AppliedTickEventsMax).ToList() : next;
        return new AppliedTickEventsState(1, bounded);
    }

    public static JsonObject AppliedStateToJson(AppliedTickEventsState state)
    {
        var array = new JsonArray();
        foreach (var id in state.EventIds) array.Add(id);
        return new JsonObject { ["version"] = state.Version, ["eventIds"] = array };
    }

    // ── Seeds and state ─────────────────────────────────────────────────────

    public static (double Seed, string SeedSource) SimSeedFor(JsonObject? input)
    {
        input ??= new JsonObject();
        if (input.TryGetPropertyValue("worldSeed", out var worldSeed) && HasNumber(worldSeed, out var ws) && double.IsFinite(ws))
            return (ToUint32(Math.Abs(JsTrunc(ws))), "world");
        var gameId = input.TryGetPropertyValue("gameId", out var g) ? g : null;
        var campaignId = input.TryGetPropertyValue("campaignId", out var c) ? c : null;
        if (Truthy(gameId) || Truthy(campaignId))
        {
            var left = gameId is null ? "" : JsString(gameId);
            var right = campaignId is null ? "" : JsString(campaignId);
            return (SimHash.String($"{left}:{right}"), "campaign");
        }
        if (Truthy(gameId)) return (SimHash.String(JsString(gameId)), "game");
        var chatNode = input.TryGetPropertyValue("chatId", out var ch) ? ch : null;
        var chatText = chatNode is null ? "0" : JsString(chatNode);
        return (SimHash.String(chatText), "chat");
    }

    public static GameSimState CreateGameSimState(double seed, string seedSource, double? appliedMinute = null)
    {
        return new GameSimState
        {
            Version = 1,
            Seed = ToUint32(Math.Abs(JsTrunc(seed))),
            SeedSource = seedSource,
            Serial = 0,
            Revision = 0,
            AppliedMinute = Math.Max(0, JsRound(appliedMinute ?? 0)),
        };
    }

    public static GameSimState NormalizeGameSimState(JsonNode? raw, double fallbackSeed, string fallbackSeedSource, double fallbackAppliedMinute)
    {
        if (raw is not JsonObject record) return CreateGameSimState(fallbackSeed, fallbackSeedSource, fallbackAppliedMinute);
        double seed = HasNumber(record["seed"], out var rs) && double.IsFinite(rs)
            ? ToUint32(Math.Abs(JsTrunc(rs)))
            : ToUint32(Math.Abs(JsTrunc(fallbackSeed)));
        string seedSource;
        if (record.TryGetPropertyValue("seedSource", out var ss) && ss is not null)
            seedSource = ss is JsonValue sv && sv.TryGetValue<string>(out var sst) ? sst : fallbackSeedSource;
        else seedSource = fallbackSeedSource;
        double ReadNonNegative(string key) =>
            record.TryGetPropertyValue(key, out var node) && HasNumber(node, out var d) && d >= 0 ? JsTrunc(d) : 0;
        var state = new GameSimState
        {
            Version = 1,
            Seed = seed,
            SeedSource = seedSource,
            Serial = ReadNonNegative("serial"),
            Revision = ReadNonNegative("revision"),
            AppliedMinute = double.IsFinite(fallbackAppliedMinute) ? Math.Max(0, JsRound(fallbackAppliedMinute)) : 0,
        };
        if (record["head"] is JsonValue hv && hv.TryGetValue<string>(out var head) && head.Length > 0) state.Head = head;
        if (record.TryGetPropertyValue("branchLife", out var bl) && HasNumber(bl, out var bld) && bld >= 0) state.BranchLife = JsTrunc(bld);
        if (record.TryGetPropertyValue("swipeRevision", out var sw) && HasNumber(sw, out var swd) && double.IsFinite(swd)
            && Math.Floor(swd) == swd && Math.Abs(swd) <= 9007199254740991) state.SwipeRevision = swd;
        if (record.TryGetPropertyValue("seedVersion", out var sv2) && HasNumber(sv2, out var svd) && svd >= 0) state.SeedVersion = JsTrunc(svd);
        if (record["rulesVersion"] is JsonValue rv && rv.TryGetValue<string>(out var rulesVersion)) state.RulesVersion = rulesVersion;
        if (record["packDigest"] is JsonValue pv && pv.TryGetValue<string>(out var packDigest)) state.PackDigest = packDigest;
        if (record["recentRequests"] is JsonArray requests)
            state.RecentRequests = requests.Select(item => item is JsonObject o ? JsonNode.Parse(o.ToJsonString())!.AsObject() : new JsonObject())
                .ToList();
        if (record["recentReceipts"] is JsonArray receipts)
            state.RecentReceipts = receipts.Select(item => item is JsonObject o ? JsonNode.Parse(o.ToJsonString())!.AsObject() : new JsonObject())
                .ToList();
        if (record.TryGetPropertyValue("lastReceipt", out var last) && Truthy(last))
            state.LastReceipt = JsonNode.Parse(last!.ToJsonString())!.AsObject();
        return state;
    }

    static JsonNode? Canonical(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonArray array:
                {
                    var result = new JsonArray();
                    foreach (var item in array) result.Add(Canonical(item));
                    return result;
                }
            case JsonObject obj:
                {
                    var result = new JsonObject();
                    foreach (var pair in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                        result[pair.Key] = Canonical(pair.Value);
                    return result;
                }
            default:
                return JsonNode.Parse(node.ToJsonString());
        }
    }

    /// <summary>Stable across JSON round trips and insertion order; omits transient provider contexts/serial/revision/request ids.</summary>
    public static string SimStateDigest(JsonObject state)
    {
        var sim = state["sim"] as JsonObject ?? new JsonObject();
        var physical = new JsonObject();
        void Take(JsonObject source, string key)
        {
            if (source.TryGetPropertyValue(key, out var value)) physical[key] = CloneNode(value);
        }
        foreach (var key in new[] { "appliedMinute", "seed", "seedVersion", "rulesVersion", "packDigest" }) Take(sim, key);
        foreach (var key in new[] { "placeId", "weather", "climate", "survival", "inventory", "economy", "contracts", "world", "story" }) Take(state, key);
        var text = JsJson.Stringify(Canonical(physical));
        return $"sim2:{SimHash.String(text):x}";
    }

    public static string SimStateDigest(GameStateView state)
    {
        var json = new JsonObject();
        var sim = new JsonObject
        {
            ["appliedMinute"] = state.Sim.AppliedMinute,
            ["seed"] = state.Sim.Seed,
        };
        if (state.Sim.SeedVersion is not null) sim["seedVersion"] = state.Sim.SeedVersion.Value;
        if (state.Sim.RulesVersion is not null) sim["rulesVersion"] = state.Sim.RulesVersion;
        if (state.Sim.PackDigest is not null) sim["packDigest"] = state.Sim.PackDigest;
        json["sim"] = sim;
        if (state.PlaceId is not null) json["placeId"] = state.PlaceId;
        if (state.Weather is not null) json["weather"] = CloneNode(state.Weather);
        if (state.Climate is not null) json["climate"] = CloneNode(state.Climate);
        if (state.Survival is not null) json["survival"] = CloneNode(state.Survival);
        if (state.Inventory is not null) json["inventory"] = CloneNode(state.Inventory);
        if (state.Economy is not null) json["economy"] = CloneNode(state.Economy);
        if (state.Contracts is not null) json["contracts"] = CloneNode(state.Contracts);
        if (state.World is not null) json["world"] = CloneNode(state.World);
        if (state.Story is not null) json["story"] = CloneNode(state.Story);
        return SimStateDigest(json);
    }

    /// <summary>Only publish a deadline when its owner explicitly marks it visible; private agendas/threads stay hidden.</summary>
    public static IReadOnlyList<EngineEvent> PlayerClockEvents(IReadOnlyList<EngineEvent> events) =>
        events.Where(ev =>
        {
            if (ev.Kind == "agenda.expired") return ev.Data?["visibility"] is JsonValue v && v.TryGetValue<string>(out var s) && s == "public";
            if (ev.Kind == "thread.expired") return ev.Data?["visibility"] is JsonValue v && v.TryGetValue<string>(out var s) && s == "revealed";
            return true;
        }).ToList();

    // ── Receipt digest ──────────────────────────────────────────────────────

    static void AddIfPresent(JsonObject target, JsonObject source, string key)
    {
        if (source.TryGetPropertyValue(key, out var value)) target[key] = CloneNode(value);
    }

    static string ReceiptDigestOfJson(JsonObject receipt)
    {
        var material = new JsonObject();
        foreach (var key in new[] { "requestId", "intentHash", "actionKey", "serial", "cause", "fromMinute", "toMinute", "events", "rolls" })
            AddIfPresent(material, receipt, key);
        if (receipt.TryGetPropertyValue("stateDigest", out var stateDigest) && Truthy(stateDigest))
        {
            foreach (var key in new[] { "receiptId", "stateRevision", "accepted", "appliedMinute", "stateDigest", "seedVersion", "rulesVersion", "packDigest", "children" })
                AddIfPresent(material, receipt, key);
        }
        string StrOrUndefined(string key) => receipt.TryGetPropertyValue(key, out var n) && n is not null ? JsString(n) : "undefined";
        var serialText = receipt.TryGetPropertyValue("serial", out var serialNode) && serialNode is not null ? JsString(serialNode) : "undefined";
        return $"{StrOrUndefined("owner")}:{serialText}:{StrOrUndefined("intentHash")}:{SimHash.String(JsJson.Stringify(material)):x}";
    }

    static JsonObject EventToJson(EngineEvent ev)
    {
        var sourceRef = new JsonObject { ["owner"] = ev.SourceRef.Owner };
        if (ev.SourceRef.EffectId is not null) sourceRef["effectId"] = ev.SourceRef.EffectId;
        sourceRef["revision"] = ev.SourceRef.Revision;
        if (ev.SourceRef.TurnKey is not null) sourceRef["turnKey"] = ev.SourceRef.TurnKey;
        if (ev.SourceRef.Anchor is not null)
            sourceRef["anchor"] = new JsonObject { ["messageId"] = ev.SourceRef.Anchor.MessageId, ["swipeIndex"] = ev.SourceRef.Anchor.SwipeIndex };
        var obj = new JsonObject
        {
            ["eventId"] = ev.EventId,
            ["kind"] = ev.Kind,
            ["owner"] = ev.Owner,
            ["sourceRef"] = sourceRef,
            ["atMinute"] = ev.AtMinute,
        };
        if (ev.Data is not null) obj["data"] = CloneNode(ev.Data);
        return obj;
    }

    public static JsonObject ReceiptToJson(SimReceipt receipt)
    {
        var events = new JsonArray();
        foreach (var ev in receipt.Events) events.Add(EventToJson(ev));
        var rolls = new JsonArray();
        foreach (var roll in receipt.Rolls) rolls.Add(CloneNode(roll));
        var obj = new JsonObject
        {
            ["receiptId"] = receipt.ReceiptId,
            ["owner"] = receipt.Owner,
            ["requestId"] = receipt.RequestId,
            ["intentHash"] = receipt.IntentHash,
            ["actionKey"] = receipt.ActionKey,
            ["serial"] = receipt.Serial,
            ["stateRevision"] = receipt.StateRevision,
            ["accepted"] = receipt.Accepted,
            ["cause"] = receipt.Cause,
            ["fromMinute"] = receipt.FromMinute,
            ["toMinute"] = receipt.ToMinute,
            ["appliedMinute"] = receipt.AppliedMinute,
            ["events"] = events,
            ["rolls"] = rolls,
        };
        if (receipt.Children is not null) obj["children"] = CloneNode(receipt.Children);
        if (receipt.ParentReceiptId is not null) obj["parentReceiptId"] = receipt.ParentReceiptId;
        if (receipt.StateDigest is not null) obj["stateDigest"] = receipt.StateDigest;
        if (receipt.SeedVersion is not null) obj["seedVersion"] = receipt.SeedVersion.Value;
        if (receipt.RulesVersion is not null) obj["rulesVersion"] = receipt.RulesVersion;
        if (receipt.PackDigest is not null) obj["packDigest"] = receipt.PackDigest;
        if (!string.IsNullOrEmpty(receipt.Digest)) obj["digest"] = receipt.Digest;
        return obj;
    }

    public static string ReceiptDigest(SimReceipt receipt) => ReceiptDigestOfJson(ReceiptToJson(receipt));

    /// <summary>Digest of a raw receipt JSON object (existing digest key ignored).</summary>
    public static string ReceiptDigestJson(JsonObject receipt) => ReceiptDigestOfJson(receipt);

    /// <summary>Raw-JSON equivalent of <see cref="PlayerClockEvents"/> for stored receipt events.</summary>
    public static JsonArray PlayerClockEventsJson(JsonArray events)
    {
        var output = new JsonArray();
        foreach (var item in events)
        {
            if (item is not JsonObject ev)
            {
                output.Add(CloneNode(item));
                continue;
            }
            var kind = ev["kind"] is JsonValue kv && kv.TryGetValue<string>(out var ks) ? ks : "";
            var data = ev["data"] as JsonObject;
            var visibility = data?["visibility"] is JsonValue vv && vv.TryGetValue<string>(out var vs) ? vs : null;
            if (kind == "agenda.expired" && visibility != "public") continue;
            if (kind == "thread.expired" && visibility != "revealed") continue;
            output.Add(CloneNode(ev));
        }
        return output;
    }

    public static GameSimState CloneSim(GameSimState sim) => sim.Clone();

    /// <summary>Split metadata pointer (small) from engine-state receipt history.</summary>
    public static SplitSimResult SplitSimForStorage(GameSimState sim)
    {
        static JsonObject? C(JsonObject? o) => o is null ? null : JsonNode.Parse(o.ToJsonString())!.AsObject();
        var requests = (sim.RecentRequests ?? new List<JsonObject>());
        var recentRequests = requests.Count > MaxRecentRequests ? requests.Skip(requests.Count - MaxRecentRequests).ToList() : requests;
        var receiptsAll = sim.RecentReceipts ?? new List<JsonObject>();
        var receipts = receiptsAll.Count > MaxRecentRequests ? receiptsAll.Skip(receiptsAll.Count - MaxRecentRequests).ToList() : receiptsAll;
        var metadata = new GameSimState
        {
            Version = 1,
            Seed = sim.Seed,
            SeedSource = sim.SeedSource,
            Serial = sim.Serial,
            Revision = sim.Revision,
            AppliedMinute = sim.AppliedMinute,
            Head = Truthy(sim.Head) ? sim.Head : null,
            BranchLife = sim.BranchLife,
            SwipeRevision = sim.SwipeRevision,
            SeedVersion = sim.SeedVersion,
            RulesVersion = sim.RulesVersion,
            PackDigest = sim.PackDigest,
            RecentRequests = recentRequests.Select(C).Select(o => o!).ToList(),
        };
        return new SplitSimResult(metadata, receipts.Select(C).Select(o => o!).ToList());
    }

    // ── Storage remap ───────────────────────────────────────────────────────

    static JsonObject MapAnchor(JsonObject anchor, IReadOnlyDictionary<string, string>? messageIdMap,
        IReadOnlyDictionary<string, long>? swipeIndexMap, RemovedSwipe? removed, out bool drop)
    {
        drop = false;
        var messageId = anchor["messageId"] is JsonValue mv && mv.TryGetValue<string>(out var ms) ? ms : "";
        double swipeIndex = HasNumber(anchor["swipeIndex"], out var sw) && double.IsFinite(sw) ? Math.Max(0, JsTrunc(sw)) : 0;
        if (removed is not null && messageId == removed.MessageId)
        {
            if (swipeIndex == removed.Index) { drop = true; return new JsonObject(); }
            return new JsonObject { ["messageId"] = messageId, ["swipeIndex"] = swipeIndex > removed.Index ? swipeIndex - 1 : swipeIndex };
        }
        if (messageIdMap is null) return new JsonObject { ["messageId"] = messageId, ["swipeIndex"] = swipeIndex };
        if (messageId.Length == 0) return new JsonObject { ["messageId"] = "", ["swipeIndex"] = swipeIndex };
        if (!messageIdMap.TryGetValue(messageId, out var mapped) || string.IsNullOrEmpty(mapped)) { drop = true; return new JsonObject(); }
        var key = $"{messageId}:{JsNum(swipeIndex)}";
        if (swipeIndexMap is not null && !swipeIndexMap.ContainsKey(key)) { drop = true; return new JsonObject(); }
        double nextSwipe = 0;
        if (swipeIndexMap is not null && swipeIndexMap.TryGetValue(key, out var mappedSwipe)) nextSwipe = mappedSwipe;
        return new JsonObject { ["messageId"] = mapped, ["swipeIndex"] = nextSwipe };
    }

    static JsonNode? RemapReceipt(JsonNode? value, IReadOnlyDictionary<string, string>? messageIdMap,
        IReadOnlyDictionary<string, long>? swipeIndexMap, RemovedSwipe? removed)
    {
        if (value is not JsonObject input) return CloneNode(value);
        var receipt = JsonNode.Parse(input.ToJsonString())!.AsObject();
        if (receipt["events"] is JsonArray events)
        {
            var kept = new JsonArray();
            foreach (var rawEvent in events)
            {
                if (rawEvent is not JsonObject eventInput)
                {
                    kept.Add(CloneNode(rawEvent));
                    continue;
                }
                var ev = JsonNode.Parse(eventInput.ToJsonString())!.AsObject();
                if (ev["sourceRef"] is JsonObject refObj)
                {
                    if (refObj["anchor"] is JsonObject rawAnchor)
                    {
                        var next = MapAnchor(rawAnchor, messageIdMap, swipeIndexMap, removed, out var drop);
                        if (drop) continue;
                        refObj["anchor"] = next;
                        if (refObj["turnKey"] is JsonValue tv && tv.TryGetValue<string>(out _))
                            refObj["turnKey"] = $"{next["messageId"]!.GetValue<string>()}:{JsNum(next["swipeIndex"]!.GetValue<double>())}";
                    }
                }
                kept.Add(ev);
            }
            receipt["events"] = kept;
            if (receipt["digest"] is JsonValue dv && dv.TryGetValue<string>(out _))
                receipt["digest"] = ReceiptDigestOfJson(receipt);
        }
        return receipt;
    }

    public static string? RemapSimStoredState(string rawState, IReadOnlyDictionary<string, string>? messageIdMap = null,
        IReadOnlyDictionary<string, long>? swipeIndexMap = null, RemovedSwipe? removed = null)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(rawState);
        }
        catch
        {
            return null;
        }
        if (parsed is not JsonObject record) return null;
        var next = JsonNode.Parse(record.ToJsonString())!.AsObject();
        if (next.TryGetPropertyValue("receipt", out var receipt)) next["receipt"] = RemapReceipt(receipt, messageIdMap, swipeIndexMap, removed);
        if (next["recentReceipts"] is JsonArray recent)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new JsonArray();
            foreach (var raw in recent)
            {
                var mapped = RemapReceipt(raw, messageIdMap, swipeIndexMap, removed);
                var id = mapped is JsonObject obj && obj["receiptId"] is JsonValue rv && rv.TryGetValue<string>(out var rs) ? rs : null;
                if (id is not null)
                {
                    if (!seen.Add(id)) continue;
                }
                list.Add(mapped);
            }
            next["recentReceipts"] = list;
        }
        return JsJson.Stringify(next);
    }

    // ── Deterministic rolls ─────────────────────────────────────────────────

    public static JsonObject SimRoll(SimRollInput input)
    {
        var serial = input.Serial;
        var index = input.Index ?? 0;
        var sides = input.Sides ?? 100;
        var channel = input.ChannelFn is not null
            ? input.ChannelFn(new SimRollContext(input.Seed, serial, input.Owner, input.Purpose, index))
            : input.Channel ?? "";
        if (input.Address is not null)
        {
            var keys = input.Address.Keys;
            var keysJoined = string.Join(":", keys.Select(k => k is null ? "null" : JsString(k)));
            var key = $"{JsNum(input.Seed)}:{input.Address.Domain}:{input.Address.Part}:{keysJoined}:{JsNum(index)}";
            var raw = SimHash.String(key);
            var value = (raw % sides) + 1;
            var address = new JsonObject
            {
                ["domain"] = input.Address.Domain,
                ["part"] = input.Address.Part,
                ["keys"] = new JsonArray(keys.Select(CloneNode).ToArray()),
            };
            var obj = new JsonObject
            {
                ["rollId"] = $"roll:{input.Address.Domain}:{input.Address.Part}:{keysJoined}:{JsNum(index)}",
                ["channel"] = channel,
                ["owner"] = input.Owner,
                ["serial"] = serial,
                ["purpose"] = input.Purpose,
                ["index"] = index,
                ["seed"] = input.Seed,
                ["die"] = sides,
                ["value"] = value,
                ["raw"] = (double)raw,
                ["address"] = address,
            };
            if (input.SeedVersion is not null) obj["seedVersion"] = input.SeedVersion.Value;
            return obj;
        }
        var plainRaw = SimHash.String($"{JsNum(input.Seed)}:{JsNum(serial)}:{input.Owner}:{input.Purpose}:{JsNum(index)}");
        var plainValue = (plainRaw % sides) + 1;
        return new JsonObject
        {
            ["rollId"] = $"roll:{JsNum(serial)}:{input.Owner}:{input.Purpose}:{JsNum(index)}",
            ["channel"] = channel,
            ["owner"] = input.Owner,
            ["serial"] = serial,
            ["purpose"] = input.Purpose,
            ["index"] = index,
            ["seed"] = input.Seed,
            ["die"] = sides,
            ["value"] = plainValue,
            ["raw"] = (double)plainRaw,
        };
    }

    /// <summary>Prompt block ENGINE_APPLIED: small, POV-filtered events already; never includes seed.</summary>
    public static string FormatEngineApplied(JsonObject? receipt, double maxChars = 500)
    {
        if (receipt is null) return "";
        var lines = new List<string>();
        if (receipt["events"] is JsonArray events)
        {
            foreach (var item in events)
            {
                if (item is not JsonObject ev) continue;
                var kind = ev["kind"] is JsonValue kv && kv.TryGetValue<string>(out var ks) ? ks : "";
                if (kind == "sim.catchup_capped") continue;
                if (lines.Count >= 12) break;
                var summary = ev["data"] is JsonObject data && data.TryGetPropertyValue("summary", out var sumNode) && Truthy(sumNode)
                    ? " " + JsString(sumNode)
                    : "";
                lines.Add($"{kind}{summary}");
            }
        }
        var serialText = receipt.TryGetPropertyValue("serial", out var serialNode) ? JsString(serialNode) : "undefined";
        var minutePart = receipt.TryGetPropertyValue("appliedMinute", out var minuteNode)
            ? $" minute={JsString(minuteNode)}"
            : "";
        var head = $"ENGINE APPLIED serial={serialText}{minutePart}";
        var text = string.Join("\n", new[] { head }.Concat(lines.Select(l => $"- {l}")));
        if (text.Length <= maxChars) return text;
        if (maxChars <= 1) return text[..(int)Math.Max(0, maxChars)];
        return text[..(int)(maxChars - 1)].TrimEnd() + "…";
    }
}
