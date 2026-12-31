using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Actions;

/// <summary>A parsed <c>pool="d6:1|2|3"</c> checksum: size + zero-based slots.</summary>
public sealed record GameDicePoolSlotName(string Size, IReadOnlyList<int> Slots);

/// <summary>One value the engine actually spent, in spend order.</summary>
public sealed record GameDicePoolConsumption(string Size, int Slot, long Value, int TagIndex);

/// <summary>Model claim vs engine spend mismatch (recorded, never obeyed).</summary>
public sealed record GameDicePoolMismatch(string Kind, string Size, int Slot, string? Wrote = null);

/// <summary>Head values shown to the model at the configured window.</summary>
public sealed record GameDicePoolViewEntry(string Size, IReadOnlyList<long> Values);

/// <summary>One chat's sighted dice pool as it stood for one turn (blueprint `GameDicePool`).</summary>
public sealed record GameDicePool(
    int V,
    long Turn,
    IReadOnlyDictionary<string, IReadOnlyList<long>> Values,
    IReadOnlyDictionary<string, long> Idle);

public sealed record GameDicePoolSettings(long Window, long AgeTurns);

public sealed record GameDicePoolRefill(GameDicePool Pool, IReadOnlyList<string> Aged);

/// <summary>What one tag claimed about the pool, read as a checksum (blueprint `GameDicePoolClaim`).</summary>
public sealed record GameDicePoolClaim(
    IReadOnlyList<int>? Slots = null,
    string? RawPool = null,
    IReadOnlyList<long>? Values = null);

/// <summary>
/// Sighted dice pool arithmetic half, ported 1:1 from snapshot
/// <c>packages/shared/src/utils/dice-pool.ts</c> (T8.2b W8; observed behaviour,
/// U3). No chat, no database, no prompt here: sizes, allotment, queue, refill,
/// aging clock and slot names.
/// </summary>
public static class GameDicePools
{
    public static readonly IReadOnlyList<string> Sizes = new[] { "d20", "d12", "d10", "d8", "d6", "d4", "d100" };

    public static readonly IReadOnlyDictionary<string, long> Allotment =
        new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["d4"] = 6,
            ["d6"] = 6,
            ["d8"] = 6,
            ["d10"] = 6,
            ["d12"] = 6,
            ["d20"] = 6,
            ["d100"] = 2,
        };

    public const long DefaultWindow = 1;
    public const long DefaultAgeTurns = 3;
    public const long MaxWindow = 6;
    public const long MaxAgeTurns = 20;
    public const int PoolVersion = 1;

    public static long SizeFaces(string size) =>
        long.Parse(size[1..], NumberStyles.None, CultureInfo.InvariantCulture);

    public static string? SizeForFaces(long sides)
    {
        var candidate = $"d{sides.ToString(CultureInfo.InvariantCulture)}";
        return Sizes.Contains(candidate) ? candidate : null;
    }

    static bool IsSize(string? size) => size is not null && Sizes.Contains(size);

    static long ClampToFaces(double value, long faces)
    {
        if (!double.IsFinite(value)) return 1;
        var floored = Math.Floor(value);
        return (long)Math.Min(faces, Math.Max(1, floored));
    }

    static IReadOnlyList<long> ThrowValues(DieRoller roll, string size, long count)
    {
        var faces = SizeFaces(size);
        var values = new List<long>((int)count);
        for (long index = 0; index < count; index++) values.Add(ClampToFaces(roll(faces), faces));
        return values;
    }

    public static GameDicePool Create(DieRoller roll, long turn = 0)
    {
        var values = new Dictionary<string, IReadOnlyList<long>>(StringComparer.Ordinal);
        var idle = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var size in Sizes)
        {
            values[size] = ThrowValues(roll, size, Allotment[size]);
            idle[size] = 0;
        }
        return new GameDicePool(PoolVersion, turn, values, idle);
    }

    /// <summary>JSON for the row's <c>pool</c> column, compact and in blueprint property order.</summary>
    public static string Serialize(GameDicePool pool)
    {
        var values = new JsonObject();
        var idle = new JsonObject();
        foreach (var size in Sizes)
        {
            var list = new JsonArray();
            foreach (var value in pool.Values[size]) list.Add(JsonValue.Create(value));
            values[size] = list;
            idle[size] = JsonValue.Create(pool.Idle.GetValueOrDefault(size));
        }
        var root = new JsonObject
        {
            ["v"] = pool.V,
            ["turn"] = pool.Turn,
            ["values"] = values,
            ["idle"] = idle,
        };
        return root.ToJsonString();
    }

    static double? NumberOf(JsonNode? node)
    {
        if (node is null) return null;
        var kind = CanonicalJson.KindOfPublic(node);
        if (kind == System.Text.Json.JsonValueKind.Null) return null;
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<double>(out var d)) return d;
        if (value.TryGetValue<long>(out var l)) return l;
        if (value.TryGetValue<int>(out var i)) return i;
        if (value.TryGetValue<float>(out var f)) return f;
        if (value.TryGetValue<decimal>(out var m)) return (double)m;
        return null;
    }

    static bool IsInteger(double value) => double.IsFinite(value) && value == Math.Truncate(value);

    /// <summary>
    /// Read a pool back, or null when the text is not one. Strict about shape: a half-read
    /// pool would spend values a prompt never showed.
    /// </summary>
    public static GameDicePool? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(raw);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        if (parsed is not JsonObject candidate) return null;
        if (NumberOf(candidate["v"]) is not { } version || version != PoolVersion) return null;
        if (candidate["values"] is not JsonObject rawValues) return null;
        var rawIdle = candidate["idle"] as JsonObject ?? new JsonObject();

        var values = new Dictionary<string, IReadOnlyList<long>>(StringComparer.Ordinal);
        var idle = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var size in Sizes)
        {
            if (rawValues[size] is not JsonArray list) return null;
            if (list.Count > Allotment[size]) return null;
            var faces = SizeFaces(size);
            var cleaned = new List<long>();
            foreach (var entry in list)
            {
                var number = NumberOf(entry);
                if (number is null || !IsInteger(number.Value) || number.Value < 1 || number.Value > faces) return null;
                cleaned.Add((long)number.Value);
            }
            values[size] = cleaned;
            idle[size] = NumberOf(rawIdle[size]) is { } idleValue && IsInteger(idleValue) && idleValue >= 0
                ? (long)idleValue
                : 0;
        }
        var turn = NumberOf(candidate["turn"]) is { } rawTurn && IsInteger(rawTurn) && rawTurn >= 0
            ? (long)rawTurn
            : 0;
        return new GameDicePool(PoolVersion, turn, values, idle);
    }

    /// <summary>The head values the prompt shows, bounded to 1..6; an empty size renders nothing.</summary>
    public static IReadOnlyList<GameDicePoolViewEntry> RenderView(GameDicePool pool, double window)
    {
        var floored = double.IsFinite(window) ? Math.Floor(window) : double.NaN;
        var bounded = double.IsFinite(floored) && floored != 0
            ? (long)Math.Max(1, Math.Min(MaxWindow, floored))
            : 1;
        var result = new List<GameDicePoolViewEntry>();
        foreach (var size in Sizes)
        {
            var queue = pool.Values.GetValueOrDefault(size) ?? Array.Empty<long>();
            var head = queue.Take((int)bounded).ToArray();
            if (head.Length > 0) result.Add(new GameDicePoolViewEntry(size, head));
        }
        return result;
    }

    /// <summary>The next unspent value of a size given how many of that size this turn already spent.</summary>
    public static (long Value, int Slot)? ConsumeFromPool(GameDicePool pool, string? size, int alreadySpent)
    {
        if (size is null || !pool.Values.TryGetValue(size, out var queue)) return null;
        if (alreadySpent < 0 || alreadySpent >= queue.Count) return null;
        return (queue[alreadySpent], alreadySpent);
    }

    /// <summary>
    /// Refill after an accepted turn: consumed slots shift off the head, fresh values push
    /// at the tail, and every untouched size advances its aging clock (rethrow at ageTurns).
    /// </summary>
    public static GameDicePoolRefill Refill(
        GameDicePool pool,
        IReadOnlyDictionary<string, long> spentBySize,
        DieRoller roll,
        double ageTurns = DefaultAgeTurns)
    {
        var values = new Dictionary<string, IReadOnlyList<long>>(StringComparer.Ordinal);
        var idle = new Dictionary<string, long>(StringComparer.Ordinal);
        var aged = new List<string>();
        var bounded = double.IsFinite(ageTurns) && ageTurns > 0 ? (long)Math.Floor(ageTurns) : 0;

        foreach (var size in Sizes)
        {
            var allotment = Allotment[size];
            var rawSpent = spentBySize.GetValueOrDefault(size);
            var spent = (long)Math.Max(0, Math.Min(allotment, Math.Floor((double)rawSpent)));
            var queue = pool.Values.GetValueOrDefault(size) ?? Array.Empty<long>();
            if (spent > 0)
            {
                var kept = queue.Skip((int)spent).ToList();
                var fresh = ThrowValues(roll, size, allotment - kept.Count);
                values[size] = kept.Concat(fresh).ToArray();
                idle[size] = 0;
                continue;
            }
            var nextIdle = pool.Idle.GetValueOrDefault(size) + 1;
            if (bounded > 0 && nextIdle >= bounded)
            {
                values[size] = ThrowValues(roll, size, allotment);
                idle[size] = 0;
                aged.Add(size);
                continue;
            }
            values[size] = queue.ToArray();
            idle[size] = nextIdle;
        }
        return new GameDicePoolRefill(new GameDicePool(PoolVersion, pool.Turn + 1, values, idle), aged);
    }

    /// <summary><c>pool="d20:1"</c>, or <c>pool="d6:1|2|3"</c> for a multi-spend tag; 1-based.</summary>
    public static string FormatPoolSlotName(string size, IReadOnlyList<int> slots) =>
        $"{size}:{string.Join("|", slots.Select(slot => (slot + 1).ToString(CultureInfo.InvariantCulture)))}";

    /// <summary>Read a <c>pool=</c> value the model wrote, as a checksum (neither spends nor rolls).</summary>
    public static GameDicePoolSlotName? ParsePoolSlotName(string? raw)
    {
        if (raw is null) return null;
        var trimmed = raw.Trim();
        if (trimmed.Length > 0 && (trimmed[0] == '"' || trimmed[0] == '\'')) trimmed = trimmed[1..];
        if (trimmed.Length > 0 && (trimmed[^1] == '"' || trimmed[^1] == '\'')) trimmed = trimmed[..^1];
        trimmed = trimmed.Trim();
        var separator = trimmed.IndexOf(':');
        if (separator <= 0) return null;
        var size = trimmed[..separator].Trim().ToLowerInvariant();
        if (!IsSize(size)) return null;
        var slots = new List<int>();
        foreach (var part in trimmed[(separator + 1)..].Split(new[] { '|', ',' }))
        {
            var entry = part.Trim();
            if (entry.Length == 0 || !entry.All(c => c is >= '0' and <= '9')) return null;
            if (!long.TryParse(entry, NumberStyles.None, CultureInfo.InvariantCulture, out var slot)) return null;
            if (slot < 1 || slot > Allotment[size]) return null;
            slots.Add((int)(slot - 1));
        }
        return slots.Count > 0 ? new GameDicePoolSlotName(size, slots) : null;
    }

    static double JsNumber(JsonNode? node)
    {
        if (node is null) return double.NaN;
        if (node is JsonValue value)
        {
            try
            {
                if (CanonicalJson.KindOfPublic(node) == System.Text.Json.JsonValueKind.Null) return 0;
                if (value.TryGetValue<bool>(out var b)) return b ? 1 : 0;
                if (value.TryGetValue<string>(out var s))
                {
                    if (string.IsNullOrWhiteSpace(s)) return 0;
                    return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                        ? parsed : double.NaN;
                }
                if (value.TryGetValue<double>(out var d)) return d;
                if (value.TryGetValue<long>(out var l)) return l;
                if (value.TryGetValue<int>(out var i)) return i;
            }
            catch (ArgumentException) { return double.NaN; }
        }
        return double.NaN;
    }

    static bool JsTruthy(JsonNode? node)
    {
        if (node is null) return false;
        if (CanonicalJson.KindOfPublic(node) == System.Text.Json.JsonValueKind.Null) return false;
        if (node is JsonValue value)
        {
            if (value.TryGetValue<bool>(out var b)) return b;
            if (value.TryGetValue<string>(out var s)) return s.Length > 0;
            var number = JsNumber(node);
            return double.IsFinite(number) && number != 0;
        }
        return true;
    }

    /// <summary>Read the sub-option's two numbers off chat metadata, bounded to what the UI offers.</summary>
    public static GameDicePoolSettings ReadSettings(JsonObject? chatMeta)
    {
        var window = JsNumber(chatMeta?["gameDicePoolWindow"]);
        var ageTurns = JsNumber(chatMeta?["gameDicePoolAgeTurns"]);
        return new GameDicePoolSettings(
            double.IsFinite(window) ? (long)Math.Max(1, Math.Min(MaxWindow, Math.Floor(window))) : DefaultWindow,
            double.IsFinite(ageTurns) ? (long)Math.Max(0, Math.Min(MaxAgeTurns, Math.Floor(ageTurns))) : DefaultAgeTurns);
    }

    /// <summary>Only meaningful while the one-request switch itself is on; chat metadata boolean.</summary>
    public static bool IsEnabled(JsonObject? chatMeta) =>
        chatMeta?["gameDicePoolMode"] is JsonValue value && CanonicalJson.KindOfPublic(chatMeta["gameDicePoolMode"]) == System.Text.Json.JsonValueKind.True;

    /// <summary>Locate the pooled size for an NdM notation's face count (null when not pooled).</summary>
    public static string? PooledSizeForFaces(long sides) => SizeForFaces(sides);

    /// <summary>Parse a stored `consumed` ledger JSON string (invalid entries skipped, as blueprint parseConsumption).</summary>
    public static IReadOnlyList<GameDicePoolConsumption> ParseConsumption(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<GameDicePoolConsumption>();
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(raw);
        }
        catch (System.Text.Json.JsonException)
        {
            return Array.Empty<GameDicePoolConsumption>();
        }
        if (parsed is not JsonArray array) return Array.Empty<GameDicePoolConsumption>();
        var entries = new List<GameDicePoolConsumption>();
        foreach (var candidate in array)
        {
            if (candidate is not JsonObject entry) continue;
            var size = entry["size"] is JsonValue sizeValue && sizeValue.TryGetValue<string>(out var sizeText) ? sizeText : null;
            if (!IsSize(size)) continue;
            var slotNumber = JsNumber(entry["slot"]);
            var valueNumber = JsNumber(entry["value"]);
            if (!IsInteger(slotNumber) || slotNumber < 0 || slotNumber >= Allotment[size!]) continue;
            if (!IsInteger(valueNumber) || valueNumber < 1) continue;
            var tagIndexNumber = JsNumber(entry["tagIndex"]);
            entries.Add(new GameDicePoolConsumption(
                size!,
                (int)slotNumber,
                (long)valueNumber,
                IsInteger(tagIndexNumber) ? (int)tagIndexNumber : 0));
        }
        return entries;
    }

    public static IReadOnlyDictionary<string, long> CountBySize(IEnumerable<GameDicePoolConsumption> entries)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var entry in entries) counts[entry.Size] = counts.GetValueOrDefault(entry.Size) + 1;
        return counts;
    }

    public static string SerializeConsumption(IEnumerable<GameDicePoolConsumption> consumed)
    {
        var array = new JsonArray();
        foreach (var entry in consumed)
        {
            array.Add(new JsonObject
            {
                ["size"] = entry.Size,
                ["slot"] = entry.Slot,
                ["value"] = entry.Value,
                ["tagIndex"] = entry.TagIndex,
            });
        }
        return array.ToJsonString();
    }
}

/// <summary>
/// Per-turn sighted pool session (blueprint `createGameDicePoolSession`): spends slots
/// atomically, audits the model's checksum claims (recording mismatches, never obeying
/// them) and counts overflows. Pure; storage/DB loading stays the host's job.
/// </summary>
public sealed class GameDicePoolSession
{
    const int ClaimLogMax = 60;

    public string ChatId { get; }
    public GameDicePool Pool { get; }
    public GameDicePoolSettings Settings { get; }
    public IReadOnlyList<GameDicePoolConsumption> Carried { get; }
    public List<GameDicePoolConsumption> Consumed { get; }
    public List<GameDicePoolMismatch> Mismatches { get; } = new();
    public int Overflow { get; private set; }

    public GameDicePoolSession(string chatId, GameDicePool pool, GameDicePoolSettings settings, IReadOnlyList<GameDicePoolConsumption>? carried = null)
    {
        ChatId = chatId;
        Pool = pool;
        Settings = settings;
        Carried = (carried ?? Array.Empty<GameDicePoolConsumption>()).ToArray();
        Consumed = Carried.ToList();
    }

    /// <summary>Spend the next unconsumed value of a size; null on overflow (all or nothing).</summary>
    public IReadOnlyList<GameDicePoolConsumption>? Spend(string? size, int count, int tagIndex)
    {
        if (size is null) return null;
        if (count < 1) return Array.Empty<GameDicePoolConsumption>();
        var spent = new List<GameDicePoolConsumption>();
        for (var index = 0; index < count; index++)
        {
            var alreadySpent = Consumed.Count(entry => entry.Size == size) + spent.Count;
            var next = GameDicePools.ConsumeFromPool(Pool, size, alreadySpent);
            if (next is null) return null;
            spent.Add(new GameDicePoolConsumption(size, next.Value.Slot, next.Value.Value, tagIndex));
        }
        Consumed.AddRange(spent);
        return spent;
    }

    /// <summary>Compare what the model wrote against what the engine spent; changes no number.</summary>
    public void Audit(IReadOnlyList<GameDicePoolConsumption> spent, GameDicePoolClaim claim)
    {
        if (spent.Count == 0) return;
        var size = spent[0].Size;
        void Record(string kind, string? wrote)
        {
            var truncated = string.IsNullOrEmpty(wrote) ? null : wrote[..Math.Min(ClaimLogMax, wrote.Length)];
            Mismatches.Add(new GameDicePoolMismatch(kind, size, spent[0].Slot, truncated));
        }

        if (claim.Slots is not null)
        {
            var alreadySpentEarlier = Consumed.Where(entry =>
                entry.Size == size && !spent.Contains(entry) && claim.Slots.Contains(entry.Slot)).ToList();
            if (alreadySpentEarlier.Count > 0) Record("reuse", claim.RawPool);
            else if (claim.Slots.Count != spent.Count
                     || claim.Slots.Select((slot, index) => slot != spent[index].Slot).Any(mismatch => mismatch))
                Record("slot", claim.RawPool);
        }
        else if (claim.RawPool is not null)
        {
            Record("slot", claim.RawPool.Length == 0 ? "(empty)" : claim.RawPool);
        }

        if (claim.Values is not null && claim.Values.Count > 0)
        {
            var wrongValue = claim.Values.Count != spent.Count
                || claim.Values.Select((value, index) => value != spent[index].Value).Any(mismatch => mismatch);
            if (wrongValue)
                Record("value", string.Join("|", claim.Values.Select(v => v.ToString(CultureInfo.InvariantCulture))));
        }
    }

    public void RecordOverflow() => Overflow += 1;

    /// <summary>The pool and ledger this turn's row should carry (refill deliberately NOT applied).</summary>
    public (string Pool, string Consumed) SerializeTurn() =>
        (GameDicePools.Serialize(Pool), GameDicePools.SerializeConsumption(Consumed));
}
