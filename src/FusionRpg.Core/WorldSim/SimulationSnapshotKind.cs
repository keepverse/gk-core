using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Snapshot shape constants + payload validation, ported from blueprint
/// `world-sim-engine/src/snapshot.ts`. Under D1(a) the snapshot carries
/// `LastTurn` instead of `lastMinute`; everything else is 1:1. The kernel
/// kind registration lives in FusionRpg.Data (dependency direction:
/// Data -> Core, never the reverse).
/// </summary>
public static class SimulationSnapshotKind
{
    public const int SchemaVersion = 1;
    public const int KindSchemaVersion = 1;
    public const string Owner = "world-sim";
    public const string SnapshotKind = "simulationSnapshot";

    /// <summary>Valid empty snapshot returned before any tick (revision 0, lastTurn 0).</summary>
    public static FusionRpg.Contracts.SimulationSnapshot Empty(string campaignId) => new(
        SchemaVersion, campaignId, 0, 0, new Dictionary<string, string>(), new Dictionary<string, JsonNode?>());

    /// <summary>
    /// Deep copy: provider state trees are cloned so a caller mutating a returned
    /// snapshot can never rewrite the stored one (JsonNode trees are single-parent).
    /// </summary>
    public static FusionRpg.Contracts.SimulationSnapshot Clone(FusionRpg.Contracts.SimulationSnapshot snapshot) => snapshot with
    {
        ProviderVersions = new Dictionary<string, string>(snapshot.ProviderVersions),
        ProviderStates = snapshot.ProviderStates.ToDictionary(
            kv => kv.Key, kv => kv.Value is null ? null : CanonicalJson.DeepClone(kv.Value), StringComparer.Ordinal),
    };

    /// <summary>Issues for a persisted snapshot payload; empty = valid (blueprint wording kept).</summary>
    public static IReadOnlyList<string> Validate(JsonNode? data)
    {
        if (data is not JsonObject obj) return new[] { "snapshot payload must be an object" };
        var issues = new List<string>();
        if (obj["schemaVersion"]?.GetValue<int?>() != SchemaVersion)
            issues.Add($"schemaVersion must be {SchemaVersion}");
        if (string.IsNullOrWhiteSpace(obj["campaignId"]?.GetValue<string>()))
            issues.Add("campaignId must be a non-empty string");
        if (obj["lastTurn"] is null || !IsNonNegativeInteger(obj["lastTurn"]))
            issues.Add("lastTurn must be an integer >= 0");
        var revision = obj["revision"];
        if (revision is null || !IsIntegerAtLeast(revision, 1))
            issues.Add("revision must be an integer >= 1");
        if (obj["providerVersions"] is not JsonObject versions)
        {
            issues.Add("providerVersions must be an object");
        }
        else
        {
            foreach (var (providerId, version) in versions)
            {
                if (string.IsNullOrWhiteSpace(providerId)) issues.Add("providerVersions keys must be non-empty strings");
                else if (string.IsNullOrWhiteSpace(version?.GetValue<string>()))
                    issues.Add($"providerVersions.{providerId} must be a non-empty string");
            }
        }
        if (obj["providerStates"] is not JsonObject states)
        {
            issues.Add("providerStates must be an object");
        }
        else
        {
            foreach (var (providerId, state) in states)
            {
                if (string.IsNullOrWhiteSpace(providerId)) issues.Add("providerStates keys must be non-empty strings");
                else if (!IsJsonValue(state)) issues.Add($"providerStates.{providerId} must be a JSON value");
            }
        }
        if (obj["contentDigest"] is not null && string.IsNullOrWhiteSpace(obj["contentDigest"]!.GetValue<string>()))
            issues.Add("contentDigest must be a non-empty string when provided");
        return issues;
    }

    internal static bool IsNonNegativeInteger(JsonNode? node) => IsIntegerAtLeast(node, 0);

    /// <summary>
    /// net6-safe integer probe: JsonValue&lt;int&gt; throws on GetValue&lt;double&gt;(), so try
    /// each integral CLR type first, then fall back to a double integrality check.
    /// </summary>
    internal static bool IsIntegerAtLeast(JsonNode? node, long min)
    {
        if (node is null || CanonicalJson.KindOfPublic(node) != System.Text.Json.JsonValueKind.Number) return false;
        if (node is JsonValue value)
        {
            if (value.TryGetValue<long>(out var l)) return l >= min;
            if (value.TryGetValue<int>(out var i)) return i >= min;
            if (value.TryGetValue<double>(out var d)) return d >= min && d.Equals(Math.Truncate(d));
            return false;
        }
        return false;
    }

    /// <summary>Reads an integral JSON number as long (net6-safe), or null when not an integer.</summary>
    internal static long? AsInteger(JsonNode? node)
    {
        if (node is null || CanonicalJson.KindOfPublic(node) != System.Text.Json.JsonValueKind.Number) return null;
        if (node is JsonValue value)
        {
            if (value.TryGetValue<long>(out var l)) return l;
            if (value.TryGetValue<int>(out var i)) return i;
            if (value.TryGetValue<double>(out var d) && d.Equals(Math.Truncate(d)) && Math.Abs(d) <= long.MaxValue) return (long)d;
        }
        return null;
    }

    /// <summary>Finite-number JSON tree check (blueprint `isJsonValue`). JsonNode trees from parsing always pass.</summary>
    internal static bool IsJsonValue(JsonNode? node)
    {
        if (node is null) return true;
        try
        {
            _ = CanonicalJson.KindOfPublic(node);
        }
        catch (ArgumentException)
        {
            return false; // non-finite constructed number
        }
        return CanonicalJson.KindOfPublic(node) switch
        {
            System.Text.Json.JsonValueKind.Object => ((JsonObject)node).All(kv => IsJsonValue(kv.Value)),
            System.Text.Json.JsonValueKind.Array => ((JsonArray)node).All(IsJsonValue),
            _ => true,
        };
    }
}
