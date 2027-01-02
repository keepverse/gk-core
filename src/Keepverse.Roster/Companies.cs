namespace Keepverse.Roster;

/// <summary>When one of a stack that was all but lost steps out of it with a name.</summary>
/// <param name="Least">The stack had so many bodies at least when the fight began.</param>
/// <param name="Share">And no more than this percent of them came back.</param>
/// <param name="Chance">Percent, drawn after the fight.</param>
public sealed record SurvivorRules(int Least, int Share, int Chance)
{
    public bool May(int began, int left) => began >= Least && left > 0 && left * 100 <= began * Share;

    /// <summary>The most of so many who may come back for one of them to step forward; none when they are too few.</summary>
    public int Most(int bodies) => bodies < Least ? 0 : bodies * Share / 100;
}
