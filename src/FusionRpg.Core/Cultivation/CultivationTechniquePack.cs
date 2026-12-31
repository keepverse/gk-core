using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Cultivation;

public sealed record TechniqueTrend(
    string Id,
    string ChannelId,
    IReadOnlyDictionary<string, double> Bias,
    TechniqueEffectDef BonusEffect);

public sealed record TechniqueSchool(string Id, string LabelKey);

/// <summary>Authored technique base row (blueprint `TechniqueBase`); trends scale these into the catalog.</summary>
public sealed record TechniqueBase(
    string Slug,
    string LabelKey,
    int MinRealmOrder,
    IReadOnlyList<TechniqueEffectDef> Effects,
    IReadOnlyList<TechniqueRequirement>? Requirements = null,
    string? Family = null,
    double? SwitchCostPct = null,
    double? BankLossPct = null,
    IReadOnlyList<TechniqueEffectDef>? Drawbacks = null,
    string? Element = null,
    double? LearnCostLabour = null,
    string? Category = null,
    string? Slot = null,
    string? EnhancesRef = null);

/// <summary>
/// Generated technique fixture loader (blueprint `data/techniques.ts`,
/// extracted verbatim from the compiled computation: 44 bases × 5 trends =
/// 220 templates, 17 affixes, 2 families, 5 trends, 3 schools). Embedded
/// resource; do not hand-edit.
/// </summary>
public static class CultivationTechniquePack
{
    const string ResourceName = "FusionRpg.Core.Cultivation.Data.techniques.json";
    static readonly Lazy<JsonObject> Root = new(LoadRoot);

    public static IReadOnlyList<TechniqueDef> Techniques() => ParseTechniques(Root.Value);

    public static IReadOnlyList<TechniqueAffixDef> Affixes() => ParseAffixes(Root.Value);

    public static IReadOnlyList<TechniqueFamilyDef> Families() => ParseFamilies(Root.Value);

    public static IReadOnlyList<TechniqueTrend> Trends() => ParseTrends(Root.Value);

    public static IReadOnlyList<TechniqueSchool> Schools() => ParseSchools(Root.Value);

    public static IReadOnlyList<TechniqueBase> Bases() => ParseBases(Root.Value);

    static IReadOnlyList<TechniqueBase> ParseBases(JsonObject root)
    {
        var result = new List<TechniqueBase>();
        if (root["bases"] is not JsonArray bases) return result;
        foreach (var node in bases)
        {
            var b = node!.AsObject();
            result.Add(new TechniqueBase(
                Str(b, "slug"),
                Str(b, "labelKey"),
                (int)Num(b["minRealmOrder"]),
                Effects(b["effects"]),
                b["requirements"] is JsonArray reqs ? reqs.Select(r => Requirement(r!.AsObject())).ToArray() : null,
                StrOrNull(b, "family"),
                OptNum(b, "switchCostPct"),
                OptNum(b, "bankLossPct"),
                b["drawbacks"] is JsonArray draw ? Effects(draw) : null,
                StrOrNull(b, "element"),
                OptNum(b, "learnCostLabour"),
                StrOrNull(b, "category"),
                StrOrNull(b, "slot"),
                StrOrNull(b, "enhancesRef")));
        }
        return result;
    }

    /// <summary>
    /// Rebuild the 220-template qi catalog from the fixture's authored units
    /// (blueprint `generateQiTechniques`): base × trend with scaled effects and
    /// the appended trend signature effect. Parity-tested against the embedded
    /// catalog so a hand-edited template is detectable.
    /// </summary>
    public static IReadOnlyList<TechniqueDef> GenerateQiTechniques(
        IReadOnlyList<TechniqueBase>? bases = null, IReadOnlyList<TechniqueTrend>? trends = null)
    {
        bases ??= Bases();
        trends ??= Trends();
        var result = new List<TechniqueDef>();
        foreach (var b in bases)
        {
            foreach (var trend in trends)
            {
                var effects = ComposeEffects(b, trend);
                var requirements = new List<TechniqueRequirement>(b.Requirements ?? Array.Empty<TechniqueRequirement>())
                {
                    new("affinityMin", ChannelId: trend.ChannelId, Min: 1),
                };
                result.Add(new TechniqueDef(
                    $"technique.qi.{b.Slug}_{trend.Id}",
                    "cultivation.qi",
                    b.LabelKey,
                    b.Category ?? "internal",
                    b.MinRealmOrder,
                    effects,
                    Slot: b.Slot ?? "internal",
                    Requirements: requirements,
                    TrendId: trend.Id,
                    TrendChannelId: trend.ChannelId,
                    Family: b.Family,
                    SwitchCostPct: b.SwitchCostPct,
                    BankLossPct: b.BankLossPct,
                    Drawbacks: (b.Drawbacks ?? Array.Empty<TechniqueEffectDef>()).Select(e => e with { }).ToArray(),
                    LearnCostLabour: b.LearnCostLabour,
                    Element: b.Element,
                    EnhancesRef: b.EnhancesRef));
            }
        }
        return result;
    }

    static double Round4(double value) => CultivationMath.JsRound(value * 10000) / 10000;

    static TechniqueEffectDef ScaleEffect(TechniqueEffectDef effect, double scale)
    {
        if (TechniqueValues.IsDiscountEffect(effect.Key))
        {
            var max = Round4(Math.Min(1, effect.Max * scale));
            var min = Round4(Math.Max(0.5, effect.Min * scale));
            if (min >= max) min = Round4(Math.Max(0.5, max - 0.05));
            return new TechniqueEffectDef(effect.Key, min, max);
        }
        var boostMin = Round4(Math.Max(1, effect.Min * scale));
        var boostMax = Round4(Math.Max(boostMin + 0.01, effect.Max * scale));
        return new TechniqueEffectDef(effect.Key, boostMin, boostMax);
    }

    static IReadOnlyList<TechniqueEffectDef> ComposeEffects(TechniqueBase b, TechniqueTrend trend)
    {
        var effects = b.Effects.Select(e => ScaleEffect(e, trend.Bias.GetValueOrDefault(e.Key, 1))).ToList();
        var occupied = new HashSet<string>(effects.Select(e => e.Key), StringComparer.Ordinal);
        foreach (var drawback in b.Drawbacks ?? Array.Empty<TechniqueEffectDef>()) occupied.Add(drawback.Key);
        if (!occupied.Contains(trend.BonusEffect.Key)) effects.Add(trend.BonusEffect with { });
        return effects;
    }

    public static string NamesCacheJson() => ReadResource("FusionRpg.Core.Cultivation.Data.technique-names-cache.json");

    static JsonObject LoadRoot()
    {
        var text = ReadResource(ResourceName);
        return JsonNode.Parse(text)!.AsObject();
    }

    static string ReadResource(string resourceName)
    {
        var assembly = typeof(CultivationTechniquePack).Assembly;
        var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            var name = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(resourceName.Split('.').Last(), StringComparison.Ordinal));
            if (name is not null) stream = assembly.GetManifestResourceStream(name);
        }
        if (stream is null) throw new InvalidOperationException($"Missing embedded resource {resourceName}");
        using (stream)
        using (var reader = new StreamReader(stream))
        {
            return reader.ReadToEnd();
        }
    }

    static IReadOnlyList<TechniqueDef> ParseTechniques(JsonObject root)
    {
        var result = new List<TechniqueDef>();
        foreach (var node in root["techniques"]!.AsArray())
        {
            var t = node!.AsObject();
            result.Add(new TechniqueDef(
                Str(t, "id"),
                Str(t, "trackId"),
                Str(t, "labelKey"),
                Str(t, "category"),
                (int)Num(t["minRealmOrder"]),
                Effects(t["effects"]),
                StrOrNull(t, "slot"),
                t["requirements"] is JsonArray reqs ? reqs.Select(r => Requirement(r!.AsObject())).ToArray() : null,
                StrOrNull(t, "trendId"),
                StrOrNull(t, "trendChannelId"),
                StrOrNull(t, "family"),
                OptNum(t, "switchCostPct"),
                OptNum(t, "bankLossPct"),
                t["drawbacks"] is JsonArray draw ? Effects(draw) : null,
                OptNum(t, "learnCostLabour"),
                StrOrNull(t, "element"),
                StrOrNull(t, "enhancesRef")));
        }
        return result;
    }

    static IReadOnlyList<TechniqueAffixDef> ParseAffixes(JsonObject root)
    {
        var result = new List<TechniqueAffixDef>();
        foreach (var node in root["affixes"]!.AsArray())
        {
            var a = node!.AsObject();
            var tiers = new List<TechniqueAffixTier>();
            foreach (var tierNode in a["tiers"]!.AsArray())
            {
                var tier = tierNode!.AsObject();
                var effect = tier["effect"]!.AsObject();
                tiers.Add(new TechniqueAffixTier((int)Num(tier["minRealmOrder"]),
                    new TechniqueEffectDef(Str(effect, "key"), Num(effect["min"]), Num(effect["max"]))));
            }
            result.Add(new TechniqueAffixDef(
                Str(a, "id"),
                Str(a, "labelKey"),
                Str(a, "slot"),
                a["categories"] is JsonArray cats ? cats.Select(c => c!.GetValue<string>()).ToArray() : null,
                StrOrNull(a, "element"),
                StrOrNull(a, "family"),
                a["minRealmOrder"] is null ? null : (int?)Num(a["minRealmOrder"]),
                tiers));
        }
        return result;
    }

    static IReadOnlyList<TechniqueFamilyDef> ParseFamilies(JsonObject root)
    {
        var result = new List<TechniqueFamilyDef>();
        foreach (var node in root["families"]!.AsArray())
        {
            var f = node!.AsObject();
            result.Add(new TechniqueFamilyDef(
                Str(f, "id"),
                Str(f, "labelKey"),
                f["blocksFamilies"] is JsonArray blocks ? blocks.Select(b => b!.GetValue<string>()).ToArray() : Array.Empty<string>()));
        }
        return result;
    }

    static IReadOnlyList<TechniqueTrend> ParseTrends(JsonObject root)
    {
        var result = new List<TechniqueTrend>();
        foreach (var node in root["trends"]!.AsArray())
        {
            var t = node!.AsObject();
            var bias = new Dictionary<string, double>(StringComparer.Ordinal);
            if (t["bias"] is JsonObject biasObj)
            {
                foreach (var (key, value) in biasObj) bias[key] = Num(value);
            }
            var bonus = t["bonusEffect"]!.AsObject();
            result.Add(new TechniqueTrend(
                Str(t, "id"),
                Str(t, "channelId"),
                bias,
                new TechniqueEffectDef(Str(bonus, "key"), Num(bonus["min"]), Num(bonus["max"]))));
        }
        return result;
    }

    static IReadOnlyList<TechniqueSchool> ParseSchools(JsonObject root)
    {
        var result = new List<TechniqueSchool>();
        if (root["schools"] is not JsonArray schools) return result;
        foreach (var node in schools)
        {
            var s = node!.AsObject();
            result.Add(new TechniqueSchool(Str(s, "id"), Str(s, "labelKey")));
        }
        return result;
    }

    static IReadOnlyList<TechniqueEffectDef> Effects(JsonNode? node)
    {
        if (node is not JsonArray array) return Array.Empty<TechniqueEffectDef>();
        var result = new List<TechniqueEffectDef>();
        foreach (var item in array)
        {
            var e = item!.AsObject();
            result.Add(new TechniqueEffectDef(Str(e, "key"), Num(e["min"]), Num(e["max"])));
        }
        return result;
    }

    static TechniqueRequirement Requirement(JsonObject r) => new(
        Str(r, "kind"),
        StrOrNull(r, "channelId"),
        OptNum(r, "min"),
        StrOrNull(r, "tag"),
        StrOrNull(r, "element"),
        StrOrNull(r, "itemId"),
        StrOrNull(r, "terrainTag"),
        StrOrNull(r, "band"),
        StrOrNull(r, "siteTag"));

    static string Str(JsonObject obj, string field) =>
        obj[field]?.GetValue<string>() ?? throw new InvalidOperationException($"technique fixture missing {field}");

    static string? StrOrNull(JsonObject obj, string field) =>
        obj[field] is JsonNode node && node is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    static double? OptNum(JsonObject obj, string field) =>
        obj[field] is null ? null : Num(obj[field]);

    static double Num(JsonNode? node) =>
        double.Parse(node?.ToJsonString() ?? throw new InvalidOperationException("technique fixture missing number"),
            NumberStyles.Float, CultureInfo.InvariantCulture);
}
