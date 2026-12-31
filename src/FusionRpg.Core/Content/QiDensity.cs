using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>Qi density preset (blueprint `QiDensityPreset`); numbers live here only.</summary>
public sealed record QiDensityPreset(string Id, string LabelKey, double YieldMultiplier, double Capacity, double RefillPerWeek);

/// <summary>Tile qi level result (blueprint `TileQiLevel`).</summary>
public sealed record TileQiLevel(string Level, double YieldMultiplier);

/// <summary>
/// Qi density catalogue + prose→preset mapping (blueprint `qi-density.ts`).
/// This catalogue is the single source for the preset table the W3 qi.zone
/// provider consumes.
/// </summary>
public static class QiDensity
{
    public static readonly IReadOnlyDictionary<string, QiDensityPreset> Presets =
        new Dictionary<string, QiDensityPreset>(StringComparer.Ordinal)
        {
            ["barren"] = new("barren", "qi.density.barren", 0.2, 20, 10),
            ["thin"] = new("thin", "qi.density.thin", 0.5, 60, 30),
            ["ordinary"] = new("ordinary", "qi.density.ordinary", 1, 120, 60),
            ["rich"] = new("rich", "qi.density.rich", 1.8, 240, 120),
            ["blessed"] = new("blessed", "qi.density.blessed", 3, 480, 240),
        };

    /// <summary>Terrain tag modifiers (blueprint `QI_TERRAIN_MODIFIERS`).</summary>
    public static readonly IReadOnlyDictionary<string, double> TerrainModifiers =
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["spirit_vein"] = 1.5,
            ["ley_line"] = 1.4,
            ["mountain"] = 1.1,
            ["forest"] = 1.1,
            ["water"] = 1.05,
            ["swamp"] = 0.8,
            ["city"] = 0.7,
            ["desert"] = 0.6,
            ["volcanic"] = 0.9,
        };

    public static ReadResult<QiDensityPreset> QiPresetById(string id)
    {
        if (!Presets.TryGetValue(id, out var preset))
        {
            var available = new System.Text.Json.Nodes.JsonArray();
            foreach (var key in Presets.Keys) available.Add(key);
            return ReadResult<QiDensityPreset>.Refused(new Refusal(
                "unknown_qi_preset",
                $"Unknown qi density preset \"{id}\".",
                new Dictionary<string, System.Text.Json.Nodes.JsonNode?> { ["available"] = available }));
        }
        return ReadResult<QiDensityPreset>.Success(preset);
    }

    static readonly (string PresetId, string[] Phrases)[] PhraseGroups = new[]
    {
        ("blessed", new[] { "dày đặc nhất", "đậm đặc nhất", "ngập tràn", "đất lành hiếm có", "ưu đãi thiên nhiên", "cực thịnh", "dồi dào nhất" }),
        ("rich", new[] { "dày đặc", "đậm đặc", "dồi dào", "trù phú", "sung túc", "rất nhiều linh khí" }),
        ("barren", new[] { "khô cằn", "cằn cỗi", "hầu như không", "không một chút linh khí", "hoang vu", "chết chóc" }),
        ("thin", new[] { "mỏng manh", "ít ỏi", "thưa thớt", "yếu ớt", "rất ít", "hơi ít", "mỏng" }),
        ("ordinary", new[] { "bình thường", "vừa phải", "ổn định", "ôn hòa", "không quá" }),
    };

    public static string NormalizeQiDescription(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text.Trim().ToLowerInvariant(), @"\s+", " ");

    /// <summary>Plain-language description → preset; unknown prose defaults to ordinary (soft intent).</summary>
    public static ReadResult<QiDensityPreset> ResolveQiDensityPreset(string? description)
    {
        var text = NormalizeQiDescription(string.IsNullOrWhiteSpace(description) ? "" : description);
        foreach (var (presetId, phrases) in PhraseGroups)
        {
            if (phrases.Any(text.Contains)) return ReadResult<QiDensityPreset>.Success(Presets[presetId]);
        }
        return ReadResult<QiDensityPreset>.Success(Presets["ordinary"]);
    }

    public static ReadResult<TileQiLevel> TileQiLevelFor(string presetId, IReadOnlyList<string>? terrainTags = null)
    {
        var presetResult = QiPresetById(presetId);
        if (!presetResult.Ok) return ReadResult<TileQiLevel>.Refused(presetResult.Refusal!);
        var multiplier = presetResult.Value!.YieldMultiplier;
        if (terrainTags is not null)
        {
            foreach (var tag in terrainTags)
                multiplier *= TerrainModifiers.GetValueOrDefault(tag.Trim().ToLowerInvariant(), 1);
        }
        return ReadResult<TileQiLevel>.Success(new TileQiLevel(LevelForMultiplier(multiplier), multiplier));
    }

    public static string LevelForMultiplier(double multiplier)
    {
        if (multiplier < 0.35) return "barren";
        if (multiplier < 0.75) return "thin";
        if (multiplier < 1.4) return "ordinary";
        if (multiplier < 2.2) return "rich";
        return "blessed";
    }
}
