using System.Text.Json.Nodes;

namespace FusionRpg.Core.Emotion;

/// <summary>Preset configuration (snapshot <c>presets.ts</c>); no absolute scale, four trade-off points.</summary>
public sealed record AffectPreset(
    string Id,
    string Label,
    string Note,
    string Block,
    long MaxShown,
    long MaxCharacters,
    double SumFloor,
    double DecayScale,
    string Guard,
    bool Witness,
    string Tags)
{
    public const string Terse = "terse";
    public const string Layered = "layered";
    public const string GuardOpen = "open";
    public const string GuardGuarded = "guarded";
    public const string GuardMasked = "masked";
}

public static class AffectPresets
{
    public const string DefaultAffectPreset = "classic";

    public static readonly IReadOnlyDictionary<string, AffectPreset> All =
        new Dictionary<string, AffectPreset>(StringComparer.Ordinal)
        {
            ["classic"] = new("classic", "Chuẩn (đã đo)",
                "Bộ đã qua benchmark: khối terse, 3 cảm xúc, ngưỡng 0.02, có chứng kiến. Điểm khởi đầu.",
                AffectPreset.Terse, 3, 3, 0.02, 1, AffectPreset.GuardGuarded, true, "candidates"),
            ["wide"] = new("wide", "Rộng (nhiều nhân vật)",
                "Chiếu cho tới 6 người có mặt, mỗi người 1 cảm xúc. Tốn token theo số nhân vật; ngân sách khối AFFECT là 900 ký tự.",
                AffectPreset.Terse, 1, 6, 0.02, 1, AffectPreset.GuardGuarded, true, "candidates"),
            ["slow"] = new("slow", "Nguội chậm",
                "Bán rã ×2.5 — cho cảnh ngắn, nơi cảm xúc không kịp có tác dụng nếu nguội như chuẩn.",
                AffectPreset.Terse, 3, 3, 0.02, 2.5, AffectPreset.GuardGuarded, true, "candidates"),
            ["layered"] = new("layered", "Hai lớp",
                "Khối nói rõ mặt ngoài và phần bị đè. Đo được là KHÔNG tốt hơn terse trên trạng thái trộn — giữ để thử với model khác.",
                AffectPreset.Layered, 4, 3, 0.02, 1, AffectPreset.GuardGuarded, true, "candidates"),
        };

    /// <summary>Default emotion engine config for a new game (G25/G28.27).</summary>
    public static JsonObject BuildDefaultGameAffect() => new()
    {
        ["enabled"] = true,
        ["preset"] = DefaultAffectPreset,
        ["witness"] = true,
    };

    /// <summary>
    /// Read <c>chatMeta.gameAffect</c>; returns null when the engine is off or the
    /// value is not an object. Field overrides apply only to known preset keys
    /// (excluding <c>enabled</c>/<c>preset</c>); unknown or wrong-typed overrides
    /// are dropped, matching the blueprint's <c>key in base</c> filter.
    /// </summary>
    public static AffectPreset? Resolve(JsonNode? raw)
    {
        if (raw is not JsonObject config) return null;
        var enabled = config["enabled"];
        if (enabled is JsonValue ev && ev.TryGetValue<bool>(out var b) && b == false) return null;

        var requestedName = config["preset"] is JsonValue pv && pv.TryGetValue<string>(out var ps) ? ps : DefaultAffectPreset;
        var basePreset = All.TryGetValue(requestedName, out var known) ? known : All[DefaultAffectPreset];

        var block = Str(config, "block", basePreset.Block);
        var guard = Str(config, "guard", basePreset.Guard);
        var tags = Str(config, "tags", basePreset.Tags);
        var maxShown = Long(config, "maxShown", basePreset.MaxShown);
        var maxCharacters = Long(config, "maxCharacters", basePreset.MaxCharacters);
        var sumFloor = Double(config, "sumFloor", basePreset.SumFloor);
        var decayScale = Double(config, "decayScale", basePreset.DecayScale);
        var label = Str(config, "label", basePreset.Label);
        var note = Str(config, "note", basePreset.Note);
        var witness = config["witness"] is JsonValue wv && wv.TryGetValue<bool>(out var wb) ? wb : basePreset.Witness;

        return basePreset with
        {
            Id = requestedName,
            Label = label,
            Note = note,
            Block = block,
            Guard = guard,
            Tags = tags,
            MaxShown = maxShown,
            MaxCharacters = maxCharacters,
            SumFloor = sumFloor,
            DecayScale = decayScale,
            Witness = witness,
        };
    }

    public static (double SumFloor, double DecayScale) DeriveOptionsFor(AffectPreset preset) =>
        (preset.SumFloor, preset.DecayScale);

    public static string Describe(AffectPreset preset) =>
        $"{preset.Id}/{preset.Block}/show{preset.MaxShown}/chars{preset.MaxCharacters}/sum{preset.SumFloor}/decay×{preset.DecayScale}";

    public static long AliveCount(AffectState state) => state.Emotions.Count;

    static string Str(JsonObject o, string key, string fallback) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : fallback;

    static long Long(JsonObject o, string key, long fallback) =>
        o[key] is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? (long)d : fallback;

    static double Double(JsonObject o, string key, double fallback) =>
        o[key] is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : fallback;
}
