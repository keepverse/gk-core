using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Characters;

public sealed class MergeRecruitResult
{
    public JsonObject Patch { get; init; } = new();
    public List<string> MergedChatCharacterIds { get; init; } = new();
    public bool Added { get; init; }
}

public sealed class RemoveMemberResult
{
    public JsonObject Patch { get; init; } = new();
    public List<string> MergedChatCharacterIds { get; init; } = new();
}

/// <summary>
/// Party roster/card metadata helpers from snapshot <c>game-party-roster.ts</c>,
/// <c>game-party-cards.ts</c> fallback card and <c>experience-companions.service.ts</c>
/// pure party name/size helpers (W10 T10.2d). DB storage adapters remain host.
/// </summary>
public static class PartyRosterCore
{
    static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    { "a", "an", "the", "il", "la", "le", "el", "los", "las", "de", "del", "della", "da", "di", "du", "der", "van", "von" };

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string Lookup(string value) => InventoryCore.NormalizeCharacterLookupName(value);

    static List<string> NameTokens(string value)
    {
        var normalized = Lookup(value);
        if (normalized.Length == 0) return new List<string>();
        return normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length > 0)
            .Where(token => token.Length > 2 || token.Any(char.IsDigit))
            .Where(token => !StopWords.Contains(token))
            .ToList();
    }

    public static bool CharacterNamesLikelyMatch(string leftName, string rightName)
    {
        var leftNormalized = Lookup(leftName);
        var rightNormalized = Lookup(rightName);
        if (leftNormalized.Length == 0 || rightNormalized.Length == 0) return false;
        if (leftNormalized == rightNormalized) return true;
        if (leftNormalized.Length >= 3 && (" " + rightNormalized + " ").Contains(" " + leftNormalized + " ", StringComparison.Ordinal))
            return true;
        if (rightNormalized.Length >= 3 && (" " + leftNormalized + " ").Contains(" " + rightNormalized + " ", StringComparison.Ordinal))
            return true;
        var leftTokens = NameTokens(leftName);
        var rightTokens = NameTokens(rightName);
        if (leftTokens.Count == 0 || rightTokens.Count == 0) return false;
        var smaller = leftTokens.Count <= rightTokens.Count ? leftTokens : rightTokens;
        var larger = leftTokens.Count <= rightTokens.Count ? rightTokens : leftTokens;
        return smaller.All(larger.Contains);
    }

    public static int FindExistingGameCharacterCardIndex(JsonArray currentCards, string characterName)
    {
        var normalizedName = Lookup(characterName);
        for (var i = 0; i < currentCards.Count; i++)
            if (currentCards[i] is JsonObject card && Str(card["name"]) is string name && Lookup(name) == normalizedName)
                return i;
        var matches = new List<int>();
        for (var i = 0; i < currentCards.Count; i++)
            if (currentCards[i] is JsonObject card && Str(card["name"]) is string name && CharacterNamesLikelyMatch(name, characterName))
                matches.Add(i);
        return matches.Count == 1 ? matches[0] : -1;
    }

    static string EncodeUriComponent(string value)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            var ch = (char)b;
            if (ch >= 'A' && ch <= 'Z' || ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9'
                || "-_.!~*'()".Contains(ch)) sb.Append(ch);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static string BuildPartyNpcId(string name)
    {
        var legacy = Regex.Replace(name.Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        var encoded = EncodeUriComponent(name.Trim().ToLowerInvariant())
            .Replace("%", "");
        encoded = Regex.Replace(encoded, "[^a-z0-9]+", "-").Trim('-');
        return "npc:" + (legacy.Length > 0 ? legacy : encoded.Length > 0 ? encoded : "unknown");
    }

    public static bool IsPartyNpcId(string id) => id.StartsWith("npc:", StringComparison.Ordinal);

    public static List<string> GetStoredPartyCharacterIds(JsonObject meta, JsonObject? setupConfig, IEnumerable<string>? chatCharacterIds)
    {
        var output = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (meta.ContainsKey("gamePartyCharacterIds") && meta["gamePartyCharacterIds"] is JsonArray stored)
        {
            foreach (var node in stored)
            {
                var id = Str(node);
                if (id is null || id.Trim().Length == 0) continue;
                if (seen.Add(id)) output.Add(id);
            }
            return output;
        }
        var setupIds = setupConfig is not null && setupConfig.ContainsKey("partyCharacterIds") && setupConfig["partyCharacterIds"] is JsonArray arr ? arr : new JsonArray();
        foreach (var node in setupIds)
        {
            var id = Str(node);
            if (id is null) continue;
            if (seen.Add(id)) output.Add(id);
        }
        if (chatCharacterIds is not null)
            foreach (var id in chatCharacterIds)
                if (seen.Add(id)) output.Add(id);
        return output;
    }

    public static List<string> ReconcileGamePartyCharacterIds(JsonObject meta, JsonObject? setupConfig, IEnumerable<string>? chatCharacterIds)
    {
        var stored = GetStoredPartyCharacterIds(meta, setupConfig, chatCharacterIds);
        var npcIds = stored.Where(IsPartyNpcId).ToList();
        var chat = chatCharacterIds?.ToList() ?? new List<string>();
        var library = chat.Count > 0 ? chat : stored.Where(id => !IsPartyNpcId(id)).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var output = new List<string>();
        foreach (var id in library.Concat(npcIds))
            if (seen.Add(id)) output.Add(id);
        return output;
    }

    public static JsonObject SyncSetupConfigPartyIds(JsonObject setupConfig, IEnumerable<string> partyCharacterIds)
    {
        var output = CloneObj(setupConfig);
        output["partyCharacterIds"] = Strings(partyCharacterIds);
        return output;
    }

    static JsonArray Strings(IEnumerable<string> values) =>
        new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    static string? TrimmedString(JsonNode? node)
    {
        var s = Str(node);
        return s is not null && s.Trim().Length > 0 ? s.Trim() : null;
    }

    public static JsonObject BuildFallbackGameCharacterCard(JsonObject characterData, string characterName)
    {
        var description = TrimmedString(characterData["description"])
            ?? TrimmedString(characterData["personality"])
            ?? $"{characterName} joins the party.";
        var ext = characterData["extensions"] as JsonObject;
        var appearance = TrimmedString(ext?["appearance"]) ?? TrimmedString(characterData["appearance"]) ?? "";
        var backstory = TrimmedString(ext?["backstory"]) ?? TrimmedString(characterData["backstory"]) ?? "";
        var extra = new JsonObject();
        if (appearance.Length > 0) extra["appearance"] = appearance;
        if (backstory.Length > 0) extra["backstory"] = backstory;
        return new JsonObject
        {
            ["name"] = characterName,
            ["shortDescription"] = description,
            ["class"] = "Companion",
            ["abilities"] = new JsonArray(),
            ["strengths"] = new JsonArray(),
            ["weaknesses"] = new JsonArray(),
            ["extra"] = extra,
        };
    }

    public static MergeRecruitResult MergeRecruitIntoGameMetadata(JsonObject input)
    {
        var current = input["current"] as JsonObject ?? new JsonObject();
        var recruitId = Str(input["recruitId"]) ?? "";
        var recruitName = Str(input["recruitName"]) ?? "";
        var nextCard = input["nextCard"] as JsonObject ?? new JsonObject();
        double existingCardIndex = input["existingCardIndex"] is JsonValue iv && iv.TryGetValue<double>(out var eci) ? eci : -1;
        var fallbackSetup = input["fallbackSetupConfig"] as JsonObject ?? new JsonObject();
        var chatIds = (input["chatCharacterIds"] as JsonArray)?.Select(Str).Where(x => x is not null).Select(x => x!).ToList() ?? new List<string>();
        var npcToTrack = input["npcToTrack"] as JsonObject;

        var freshSetup = current["gameSetupConfig"] is JsonObject candSetup && candSetup is not null ? candSetup : fallbackSetup;
        var freshCards = current["gameCharacterCards"] as JsonArray ?? new JsonArray();
        var freshPartyIds = GetStoredPartyCharacterIds(current, freshSetup, chatIds);
        var freshNpcs = current["gameNpcs"] as JsonArray ?? new JsonArray();

        var already = freshPartyIds.Contains(recruitId, StringComparer.Ordinal);
        var mergedParty = already ? freshPartyIds : freshPartyIds.Concat(new[] { recruitId }).ToList();
        var freshExistingIndex = FindExistingGameCharacterCardIndex(freshCards, recruitName);
        var mergedCards = new List<JsonObject>();
        foreach (var node in freshCards)
            if (node is JsonObject card) mergedCards.Add(card);
        if (existingCardIndex < 0)
        {
            if (freshExistingIndex >= 0) mergedCards[freshExistingIndex] = CloneObj(nextCard);
            else mergedCards.Add(CloneObj(nextCard));
        }

        var patch = new JsonObject
        {
            ["gameSetupConfig"] = SyncSetupConfigPartyIds(freshSetup, mergedParty),
            ["gamePartyCharacterIds"] = Strings(mergedParty),
            ["gameCharacterCards"] = new JsonArray(mergedCards.Select(c => (JsonNode?)CloneObj(c)).ToArray()),
        };
        if (npcToTrack is not null)
        {
            var dup = freshNpcs.OfType<JsonObject>().Any(npc =>
            {
                var npcName = Str(npc["name"]) ?? "";
                var trackName = Str(npcToTrack["name"]) ?? "";
                return Lookup(npcName) == Lookup(trackName) || BuildPartyNpcId(npcName) == BuildPartyNpcId(trackName);
            });
            if (!dup)
            {
                var list = new JsonArray();
                foreach (var node in freshNpcs) list.Add(Clone(node));
                list.Add(CloneObj(npcToTrack));
                patch["gameNpcs"] = list;
            }
        }
        return new MergeRecruitResult
        {
            Patch = patch,
            MergedChatCharacterIds = mergedParty.Where(id => !IsPartyNpcId(id)).ToList(),
            Added = !already,
        };
    }

    public static RemoveMemberResult RemoveMemberFromGameMetadata(JsonObject input)
    {
        var current = input["current"] as JsonObject ?? new JsonObject();
        var removedId = Str(input["removedId"]) ?? "";
        var fallbackSetup = input["fallbackSetupConfig"] as JsonObject ?? new JsonObject();
        var chatIds = (input["chatCharacterIds"] as JsonArray)?.Select(Str).Where(x => x is not null).Select(x => x!).ToList() ?? new List<string>();
        var freshSetup = current["gameSetupConfig"] is JsonObject candSetup && candSetup is not null ? candSetup : fallbackSetup;
        var freshPartyIds = GetStoredPartyCharacterIds(current, freshSetup, chatIds);
        var mergedParty = freshPartyIds.Where(id => id != removedId).ToList();
        return new RemoveMemberResult
        {
            Patch = new JsonObject
            {
                ["gameSetupConfig"] = SyncSetupConfigPartyIds(freshSetup, mergedParty),
                ["gamePartyCharacterIds"] = Strings(mergedParty),
            },
            MergedChatCharacterIds = mergedParty.Where(id => !IsPartyNpcId(id)).ToList(),
        };
    }

    public static JsonArray StoryPartyNames(JsonObject meta)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (meta["gamePartyCharacterIds"] is JsonArray idArray)
            foreach (var node in idArray)
                if (Str(node) is string s) ids.Add(s);
        var output = new JsonArray();
        if (meta["gameNpcs"] is JsonArray npcs)
            foreach (var node in npcs.OfType<JsonObject>())
                if (Str(node["name"]) is string name && ids.Contains(BuildPartyNpcId(name)))
                    output.Add(name);
        return output;
    }

    public static int GamePartySize(JsonObject meta, HashSet<string>? noncombatants = null)
    {
        var ids = new JsonArray();
        if (meta["gamePartyCharacterIds"] is JsonArray arr) ids = arr;
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in ids)
        {
            if (Str(node) is string id && !(noncombatants is not null && noncombatants.Contains(id)))
                unique.Add(id);
        }
        return 1 + unique.Count;
    }
}
