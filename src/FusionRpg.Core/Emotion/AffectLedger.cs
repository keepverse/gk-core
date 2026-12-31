using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Checkpoint;

namespace FusionRpg.Core.Emotion;

/// <summary>One history row as stored in the chat (assistant turns carry affect deltas).</summary>
public sealed record AffectTurnRow(
    string Id,
    string Role,
    string Content,
    long? ActiveSwipeIndex = null,
    JsonNode? Extra = null);

/// <summary>
/// Pure chat-metadata transforms of snapshot <c>ext/affect-history.ts</c> and
/// <c>ext/affect-privacy.ts</c> (W8 T8.2c-2, U3). Delta ledger is per message key
/// (<c>id:swipe</c>, legacy <c>id</c>), never cumulative; the source checksum
/// detects manual prose edits without storing a copy of the text.
/// </summary>
public static class AffectLedger
{
    public const string DeltasKey = "gameAffectDeltas";
    public const string SourcesKey = "gameAffectSources";
    public const string CarryKey = "gameAffectCarry";
    public const string PrivateTurnsKey = "gameAffectPrivateTurns";

    public static readonly IReadOnlyList<string> LedgerKeys = new[] { DeltasKey, SourcesKey };

    public static readonly IReadOnlyList<string> TransientKeys = new[]
    {
        "gameAffectCandidates", "gameAffectCandidatesTurn", "gameAffectHolders", "gameAffectPlace",
        "gameAffectLastBlock", "gameAffectLastIngest", "gameAffectHud", "gameAffectHudSeat",
    };

    public static readonly IReadOnlyList<string> DerivedPrivacyKeys = new[]
    {
        "gameAffectCandidates", "gameAffectCandidatesTurn", "gameAffectHolders", "gameAffectPlace",
        "gameAffectLastBlock", "gameAffectLastIngest", "gameAffectHud", "gameAffectHudSeat", SourcesKey,
        CarryKey, DeltasKey, PrivateTurnsKey,
    };

    // ── Metadata helpers ─────────────────────────────────────────────────────

    /// <summary>JS <c>parseJsonRecord</c> (single implementation lives in <see cref="JsonRecord"/>).</summary>
    public static JsonObject ParseJsonRecord(JsonNode? value) => JsonRecord.Parse(value);

    static double JsNumber(JsonNode? node)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
            if (v.TryGetValue<string>(out var s)) return JsParseNumber(s);
        }
        return double.NaN;
    }

    static double JsParseNumber(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return 0;
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? d
            : double.NaN;
    }

    static bool IsJsTruthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => double.IsFinite(d) && d != 0,
        _ => true,
    };

    static JsonNode? CloneNode(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static JsonObject CloneObject(JsonObject obj) => JsonNode.Parse(obj.ToJsonString())!.AsObject();

    /// <summary>JS <c>===</c> on parsed metadata: primitives by value/type, objects only by identity.</summary>
    static bool JsStrictEquals(JsonNode? a, JsonNode? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        if (a is JsonValue av && b is JsonValue bv)
        {
            if (av.TryGetValue<bool>(out var ab) && bv.TryGetValue<bool>(out var bb)) return ab == bb;
            if (av.TryGetValue<double>(out var ad) && bv.TryGetValue<double>(out var bd)) return ad == bd;
            if (av.TryGetValue<string>(out var astr) && bv.TryGetValue<string>(out var bstr)) return astr == bstr;
        }
        return false;
    }

    // ── affect-history.ts ────────────────────────────────────────────────────

    /// <summary>Patch clearing transient view keys that are currently non-null (null marks removal).</summary>
    public static JsonObject ClearAffectView(JsonObject meta)
    {
        var patch = new JsonObject();
        foreach (var key in TransientKeys)
            if (meta.TryGetPropertyValue(key, out var value) && value is not null)
                patch[key] = null;
        return patch;
    }

    /// <summary>Deterministic 32-bit string hash (FNV-1a + final avalanche, JS unsigned shifts).</summary>
    public static uint SimHashString(string text)
    {
        unchecked
        {
            uint h = 0x811c9dc5;
            foreach (char ch in text)
            {
                h ^= ch;
                h *= 0x01000193;
            }
            h ^= h >> 16;
            h *= 0x85ebca6b;
            h ^= h >> 13;
            h *= 0xc2b2ae35;
            h ^= h >> 16;
            return h;
        }
    }

    /// <summary>Local change detector for manual prose edits: length + content hash (no text copy).</summary>
    public static string AffectSource(string content) => $"{content.Length}:{SimHashString(content)}";

    /// <summary><c>gameSim.appliedMinute</c> if finite, else minutes from <c>gameTime</c> (day 1 08:00 when absent).</summary>
    public static double CurrentWorldMinute(JsonObject meta)
    {
        if (meta["gameSim"] is JsonObject sim && sim["appliedMinute"] is JsonValue mv
            && mv.TryGetValue<double>(out var applied) && double.IsFinite(applied))
            return applied;
        if (!meta.TryGetPropertyValue("gameTime", out var timeNode) || timeNode is null)
            return 1 * 1440 + 8 * 60; // createInitialTime(): day 1, hour 8, minute 0
        if (timeNode is not JsonObject gt) return double.NaN;
        var day = gt.ContainsKey("day") ? JsNumber(gt["day"]) : double.NaN;
        var hour = gt.ContainsKey("hour") ? JsNumber(gt["hour"]) : double.NaN;
        var minute = gt.ContainsKey("minute") ? JsNumber(gt["minute"]) : double.NaN;
        return day * 1440 + hour * 60 + minute;
    }

    /// <summary>World minute with the old-tracker fallback (day default 1, hour default 0 → 1440).</summary>
    public static double AffectMinute(JsonObject meta)
    {
        var now = CurrentWorldMinute(meta);
        if (double.IsFinite(now)) return now;
        var day = 1.0;
        var hour = 0.0;
        if (meta["gameTime"] is JsonObject gt)
        {
            if (gt.TryGetPropertyValue("day", out var dayNode) && dayNode is not null) day = JsNumber(dayNode);
            if (gt.TryGetPropertyValue("hour", out var hourNode) && hourNode is not null) hour = JsNumber(hourNode);
        }
        return double.IsFinite(day) && double.IsFinite(hour)
            ? Math.Max(1, Math.Floor(day)) * 1440 + hour * 60
            : 1440;
    }

    public static long AffectTurnOf(JsonObject meta) =>
        (long)Math.Floor(AffectMinute(meta) * AffectDerive.TurnsPerDay / 1440);

    /// <summary>Legacy saves kept a single delta under the message id before alternates.</summary>
    public static string TurnKey(string id, long? activeSwipeIndex, JsonObject deltas)
    {
        var swipe = activeSwipeIndex ?? 0;
        var key = id + ":" + swipe;
        return swipe == 0 && !deltas.ContainsKey(key) && deltas.ContainsKey(id) ? id : key;
    }

    // ── Event JSON codec ────────────────────────────────────────────────────

    public static JsonObject EventToJson(AffectEvent e)
    {
        var about = new JsonObject
        {
            ["kind"] = e.About.Kind,
            ["id"] = e.About.Id,
            ["label"] = e.About.Label,
        };
        if (e.About.Aspect is not null) about["aspect"] = e.About.Aspect;
        return new JsonObject
        {
            ["id"] = e.Id,
            ["holder"] = e.Holder,
            ["kind"] = e.Kind,
            ["about"] = about,
            ["cause"] = new JsonObject { ["kind"] = e.Cause.Kind, ["ref"] = e.Cause.Ref },
            ["birth"] = e.Birth,
            ["halfLife"] = e.HalfLife,
            ["at"] = e.At,
            ["standing"] = e.Standing,
            ["source"] = e.Source,
            ["buckets"] = new JsonObject { ["rel"] = e.Rel, ["unexp"] = e.Unexp, ["agency"] = e.Agency },
        };
    }

    static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static bool HasFiniteNumber(JsonNode? node, out double value)
    {
        value = double.NaN;
        if (node is JsonValue v && v.TryGetValue<double>(out var d))
        {
            value = d;
            return double.IsFinite(d);
        }
        return false;
    }

    /// <summary>Valid ledger rows only (blueprint <c>events()</c> filter).</summary>
    public static IReadOnlyList<AffectEvent> EventsFromJson(JsonNode? raw)
    {
        if (raw is not JsonArray array) return Array.Empty<AffectEvent>();
        var output = new List<AffectEvent>();
        foreach (var item in array)
        {
            if (item is not JsonObject e) continue;
            var id = Str(e["id"]);
            var holder = Str(e["holder"]);
            var kind = Str(e["kind"]);
            if (id is null || holder is null || kind is null || !AffectTaxonomy.EmotionMap.ContainsKey(kind)) continue;
            if (e["about"] is not JsonObject about || Str(about["id"]) is null) continue;
            if (e["cause"] is not JsonObject cause) continue;
            if (!HasFiniteNumber(e["at"], out var at)) continue;
            if (!HasFiniteNumber(e["birth"], out var birth)) continue;
            if (!HasFiniteNumber(e["halfLife"], out var halfLife) || halfLife <= 0) continue;
            var buckets = e["buckets"] as JsonObject;
            output.Add(new AffectEvent(
                id,
                holder,
                kind,
                new AffectAbout(Str(about["kind"]) ?? "", Str(about["id"])!, Str(about["label"]) ?? "", Str(about["aspect"])),
                new AffectCause(Str(cause["kind"]) ?? "", Str(cause["ref"])),
                birth,
                (long)halfLife,
                (long)at,
                e["standing"] is JsonValue sv && sv.TryGetValue<bool>(out var standing) && standing,
                Str(e["source"]) ?? "rule",
                Str(buckets?["rel"]) ?? "mid",
                Str(buckets?["unexp"]) ?? "maybe",
                Str(buckets?["agency"]) ?? "other"));
        }
        return output;
    }

    // ── Ledger assembly ─────────────────────────────────────────────────────

    /// <summary>
    /// Build the ordered ledger from carry + assistant delta rows. Caller passes
    /// the active checkpoint path (blueprint <c>gameHistory(turns)</c> lives in
    /// <c>checkpoint-history.ts</c> — T8.2d owner; the adapter there feeds rows
    /// here, single implementation).
    /// </summary>
    public static IReadOnlyList<AffectEvent> BuildLedger(JsonObject meta, IEnumerable<AffectTurnRow> historyRows)
    {
        var deltas = ParseJsonRecord(meta[DeltasKey]);
        var sources = ParseJsonRecord(meta[SourcesKey]);
        var ledger = new List<AffectEvent>(EventsFromJson(meta[CarryKey]));
        foreach (var row in historyRows)
        {
            if (row.Role != "assistant") continue;
            var key = TurnKey(row.Id, row.ActiveSwipeIndex, deltas);
            if (sources.TryGetPropertyValue(key, out var recorded))
            {
                var recordedSource = Str(recorded);
                if (recordedSource != AffectSource(row.Content)) continue;
            }
            ledger.AddRange(EventsFromJson(deltas[key]));
        }
        return ledger;
    }

    /// <summary>
    /// Blueprint <c>affectLedgerFromMeta(meta, turns)</c>: walk the active checkpoint path
    /// (<see cref="CheckpointPath.GameHistory"/>, single owner T8.2d) and fold assistant
    /// deltas plus carry rows into the ledger.
    /// </summary>
    public static IReadOnlyList<AffectEvent> AffectLedgerFromMeta(JsonObject meta, IReadOnlyList<AffectTurnRow> turns)
    {
        var byId = new Dictionary<string, AffectTurnRow>(StringComparer.Ordinal);
        var rows = new List<CheckpointTurnRow>(turns.Count);
        foreach (var turn in turns)
        {
            byId[turn.Id] = turn;
            rows.Add(new CheckpointTurnRow(turn.Id, turn.Role, turn.Extra));
        }
        var history = CheckpointPath.GameHistory(rows);
        var activeTurns = new List<AffectTurnRow>(history.Count);
        foreach (var row in history)
            if (byId.TryGetValue(row.Id, out var original)) activeTurns.Add(original);
        return BuildLedger(meta, activeTurns);
    }

    // ── Swipe removal / branch remap ────────────────────────────────────────

    static bool TryParseSafeIndex(string text, out long index)
    {
        index = 0;
        var value = JsParseNumber(text);
        if (!double.IsFinite(value) || value < 0 || Math.Floor(value) != value || value > 9007199254740991) return false;
        index = (long)value;
        return true;
    }

    static JsonObject Remap(JsonObject meta, Func<string, long, string?> map)
    {
        var patch = ClearAffectView(meta);
        foreach (var name in LedgerKeys)
        {
            if (!meta.TryGetPropertyValue(name, out var raw) || !IsJsTruthy(raw)) continue;
            var next = new JsonObject();
            foreach (var pair in ParseJsonRecord(raw))
            {
                var key = pair.Key;
                var cut = key.LastIndexOf(':');
                var indexText = cut < 1 ? "0" : key[(cut + 1)..];
                if (!TryParseSafeIndex(indexText, out var index)) continue;
                var result = map(cut < 1 ? key : key[..cut], index);
                if (!string.IsNullOrEmpty(result)) next[result] = CloneNode(pair.Value);
            }
            patch[name] = next;
        }
        return patch;
    }

    static void ApplyPatch(JsonObject meta, JsonObject patch)
    {
        foreach (var pair in patch)
        {
            if (pair.Value is null) meta.Remove(pair.Key);
            else meta[pair.Key] = CloneNode(pair.Value);
        }
    }

    public static JsonObject RemoveAffectSwipe(JsonObject meta, string removedMessageId, long removedIndex)
    {
        var patch = Remap(meta, (id, index) =>
        {
            if (removedMessageId != id || index < removedIndex) return id + ":" + index;
            if (index > removedIndex) return id + ":" + (index - 1);
            return null;
        });
        ApplyPatch(meta, patch);
        return patch;
    }

    public static JsonObject BranchAffect(
        JsonObject meta,
        IReadOnlyDictionary<string, string> messages,
        IReadOnlyDictionary<string, IReadOnlyDictionary<long, long>> swipes)
    {
        var patch = Remap(meta, (id, index) =>
        {
            if (!messages.TryGetValue(id, out var message) || !swipes.TryGetValue(id, out var perMessage)) return null;
            if (!perMessage.TryGetValue(index, out var swipe)) return null;
            if (string.IsNullOrEmpty(message)) return null;
            return message + ":" + swipe;
        });
        ApplyPatch(meta, patch);
        return patch;
    }

    // ── Branch carry ────────────────────────────────────────────────────────

    /// <summary>
    /// Carry durable state into a branch: clear transient/ledger keys, copy affect
    /// settings, and keep ledger memories that can still surface under any installed
    /// preset or the current override. Uses the same time/decay rules as the HUD.
    /// </summary>
    public static void CarryAffect(JsonObject meta, JsonObject next, IReadOnlyList<AffectEvent> ledger)
    {
        foreach (var key in TransientKeys.Concat(LedgerKeys).Append(CarryKey))
            next.Remove(key);
        foreach (var key in new[] { "gameAffect", "gameAffectHudEnabled", PrivateTurnsKey })
            if (meta.TryGetPropertyValue(key, out var value)) next[key] = CloneNode(value);

        var presets = AffectPresets.All.Values.ToList();
        var current = AffectPresets.Resolve(meta["gameAffect"]);
        if (current is not null) presets.Add(current);
        var decayScale = presets.Select(p => p.DecayScale).Where(double.IsFinite).Max();
        var sumFloor = presets.Select(p => p.SumFloor).Where(double.IsFinite).Min();
        var turn = AffectTurnOf(meta);

        var holderOrder = new List<string>();
        var groups = new Dictionary<string, List<AffectEvent>>(StringComparer.Ordinal);
        foreach (var e in ledger)
        {
            if (!groups.TryGetValue(e.Holder, out var group))
            {
                group = new List<AffectEvent>();
                groups[e.Holder] = group;
                holderOrder.Add(e.Holder);
            }
            group.Add(e);
        }

        var carry = new JsonArray();
        foreach (var holder in holderOrder)
        {
            var state = AffectDerive.Derive(holder, turn, ledger: groups[holder], sumFloor: sumFloor, decayScale: decayScale);
            foreach (var emotion in state.Emotions) carry.Add(EventToJson(emotion.Event));
        }
        if (carry.Count > 0) next[CarryKey] = carry;
    }

    // ── affect-privacy.ts (pure half; HUD roster redaction waits for visibleNpc) ──

    static bool HasAffectHistory(JsonObject meta)
    {
        if (meta[PrivateTurnsKey] is JsonValue pv && pv.TryGetValue<bool>(out var priv) && priv) return true;
        if (meta[CarryKey] is JsonArray carry && carry.Count > 0) return true;
        return DerivedPrivacyKeys.Any(key => meta.ContainsKey(key) && ParseJsonRecord(meta[key]).Count > 0);
    }

    /// <summary>A cached request can survive switching off the preset, so history also counts.</summary>
    public static bool HasPrivateAffect(JsonObject meta) =>
        AffectPresets.Resolve(meta["gameAffect"]) is not null || HasAffectHistory(meta);

    static JsonObject WithoutDerived(JsonObject meta)
    {
        if (!DerivedPrivacyKeys.Any(meta.ContainsKey)) return meta;
        var copy = CloneObject(meta);
        foreach (var key in DerivedPrivacyKeys) copy.Remove(key);
        return copy;
    }

    /// <summary>
    /// Only settings travel from player to engine; a projected HUD must never replace
    /// actual observations. Changing <c>gameAffect</c> with existing history marks the
    /// turns private and clears candidate/view caches; toggling the HUD entry clears the HUD.
    /// </summary>
    public static JsonObject PlayerAffectPatch(JsonObject current, JsonObject incoming)
    {
        var patch = CloneObject(WithoutDerived(incoming));
        // Blueprint compares the serialized config (key order matters), not object identity.
        if (patch.TryGetPropertyValue("gameAffect", out var incomingAffect)
            && (incomingAffect is null ? "null" : incomingAffect.ToJsonString())
                != (current.TryGetPropertyValue("gameAffect", out var currentAffect)
                    ? (currentAffect is null ? "null" : currentAffect.ToJsonString())
                    : null))
        {
            if (HasAffectHistory(current)) patch[PrivateTurnsKey] = true;
            patch["gameAffectCandidates"] = new JsonObject();
            patch["gameAffectCandidatesTurn"] = null;
            patch["gameAffectHolders"] = new JsonObject();
            patch["gameAffectPlace"] = null;
            patch["gameAffectLastBlock"] = null;
            patch["gameAffectHud"] = null;
            return patch;
        }
        if (patch.TryGetPropertyValue("gameAffectHudEnabled", out var incomingHud)
            && !JsStrictEquals(incomingHud, current["gameAffectHudEnabled"]))
        {
            patch["gameAffectHud"] = null;
            return patch;
        }
        return patch;
    }
}
