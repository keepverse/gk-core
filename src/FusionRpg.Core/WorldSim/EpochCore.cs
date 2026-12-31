using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record WorldEpoch(
    double FromDay,
    double FromMinute,
    double Seed,
    JsonNode Compact,
    string ReceiptId,
    string Digest,
    JsonObject? Extra = null)
{
    public JsonObject ToJson()
    {
        var obj = new JsonObject
        {
            ["fromDay"] = FromDay,
            ["fromMinute"] = FromMinute,
            ["seed"] = Seed,
            ["compact"] = Compact is null ? null : JsonNode.Parse(Compact.ToJsonString()),
            ["receiptId"] = ReceiptId,
            ["digest"] = Digest,
        };
        if (Extra is not null)
            foreach (var pair in Extra)
                obj[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
        return obj;
    }
}

public sealed record WorldEpochRead(bool Ok, WorldEpoch? Epoch = null, string? Code = null);

/// <summary>
/// SIM2 WorldEpoch contracts from snapshot <c>shared/features/ext/epoch.ts</c> plus pure
/// helpers of <c>ext/epoch.service.ts</c> (epochFromState, ledgerCursor, ledgerSinceFold)
/// — W8 T8.3-3b-2b-2a. DB epoch persistence/fold orchestration stays host/Data until the
/// world-ledger and D12 storage ports land; this file owns the portable six-field epoch,
/// strict reader and ledger skip proofs.
/// </summary>
public static class EpochCore
{
    public const string EpochGameType = "experience:marinara-engine.epoch";
    public const double EpochSchemaVersion = 1;
    public const double SeedVersion = 2;

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static double JsRound(double value) => Math.Floor(value + 0.5);

    static double ToUint32(double value)
    {
        if (!double.IsFinite(value)) return 0;
        var truncated = Math.Truncate(value);
        var modulo = truncated % 4294967296.0;
        if (modulo < 0) modulo += 4294967296.0;
        return modulo;
    }

    static double NormalizeSeed(double value) => ToUint32(Math.Abs(Math.Truncate(value)));

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out var d)) { value = d; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && Math.Truncate(value) == value && Math.Abs(value) <= 9007199254740991.0;

    static string JsText(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsJson.NumberToString(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }

    public static double WorldDay(double fromDay, double fromMinute, double minute)
    {
        var safeMinute = double.IsFinite(minute) ? Math.Max(0, JsRound(minute)) : 0;
        var from = double.IsFinite(fromMinute) ? Math.Max(0, JsRound(fromMinute)) : 0;
        return fromDay + Math.Floor(safeMinute / 1440.0) - Math.Floor(from / 1440.0);
    }

    public static double WorldDay(WorldEpoch epoch, double minute) => WorldDay(epoch.FromDay, epoch.FromMinute, minute);

    static JsonNode NumNode(double value) => double.IsNaN(value) ? JsonValue.Create((double?)null)! : JsonValue.Create(value);

    public static string EpochDigest(double fromDay, double fromMinute, double seed, JsonNode compact, string receiptId)
    {
        var canonical = new JsonObject
        {
            ["fromDay"] = NumNode(JsRound(fromDay)),
            ["fromMinute"] = NumNode(JsRound(fromMinute)),
            ["seed"] = (long)ToUint32(seed),
            ["compact"] = compact is null ? null : Clone(compact),
            ["receiptId"] = receiptId ?? "null",
        };
        var first = SimHash.String(JsJson.Stringify(canonical)).ToString("x");
        var second = SimHash.String(JsJson.Stringify(compact)).ToString("x");
        return $"epoch:{first}:{second}";
    }

    public static WorldEpoch CreateWorldEpoch(double fromDay, double fromMinute, double seed, JsonNode compact, string receiptId)
    {
        var normalizedDay = Math.Max(0, JsRound(fromDay));
        var normalizedMinute = Math.Max(0, JsRound(fromMinute));
        var normalizedSeed = NormalizeSeed(seed);
        var clonedCompact = Clone(compact)!;
        var digest = EpochDigest(normalizedDay, normalizedMinute, normalizedSeed, clonedCompact, receiptId);
        return new WorldEpoch(normalizedDay, normalizedMinute, normalizedSeed, clonedCompact, receiptId, digest);
    }

    static WorldEpochRead Malformed() => new(false, Code: "malformed");

    static WorldEpochRead ValidateEpoch(JsonNode? raw)
    {
        if (raw is not JsonObject record) return Malformed();
        if (!TryNumber(record["fromDay"], out var fromDay) || !IsSafeInteger(fromDay) || fromDay < 0) return Malformed();
        if (!TryNumber(record["fromMinute"], out var fromMinute) || !IsSafeInteger(fromMinute) || fromMinute < 0) return Malformed();
        if (!TryNumber(record["seed"], out var seed) || !IsSafeInteger(seed) || seed < 0 || seed > 4294967295.0) return Malformed();
        if (record["receiptId"] is not JsonValue rv || !rv.TryGetValue<string>(out var receiptId) || receiptId.Length == 0) return Malformed();
        if (record["digest"] is not JsonValue dv || !dv.TryGetValue<string>(out var digest) || digest.Length == 0) return Malformed();
        if (record["compact"] is not JsonObject compact) return Malformed();
        var present = compact.TryGetPropertyValue("present", out var presentNode) ? presentNode : null;
        if (present is null || (present is not JsonObject && present is not JsonArray)) return Malformed();
        var expected = EpochDigest(fromDay, fromMinute, seed, compact, receiptId);
        if (expected != digest) return new WorldEpochRead(false, Code: "digest_mismatch");
        var extra = new JsonObject();
        var known = new HashSet<string>(StringComparer.Ordinal) { "fromDay", "fromMinute", "seed", "compact", "receiptId", "digest" };
        foreach (var pair in record)
        {
            if (known.Contains(pair.Key)) continue;
            extra[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
        }
        var epoch = new WorldEpoch(fromDay, fromMinute, seed, Clone(compact)!, receiptId, digest, extra);
        return new WorldEpochRead(true, epoch);
    }

    public static WorldEpochRead ReadWorldEpochNode(JsonNode? raw)
    {
        if (raw is null) return new WorldEpochRead(false, Code: "missing");
        if (raw is JsonValue rv && rv.TryGetValue<string>(out var text))
        {
            JsonNode? parsed;
            try { parsed = JsonNode.Parse(text); }
            catch { return Malformed(); }
            return ValidateEpoch(parsed);
        }
        return ValidateEpoch(raw);
    }

    public static WorldEpochRead ReadWorldEpochJson(string? jsonText)
    {
        if (jsonText is null) return new WorldEpochRead(false, Code: "missing");
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(jsonText); }
        catch { return Malformed(); }
        return ValidateEpoch(parsed);
    }

    public sealed record LedgerCursor(double Count, string Digest);

    public static LedgerCursor Cursor(JsonArray entries) =>
        new(entries.Count, Sha256Hex.Of(CanonicalEncoding.Stringify(entries)));

    static JsonArray CloneEntries(JsonArray entries, int start)
    {
        var output = new JsonArray();
        for (var i = start; i < entries.Count; i++)
            output.Add(entries[i] is null ? null : Clone(entries[i]));
        return output;
    }

    /// <summary>A branch keeps the cursor only while it keeps the same answered deeds; mismatch throws 409.</summary>
    public static JsonArray LedgerSinceFold(WorldEpoch? epoch, JsonArray entries)
    {
        var cursor = epoch?.Compact is JsonObject compact && compact["skipCursor"] is JsonObject c ? c : null;
        if (cursor is null || epoch is null) return CloneEntries(entries, 0);
        var valid = TryNumber(cursor["count"], out var count) && IsSafeInteger(count) && count >= 0 && count <= entries.Count;
        if (!valid) throw new GameRouteException(409, "epoch_conflict", "World sources changed. Restore the checkpoint before the skip.");
        var prefix = new JsonArray();
        for (var i = 0; i < (int)count; i++) prefix.Add(entries[i] is null ? null : Clone(entries[i]));
        var digest = cursor["digest"] is JsonValue dv && dv.TryGetValue<string>(out var cursorDigest) ? cursorDigest : null;
        if (Cursor(prefix).Digest != digest)
            throw new GameRouteException(409, "epoch_conflict", "World sources changed. Restore the checkpoint before the skip.");
        var output = new JsonArray();
        output.Add(new JsonObject { ["from"] = Clone(epoch.Compact) });
        for (var i = (int)count; i < entries.Count; i++)
            output.Add(entries[i] is null ? null : Clone(entries[i]));
        return output;
    }

    static double NumberOf(JsonNode? node)
    {
        if (node is null) return double.NaN;
        if (node is not JsonValue v) return double.NaN;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
        if (v.TryGetValue<string>(out var s))
        {
            if (s.Trim().Length == 0) return 0;
            return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN;
        }
        return double.NaN;
    }

    public static WorldEpoch? EpochFromState(JsonObject view, JsonNode? compact = null)
    {
        if (view["sim"] is not JsonObject sim) return null;
        var present = compact is JsonObject co ? co["present"] : null;
        double fromDay;
        if (present is not null)
        {
            if (present is JsonObject presentObj)
            {
                var number = NumberOf(presentObj["day"]);
                fromDay = Math.Max(0, Math.Floor(double.IsFinite(number) && number != 0 ? number : 0));
            }
            else
            {
                fromDay = 0;
            }
        }
        else
        {
            fromDay = 0;
        }
        var fromMinute = TryNumber(sim["appliedMinute"], out var minute) ? minute : double.NaN;
        var seed = TryNumber(sim["seed"], out var seedValue) ? seedValue : double.NaN;
        var serial = sim.ContainsKey("serial") ? JsText(sim["serial"]) : "undefined";
        var effectiveCompact = compact is JsonObject c
            ? Clone(c)!
            : new JsonObject { ["present"] = new JsonObject { ["day"] = 0 } };
        return CreateWorldEpoch(fromDay, fromMinute, seed, effectiveCompact, $"rc:epoch:{serial}");
    }
}
