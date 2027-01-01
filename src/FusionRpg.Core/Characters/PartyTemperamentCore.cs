using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Characters;

public sealed record CardTemperament(string Current, string Initial);

public sealed class KeepTemperamentsResult
{
    public JsonArray Party { get; init; } = new();
    public Dictionary<string, string> Fresh { get; init; } = new(StringComparer.Ordinal);
    public List<string> FreshOrder { get; init; } = new();
}

public sealed record CardsFreshResult(JsonArray Cards, bool Changed);

/// <summary>
/// Party temperament and character-name matching pure core from snapshot
/// shared <c>combat-ai.ts</c>/<c>combat-minds.ts</c>/<c>game-character-name-match.ts</c>
/// and server <c>party-temperament.service.ts</c> (W10 T10.2a).
/// </summary>
public static class PartyTemperamentCore
{
    public static readonly string[] CombatPartyTemperaments =
    {
        "reckless", "cautious", "opportunistic", "protective", "supportive", "disciplined",
        "cowardly", "patient", "methodical", "coordinated", "arrogant", "cruel", "honourable",
    };

    static readonly HashSet<string> NamedTemperaments = new(StringComparer.Ordinal)
    { "fanatical", "arrogant", "territorial", "cruel", "honourable", "hungry" };
    static readonly HashSet<string> NameStopWords = new(StringComparer.Ordinal)
    { "a", "an", "the", "il", "la", "le", "el", "los", "las", "de", "del", "della", "da", "di", "du", "der", "van", "von" };
    static readonly HashSet<string> NameTitleWords = new(StringComparer.Ordinal)
    { "mr", "mrs", "ms", "dr", "sr", "jr", "st" };

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static uint CombatAiHash(string value)
    {
        uint hash = 2166136261;
        foreach (var rune in value.EnumerateRunes())
        {
            var cu = rune.Value <= 0xFFFF
                ? rune.Value
                : 0xD800 + ((rune.Value - 0x10000) >> 10);
            hash = unchecked((hash ^ (uint)cu) * 16777619u);
        }
        return hash;
    }

    public static string NormalizeCharacterName(string? name)
    {
        if (name is null) return "";
        var text = name.Normalize(NormalizationForm.FormKD);
        text = Regex.Replace(text, "[\u0300-\u036f]", "");
        text = text.ToLowerInvariant();
        text = Regex.Replace(text, @"[^\p{L}\p{N}\p{M}]+", " ");
        return text.Trim();
    }

    static List<string> NameTokens(string? name)
    {
        var normalized = NormalizeCharacterName(name);
        if (normalized.Length == 0) return new List<string>();
        return normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length > 2 || token.Any(char.IsDigit))
            .Where(token => !NameStopWords.Contains(token))
            .ToList();
    }

    static List<string> BuildNameVariants(string? name)
    {
        var normalized = NormalizeCharacterName(name);
        if (normalized.Length == 0) return new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        void Add(string v) { if (seen.Add(v)) list.Add(v); }
        Add(normalized);
        var tokens = NameTokens(name);
        if (tokens.Count > 0)
        {
            Add(string.Join(" ", tokens));
            foreach (var token in tokens) Add(token);
        }
        return list;
    }

    static bool IncludesWholeVariant(string left, string right)
    {
        var shorter = left.Length <= right.Length ? left : right;
        var longer = left.Length <= right.Length ? right : left;
        if (shorter.Length < 3) return false;
        return (" " + longer + " ").Contains(" " + shorter + " ", StringComparison.Ordinal);
    }

    static bool IsSubsetMatch(List<string> leftTokens, List<string> rightTokens)
    {
        if (leftTokens.Count == 0 || rightTokens.Count == 0) return false;
        var smaller = leftTokens.Count <= rightTokens.Count ? leftTokens : rightTokens;
        var larger = leftTokens.Count <= rightTokens.Count ? rightTokens : leftTokens;
        return smaller.All(larger.Contains);
    }

    public static bool CharacterNamesMatch(string leftName, string rightName)
    {
        var leftVariants = BuildNameVariants(leftName);
        var rightVariants = BuildNameVariants(rightName);
        if (leftVariants.Count == 0 || rightVariants.Count == 0) return false;
        var rightSet = new HashSet<string>(rightVariants, StringComparer.Ordinal);
        if (leftVariants.Any(rightSet.Contains)) return true;
        foreach (var left in leftVariants)
            foreach (var right in rightVariants)
                if (IncludesWholeVariant(left, right)) return true;
        return IsSubsetMatch(NameTokens(leftName), NameTokens(rightName));
    }

    static List<string> ShortFormTokens(string? name)
    {
        var normalized = NormalizeCharacterName(name);
        if (normalized.Length == 0) return new List<string>();
        return normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length > 1 || token.Any(char.IsDigit))
            .Where(token => !NameStopWords.Contains(token) && !NameTitleWords.Contains(token))
            .ToList();
    }

    public static bool IsShortFormOfCharacterName(string shortName, string fullName)
    {
        string Titles(string name)
        {
            var tokens = NormalizeCharacterName(name).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(NameTitleWords.Contains).Distinct().OrderBy(x => x, StringComparer.Ordinal);
            return string.Join(" ", tokens);
        }
        var shortTitles = Titles(shortName);
        var fullTitles = Titles(fullName);
        if (shortTitles.Length > 0 && fullTitles.Length > 0 && shortTitles != fullTitles) return false;
        var fullWords = NormalizeCharacterName(fullName).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = NormalizeCharacterName(shortName).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length == 1 && char.IsLetter(token[0]));
        if (initials.Any(initial => !fullWords.Any(word => word.StartsWith(initial, StringComparison.Ordinal)))) return false;
        return IsSubsetMatch(ShortFormTokens(shortName), ShortFormTokens(fullName));
    }

    public static T? FindNamedEntry<T>(IEnumerable<T> entries, string targetName, Func<T, string?> getName)
    {
        var normalizedTarget = NormalizeCharacterName(targetName);
        if (normalizedTarget.Length == 0) return default;
        var all = entries.ToList();
        var exact = all.FirstOrDefault(entry => NormalizeCharacterName(getName(entry)) == normalizedTarget);
        if (exact is not null) return exact;
        var variant = all.FirstOrDefault(entry => CharacterNamesMatch(getName(entry) ?? "", targetName));
        return variant;
    }

    public static bool HasExactNamedEntry<T>(IEnumerable<T> entries, string targetName, Func<T, string?> getName)
    {
        var normalizedTarget = NormalizeCharacterName(targetName);
        if (normalizedTarget.Length == 0) return false;
        return entries.Any(entry => NormalizeCharacterName(getName(entry)) == normalizedTarget);
    }

    public static string? ReadPartyTemperament(JsonNode? value)
    {
        var raw = Str(value);
        if (raw is null) return null;
        var word = raw.Trim().ToLowerInvariant();
        if (word == "honorable") word = "honourable";
        return CombatPartyTemperaments.Contains(word, StringComparer.Ordinal) ? word : null;
    }

    public static CardTemperament? GameCardTemperament(JsonObject? card)
    {
        if (card is null) return null;
        var current = ReadPartyTemperament(card.ContainsKey("temperament") ? card["temperament"] : null);
        var initial = ReadPartyTemperament(card.ContainsKey("temperamentInitial") ? card["temperamentInitial"] : null) ?? current;
        return current is not null && initial is not null ? new CardTemperament(current, initial) : null;
    }

    public static string PartyTemperamentFallback(string gameId, string name)
    {
        var allowed = CombatPartyTemperaments
            .Where(one => !NamedTemperaments.Contains(one) && one != "supportive" && one != "cowardly")
            .ToArray();
        var key = name.Trim().ToLowerInvariant();
        var hash = CombatAiHash($"party-temperament:{gameId}:{key}");
        return allowed[(int)(hash % (uint)allowed.Length)];
    }

    public static JsonObject WithKeptTemperament(JsonObject? hints, string temperament)
    {
        var output = hints is not null ? CloneObj(hints) : new JsonObject();
        output["temperament"] = temperament;
        output["kept"] = true;
        return output;
    }

    static IEnumerable<JsonObject> NamedCards(JsonArray cards) =>
        cards.OfType<JsonObject>().Where(card => Str(card["name"]) is string n && n.Trim().Length > 0);

    public static JsonObject? GameCardFor(IReadOnlyList<JsonObject> cards, string name)
    {
        if (HasExactNamedEntry(cards, name, card => Str(card["name"])))
            return FindNamedEntry(cards, name, card => Str(card["name"]));
        var variants = cards.Where(card => CharacterNamesMatch(Str(card["name"]) ?? "", name)).ToList();
        return variants.Count == 1 ? variants[0] : null;
    }

    public static JsonObject WithCardTemperament(JsonObject card, JsonNode? written, JsonObject? before = null)
    {
        var kept = GameCardTemperament(before);
        var current = ReadPartyTemperament(written) ?? kept?.Current;
        var rest = CloneObj(card);
        rest.Remove("temperament");
        rest.Remove("temperamentInitial");
        if (current is null) return rest;
        rest["temperament"] = current;
        rest["temperamentInitial"] = kept?.Initial ?? current;
        return rest;
    }

    public static KeepTemperamentsResult KeepPartyTemperaments(JsonArray party, JsonArray cards, string gameId)
    {
        var named = NamedCards(cards).ToList();
        var fresh = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        var output = new JsonArray();
        foreach (var node in party)
        {
            var member = node as JsonObject;
            if (member is null) { output.Add(Clone(node)); continue; }
            var name = Str(member["name"])?.Trim() ?? "";
            if (name.Length == 0) { output.Add(CloneObj(member)); continue; }
            var card = GameCardFor(named, name);
            if (card is null) { output.Add(CloneObj(member)); continue; }
            var cardName = Str(card["name"]) ?? "";
            var key = InventoryCore.NormalizeCharacterLookupName(cardName);
            var temperament = GameCardTemperament(card)?.Current;
            if (temperament is null)
            {
                if (!fresh.TryGetValue(key, out temperament))
                {
                    var hints = member["aiHints"] as JsonObject;
                    temperament = ReadPartyTemperament(hints?["temperament"])
                        ?? PartyTemperamentFallback(gameId, cardName);
                    fresh[key] = temperament;
                    order.Add(key);
                }
            }
            var keptMember = CloneObj(member);
            var keptHints = WithKeptTemperament(member["aiHints"] as JsonObject, temperament);
            keptMember["aiHints"] = keptHints;
            output.Add(keptMember);
        }
        return new KeepTemperamentsResult { Party = output, Fresh = fresh, FreshOrder = order };
    }

    public static CardsFreshResult CardsWithFreshTemperaments(JsonArray cards, IReadOnlyDictionary<string, string> fresh)
    {
        var changed = false;
        var output = new JsonArray();
        foreach (var node in cards)
        {
            if (node is not JsonObject card)
            {
                output.Add(Clone(node));
                continue;
            }
            var name = Str(card["name"]);
            if (name is null || GameCardTemperament(card) is not null)
            {
                output.Add(CloneObj(card));
                continue;
            }
            if (!fresh.TryGetValue(InventoryCore.NormalizeCharacterLookupName(name), out var temperament))
            {
                output.Add(CloneObj(card));
                continue;
            }
            changed = true;
            var next = CloneObj(card);
            next["temperament"] = temperament;
            next["temperamentInitial"] = temperament;
            output.Add(next);
        }
        return new CardsFreshResult(output, changed);
    }
}
