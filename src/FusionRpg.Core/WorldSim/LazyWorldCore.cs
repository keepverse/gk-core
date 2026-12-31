using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record FrozenRef(string Kind, string Id, double Seed);

public sealed record PresenceSpan(double FromDay, double ToDay, string PlaceId);

public sealed record LazyRefPresence(FrozenRef Ref, IReadOnlyList<PresenceSpan> Spans);

public sealed record DayWindow(double From, double To);

public sealed record MeetingOutcome(string Kind, double? Day = null, string? PlaceId = null, string? Reason = null);

public sealed record Materialized(IReadOnlyList<JsonObject> Trace, JsonObject? Detail = null);

public sealed record CulledAnchor(double Day, double Culled, double RecoveryPerDay);

public sealed record ResumePlan(bool CanResume, string? Reason = null, string? Outcome = null);

public sealed record ResolveOnceResult(JsonObject Scene, bool ResolvedNow, string? Outcome = null, string? Reason = null);

public interface ILazyPressReader
{
    IReadOnlyDictionary<string, double> At(string placeId, double day);
}

/// <summary>
/// Lazy world closed-form helpers + proxy continuity + unfinished-scene pure rules from
/// snapshot <c>shared/features/ext/lazy-world.ts</c> (W8 T8.3-3b-2b-2b). Golden vectors
/// from snapshot TS under Node 25. Press channel names mirror <c>press.ts</c>; T8.4
/// press fold delegates/consumes this reader interface.
/// </summary>
public static class LazyWorldCore
{
    public const double BucketDays = 7;
    public const double PressWindowDays = 400;

    public static readonly IReadOnlyList<string> PressChannels = new[]
    {
        "food", "violence", "disease", "unrest", "trade", "weather", "extraction", "passage", "ruin",
    };

    static double JsRound(double value) => Math.Floor(value + 0.5);

    static string JsText(double value) => JsJson.NumberToString(value);

    static string JsText(JsonNode? node)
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
        return node.ToJsonString();
    }

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        JsonValue v when v.TryGetValue<long>(out var l) => l != 0,
        JsonValue v when v.TryGetValue<int>(out var i) => i != 0,
        _ => true,
    };

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out var d)) { value = d; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    static double NumberOf(JsonNode? node)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
            if (v.TryGetValue<string>(out var s))
            {
                if (s.Trim().Length == 0) return 0;
                return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN;
            }
        }
        return double.NaN;
    }

    static string NumLabel(double value) => JsJson.NumberToString(value);

    public static double BucketOf(double day)
    {
        var d = Math.Floor(day);
        return Math.Floor((Math.Max(1, d) - 1) / BucketDays);
    }

    public static double BucketFirstDay(double bucket) => bucket * BucketDays + 1;

    public static IReadOnlyList<double> BucketsIn(double fromDay, double toDay)
    {
        var from = BucketOf(Math.Max(1, fromDay));
        var to = BucketOf(Math.Max(fromDay, toDay));
        var output = new List<double>();
        if (double.IsNaN(from) || double.IsNaN(to)) return output;
        for (var b = from; b <= to; b += 1) output.Add(b);
        return output;
    }

    static double HashNumber(double seed, params string[] keys) =>
        SimHash.String($"{NumLabel(seed)}:{string.Join(":", keys)}") / 4294967296.0;

    public static JsonObject PeekClosed(FrozenRef reference, double day)
    {
        var d = Math.Max(1, Math.Floor(day));
        var b = BucketOf(d);
        var p = HashNumber(reference.Seed, reference.Kind, reference.Id, NumLabel(b));
        return new JsonObject
        {
            ["prosperity"] = JsRound(30 + p * 50),
            ["population"] = JsRound(50 + HashNumber(reference.Seed, reference.Kind, reference.Id, "pop", NumLabel(b)) * 950),
            ["pressure"] = JsRound(HashNumber(reference.Seed, reference.Kind, reference.Id, "pressure", NumLabel(b)) * 100),
            ["alarm"] = JsRound(HashNumber(reference.Seed, reference.Kind, reference.Id, "alarm", NumLabel(b)) * 100),
        };
    }

    public static JsonObject ApplyShock(JsonObject state, JsonObject shock)
    {
        var next = CloneObj(state);
        var data = shock["data"] as JsonObject;
        var delta = 0.0;
        if (data is not null && data.TryGetPropertyValue("delta", out var deltaNode) && deltaNode is not null)
            delta = NumberOf(deltaNode);
        if (!double.IsFinite(delta)) return next;
        var prosperity = TryNumber(next["prosperity"], out var p) && double.IsFinite(p) ? p : 50;
        var alarm = TryNumber(next["alarm"], out var a) && double.IsFinite(a) ? a : 0;
        next["prosperity"] = Math.Max(0, Math.Min(100, prosperity + delta));
        next["alarm"] = Math.Max(0, Math.Min(100, alarm + Math.Abs(delta)));
        return next;
    }

    public static double CulledAt(CulledAnchor anchor, double day)
    {
        var elapsed = Math.Max(0, Math.Floor(day) - Math.Floor(anchor.Day));
        return Math.Max(0, anchor.Culled - anchor.RecoveryPerDay * elapsed);
    }

    public static JsonObject SnapToCommitted(JsonObject coarse, FrozenRef reference, double day, JsonArray? bindings = null)
    {
        var output = CloneObj(coarse);
        if (bindings is null) return output;
        foreach (var item in bindings)
        {
            if (item is not JsonObject binding) continue;
            var refId = binding["refId"];
            if (refId is not null && Truthy(refId) && !(refId is JsonValue rv && rv.TryGetValue<string>(out var refStr) && refStr == reference.Id))
                continue;
            var kind = binding["kind"];
            if (kind is not null && Truthy(kind) && !(kind is JsonValue kv && kv.TryGetValue<string>(out var kindStr) && kindStr == reference.Kind))
                continue;
            var field = binding["field"];
            var value = binding["value"];
            if (field is not null && Truthy(field) && field is JsonValue fv && fv.TryGetValue<string>(out var fieldName)
                && value is not null && (value is JsonValue vv && (vv.TryGetValue<double>(out _) || vv.TryGetValue<long>(out _) || vv.TryGetValue<int>(out _))))
                output[fieldName] = Clone(value);
        }
        return output;
    }

    public static Materialized Materialize(double seed, FrozenRef reference, double fromDay, double toDay,
        ILazyPressReader presses, string depth)
    {
        var trace = new List<JsonObject>();
        foreach (var b in BucketsIn(fromDay, toDay))
        {
            var day = BucketFirstDay(b);
            if (day < fromDay || day > toDay) continue;
            var rng = HashNumber(seed, reference.Kind, reference.Id, "materialize", NumLabel(b));
            var press = presses.At(reference.Id, day);
            var pressure = PressChannels.Sum(channel => press.TryGetValue(channel, out var value) ? value : 0) / PressChannels.Count;
            if (rng + pressure / 2000 > 0.82)
            {
                trace.Add(new JsonObject
                {
                    ["eventId"] = $"shock:{reference.Id}:{NumLabel(b)}",
                    ["atMinute"] = day * 1440,
                    ["day"] = day,
                    ["refId"] = reference.Id,
                    ["kind"] = "materialized",
                    ["data"] = new JsonObject { ["pressure"] = JsRound(pressure) },
                });
            }
        }
        return new Materialized(trace, depth == "L3" ? PeekClosed(reference, toDay) : null);
    }

    static int CompareShock(JsonObject a, JsonObject b)
    {
        var am = TryNumber(a["atMinute"], out var amv) ? amv : double.NaN;
        var bm = TryNumber(b["atMinute"], out var bmv) ? bmv : double.NaN;
        var diff = am - bm;
        if (diff != 0 && !double.IsNaN(diff)) return diff < 0 ? -1 : 1;
        var ae = a["eventId"] is JsonValue ev && ev.TryGetValue<string>(out var es) ? es : "";
        var be = b["eventId"] is JsonValue evb && evb.TryGetValue<string>(out var bsb) ? bsb : "";
        return string.CompareOrdinal(ae, be);
    }

    public sealed class LazyWorldInstance
    {
        readonly double seed;
        readonly ILazyPressReader presses;
        readonly Dictionary<string, JsonObject> shocks = new(StringComparer.Ordinal);
        readonly List<JsonObject> shockOrder = new();

        public LazyWorldInstance(double seed, ILazyPressReader presses)
        {
            this.seed = seed;
            this.presses = presses;
        }

        IReadOnlyList<JsonObject> Through(FrozenRef reference, double day)
        {
            var output = new List<JsonObject>();
            foreach (var shock in shockOrder)
            {
                var refId = shock["refId"] is JsonValue rv && rv.TryGetValue<string>(out var rid) ? rid : null;
                if (refId != reference.Id) continue;
                var refKind = shock["refKind"];
                if (refKind is not null && Truthy(refKind)
                    && !(refKind is JsonValue kv && kv.TryGetValue<string>(out var ks) && ks == reference.Kind))
                    continue;
                var shockDay = TryNumber(shock["day"], out var sd) ? sd : double.NaN;
                if (!(shockDay <= day)) continue;
                output.Add(shock);
            }
            output.Sort(CompareShock);
            return output;
        }

        public JsonObject Peek(FrozenRef reference, double day)
        {
            var state = PeekClosed(reference, day);
            foreach (var shock in Through(reference, day)) state = ApplyShock(state, shock);
            return state;
        }

        public Materialized? Touch(FrozenRef reference, double day, string depth)
        {
            var pushed = Through(reference, day);
            if (pushed.Count == 0 && depth == "L2") return null;
            var result = Materialize(seed, reference, 1, day, presses, depth);
            var trace = new List<JsonObject>();
            foreach (var entry in result.Trace) trace.Add(CloneObj(entry));
            foreach (var entry in pushed) trace.Add(CloneObj(entry));
            trace.Sort(CompareShock);
            return depth == "L3"
                ? new Materialized(trace, Peek(reference, day))
                : new Materialized(trace, null);
        }

        public void Push(JsonObject shock)
        {
            var eventId = shock["eventId"] is JsonValue ev && ev.TryGetValue<string>(out var es) ? es : "undefined";
            if (shocks.ContainsKey(eventId)) return;
            var cloned = CloneObj(shock);
            shocks[eventId] = cloned;
            shockOrder.Add(cloned);
        }

        public JsonObject SnapToCommitted(JsonObject coarse, FrozenRef reference, double day, JsonArray? bindings = null) =>
            LazyWorldCore.SnapToCommitted(coarse, reference, day, bindings);
    }

    public static LazyWorldInstance CreateLazyWorld(double seed, ILazyPressReader presses) => new(seed, presses);

    public static MeetingOutcome FirstIntersection(LazyRefPresence a, LazyRefPresence b, DayWindow window, double? epochDay = null)
    {
        var from = Math.Max(1, Math.Floor(window.From));
        var to = Math.Max(from, Math.Floor(window.To));
        if (epochDay.HasValue && to < epochDay.Value) return new MeetingOutcome("unknown", Reason: "before-epoch");
        var effectiveFrom = epochDay.HasValue ? Math.Max(from, epochDay.Value) : from;
        var sortedA = a.Spans.OrderBy(span => span.FromDay).ThenBy(span => span.PlaceId, StringComparer.Ordinal).ToList();
        var sortedB = b.Spans.OrderBy(span => span.FromDay).ThenBy(span => span.PlaceId, StringComparer.Ordinal).ToList();
        double? firstDay = null;
        string? firstPlace = null;
        foreach (var sa in sortedA)
        {
            foreach (var sb in sortedB)
            {
                if (sa.PlaceId != sb.PlaceId) continue;
                var start = Math.Max(effectiveFrom, Math.Max(sa.FromDay, sb.FromDay));
                var end = Math.Min(to, Math.Min(sa.ToDay, sb.ToDay));
                if (start <= end && (!firstDay.HasValue || start < firstDay.Value
                    || (start == firstDay.Value && string.CompareOrdinal(sa.PlaceId, firstPlace) < 0)))
                {
                    firstDay = start;
                    firstPlace = sa.PlaceId;
                }
            }
        }
        if (firstDay.HasValue) return new MeetingOutcome("met", Day: firstDay.Value, PlaceId: firstPlace);
        if (effectiveFrom > to) return new MeetingOutcome("missed", Reason: "outside-window");
        if (sortedA.Count == 0 || sortedB.Count == 0) return new MeetingOutcome("missed", Reason: "no-presence-data");
        return new MeetingOutcome("missed", Reason: "no-overlap");
    }

    // ── Unfinished scene (03-df-transition) ─────────────────────────────────

    static string? StrOf(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string JsStringify(JsonNode? node) => JsJson.Stringify(node);

    static List<string> StringList(JsonNode? node)
    {
        var output = new List<string>();
        if (node is JsonArray array)
            foreach (var item in array)
                if (item is JsonValue v && v.TryGetValue<string>(out var s)) output.Add(s);
        return output;
    }

    static JsonNode? CloneNodeOrNull(JsonNode? node) => Clone(node);

    public static ResumePlan ResumeUnfinishedScene(JsonObject scene, double nowMinute,
        IReadOnlyList<string> presentPeople, IReadOnlyList<string>? capturedPeople = null)
    {
        var resolved = StrOf(scene["resolved"]);
        if (!string.IsNullOrEmpty(resolved))
        {
            var resolvedReason = scene.TryGetPropertyValue("resolvedReason", out var reasonNode) && reasonNode is not null
                ? StrOf(reasonNode) ?? "expired"
                : "expired";
            return new ResumePlan(false, resolvedReason, resolved);
        }
        var onExpire = StrOf(scene["onExpire"]) == "accepted" ? "expired" : StrOf(scene["onExpire"]) ?? "";
        var deadline = TryNumber(scene["deadlineMinute"], out var dl) ? dl : double.NaN;
        if (nowMinute >= deadline) return new ResumePlan(false, "expired", onExpire);
        var people = StringList(scene["people"]);
        var captured = capturedPeople ?? Array.Empty<string>();
        if (people.Any(person => captured.Contains(person))) return new ResumePlan(false, "person-captured", onExpire);
        if (people.Any(person => !presentPeople.Contains(person))) return new ResumePlan(false, "person-left", onExpire);
        return new ResumePlan(true);
    }

    public static ResolveOnceResult ResolveUnfinishedOnce(JsonObject scene, double nowMinute,
        IReadOnlyList<string> presentPeople, IReadOnlyList<string>? capturedPeople = null)
    {
        var plan = ResumeUnfinishedScene(scene, nowMinute, presentPeople, capturedPeople);
        if (plan.CanResume) return new ResolveOnceResult(CloneObj(scene), false);
        var alreadyResolved = StrOf(scene["resolved"]);
        if (!string.IsNullOrEmpty(alreadyResolved))
            return new ResolveOnceResult(CloneObj(scene), false, alreadyResolved, plan.Reason);
        var onExpire = StrOf(scene["onExpire"]) ?? "";
        var outcome = plan.Outcome ?? onExpire;
        var updated = CloneObj(scene);
        updated["resolved"] = outcome;
        var deadline = TryNumber(scene["deadlineMinute"], out var dl) ? dl : double.NaN;
        updated["resolvedAtMinute"] = plan.Reason == "expired" ? deadline : nowMinute;
        if (plan.Reason is not null) updated["resolvedReason"] = plan.Reason;
        return new ResolveOnceResult(updated, true, outcome, plan.Reason);
    }
}
