using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Actions;

public sealed record SkillCheckInput(
    string Skill,
    double Dc,
    double SkillModifier,
    double AttributeModifier,
    bool Advantage = false,
    bool Disadvantage = false,
    double? PreRolledD20 = null,
    Func<int>? RollD20 = null);

public sealed record SkillCheckResult(
    string Skill,
    double Dc,
    IReadOnlyList<int> Rolls,
    int UsedRoll,
    double Modifier,
    double Total,
    bool Success,
    bool CriticalSuccess,
    bool CriticalFailure,
    string RollMode,
    string Resolution,
    string Dice);

/// <summary>
/// d20 skill check resolver from snapshot <c>services/game/skill-check.service.ts</c>
/// (W8 T8.2f-1, U3). Supports advantage/disadvantage, crits, pre-rolled d20 from a
/// dice placeholder, sheet attribute mapping and MRPG stat modifiers. Golden vectors
/// executed from snapshot TS under Node 25.
/// </summary>
public static class SkillChecks
{
    public const int MrpgCheckModifierMax = 5;

    static readonly IReadOnlyDictionary<string, string> SkillAttributeMap = new Dictionary<string, string>
    {
        ["str"] = "str", ["strength"] = "str", ["dex"] = "dex", ["dexterity"] = "dex",
        ["con"] = "con", ["constitution"] = "con", ["int"] = "int", ["intelligence"] = "int",
        ["wis"] = "wis", ["wisdom"] = "wis", ["cha"] = "cha", ["charisma"] = "cha",
        ["athletics"] = "str",
        ["acrobatics"] = "dex", ["sleight_of_hand"] = "dex", ["stealth"] = "dex",
        ["endurance"] = "con",
        ["arcana"] = "int", ["history"] = "int", ["investigation"] = "int", ["nature"] = "int", ["religion"] = "int",
        ["animal_handling"] = "wis", ["insight"] = "wis", ["medicine"] = "wis", ["perception"] = "wis", ["survival"] = "wis",
        ["deception"] = "cha", ["intimidation"] = "cha", ["performance"] = "cha", ["persuasion"] = "cha",
    };

    static readonly IReadOnlyDictionary<string, string> MrpgSkillStat = new Dictionary<string, string>
    {
        ["strength"] = "strength", ["str"] = "strength", ["magic"] = "magic", ["mag"] = "magic",
        ["skill"] = "skill", ["skl"] = "skill", ["speed"] = "speed", ["spd"] = "speed",
        ["defense"] = "defense", ["defence"] = "defense", ["def"] = "defense",
        ["resistance"] = "resistance", ["res"] = "resistance", ["luck"] = "luck", ["lck"] = "luck",
        ["dex"] = "skill", ["dexterity"] = "skill", ["con"] = "defense", ["constitution"] = "defense",
        ["int"] = "magic", ["intelligence"] = "magic", ["wis"] = "resistance", ["wisdom"] = "resistance",
        ["cha"] = "luck", ["charisma"] = "luck",
        ["athletics"] = "strength", ["intimidation"] = "strength",
        ["acrobatics"] = "speed", ["stealth"] = "speed",
        ["sleight_of_hand"] = "skill", ["investigation"] = "skill", ["perception"] = "skill",
        ["medicine"] = "skill", ["survival"] = "skill", ["animal_handling"] = "skill",
        ["endurance"] = "defense",
        ["arcana"] = "magic", ["history"] = "magic", ["nature"] = "magic",
        ["insight"] = "resistance", ["religion"] = "resistance",
        ["deception"] = "luck", ["performance"] = "luck", ["persuasion"] = "luck",
    };

    static readonly IReadOnlyDictionary<string, string> AttributeNameMap = new Dictionary<string, string>
    {
        ["str"] = "str", ["strength"] = "str", ["dex"] = "dex", ["dexterity"] = "dex",
        ["con"] = "con", ["constitution"] = "con", ["int"] = "int", ["intelligence"] = "int",
        ["wis"] = "wis", ["wisdom"] = "wis", ["cha"] = "cha", ["charisma"] = "cha",
    };

    public static readonly IReadOnlyList<(string Key, string Label)> SheetAttributeLabels = new[]
    {
        ("str", "STR"), ("dex", "DEX"), ("con", "CON"), ("int", "INT"), ("wis", "WIS"), ("cha", "CHA"),
    };

    /// <summary>D&amp;D-style modifier: floor((score - 10) / 2).</summary>
    public static double AttributeModifier(double score) => Math.Floor((score - 10) / 2);

    public static string NormalizeSkillKey(string skill)
    {
        var key = Regex.Replace(skill.Trim().ToLowerInvariant(), "[^a-z0-9]+", "_");
        key = Regex.Replace(key, "^_+|_+$", "");
        key = Regex.Replace(key, "_(?:ability_)?check$", "");
        key = Regex.Replace(key, "_saving_throw$", "");
        key = Regex.Replace(key, "_save$", "");
        return key;
    }

    /// <summary>Governing attribute for a skill name; unlisted skills fall back to "int".</summary>
    public static string GetGoverningAttribute(string skill)
    {
        var key = NormalizeSkillKey(skill);
        return SkillAttributeMap.TryGetValue(key, out var attr) ? attr : "int";
    }

    public static string? MapSheetAttributeName(string? name)
    {
        if (name is null) return null;
        return AttributeNameMap.TryGetValue(name.Trim().ToLowerInvariant(), out var attr) ? attr : null;
    }

    /// <summary>
    /// Score a check reads for one attribute: engine-shape attributes first (JS Number
    /// coercion guarded by finite), then the player sheet value, else null. ONE reader
    /// shared by checks, dice placeholders and pools.
    /// </summary>
    public static double? ReadContextAttributeScore(JsonObject? attributes, IReadOnlyDictionary<string, double>? sheetAttributes, string attribute)
    {
        if (attributes is not null && attributes.TryGetPropertyValue(attribute, out var raw))
        {
            var number = JsJson.Number(raw);
            if (double.IsFinite(number)) return number;
        }
        if (sheetAttributes is not null && sheetAttributes.TryGetValue(attribute, out var sheet)) return sheet;
        return null;
    }

    public static IReadOnlyDictionary<string, double> MapSheetAttributesToRpg(JsonArray? attrs)
    {
        var output = new Dictionary<string, double>(StringComparer.Ordinal);
        if (attrs is null) return output;
        foreach (var item in attrs)
        {
            if (item is not JsonObject attr) continue;
            if (attr["name"] is not JsonValue nv || !nv.TryGetValue<string>(out var name)) continue;
            var key = MapSheetAttributeName(name);
            if (key is null) continue;
            var value = JsJson.Number(attr["value"]);
            if (!double.IsFinite(value)) continue;
            output[key] = value;
        }
        return output;
    }

    /// <summary>MRPG stat a check reads; unlisted skills are know-how read off Skill.</summary>
    public static string MrpgStatNameForSkill(string skill)
    {
        var key = NormalizeSkillKey(skill);
        return MrpgSkillStat.TryGetValue(key, out var stat) ? stat : "skill";
    }

    /// <summary>What an MRPG stat adds to a check: a fifth past 3, clamped -1..+5; non-finite → 0.</summary>
    public static double MrpgCheckModifier(double stat)
    {
        if (!double.IsFinite(stat)) return 0;
        return Math.Max(-1, Math.Min(MrpgCheckModifierMax, Math.Floor((Math.Max(0, stat) - 3) / 5)));
    }

    static int SecureD20() => (int)DiceNotation.RollDieSecurely(20);

    /// <summary>Resolve d20 + modifiers vs DC; crit success always passes, crit failure always fails.</summary>
    public static SkillCheckResult Resolve(SkillCheckInput input)
    {
        var modifier = input.SkillModifier + input.AttributeModifier;
        var rollOne = input.RollD20 ?? SecureD20;

        int? preRoll = null;
        if (input.PreRolledD20 is double rolled && double.IsFinite(rolled) && Math.Floor(rolled) == rolled
            && rolled >= 1 && rolled <= 20)
            preRoll = (int)rolled;

        var useAdvantage = preRoll is null && input.Advantage && !input.Disadvantage;
        var useDisadvantage = preRoll is null && input.Disadvantage && !input.Advantage;
        var rollTwice = useAdvantage || useDisadvantage;

        var rolls = preRoll is not null
            ? new List<int> { preRoll.Value }
            : rollTwice ? new List<int> { rollOne(), rollOne() } : new List<int> { rollOne() };
        var usedRoll = preRoll is not null
            ? preRoll.Value
            : rollTwice
                ? (useAdvantage ? Math.Max(rolls[0], rolls[1]) : Math.Min(rolls[0], rolls[1]))
                : rolls[0];

        var total = usedRoll + modifier;
        var criticalSuccess = usedRoll == 20;
        var criticalFailure = usedRoll == 1;
        var success = criticalSuccess ? true : criticalFailure ? false : total >= input.Dc;

        return new SkillCheckResult(
            input.Skill,
            input.Dc,
            rolls,
            usedRoll,
            modifier,
            total,
            success,
            criticalSuccess,
            criticalFailure,
            useAdvantage ? "advantage" : useDisadvantage ? "disadvantage" : "normal",
            "sum",
            $"{rolls.Count}d20");
    }
}
