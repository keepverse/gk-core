using System.Text.Json;

namespace FusionRpg.Core.Characters;

/// <summary>
/// Closed vocabulary of the twelve absolute attributes (owner decision Q1, 2026-12-30).
/// Names match the Keepverse aptitude names; postures Force/Finesse/Bastion stay names, not fields.
/// </summary>
public static class CharacterAttributeIds
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        "Might", "Fortitude", "Vigor", "Onslaught",
        "Agility", "Composure", "Pierce", "Focus",
        "Bulwark", "Retribution", "Precision", "Ferocity",
    };

    public static bool IsKnown(string? id) =>
        id is not null && All.Contains(id, StringComparer.Ordinal);
}

/// <summary>
/// Data-driven rules for the absolute-attribute character sheet. Loaded once at boot from
/// `gk-core/data/tuning/character-attributes.v{n}.json` (Core never reads files). The same rules
/// feed the canonical store defaults, point budget, HP formula and slope-11 contest rules.
/// </summary>
public sealed record CharacterAttributeRules(
    int SchemaVersion,
    int Version,
    int BaseScore,
    int CreationPoints,
    int PointsPerLevel,
    int HpBase,
    int HpPerVigor,
    int NewbieLevelCap,
    int HitSlope,
    int AccuracyParity,
    int CritResistParity)
{
    public int MaxHp(int vigorScore) => HpBase + vigorScore * HpPerVigor;
}

/// <summary>Host-injected rules hub, same shape as every other tuning hub.</summary>
public static class CharacterAttributeRulesHub
{
    static CharacterAttributeRules? _rules;

    public static bool IsConfigured => _rules is not null;

    public static CharacterAttributeRules Rules =>
        _rules ?? throw new InvalidOperationException(
            "CharacterAttributeRulesHub.Configure(...) has not run — the host must load " +
            "data/tuning/character-attributes.v{n}.json and configure this hub at boot.");

    public static void Configure(CharacterAttributeRules rules) =>
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));

    public static void ResetForTests() => _rules = null;
}

public static class CharacterAttributeRulesLoader
{
    public static CharacterAttributeRules Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("character-attributes tuning: empty document", nameof(json));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return new CharacterAttributeRules(
            SchemaVersion: root.GetProperty("schemaVersion").GetInt32(),
            Version: root.GetProperty("version").GetInt32(),
            BaseScore: root.GetProperty("baseScore").GetInt32(),
            CreationPoints: root.GetProperty("creationPoints").GetInt32(),
            PointsPerLevel: root.GetProperty("pointsPerLevel").GetInt32(),
            HpBase: root.GetProperty("hpBase").GetInt32(),
            HpPerVigor: root.GetProperty("hpPerVigor").GetInt32(),
            NewbieLevelCap: root.GetProperty("newbieLevelCap").GetInt32(),
            HitSlope: root.GetProperty("hitSlope").GetInt32(),
            AccuracyParity: root.GetProperty("accuracyParity").GetInt32(),
            CritResistParity: root.GetProperty("critResistParity").GetInt32());
    }
}

/// <summary>Persisted inputs of the absolute-attribute sheet (no derived totals stored).</summary>
public sealed class CharacterAttributeState
{
    public string InstanceId { get; init; } = "";
    public IReadOnlyDictionary<string, int> Scores { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);
    public int UnspentPoints { get; init; }
    public int HpCurrent { get; init; }
    public int HpMax { get; init; }
    public int Revision { get; init; }

    public int Score(string attributeId) =>
        Scores.TryGetValue(attributeId, out var score) ? score : 0;
}

public sealed record CharacterAttributeAllocationResult(
    bool Accepted,
    string Code,
    string Message,
    CharacterAttributeState? State)
{
    public static CharacterAttributeAllocationResult Accept(CharacterAttributeState state) =>
        new(true, "", "", state);

    public static CharacterAttributeAllocationResult Refuse(
        string code, string message, CharacterAttributeState? state = null) =>
        new(false, code, message, state);
}

/// <summary>Pure rules for the absolute-attribute sheet: defaults, allocate, HP change.</summary>
public static class CharacterAttributeSheetEngine
{
    public static CharacterAttributeState Create(
        string instanceId, int level, CharacterAttributeRules rules)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
            throw new ArgumentException("instanceId is required", nameof(instanceId));
        if (level < 1) throw new ArgumentOutOfRangeException(nameof(level));
        ArgumentNullException.ThrowIfNull(rules);
        var scores = CharacterAttributeIds.All.ToDictionary(
            id => id, _ => rules.BaseScore, StringComparer.Ordinal);
        var maxHp = rules.MaxHp(rules.BaseScore);
        return new CharacterAttributeState
        {
            InstanceId = instanceId.Trim(),
            Scores = scores,
            // Creation budget + per-level grants, computed at state creation (no free-standing
            // numeric f(level) helper outside Core/Power, per guard-power G2/G3).
            UnspentPoints = rules.CreationPoints + rules.PointsPerLevel * Math.Max(0, level - 1),
            HpCurrent = maxHp,
            HpMax = maxHp,
            Revision = 1,
        };
    }

    public static CharacterAttributeAllocationResult Allocate(
        CharacterAttributeState state,
        string attributeId,
        int points,
        int? expectedRevision,
        CharacterAttributeRules rules)
    {
        if (state is null)
            return CharacterAttributeAllocationResult.Refuse("state_missing", "attribute state is missing");
        ArgumentNullException.ThrowIfNull(rules);
        if (expectedRevision is int expected && expected != state.Revision)
            return CharacterAttributeAllocationResult.Refuse(
                "stale_revision", "expectedRevision does not match the sheet", state);
        if (!CharacterAttributeIds.IsKnown(attributeId))
            return CharacterAttributeAllocationResult.Refuse(
                "unknown_attribute", $"unknown attribute '{attributeId}'", state);
        if (points <= 0)
            return CharacterAttributeAllocationResult.Refuse(
                "invalid_points", "points must be positive", state);
        if (points > state.UnspentPoints)
            return CharacterAttributeAllocationResult.Refuse(
                "insufficient_points", "not enough unspent points", state);

        var scores = new Dictionary<string, int>(state.Scores, StringComparer.Ordinal);
        foreach (var id in CharacterAttributeIds.All)
            if (!scores.ContainsKey(id)) scores[id] = rules.BaseScore;
        scores[attributeId] = scores[attributeId] + points;

        var oldMax = state.HpMax;
        var newMax = rules.MaxHp(scores["Vigor"]);
        var hpCurrent = state.HpCurrent + Math.Max(0, newMax - oldMax);
        var next = new CharacterAttributeState
        {
            InstanceId = state.InstanceId,
            Scores = scores,
            UnspentPoints = state.UnspentPoints - points,
            HpCurrent = hpCurrent,
            HpMax = newMax,
            Revision = state.Revision + 1,
        };
        return CharacterAttributeAllocationResult.Accept(next);
    }

    /// <summary>Grant XP on the canonical newbie curve (levels 1–20): each level-up grants
    /// PointsPerLevel unspent attribute points; HP max always follows the Vigor rule.</summary>
    public static CharacterXpGrantResult GrantXp(
        CharacterAttributeState state,
        int level,
        int xp,
        int delta,
        int? expectedRevision,
        CharacterAttributeRules rules,
        CharacterXpTuning xpCurve)
    {
        if (state is null)
            return CharacterXpGrantResult.Refuse("state_missing", "attribute state is missing");
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(xpCurve);
        if (expectedRevision is int expected && expected != state.Revision)
            return CharacterXpGrantResult.Refuse(
                "stale_revision", "expectedRevision does not match the sheet", state, level, xp);
        if (delta <= 0)
            return CharacterXpGrantResult.Refuse("invalid_xp", "xp must be positive", state, level, xp);
        if (Math.Max(1, level) >= rules.NewbieLevelCap)
            return CharacterXpGrantResult.Refuse(
                "level_cap", $"newbie XP curve ends at level {rules.NewbieLevelCap}; curve beyond is open (ADR-0048)",
                state, level, xp);

        var nextLevel = Math.Max(1, level);
        var nextXp = xp + delta;
        var unspent = state.UnspentPoints;
        while (nextLevel < rules.NewbieLevelCap)
        {
            var need = xpCurve.XpToNext(nextLevel);
            if (need <= 0 || nextXp < need) break;
            nextXp -= need;
            nextLevel += 1;
            unspent += rules.PointsPerLevel;
        }

        var next = new CharacterAttributeState
        {
            InstanceId = state.InstanceId,
            Scores = state.Scores,
            UnspentPoints = unspent,
            HpCurrent = state.HpCurrent,
            HpMax = rules.MaxHp(state.Score("Vigor")),
            Revision = state.Revision + 1,
        };
        return CharacterXpGrantResult.Accept(next, nextLevel, nextXp);
    }
}


/// <summary>Canonical vocabulary metadata for the twelve attributes (id, posture, label key).
/// Promoted from the retired Studio sheet vocabulary into `character-attributes.v1.json` (AE-4.2).</summary>
public sealed record CharacterAttributeDefinition(string Id, string Posture, string LabelKey);

public static class CharacterAttributeDefinitionsHub
{
    static IReadOnlyList<CharacterAttributeDefinition>? _definitions;

    public static bool IsConfigured => _definitions is not null;

    public static IReadOnlyList<CharacterAttributeDefinition> Definitions =>
        _definitions ?? throw new InvalidOperationException(
            "CharacterAttributeDefinitionsHub.Configure(...) has not run — load character-attributes.v1.json at boot.");

    public static void Configure(IReadOnlyList<CharacterAttributeDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (definitions.Count != CharacterAttributeIds.All.Count
            || !definitions.Select(d => d.Id).SequenceEqual(CharacterAttributeIds.All, StringComparer.Ordinal))
            throw new ArgumentException("character attribute definitions must list the twelve canonical ids in order");
        if (definitions.Any(d => string.IsNullOrWhiteSpace(d.Posture) || string.IsNullOrWhiteSpace(d.LabelKey)))
            throw new ArgumentException("character attribute definitions require posture and labelKey");
        _definitions = definitions;
    }

    public static void ResetForTests() => _definitions = null;

    public static IReadOnlyList<CharacterAttributeDefinition> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("attributes", out var rows))
            throw new ArgumentException("character attributes tuning: attributes vocabulary is missing");
        return rows.EnumerateArray()
            .Select(row => new CharacterAttributeDefinition(
                row.GetProperty("id").GetString() ?? "",
                row.GetProperty("posture").GetString() ?? "",
                row.GetProperty("labelKey").GetString() ?? ""))
            .ToList();
    }
}
