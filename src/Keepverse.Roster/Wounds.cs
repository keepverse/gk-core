namespace Keepverse.Roster;

/// <summary>One step of how badly somebody is hurt.</summary>
/// <param name="Health">Percent of health it takes until it has healed.</param>
/// <param name="Rests">So long in camp, counted in fights, until it is one step better.</param>
public sealed record WoundTier(string Id, string Name, string Text, int Health, int Rests);

/// <param name="Tiers">From the lightest to the last one; past the last is death.</param>
/// <param name="Below">Whoever ends a fight with less than so many percent of health is one step worse.</param>
/// <param name="Fell">Whoever falls is so many steps worse, but only who is at the last step already dies of it.</param>
/// <param name="Worsens">Whoever marches on with a wound is one step worse after so many fights.</param>
public sealed record WoundRules(IReadOnlyList<WoundTier> Tiers, int Below, int Fell, int Worsens);

/// <param name="Tier">From 1, the lightest.</param>
/// <param name="Since">Fights since it became what it is, in camp or on the march.</param>
public sealed record Wound(int Tier, int Since)
{
    /// <summary>Whether they were on the march since then; going to camp or back begins the count anew.</summary>
    public bool Marching { get; init; }
}

/// <summary>How somebody came through the time of one fight.</summary>
public enum Through { Rested, Whole, Hurt, Fell }

/// <summary>Wounds in steps, for everyone with a name, the hero too. Nothing is rolled: the player can count on their fingers
/// what one more fight may do.</summary>
public static class Healing
{
    /// <returns>The wound now, none for the healthy, and whether they are dead.</returns>
    public static (Wound? Now, bool Dies) After(WoundRules rules, Wound? was, Through how)
    {
        var last = rules.Tiers.Count;
        switch (how)
        {
            case Through.Fell:
                return was?.Tier == last ? ((Wound?)null, true) : (new Wound(Math.Min(last, (was?.Tier ?? 0) + rules.Fell), 0) { Marching = true }, false);
            case Through.Hurt when was?.Tier != last:
                // Whoever is still on their feet does not die of this fight.
                return (new(Math.Min(last, (was?.Tier ?? 0) + 1), 0) { Marching = true }, false);
            case Through.Rested when was is not null:
                var rested = was.Marching ? 1 : was.Since + 1;
                return rested < rules.Tiers[was.Tier - 1].Rests ? (was with { Since = rested, Marching = false }, false) : (was.Tier == 1 ? null : new(was.Tier - 1, 0), false);
            case Through.Whole or Through.Hurt when was is not null:
                var marched = was.Marching ? was.Since + 1 : 1;
                return marched < rules.Worsens ? (was with { Since = marched, Marching = true }, false) : was.Tier == last ? ((Wound?)null, true) : (new Wound(was.Tier + 1, 0) { Marching = true }, false);
            default:
                return (null, false);
        }
    }

    /// <summary>One step better at once, as a ritual does.</summary>
    public static Wound? Better(Wound was) => was.Tier == 1 ? null : new(was.Tier - 1, 0) { Marching = was.Marching };

    /// <summary>Fights in camp until nothing is left of it.</summary>
    public static int Until(WoundRules rules, Wound was) => rules.Tiers.Take(was.Tier).Sum(t => t.Rests) - (was.Marching ? 0 : was.Since);

    /// <summary>Fights on the march until it is a step worse.</summary>
    public static int Left(WoundRules rules, Wound was) => rules.Worsens - (was.Marching ? was.Since : 0);

    /// <summary>Whether one more fall is the last.</summary>
    public static bool Deadly(WoundRules rules, Wound? was) => was?.Tier == rules.Tiers.Count;
}
