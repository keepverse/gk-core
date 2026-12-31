using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>One zone cooldown record (blueprint `ZoneCooldownRecord`, turn cadence per D1(a)).</summary>
public sealed record ZoneCooldownRecord(
    int CooldownUntilTurn,
    int RespawnAtTurn,
    long ClearedCount,
    string? LastEncounterId = null);

/// <summary>Provider-owned zone state subtree.</summary>
public sealed record ZoneCooldownState(IReadOnlyDictionary<string, ZoneCooldownRecord> Zones)
{
    public static ZoneCooldownState Empty() => new(new Dictionary<string, ZoneCooldownRecord>());

    /// <summary>Parses this provider's subtree from a snapshot; null when absent/invalid (caller decides).</summary>
    public static ZoneCooldownState? FromSnapshot(SimulationSnapshot snapshot) =>
        ZoneCooldownProvider.ParseState(snapshot.ProviderStates.GetValueOrDefault(ZoneCooldownProvider.ProviderId)) is { Ok: true, Value: var value }
            ? value
            : null;

    public JsonObject ToNode()
    {
        var zones = new JsonObject();
        foreach (var (zoneId, record) in Zones)
            zones[zoneId] = ZoneCooldownProvider.RecordNode(record);
        return new JsonObject { ["zones"] = zones };
    }
}

/// <summary>Static zone definition from pinned content (`encounterZone:&lt;zoneId&gt;`), turn cadence per D1(a).</summary>
public sealed record ZoneCooldownDefinition(string ZoneId, int CooldownTurns, int RespawnTurns);

/// <summary>
/// Baseline zone cooldown/respawn provider, ported from blueprint
/// `providers/zone-cooldown.ts` with the D1(a) re-expression: definition values
/// are authored in turns (`cooldownTurns`/`respawnTurns`, respawn &gt;= 1,
/// cooldown &lt;= respawn); legacy minute fields in content are refused by name
/// during a content audit, never silently converted. Tick emits
/// `zone.cooldown.started` (window `[from, to)`) and `zone.respawn.ready`
/// (window `(from, to]`) so contiguous windows report each boundary once.
/// </summary>
public sealed class ZoneCooldownProvider : SimulationProvider
{
    public const string ProviderId = "zone.cooldown";
    public const string VersionValue = "1";
    public const string DefinitionContentKind = "encounterZone";

    public ZoneCooldownProvider(string version = VersionValue, int order = 100)
    {
        Version = version;
        Order = order;
    }

    public string Id => ProviderId;
    public string Version { get; }
    public int Order { get; }
    public IReadOnlyList<string>? DependsOn => null;

    public static string DefinitionKeyPrefix => SimulationContent.ContentRefKey(new ContentRef(DefinitionContentKind, "", "1"));

    public static string DefinitionContentKey(string zoneId) =>
        SimulationContent.ContentRefKey(new ContentRef(DefinitionContentKind, zoneId, "1"));

    public static ContentRef DefinitionRef(string zoneId, string version = "1", string? digest = null) =>
        new(DefinitionContentKind, zoneId, version, digest);

    public static JsonObject RecordNode(ZoneCooldownRecord record)
    {
        var node = new JsonObject
        {
            ["cooldownUntilTurn"] = record.CooldownUntilTurn,
            ["respawnAtTurn"] = record.RespawnAtTurn,
            ["clearedCount"] = record.ClearedCount,
        };
        if (record.LastEncounterId is not null) node["lastEncounterId"] = record.LastEncounterId;
        return node;
    }

    /// <summary>Parse/validate the provider-owned state subtree; null node = empty state.</summary>
    public static ReadResult<ZoneCooldownState> ParseState(JsonNode? value)
    {
        if (value is null) return ReadResult<ZoneCooldownState>.Success(ZoneCooldownState.Empty());
        if (value is not JsonObject obj)
            return ReadResult<ZoneCooldownState>.Refused(new Refusal("invalid_provider_state", "zone.cooldown state must be an object"));
        if (obj["zones"] is not JsonObject zonesNode)
            return ReadResult<ZoneCooldownState>.Refused(new Refusal("invalid_provider_state", "zone.cooldown state requires a zones object"));

        var zones = new Dictionary<string, ZoneCooldownRecord>(StringComparer.Ordinal);
        foreach (var (zoneId, raw) in zonesNode)
        {
            if (string.IsNullOrWhiteSpace(zoneId) || raw is not JsonObject record)
                return ReadResult<ZoneCooldownState>.Refused(new Refusal(
                    "invalid_provider_state", $"zone.cooldown zone \"{zoneId}\" must be an object",
                    SimulationValidation.Details(("zoneId", JsonValue.Create(zoneId)))));
            var cooldownUntil = IntValue(record["cooldownUntilTurn"]);
            var respawnAt = IntValue(record["respawnAtTurn"]);
            var clearedCount = IntValue(record["clearedCount"]);
            if (cooldownUntil is null || respawnAt is null || clearedCount is null)
                return ReadResult<ZoneCooldownState>.Refused(new Refusal(
                    "invalid_provider_state", $"zone.cooldown zone \"{zoneId}\" requires non-negative integer timers/counts",
                    SimulationValidation.Details(("zoneId", JsonValue.Create(zoneId)))));
            var lastEncounterId = record["lastEncounterId"]?.GetValue<string>();
            if (record["lastEncounterId"] is not null && string.IsNullOrWhiteSpace(lastEncounterId))
                return ReadResult<ZoneCooldownState>.Refused(new Refusal(
                    "invalid_provider_state", $"zone.cooldown zone \"{zoneId}\" lastEncounterId must be a non-empty string",
                    SimulationValidation.Details(("zoneId", JsonValue.Create(zoneId)))));
            zones[zoneId] = new ZoneCooldownRecord(cooldownUntil.Value, respawnAt.Value, clearedCount.Value, lastEncounterId);
        }
        return ReadResult<ZoneCooldownState>.Success(new ZoneCooldownState(zones));
    }

    /// <summary>Parse pinned `encounterZone:&lt;zoneId&gt;` content entries into definitions.</summary>
    public static ReadResult<IReadOnlyDictionary<string, ZoneCooldownDefinition>> ReadDefinitions(
        IReadOnlyDictionary<string, JsonNode?>? content)
    {
        var definitions = new Dictionary<string, ZoneCooldownDefinition>(StringComparer.Ordinal);
        if (content is null) return ReadResult<IReadOnlyDictionary<string, ZoneCooldownDefinition>>.Success(definitions);
        var prefix = DefinitionKeyPrefix;
        foreach (var key in content.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal))
        {
            var raw = content[key];
            if (raw is not JsonObject obj)
                return ReadResult<IReadOnlyDictionary<string, ZoneCooldownDefinition>>.Refused(new Refusal(
                    "invalid_zone_definition", $"Zone definition \"{key}\" must be an object",
                    SimulationValidation.Details(("key", JsonValue.Create(key)))));
            var suffix = key[prefix.Length..];
            var rawZoneId = obj["zoneId"]?.GetValue<string>() ?? suffix;
            if (string.IsNullOrWhiteSpace(rawZoneId))
                return ReadResult<IReadOnlyDictionary<string, ZoneCooldownDefinition>>.Refused(new Refusal(
                    "invalid_zone_definition", $"Zone definition \"{key}\" requires a zoneId",
                    SimulationValidation.Details(("key", JsonValue.Create(key)))));
            if (rawZoneId != suffix)
                return ReadResult<IReadOnlyDictionary<string, ZoneCooldownDefinition>>.Refused(new Refusal(
                    "invalid_zone_definition", $"Zone definition key \"{key}\" does not match zoneId \"{rawZoneId}\"",
                    SimulationValidation.Details(("key", JsonValue.Create(key)), ("zoneId", JsonValue.Create(rawZoneId)))));
            var cooldown = IntValue(obj["cooldownTurns"]);
            var respawn = IntValue(obj["respawnTurns"]);
            if (cooldown is null || respawn is null || respawn < 1 || respawn < cooldown)
                return ReadResult<IReadOnlyDictionary<string, ZoneCooldownDefinition>>.Refused(new Refusal(
                    "invalid_zone_definition",
                    $"Zone definition \"{key}\" requires integers 0 <= cooldownTurns <= respawnTurns and respawnTurns >= 1",
                    SimulationValidation.Details(("key", JsonValue.Create(key)))));
            definitions[rawZoneId] = new ZoneCooldownDefinition(rawZoneId, cooldown.Value, respawn.Value);
        }
        return ReadResult<IReadOnlyDictionary<string, ZoneCooldownDefinition>>.Success(definitions);
    }

    /// <summary>
    /// Pure zone outcome application (blueprint `applyZoneOutcome`): only
    /// cleared/defeated outcomes change state, and the definition is always
    /// resolved by the caller from pinned content. Returns the next state
    /// (the SAME instance when unchanged, which the engine treats as
    /// `outcome_not_applicable`) plus the affected zone record node.
    /// </summary>
    public static (ZoneCooldownState State, JsonNode? RecordNode) ApplyOutcome(
        ZoneCooldownState state, ZoneOutcomeCommand outcome, ZoneCooldownDefinition definition)
    {
        if (outcome.Outcome is not ("cleared" or "defeated")) return (state, RecordOrNull(state, outcome.ZoneId));
        var previous = state.Zones.GetValueOrDefault(outcome.ZoneId);
        var encounterId = outcome.EncounterId ?? previous?.LastEncounterId;
        var next = new ZoneCooldownRecord(
            outcome.Turn + definition.CooldownTurns,
            outcome.Turn + definition.RespawnTurns,
            (previous?.ClearedCount ?? 0) + 1,
            encounterId);
        var zones = new Dictionary<string, ZoneCooldownRecord>(state.Zones, StringComparer.Ordinal)
        {
            [outcome.ZoneId] = next,
        };
        return (new ZoneCooldownState(zones), RecordNode(next));
    }

    static JsonNode? RecordOrNull(ZoneCooldownState state, string zoneId) =>
        state.Zones.TryGetValue(zoneId, out var record) ? RecordNode(record) : null;

    public ReadResult<SimulationProviderTickResult> Tick(SimulationTickContext context)
    {
        var stateResult = ParseState(context.Snapshot.ProviderStates.GetValueOrDefault(Id));
        if (!stateResult.Ok) return ReadResult<SimulationProviderTickResult>.Refused(stateResult.Refusal!);
        var definitionsResult = ReadDefinitions(context.Content);
        if (!definitionsResult.Ok) return ReadResult<SimulationProviderTickResult>.Refused(definitionsResult.Refusal!);
        var definitions = definitionsResult.Value!;

        var zones = new Dictionary<string, ZoneCooldownRecord>(stateResult.Value!.Zones, StringComparer.Ordinal);
        foreach (var zoneId in definitions.Keys.OrderBy(z => z, StringComparer.Ordinal))
        {
            if (!zones.ContainsKey(zoneId))
                zones[zoneId] = new ZoneCooldownRecord(0, 0, 0);
        }

        var events = new List<SimulationEvent>();
        foreach (var zoneId in zones.Keys.OrderBy(z => z, StringComparer.Ordinal))
        {
            var entry = zones[zoneId];
            if (entry.ClearedCount <= 0 || entry.RespawnAtTurn <= 0) continue;
            if (definitions.TryGetValue(zoneId, out var definition))
            {
                var cooldownStartTurn = entry.CooldownUntilTurn - definition.CooldownTurns;
                if (context.FromTurn <= cooldownStartTurn && cooldownStartTurn < context.ToTurn)
                    events.Add(new SimulationEvent("zone.cooldown.started", EventPayload(zoneId, entry)));
            }
            if (context.FromTurn < entry.RespawnAtTurn && entry.RespawnAtTurn <= context.ToTurn)
                events.Add(new SimulationEvent("zone.respawn.ready", EventPayload(zoneId, entry)));
        }

        var state = new ZoneCooldownState(zones);
        return ReadResult<SimulationProviderTickResult>.Success(new SimulationProviderTickResult(state.ToNode(), events));
    }

    static JsonObject EventPayload(string zoneId, ZoneCooldownRecord entry)
    {
        var payload = new JsonObject
        {
            ["zoneId"] = zoneId,
            ["cooldownUntilTurn"] = entry.CooldownUntilTurn,
            ["respawnAtTurn"] = entry.RespawnAtTurn,
            ["clearedCount"] = entry.ClearedCount,
        };
        if (entry.LastEncounterId is not null) payload["lastEncounterId"] = entry.LastEncounterId;
        return payload;
    }

    internal static int? IntValue(JsonNode? node)
    {
        var value = SimulationSnapshotKind.AsInteger(node);
        if (value is null || value < 0 || value > int.MaxValue) return null;
        return (int)value.Value;
    }
}
