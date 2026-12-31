using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Shared inventory name/coin helpers from snapshot <c>utils/character-lookup-name.ts</c>,
/// <c>game-inventory-stacks.ts</c> and <c>game-inventory-coins.ts</c> needed by
/// warehouse/upkeep pure rules (W8 T8.4-2). Full inventory operations arrive with
/// T8.4-6 and delegate here.
/// </summary>
public static class InventoryCore
{
    static readonly Regex NonWordRuns = new("[^\\p{L}\\p{N}\\p{M}]+", RegexOptions.Compiled);
    static readonly Regex SpaceRuns = new("\\s+", RegexOptions.Compiled);

    public static string NormalizeCharacterLookupName(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (ch < '\u0300' || ch > '\u036f') sb.Append(ch);
        var lower = sb.ToString().ToLowerInvariant();
        var words = NonWordRuns.Replace(lower, " ");
        words = SpaceRuns.Replace(words, " ");
        return words.Trim();
    }

    public static string GameInventoryBagKey(string? holder) =>
        string.IsNullOrEmpty(holder) ? "" : NormalizeCharacterLookupName(holder);

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out var d)) { value = d; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    public static double GameInventoryCoinWorth(JsonArray stacks, string? holder, JsonArray family)
    {
        var bag = GameInventoryBagKey(holder);
        double total = 0;
        foreach (var coinNode in family)
        {
            if (coinNode is not JsonObject coin) continue;
            var coinValue = TryNumber(coin["value"], out var cv) ? cv : double.NaN;
            var coinItem = Str(coin["item"]);
            double count = 0;
            foreach (var stackNode in stacks)
            {
                if (stackNode is not JsonObject stack) continue;
                if (Str(stack["item"]) != coinItem || GameInventoryBagKey(Str(stack["holder"])) != bag) continue;
                count += TryNumber(stack["quantity"], out var q) ? q : double.NaN;
            }
            total += coinValue * count;
        }
        return total;
    }
}
