namespace FusionRpg.Core.Cultivation;

/// <summary>Power ruler (blueprint `ruler.ts`) — prices channels, never grows them.</summary>
public static class CultivationRuler
{
    public static double StepPower(TrackDef def)
    {
        var total = 0.0;
        foreach (var channel in def.Channels)
            total += def.Magnitudes.GetValueOrDefault(channel.Name) * channel.PowerPoint;
        return total;
    }

    public static double CombinedPower(IReadOnlyList<double> powers)
    {
        var total = 0.0;
        foreach (var power in powers) total += power;
        return total;
    }

    public static double TrackPower(CultivationProgress progress, TrackDef def, StageDef stage)
    {
        var total = 0.0;
        foreach (var channel in def.Channels)
            total += progress.ChannelTotal(channel.Name, stage) * channel.PowerPoint;
        return total;
    }

    public static double FactorFromPower(double power, double k)
    {
        if (!double.IsFinite(power) || power < 0) return 1;
        return 1 + Math.Log10(1 + power / k);
    }

    public static double ClampRatio(double ratio, double min, double max) =>
        Math.Min(max, Math.Max(min, ratio));
}

public sealed record ScaleHpDeltaInput(
    double RawAmount,
    double SourceFactor,
    double TargetFactor,
    double? ClampMin = null,
    double? ClampMax = null);

/// <summary>
/// Combat seam (blueprint `bridge.ts`, ADR-0012/0013): scale a frozen HP
/// delta by source/target power-factor ratio, clamp, round once. Pure numbers;
/// knows no PF2e types.
/// </summary>
public static class CultivationBridge
{
    public const double DefaultClampMin = 1.0 / 16.0;
    public const double DefaultClampMax = 16.0;

    public static double ScaleHpDelta(ScaleHpDeltaInput input)
    {
        var rawAmount = input.RawAmount;
        var sourceFactor = input.SourceFactor;
        var targetFactor = input.TargetFactor;
        if (!double.IsFinite(rawAmount) || !double.IsFinite(sourceFactor) || !double.IsFinite(targetFactor))
            throw new ArgumentException("scaleHpDelta: non-finite input");
        if (targetFactor <= 0) throw new ArgumentException("scaleHpDelta: targetFactor must be positive");
        var ratio = CultivationRuler.ClampRatio(
            sourceFactor / targetFactor,
            input.ClampMin ?? DefaultClampMin,
            input.ClampMax ?? DefaultClampMax);
        var sign = rawAmount < 0 ? -1 : 1;
        return sign * CultivationMath.JsRound(Math.Abs(rawAmount) * ratio);
    }
}
