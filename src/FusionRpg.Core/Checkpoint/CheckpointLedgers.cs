using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Checkpoint;

/// <summary>
/// Merge append-only extension ledger rows (snapshot <c>ext/checkpoint-ledgers.ts</c>,
/// W8 T8.2d-1). Event ledgers carry <c>{ schemaVersion, events: [...] }</c>; <c>.sim</c> rows
/// merge receipts by receiptId/serial; P1 person rows merge by personId; unknown shapes fall
/// back to the last row so no newest state is lost.
/// </summary>
public static class CheckpointLedgers
{
    public static readonly IReadOnlyList<string> MultiRowCheckpointEngineTypes =
        CheckpointMetadata.ExtensionLedgerEngineTypes;

    static bool TryNum(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out value)) return true;
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string JsString(JsonNode? node)
    {
        if (node is null) return "";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (TryNum(v, out var d))
            {
                if (Math.Floor(d) == d && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
                return d.ToString("R", CultureInfo.InvariantCulture);
            }
        }
        return node.ToJsonString();
    }

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    public static string? MergeExtensionLedgerRows(IReadOnlyList<string> rows)
    {
        if (rows.Count == 0) return null;
        if (rows.Count == 1) return rows[0];

        var parsed = new List<JsonNode?>();
        foreach (var row in rows)
        {
            try
            {
                parsed.Add(JsonNode.Parse(row));
            }
            catch
            {
                return rows[^1];
            }
        }

        // P1 rows can materialize different subsets; a later batch supersedes only its own people.
        if (parsed.All(node => node is JsonObject obj && obj["persons"] is JsonArray))
        {
            var order = new List<string>();
            var people = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
            foreach (var node in parsed)
            {
                var persons = (JsonArray)((JsonObject)node!)["persons"]!;
                foreach (var person in persons)
                {
                    if (person is not JsonObject p) continue;
                    var personId = Str(p["personId"]);
                    if (string.IsNullOrEmpty(personId)) continue;
                    if (!people.ContainsKey(personId)) order.Add(personId);
                    people[personId] = p;
                }
            }
            if (order.Count > 0)
            {
                var last = JsonRecord.CloneObject((JsonObject)parsed[^1]!);
                var merged = new JsonArray();
                foreach (var id in order) merged.Add(Clone(people[id]));
                last["persons"] = merged;
                return last.ToJsonString();
            }
        }

        // .sim rows: receipt + recentReceipts merge by receiptId/serial.
        var allSimRows = parsed.All(node => node is JsonObject obj &&
            (obj.ContainsKey("receipt") || obj["recentReceipts"] is JsonArray));
        if (allSimRows)
        {
            var order = new List<string>();
            var byId = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            void Consider(JsonNode? value)
            {
                if (value is not JsonObject receipt) return;
                string id;
                var receiptId = Str(receipt["receiptId"]);
                if (!string.IsNullOrEmpty(receiptId)) id = receiptId!;
                else
                {
                    var serial = TryNum(receipt["serial"], out var sn) ? sn : 0;
                    var requestId = Str(receipt["requestId"]) ?? "";
                    id = $"serial:{JsNumberString(serial)}:{requestId}";
                }
                var prevSerial = -1.0;
                var nextSerial = -1.0;
                if (byId.TryGetValue(id, out var previous) && TryNum(previous["serial"], out var ps)) prevSerial = ps;
                if (TryNum(receipt["serial"], out var ns)) nextSerial = ns;
                if (previous is null || nextSerial >= prevSerial)
                {
                    if (!byId.ContainsKey(id)) order.Add(id);
                    byId[id] = receipt;
                }
            }
            foreach (var node in parsed)
            {
                var record = (JsonObject)node!;
                if (record["receipt"] is JsonObject single) Consider(single);
                if (record["recentReceipts"] is JsonArray recents)
                    foreach (var receipt in recents) Consider(receipt);
            }
            var receipts = order.Select(id => byId[id]).ToList();
            receipts = receipts
                .OrderBy(r => TryNum(r["serial"], out var s) ? s : 0)
                .ThenBy(r => JsString(r["receiptId"]), StringComparer.InvariantCulture)
                .ToList();
            if (receipts.Count == 0) return rows[^1];
            var merged = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["receipt"] = Clone(receipts[^1]),
            };
            var recent = new JsonArray();
            foreach (var receipt in receipts) recent.Add(Clone(receipt));
            merged["recentReceipts"] = recent;
            return merged.ToJsonString();
        }

        // Event ledgers merge events deduped by eventId; first record's shape preserved.
        var allEvents = parsed.All(node => node is JsonObject obj && obj["events"] is JsonArray);
        if (!allEvents) return rows[^1];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var events = new JsonArray();
        foreach (var node in parsed)
        {
            foreach (var ev in (JsonArray)((JsonObject)node!)["events"]!)
            {
                var eventId = ev is JsonObject eo ? Str(eo["eventId"]) : null;
                if (!string.IsNullOrEmpty(eventId))
                {
                    if (!seen.Add(eventId!)) continue;
                }
                events.Add(Clone(ev));
            }
        }
        var first = JsonRecord.CloneObject((JsonObject)parsed[0]!);
        first["events"] = events;
        return first.ToJsonString();
    }

    static string JsNumberString(double d) =>
        Math.Floor(d) == d && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString("R", CultureInfo.InvariantCulture);
}
