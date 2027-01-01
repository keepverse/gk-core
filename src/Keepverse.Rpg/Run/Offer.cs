namespace Keepverse.Rpg;

/// <summary>One contract, complete: the fight it leads to and what it pays.</summary>
public sealed record Offer(string Id, string Kind, Fight Fight, Item Promised, int Xp)
{
    /// <summary>The name of contracts as a maker of fights.</summary>
    public const string Maker = "contract";
}
