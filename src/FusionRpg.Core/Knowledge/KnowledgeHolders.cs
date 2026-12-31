using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Core.Checkpoint;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Knowledge;

public sealed class SettingRoleEvidence
{
    public string? Id { get; set; }
    public string? Value { get; set; }
    public string? Kind { get; set; }
    public bool? Secret { get; set; }
    public bool? Hidden { get; set; }
    public string? Visibility { get; set; }
    public bool? Private { get; set; }
}

public sealed class SettingRole
{
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    public string? Place { get; set; }
    public IReadOnlyList<string>? Aliases { get; set; }
    public IReadOnlyList<SettingRoleEvidence>? Evidence { get; set; }
    public string? Device { get; set; }
    public bool? Known { get; set; }
}

public sealed class SettingData
{
    public IReadOnlyList<SettingRole> Roles { get; set; } = Array.Empty<SettingRole>();
}

public sealed class NpcInfo
{
    public string Id { get; set; } = "";
    public string? Name { get; set; }
    public string? WorldId { get; set; }
    public IReadOnlyList<string>? Aliases { get; set; }
    public string? Location { get; set; }
    public string? PlaceId { get; set; }
    public string? RegionId { get; set; }
    public bool? Dead { get; set; }
    public bool? Hidden { get; set; }
}

public sealed class KnowledgePresenceView
{
    public string? HolderId { get; set; }
    public string? AgentId { get; set; }
    public string? PlaceId { get; set; }
    public bool? Present { get; set; }
    public bool? Remote { get; set; }
    public bool? Confirmed { get; set; }
    public string? Channel { get; set; }
    public double? SinceDay { get; set; }
    public double? LastSeenDay { get; set; }
    public string? LastSeenPlaceId { get; set; }

    public KnowledgePresenceView Clone()
    {
        var copy = (KnowledgePresenceView)MemberwiseClone();
        copy.HolderId = HolderId;
        copy.AgentId = AgentId;
        copy.PlaceId = PlaceId;
        copy.Present = Present;
        copy.Remote = Remote;
        copy.Confirmed = Confirmed;
        copy.Channel = Channel;
        copy.SinceDay = SinceDay;
        copy.LastSeenDay = LastSeenDay;
        copy.LastSeenPlaceId = LastSeenPlaceId;
        return copy;
    }
}

public sealed record HolderResolveResult(bool Ok, string? HolderId = null, SettingRole? Role = null, NpcInfo? Npc = null, string? Code = null);

public sealed record IndexedRoles(IReadOnlyList<SettingRole> Roles, IReadOnlyDictionary<string, string> NameMap, IReadOnlyDictionary<string, string> IdMap);

/// <summary>
/// Pure knowledge holder / definition / baseline helpers from snapshot
/// <c>shared/features/ext/ids.ts</c> (stable role ids, fact ref keys) and
/// <c>services/game/ext/knowledge.service.ts</c> (W8 T8.2g-2b, U3). Golden vectors
/// executed from snapshot TS under Node 25. DB/ledger I/O stays host-side.
/// </summary>
public static class KnowledgeHolders
{
    public const int KnowledgePromptMax = 300;

    static string Keys(string value) => value.Normalize(NormalizationForm.FormC).Trim().ToLowerInvariant();

    static string NpcHolder(string id) => id.StartsWith("npc:", StringComparison.Ordinal) ? id : "npc:" + id;

    static uint SimpleHash(string text)
    {
        unchecked
        {
            uint hash = 0x811c9dc5;
            foreach (char ch in text)
            {
                hash ^= ch;
                hash *= 0x01000193;
            }
            return hash;
        }
    }

    public static string StableSettingRoleId(string? id, string name, string? place)
    {
        if (!string.IsNullOrEmpty(id) && id.Trim().Length > 0) return id.Trim();
        var material = $"{place ?? ""}|{name.Normalize(NormalizationForm.FormC).Trim().ToLowerInvariant()}";
        return $"role-{SimpleHash(material).ToString("x8", CultureInfo.InvariantCulture)}";
    }

    public static IndexedRoles IndexStableSettingRoles(IReadOnlyList<SettingRole> roles)
    {
        var nameMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var idMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var next = new List<SettingRole>();
        foreach (var role in roles)
        {
            var id = StableSettingRoleId(role.Id, role.Name, role.Place);
            var indexed = new SettingRole
            {
                Id = id,
                Name = role.Name,
                Place = role.Place,
                Aliases = role.Aliases,
                Evidence = role.Evidence,
                Device = role.Device,
                Known = role.Known,
            };
            idMap[id] = role.Name;
            var names = new List<string?> { role.Name };
            if (role.Aliases is not null) names.AddRange(role.Aliases);
            foreach (var rawName in names)
            {
                var key = (rawName ?? "").Normalize(NormalizationForm.FormC).Trim().ToLowerInvariant();
                if (key.Length == 0) continue;
                if (nameMap.TryGetValue(key, out var existing))
                    nameMap[key] = existing.Length > 0 && existing != id ? "" : id;
                else
                    nameMap[key] = id;
            }
            next.Add(indexed);
        }
        foreach (var key in nameMap.Where(p => p.Value.Length == 0).Select(p => p.Key).ToList())
            nameMap.Remove(key);
        return new IndexedRoles(next, nameMap, idMap);
    }

    public static string FactRefKey(string factId, string? factSource) =>
        !string.IsNullOrEmpty(factSource) ? $"{factSource}:{factId}" : factId;

    public static string SettingRoleHolder(SettingRole role)
    {
        var id = role.Id ?? StableSettingRoleId(role.Id, role.Name, role.Place);
        return NpcHolder(id);
    }

    public static string SceneContentHash(string text) => Sha256Hex.Of(text);

    static (string Stance, string Via)? LegacyStance(string? kind) => kind switch
    {
        "observation" => ("knows", "seen"),
        "rumor" => ("believes", "heard"),
        "belief" => ("believes", "inferred"),
        _ => null,
    };

    static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static bool? Bool(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return null;
    }

    static string? AsFactSource(string? value) =>
        value is "story" or "studioFacts" or "settingEvidence" or "prose" or "worldgen" ? value : null;

    static IReadOnlyList<string> StringList(JsonNode? node)
    {
        if (node is not JsonArray array) return Array.Empty<string>();
        return array.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).Where(s => s is not null).Select(s => s!).ToList();
    }

    public static IReadOnlyList<NpcInfo> NpcsFromMeta(JsonObject? meta)
    {
        var output = new List<NpcInfo>();
        if (meta?["gameNpcs"] is not JsonArray array) return output;
        foreach (var item in array)
        {
            if (item is not JsonObject npc) continue;
            var id = Str(npc["id"]);
            if (string.IsNullOrEmpty(id)) continue;
            output.Add(new NpcInfo
            {
                Id = id!,
                Name = Str(npc["name"]),
                WorldId = Str(npc["worldId"]),
                Aliases = npc["aliases"] is JsonArray ? StringList(npc["aliases"]) : null,
                Location = Str(npc["location"]),
                PlaceId = Str(npc["placeId"]),
                RegionId = Str(npc["regionId"]),
                Dead = Bool(npc["dead"]),
                Hidden = Bool(npc["hidden"]),
            });
        }
        return output;
    }

    static bool IsSecretRow(JsonObject raw) =>
        Bool(raw["secret"]) == true || Bool(raw["hidden"]) == true || Str(raw["visibility"]) == "secret"
        || Bool(raw["private"]) == true || Bool(raw["gmOnly"]) == true;

    static KnowledgeSourceRef ParseSourceRef(JsonObject raw) => new()
    {
        ChatId = Str(raw["chatId"]) ?? "",
        MessageId = Str(raw["messageId"]) ?? "",
        SwipeIndex = Num(raw["swipeIndex"]) is double sw ? (long)sw : 0,
        Owner = Str(raw["owner"]) ?? "",
        EventId = Str(raw["eventId"]),
        EffectId = Str(raw["effectId"]),
        Revision = Num(raw["revision"]) ?? 0,
        ContentHash = Str(raw["contentHash"]),
    };

    public static IReadOnlyList<KnowledgeFactDefinition> BuildFactDefinitions(JsonObject meta, SettingData? setting)
    {
        var definitions = new List<KnowledgeFactDefinition>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var factExtension = CheckpointMetadata.IsExtensionEnabled(meta, "FACT");

        void Push(KnowledgeFactDefinition definition)
        {
            if (string.IsNullOrEmpty(definition.Id)) return;
            var key = FactRefKey(definition.Id, definition.Source);
            if (!seen.Add(key)) return;
            if (factExtension && (LegacyStance(definition.Kind) is not null || definition.Kind == "truth"))
                definition.Kind = "fact";
            definitions.Add(definition);
        }

        if (meta["gameStory"] is JsonObject story && story["knowledge"] is JsonArray storyKnowledge)
        {
            foreach (var rawNode in storyKnowledge)
            {
                if (rawNode is not JsonObject raw) continue;
                var rawId = Str(raw["id"]);
                if (string.IsNullOrEmpty(rawId) || rawId.Trim().Length == 0) continue;
                var definition = new KnowledgeFactDefinition
                {
                    Id = rawId.Trim(),
                    Source = "story",
                    Text = Str(raw["text"]) ?? "",
                    Kind = "fact",
                    Person = Str(raw["person"]),
                };
                if (Bool(raw["secret"]) == true || Bool(raw["hidden"]) == true || Str(raw["visibility"]) == "secret"
                    || Bool(raw["private"]) == true) definition.Secret = true;
                Push(definition);
            }
        }

        if (meta["gameStudioFacts"] is JsonArray studioFacts)
        {
            foreach (var rawNode in studioFacts)
            {
                if (rawNode is not JsonObject raw) continue;
                var rawId = Str(raw["id"]);
                if (string.IsNullOrEmpty(rawId) || rawId.Trim().Length == 0) continue;
                var definition = new KnowledgeFactDefinition
                {
                    Id = rawId.Trim(),
                    Source = "studioFacts",
                    Text = Str(raw["value"]) ?? "",
                    Kind = Str(raw["kind"]) ?? "truth",
                    Site = Str(raw["site"]),
                    Person = Str(raw["person"]),
                    OccurredAtMinute = Num(raw["occurredAtMinute"]),
                    Binding = raw["binding"] is JsonObject binding ? JsonNode.Parse(binding.ToJsonString()) : null,
                    Anchor = raw["anchor"] is JsonObject anchor ? JsonNode.Parse(anchor.ToJsonString())!.AsObject() : null,
                };
                if (Bool(raw["secret"]) == true || Bool(raw["hidden"]) == true || Str(raw["visibility"]) == "secret"
                    || Bool(raw["gmOnly"]) == true) definition.Secret = true;
                Push(definition);
            }
        }

        foreach (var role in setting?.Roles ?? Array.Empty<SettingRole>())
        {
            foreach (var evidence in role.Evidence ?? Array.Empty<SettingRoleEvidence>())
            {
                if (evidence is null || string.IsNullOrEmpty(evidence.Id) || evidence.Id.Trim().Length == 0) continue;
                var definition = new KnowledgeFactDefinition
                {
                    Id = evidence.Id.Trim(),
                    Source = "settingEvidence",
                    Text = evidence.Value ?? "",
                    Kind = evidence.Kind,
                };
                if (evidence.Secret == true || evidence.Hidden == true || evidence.Visibility == "secret"
                    || evidence.Private == true) definition.Secret = true;
                Push(definition);
            }
        }

        if (meta["gameKnownFacts"] is JsonArray knownFacts)
        {
            foreach (var rawNode in knownFacts)
            {
                if (rawNode is not JsonObject raw) continue;
                var id = Str(raw["id"]) is { } rawId ? rawId : Str(raw["factId"]) ?? "";
                if (id.Trim().Length == 0) continue;
                var declared = Str(raw["source"]) ?? Str(raw["factSource"]) ?? "prose";
                var source = AsFactSource(declared) ?? "prose";
                var definition = new KnowledgeFactDefinition
                {
                    Id = id.Trim(),
                    Source = source,
                    Text = Str(raw["text"]) ?? Str(raw["value"]) ?? "",
                    Kind = Str(raw["kind"]) ?? "fact",
                    Site = Str(raw["site"]),
                    Person = Str(raw["person"]),
                    OccurredAtMinute = Num(raw["occurredAtMinute"]),
                    Binding = raw["binding"] is JsonObject binding ? JsonNode.Parse(binding.ToJsonString()) : null,
                    Revision = Num(raw["revision"]),
                    DerivedBy = Str(raw["derivedBy"]),
                    OriginRef = raw["originRef"] is JsonObject originRef ? ParseSourceRef(originRef) : null,
                };
                if (IsSecretRow(raw)) definition.Secret = true;
                Push(definition);
            }
        }
        return definitions;
    }

    public static IReadOnlyList<KnowledgeEntry> SettingBaselineEntries(
        SettingData? setting,
        IReadOnlyList<KnowledgeFactDefinition> definitions,
        string chatId,
        JsonObject? meta = null)
    {
        var npcs = NpcsFromMeta(meta);
        var output = new List<KnowledgeEntry>();
        double ordinal = 0;
        var migrate = meta is not null && CheckpointMetadata.IsExtensionEnabled(meta, "FACT");

        if (migrate && meta!["gameStudioFacts"] is JsonArray studioFacts)
        {
            foreach (var rowNode in studioFacts)
            {
                if (rowNode is not JsonObject row) continue;
                var rawId = Str(row["id"]);
                if (string.IsNullOrEmpty(rawId) || rawId.Trim().Length == 0) continue;
                var id = rawId.Trim();
                var known = StringList(row["known"]).Where(k => k.Trim().Length > 0).ToList();
                var evidence = LegacyStance(Str(row["kind"])) ?? (known.Count > 0 ? ("knows", "read") : null);
                if (evidence is null || !KnowledgeCore.ResolveKnowledgeFact(definitions, id, "studioFacts").Ok) continue;
                var requested = known.Count > 0 ? known : new List<string> { "party" };
                var holderOrder = new List<string>();
                var holderSet = new HashSet<string>(StringComparer.Ordinal);
                foreach (var holder in requested)
                {
                    string mapped;
                    if (holder is "*" or "party" or "player") mapped = "party";
                    else if (holder.StartsWith("npc:", StringComparison.Ordinal)) mapped = holder;
                    else
                    {
                        var role = (setting?.Roles ?? Array.Empty<SettingRole>()).FirstOrDefault(entry =>
                            new[] { entry.Id, entry.Name }
                                .Concat(entry.Aliases ?? Array.Empty<string>())
                                .Where(name => !string.IsNullOrEmpty(name))
                                .Any(name => Keys(name!) == Keys(holder)));
                        mapped = role is not null ? SettingRoleHolder(role) : "npc:" + holder;
                    }
                    if (holderSet.Add(mapped)) holderOrder.Add(mapped);
                }
                foreach (var holderId in holderOrder)
                {
                    var eventId = $"open:{chatId}:{holderId}:studioFacts:{id}";
                    output.Add(new KnowledgeEntry
                    {
                        EventId = eventId,
                        HolderId = holderId,
                        FactId = id,
                        FactSource = "studioFacts",
                        Stance = evidence.Value.Stance,
                        Via = evidence.Value.Via,
                        SourceRef = new KnowledgeSourceRef
                        {
                            ChatId = chatId, MessageId = "", SwipeIndex = 0, Owner = "studio", EventId = eventId, Revision = 0,
                        },
                        Ordinal = ordinal++,
                    });
                }
            }
        }

        foreach (var role in setting?.Roles ?? Array.Empty<SettingRole>())
        {
            var names = new List<string> { Keys(role.Name) };
            if (role.Aliases is not null) names.AddRange(role.Aliases.Select(Keys));
            names = names.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            var tracked = npcs.Where(npc => names.Contains(Keys(npc.Name ?? ""))).ToList();
            var holderId = tracked.Count == 1 ? NpcHolder(tracked[0].Id) : SettingRoleHolder(role);
            foreach (var evidence in role.Evidence ?? Array.Empty<SettingRoleEvidence>())
            {
                if (evidence is null || string.IsNullOrEmpty(evidence.Id)) continue;
                var resolved = KnowledgeCore.ResolveKnowledgeFact(definitions, evidence.Id, "settingEvidence");
                if (!resolved.Ok) continue;
                if (migrate && evidence.Kind == "truth") continue;
                var migrated = migrate ? LegacyStance(evidence.Kind) : null;
                var secret = resolved.Definition!.Secret == true;
                if (evidence.Secret == true || evidence.Hidden == true) resolved.Definition.Secret = true;
                var eventId = $"open:{chatId}:{holderId}:{evidence.Id}";
                output.Add(new KnowledgeEntry
                {
                    EventId = eventId,
                    HolderId = holderId,
                    FactId = evidence.Id,
                    FactSource = "settingEvidence",
                    Stance = migrated?.Stance ?? (evidence.Kind == "belief" ? "believes" : "knows"),
                    Via = migrated?.Via ?? "seen",
                    SourceRef = new KnowledgeSourceRef
                    {
                        ChatId = chatId, MessageId = "", SwipeIndex = 0, Owner = "studio", EventId = eventId, Revision = 0,
                    },
                    Ordinal = ordinal++,
                    Anchor = secret ? new KnowledgeAnchor("", 0) : null,
                });
            }
        }
        return output;
    }

    public static IReadOnlyList<KnowledgeEntry> ParseEntryRows(string state)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(state);
        }
        catch
        {
            return Array.Empty<KnowledgeEntry>();
        }
        if (parsed is not JsonObject row) return Array.Empty<KnowledgeEntry>();
        var raw = row["events"] is JsonArray events ? events : row["entries"] is JsonArray entries ? entries : new JsonArray();
        var output = new List<KnowledgeEntry>();
        foreach (var item in raw)
        {
            if (item is not JsonObject entry) continue;
            if (Str(entry["eventId"]) is null || Str(entry["holderId"]) is null || Str(entry["factId"]) is null
                || Str(entry["via"]) is null || Str(entry["stance"]) is null || entry["sourceRef"] is not JsonObject sourceRef)
                continue;
            var parsedEntry = new KnowledgeEntry
            {
                EventId = Str(entry["eventId"])!,
                HolderId = Str(entry["holderId"])!,
                FactId = Str(entry["factId"])!,
                FactSource = Str(entry["factSource"]),
                Stance = Str(entry["stance"])!,
                Via = Str(entry["via"])!,
                FromHolderId = Str(entry["fromHolderId"]),
                AtMinute = Num(entry["atMinute"]),
                ToldAtMinute = Num(entry["toldAtMinute"]),
                SourceRef = ParseSourceRef(sourceRef),
                Ordinal = Num(entry["ordinal"]),
                DerivedBy = Str(entry["derivedBy"]),
                Mention = Str(entry["mention"]),
            };
            if (entry["anchor"] is JsonObject anchor)
                parsedEntry.Anchor = new KnowledgeAnchor(Str(anchor["messageId"]) ?? "", Num(anchor["swipeIndex"]) is double sw ? (long)sw : 0);
            if (entry["ripening"] is JsonObject ripening && Num(ripening["untilMinute"]) is double until)
                parsedEntry.Ripening = new KnowledgeRipening(until, Str(ripening["receiptId"]) ?? "");
            output.Add(parsedEntry);
        }
        return output;
    }

    public static IReadOnlyList<string> ActionKeysForKnowledge(KnowledgeState state, bool requireKnowledge = true)
    {
        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in KnowledgeCore.HolderKnowledge(state, "pc", "player").Facts)
        {
            if (fact.Stance == "denies" || (requireKnowledge && fact.Stance != "knows")) continue;
            var resolved = KnowledgeCore.ResolveKnowledgeFact(state.Definitions, fact.FactId, fact.FactSource);
            if (!resolved.Ok) continue;
            var key = FactRefKey(fact.FactId, resolved.Definition!.Source);
            if (seen.Add(key)) keys.Add(key);
            if (KnowledgeCore.ResolveKnowledgeFact(state.Definitions, fact.FactId).Ok && seen.Add(fact.FactId))
                keys.Add(fact.FactId);
        }
        return keys;
    }

    public static KnowledgeView HolderKnowledgeFor(KnowledgeState state, string holderId, string view = "actor") =>
        KnowledgeCore.HolderKnowledge(state, holderId, view);

    public static string ClueBoardFromState(KnowledgeState state, int maxChars = KnowledgePromptMax) =>
        KnowledgeCore.RenderClueBoard(state, maxChars);

    public static string KnowledgeBlockFor(KnowledgeState state, string holderId, string view = "actor", int maxChars = KnowledgePromptMax) =>
        KnowledgeCore.RenderKnowledgeBlock(KnowledgeCore.HolderKnowledge(state, holderId, view), maxChars);

    public sealed record PublicKnowledgeFact(string FactId, string? FactSource, string Stance, string Via, string? FromHolderId, string? Text);

    public static IReadOnlyList<PublicKnowledgeFact> PublicKnowledgeDto(KnowledgeState state)
    {
        var views = new[]
        {
            KnowledgeCore.HolderKnowledge(state, "pc", "player"),
            KnowledgeCore.HolderKnowledge(state, "party", "player"),
        };
        var facts = new List<PublicKnowledgeFact>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var view in views)
        {
            foreach (var fact in view.Facts)
            {
                var key = FactRefKey(fact.FactId, fact.FactSource);
                if (!seen.Add(key)) continue;
                facts.Add(new PublicKnowledgeFact(
                    fact.FactId,
                    string.IsNullOrEmpty(fact.FactSource) ? null : fact.FactSource,
                    fact.Stance,
                    fact.Via,
                    string.IsNullOrEmpty(fact.FromHolderId) ? null : fact.FromHolderId,
                    string.IsNullOrEmpty(fact.Text) ? null : fact.Text));
            }
        }
        return facts;
    }

    // ── buildKnowledgePresence (witness list from confirmed state only) ──────

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when Num(v) is double d => d != 0 && !double.IsNaN(d),
        _ => true,
    };

    static double? JsNum(JsonNode? node) => Num(node);

    static bool StrictNumberEquals(JsonNode? a, JsonNode? b)
    {
        if (a is null || b is null) return a is null && b is null;
        var na = JsNum(a);
        var nb = JsNum(b);
        return na is not null && nb is not null && na.Value == nb.Value;
    }

    static string? CurrentPlace(JsonObject? map)
    {
        if (map is null) return null;
        var position = map["partyPosition"];
        if (!Truthy(position)) return null;
        if (position is JsonValue pv && pv.TryGetValue<string>(out var posText))
        {
            if (map["nodes"] is JsonArray nodes)
            {
                foreach (var item in nodes)
                {
                    if (item is not JsonObject node) continue;
                    if (Str(node["id"]) == posText) return Str(node["label"]);
                }
            }
            return null;
        }
        if (position is JsonObject pos && map["cells"] is JsonArray cells)
        {
            foreach (var item in cells)
            {
                if (item is not JsonObject cell) continue;
                if (StrictNumberEquals(cell["x"], pos["x"]) && StrictNumberEquals(cell["y"], pos["y"]))
                    return Str(cell["label"]);
            }
        }
        return null;
    }

    /// <summary><c>scenePlace(meta)</c> from snapshot knowledge.service.ts.</summary>
    public static string ScenePlace(JsonObject meta)
    {
        var map = meta["gameMap"] as JsonObject;
        var label = CurrentPlace(map);
        var regionOrPlace = Truthy(meta["gameWorldRegions"]) || Truthy(meta["gameWorldPlaceId"]);
        var first = regionOrPlace ? Places.HerePlaceId(meta) : label;
        if (!string.IsNullOrEmpty(first)) return first!;
        var here = Places.HerePlaceId(meta);
        return here ?? "";
    }

    static bool Unavailable(JsonObject meta, NpcInfo npc)
    {
        var region = (meta["gameWorldRegions"] as JsonObject)?["current"] is JsonObject cur ? Str(cur["regionId"]) : null;
        return Truthy(JsonValue.Create(npc.Dead == true)) || Truthy(JsonValue.Create(npc.Hidden == true))
            || (!string.IsNullOrEmpty(npc.RegionId) && npc.RegionId != region);
    }

    static void CopyPresenceFields(KnowledgePresenceView target, KnowledgePresenceView source)
    {
        if (source.HolderId is not null) target.HolderId = source.HolderId;
        if (source.AgentId is not null) target.AgentId = source.AgentId;
        if (source.PlaceId is not null) target.PlaceId = source.PlaceId;
        if (source.Present is not null) target.Present = source.Present;
        if (source.Remote is not null) target.Remote = source.Remote;
        if (source.Confirmed is not null) target.Confirmed = source.Confirmed;
        if (source.Channel is not null) target.Channel = source.Channel;
        if (source.SinceDay is not null) target.SinceDay = source.SinceDay;
        if (source.LastSeenDay is not null) target.LastSeenDay = source.LastSeenDay;
        if (source.LastSeenPlaceId is not null) target.LastSeenPlaceId = source.LastSeenPlaceId;
    }

    /// <summary>
    /// Filtered PresenceView list from confirmed state only: party's current place, setting
    /// roles at declared places, tracked GameNpcs at last confirmed location; remote roles
    /// stay unconfirmed unless a real device event exists. Names in prose never add witnesses.
    /// </summary>
    public static IReadOnlyList<KnowledgePresenceView> BuildKnowledgePresence(JsonObject meta, SettingData? setting)
    {
        var output = new List<KnowledgePresenceView>();
        void Push(KnowledgePresenceView view)
        {
            var holder = (view.HolderId ?? view.AgentId ?? "").Trim();
            if (holder.Length == 0) return;
            var existing = output.FirstOrDefault(item => (item.HolderId ?? item.AgentId) == holder);
            if (existing is not null)
            {
                if (existing.Present == false && view.Present != false)
                {
                    CopyPresenceFields(existing, view);
                    existing.HolderId = holder;
                }
                return;
            }
            var copy = view.Clone();
            copy.HolderId = holder;
            output.Add(copy);
        }

        var partyPlace = ScenePlace(meta);
        if (partyPlace.Length > 0 && !Truthy(meta["gameTransitStop"]))
        {
            Push(new KnowledgePresenceView { HolderId = "pc", PlaceId = partyPlace, Present = true, Confirmed = true, Channel = "scene" });
            Push(new KnowledgePresenceView { HolderId = "party", PlaceId = partyPlace, Present = true, Confirmed = true, Channel = "scene" });
        }

        var npcs = NpcsFromMeta(meta);
        var matchedNpcIds = new HashSet<string>(StringComparer.Ordinal);
        if (setting?.Roles is not null)
        {
            var indexed = IndexStableSettingRoles(setting.Roles);
            foreach (var role in indexed.Roles)
            {
                var names = new List<string> { Keys(role.Name) };
                if (role.Aliases is not null) names.AddRange(role.Aliases.Select(Keys));
                names = names.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
                var tracked = npcs.Where(npc => names.Contains(Keys(npc.Name ?? ""))).ToList();
                var holderId = tracked.Count == 1 ? NpcHolder(tracked[0].Id) : SettingRoleHolder(role);
                if (tracked.Count == 1 && tracked[0].Id.Length > 0) matchedNpcIds.Add(tracked[0].Id);
                var npc = tracked.Count == 1 ? tracked[0] : null;
                if (tracked.Count > 1 || (npc is not null && Unavailable(meta, npc))) continue;
                var place = !string.IsNullOrEmpty(npc?.PlaceId) ? npc!.PlaceId
                    : !string.IsNullOrEmpty(npc?.Location) ? npc!.Location
                    : !string.IsNullOrEmpty(role.Place) ? role.Place
                    : "";
                if (!string.IsNullOrEmpty(place))
                {
                    Push(new KnowledgePresenceView
                    {
                        HolderId = holderId, PlaceId = place, Present = true, Confirmed = true, Channel = "setting",
                    });
                }
                else if (!string.IsNullOrEmpty(role.Device))
                {
                    Push(new KnowledgePresenceView
                    {
                        HolderId = holderId, Present = false, Remote = true, Confirmed = false, Channel = "device",
                    });
                }
            }
        }

        foreach (var npc in npcs)
        {
            if (npc.Id.Length == 0 || matchedNpcIds.Contains(npc.Id) || Unavailable(meta, npc)) continue;
            var place = !string.IsNullOrEmpty(npc.PlaceId) ? npc.PlaceId : npc.Location ?? "";
            if (string.IsNullOrEmpty(place)) continue;
            Push(new KnowledgePresenceView
            {
                HolderId = NpcHolder(npc.Id), PlaceId = place, Present = true, Confirmed = true, Channel = "npc",
            });
        }

        return output
            .OrderBy(view => view.HolderId ?? "", StringComparer.InvariantCulture)
            .ToList();
    }

    public sealed record PersonCardFactLine(string Text, string Stance, string Why);

    /// <summary>
    /// The card has one relation slot; per-source verdict from pc player view matching the
    /// npc id/worldId/npc:&lt;id&gt; person. Knows → "true", believes → "rumoured", suspects → "believed".
    /// </summary>
    public static PersonCardFactLine? PersonCardFactLines(KnowledgeState state, NpcInfo npc)
    {
        var ids = new HashSet<string?>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(npc.Id)) ids.Add(npc.Id);
        if (!string.IsNullOrEmpty(npc.Id)) ids.Add("npc:" + npc.Id);
        if (npc.WorldId is not null) ids.Add(npc.WorldId);
        var facts = KnowledgeCore.HolderKnowledge(state, "pc", "player").Facts;
        var certainty = new Dictionary<string, string> { ["knows"] = "true", ["believes"] = "rumoured", ["suspects"] = "believed" };
        foreach (var stance in new[] { "knows", "believes", "suspects" })
        {
            foreach (var fact in facts)
            {
                if (fact.Stance != stance || string.IsNullOrEmpty(fact.Text)) continue;
                var def = KnowledgeCore.ResolveKnowledgeFact(state.Definitions, fact.FactId, fact.FactSource);
                if (!def.Ok || string.IsNullOrEmpty(def.Definition!.Person) || !ids.Contains(def.Definition.Person)) continue;
                return new PersonCardFactLine(fact.Text!, certainty[stance], fact.Via);
            }
        }
        return null;
    }

    public static HolderResolveResult ResolveSettingOrNpcHolder(string? raw, JsonObject meta, SettingData? setting)
    {
        var value = (raw ?? "pc").Trim();
        if (value.Length == 0) return new HolderResolveResult(false, Code: "unknown_holder");
        var lower = Keys(value);
        if (lower is "pc" or "player" or "hero" or "party")
            return new HolderResolveResult(true, lower == "party" ? "party" : "pc");

        var npcs = NpcsFromMeta(meta);
        var roleMatches = new List<SettingRole>();
        if (setting?.Roles is not null)
        {
            var indexed = IndexStableSettingRoles(setting.Roles);
            foreach (var role in indexed.Roles)
            {
                var id = role.Id!;
                var matched = value == id || value == $"npc:{id}" || value == $"role:{id}";
                if (!matched)
                {
                    var names = new List<string?> { role.Name };
                    if (role.Aliases is not null) names.AddRange(role.Aliases);
                    matched = names.Any(name => Keys(name ?? "") == lower);
                }
                if (matched) roleMatches.Add(role);
            }
        }

        var npcMatches = npcs.Where(npc =>
        {
            if (string.IsNullOrEmpty(npc.Id)) return false;
            if (value == npc.Id || value == $"npc:{npc.Id}" || (!string.IsNullOrEmpty(npc.WorldId) && value == npc.WorldId)) return true;
            var names = new List<string?> { npc.Name };
            if (npc.Aliases is not null) names.AddRange(npc.Aliases);
            return names.Any(name => Keys(name ?? "") == lower);
        }).ToList();

        var roleHolders = new HashSet<string>(roleMatches.Select(SettingRoleHolder), StringComparer.Ordinal);
        if (npcMatches.Count > 1) return new HolderResolveResult(false, Code: "ambiguous_holder");
        if (npcMatches.Count == 1)
        {
            if (roleMatches.Count > 1)
            {
                var matched = roleMatches.Where(role =>
                {
                    var names = new List<string?> { role.Name };
                    if (role.Aliases is not null) names.AddRange(role.Aliases);
                    return names.Any(name => Keys(name ?? "") == Keys(npcMatches[0].Name ?? ""));
                }).ToList();
                if (matched.Count > 1) return new HolderResolveResult(false, Code: "ambiguous_holder");
            }
            var npc = npcMatches[0];
            var role = roleMatches.Count == 1 ? roleMatches[0] : null;
            return new HolderResolveResult(true, NpcHolder(npc.Id), role, npc);
        }
        if (roleHolders.Count > 1) return new HolderResolveResult(false, Code: "ambiguous_holder");
        if (roleHolders.Count == 1)
        {
            var role = roleMatches[0];
            var names = new List<string?> { role.Name };
            if (role.Aliases is not null) names.AddRange(role.Aliases);
            var keyNames = names.Select(n => Keys(n ?? "")).Where(n => n.Length > 0).ToList();
            var tracked = npcs.Where(npc => keyNames.Contains(Keys(npc.Name ?? ""))).ToList();
            if (tracked.Count > 1) return new HolderResolveResult(false, Code: "ambiguous_holder");
            if (tracked.Count == 1)
                return new HolderResolveResult(true, NpcHolder(tracked[0].Id), role, tracked[0]);
            return new HolderResolveResult(true, SettingRoleHolder(role), role);
        }
        return new HolderResolveResult(false, Code: "unknown_holder");
    }
}
