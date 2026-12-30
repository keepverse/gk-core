using FusionRpg.Core.Characters;

namespace FusionRpg.Core.Aura;

/// <summary>Q1/Q2 + AE-2B.4: aura magnitude reads absolute attribute scores + authored level/rung and
/// scaling data — no aptitude share and no P(Theta) multiplier. Formula:
/// <c>round(kMilli(rung) * attributeScore * scaling.perScoreMilli / 1_000_000)</c>.
/// The rung table comes from AuraContentCatalog.RungByLevel (authored data); k(rung) comes from
/// AuraTuning (aura.v1.json); perScoreMilli and the attribute id are authored per aura.</summary>
public static class AuraMagnitude
{
    const long Denominator = 1_000_000L;

    public static long Compute(int rung, int attributeScore, AuraScaling scaling, AuraTuning auraTuning)
    {
        ArgumentNullException.ThrowIfNull(scaling);
        if (auraTuning is null) throw new ArgumentNullException(nameof(auraTuning));
        if (attributeScore < 0)
            throw new ArgumentOutOfRangeException(nameof(attributeScore), attributeScore, "attribute score must be >= 0");
        if (scaling.PerScoreMilli <= 0)
            throw new ArgumentOutOfRangeException(nameof(scaling), scaling.PerScoreMilli, "perScoreMilli must be positive");
        var kMilli = auraTuning.KMilliFor(rung);
        var raw = checked((long)kMilli * attributeScore * scaling.PerScoreMilli);
        return (raw + Denominator / 2) / Denominator;
    }

    /// <summary>Even split of an aura's total across its declared grant channels, remainder to the
    /// earliest channels so the sum conserves the total exactly (B3 delivery).</summary>
    public static long ChannelValue(
        int channelIndex, int channelCount, int rung, int attributeScore,
        AuraScaling scaling, AuraTuning auraTuning)
    {
        if (channelCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(channelCount), channelCount, "an aura's channel count must be positive");
        if (channelIndex < 0 || channelIndex >= channelCount)
            throw new ArgumentOutOfRangeException(nameof(channelIndex), channelIndex,
                $"channelIndex must be in [0, {channelCount})");

        var total = Compute(rung, attributeScore, scaling, auraTuning);
        var baseShare = total / channelCount;
        var remainder = total % channelCount;
        return channelIndex < remainder ? baseShare + 1 : baseShare;
    }

    /// <summary>Convenience for a resolved authored aura row against one actor's absolute attributes
    /// and hero level (level -> authored rung table). No share/P(Theta).</summary>
    public static long ComputeForAura(
        AuraContentRow row, int level, CharacterAttributeState attributes, AuraTuning auraTuning)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(attributes);
        var rung = AuraContentCatalog.RungForLevel(level);
        return Compute(rung, attributes.Score(row.Scaling.AttributeId), row.Scaling, auraTuning);
    }

    /// <summary>One channel's even share of <see cref="ComputeForAura"/>.</summary>
    public static long ChannelValueForAura(
        AuraContentRow row, int channelIndex, int level, CharacterAttributeState attributes, AuraTuning auraTuning)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(attributes);
        var count = row.GrantChannels.Count;
        var rung = AuraContentCatalog.RungForLevel(level);
        return ChannelValue(channelIndex, count, rung,
            attributes.Score(row.Scaling.AttributeId), row.Scaling, auraTuning);
    }
}
