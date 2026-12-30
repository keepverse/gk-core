using System.Text.Json;

namespace FusionRpg.Core.Characters;

public sealed record CharacterPresetEquipment(string ContainerId, string Role);

public sealed record CharacterPresetRow(
    string PresetId,
    bool Default,
    string? DisplayName,
    string Kind,
    string? SpeciesId,
    int StartingLevel,
    int StartingXp,
    IReadOnlyDictionary<string, int> AttributeAllocation,
    IReadOnlyList<CharacterPresetEquipment> StartingEquipment,
    IReadOnlyList<string> StartingActions);

public sealed record CharacterPresetCatalog(
    int SchemaVersion,
    string ProfileId,
    int Version,
    IReadOnlyList<CharacterPresetRow> Presets)
{
    public CharacterPresetRow? Get(string id) =>
        Presets.FirstOrDefault(p => string.Equals(p.PresetId, id, StringComparison.Ordinal));

    public CharacterPresetRow DefaultPreset =>
        Presets.FirstOrDefault(p => p.Default)
        ?? Presets.FirstOrDefault()
        ?? throw new InvalidOperationException("character-presets: no presets authored");
}

public static class CharacterPresetLoader
{
    public static CharacterPresetCatalog Parse(string json, CharacterAttributeRules rules)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("character-presets: empty document", nameof(json));
        ArgumentNullException.ThrowIfNull(rules);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var schemaVersion = root.GetProperty("schemaVersion").GetInt32();
        var profileId = root.GetProperty("profileId").GetString() ?? "";
        if (!string.Equals(profileId, "keepverse", StringComparison.Ordinal))
            throw new ArgumentException($"character-presets: profileId must be keepverse, got '{profileId}'");
        var version = root.GetProperty("version").GetInt32();
        var presets = new List<CharacterPresetRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var defaults = 0;
        foreach (var item in root.GetProperty("presets").EnumerateArray())
        {
            var id = item.GetProperty("presetId").GetString() ?? "";
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("character-presets: presetId required");
            if (!seen.Add(id)) throw new ArgumentException($"character-presets: duplicate presetId '{id}'");
            var kind = item.GetProperty("kind").GetString() ?? "";
            if (kind is not ("pc" or "npc"))
                throw new ArgumentException($"character-presets: preset '{id}' kind must be pc or npc");
            var level = item.GetProperty("startingLevel").GetInt32();
            if (level < 1 || level > rules.NewbieLevelCap)
                throw new ArgumentException($"character-presets: preset '{id}' startingLevel {level} out of range 1..{rules.NewbieLevelCap}");
            var xp = item.GetProperty("startingXp").GetInt32();
            if (xp < 0) throw new ArgumentException($"character-presets: preset '{id}' startingXp must be >= 0");
            var allocation = new Dictionary<string, int>(StringComparer.Ordinal);
            var allocated = 0;
            foreach (var prop in item.GetProperty("attributeAllocation").EnumerateObject())
            {
                if (!CharacterAttributeIds.IsKnown(prop.Name))
                    throw new ArgumentException($"character-presets: preset '{id}' unknown attribute '{prop.Name}'");
                var points = prop.Value.GetInt32();
                if (points < 0) throw new ArgumentException($"character-presets: preset '{id}' negative allocation for '{prop.Name}'");
                allocation[prop.Name] = points;
                allocated += points;
            }
            var budget = rules.CreationPoints + rules.PointsPerLevel * Math.Max(0, level - 1);
            if (allocated > budget)
                throw new ArgumentException($"character-presets: preset '{id}' allocation {allocated} exceeds budget {budget}");
            var equipment = new List<CharacterPresetEquipment>();
            foreach (var gear in item.GetProperty("startingEquipment").EnumerateArray())
            {
                var containerId = (gear.GetProperty("containerId").GetString() ?? "").Trim();
                var role = (gear.GetProperty("role").GetString() ?? "").Trim();
                if (containerId.Length == 0) throw new ArgumentException($"character-presets: preset '{id}' equipment containerId required");
                if (!FusionRpg.Core.Items.ItemRoles.TryParse(role, out _))
                    throw new ArgumentException($"character-presets: preset '{id}' unknown equipment role '{role}'");
                equipment.Add(new CharacterPresetEquipment(containerId, role));
            }
            var actions = new List<string>();
            foreach (var action in item.GetProperty("startingActions").EnumerateArray())
            {
                var actionId = (action.GetString() ?? "").Trim();
                if (actionId.Length == 0) throw new ArgumentException($"character-presets: preset '{id}' action id required");
                if (!actions.Contains(actionId, StringComparer.Ordinal)) actions.Add(actionId);
            }
            var isDefault = item.TryGetProperty("default", out var def) && def.GetBoolean();
            if (isDefault) defaults += 1;
            presets.Add(new CharacterPresetRow(
                id, isDefault, item.GetProperty("displayName").GetString(), kind,
                item.GetProperty("speciesId").GetString(), level, xp,
                allocation, equipment, actions));
        }
        if (presets.Count == 0) throw new ArgumentException("character-presets: at least one preset required");
        if (defaults > 1) throw new ArgumentException("character-presets: at most one default preset allowed");
        return new CharacterPresetCatalog(schemaVersion, profileId, version, presets);
    }
}

public static class CharacterPresetHub
{
    static CharacterPresetCatalog? _catalog;

    public static bool IsConfigured => _catalog is not null;

    public static CharacterPresetCatalog Catalog =>
        _catalog ?? throw new InvalidOperationException(
            "CharacterPresetHub.Configure(...) has not run — the host must load data/tuning/character-presets.v1.json at boot.");

    public static void Configure(CharacterPresetCatalog catalog) =>
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

    public static void ResetForTests() => _catalog = null;
}

public sealed record CharacterCreationSpec(
    string? PresetId,
    string? DisplayName,
    string? Kind,
    string? SpeciesId,
    string? Side,
    int? TypeId,
    string? RequestId);

public sealed record CharacterCreationPlan(
    string? PresetId,
    string Kind,
    string DisplayName,
    string? SpeciesId,
    string Side,
    int TypeId,
    int StartingLevel,
    int StartingXp,
    IReadOnlyDictionary<string, int> Allocation,
    int UnspentPoints,
    int HpCurrent,
    int HpMax,
    IReadOnlyList<CharacterPresetEquipment> Equipment,
    IReadOnlyList<string> Actions);

public sealed record CharacterCreationResult(bool Accepted, CharacterCreationPlan? Plan, string? Code, string? Message)
{
    public static CharacterCreationResult Refuse(string code, string message) => new(false, null, code, message);
    public static CharacterCreationResult Accept(CharacterCreationPlan plan) => new(true, plan, null, null);
}

public static class CharacterCreationEngine
{
    public static CharacterCreationResult Resolve(
        CharacterCreationSpec spec,
        CharacterAttributeRules rules,
        CharacterPresetCatalog? presets)
    {
        if (spec is null) return CharacterCreationResult.Refuse("invalid_request", "create body is required");
        var name = (spec.DisplayName ?? "").Trim();
        if (name.Length == 0) return CharacterCreationResult.Refuse("invalid_name", "displayName is required");
        if (name.Length > 80) return CharacterCreationResult.Refuse("invalid_name", "displayName must be at most 80 characters");

        CharacterPresetRow? preset = null;
        var requestedPreset = (spec.PresetId ?? "").Trim();
        var requestedKind = (spec.Kind ?? "").Trim();
        if (requestedKind.Length > 0 && requestedKind is not ("pc" or "npc"))
            return CharacterCreationResult.Refuse("invalid_kind", "kind must be pc or npc");
        if (requestedPreset.Length > 0)
        {
            if (presets is null)
                return CharacterCreationResult.Refuse("presets_unavailable", "character preset catalog is not configured");
            preset = presets.Get(requestedPreset);
            if (preset is null)
                return CharacterCreationResult.Refuse("unknown_preset", $"unknown preset '{requestedPreset}'");
            if (requestedKind.Length > 0 && requestedKind != preset.Kind)
                return CharacterCreationResult.Refuse("preset_kind_mismatch", $"preset '{preset.PresetId}' is kind '{preset.Kind}'");
        }
        else if (presets is not null)
        {
            // Default resolution must honour an explicit kind: an NPC request must never be forced
            // through the PC default preset (CP4-P1-5). Prefer an authored preset of the same kind;
            // if none exists the request still creates a blank actor of that kind.
            var desiredKind = requestedKind.Length > 0 ? requestedKind : presets.DefaultPreset.Kind;
            preset = presets.Presets.FirstOrDefault(p => p.Kind == desiredKind && p.Default)
                ?? presets.Presets.FirstOrDefault(p => p.Kind == desiredKind);
        }

        var kind = requestedKind.Length > 0 ? requestedKind : preset?.Kind ?? "pc";
        if (kind is not ("pc" or "npc"))
            return CharacterCreationResult.Refuse("invalid_kind", "kind must be pc or npc");
        if (preset is not null && kind != preset.Kind)
            return CharacterCreationResult.Refuse("preset_kind_mismatch", $"preset '{preset.PresetId}' is kind '{preset.Kind}'");
        var requestedSpecies = string.IsNullOrWhiteSpace(spec.SpeciesId) ? null : spec.SpeciesId.Trim();
        if (requestedSpecies is not null)
            return CharacterCreationResult.Refuse("species_profile_not_supported",
                "speciesId profile creation is not wired yet; create a blank/preset PC/NPC first");

        var side = (spec.Side ?? "plant").Trim().ToLowerInvariant();
        if (side is not ("plant" or "zombie"))
            return CharacterCreationResult.Refuse("invalid_side", "side must be plant or zombie");
        var typeId = spec.TypeId ?? 0;
        if (typeId < 0) return CharacterCreationResult.Refuse("invalid_type", "typeId must be >= 0");

        var level = preset?.StartingLevel ?? 1;
        var xp = preset?.StartingXp ?? 0;
        if (level < 1 || level > rules.NewbieLevelCap)
            return CharacterCreationResult.Refuse("invalid_level", $"level must be 1..{rules.NewbieLevelCap}");
        var allocation = preset?.AttributeAllocation ?? new Dictionary<string, int>(StringComparer.Ordinal);
        var allocatedPoints = allocation.Values.Sum();
        var totalPoints = rules.CreationPoints + rules.PointsPerLevel * Math.Max(0, level - 1);
        if (allocatedPoints > totalPoints)
            return CharacterCreationResult.Refuse("allocation_exceeds_budget", "starting allocation exceeds attribute budget");

        var vigor = rules.BaseScore + (allocation.TryGetValue("Vigor", out var vigorAlloc) ? vigorAlloc : 0);
        var hpMax = rules.MaxHp(vigor);
        var plan = new CharacterCreationPlan(
            PresetId: preset?.PresetId,
            Kind: kind,
            DisplayName: name,
            SpeciesId: null,
            Side: side,
            TypeId: typeId,
            StartingLevel: level,
            StartingXp: xp,
            Allocation: new Dictionary<string, int>(allocation, StringComparer.Ordinal),
            UnspentPoints: totalPoints - allocatedPoints,
            HpCurrent: hpMax,
            HpMax: hpMax,
            Equipment: preset?.StartingEquipment ?? Array.Empty<CharacterPresetEquipment>(),
            Actions: preset?.StartingActions ?? Array.Empty<string>());
        return CharacterCreationResult.Accept(plan);
    }
}
