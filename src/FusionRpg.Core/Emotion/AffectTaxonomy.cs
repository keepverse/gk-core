namespace FusionRpg.Core.Emotion;

/// <summary>27 closed emotion kinds, PAD table and temperaments (focus snapshot <c>taxonomy.ts</c>).</summary>
public sealed record EmotionSpec(double PadP, double PadA, double PadD, double Baseline, long HalfLife, string Object);

public sealed record TemperamentSpec(double PadP, double PadA, double PadD, double K);

public static class AffectTaxonomy
{
    /// <summary>Declaration order equals blueprint <c>EMOTIONS</c> key order.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, EmotionSpec>> Emotions = new[]
    {
        Pair("joy", 0.4, 0.2, 0.1, 0.9, 4, "event"),
        Pair("gratification", 0.6, 0.5, 0.4, 0.8, 5, "person"),
        Pair("pride", 0.4, 0.3, 0.3, 0.8, 8, "self"),
        Pair("relief", 0.2, -0.3, 0.4, 0.85, 4, "event"),
        Pair("satisfaction", 0.3, -0.2, 0.4, 0.7, 6, "event"),
        Pair("hope", 0.2, 0.2, -0.1, 0.75, 6, "event"),
        Pair("gloating", 0.3, -0.3, -0.1, 0.5, 4, "person"),
        Pair("happyFor", 0.4, 0.2, 0.2, 0.6, 5, "person"),
        Pair("admiration", 0.5, 0.3, -0.2, 0.6, 6, "person"),
        Pair("liking", 0.4, 0.16, -0.24, 0.7, 40, "person"),
        Pair("love", 0.3, 0.1, 0.2, 0.85, 80, "person"),
        Pair("longing", -0.2, 0.35, -0.2, 0.8, 20, "person"),
        Pair("distress", -0.4, 0.1, -0.5, 0.9, 6, "event"),
        Pair("disappointment", -0.3, 0.1, -0.4, 0.8, 6, "event"),
        Pair("fearsConfirmed", -0.5, -0.3, -0.7, 0.85, 8, "event"),
        Pair("fear", -0.64, 0.6, -0.43, 0.9, 4, "event"),
        Pair("worry", -0.4, 0.35, -0.3, 0.85, 8, "event"),
        Pair("anger", -0.51, 0.59, 0.25, 0.9, 6, "person"),
        Pair("hate", -0.6, 0.6, 0.3, 0.8, 20, "person"),
        Pair("disliking", -0.4, 0.2, 0.1, 0.6, 14, "person"),
        Pair("reproach", -0.3, -0.1, 0.4, 0.7, 10, "person"),
        Pair("resentment", -0.2, -0.3, -0.2, 0.8, 24, "person"),
        Pair("jealousy", -0.45, 0.55, -0.15, 0.8, 18, "person"),
        Pair("shame", -0.4, 0.25, -0.6, 0.8, 12, "self"),
        Pair("remorse", -0.3, -0.05, -0.35, 0.85, 24, "self"),
        Pair("pity", -0.4, -0.1, 0.1, 0.6, 5, "person"),
        Pair("gratitude", 0.4, 0.2, -0.3, 0.85, 8, "person"),
    };

    public static readonly IReadOnlyDictionary<string, EmotionSpec> EmotionMap =
        Emotions.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

    public static readonly IReadOnlyDictionary<string, TemperamentSpec> TemperamentMap =
        new Dictionary<string, TemperamentSpec>(StringComparer.Ordinal)
        {
            ["guarded"] = new(-0.1, -0.05, 0.05, 0.9),
            ["cheerful"] = new(0.25, 0.15, 0.05, 1.0),
            ["calm"] = new(0.05, -0.2, 0.1, 0.75),
            ["grim"] = new(-0.25, -0.05, -0.05, 1.0),
            ["nervous"] = new(-0.1, 0.25, -0.15, 1.25),
            ["proud"] = new(0.1, 0.1, 0.3, 1.0),
            ["warm"] = new(0.2, -0.1, -0.05, 1.05),
            ["weary"] = new(-0.15, -0.3, -0.05, 0.7),
        };

    public const string DefaultTemperament = "guarded";

    /// <summary>Temperament names in table order (used by name hashing in <c>profileFor</c>).</summary>
    public static readonly IReadOnlyList<string> TemperamentNames = new[]
    {
        "guarded", "cheerful", "calm", "grim", "nervous", "proud", "warm", "weary",
    };

    public static EmotionSpec Spec(string kind) =>
        EmotionMap.TryGetValue(kind, out var spec)
            ? spec
            : throw new ArgumentException($"Unknown emotion kind: {kind}", nameof(kind));

    private static KeyValuePair<string, EmotionSpec> Pair(string kind, double p, double a, double d, double baseline, long halfLife, string obj) =>
        new(kind, new EmotionSpec(p, a, d, baseline, halfLife, obj));
}
