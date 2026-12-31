using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Time;

/// <summary>One clock event row as stored in an engine-state blob (raw preserved for spread-append).</summary>
public sealed record ClockEvent(string EventId, double? Ordinal, JsonObject Raw);

/// <summary>Engine-state row seen by the active-event selector.</summary>
public sealed record ClockLedgerRow(string? MessageId, long SwipeIndex, bool Committed, string State);

/// <summary>
/// Pure logic from snapshot <c>ext/clock-ledger.service.ts</c> (W8 T8.2e-1): time-driven
/// effects are additive per visible anchor; storage replaces an anchor, so append keeps
/// only that anchor's prior events, never another swipe's. DB I/O stays host-side.
/// </summary>
public static class ClockLedger
{
    static bool TryNum(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out value)) return double.IsFinite(value);
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    static List<JsonNode?> RawEventsOf(JsonNode? parsed)
    {
        if (parsed is not JsonObject row) return new List<JsonNode?>();
        var events = new List<JsonNode?>();
        var rowEvents = row["events"];
        if (rowEvents is not null)
        {
            if (rowEvents is JsonArray direct)
                events.AddRange(direct.Select(e => e?.DeepCloneNode()));
            else
                return events; // non-array truthy events is not an event list
            return FilterRaw(events);
        }
        // [row.receipt, ...(row.recentReceipts ?? [])].flatMap(receipt => receipt?.events ?? [])
        var receipts = new List<JsonNode?>();
        if (row["receipt"] is not null) receipts.Add(row["receipt"]);
        if (row["recentReceipts"] is JsonArray recents) receipts.AddRange(recents);
        foreach (var receipt in receipts)
        {
            if (receipt is JsonObject ro && ro["events"] is JsonArray receiptEvents)
                events.AddRange(receiptEvents.Select(e => e?.DeepCloneNode()));
        }
        return FilterRaw(events);
    }

    static List<JsonNode?> FilterRaw(List<JsonNode?> events) =>
        events.Where(e => e is JsonObject obj && obj["eventId"] is JsonValue v && v.TryGetValue<string>(out _)).ToList();

    static List<JsonNode?> RawEventsFromState(string state) => RawEventsOf(JsonNode.Parse(state));

    /// <summary>Events of an engine-state blob: top-level events, else receipt/recentReceipts events.</summary>
    public static IReadOnlyList<ClockEvent> EventsFromState(string state)
    {
        var output = new List<ClockEvent>();
        foreach (var raw in RawEventsFromState(state))
        {
            var obj = (JsonObject)raw!;
            var eventId = obj["eventId"] is JsonValue v && v.TryGetValue<string>(out var id) ? id : null;
            if (eventId is null) continue;
            double? ordinal = TryNum(obj["ordinal"], out var o) ? o : null;
            output.Add(new ClockEvent(eventId, ordinal, obj));
        }
        return output;
    }

    /// <summary>
    /// Committed rows on the active swipe only, deduped by eventId (first seen wins), sorted
    /// by ordinal ascending (absent ordinal = 0; stable).
    /// </summary>
    public static IReadOnlyList<ClockEvent> SelectActiveEvents(
        IReadOnlyList<ClockLedgerRow> rows,
        IReadOnlyDictionary<string, long> activeSwipeByMessageId)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var events = new List<ClockEvent>();
        foreach (var row in rows)
        {
            if (!row.Committed) continue;
            if (!string.IsNullOrEmpty(row.MessageId)
                && (!activeSwipeByMessageId.TryGetValue(row.MessageId, out var swipe) || swipe != row.SwipeIndex))
                continue;
            foreach (var ev in EventsFromState(row.State))
            {
                if (!seen.Add(ev.EventId)) continue;
                events.Add(ev);
            }
        }
        return events.OrderBy(e => e.Ordinal ?? 0).ToList();
    }

    static JsonNode? CloneNode(JsonNode? node, JsonObject target) =>
        node is null ? null : JsonNode.Parse(node.ToJsonString());

    static string JsNumberString(double value) =>
        Math.Floor(value) == value && Math.Abs(value) < 1e15
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>
    /// New engine-state JSON for an anchor after appending pending events that are non-empty
    /// and unseen; ordinal continues after existing global ordinals (pre-increment). Returns
    /// null when nothing was added (blueprint skips the storage write).
    /// </summary>
    public static string? AppendPending(
        IReadOnlyList<ClockEvent> existingGlobal,
        string? currentRowState,
        IReadOnlyList<JsonObject> pending)
    {
        var ordinal = 0.0;
        var seen = new HashSet<string>(existingGlobal.Select(e => e.EventId), StringComparer.Ordinal);
        foreach (var ev in existingGlobal) ordinal = Math.Max(ordinal, (ev.Ordinal ?? 0) + 1);

        var events = currentRowState is null ? new List<JsonNode?>() : RawEventsFromState(currentRowState);
        var initial = events.Count;
        foreach (var ev in pending)
        {
            var eventId = ev["eventId"] is JsonValue v && v.TryGetValue<string>(out var id) ? id : null;
            if (string.IsNullOrEmpty(eventId) || seen.Contains(eventId!)) continue;
            var clone = JsonNode.Parse(ev.ToJsonString())!.AsObject();
            clone["ordinal"] = ordinal++;
            events.Add(clone);
            seen.Add(eventId!);
        }
        if (events.Count == initial) return null;

        var array = new JsonArray();
        foreach (var ev in events) array.Add(CloneNode(ev, new JsonObject()));
        return new JsonObject { ["schemaVersion"] = 1, ["events"] = array }.ToJsonString();
    }
}

internal static class JsonNodeCloneExtensions
{
    internal static JsonNode? DeepCloneNode(this JsonNode? node) =>
        node is null ? null : JsonNode.Parse(node.ToJsonString());
}
