using System.Text.Json;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Scope;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;

namespace FusionRpg.Core.Aura;

public sealed class AuraContentRejection : Exception
{
    public AuraContentRejection(string message) : base(message) { }
}

/// <summary>Pure parser + validator for gk-core/data/tuning/aura-content.v{n}.json (AE-2B.1).
/// Rejects unknown aura ids/aptitudes/attributes/channels/scopes/resources/upkeep at load by name;
/// never silently drops a bad row or defaults a missing field.</summary>
public static class AuraContentLoader
{
    public static AuraContentCatalogData Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new AuraContentRejection("aura content: empty document");

        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex) { throw new AuraContentRejection($"aura content: not valid JSON — {ex.Message}"); }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new AuraContentRejection("aura content: root must be an object");
            var schemaVersion = RequireInt(root, "schemaVersion", "aura content");
            if (schemaVersion != 1)
                throw new AuraContentRejection($"aura content: unsupported schemaVersion {schemaVersion} (expected 1)");
            var version = RequireInt(root, "version", "aura content");
            if (!root.TryGetProperty("auras", out var aurasEl) || aurasEl.ValueKind != JsonValueKind.Array)
                throw new AuraContentRejection("aura content: missing 'auras' array");

            var rows = new List<AuraContentRow>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenContainers = new HashSet<string>(StringComparer.Ordinal);
            var seenAptitudes = new HashSet<string>(StringComparer.Ordinal);
            var index = 0;
            foreach (var el in aurasEl.EnumerateArray())
            {
                var row = ParseAura(el, index, seenIds, seenContainers, seenAptitudes);
                rows.Add(row);
                index++;
            }

            if (rows.Count != AptitudeCatalog.Count)
                throw new AuraContentRejection(
                    $"aura content: expected exactly {AptitudeCatalog.Count} aura definitions (one per aptitude), got {rows.Count}");
            foreach (var apt in AptitudeCatalog.All)
                if (!seenAptitudes.Contains(apt.Id))
                    throw new AuraContentRejection($"aura content: missing aura definition for aptitude '{apt.Id}'");

            var rungByLevel = ParseRungByLevel(root);
            return new AuraContentCatalogData(schemaVersion, version, rungByLevel, rows);
        }
    }

    static IReadOnlyDictionary<int, int> ParseRungByLevel(JsonElement root)
    {
        if (!root.TryGetProperty("rungByLevel", out var el) || el.ValueKind != JsonValueKind.Object)
            throw new AuraContentRejection("aura content: missing 'rungByLevel' object");
        var map = new Dictionary<int, int>();
        foreach (var prop in el.EnumerateObject())
        {
            if (!int.TryParse(prop.Name, out var level) || level < 1)
                throw new AuraContentRejection($"aura content: rungByLevel key '{prop.Name}' is not a positive level");
            if (prop.Value.ValueKind != JsonValueKind.Number || !prop.Value.TryGetInt32(out var rung))
                throw new AuraContentRejection($"aura content: rungByLevel[{level}] is not an integer");
            if (rung < AuraTuning.MinRung || rung > AuraTuning.MaxRung)
                throw new AuraContentRejection(
                    $"aura content: rungByLevel[{level}]={rung} is outside the aura rung span [{AuraTuning.MinRung}, {AuraTuning.MaxRung}]");
            map[level] = rung;
        }
        if (map.Count == 0)
            throw new AuraContentRejection("aura content: rungByLevel is empty");
        for (var level = 1; level <= 20; level++)
            if (!map.ContainsKey(level))
                throw new AuraContentRejection($"aura content: rungByLevel missing level {level}");
        return map;
    }

    static AuraContentRow ParseAura(
        JsonElement el, int index, HashSet<string> seenIds, HashSet<string> seenContainers, HashSet<string> seenAptitudes)
    {
        var where = $"aura content: auras[{index}]";
        if (el.ValueKind != JsonValueKind.Object)
            throw new AuraContentRejection($"{where} must be an object");

        var auraId = RequireNonEmptyString(el, "id", where);
        where = $"aura content: aura '{auraId}'";
        if (!seenIds.Add(auraId))
            throw new AuraContentRejection($"{where}: duplicate aura id '{auraId}'");

        var aptitudeId = RequireNonEmptyString(el, "aptitudeId", where);
        if (!AptitudeCatalog.IsAptitudeId(aptitudeId))
            throw new AuraContentRejection($"{where}: unknown aptitudeId '{aptitudeId}'");
        if (!seenAptitudes.Add(aptitudeId))
            throw new AuraContentRejection($"{where}: duplicate aura for aptitude '{aptitudeId}'");

        var attributeId = RequireNonEmptyString(el, "attributeId", where);
        if (!CharacterAttributeIds.IsKnown(attributeId))
            throw new AuraContentRejection($"{where}: unknown attributeId '{attributeId}'");

        var displayName = RequireNonEmptyString(el, "displayName", where);
        var icon = RequireNonEmptyString(el, "icon", where);
        var reading = RequireNonEmptyString(el, "reading", where);
        var slot = RequireNonEmptyString(el, "slot", where);
        var maxActive = RequireInt(el, "maxActive", where);
        if (maxActive < 1)
            throw new AuraContentRejection($"{where}: maxActive must be at least 1, got {maxActive}");
        string? exclusiveGroup = null;
        if (el.TryGetProperty("exclusiveGroup", out var exEl) && exEl.ValueKind != JsonValueKind.Null)
        {
            if (exEl.ValueKind != JsonValueKind.String)
                throw new AuraContentRejection($"{where}: exclusiveGroup must be a string or null");
            exclusiveGroup = exEl.GetString();
        }

        var containerId = RequireNonEmptyString(el, "containerId", where);
        var expectedContainer = "world-buff.aura-" + auraId.ToLowerInvariant();
        if (!string.Equals(containerId, expectedContainer, StringComparison.Ordinal))
            throw new AuraContentRejection(
                $"{where}: containerId '{containerId}' must be the aura container '{expectedContainer}'");
        if (!seenContainers.Add(containerId))
            throw new AuraContentRejection($"{where}: duplicate containerId '{containerId}'");

        if (!el.TryGetProperty("scope", out var scopeEl) || scopeEl.ValueKind != JsonValueKind.Object)
            throw new AuraContentRejection($"{where}: missing 'scope' object");
        var scope = ParseScope(scopeEl, where);

        var grantChannels = ParseChannels(el, "grantChannels", where);
        var contestChannels = ParseChannels(el, "contestChannels", where);
        foreach (var c in grantChannels)
            if (contestChannels.Contains(c, StringComparer.Ordinal))
                throw new AuraContentRejection($"{where}: channel '{c}' is both granted and contested");

        var isReversed = false;
        if (el.TryGetProperty("isReversed", out var revEl))
        {
            if (revEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new AuraContentRejection($"{where}: isReversed must be a boolean");
            isReversed = revEl.GetBoolean();
        }

        var upkeep = ParseUpkeep(el, where);
        var scaling = ParseScaling(el, where);

        return new AuraContentRow(
            AuraId: auraId,
            AptitudeId: aptitudeId,
            DisplayName: displayName,
            Icon: icon,
            Reading: reading,
            AttributeId: attributeId,
            ContainerId: containerId,
            Slot: slot,
            MaxActive: maxActive,
            ExclusiveGroup: exclusiveGroup,
            Scope: scope,
            GrantChannels: grantChannels,
            ContestChannels: contestChannels,
            IsReversed: isReversed,
            Upkeep: upkeep,
            Scaling: scaling);
    }

    static AuraScope ParseScope(JsonElement scopeEl, string where)
    {
        var wRaw = RequireNonEmptyString(scopeEl, "where", $"{where}.scope");
        if (!WhereScopes.TryParse(wRaw, out _))
            throw new AuraContentRejection($"{where}.scope: unknown where '{wRaw}'");
        var hostRaw = RequireNonEmptyString(scopeEl, "host", $"{where}.scope");
        if (!ScopeHosts.TryParse(hostRaw, out _))
            throw new AuraContentRejection($"{where}.scope: unknown host '{hostRaw}'");
        var whoRaw = RequireNonEmptyString(scopeEl, "who", $"{where}.scope");
        if (!WhoKinds.TryParse(whoRaw, out _))
            throw new AuraContentRejection($"{where}.scope: unknown who '{whoRaw}'");
        var relationRaw = RequireNonEmptyString(scopeEl, "relation", $"{where}.scope");
        if (!RelationKinds.TryParse(relationRaw, out _))
            throw new AuraContentRejection($"{where}.scope: unknown relation '{relationRaw}'");
        return new AuraScope(wRaw, hostRaw, whoRaw, relationRaw);
    }

    static IReadOnlyList<string> ParseChannels(JsonElement el, string field, string where)
    {
        if (!el.TryGetProperty(field, out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new AuraContentRejection($"{where}: missing '{field}' array");
        var list = new List<string>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
                throw new AuraContentRejection($"{where}.{field}: channel entry must be a non-empty string");
            var channel = item.GetString()!.Trim();
            if (!IsKnownAuraChannel(channel))
                throw new AuraContentRejection($"{where}.{field}: unknown channel '{channel}'");
            if (list.Contains(channel, StringComparer.Ordinal))
                throw new AuraContentRejection($"{where}.{field}: duplicate channel '{channel}'");
            list.Add(channel);
        }
        return list;
    }

    static bool IsKnownAuraChannel(string channel) =>
        DerivedStatChannels.IsCombatChannel(channel)
        || channel.StartsWith(DerivedStatChannels.SkillCooldownPrefix + ".", StringComparison.Ordinal)
        || channel.StartsWith(DerivedStatChannels.SkillEffectivenessPrefix + ".", StringComparison.Ordinal);

    static IReadOnlyList<AuraUpkeepRow> ParseUpkeep(JsonElement el, string where)
    {
        if (!el.TryGetProperty("upkeep", out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new AuraContentRejection($"{where}: missing 'upkeep' array");
        var rows = new List<AuraUpkeepRow>();
        var i = 0;
        foreach (var item in arr.EnumerateArray())
        {
            var w = $"{where}.upkeep[{i}]";
            if (item.ValueKind != JsonValueKind.Object)
                throw new AuraContentRejection($"{w} must be an object");
            var resourceId = RequireNonEmptyString(item, "resourceId", w);
            if (!DerivedStatChannels.ResourceIds.Contains(resourceId, StringComparer.Ordinal))
                throw new AuraContentRejection($"{w}: unknown resourceId '{resourceId}'");
            var min = RequireInt(item, "amountMin", w);
            var max = RequireInt(item, "amountMax", w);
            if (min < 0 || max < min)
                throw new AuraContentRejection($"{w}: invalid amount range {min}..{max}");
            var when = RequireNonEmptyString(item, "when", w);
            if (!string.Equals(when, "PerTick", StringComparison.Ordinal))
                throw new AuraContentRejection($"{w}: unknown upkeep timing '{when}' (only PerTick is supported)");
            rows.Add(new AuraUpkeepRow(resourceId, min, max, when));
            i++;
        }
        return rows;
    }

    static AuraScaling ParseScaling(JsonElement el, string where)
    {
        if (!el.TryGetProperty("scaling", out var sc) || sc.ValueKind != JsonValueKind.Object)
            throw new AuraContentRejection($"{where}: missing 'scaling' object");
        var attributeId = RequireNonEmptyString(sc, "attributeId", $"{where}.scaling");
        if (!CharacterAttributeIds.IsKnown(attributeId))
            throw new AuraContentRejection($"{where}.scaling: unknown attributeId '{attributeId}'");
        var perScore = RequireInt(sc, "perScoreMilli", $"{where}.scaling");
        if (perScore <= 0)
            throw new AuraContentRejection($"{where}.scaling: perScoreMilli must be positive, got {perScore}");
        return new AuraScaling(attributeId, perScore);
    }

    static string RequireNonEmptyString(JsonElement el, string field, string where)
    {
        if (!el.TryGetProperty(field, out var p) || p.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(p.GetString()))
            throw new AuraContentRejection($"{where}: missing or empty '{field}'");
        return p.GetString()!.Trim();
    }

    static int RequireInt(JsonElement el, string field, string where)
    {
        if (!el.TryGetProperty(field, out var p) || p.ValueKind != JsonValueKind.Number
            || !p.TryGetInt32(out var v))
            throw new AuraContentRejection($"{where}: missing or non-integer '{field}'");
        return v;
    }
}
