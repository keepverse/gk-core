using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Time;

/// <summary>In-game calendar time (day from 1; hour 0–23; minute 0–59; fractional minutes survive addMinutes).</summary>
public sealed record GameTime(int Day, int Hour, double Minute);

/// <summary>
/// Deterministic game clock from snapshot <c>services/game/time.service.ts</c> (W8 T8.2e-1,
/// U3). No LLM; the server ticks the clock. Golden vectors executed from the snapshot TS
/// under Node 25.
/// </summary>
public static class GameClock
{
    public static readonly IReadOnlyDictionary<string, double> ActionDurations = new Dictionary<string, double>
    {
        ["dialogue"] = 15, ["explore"] = 30, ["combat_round"] = 5, ["combat_end"] = 15,
        ["rest_short"] = 60, ["rest_long"] = 480, ["travel"] = 120, ["craft"] = 45,
        ["shop"] = 20, ["investigate"] = 25, ["default"] = 15,
    };

    static readonly IReadOnlyDictionary<string, int> TimeOfDayHours = new Dictionary<string, int>
    {
        ["dawn"] = 6, ["morning"] = 8, ["afternoon"] = 14, ["evening"] = 18, ["night"] = 21, ["midnight"] = 0,
    };

    static readonly string[] TimeOfDayLabels = { "dawn", "morning", "afternoon", "evening", "night", "midnight" };

    public static GameTime CreateInitialTime() => new(1, 8, 0);

    public static GameTime AdvanceTime(GameTime current, string action)
    {
        var minutes = ActionDurations.TryGetValue(action, out var duration) ? duration : ActionDurations["default"];
        return AddMinutes(current, minutes);
    }

    /// <summary>The clock as minutes since day 0.</summary>
    public static double GameTimeMinutes(GameTime time) => time.Day * 1440 + time.Hour * 60 + time.Minute;

    public static GameTime AddMinutes(GameTime current, double minutes)
    {
        var totalMinutes = current.Day * 1440.0 + current.Hour * 60 + current.Minute + minutes;
        var day = Math.Floor(totalMinutes / 1440);
        totalMinutes -= day * 1440;
        var hour = Math.Floor(totalMinutes / 60);
        var minute = totalMinutes % 60;
        return new GameTime((int)Math.Max(1, day), (int)hour, minute);
    }

    public static string GetTimeOfDay(double hour)
    {
        if (hour >= 5 && hour < 7) return "dawn";
        if (hour >= 7 && hour < 12) return "morning";
        if (hour >= 12 && hour < 17) return "afternoon";
        if (hour >= 17 && hour < 20) return "evening";
        if (hour >= 20) return "night";
        return "midnight";
    }

    /// <summary>Apply a scene analyzer label without inventing a day skip on repeated labels.</summary>
    public static GameTime SetTimeOfDay(GameTime current, string label)
    {
        var currentLabel = GetTimeOfDay(current.Hour);
        if (label == currentLabel) return current;
        var targetHour = TimeOfDayHours[label];
        var targetDay = targetHour <= current.Hour ? current.Day + 1 : current.Day;
        return current with { Day = targetDay, Hour = targetHour, Minute = 0 };
    }

    static string JsNumberString(double value)
    {
        if (Math.Floor(value) == value && Math.Abs(value) < 1e15) return ((long)value).ToString(CultureInfo.InvariantCulture);
        return value.ToString("R", CultureInfo.InvariantCulture);
    }

    public static string FormatGameTime(GameTime time)
    {
        var tod = GetTimeOfDay(time.Hour);
        var hourStr = JsNumberString(time.Hour).PadLeft(2, '0');
        var minStr = JsNumberString(time.Minute).PadLeft(2, '0');
        return $"Day {time.Day}, {hourStr}:{minStr} ({tod})";
    }

    static bool TryFiniteNumber(JsonNode? node, out double value)
    {
        value = double.NaN;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out value)) return double.IsFinite(value);
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    /// <summary>
    /// A game's clock as minutes from its start; null when the game keeps no clock
    /// (day missing/non-number; hour/minute non-number count as 0; JS Math.round then clamp ≥ 0).
    /// </summary>
    public static double? GameClockMinutes(JsonNode? time)
    {
        if (time is not JsonObject obj) return null;
        if (!TryFiniteNumber(obj["day"], out var day)) return null;
        double At(string key) => TryFiniteNumber(obj[key], out var v) ? v : 0;
        return Math.Max(0, Math.Floor(day * 1440 + At("hour") * 60 + At("minute") + 0.5));
    }

    public static bool IsTimeOfDayLabel(string action) => TimeOfDayLabels.Contains(action);

    /// <summary><c>gameTimeMinutes((meta.gameTime as GameTime) ?? createInitialTime())</c>: object fields must all be numbers; absent/null uses initial.</summary>
    public static double GameTimeMinutesFromMeta(JsonObject meta)
    {
        if (!meta.TryGetPropertyValue("gameTime", out var node) || node is null)
            return GameTimeMinutes(CreateInitialTime());
        if (node is not JsonObject gt) return double.NaN;
        double Read(string key)
        {
            if (!gt.TryGetPropertyValue(key, out var n) || n is null) return double.NaN;
            if (n is JsonValue v && TryFiniteNumber(v, out var d)) return d;
            return double.NaN;
        }
        return Read("day") * 1440 + Read("hour") * 60 + Read("minute");
    }

    /// <summary>Snapshot <c>currentWorldMinute</c>: <c>gameSim.appliedMinute</c> if finite, else gameTime (initial Day 1 08:00 when absent).</summary>
    public static double WorldMinute(JsonObject meta)
    {
        if (meta["gameSim"] is JsonObject sim && TryFiniteNumber(sim["appliedMinute"], out var applied))
            return applied;
        if (!meta.TryGetPropertyValue("gameTime", out var timeNode) || timeNode is null)
            return GameTimeMinutes(CreateInitialTime());
        if (timeNode is not JsonObject gt) return double.NaN;
        var day = TryFiniteNumber(gt["day"], out var d) ? d : double.NaN;
        var hour = TryFiniteNumber(gt["hour"], out var h) ? h : double.NaN;
        var minute = TryFiniteNumber(gt["minute"], out var m) ? m : double.NaN;
        return day * 1440 + hour * 60 + minute;
    }
}
