namespace Keepverse.Band;

/// <summary>An amount of worth: the hidden number everything is priced by. The player never sees it and never pays with it. No page can
/// carry one, for the compiler refuses it in anything that leaves this project; and it does not tell what it is, only how it stands
/// to another.</summary>
internal readonly record struct Amount : IComparable<Amount>
{
    const int Whole = 1000;
    readonly long _thousandths;
    Amount(long thousandths) => _thousandths = thousandths;

    public static Amount Of(long worth) => new(worth * Whole);

    public static Amount operator +(Amount a, Amount b) => new(a._thousandths + b._thousandths);
    public static Amount operator -(Amount a, Amount b) => new(a._thousandths - b._thousandths);
    public static Amount operator *(Amount a, int times) => new(a._thousandths * times);
    public static bool operator <(Amount a, Amount b) => a._thousandths < b._thousandths;
    public static bool operator >(Amount a, Amount b) => a._thousandths > b._thousandths;
    public static bool operator <=(Amount a, Amount b) => a._thousandths <= b._thousandths;
    public static bool operator >=(Amount a, Amount b) => a._thousandths >= b._thousandths;
    public int CompareTo(Amount other) => _thousandths.CompareTo(other._thousandths);
    public override string ToString() => "an amount of worth";

    public Amount Percent(long percent) => new(_thousandths * percent / 100);
    public Amount PerMille(long share) => new(_thousandths * share / Whole);

    /// <summary>How many times <paramref name="other"/> it is.</summary>
    public decimal Against(Amount other) => _thousandths / (decimal)Math.Max(1, other._thousandths);

    /// <summary>How many percent of <paramref name="most"/> it is, and not nothing when it is something.</summary>
    public int Share(Amount most) => _thousandths <= 0 ? 0 : (int)Math.Clamp(Against(most) * 100, 1, 100);
}

internal static class Amounts
{
    public static Amount Min(Amount a, Amount b) => a < b ? a : b;
    public static Amount Max(Amount a, Amount b) => a > b ? a : b;

    public static Amount Sum<T>(this IEnumerable<T> all, Func<T, Amount> of) => all.Aggregate(default(Amount), (sum, x) => sum + of(x));
}
