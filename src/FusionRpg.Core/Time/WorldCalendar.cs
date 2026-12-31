namespace FusionRpg.Core.Time;

/// <summary>
/// World season calendar from snapshot <c>shared/features/world/overworld.ts</c>:
/// Game Mode keeps no calendar beyond the day count, so a season is 90 days and
/// day 1 is the first day of spring. Ported at W8 T8.3-4b-2 because the weather
/// metadata glue needs <c>worldSeason</c>; T8.4 overworld delegates here.
/// </summary>
public static class WorldCalendar
{
    public static readonly IReadOnlyList<string> WorldSeasons = new[] { "spring", "summer", "autumn", "winter" };
    public const int WorldSeasonDays = 90;

    /// <summary>Season of a game day (1 is the first). Non-finite input mirrors JS undefined → null.</summary>
    public static string? WorldSeason(double day)
    {
        if (!double.IsFinite(day)) return null;
        var normalized = Math.Max(1, Math.Floor(day));
        var index = Math.Floor((normalized - 1) / WorldSeasonDays) % WorldSeasons.Count;
        if (double.IsNaN(index)) return null;
        return WorldSeasons[(int)index];
    }
}
