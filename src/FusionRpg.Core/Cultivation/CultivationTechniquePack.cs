using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Cultivation;

public sealed record TechniqueTrend(
    string Id,
    string ChannelId,
    IReadOnlyDictionary<string, double> Bias,
    TechniqueEffectDef BonusEffect);

public sealed record TechniqueSchool(string Id, string LabelKey);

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
