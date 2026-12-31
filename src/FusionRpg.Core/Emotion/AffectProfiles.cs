using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Emotion;

public sealed record PersonProfile(
    IReadOnlyDictionary<string, double> Goals,
    string Temperament,
    string Source);

/// <summary>
/// Per-person goal and temperament profiles (snapshot <c>goals.ts</c>). Rules use
/// whole-term matching over Unicode letters with optional Vietnamese and English
/// keywords; deterministic FNV-1a name hash when neither role nor description match.
/// </summary>
public static class AffectProfiles
{
    static readonly IReadOnlyDictionary<string, double> DefaultGoals =
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["food"] = 0.6, ["safety"] = 0.6, ["wealth"] = 0.6, ["order"] = 0.5,
        };

    public static readonly IReadOnlyDictionary<string, double> PlayerGoals = DefaultGoals;

    static readonly IReadOnlyList<(Regex Match, IReadOnlyDictionary<string, double> Goals)> RoleRules = new[]
    {
        (Terms("innkeepers?|homeowners?|chủ quán trọ|chủ nhà trọ"), Goals(("home", 1), ("wealth", 0.8), ("order", 0.5))),
        (Terms("(?:body|life)?guards?|soldiers?|watch(?:man|men)?|sentinels?|lính|vệ binh|canh"), Goals(("safety", 1), ("order", 0.8), ("injury", 0.6))),
        (Terms("merchants?|traders?|shop(?:keepers?)?|peddlers?|buôn(?! lậu)|thương|chủ sạp"), Goals(("wealth", 1), ("trade", 0.8), ("order", 0.5))),
        (Terms("farm(?:ers?|ing)?|peasants?|nông|ruộng|tá điền"), Goals(("food", 1), ("wealth", 0.6), ("weather", 0.6))),
        (Terms("fisher(?:s|man|men)?|fishing|sailors?|boat(?:s|man|men)?|chài|thuyền|ngư|lái đò"), Goals(("food", 0.9), ("wealth", 0.6), ("travel", 0.5))),
        (Terms("(?:black|silver|gold)?smiths?|forge|rèn|thợ rèn"), Goals(("craft", 0.9), ("wealth", 0.8), ("food", 0.5))),
        (Terms("healers?|doctors?|priests?|monks?|thầy thuốc|lang y|sư|tu sĩ"), Goals(("health", 1), ("food", 0.5), ("order", 0.5))),
        (Terms("weav(?:e|ers?|ing)|tailors?|dệt|may"), Goals(("wealth", 0.7), ("food", 0.6), ("craft", 0.6))),
        (Terms("thief|thieves|smugglers?|trộm|buôn lậu"), Goals(("wealth", 0.9), ("safety", 0.8), ("order", 0.3))),
        (Terms("noble(?:s|man|men|woman|women)?|lords?|lady|ladies|quý tộc|quan"), Goals(("order", 1), ("wealth", 0.8), ("pride", 1))),
        (Terms("beggars?|vagrants?|ăn xin|cơ nhỡ"), Goals(("food", 1), ("safety", 0.8), ("wealth", 0.4))),
        (Terms("hunters?|rangers?|thợ săn"), Goals(("food", 0.8), ("safety", 0.7), ("travel", 0.7))),
        (Terms("haulers?|porters?|caravans?|phu|khuân vác"), Goals(("travel", 0.9), ("wealth", 0.7), ("safety", 0.6))),
    };

    static readonly IReadOnlyList<(Regex Match, string Temperament)> TemperRules = new[]
    {
        (Terms("calm|stoic|even|điềm|bình thản"), "calm"),
        (Terms("nervous|anxious|jittery|lo lắng|hay run"), "nervous"),
        (Terms("cheerful|sunny|merry|vui vẻ|hớn hở"), "cheerful"),
        (Terms("grim|dour|bitter|u ám|cay đắng"), "grim"),
        (Terms("proud|haughty|kiêu|ngạo"), "proud"),
        (Terms("warm|kind|gentle|ấm áp|dịu dàng"), "warm"),
        (Terms("weary|tired|exhausted|mệt mỏi|rệu rã"), "weary"),
        (Terms("guarded|wary|reserved|dè|kín đáo"), "guarded"),
    };

    /// <summary>Whole-term Unicode match; JS <c>u</c> + <c>i</c> flags map to culture-invariant ignore-case.</summary>
    static Regex Terms(string source) =>
        new($@"(?:^|[^\p{{L}}\p{{M}}])(?:{source})(?![\p{{L}}\p{{M}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static IReadOnlyDictionary<string, double> Goals(params (string Key, double Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    static string Words(string? value) =>
        value is null ? "" : Regex.Replace(value.Normalize(NormalizationForm.FormC).Trim(), @"\s+", " ");

    static IReadOnlyDictionary<string, double>? GoalsFromText(string text)
    {
        foreach (var rule in RoleRules)
            if (rule.Match.IsMatch(text)) return rule.Goals;
        return null;
    }

    static string? TemperamentFromText(string text)
    {
        foreach (var rule in TemperRules)
            if (rule.Match.IsMatch(text)) return rule.Temperament;
        return null;
    }

    /// <summary>Stable FNV-1a hash over UTF-16 code units (JS <c>charCodeAt</c> + <c>Math.imul</c> + <c>&gt;&gt;&gt; 0</c>).</summary>
    public static uint HashOf(string value)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char ch in value)
            {
                hash ^= ch;
                hash *= 16777619;
            }
            return hash;
        }
    }

    public static PersonProfile ProfileFor(string name, string? role = null, string? description = null)
    {
        var normRole = Words(role);
        var normDescription = Words(description);
        var bareName = name ?? "";

        var roleGoals = normRole.Length > 0 ? GoalsFromText(normRole) : null;
        var textGoals = roleGoals ?? (normDescription.Length > 0 ? GoalsFromText(normDescription) : null);
        var temperament =
            (normRole.Length > 0 ? TemperamentFromText(normRole) : null)
            ?? (normDescription.Length > 0 ? TemperamentFromText(normDescription) : null)
            ?? AffectTaxonomy.TemperamentNames[(int)(HashOf(bareName) % (uint)AffectTaxonomy.TemperamentNames.Count)];

        return new PersonProfile(
            textGoals ?? DefaultGoals,
            temperament,
            roleGoals is not null ? "role" : textGoals is not null ? "description" : "hash");
    }
}
