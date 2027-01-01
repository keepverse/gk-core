using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.EventPolicy;

/// <summary>
/// W12 T12.2 deterministic Story Teller bridge event funnel ported from
/// funnel/stages.mjs, funnel/pipeline.mjs and normalizeRawEvent in raw-store.mjs.
/// File-backed RawEventStore/async runner stay Story Teller shell. No network,
/// LLM or wall-clock on decision path; raw receivedAt is supplied by host.
/// </summary>
public sealed class EventFunnelCore
{
    public static readonly string[] DefaultNoiseTypes = { "PackageApplied", "PackageReceived", "TurnTimeUpdate", "RequestStatistic" };
    public const int DefaultDedupeSize = 2048;
    public const int DefaultWindowSize = 20;
    public const int DefaultPacketMaxEvents = 20;
    public const int DefaultPacketMaxBytes = 4096;

    static JsonNode? Clone(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
    static string? Str(JsonNode? n)
    {
        if (n is null) return null;
        if (n is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        return n is JsonValue ? n.ToString() : null;
    }
    static double? Num(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return double.IsFinite(d) ? d : null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static string JsNumber(double d)
    {
        if (Math.Floor(d) == d && Math.Abs(d) < 1e21)
            return ((long)d).ToString(CultureInfo.InvariantCulture);
        return d.ToString("R", CultureInfo.InvariantCulture);
    }
    static int IntOf(JsonNode? n, int fallback) =>
        Num(n) is { } d ? (int)d : fallback;

    public static JsonObject NormalizeRawEvent(JsonObject? input, string fallbackSessionId, string source, string nowIso)
    {
        if (input is null) return new JsonObject { ["ok"] = false, ["error"] = "raw event must be an object" };
        var name = Str(input["name"]) is { Length: > 0 } n1 ? n1
            : Str(input["type"]) is { Length: > 0 } n2 ? n2 : null;
        if (name is null) return new JsonObject { ["ok"] = false, ["error"] = "raw event name is required" };
        if (name.Length > 200) return new JsonObject { ["ok"] = false, ["error"] = "raw event name too long" };
        var sessionId = Str(input["sessionId"]) is { Length: > 0 } s1 ? s1 : fallbackSessionId;
        if (string.IsNullOrEmpty(sessionId)) return new JsonObject { ["ok"] = false, ["error"] = "raw event sessionId is required" };
        var payload = input["payload"] is JsonObject p ? CloneObj(p) : new JsonObject();
        double? clientSeq = Num(input["seq"]) ?? Num(input["clientSeq"]);
        var ts = Str(input["ts"]) is { Length: > 0 } t ? t : nowIso;
        var effectiveSource = Str(input["source"]) is { Length: > 0 } src ? src : source;
        return new JsonObject
        {
            ["ok"] = true,
            ["value"] = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["source"] = effectiveSource,
                ["sessionId"] = sessionId,
                ["ts"] = ts,
                ["name"] = name,
                ["payload"] = payload,
                ["clientSeq"] = clientSeq.HasValue ? JsonValue.Create(clientSeq.Value) : null,
            },
        };
    }

    public static JsonObject RawToStoryEvent(JsonObject raw)
    {
        var payload = raw["payload"] as JsonObject ?? new JsonObject();
        var ids = new List<string>();
        void AddId(JsonNode? node)
        {
            if (node is JsonValue v)
            {
                if (v.TryGetValue<string>(out var s)) { if (!ids.Contains(s)) ids.Add(s); }
                else if (Num(node) is double d) { var sNum = JsNumber(d); if (!ids.Contains(sNum)) ids.Add(sNum); }
            }
        }
        if (payload["actorIds"] is JsonArray actorArr)
            foreach (var n in actorArr) AddId(n);
        foreach (var field in new[] { "heroId", "hero", "player", "playerId", "actorId" })
            AddId(payload[field]);
        JsonNode? worldPlace = payload["worldPlace"] ?? payload["place"] ?? payload["pos"];
        var sessionId = Str(raw["sessionId"]) ?? "";
        var seqNode = raw["seq"] is null ? JsonValue.Create(0d) : Clone(raw["seq"]);
        var ev = new JsonObject
        {
            ["id"] = $"evt-{sessionId}-{JsNumber(Num(seqNode) ?? 0)}",
            ["sessionId"] = sessionId,
            ["seq"] = seqNode,
            ["ts"] = raw.ContainsKey("ts") && raw["ts"] is not null ? Clone(raw["ts"]) : null,
            ["type"] = raw.ContainsKey("name") && raw["name"] is not null ? Clone(raw["name"]) : null,
            ["actorIds"] = new JsonArray(ids.Select(id => (JsonNode?)id).ToArray()),
            ["eventIds"] = new JsonArray(raw.ContainsKey("eventId") && raw["eventId"] is not null
                ? Clone(raw["eventId"])
                : $"raw:{JsNumber(Num(seqNode) ?? 0)}"),
            ["payload"] = CloneObj(payload),
        };
        if (worldPlace is not null) ev["worldPlace"] = Clone(worldPlace);
        if (raw.ContainsKey("clientSeq") && raw["clientSeq"] is not null) ev["clientSeq"] = Clone(raw["clientSeq"]);
        if (raw.ContainsKey("source") && raw["source"] is JsonValue sourceVal && sourceVal.TryGetValue<string>(out var source) && source.Length > 0)
            ev["source"] = source;
        return ev;
    }

    // Funnel state
    readonly JsonObject _pack;
    readonly JsonObject _preset;
    readonly string _seedRef;
    readonly int _dedupeSize;
    readonly int _windowSize;
    readonly int _maxEvents;
    readonly int _maxBytes;
    readonly int _storyCapacity;
    readonly int _decisionCapacity;
    readonly int _packetCapacity;
    readonly int _rawCapacity;
    readonly HashSet<string> _noise = new(DefaultNoiseTypes, StringComparer.Ordinal);
    readonly List<string> _seenOrder = new();
    readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<JsonObject>> _windows = new(StringComparer.Ordinal);
    readonly Dictionary<string, EventPolicySession> _sessions = new(StringComparer.Ordinal);
    readonly List<string> _sessionOrder = new();
    readonly List<JsonObject> _storyEvents = new();
    readonly List<JsonObject> _decisions = new();
    readonly List<JsonObject> _packets = new();
    readonly List<JsonObject> _rawRing = new();
    int _nextSeq;
    readonly JsonObject _counts;

    public EventFunnelCore(JsonObject pack, JsonObject preset, string seedRef, JsonObject? limits = null)
    {
        _pack = pack;
        _preset = preset;
        _seedRef = seedRef;
        var lim = limits ?? new JsonObject();
        _rawCapacity = IntOf(lim["rawCapacity"], 4096);
        _dedupeSize = IntOf(lim["dedupeSize"], DefaultDedupeSize);
        _windowSize = IntOf(lim["windowSize"], DefaultWindowSize);
        _maxEvents = IntOf(lim["packetMaxEvents"], DefaultPacketMaxEvents);
        _maxBytes = IntOf(lim["packetMaxBytes"], DefaultPacketMaxBytes);
        _storyCapacity = IntOf(lim["storyLogCapacity"], 4096);
        _decisionCapacity = IntOf(lim["decisionLogCapacity"], 8192);
        _packetCapacity = IntOf(lim["packetLogCapacity"], 128);
        _counts = new JsonObject
        {
            ["rawTotal"] = 0d, ["storyTotal"] = 0d, ["decisionTotal"] = 0d, ["packetTotal"] = 0d,
            ["rawTypes"] = new JsonObject(), ["storyTypes"] = new JsonObject(),
            ["actions"] = new JsonObject
            {
                ["pass"] = 0d, ["drop"] = 0d, ["fold"] = 0d, ["digest"] = 0d, ["trigger_story"] = 0d,
            },
            ["reasons"] = new JsonObject(),
        };
    }

    static void TrimRing<T>(List<T> list, int capacity)
    {
        if (list.Count > capacity) list.RemoveRange(0, list.Count - capacity);
    }
    static void Bump(JsonObject map, string key)
    {
        var current = Num(map[key]) ?? 0;
        map[key] = current + 1;
    }

    EventPolicySession SessionFor(string sessionId)
    {
        if (_sessions.TryGetValue(sessionId, out var existing)) return existing;
        while (_sessions.Count >= 16 && _sessionOrder.Count > 0)
        {
            var oldest = _sessionOrder[0];
            _sessionOrder.RemoveAt(0);
            _sessions.Remove(oldest);
        }
        var session = new EventPolicySession(_pack, sessionId, _seedRef);
        _sessions[sessionId] = session;
        _sessionOrder.Add(sessionId);
        return session;
    }

    static string KeyString(JsonNode? value)
    {
        if (value is null) return "";
        if (value is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        if (value is JsonValue nv && (nv.TryGetValue<double>(out var d) || nv.TryGetValue<int>(out _) || nv.TryGetValue<long>(out _)))
            return JsNumber(Num(value) ?? 0);
        return value.ToJsonString();
    }

    JsonObject RunAssembler(JsonObject current, List<JsonObject>? window, JsonObject decision)
    {
        var selected = window is { Count: > 0 }
            ? window.Skip(Math.Max(0, window.Count - Math.Max(1, _maxEvents))).Select(w => CloneObj(w)).ToList()
            : new List<JsonObject> { CloneObj(current) };
        var trigger = new JsonObject
        {
            ["type"] = Clone(current["type"]),
            ["eventId"] = Clone(current["id"]),
            ["reason"] = Clone(decision["reason"]),
        };
        if (Str(decision["policy"]) == "gm-machine")
        {
            trigger["ruleId"] = decision.ContainsKey("ruleId") && decision["ruleId"] is not null ? Clone(decision["ruleId"]) : null;
            trigger["action"] = decision.ContainsKey("action") && decision["action"] is not null ? Clone(decision["action"]) : null;
            trigger["category"] = decision.ContainsKey("category") && decision["category"] is not null ? Clone(decision["category"]) : null;
            trigger["hints"] = decision.ContainsKey("hints") && decision["hints"] is not null ? Clone(decision["hints"]) : null;
        }
        var seqNode = current["seq"] ?? JsonValue.Create(0d);
        var sessionId = Str(current["sessionId"]) ?? "";
        var idText = JsNumber(Num(seqNode) ?? 0);
        var eventIds = new JsonArray(selected.Select(e => (JsonNode?)Clone(e["id"])).ToArray());
        var pointers = new JsonArray(selected.Select(e => (JsonNode?)new JsonObject
        {
            ["eventId"] = Clone(e["id"]),
            ["summary"] = $"{Str(e["type"]) ?? ""}@{JsNumber(Num(e["seq"]) ?? 0)}",
        }).ToArray());
        var beats = new JsonArray(selected.Select(e =>
        {
            var beat = new JsonObject
            {
                ["eventId"] = Clone(e["id"]),
                ["type"] = Clone(e["type"]),
                ["seq"] = Clone(e["seq"]),
                ["ts"] = Clone(e["ts"]),
            };
            if (e.ContainsKey("worldPlace") && e["worldPlace"] is not null) beat["worldPlace"] = Clone(e["worldPlace"]);
            return (JsonNode?)beat;
        }).ToArray());
        var packet = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["id"] = $"pkt-{sessionId}-{idText}",
            ["sessionId"] = sessionId,
            ["createdAt"] = Clone(current["ts"]),
            ["trigger"] = trigger,
            ["eventIds"] = eventIds,
            ["pointers"] = pointers,
            ["beats"] = beats,
            ["recap"] = null,
            ["pinned"] = null,
            ["allowedTools"] = new JsonArray(),
            ["budget"] = null,
        };
        int Size() => Encoding.UTF8.GetByteCount(packet.ToJsonString());
        while (Size() > _maxBytes && beats.Count > 1)
        {
            beats.RemoveAt(0);
            pointers.RemoveAt(0);
            eventIds.RemoveAt(0);
        }
        return packet;
    }

    public JsonObject Ingest(JsonObject? input, string fallbackSessionId = "", string source = "vcmi",
        string nowIso = "2026-01-01T00:00:00.000Z", string receivedAtIso = "2026-01-01T00:00:00.000Z")
    {
        var normalized = NormalizeRawEvent(input, fallbackSessionId, source, nowIso);
        if (!(normalized["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var ok) && ok))
            return new JsonObject { ["ok"] = false, ["error"] = Clone(normalized["error"]) };
        var raw = new JsonObject
        {
            ["seq"] = ++_nextSeq,
            ["receivedAt"] = receivedAtIso,
        };
        if (normalized["value"] is JsonObject val)
            foreach (var pair in val) raw[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
        _counts["rawTotal"] = Num(_counts["rawTotal"]) + 1;
        Bump((JsonObject)_counts["rawTypes"]!, Str(raw["name"]) ?? "");
        _rawRing.Add(CloneObj(raw));
        TrimRing(_rawRing, _rawCapacity);
        return Process(raw);
    }

    JsonObject Process(JsonObject raw)
    {
        var candidateEvent = RawToStoryEvent(raw);
        List<JsonObject>? candidateWindow = null;
        JsonObject? candidateDecision = null;
        JsonObject? candidatePacket = null;
        var dropped = false;

        // 1. filter
        if (_noise.Contains(Str(candidateEvent["type"]) ?? ""))
        {
            dropped = true;
            candidateDecision = new JsonObject
            {
                ["action"] = "drop", ["reason"] = "noise", ["policy"] = "filter",
                ["ruleId"] = $"filter.noise:{Str(candidateEvent["type"]) ?? ""}",
            };
        }
        // 2. normalize-dedupe
        if (!dropped)
        {
            var key = $"{Str(candidateEvent["sessionId"]) ?? ""}:{(candidateEvent.ContainsKey("clientSeq") && candidateEvent["clientSeq"] is not null && Num(candidateEvent["clientSeq"]) is double cs ? JsNumber(cs) : JsNumber(Num(candidateEvent["seq"]) ?? 0))}:{Str(candidateEvent["type"]) ?? ""}";
            if (_seen.Contains(key))
            {
                _seenOrder.Remove(key); _seenOrder.Add(key);
                dropped = true;
                candidateDecision = new JsonObject
                {
                    ["action"] = "drop", ["reason"] = "duplicate", ["policy"] = "normalize-dedupe", ["ruleId"] = "dedupe.key",
                };
            }
            else
            {
                _seen.Add(key); _seenOrder.Add(key);
                while (_seen.Count > _dedupeSize) { var oldest = _seenOrder[0]; _seenOrder.RemoveAt(0); _seen.Remove(oldest); }
                candidateEvent["type"] = JsonValue.Create(Str(candidateEvent["type"]) ?? "null");
                var actors = new JsonArray((candidateEvent["actorIds"] as JsonArray ?? new JsonArray())
                    .Select(n => KeyString(n)).Distinct(StringComparer.Ordinal).Select(s => (JsonNode?)s).ToArray());
                candidateEvent["actorIds"] = actors;
                if (candidateEvent["payload"] is not JsonObject && candidateEvent["payload"] is not JsonArray)
                    candidateEvent["payload"] = new JsonObject();
            }
        }
        // 3. aggregator
        if (!dropped)
        {
            var sessionId = Str(candidateEvent["sessionId"]) ?? "";
            if (!_windows.TryGetValue(sessionId, out var window))
                _windows[sessionId] = window = new List<JsonObject>();
            window.Add(CloneObj(candidateEvent));
            if (window.Count > _windowSize) window.RemoveRange(0, window.Count - _windowSize);
            candidateWindow = window.Select(CloneObj).ToList();
        }
        // 4. decision stage
        if (!dropped)
        {
            var sessionId = Str(candidateEvent["sessionId"]) ?? "";
            var session = SessionFor(sessionId);
            var result = EventPolicyCore.DecideEvent(_pack, _preset, session, candidateEvent);
            candidateDecision = CloneObj((JsonObject)result["decision"]!);
            var action = Str(candidateDecision["action"]) ?? "";
            if (action is "drop" or "fold") dropped = true;
        }
        // 5. assembler
        if (!dropped)
            candidatePacket = RunAssembler(candidateEvent, candidateWindow,
                candidateDecision ?? new JsonObject { ["reason"] = "skeleton.pass" });
        if (candidateDecision is null)
            candidateDecision = new JsonObject { ["action"] = "pass", ["reason"] = "skeleton.pass", ["policy"] = "pipeline-default" };

        _storyEvents.Add(CloneObj(candidateEvent));
        TrimRing(_storyEvents, _storyCapacity);
        _counts["storyTotal"] = Num(_counts["storyTotal"]) + 1;
        Bump((JsonObject)_counts["storyTypes"]!, Str(candidateEvent["type"]) ?? "");

        var seqNode = raw["seq"] ?? JsonValue.Create(0d);
        var sessionIdText = Str(raw["sessionId"]) ?? "";
        var seqText = JsNumber(Num(seqNode) ?? 0);
        var decisionRecord = new JsonObject
        {
            ["id"] = $"dec-{sessionIdText}-{seqText}",
            ["seq"] = Clone(seqNode),
            ["sessionId"] = sessionIdText,
            ["eventIds"] = new JsonArray(Clone(candidateEvent["id"])),
            ["action"] = Clone(candidateDecision["action"]),
            ["reason"] = Clone(candidateDecision["reason"]),
            ["policy"] = candidateDecision.ContainsKey("policy") && candidateDecision["policy"] is not null
                ? Clone(candidateDecision["policy"]) : "placeholder",
            ["createdAt"] = Clone(candidateEvent["ts"]),
        };
        foreach (var key in new[] { "ruleId", "category", "score", "rng", "hints", "outcome" })
            if (candidateDecision.ContainsKey(key)) decisionRecord[key] = Clone(candidateDecision[key]);
        _decisions.Add(CloneObj(decisionRecord));
        TrimRing(_decisions, _decisionCapacity);
        _counts["decisionTotal"] = Num(_counts["decisionTotal"]) + 1;
        var actionFinal = Str(candidateDecision["action"]) ?? "";
        Bump((JsonObject)_counts["actions"]!, actionFinal);
        Bump((JsonObject)_counts["reasons"]!, Str(candidateDecision["reason"]) ?? "");

        var sid = Str(candidateEvent["sessionId"]) ?? "";
        if (actionFinal == "drop" && _windows.TryGetValue(sid, out var dropWindow))
        {
            var idx = dropWindow.FindIndex(e => Str(e["id"]) == Str(candidateEvent["id"]));
            if (idx >= 0) dropWindow.RemoveAt(idx);
        }
        JsonObject? packetOut = null;
        if (!dropped && actionFinal is "pass" or "digest" or "trigger_story" && candidatePacket is not null)
        {
            packetOut = CloneObj(candidatePacket);
            _packets.Add(CloneObj(packetOut));
            TrimRing(_packets, _packetCapacity);
            _counts["packetTotal"] = Num(_counts["packetTotal"]) + 1;
        }
        if (!dropped && actionFinal is "digest" or "trigger_story" && _windows.TryGetValue(sid, out var consumeWindow))
        {
            var curSeq = Num(candidateEvent["seq"]) ?? 0;
            for (var i = consumeWindow.Count - 1; i >= 0; i--)
                if ((Num(consumeWindow[i]["seq"]) ?? 0) <= curSeq) consumeWindow.RemoveAt(i);
        }
        return new JsonObject
        {
            ["ok"] = true,
            ["raw"] = Clone(raw),
            ["storyEvent"] = Clone(candidateEvent),
            ["decision"] = decisionRecord,
            ["packet"] = packetOut is null ? null : Clone(packetOut),
        };
    }

    public JsonObject GetCounts() => CloneObj(_counts);
}
