using System.Text.Json;

namespace FusionRpg.Core.Battle.Legion;

/// <summary>One ability granted to a legion unit by pack data (`legion.*` vocabulary).</summary>
public sealed record LegionAbilityGrant(string Id, long Val);

/// <summary>Magnitudes for one tier, resolved from the pack's tier-band table — never authored per row.</summary>
public sealed record LegionUnitBand(long Hp, long Attack, long Defense, long DamageMin, long DamageMax, long Speed, long Shots);

/// <summary>PF2e/5e-banded reach for one delivery mode (DEC-7), in hexes. Shots beyond
/// `Normal` take `PenaltyPerIncrement` percent damage penalty per increment; beyond `Max` illegal.</summary>
public sealed record LegionRangeSpec(int Normal, int Max, int PenaltyPerIncrement);

/// <summary>
/// One data-declared legion action. The pack owns the vocabulary: units declare which
/// actions they hold (`LegionUnit.Actions`), and `Command` is the closed semantic the
/// driver executes (attack/move/wait/defend). No action is hardcoded in the driver or UI —
/// a pack that declares a new row with a known command gains the button for free, a
/// row with an unknown command is rejected here by name. Variants of one semantics
/// (DEC-4 move deliveries/effects) differ only in the parameter block, never in code.
/// </summary>
public sealed record LegionActionDef(
    string Id,
    string Name,
    string Command,
    string Delivery = "",
    LegionRangeSpec? MeleeRange = null,
    LegionRangeSpec? RangedRange = null,
    string? TrailEffect = null,
    string? LandingEffect = null)
{
    public static readonly IReadOnlySet<string> KnownCommands =
        new HashSet<string>(StringComparer.Ordinal) { "attack", "move", "wait", "defend" };

    public static readonly IReadOnlySet<string> KnownDeliveries =
        new HashSet<string>(StringComparer.Ordinal) { "path", "teleport", "weapon" };
}

/// <summary>
/// One legion unit kind from pack seed data: identity and movement/attack semantics are
/// authored; every magnitude comes from its tier band (see <see cref="Band"/>).
/// </summary>
public sealed record LegionUnit(
    string Id,
    string Name,
    int Tier,
    string Role,
    string Size,
    bool Flying,
    string BasicAttackId,
    IReadOnlyList<string> Actions,
    IReadOnlyList<LegionAbilityGrant> Abilities,
    LegionUnitBand Band,
    string ArtCreature = "",
    LegionRangeSpec? Range = null)
{
    public bool IsRanged => Role == "ranged";
    public bool IsDoubleWide => Size == "double";

    /// <summary>Reach for one action: this unit's authored override wins, else the action
    /// row's spec for the unit's delivery mode, else legacy defaults (melee adjacency;
    /// ranged board-unbounded for rows that declare no range).</summary>
    public LegionRangeSpec EffectiveRange(LegionActionDef def) =>
        Range ?? (IsRanged ? def.RangedRange : def.MeleeRange)
        ?? (IsRanged ? new LegionRangeSpec(999, 999, 0) : new LegionRangeSpec(1, 1, 0));

    /// <summary>Melee retaliations per round: the base one plus any extra-retaliation grant.</summary>
    public long RetaliationCount
    {
        get
        {
            var extra = Abilities.FirstOrDefault(a => a.Id == "legion.extra-retaliation")?.Val ?? 0;
            return 1 + extra;
        }
    }

    public bool HasAbility(string id) => Abilities.Any(a => a.Id == id);
}

public sealed class LegionCatalogException : Exception
{
    public LegionCatalogException(string message) : base(message) { }
}

/// <summary>
/// The legion consumer contract for a content pack: parses the pack's legion corpus
/// (units, actions, ability vocabulary, tier bands) from text — hosts own file IO,
/// this type owns legality. A pack row is legal only if every check here passes;
/// seedsmith schema validity alone never reaches a battle.
/// </summary>
public sealed class LegionUnitCatalog
{
    public IReadOnlyList<LegionUnit> Units { get; }
    public IReadOnlyDictionary<string, LegionUnit> ById { get; }

    /// <summary>Every action the pack declares, by id. Units hold subsets of this set —
    /// the driver and UI render only what the active unit declares here.</summary>
    public IReadOnlyDictionary<string, LegionActionDef> ActionsById { get; }

    private LegionUnitCatalog(IReadOnlyList<LegionUnit> units, Dictionary<string, LegionActionDef> actions)
    {
        Units = units;
        ById = units.ToDictionary(u => u.Id, StringComparer.Ordinal);
        ActionsById = actions;
    }

    public LegionUnit this[string id] => ById.TryGetValue(id, out var u)
        ? u
        : throw new LegionCatalogException($"unknown legion unit '{id}'");

    public LegionActionDef Action(string id) => ActionsById.TryGetValue(id, out var a)
        ? a
        : throw new LegionCatalogException($"unknown legion action '{id}'");

    public static LegionUnitCatalog LoadText(string unitsJson, string actionsJson, string vocabJson, string bandsJson)
    {
        var abilityVocab = ParseVocabulary(vocabJson);
        var bands = ParseBands(bandsJson);
        var actions = ParseActions(actionsJson);
        var rows = ParseEntries(unitsJson, "units");

        var units = new List<LegionUnit>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var id = RequiredString(row, "id");
            if (!seen.Add(id))
                throw new LegionCatalogException($"duplicate legion unit id '{id}'");
            var tier = RequiredInt(row, "tier");
            if (!bands.TryGetValue(tier, out var band))
                throw new LegionCatalogException($"legion unit '{id}' tier {tier} has no tier band");
            var role = RequiredString(row, "role");
            if (role is not ("melee" or "ranged"))
                throw new LegionCatalogException($"legion unit '{id}' role '{role}' is not melee/ranged");
            var size = RequiredString(row, "size");
            if (size is not ("single" or "double"))
                throw new LegionCatalogException($"legion unit '{id}' size '{size}' is not single/double");
            if (role == "ranged" && size == "double")
                throw new LegionCatalogException($"legion unit '{id}': double-wide ranged units are illegal by pack rule");
            var actionId = RequiredString(row, "basicAttack");
            if (!actions.TryGetValue(actionId, out var basicDef))
                throw new LegionCatalogException($"legion unit '{id}' basicAttack '{actionId}' is not a declared legion action");
            if (basicDef.Command != "attack")
                throw new LegionCatalogException($"legion unit '{id}' basicAttack '{actionId}' has command '{basicDef.Command}', expected 'attack'");

            var declaredActions = new List<string>();
            if (row.TryGetProperty("actions", out var actionsArr))
            {
                if (actionsArr.ValueKind != JsonValueKind.Array)
                    throw new LegionCatalogException($"legion unit '{id}' actions is not an array");
                foreach (var a in actionsArr.EnumerateArray())
                {
                    var aid = a.GetString()
                        ?? throw new LegionCatalogException($"legion unit '{id}' actions entries must be strings");
                    if (!actions.ContainsKey(aid))
                        throw new LegionCatalogException($"legion unit '{id}' declares unknown action '{aid}'");
                    declaredActions.Add(aid);
                }
            }
            if (!declaredActions.Contains(actionId))
                declaredActions.Insert(0, actionId);

            var abilities = new List<LegionAbilityGrant>();
            if (row.TryGetProperty("abilities", out var arr))
            {
                if (arr.ValueKind != JsonValueKind.Array)
                    throw new LegionCatalogException($"legion unit '{id}' abilities is not an array");
                foreach (var a in arr.EnumerateArray())
                {
                    var aid = RequiredString(a, "id");
                    if (!abilityVocab.Contains(aid))
                        throw new LegionCatalogException($"legion unit '{id}' ability '{aid}' is not in the pack ability vocabulary");
                    var val = a.TryGetProperty("val", out var v) ? v.GetInt64() : 0;
                    if (val < 0)
                        throw new LegionCatalogException($"legion unit '{id}' ability '{aid}' val {val} is negative");
                    abilities.Add(new LegionAbilityGrant(aid, val));
                }
            }

            units.Add(new LegionUnit(
                Id: id,
                Name: row.TryGetProperty("name", out var n) ? n.GetString() ?? id : id,
                Tier: tier,
                Role: role,
                Size: size,
                Flying: row.TryGetProperty("flying", out var f) && f.GetBoolean(),
                BasicAttackId: actionId,
                Actions: declaredActions,
                Abilities: abilities,
                Band: band,
                ArtCreature: row.TryGetProperty("artCreature", out var ac) ? ac.GetString() ?? "" : "",
                Range: ParseRangeSpec(row, "range", $"legion unit '{id}'")));
        }
        return new LegionUnitCatalog(units, actions);
    }

    static HashSet<string> ParseVocabulary(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (doc.RootElement.TryGetProperty("abilities", out var a) && a.ValueKind == JsonValueKind.Object)
            foreach (var p in a.EnumerateObject())
                set.Add(p.Name);
        return set;
    }

    static Dictionary<int, LegionUnitBand> ParseBands(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var bands = new Dictionary<int, LegionUnitBand>();
        if (!doc.RootElement.TryGetProperty("bands", out var b) || b.ValueKind != JsonValueKind.Object)
            throw new LegionCatalogException("tier bands document has no 'bands' object");
        foreach (var p in b.EnumerateObject())
        {
            if (!int.TryParse(p.Name, out var tier))
                throw new LegionCatalogException($"tier band key '{p.Name}' is not an integer tier");
            var band = new LegionUnitBand(
                Hp: RequiredInt64(p.Value, "hp"),
                Attack: RequiredInt64(p.Value, "attack"),
                Defense: RequiredInt64(p.Value, "defense"),
                DamageMin: RequiredInt64(p.Value, "damageMin"),
                DamageMax: RequiredInt64(p.Value, "damageMax"),
                Speed: RequiredInt64(p.Value, "speed"),
                Shots: RequiredInt64(p.Value, "shots"));
            if (band.Hp <= 0 || band.Attack < 0 || band.Defense < 0 || band.DamageMin < 0 || band.DamageMax < band.DamageMin || band.Speed <= 0 || band.Shots < 0)
                throw new LegionCatalogException($"tier band {tier} is illegal: {band}");
            bands[tier] = band;
        }
        return bands;
    }

    static LegionRangeSpec? ParseRangeSpec(JsonElement parent, string field, string owner)
    {
        if (!parent.TryGetProperty(field, out var obj)) return null;
        var normal = RequiredInt(obj, "normal");
        var max = RequiredInt(obj, "max");
        var penalty = obj.TryGetProperty("penaltyPerIncrement", out var p) ? (int)p.GetInt64() : 0;
        if (normal < 1 || max < normal || penalty < 0 || penalty > 100)
            throw new LegionCatalogException($"{owner} declares illegal range (normal={normal}, max={max}, penaltyPerIncrement={penalty})");
        return new LegionRangeSpec(normal, max, penalty);
    }

    static Dictionary<string, LegionActionDef> ParseActions(string json)
    {
        var actions = new Dictionary<string, LegionActionDef>(StringComparer.Ordinal);
        foreach (var row in ParseEntries(json, "actions"))
        {
            var id = RequiredString(row, "id");
            var command = RequiredString(row, "command");
            if (!LegionActionDef.KnownCommands.Contains(command))
                throw new LegionCatalogException(
                    $"legion action '{id}' declares unknown command '{command}' (known: {string.Join(", ", LegionActionDef.KnownCommands.OrderBy(c => c, StringComparer.Ordinal))})");
            var name = row.TryGetProperty("name", out var n) ? n.GetString() ?? id : id;
            var delivery = row.TryGetProperty("delivery", out var d) ? d.GetString() ?? "" : "";
            if (delivery.Length > 0 && !LegionActionDef.KnownDeliveries.Contains(delivery))
                throw new LegionCatalogException($"legion action '{id}' declares unknown delivery '{delivery}' (known: {string.Join(", ", LegionActionDef.KnownDeliveries.OrderBy(c => c, StringComparer.Ordinal))})");
            LegionRangeSpec? meleeRange = null, rangedRange = null;
            if (row.TryGetProperty("range", out var rangeObj))
            {
                meleeRange = ParseRangeSpec(rangeObj, "melee", $"legion action '{id}' range.melee");
                rangedRange = ParseRangeSpec(rangeObj, "ranged", $"legion action '{id}' range.ranged");
            }
            var trailEffect = row.TryGetProperty("trailEffect", out var te) ? te.GetString() : null;
            var landingEffect = row.TryGetProperty("landingEffect", out var le) ? le.GetString() : null;
            if (!actions.TryAdd(id, new LegionActionDef(id, name, command, delivery, meleeRange, rangedRange, trailEffect, landingEffect)))
                throw new LegionCatalogException($"duplicate legion action id '{id}'");
        }
        return actions;
    }

    static List<JsonElement> ParseEntries(string json, string what)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("entries", out var e) || e.ValueKind != JsonValueKind.Array)
            throw new LegionCatalogException($"{what} document has no 'entries' array");
        // Clone so elements outlive the disposed document.
        return e.EnumerateArray().Select(el => el.Clone()).ToList();
    }

    static string RequiredString(JsonElement el, string field) =>
        el.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()!
            : throw new LegionCatalogException($"legion row is missing string field '{field}': {el}");

    static int RequiredInt(JsonElement el, string field) => (int)RequiredInt64(el, field);

    static long RequiredInt64(JsonElement el, string field) =>
        el.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetInt64()
            : throw new LegionCatalogException($"legion row is missing numeric field '{field}': {el}");
}
