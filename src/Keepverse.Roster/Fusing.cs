namespace Keepverse.Roster;

/// <summary>Stars and recipes, from the old fusion as it was, without its shards and essences: here the price is people and souls.</summary>
/// <param name="Stars">How many stars a rung can reach.</param>
/// <param name="AtFive">Percent of strength five stars give. What others give follows from how many people they took.</param>
/// <param name="StarPrice">Souls for a star, whoever gets it.</param>
/// <param name="Rise">Souls for rising to a rung, once in a life and only with every star.</param>
/// <param name="Recipe">Souls for making somebody of a rung out of two.</param>
/// <param name="Pick">Souls for keeping one trait for sure, by the rung of whoever brings it.</param>
/// <param name="Traits">How many traits somebody of a rung has.</param>
public sealed record FusionRules(IReadOnlyDictionary<Rung, int> Stars, int AtFive, int StarPrice, IReadOnlyDictionary<Rung, int> Rise, IReadOnlyDictionary<Rung, int> Recipe, IReadOnlyDictionary<Rung, int> Pick,
    IReadOnlyDictionary<Rung, int> Traits);

public static class Fusing
{
    /// <summary>People given for the next star: one more than the star's number, so each is dearer than the last.</summary>
    public static int Takes(int stars) => stars + 2;

    /// <summary>Everybody given until so many stars.</summary>
    public static int Given(int stars) => stars * (stars + 3) / 2;

    /// <summary>Percent more strength. It grows with the people it took, so the last star is no worse a bargain than the first.</summary>
    public static decimal Strength(FusionRules r, int stars) => Math.Round((decimal)r.AtFive * Given(stars) / Given(5), 1);

    public static Rung Above(Rung rung) => rung == Rung.Almanac ? rung : rung + 1;
}
