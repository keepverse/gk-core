using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>Map time scale (blueprint `time-scale.ts`): minutes-per-day authored per map profile.</summary>
public sealed record MapTimeScale(int MinutesPerDay);

public sealed record MapCalendar(int DayIndex, int DayNumber, int WeekIndex, int DayOfWeek, int HourOfDay, string Daypart);

/// <summary>
/// Day-based time scale math, ported 1:1. Under D1(a) the campaign gear counts
/// whole turns (1 turn = 1 day at the mesh); this minute vocabulary remains
/// the map-profile presentation scale it was in the blueprint.
/// </summary>
public static class MapTimeScales
{
    public const int StandardMinutesPerDay = 1440;
    public const int HoursPerDay = 24;
    public const int DaysPerWeek = 7;

    public static readonly IReadOnlyList<string> Dayparts =
        new[] { "dawn", "morning", "noon", "afternoon", "dusk", "night" };

    public static readonly MapTimeScale Standard = new(StandardMinutesPerDay);

    public static ReadResult<MapTimeScale> MakeMapTimeScale(double minutesPerDay)
    {
        if (minutesPerDay != Math.Truncate(minutesPerDay) || minutesPerDay <= 0 || minutesPerDay % HoursPerDay != 0)
        {
            return ReadResult<MapTimeScale>.Refused(new Refusal(
                "bad_time_scale",
                "minutesPerDay must be a positive integer divisible by 24 (one round = one hour).",
                new Dictionary<string, JsonNode?> { ["minutesPerDay"] = JsonValue.Create(minutesPerDay) }));
        }
        return ReadResult<MapTimeScale>.Success(new MapTimeScale((int)minutesPerDay));
    }

    public static ReadResult<MapTimeScale> ResolveMapTimeScale(JsonObject profileData)
    {
        var raw = profileData["minutesPerDay"];
        if (raw is null) return ReadResult<MapTimeScale>.Success(Standard);
        if (ContentGuards.FiniteNumber(raw) is not { } value)
        {
            return ReadResult<MapTimeScale>.Refused(new Refusal(
                "bad_time_scale", "minutesPerDay must be a number.",
                new Dictionary<string, JsonNode?> { ["minutesPerDay"] = null }));
        }
        return MakeMapTimeScale(value);
    }

    public static double MinutesPerRound(MapTimeScale scale) => (double)scale.MinutesPerDay / HoursPerDay;
    public static double MinutesForRounds(double rounds, MapTimeScale scale) => rounds * MinutesPerRound(scale);
    public static double MinutesForDays(double days, MapTimeScale scale) => days * scale.MinutesPerDay;
    public static double MinutesPerWeek(MapTimeScale scale) => DaysPerWeek * (double)scale.MinutesPerDay;

    public static MapCalendar CalendarAt(double minute, MapTimeScale scale)
    {
        var total = Math.Max(0, Math.Floor(minute));
        var dayIndex = (int)Math.Floor(total / scale.MinutesPerDay);
        var minuteOfDay = total % scale.MinutesPerDay;
        var hourOfDay = (int)Math.Floor(minuteOfDay / MinutesPerRound(scale));
        var daypartIndex = Math.Min(Dayparts.Count - 1, (int)Math.Floor((double)hourOfDay * Dayparts.Count / HoursPerDay));
        return new MapCalendar(
            dayIndex,
            dayIndex + 1,
            dayIndex / DaysPerWeek,
            dayIndex % DaysPerWeek,
            hourOfDay,
            Dayparts[daypartIndex]);
    }

    public static int DayIndexAt(double minute, MapTimeScale scale) => CalendarAt(minute, scale).DayIndex;
    public static int WeekIndexAt(double minute, MapTimeScale scale) => CalendarAt(minute, scale).WeekIndex;
}
