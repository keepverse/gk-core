using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>Qi preset ids (blueprint `QiPresetId`).</summary>
public enum QiPresetId { Barren, Thin, Ordinary, Rich, Blessed }

/// <summary>Preset parameters (blueprint `QiPresetParams`; the numeric table is the stock authority).</summary>
public sealed record QiPresetParams(double YieldMultiplier, double Capacity, double RefillPerWeek);

/// <summary>One zone qi record (blueprint `QiZoneRecord`).</summary>
public sealed record QiZoneRecord(string PresetId, double Stock, int RefillWeek);

/// <summary>Provider-owned qi.zone state.</summary>
public sealed record QiZoneState(IReadOnlyDictionary<string, QiZoneRecord> Zones)
{
    public static QiZoneState Empty() => new(new Dictionary<string, QiZoneRecord>());

    public JsonObject ToNode()
    {
        var zones = new JsonObject();
        foreach (var (zoneId, record) in Zones)
        {
            zones[zoneId] = new JsonObject
            {
                ["presetId"] = record.PresetId,
                ["stock"] = record.Stock,
                ["refillWeek"] = record.RefillWeek,
            };
        }
        return new JsonObject { ["zones"] = zones };
    }

    public static QiZoneState? FromSnapshot(SimulationSnapshot snapshot) =>
        QiZoneProvider.ParseState(snapshot.ProviderStates.GetValueOrDefault(QiZoneProvider.ProviderId)) is { Ok: true, Value: var value }
            ? value
            : null;
}

/// <summary>
/// Static zone definition from pinned content: preset + local week scale.
/// Under D1(a) the week index is derived from turns (7 turns/week); the
/// blueprint `minutesPerDay` scale collapses to the turn because campaign
/// time is whole turns — recorded deviation, week boundaries unchanged.
/// </summary>
public sealed record QiZoneDefinition(string ZoneId, QiPresetId PresetId);

/// <summary>
/// Qi zone provider: spiritual-qi stock per encounter zone, ported 1:1 from
/// blueprint `providers/qi-zone.ts` with turn-based week index (D1(a)).
/// Refill runs on week boundaries; depletion only through
/// <see cref="ApplyQiAbsorption"/> (pure, host-applied).
/// </summary>
public sealed class QiZoneProvider : SimulationProvider
{
    public const string ProviderId = "qi.zone";
    public const string VersionValue = "1";

    // Single source is the forge catalogue (W5): numbers verified identical at port time.
    public static readonly IReadOnlyDictionary<QiPresetId, QiPresetParams> Presets =
        new Dictionary<QiPresetId, QiPresetParams>
        {
            [QiPresetId.Barren] = FromCatalogue("barren"),
            [QiPresetId.Thin] = FromCatalogue("thin"),
            [QiPresetId.Ordinary] = FromCatalogue("ordinary"),
            [QiPresetId.Rich] = FromCatalogue("rich"),
            [QiPresetId.Blessed] = FromCatalogue("blessed"),
        };

    static QiPresetParams FromCatalogue(string id)
    {
        var preset = Content.QiDensity.Presets[id];
        return new QiPresetParams(preset.YieldMultiplier, preset.Capacity, preset.RefillPerWeek);
    }

    public QiZoneProvider(string version = VersionValue, int order = 110)
    {
        Version = version;
        Order = order;
    }

    public string Id => ProviderId;
    public string Version { get; }
    public int Order { get; }
    public IReadOnlyList<string>? DependsOn => null;

    /// <summary>Local week index on the turn clock: floor(turn / 7).</summary>
    public static int QiWeekIndex(int turn) => turn / 7;

    internal static string PresetName(QiPresetId preset) => preset switch
    {
        QiPresetId.Barren => "barren",
        QiPresetId.Thin => "thin",
        QiPresetId.Ordinary => "ordinary",
        QiPresetId.Rich => "rich",
        _ => "blessed",
    };

    internal static bool TryParsePreset(string? raw, out QiPresetId preset)
    {
        preset = raw switch
        {
            "barren" => QiPresetId.Barren,
            "thin" => QiPresetId.Thin,
            "ordinary" => QiPresetId.Ordinary,
            "rich" => QiPresetId.Rich,
            "blessed" => QiPresetId.Blessed,
            _ => QiPresetId.Ordinary,
        };
        return raw is ("barren" or "thin" or "ordinary" or "rich" or "blessed");
    }

    /// <summary>Parse/validate the provider-owned state subtree; null node = empty state.</summary>
    public static ReadResult<QiZoneState> ParseState(JsonNode? value)
    {
        if (value is null) return ReadResult<QiZoneState>.Success(QiZoneState.Empty());
        if (value is not JsonObject obj)
            return ReadResult<QiZoneState>.Refused(new Refusal("invalid_provider_state", "qi.zone state must be an object"));
        if (obj["zones"] is not JsonObject zonesNode)
            return ReadResult<QiZoneState>.Refused(new Refusal("invalid_provider_state", "qi.zone state requires a zones object"));

        var zones = new Dictionary<string, QiZoneRecord>(StringComparer.Ordinal);
        foreach (var (zoneId, raw) in zonesNode)
        {
            if (string.IsNullOrWhiteSpace(zoneId) || raw is not JsonObject record)
                return ReadResult<QiZoneState>.Refused(new Refusal(
                    "invalid_provider_state", $"qi.zone zone \"{zoneId}\" must be an object",
                    SimulationValidation.Details(("zoneId", JsonValue.Create(zoneId)))));
            var presetId = Str(record, "presetId");
            var stock = NumberValue(record["stock"]);
            var refillWeek = SimulationSnapshotKind.AsInteger(record["refillWeek"]);
            if (!TryParsePreset(presetId, out _) || stock is null || stock < 0 || !double.IsFinite(stock.Value) || refillWeek is null || refillWeek < 0)
                return ReadResult<QiZoneState>.Refused(new Refusal(
                    "invalid_provider_state", $"qi.zone zone \"{zoneId}\" requires a known presetId, stock >= 0 and integer refillWeek",
                    SimulationValidation.Details(("zoneId", JsonValue.Create(zoneId)))));
            zones[zoneId] = new QiZoneRecord(presetId!, stock.Value, (int)refillWeek.Value);
        }
        return ReadResult<QiZoneState>.Success(new QiZoneState(zones));
    }

    /// <summary>Parse pinned `encounterZone:&lt;zoneId&gt;` entries into qi definitions.</summary>
    public static ReadResult<IReadOnlyDictionary<string, QiZoneDefinition>> ReadDefinitions(
        IReadOnlyDictionary<string, JsonNode?>? content)
    {
        var definitions = new Dictionary<string, QiZoneDefinition>(StringComparer.Ordinal);
        if (content is null) return ReadResult<IReadOnlyDictionary<string, QiZoneDefinition>>.Success(definitions);
        var prefix = ZoneCooldownProvider.DefinitionKeyPrefix;
        foreach (var key in content.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal))
        {
            var raw = content[key];
            if (raw is not JsonObject obj)
                return ReadResult<IReadOnlyDictionary<string, QiZoneDefinition>>.Refused(new Refusal(
                    "invalid_qi_definition", $"Zone definition \"{key}\" must be an object",
                    SimulationValidation.Details(("key", JsonValue.Create(key)))));
            var suffix = key[prefix.Length..];
            var rawZoneId = obj["zoneId"] is null ? suffix : Str(obj, "zoneId");
            if (string.IsNullOrWhiteSpace(rawZoneId) || rawZoneId != suffix)
                return ReadResult<IReadOnlyDictionary<string, QiZoneDefinition>>.Refused(new Refusal(
                    "invalid_qi_definition", $"Zone definition \"{key}\" zoneId must match its key",
                    SimulationValidation.Details(("key", JsonValue.Create(key)))));
            var rawPreset = obj["qiPreset"] is null ? "ordinary" : Str(obj, "qiPreset");
            if (!TryParsePreset(rawPreset, out var preset))
                return ReadResult<IReadOnlyDictionary<string, QiZoneDefinition>>.Refused(new Refusal(
                    "invalid_qi_definition", $"Zone definition \"{key}\" has unknown qiPreset",
                    SimulationValidation.Details(("key", JsonValue.Create(key)))));
            // minutesPerDay (blueprint local scale) collapses under D1(a): campaign
            // time is whole turns, so the week index is turn/7 regardless of scale.
            // A present minutesPerDay must still be a positive multiple of 24 when
            // authored (blueprint parse rule), otherwise the definition refuses.
            if (obj["minutesPerDay"] is not null)
            {
                var scale = SimulationSnapshotKind.AsInteger(obj["minutesPerDay"]);
                if (scale is null || scale <= 0 || scale % 24 != 0)
                    return ReadResult<IReadOnlyDictionary<string, QiZoneDefinition>>.Refused(new Refusal(
                        "invalid_qi_definition", $"Zone definition \"{key}\" requires minutesPerDay divisible by 24",
                        SimulationValidation.Details(("key", JsonValue.Create(key)))));
            }
            definitions[rawZoneId] = new QiZoneDefinition(rawZoneId, preset);
        }
        return ReadResult<IReadOnlyDictionary<string, QiZoneDefinition>>.Success(definitions);
    }

    /// <summary>
    /// Pure absorption debit. Returns the new state and how much was actually
    /// consumed (stock clamps at 0; the caller decides what a shortfall means).
    /// </summary>
    public static (QiZoneState State, double Consumed) ApplyQiAbsorption(
        QiZoneState state, string zoneId, double amount, QiPresetId presetId, int currentWeek)
    {
        var parameters = Presets[presetId];
        var previous = state.Zones.GetValueOrDefault(zoneId)
            ?? new QiZoneRecord(PresetName(presetId), parameters.Capacity, currentWeek);
        var consumed = Math.Min(Math.Max(0, amount), previous.Stock);
        var next = previous with { Stock = previous.Stock - consumed };
        var zones = new Dictionary<string, QiZoneRecord>(state.Zones, StringComparer.Ordinal)
        {
            [zoneId] = next,
        };
        return (new QiZoneState(zones), consumed);
    }

    /// <summary>Whole rounds of cultivation at `costPerRound` before the zone runs dry.</summary>
    public static long RoundsUntilEmpty(double stock, double costPerRound) =>
        !(costPerRound > 0) ? long.MaxValue : (long)Math.Floor(Math.Max(0, stock) / costPerRound);

    public ReadResult<SimulationProviderTickResult> Tick(SimulationTickContext context)
    {
        var stateResult = ParseState(context.Snapshot.ProviderStates.GetValueOrDefault(Id));
        if (!stateResult.Ok) return ReadResult<SimulationProviderTickResult>.Refused(stateResult.Refusal!);
        var definitionsResult = ReadDefinitions(context.Content);
        if (!definitionsResult.Ok) return ReadResult<SimulationProviderTickResult>.Refused(definitionsResult.Refusal!);
        var definitions = definitionsResult.Value!;

        var zones = new Dictionary<string, QiZoneRecord>(stateResult.Value!.Zones, StringComparer.Ordinal);
        var events = new List<SimulationEvent>();
        foreach (var zoneId in definitions.Keys.OrderBy(z => z, StringComparer.Ordinal))
        {
            var definition = definitions[zoneId];
            var fromWeek = QiWeekIndex(context.FromTurn);
            var toWeek = QiWeekIndex(context.ToTurn);
            var parameters = Presets[definition.PresetId];
            if (!zones.TryGetValue(zoneId, out var record))
            {
                zones[zoneId] = new QiZoneRecord(PresetName(definition.PresetId), parameters.Capacity, fromWeek);
                continue;
            }
            if (record.PresetId != PresetName(definition.PresetId))
                record = record with { PresetId = PresetName(definition.PresetId), Stock = Math.Min(record.Stock, parameters.Capacity) };
            var crossed = toWeek - Math.Max(record.RefillWeek, fromWeek);
            if (crossed > 0)
            {
                var stock = Math.Min(parameters.Capacity, record.Stock + parameters.RefillPerWeek * crossed);
                record = new QiZoneRecord(PresetName(definition.PresetId), stock, toWeek);
                events.Add(new SimulationEvent("qi.zone.refilled", new JsonObject
                {
                    ["zoneId"] = zoneId,
                    ["presetId"] = PresetName(definition.PresetId),
                    ["stock"] = stock,
                    ["capacity"] = parameters.Capacity,
                    ["weeksCrossed"] = crossed,
                }));
            }
            else if (record.RefillWeek < fromWeek)
            {
                record = record with { RefillWeek = fromWeek };
            }
            zones[zoneId] = record;
        }

        return ReadResult<SimulationProviderTickResult>.Success(
            new SimulationProviderTickResult(new QiZoneState(zones).ToNode(), events));
    }

    static string? Str(JsonObject node, string field) => node[field]?.GetValue<string>();

    static double? NumberValue(JsonNode? node)
    {
        if (node is null || CanonicalJson.KindOfPublic(node) != System.Text.Json.JsonValueKind.Number) return null;
        if (node is JsonValue value && value.TryGetValue<double>(out var d)) return d;
        return null;
    }
}
