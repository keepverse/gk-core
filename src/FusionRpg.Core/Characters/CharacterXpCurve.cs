using System.Text.Json;

namespace FusionRpg.Core.Characters;

/// <summary>
/// Canonical newbie XP curve for absolute-attribute characters, loaded from
/// `data/tuning/character-xp.v1.json` (owner Q1; levels 1–20; full curve beyond 20 stays open).
/// </summary>
public sealed record CharacterXpTuning(IReadOnlyDictionary<int, int> XpToNextByLevel)
{
    public int XpToNext(int level) =>
        XpToNextByLevel.TryGetValue(level, out var xp) ? xp : 0;
}

public static class CharacterXpTuningHub
{
    static CharacterXpTuning? _tuning;

    public static bool IsConfigured => _tuning is not null;

    public static CharacterXpTuning Tuning =>
        _tuning ?? throw new InvalidOperationException(
            "CharacterXpTuningHub.Configure(...) has not run — the host must load " +
            "data/tuning/character-xp.v{n}.json at boot.");

    public static void Configure(CharacterXpTuning tuning) =>
        _tuning = tuning ?? throw new ArgumentNullException(nameof(tuning));

    public static void ResetForTests() => _tuning = null;
}

public static class CharacterXpTuningLoader
{
    public static CharacterXpTuning Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("character-xp tuning: empty document", nameof(json));
        using var doc = JsonDocument.Parse(json);
        var map = new Dictionary<int, int>();
        foreach (var row in doc.RootElement.GetProperty("levels").EnumerateArray())
            map[row.GetProperty("level").GetInt32()] = row.GetProperty("xpToNext").GetInt32();
        return new CharacterXpTuning(map);
    }
}

public sealed record CharacterXpGrantResult(
    bool Accepted,
    string Code,
    string Message,
    CharacterAttributeState? State,
    int Level,
    int Xp)
{
    public static CharacterXpGrantResult Accept(CharacterAttributeState state, int level, int xp) =>
        new(true, "", "", state, level, xp);

    public static CharacterXpGrantResult Refuse(
        string code, string message, CharacterAttributeState? state = null, int level = 0, int xp = 0) =>
        new(false, code, message, state, level, xp);
}
