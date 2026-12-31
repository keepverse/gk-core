using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>Closed forge vocabularies + danger tables (blueprint `types.ts`).</summary>
public static class ContentVocab
{
    public const int ContentSchemaVersion = 1;
    public const DangerTier DefaultDangerTier = DangerTier.Moderate;

    public static readonly IReadOnlyList<string> EncounterIntents = new[] { "hunt", "travel", "ambush", "story" };
    public static readonly IReadOnlyList<string> EncounterOutcomes =
        new[] { "victory", "defeat", "retreat", "surrender", "flee", "abandoned" };
    public static readonly IReadOnlyList<string> EncounterEngines = new[] { "rpg", "vcmi" };
    public static readonly IReadOnlyList<string> MonsterSizes =
        new[] { "tiny", "small", "medium", "large", "huge", "gargantuan" };
    public static readonly IReadOnlyList<string> ContentAutomationLevels = new[] { "full", "partial", "text" };

    public static bool IsEncounterIntent(string? raw) => raw is not null && EncounterIntents.Contains(raw, StringComparer.Ordinal);
    public static bool IsEncounterOutcome(string? raw) => raw is not null && EncounterOutcomes.Contains(raw, StringComparer.Ordinal);
    public static bool IsEncounterEngine(string? raw) => raw is not null && EncounterEngines.Contains(raw, StringComparer.Ordinal);

    /// <summary>Threat budget per danger tier (blueprint `DANGER_THREAT_BUDGET`).</summary>
    public static int ThreatBudget(DangerTier tier) => tier switch
    {
        DangerTier.Trivial => 20,
        DangerTier.Low => 40,
        DangerTier.Moderate => 70,
        DangerTier.High => 110,
        DangerTier.Severe => 160,
        DangerTier.Extreme => 220,
        _ => 70,
    };
}
