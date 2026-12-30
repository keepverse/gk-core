using FusionRpg.Core.Combat;
using FusionRpg.Core.Combat.Element;

namespace FusionRpg.Core.Characters;

/// <summary>
/// Canonical slope-11 contest math for the absolute-attribute character (owner decision Q1,
/// 2026-12-30; Studio ADR-0048/0049). One implementation for the sheet subsystem, BattleRuleset and
/// any future save/status contest: accuracy = parity + slope×contestLevel + Precision; dodge =
/// slope×contestLevel + Agility; hit = sigmoid((accuracy−dodge)/100); critRate = slope×contestLevel
/// + Ferocity; critResist = slope×contestLevel + parity + Composure.
/// </summary>
public static class CharacterAttributeContest
{
    /// <summary>One cultivation stage equals five contest levels; stage index is 0 for mortals/no track.</summary>
    public static int ContestLevel(int rpgLevel, int stageIndex = 0) =>
        Math.Max(1, rpgLevel) + 5 * Math.Max(0, stageIndex);

    public static double Accuracy(CharacterAttributeRules rules, int contestLevel, int precisionScore) =>
        rules.AccuracyParity + rules.HitSlope * contestLevel + precisionScore;

    public static double Dodge(CharacterAttributeRules rules, int contestLevel, int agilityScore) =>
        rules.HitSlope * contestLevel + agilityScore;

    public static double CritRate(CharacterAttributeRules rules, int contestLevel, int ferocityScore) =>
        rules.HitSlope * contestLevel + ferocityScore;

    public static double CritResist(CharacterAttributeRules rules, int contestLevel, int composureScore) =>
        rules.HitSlope * contestLevel + rules.CritResistParity + composureScore;

    public static double HitChance(double accuracy, double dodge) =>
        ElementalResolver.Contest(accuracy, dodge, 100.0);

    public static double CritChance(double critRate, double critResist) =>
        ElementalResolver.Contest(critRate, critResist, 100.0);
}
