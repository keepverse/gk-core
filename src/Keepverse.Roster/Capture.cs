namespace Keepverse.Roster;

/// <summary>When somebody can be taken alive, from the old capture: a seal, and a chance that grows with what they suffer and with
/// every time it failed.</summary>
/// <param name="Chance">Percent, for the commonest.</param>
/// <param name="PerRung">So much less for every rung of rarity.</param>
/// <param name="PerStatus">So much more for everything else that ails them.</param>
/// <param name="PerFailure">So much more for every one who got away since the last was taken.</param>
public sealed record CaptureRules(int Chance, int PerRung, int PerStatus, int PerFailure, int Least, int Most)
{
    /// <summary>Percent. The player sees it before they strike; it is drawn once, after the fight.</summary>
    public int Of(Rung rarity, int ails, int failures) => Math.Clamp(Chance - PerRung * (int)rarity + PerStatus * ails + PerFailure * failures, Least, Most);
}
