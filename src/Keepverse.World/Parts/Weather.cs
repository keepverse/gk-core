namespace Keepverse.World;

/// <summary>Dry or wet, in spells. It is worked out from the seed and the day and kept nowhere, so a forecast is honest and no order
/// changes it.</summary>
/// <param name="Since">How many days it has been so, this one included.</param>
/// <param name="Left">How many more days it will be.</param>
public sealed record Weather(string Word, int Since, int Left)
{
    public const string Dry = "dry", Wet = "wet";

    public static Weather On(WorldContent c, Page page, int day)
    {
        var draw = RandomStream.Of(page.Seed, FormattableString.Invariant($"{page.Land}/weather"));
        var (word, begins) = (draw.Chance(60) ? Dry : Wet, 1);
        while (true)
        {
            var days = draw.Between((c.Tuning.Means(word, "least"), c.Tuning.Means(word, "most")));
            if (day < begins + days) return new(word, day - begins + 1, begins + days - 1 - day);
            (word, begins) = (word == Dry ? Wet : Dry, begins + days);
        }
    }
}
