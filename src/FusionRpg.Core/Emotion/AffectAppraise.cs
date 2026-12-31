using System.Text.RegularExpressions;

namespace FusionRpg.Core.Emotion;

/// <summary>
/// Structured parts of snapshot <c>appraise.ts</c>: kind repair against the closed
/// 27-kind taxonomy + alias table, and cause reference validation.
///
/// D11: prose tag parsing (<c>parseAppraisalTags</c>, TAG_PATTERN / ATTRIBUTE_PATTERN
/// over model reply text) is NOT ported; the structured gateway produces candidate
/// selections and calls <c>CreateEvent</c> directly.
/// </summary>
public static class AffectAppraise
{
    public static readonly IReadOnlyDictionary<string, string> KindAliases =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["anxious"] = "worry",
            ["hostility"] = "anger",
            ["hostile"] = "anger",
            ["angry"] = "anger",
            ["exuberant"] = "joy",
            ["happy"] = "joy",
            ["glad"] = "joy",
            ["delighted"] = "joy",
            ["relaxed"] = "relief",
            ["calm"] = "relief",
            ["relieved"] = "relief",
            ["disdainful"] = "disliking",
            ["disgusted"] = "disliking",
            ["contempt"] = "disliking",
            ["bored"] = "distress",
            ["docile"] = "liking",
            ["dependent"] = "longing",
            ["scared"] = "fear",
            ["afraid"] = "fear",
            ["terrified"] = "fear",
            ["sad"] = "distress",
            ["unhappy"] = "distress",
            ["miserable"] = "distress",
            ["grateful"] = "gratitude",
            ["thankful"] = "gratitude",
            ["ashamed"] = "shame",
            ["guilty"] = "remorse",
            ["regretful"] = "remorse",
            ["jealous"] = "jealousy",
            ["envious"] = "jealousy",
            ["hopeful"] = "hope",
            ["worried"] = "worry",
            ["lonely"] = "longing",
            ["proud"] = "pride",
            ["loving"] = "love",
            ["fond"] = "liking",
        };

    static readonly Regex RefPattern = new(@"^(msg|ev|deed|obligation|press):[A-Za-z0-9_:.-]+$", RegexOptions.CultureInvariant);

    /// <summary>Map a model word to the nearest kind, only when allowed by the turn's candidates.</summary>
    public static string? RepairKind(string raw, IReadOnlyCollection<string>? candidates = null)
    {
        var key = raw.ToLowerInvariant();
        var direct = AffectTaxonomy.EmotionMap.ContainsKey(key) ? key : null;
        if (direct is not null && (candidates is null || candidates.Contains(direct))) return direct;
        if (KindAliases.TryGetValue(key, out var alias) && (candidates is null || candidates.Contains(alias))) return alias;
        return direct;
    }

    /// <summary>Cause is a reference only: a valid prefixed ref is kept, anything else defaults to <c>msg:{turn}</c>.</summary>
    public static string CauseRefOf(string? raw, long turn)
    {
        if (raw is not null)
        {
            var trimmed = raw.Trim();
            if (RefPattern.IsMatch(trimmed)) return trimmed;
        }
        return $"msg:{turn}";
    }
}
