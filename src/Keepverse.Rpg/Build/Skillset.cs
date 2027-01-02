namespace Keepverse.Rpg;

/// <summary>Who learns more skills than a fight has places for chooses in camp. What one is born with, what gear teaches and what
/// everybody can do takes no place.</summary>
public static class Skillset
{
    /// <summary>Whether it takes a place.</summary>
    public static bool Places(RpgContent c, string species, string skill) => c.Tuning.Learn.Contains(skill) && !c.Species[species].Skills.Contains(skill) && c.Skills[skill].Need.Scores.Count > 0;

    /// <summary>Everything these scores have earned, beyond what the species is born with and what asks for none.</summary>
    public static IReadOnlyList<string> Earned(RpgContent c, string species, IReadOnlyDictionary<string, int> scores) =>
        c.Tuning.Learn.Where(id => Places(c, species, id) && c.Skills[id].Need.Scores.All(n => scores.GetValueOrDefault(n.Key) >= n.Value)).ToArray();

    /// <summary>What they learn from: everything but what they have learned and left at home. What is not earned yet stays in sight,
    /// and waits.</summary>
    /// <param name="chosen">None for who never chose: they take what asked most of them.</param>
    public static IReadOnlyList<string> Carried(RpgContent c, string species, IReadOnlyDictionary<string, int> scores, IReadOnlyList<string>? chosen)
    {
        var earned = Earned(c, species, scores);
        var carried = chosen is not null ? chosen.Where(earned.Contains).ToArray()
            : earned.OrderByDescending(id => c.Skills[id].Need.Scores.Values.DefaultIfEmpty(0).Sum()).Take(c.Tuning.SkillPlaces).ToArray();
        return c.Tuning.Learn.Where(id => carried.Contains(id) || !earned.Contains(id)).ToArray();
    }

    /// <summary>Why this cannot be carried; null when it can.</summary>
    public static string? Refuse(RpgContent c, Person p, IReadOnlyList<string> chosen)
    {
        if (chosen.Count > c.Tuning.SkillPlaces) return $"There are places for {c.Tuning.SkillPlaces} skills.";
        if (chosen.Distinct().Count() != chosen.Count) return "A skill takes one place.";
        return chosen.FirstOrDefault(id => !Earned(c, p.Species, p.Scores).Contains(id)) is not { } strange ? null
            : c.Species[p.Species].Skills.Contains(strange) ? $"{p.Name} was born with {c.NameOf(strange)}; it takes no place." : $"{p.Name} has not learned {c.NameOf(strange)}.";
    }
}
