using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.WorldSim;

/// <summary>Registry refusal codes, ported from blueprint `registry.ts`.</summary>
public static class SimulationRegistryErrorCodes
{
    public const string InvalidProvider = "invalid_provider";
    public const string DuplicateProvider = "duplicate_provider";
    public const string MissingDependency = "missing_dependency";
    public const string CyclicDependency = "cyclic_dependency";
}

/// <summary>Typed registry refusal; the engine maps it to a <see cref="Refusal"/> by name.</summary>
public sealed class SimulationProviderRegistryException : Exception
{
    public SimulationProviderRegistryException(string code, string message, IReadOnlyDictionary<string, JsonNode?>? details = null)
        : base(message)
    {
        Code = code;
        Details = details;
    }

    public string Code { get; }
    public IReadOnlyDictionary<string, JsonNode?>? Details { get; }
}

/// <summary>
/// Simulation provider registry, ported 1:1 from blueprint `registry.ts`:
/// `List()` is the stable (order, id) view; `Ordered()` validates dependsOn
/// references/cycles and returns a topological order that still prefers lower
/// `Order` then lexicographic `Id` among ready providers.
/// </summary>
public sealed class SimulationProviderRegistry
{
    readonly Dictionary<string, SimulationProvider> _providers = new(StringComparer.Ordinal);

    public void Register(SimulationProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ValidateProvider(provider);
        if (_providers.ContainsKey(provider.Id))
            throw new SimulationProviderRegistryException(
                SimulationRegistryErrorCodes.DuplicateProvider,
                $"Provider \"{provider.Id}\" is already registered",
                Details(("providerId", provider.Id)));
        _providers[provider.Id] = provider;
    }

    public SimulationProvider? Get(string providerId) => _providers.GetValueOrDefault(providerId);

    /// <summary>Stable registration view ordered by `Order` then `Id`.</summary>
    public IReadOnlyList<SimulationProvider> List() =>
        _providers.Values.OrderBy(p => p.Order).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Deterministic topological order honoring dependsOn constraints, with
    /// `Order` then `Id` as the tie-break among ready providers.
    /// </summary>
    public IReadOnlyList<SimulationProvider> Ordered()
    {
        var sorted = List();
        var byId = new Dictionary<string, SimulationProvider>(StringComparer.Ordinal);
        var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var provider in sorted)
        {
            byId[provider.Id] = provider;
            inDegree[provider.Id] = 0;
            dependents[provider.Id] = new List<string>();
        }

        foreach (var provider in sorted)
        {
            foreach (var dependencyId in provider.DependsOn ?? Array.Empty<string>())
            {
                if (!byId.ContainsKey(dependencyId))
                    throw new SimulationProviderRegistryException(
                        SimulationRegistryErrorCodes.MissingDependency,
                        $"Provider \"{provider.Id}\" depends on unregistered provider \"{dependencyId}\"",
                        Details(("providerId", provider.Id), ("dependencyId", dependencyId)));
                dependents[dependencyId].Add(provider.Id);
                inDegree[provider.Id]++;
            }
        }

        var ready = sorted.Where(p => inDegree[p.Id] == 0).ToList();
        var ordered = new List<SimulationProvider>();
        while (ready.Count > 0)
        {
            ready.Sort(CompareProviders);
            var next = ready[0];
            ready.RemoveAt(0);
            ordered.Add(next);
            foreach (var dependentId in dependents[next.Id])
            {
                var remaining = --inDegree[dependentId];
                if (remaining == 0 && byId.TryGetValue(dependentId, out var dependent))
                    ready.Add(dependent);
            }
        }

        if (ordered.Count != sorted.Count)
        {
            var placed = ordered.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var remainingIds = sorted.Where(p => !placed.Contains(p.Id)).Select(p => p.Id).ToList();
            var idNodes = new JsonArray();
            foreach (var id in remainingIds) idNodes.Add(JsonValue.Create(id));
            throw new SimulationProviderRegistryException(
                SimulationRegistryErrorCodes.CyclicDependency,
                $"Dependency cycle among providers: {string.Join(", ", remainingIds)}",
                Details(("providerIds", idNodes)));
        }
        return ordered;
    }

    static int CompareProviders(SimulationProvider left, SimulationProvider right)
    {
        var byOrder = left.Order.CompareTo(right.Order);
        return byOrder != 0 ? byOrder : string.CompareOrdinal(left.Id, right.Id);
    }

    static void ValidateProvider(SimulationProvider provider)
    {
        if (string.IsNullOrWhiteSpace(provider.Id))
            throw new SimulationProviderRegistryException(
                SimulationRegistryErrorCodes.InvalidProvider, "Provider id must be a non-empty string");
        if (string.IsNullOrWhiteSpace(provider.Version))
            throw new SimulationProviderRegistryException(
                SimulationRegistryErrorCodes.InvalidProvider,
                $"Provider \"{provider.Id}\" version must be a non-empty string",
                Details(("providerId", provider.Id)));
        if (!double.IsFinite(provider.Order))
            throw new SimulationProviderRegistryException(
                SimulationRegistryErrorCodes.InvalidProvider,
                $"Provider \"{provider.Id}\" order must be a finite number",
                Details(("providerId", provider.Id)));
        if (provider.DependsOn is not null)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dependencyId in provider.DependsOn)
            {
                if (string.IsNullOrWhiteSpace(dependencyId))
                    throw new SimulationProviderRegistryException(
                        SimulationRegistryErrorCodes.InvalidProvider,
                        $"Provider \"{provider.Id}\" dependsOn entries must be non-empty strings",
                        Details(("providerId", provider.Id)));
                if (!seen.Add(dependencyId))
                    throw new SimulationProviderRegistryException(
                        SimulationRegistryErrorCodes.InvalidProvider,
                        $"Provider \"{provider.Id}\" lists dependency \"{dependencyId}\" more than once",
                        Details(("providerId", provider.Id), ("dependencyId", dependencyId)));
            }
        }
    }

    static Dictionary<string, JsonNode?> Details(params (string Key, JsonNode? Value)[] entries)
    {
        var result = new Dictionary<string, JsonNode?>();
        foreach (var (key, value) in entries) result[key] = value;
        return result;
    }
}
