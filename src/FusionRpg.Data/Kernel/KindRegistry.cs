namespace FusionRpg.Data.Kernel;

/// <summary>Kind definition registry, ported 1:1 from blueprint `registry.ts`.</summary>
public sealed class KindRegistry
{
    readonly Dictionary<string, KindDefinition> _kinds = new(StringComparer.Ordinal);

    public void Register(KindDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        RequireNonEmpty(definition.Kind, "kind");
        RequireNonEmpty(definition.Owner, "owner");
        if (definition.SchemaVersion < 1)
            throw new ArgumentException("schemaVersion must be an integer >= 1");
        ArgumentNullException.ThrowIfNull(definition.Validate);
        if (_kinds.ContainsKey(definition.Kind))
            throw new ArgumentException($"Kind \"{definition.Kind}\" is already registered");
        _kinds[definition.Kind] = definition;
    }

    public KindDefinition? Get(string kind) => _kinds.GetValueOrDefault(kind);

    public bool Has(string kind) => _kinds.ContainsKey(kind);

    public IReadOnlyList<KindSummary> List() =>
        _kinds.Values
            .OrderBy(d => d.Kind, StringComparer.Ordinal)
            .Select(d => new KindSummary(d.Kind, d.Owner, d.SchemaVersion, d.Migrate is not null))
            .ToList();

    static void RequireNonEmpty(string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{label} must be a non-empty string");
    }
}
