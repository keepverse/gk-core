namespace FusionRpg.Core.Battle;

/// <summary>
/// The one conversion between a stack's HP pool and (living units, top-unit wounds)
/// — `spec-stack-combatant.md` register row 21's arithmetic half, built on the
/// `member-stack` spec's definitions. All three operations are `checked` and widen
/// before multiplying; the only division is <see cref="FromPool"/>'s ceiling by
/// <paramref name="unitHp"/>, and a unit HP of 0 is rejected before it can divide.
/// </summary>
public static class StackArithmetic
{
    /// <summary>(Count − 1) × unitHp + (unitHp − wounds): the pool a stack of
    /// <paramref name="count"/> units with <paramref name="wounds"/> damage on its
    /// top unit enters a battle with. Count 0 is the empty pool.</summary>
    public static long EffectivePool(long count, long unitHp, long wounds)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "count cannot be negative");
        if (unitHp <= 0) throw new ArgumentOutOfRangeException(nameof(unitHp), unitHp, "unit HP must be positive");
        if (count == 0) return 0;
        if (wounds < 0 || wounds >= unitHp)
            throw new ArgumentOutOfRangeException(nameof(wounds), wounds, "wounds address the top unit only: 0 <= wounds < unitHp");
        return checked((count - 1) * unitHp + (unitHp - wounds));
    }

    /// <summary>The inverse: living units and top-unit wounds for a remaining pool.
    /// count = ceil(pool / unitHp); wounds = count × unitHp − pool. Pool ≤ 0 → (0, 0).</summary>
    public static (long Count, long Wounds) FromPool(long pool, long unitHp)
    {
        if (unitHp <= 0) throw new ArgumentOutOfRangeException(nameof(unitHp), unitHp, "unit HP must be positive");
        if (pool <= 0) return (0, 0);
        var count = checked((pool + unitHp - 1) / unitHp);
        var wounds = checked(count * unitHp - pool);
        return (count, wounds);
    }

    /// <summary>Heal the top unit by <paramref name="amount"/>: returns the top unit's
    /// remaining wounds. Never above full, never raising the living count.</summary>
    public static long HealTop(long unitHp, long wounds, long amount)
    {
        if (unitHp <= 0) throw new ArgumentOutOfRangeException(nameof(unitHp), unitHp, "unit HP must be positive");
        if (wounds < 0 || wounds >= unitHp)
            throw new ArgumentOutOfRangeException(nameof(wounds), wounds, "wounds address the top unit only: 0 <= wounds < unitHp");
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), amount, "heal amount cannot be negative");
        return Math.Max(0, wounds - amount);
    }
}
