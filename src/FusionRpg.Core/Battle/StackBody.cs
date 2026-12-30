namespace FusionRpg.Core.Battle;

/// <summary>
/// Register row 21 (`battle-engine-ssot.md` §3b): a combatant made of N identical
/// units. One HP pool; living units are derived from the pool through
/// <see cref="StackArithmetic"/> — never stored, never counted by a loop — so damage
/// overflow down the stack is implicit and whole units die before the next is wounded.
///
/// The spec's signatures take the engine's actor state; this module takes the three
/// pool primitives instead, because the actor state type is private to
/// `BattleEngine` and the world side must convert pools through the same functions.
/// Identity rule: a null <paramref name="unitCount"/> is an ordinary single
/// combatant and every function returns exactly what it returned before stacks
/// existed — that identity is what keeps every existing golden byte-identical.
/// </summary>
public static class StackBody
{
    /// <summary>1 for any actor without a count; `ceil(hp / unitHp)` otherwise. Dead ⇒ 0.</summary>
    public static long LivingUnits(long hp, long? unitCount, long? unitHp)
    {
        if (unitCount is null) return hp > 0 ? 1 : 0;
        return StackArithmetic.FromPool(hp, RequiredUnitHp(unitCount, unitHp)).Count;
    }

    /// <summary>The one outgoing scale: <paramref name="signedDelta"/> × living units,
    /// checked (widened before multiplying). Identity when there is no count — called
    /// at the one dispatch site only (`BattleRunState.DispatchHit`).</summary>
    public static long ScaleOutgoing(long hp, long? unitCount, long? unitHp, long signedDelta) =>
        checked(signedDelta * LivingUnits(hp, unitCount, unitHp));

    /// <summary>The one heal bound: a positive delta never lifts the pool above
    /// living-units × unit HP, so a heal restores the top unit only and can never
    /// resurrect a dead one. Identity when there is no count.</summary>
    public static long BoundHeal(long hp, long? unitCount, long? unitHp, long positiveDelta)
    {
        if (positiveDelta < 0)
            throw new ArgumentOutOfRangeException(nameof(positiveDelta), positiveDelta, "BoundHeal takes a heal amount");
        if (unitCount is null) return positiveDelta;
        var living = LivingUnits(hp, unitCount, unitHp);
        var cap = checked(living * RequiredUnitHp(unitCount, unitHp));
        var room = Math.Max(0, cap - hp);
        return Math.Min(positiveDelta, room);
    }

    static long RequiredUnitHp(long? unitCount, long? unitHp) =>
        unitHp is > 0 ? unitHp.Value
            : throw new ArgumentException($"stack with UnitCount={unitCount} requires UnitHp >= 1 (setup validation rejects this earlier; reaching here is a caller bug)");
}
