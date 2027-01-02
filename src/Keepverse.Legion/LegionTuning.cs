using Keepverse.Rpg;

namespace Keepverse.Legion;

/// <summary>What the pack says about legions, in legion.json.</summary>
/// <param name="PerPoint">Leadership one point of an attribute gives.</param>
/// <param name="Free">Bodies of a legion that ask nothing.</param>
/// <param name="FreeBelow">Kinds of this tier and above always ask.</param>
/// <param name="Price">Leadership for one point of a species' cost.</param>
/// <param name="LeastShare">A smaller part of a species' share asks nothing.</param>
/// <param name="Leads">Stacks one commander can lead. The hero leads whoever is left.</param>
/// <param name="Stacks">Places for stacks in one legion.</param>
/// <param name="SplitOff">Most legions beside the hero's.</param>
/// <param name="LeavesBelow">A stack that began a fight with less control may walk away after it.</param>
/// <param name="LeavesPerPoint">Percent of a chance for each point below.</param>
/// <param name="Unrest">How much of what is missing in leadership the whole legion feels, in percent.</param>
/// <param name="Recovers">So many fights a commander who fell stays in camp.</param>
/// <param name="Yields">Percent of all beaten bodies that lay down their arms and would march with the winner.</param>
public sealed record LegionTuning(int PerPoint, int Free, int FreeBelow, int Price, int LeastShare, int Leads, int Stacks, int SplitOff, int LeavesBelow, int LeavesPerPoint, int Unrest, int Recovers, int Yields)
{
    internal static LegionTuning Read(Node n)
    {
        var (free, leaves) = (n.Child("free"), n.Child("leaves"));
        var t = new LegionTuning(n.Int("perPoint"), free.Int("bodies"), free.Int("belowTier"), n.Int("price"), n.Int("leastShare"), n.Int("leads"), n.Int("stacks"), n.Int("splitOff"),
            leaves.Int("below"), leaves.Int("perPoint"), n.Int("unrest"), n.Int("recovers"), n.Int("yields"));
        free.End();
        leaves.End();
        n.End();
        return t;
    }

    /// <summary>What one body of a species asks. No level, build or gear is looked at, so it can never grow.</summary>
    public IReadOnlyDictionary<string, decimal> Asks(SpeciesEntry s) => Leading.Asks(s.Cost * Price, s.Share, SpeciesEntry.WholeShare, LeastShare);

    public Led Led(RpgContent c, Stack s) => new(s.Id, s.Bodies, c.Species[s.Species].Tier < FreeBelow, Asks(c.Species[s.Species]));
}
