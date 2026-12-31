using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>One registered qi site instance (blueprint `QiSiteInstance`; expiry in turns per D1(a)).</summary>
public sealed record QiSiteInstance(
    string Id,
    string KindId,
    string? ZoneId = null,
    double? X = null,
    double? Y = null,
    double? Z = null,
    double? Level = null,
    double? Radius = null,
    int? ExpiresAtTurn = null);

/// <summary>Provider-owned qi.site state.</summary>
public sealed record QiSiteState(IReadOnlyDictionary<string, QiSiteInstance> Sites)
{
    public static QiSiteState Empty() => new(new Dictionary<string, QiSiteInstance>());

    public JsonObject ToNode()
    {
        var sites = new JsonObject();
        foreach (var (siteId, site) in Sites)
        {
            var node = new JsonObject
            {
                ["id"] = site.Id,
                ["kindId"] = site.KindId,
            };
            if (site.ZoneId is not null) node["zoneId"] = site.ZoneId;
            if (site.X is not null) node["x"] = site.X.Value;
            if (site.Y is not null) node["y"] = site.Y.Value;
            if (site.Z is not null) node["z"] = site.Z.Value;
            if (site.Level is not null) node["level"] = site.Level.Value;
            if (site.Radius is not null) node["radius"] = site.Radius.Value;
            if (site.ExpiresAtTurn is not null) node["expiresAtTurn"] = site.ExpiresAtTurn.Value;
            sites[siteId] = node;
        }
        return new JsonObject { ["sites"] = sites };
    }

    public static QiSiteState? FromSnapshot(SimulationSnapshot snapshot) =>
        QiSiteProvider.ParseState(snapshot.ProviderStates.GetValueOrDefault(QiSiteProvider.ProviderId)) is { Ok: true, Value: var value }
            ? value
            : null;
}

/// <summary>
/// Qi site provider: registered places whose registration is a pure host-applied
/// transition (<see cref="RegisterQiSite"/>); the tick only prunes expired
/// instances (turn cadence per D1(a)). Ported from blueprint `providers/qi-site.ts`.
/// </summary>
public sealed class QiSiteProvider : SimulationProvider
{
    public const string ProviderId = "qi.site";
    public const string VersionValue = "1";

    public QiSiteProvider(string version = VersionValue, int order = 111)
    {
        Version = version;
        Order = order;
    }

    public string Id => ProviderId;
    public string Version { get; }
    public int Order { get; }
    public IReadOnlyList<string>? DependsOn => null;

    static double? OptionalCoordinate(JsonObject raw, string field) =>
        raw[field] is null ? null : NumberValue(raw[field]);

    static double? NumberValue(JsonNode? node)
    {
        if (node is null || CanonicalJson.KindOfPublic(node) != System.Text.Json.JsonValueKind.Number) return null;
        return node is JsonValue value && value.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;
    }

    /// <summary>Parse/validate the provider-owned state subtree; null node = empty state.</summary>
    public static ReadResult<QiSiteState> ParseState(JsonNode? value)
    {
        if (value is null) return ReadResult<QiSiteState>.Success(QiSiteState.Empty());
        if (value is not JsonObject obj)
            return ReadResult<QiSiteState>.Refused(new Refusal("invalid_provider_state", "qi.site state must be an object"));
        if (obj["sites"] is not JsonObject sitesNode)
            return ReadResult<QiSiteState>.Refused(new Refusal("invalid_provider_state", "qi.site state requires a sites object"));

        var sites = new Dictionary<string, QiSiteInstance>(StringComparer.Ordinal);
        foreach (var (siteId, raw) in sitesNode)
        {
            if (string.IsNullOrWhiteSpace(siteId) || raw is not JsonObject record)
                return ReadResult<QiSiteState>.Refused(new Refusal(
                    "invalid_provider_state", $"qi.site site \"{siteId}\" must be an object",
                    SimulationValidation.Details(("siteId", JsonValue.Create(siteId)))));
            var kindId = Str(record, "kindId");
            if (string.IsNullOrWhiteSpace(kindId))
                return ReadResult<QiSiteState>.Refused(new Refusal(
                    "invalid_provider_state", $"qi.site site \"{siteId}\" requires a kindId",
                    SimulationValidation.Details(("siteId", JsonValue.Create(siteId)))));
            var rawId = Str(record, "id");
            if (record["id"] is not null && rawId != siteId)
                return ReadResult<QiSiteState>.Refused(new Refusal(
                    "invalid_provider_state", $"qi.site site \"{siteId}\" id must match its key",
                    SimulationValidation.Details(("siteId", JsonValue.Create(siteId)))));
            if (record["zoneId"] is not null && record["zoneId"]!.GetValueKindPublic() != System.Text.Json.JsonValueKind.String)
                return ReadResult<QiSiteState>.Refused(new Refusal(
                    "invalid_provider_state", $"qi.site site \"{siteId}\" zoneId must be a string",
                    SimulationValidation.Details(("siteId", JsonValue.Create(siteId)))));

            var x = OptionalCoordinate(record, "x");
            var y = OptionalCoordinate(record, "y");
            var z = OptionalCoordinate(record, "z");
            var level = OptionalCoordinate(record, "level");
            var radius = OptionalCoordinate(record, "radius");
            var expires = record["expiresAtTurn"] is null ? (int?)null : ToInt(record["expiresAtTurn"]);
            var anyInvalid = (record["x"] is not null && x is null)
                || (record["y"] is not null && y is null)
                || (record["z"] is not null && z is null)
                || (record["level"] is not null && level is null)
                || (record["radius"] is not null && radius is null)
                || (record["expiresAtTurn"] is not null && expires is null);
            if (anyInvalid)
                return ReadResult<QiSiteState>.Refused(new Refusal(
                    "invalid_provider_state", $"qi.site site \"{siteId}\" has a non-numeric coordinate",
                    SimulationValidation.Details(("siteId", JsonValue.Create(siteId)))));

            sites[siteId] = new QiSiteInstance(siteId, kindId!, Str(record, "zoneId"), x, y, z, level, radius, expires);
        }
        return ReadResult<QiSiteState>.Success(new QiSiteState(sites));
    }

    static int? ToInt(JsonNode? node)
    {
        var value = SimulationSnapshotKind.AsInteger(node);
        return value is null ? null : (int)value.Value;
    }

    static string? Str(JsonObject node, string field) => node[field]?.GetValue<string>();

    /// <summary>Pure registration: add or replace one site instance.</summary>
    public static QiSiteState RegisterQiSite(QiSiteState state, QiSiteInstance instance)
    {
        var sites = new Dictionary<string, QiSiteInstance>(state.Sites, StringComparer.Ordinal)
        {
            [instance.Id] = instance with { },
        };
        return new QiSiteState(sites);
    }

    /// <summary>Pure pruning of expired instances at `nowTurn`; returns removed instances.</summary>
    public static (QiSiteState State, IReadOnlyList<QiSiteInstance> Expired) PruneExpiredQiSites(QiSiteState state, int nowTurn)
    {
        var sites = new Dictionary<string, QiSiteInstance>(StringComparer.Ordinal);
        var expired = new List<QiSiteInstance>();
        foreach (var instance in state.Sites.Values)
        {
            if (instance.ExpiresAtTurn is not null && nowTurn >= instance.ExpiresAtTurn.Value)
                expired.Add(instance);
            else
                sites[instance.Id] = instance;
        }
        return (new QiSiteState(sites), expired);
    }

    public ReadResult<SimulationProviderTickResult> Tick(SimulationTickContext context)
    {
        var stateResult = ParseState(context.Snapshot.ProviderStates.GetValueOrDefault(Id));
        if (!stateResult.Ok) return ReadResult<SimulationProviderTickResult>.Refused(stateResult.Refusal!);
        var (state, expired) = PruneExpiredQiSites(stateResult.Value!, context.ToTurn);
        var events = expired.Select(instance => new SimulationEvent("qi.site.expired", new JsonObject
        {
            ["siteId"] = instance.Id,
            ["kindId"] = instance.KindId,
        })).ToList();
        return ReadResult<SimulationProviderTickResult>.Success(new SimulationProviderTickResult(state.ToNode(), events));
    }
}

internal static class JsonNodeKindCompat
{
    public static System.Text.Json.JsonValueKind GetValueKindPublic(this JsonNode? node) =>
        CanonicalJson.KindOfPublic(node);
}
