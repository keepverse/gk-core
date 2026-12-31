using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.WorldSim;

public sealed record WoeBuildRule(double Min, double Typical, double Threshold);

public sealed class WoeWatch
{
    public string Id { get; set; } = "";
    public string PlaceId { get; set; } = "";
    public string Kind { get; set; } = "";
    public double SinceDay { get; set; }
    public double Charge { get; set; }
    public double Threshold { get; set; }
    public string? Held { get; set; }

    public WoeWatch Clone() => (WoeWatch)MemberwiseClone();
}

public sealed class WoeEntry
{
    public string Id { get; set; } = "";
    public string PlaceId { get; set; } = "";
    public string Kind { get; set; } = "";
    public double Day { get; set; }
    public string WatchId { get; set; } = "";
    public string Severity { get; set; } = "short";
    public double? UntilDay { get; set; }

    public WoeEntry Clone() => (WoeEntry)MemberwiseClone();
}

public sealed record NaturalDay(
    string PlaceId,
    double Day,
    double Dry,
    double Cold,
    double Wet,
    double Hardship,
    bool Woeful);

public sealed record WoeVerdictResult(string Verdict, double? Charge = null, string? Reason = null);

public sealed record NaturalWeather(string Type, double Temperature);

public sealed record AdvanceWoeResult(
    IReadOnlyList<WoeWatch> Watches,
    IReadOnlyList<WoeEntry> Struck,
    IReadOnlyList<WoeWatch> Raised,
    IReadOnlyList<string> Ended,
    IReadOnlyList<string> Eased);

public sealed record TravelDaysResult(double Days, string Why);

public sealed record WoeForecastRangeResult(double MinDays, double MaxDays);

public sealed record WoeLedgerEvent(string EventId, double? Ordinal, string Kind, JsonObject? Data, string? RawKind = null);

public sealed record WoeLedgerFold(IReadOnlyList<WoeWatch> Watches, IReadOnlyList<WoeEntry> Woe);

/// <summary>
/// Natural law N10 from snapshot <c>shared/features/ext/natural.ts</c> (W8 T8.3-1, U3):
/// closed-form days, woe watches, build-up windows and forecasts. Golden vectors from Node 25.
/// </summary>
public static class NaturalLaw
{
    public const string NaturalGameType = "experience:marinara-engine.natural";

    public static readonly IReadOnlyList<KeyValuePair<string, WoeBuildRule>> BuildUp = new[]
    {
        new KeyValuePair<string, WoeBuildRule>("drought", new WoeBuildRule(14, 21, 60)),
        new KeyValuePair<string, WoeBuildRule>("flood", new WoeBuildRule(3, 7, 60)),
        new KeyValuePair<string, WoeBuildRule>("sickness", new WoeBuildRule(21, 30, 60)),
        new KeyValuePair<string, WoeBuildRule>("wildfire", new WoeBuildRule(3, 5, 30)),
        new KeyValuePair<string, WoeBuildRule>("blight", new WoeBuildRule(10, 13, 50)),
        new KeyValuePair<string, WoeBuildRule>("quake", new WoeBuildRule(1, 3, 50)),
    };

    public static WoeBuildRule Rule(string kind) =>
        BuildUp.First(pair => pair.Key == kind).Value;

    static bool IsRain(string type) => type is "rain" or "storm" or "snow" or "blizzard";

    static double IsCold(string type, double temperature)
    {
        if (temperature <= -5) return 3;
        if (temperature <= 2) return 2;
        if (temperature <= 10 || type == "snow") return 1;
        return 0;
    }

    public static double WoeRate(string kind, double dry, double wet, double hardship) => kind switch
    {
        "drought" => 3 + Math.Min(2, Math.Floor(Math.Max(0, dry) / 7)),
        "flood" => 10 + 5 * Math.Min(3, Math.Max(0, wet)),
        "sickness" => 2 + (hardship >= 50 ? 1 : 0),
        "wildfire" => 6 + 2 * Math.Min(6, Math.Max(0, dry)),
        "blight" => 4 + 2 * Math.Max(0, wet),
        "quake" => 50,
        _ => 0,
    };

    public static double WoeCharge(string kind, double sinceDay, double day, double dry, double wet, double hardship)
    {
        var elapsed = Math.Max(0, Math.Floor(day) - Math.Floor(sinceDay));
        return Math.Min(100, WoeRate(kind, dry, wet, hardship) * elapsed);
    }

    public static WoeVerdictResult WoeVerdict(WoeWatch watch, NaturalDay at)
    {
        if (!string.IsNullOrEmpty(watch.Held)) return new WoeVerdictResult("keep");
        var elapsed = Math.Max(0, at.Day - watch.SinceDay);
        var charge = WoeCharge(watch.Kind, watch.SinceDay, at.Day, at.Dry, at.Wet, at.Hardship);
        var rule = Rule(watch.Kind);
        if (elapsed > rule.Typical) return new WoeVerdictResult("ended", null, "window");
        if (elapsed >= rule.Min && charge >= rule.Threshold) return new WoeVerdictResult("struck", charge);
        return new WoeVerdictResult("keep");
    }

    public static double NaturalHardship(double remaining, double cap, double activeWoe, double dry)
    {
        var emptied = cap > 0 ? 1 - Math.Max(0, Math.Min(1, remaining / cap)) : 0;
        var value = 40 * emptied
            + 15 * Math.Min(2, Math.Max(0, activeWoe))
            + 10 * Math.Min(3, Math.Floor(Math.Max(0, dry) / 7));
        return Math.Max(0, Math.Min(100, Math.Floor(value + 0.5)));
    }

    public static NaturalDay ComputeDay(
        double dayInput,
        string placeId,
        Func<double, int, NaturalWeather> weather,
        IReadOnlyList<WoeEntry> woe,
        double remaining,
        double cap)
    {
        var day = Math.Max(1, Math.Floor(dayInput));
        double dry = 0;
        for (var d = day; d >= Math.Max(1, day - 90); d -= 1)
        {
            var anyRain = false;
            for (var slot = 0; slot < 4; slot++)
                if (IsRain(weather(d, slot).Type)) { anyRain = true; break; }
            if (anyRain) break;
            dry += 1;
        }
        double wet = 0;
        double cold = 0;
        for (var d = Math.Max(1, day - 2); d <= day; d += 1)
        {
            for (var slot = 0; slot < 4; slot += 1)
            {
                var w = weather(d, slot);
                if (IsRain(w.Type)) wet += 1;
                cold = Math.Max(cold, IsCold(w.Type, w.Temperature));
            }
        }
        wet = Math.Min(3, wet);
        var activeWoe = woe.Count(entry =>
            entry.PlaceId == placeId && entry.Day <= day && (entry.UntilDay is null || entry.UntilDay >= day));
        var dryClamped = Math.Min(90, dry);
        return new NaturalDay(
            placeId,
            day,
            dryClamped,
            cold,
            wet,
            NaturalHardship(remaining, cap, activeWoe, dryClamped),
            activeWoe > 0);
    }

    static string JsNum(double value) =>
        Math.Floor(value) == value && Math.Abs(value) < 1e15
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);

    public static AdvanceWoeResult AdvanceWoe(
        double dayInput,
        IReadOnlyList<NaturalDay> days,
        IReadOnlyList<WoeWatch> watchesInput,
        IReadOnlyList<WoeEntry>? woe = null,
        string? observedPlaceId = null)
    {
        var day = Math.Max(1, Math.Floor(dayInput));
        var watches = new List<WoeWatch>();
        var raised = new List<WoeWatch>();
        var struck = new List<WoeEntry>();
        var ended = new List<string>();
        foreach (var watch in watchesInput)
        {
            var at = days.FirstOrDefault(d => d.PlaceId == watch.PlaceId && d.Day == day);
            if (at is null)
            {
                watches.Add(watch);
                continue;
            }
            var verdict = WoeVerdict(watch, at);
            if (verdict.Verdict == "struck")
            {
                var severity = verdict.Charge >= Rule(watch.Kind).Threshold * 1.3 ? "hard" : "short";
                var duration = watch.Kind is "flood" or "quake" ? 14 : 60;
                struck.Add(new WoeEntry
                {
                    Id = $"woe:{watch.PlaceId}:{watch.Kind}:{JsNum(day)}",
                    PlaceId = watch.PlaceId,
                    Kind = watch.Kind,
                    Day = day,
                    WatchId = watch.Id,
                    Severity = severity,
                    UntilDay = day + duration,
                });
            }
            else if (verdict.Verdict == "ended")
            {
                ended.Add(watch.Id);
            }
            else
            {
                var copy = watch.Clone();
                copy.Charge = verdict.Verdict == "keep"
                    ? WoeCharge(watch.Kind, watch.SinceDay, at.Day, at.Dry, at.Wet, at.Hardship)
                    : watch.Charge;
                watches.Add(copy);
            }
        }

        var active = new List<WoeEntry>();
        if (woe is not null) active.AddRange(woe);
        active.AddRange(struck);
        foreach (var at in days.Where(d => d.Day == day))
        {
            if (!string.IsNullOrEmpty(observedPlaceId) && at.PlaceId != observedPlaceId) continue;
            var kinds = new List<string>();
            if (at.Dry >= 3) kinds.Add("drought");
            if (at.Wet >= 3) kinds.Add("flood");
            if (at.Hardship >= 50) kinds.Add("sickness");
            foreach (var kind in kinds)
            {
                if (watches.Any(w => w.PlaceId == at.PlaceId && w.Kind == kind)) continue;
                if (active.Any(w => w.PlaceId == at.PlaceId && w.Kind == kind && w.Day <= day
                    && (w.UntilDay ?? double.PositiveInfinity) >= day)) continue;
                var watch = new WoeWatch
                {
                    Id = $"watch:{at.PlaceId}:{kind}:{JsNum(day)}",
                    PlaceId = at.PlaceId,
                    Kind = kind,
                    SinceDay = day,
                    Charge = 0,
                    Threshold = Rule(kind).Threshold,
                };
                watches.Add(watch);
                raised.Add(watch);
            }
        }
        var eased = (woe ?? Array.Empty<WoeEntry>())
            .Where(entry => entry.UntilDay == day - 1)
            .Select(entry => entry.Id)
            .ToList();
        return new AdvanceWoeResult(watches, struck, raised, ended, eased);
    }

    public static TravelDaysResult TravelDaysFor(double baseDays, string season, double cold, double wet, string? load = null)
    {
        var factor = 1.0;
        var why = new List<string>();
        if (wet >= 2) { factor += 0.25; why.Add("wet roads"); }
        if (cold >= 2) { factor += 0.2; why.Add("cold"); }
        if (season == "winter") { factor += 0.25; why.Add("winter"); }
        if (load == "pack") { factor += 0.2; why.Add("heavy load"); }
        else if (load == "wounded") { factor += 0.5; why.Add("wounded"); }
        var days = Math.Max(1, Math.Ceiling(Math.Max(0, baseDays) * factor));
        var whyText = why.Count > 0 ? string.Join(", ", why) : "normal";
        return new TravelDaysResult(days, whyText);
    }

    public static WoeForecastRangeResult WoeForecastRange(string kind)
    {
        var rule = Rule(kind);
        return new WoeForecastRangeResult(rule.Min, rule.Typical);
    }

    public static string NaturalNotes(NaturalDay day, NaturalDay? previous = null)
    {
        var lines = new List<string>();
        if (day.Dry >= 3) lines.Add($"{day.PlaceId} — dry {JsNum(day.Dry)} days");
        if (day.Hardship >= 50) lines.Add($"hardship {JsNum(day.Hardship)}");
        if (day.Woeful) lines.Add("woe active");
        if (previous is not null && previous.Dry == day.Dry && previous.Hardship == day.Hardship && previous.Woeful == day.Woeful)
            return "";
        var text = $"LAND (engine): {string.Join("; ", lines)}";
        return text.Length <= 200 ? text : text[..199] + "…";
    }

    static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return null;
    }

    static WoeWatch ParseWatch(JsonObject obj) => new()
    {
        Id = Str(obj["id"]) ?? "",
        PlaceId = Str(obj["placeId"]) ?? "",
        Kind = Str(obj["kind"]) ?? "",
        SinceDay = Num(obj["sinceDay"]) ?? 0,
        Charge = Num(obj["charge"]) ?? 0,
        Threshold = Num(obj["threshold"]) ?? 0,
        Held = Str(obj["held"]),
    };

    static WoeEntry ParseEntry(JsonObject obj) => new()
    {
        Id = Str(obj["id"]) ?? "",
        PlaceId = Str(obj["placeId"]) ?? "",
        Kind = Str(obj["kind"]) ?? "",
        Day = Num(obj["day"]) ?? 0,
        WatchId = Str(obj["watchId"]) ?? "",
        Severity = Str(obj["severity"]) ?? "short",
        UntilDay = Num(obj["untilDay"]),
    };

    /// <summary>WoeWatch ledger fold (E4): ordered by ordinal/eventId; never resurrects ended watches.</summary>
    public static WoeLedgerFold FoldWoeLedger(IReadOnlyList<WoeLedgerEvent> events)
    {
        var ordered = events
            .OrderBy(e => e.Ordinal ?? 0)
            .ThenBy(e => e.EventId, StringComparer.InvariantCulture)
            .ToList();
        var order = new List<string>();
        var watches = new Dictionary<string, WoeWatch>(StringComparer.Ordinal);
        var woe = new List<WoeEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in ordered)
        {
            if (!seen.Add(e.EventId)) continue;
            if (e.Kind == "natural.watch" && e.Data?["watch"] is JsonObject watchObj)
            {
                var watch = ParseWatch(watchObj);
                if (!watches.ContainsKey(watch.Id)) order.Add(watch.Id);
                watches[watch.Id] = watch;
            }
            else if (e.Kind == "natural.struck" && e.Data?["entry"] is JsonObject entryObj)
            {
                var entry = ParseEntry(entryObj);
                watches.Remove(entry.WatchId);
                woe.Add(entry);
            }
            else if (e.Kind == "natural.watch_ended" && Str(e.Data?["watchId"]) is { } endedId)
            {
                watches.Remove(endedId);
            }
        }
        return new WoeLedgerFold(
            order.Where(watches.ContainsKey).Select(id => watches[id]).OrderBy(w => w.Id, StringComparer.InvariantCulture).ToList(),
            woe);
    }
}
