using FusionRpg.Core.Actors;

namespace FusionRpg.Core.Battle;

/// <summary>
/// Register row 21 (`battle-engine-ssot.md` §3b): a combatant made of N identical
/// units. One HP pool; living units are derived from the pool through
/// <see cref="StackArithmetic"/> — never stored, never counted by a loop — so damage
/// overflow down the stack is implicit and whole units die before the next is wounded.
/// </summary>
public static class StackBody
{
    /// <summary>Living bodies: one for a lone actor, full and wounded units for a stack.</summary>
    public static long LivingUnits(long hp, GameActor actor) =>
        actor.Count == 1 ? (hp > 0 ? 1 : 0) : StackArithmetic.FromPool(hp, actor.UnitHp).Count;

    /// <summary>An outgoing delta authored for one unit, for everyone still standing.</summary>
    public static long ScaleOutgoing(long hp, GameActor actor, long signedDelta) => checked(signedDelta * LivingUnits(hp, actor));

    /// <summary>A heal tops up the wounded unit and never raises the dead.</summary>
    public static long BoundHeal(long hp, GameActor actor, long positiveDelta)
    {
        if (positiveDelta < 0)
            throw new ArgumentOutOfRangeException(nameof(positiveDelta), positiveDelta, "BoundHeal takes a heal amount");
        return actor.Count == 1 ? positiveDelta : Math.Min(positiveDelta, Math.Max(0, checked(LivingUnits(hp, actor) * actor.UnitHp) - hp));
    }
}
