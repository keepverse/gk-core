using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Actions;

/// <summary>
/// Read-back shape of a successful <c>roll_dice</c> tool result (blueprint
/// `parseRollDiceToolResult` returning the message-extra <c>DiceRollResult</c>).
/// Rolls/total/modifier stay doubles here because the tool JSON accepts any finite
/// number; the rolled-dice seam keeps integer faces.
/// </summary>
public sealed record RollToolResult(
    string Notation,
    IReadOnlyList<double> Rolls,
    double Modifier,
    double Total,
    IReadOnlyList<int>? Kept = null,
    long? Dc = null,
    string? Label = null,
    IReadOnlyList<string>? Thrown = null,
    IReadOnlyList<IReadOnlyList<string>>? SymbolFaces = null,
    IReadOnlyDictionary<string, long>? Symbols = null,
    IReadOnlyDictionary<string, string>? SymbolLabels = null,
    bool? Success = null);

/// <summary>
/// Structured half of snapshot <c>services/game/dice.service.ts</c> (T8.2b W8;
/// observed behaviour, U3). Prose tag rolling (`createGameRollTagRegex`,
/// `resolveGameDiceRequests`, `readPoolDiceBody`, `hasPoolClaim`,
/// skill-check tag bodies) is **not** ported per D11 (no reply-tag parsing in
/// deterministic core; structured proposals through the W4 gateway instead).
/// `symbolDiceResolution` awaits the ruleset-registry port (T8.5/ruleset owner).
/// </summary>
public static class DiceService
{
    const int SymbolTextMax = 80;
    const int RollLabelMax = 100;

    static readonly Regex RollLabelNoise = new("[\"\\[\\]\\r\\n]+", RegexOptions.Compiled);
    static readonly Regex WhitespaceRun = new("\\s+", RegexOptions.Compiled);

    /// <summary>
    /// Whether <see cref="RollDice"/> takes this notation: any NdM or pool, except a pool
    /// past the dice ceilings. A pool is refused rather than trimmed (trimming would change
    /// which dice a keep/drop leaves counting). Plain NdM is clamped.
    /// </summary>
    public static bool IsRollableDiceNotation(string notation)
    {
        var parsed = DiceNotation.ParseDicePool(notation);
        return parsed is not null && (parsed.Keep is null || DiceNotation.IsWithinDiceLimits(parsed));
    }

    /// <summary>Parse and roll dice using NdM/pool notation; throws on invalid or over-ceiling pool.</summary>
    public static DiceRollResult RollDice(string notation, DieRoller? roll = null)
    {
        var parsed = DiceNotation.ParseDicePool(notation);
        if (parsed is null)
            throw new ArgumentException(
                $"Invalid dice notation: \"{notation}\". Use NdM format (e.g. 2d6, d20+3, 4d8-1, 4d6kh3).");
        if (!IsRollableDiceNotation(notation))
            throw new ArgumentException(
                $"Dice values out of range for \"{notation}\" (1-{DiceNotation.MaxDiceCount} dice, 1-{DiceNotation.MaxDiceSides} sides).");
        return DiceNotation.RollParsedDice(DiceNotation.ClampParsedDiceToLimits(parsed), roll);
    }

    /// <summary>
    /// Read a successful <c>roll_dice</c> tool result JSON back as the message-extra shape;
    /// null for refusals, malformed payloads, or anything a dice card cannot draw.
    /// </summary>
    public static RollToolResult? ParseRollDiceToolResult(string? raw)
    {
        if (raw is null) return null;
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(raw);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        if (parsed is not JsonObject payload) return null;

        var notation = StringOf(payload["notation"]) is { } rawNotation ? rawNotation.Trim() : "";
        if (payload["rolls"] is not JsonArray rollsArray || rollsArray.Count == 0) return null;
        var rolls = new List<double>();
        foreach (var rollNode in rollsArray)
        {
            if (rollNode is null || NumberKind(rollNode) != true || Finite(rollNode) is not { } finite) return null;
            rolls.Add(finite);
        }
        // typeof modifier === "number" ? modifier : 0 — a non-number falls back to 0 (not a refusal).
        var modifier = payload.ContainsKey("modifier") && NumberKind(payload["modifier"]) == true
            ? Finite(payload["modifier"]) ?? double.NaN
            : 0;
        if (string.IsNullOrEmpty(notation) || !double.IsFinite(modifier)) return null;
        if (payload["total"] is null || NumberKind(payload["total"]) != true || Finite(payload["total"]) is not { } total)
            return null;

        long? dc = null;
        if (payload.ContainsKey("dc"))
        {
            // `dc !== undefined` in TS: an explicit null is not a number and refuses.
            if (NumberKind(payload["dc"]) != true || Finite(payload["dc"]) is not { } rawDc
                || rawDc != Math.Truncate(rawDc) || Math.Abs(rawDc) > DiceNotation.SafeIntegerMax)
                return null;
            dc = (long)rawDc;
        }

        IReadOnlyList<int>? kept = null;
        if (payload.ContainsKey("kept"))
        {
            if (payload["kept"] is not JsonArray keptArray) return null;
            var keptPlaces = new List<long>();
            foreach (var node in keptArray)
            {
                if (NumberKind(node) != true || Finite(node) is not { } value
                    || value != Math.Truncate(value) || Math.Abs(value) > DiceNotation.SafeIntegerMax)
                    return null;
                keptPlaces.Add((long)value);
            }
            if (!DiceNotation.IsKeptDice(keptPlaces, rolls.Count)) return null;
            kept = keptPlaces.Select(v => (int)v).ToArray();
        }

        var named = StringOf(payload["label"]) ?? StringOf(payload["reason"]);
        var label = named is null ? "" : CleanRollLabel(named);

        var symbolFields = HasSymbolField(payload);
        if (!ValidateSymbolFields(payload, rolls.Count)) return null;
        var successNode = payload["success"];
        bool? success = null;
        if (symbolFields && successNode is not null && BoolOf(successNode) is { } successBool) success = successBool;

        IReadOnlyList<string>? thrown = null;
        IReadOnlyList<IReadOnlyList<string>>? symbolFaces = null;
        IReadOnlyDictionary<string, long>? symbols = null;
        IReadOnlyDictionary<string, string>? symbolLabels = null;
        if (symbolFields)
        {
            thrown = ((JsonArray)payload["thrown"]!).Select(n => (string)n!).ToArray();
            symbolFaces = ((JsonArray)payload["symbolFaces"]!).Select(f => (IReadOnlyList<string>)((JsonArray)f!).Select(x => (string)x!).ToArray()).ToArray();
            symbols = ((JsonObject)payload["symbols"]!).ToDictionary(kv => kv.Key, kv => (long)Finite(kv.Value)!.Value);
            symbolLabels = ((JsonObject)payload["symbolLabels"]!).ToDictionary(kv => kv.Key, kv => (string)kv.Value!);
        }

        return new RollToolResult(
            notation, rolls, modifier, total, kept, dc,
            string.IsNullOrEmpty(label) ? null : label,
            thrown, symbolFaces, symbols, symbolLabels, success);
    }

    static bool HasSymbolField(JsonObject payload) =>
        payload.ContainsKey("thrown") || payload.ContainsKey("symbolFaces")
        || payload.ContainsKey("symbols") || payload.ContainsKey("symbolLabels");

    static bool ValidateSymbolFields(JsonObject payload, int length)
    {
        if (!HasSymbolField(payload)) return true;
        if (payload["thrown"] is not JsonArray thrown || thrown.Count != length) return false;
        if (thrown.Any(item => !IsShortText(item))) return false;
        if (payload["symbolFaces"] is not JsonArray faces || faces.Count != length) return false;
        foreach (var face in faces)
        {
            if (face is not JsonArray entries || entries.Count > 3) return false;
            if (entries.Any(entry => !IsShortText(entry))) return false;
        }
        if (payload["symbols"] is not JsonObject symbols) return false;
        foreach (var (_, value) in symbols)
        {
            var number = Finite(value);
            if (number is null || number.Value != Math.Truncate(number.Value) || Math.Abs(number.Value) > DiceNotation.SafeIntegerMax || number.Value <= 0)
                return false;
        }
        if (payload["symbolLabels"] is not JsonObject labels) return false;
        return labels.All(kv => IsShortText(kv.Value));
    }

    static bool IsShortText(JsonNode? node) => StringOf(node) is { } text && text.Length <= SymbolTextMax;

    static string? StringOf(JsonNode? node) =>
        node is JsonValue value && FusionRpg.Contracts.CanonicalJson.KindOfPublic(node) == System.Text.Json.JsonValueKind.String
            && value.TryGetValue<string>(out var text) ? text : null;

    static bool? BoolOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var b) ? b : null;

    static bool? NumberKind(JsonNode? node) =>
        node is not null && FusionRpg.Contracts.CanonicalJson.KindOfPublic(node) == System.Text.Json.JsonValueKind.Number;

    static double? Finite(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        try
        {
            if (value.TryGetValue<double>(out var d)) return double.IsFinite(d) ? d : null;
            if (value.TryGetValue<long>(out var l)) return l;
            if (value.TryGetValue<int>(out var i)) return i;
        }
        catch (ArgumentException) { return null; }
        return null;
    }

    /// <summary>A roller's name or a roll's reason as the card shows it: one line, tag-safe, ≤100 chars.</summary>
    public static string CleanRollLabel(string value) =>
        RollLabelNoise.Replace(value, " ") is { } spaced
            ? WhitespaceRun.Replace(spaced, " ").Trim() is { } trimmed
                ? trimmed[..Math.Min(RollLabelMax, trimmed.Length)]
                : ""
            : "";
}
