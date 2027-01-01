using FusionRpg.Core.Battle;
using FusionRpg.Core.Creatures.Contracts;
using FusionRpg.Core.Creatures.Fusion;

namespace FusionRpg.Core.Stats.Derived.Subsystems;

/// <summary>
/// channelmods-hub (Wave 1a) — the ONE formula for the two squad-build producers that used to
/// invent combat magnitudes privately in <c>WebMatchService.StarChannelMods</c> /
/// <c>LoyaltyChannelMods</c>. Star ranks (spec-creature-fusion.md F8) and contract loyalty
/// (spec-creature-contracts.md G7) are flat per-mille shares of the actor's level base stats; the
/// arithmetic is identical whether it reaches battle as an ordinary ChannelMod (shim until
/// <c>battle-hub-fuse</c>) or a Hub derived contribution (sheet / post-fuse battle).
///
/// <para><b>Re-home only, no formula change</b> (plan Ask-first: "baseline seed formulas —
/// re-home only"). The two expressions below are byte-for-byte the pre-migration ones, including
/// the <c>star</c>/<c>rank-step</c> floor, so every battle and expedition golden is untouched.</para>
///
/// <para><b>SourceId grammar.</b> GG-49 has no star/loyalty family; per the plan's Ask-first default
/// ("reuse GG-49 families already in use") these mint <c>grant:star:{n}</c> / <c>grant:loyalty:{n}</c>
/// through <see cref="ContributionSourceIds.Grant"/>. A dedicated family is a tracked follow-up, not
/// invented here.</para>
/// </summary>
public static class StarLoyaltyBonus
{
    public readonly record struct ChannelBonus(long Power, long Defense);

    /// <summary>Star share, or null when the actor has no stars (the pre-migration empty case).</summary>
    public static ChannelBonus? Star(int star, int level)
    {
        if (star <= 0) return null;
        // The per-mille bonus is a CURVE indexed on the triangular sacrifice cost, not `star` times
        // a flat rate -- so `star` must not be multiplied in again. Floored at `star` so low-level
        // stars still register. Unchanged from WebMatchService.StarChannelMods.
        var power = Math.Max(star, BattleRuleset.BaseAtk(level) * StarPolicy.StarPowerMilli(star) / 1000);
        var defense = Math.Max(star, BattleRuleset.BaseDefense(level) * StarPolicy.StarDefenseMilli(star) / 1000);
        return new ChannelBonus(power, defense);
    }

    /// <summary>Loyalty share, or null at the Bound/Insubordinate bands that pay +0 per-mille.
    /// A non-positive loyalty is an ABSENT contract: it short-circuits before reading
    /// <see cref="ContractPolicy"/>, because 0 is always below <c>DeployFloor</c> (Insubordinate, +0)
    /// — same contribution, no tuning-hub read, so a host that never configured contracts still
    /// resolves star-only actors.</summary>
    public static ChannelBonus? Loyalty(int loyalty, int level)
    {
        if (loyalty <= 0) return null;
        var rank = ContractPolicy.RankFor(loyalty);
        var milli = ContractPolicy.RankBonusMilli(rank);
        if (milli <= 0) return null;
        // Floored at the rank step (Sworn 1 / Trusted 2 / Devoted 3) exactly like stars. Unchanged
        // from WebMatchService.LoyaltyChannelMods.
        var floor = (long)rank - 1;
        var power = Math.Max(floor, BattleRuleset.BaseAtk(level) * milli / 1000);
        var defense = Math.Max(floor, BattleRuleset.BaseDefense(level) * milli / 1000);
        return new ChannelBonus(power, defense);
    }
}
