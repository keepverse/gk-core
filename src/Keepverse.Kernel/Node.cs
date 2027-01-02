using System.Text.Json;

namespace Keepverse.Kernel;

/// <summary>A JSON object read strictly: every error names the file and record, and a field nobody asked for
/// is an error.</summary>
public sealed class Node
{
    readonly JsonElement _json;
    readonly HashSet<string> _unread = new(StringComparer.Ordinal);

    public Node(JsonElement json, string where)
    {
        Where = where;
        _json = json;
        if (json.ValueKind != JsonValueKind.Object) throw Wrong("expected an object");
        foreach (var p in json.EnumerateObject())
            if (!_unread.Add(p.Name)) throw Wrong($"field '{p.Name}' is given twice");
    }

    public string Where { get; }

    public ContentException Wrong(string what) => new($"{Where}: {what}");

    /// <summary>The fields nobody has read yet.</summary>
    public IReadOnlyList<string> Names => _unread.OrderBy(k => k, StringComparer.Ordinal).ToArray();

    public bool Has(string name) => _json.TryGetProperty(name, out _);

    /// <summary>A field that may be a number or the name of something says which.</summary>
    public bool IsText(string name) => _json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String;

    JsonElement Get(string name)
    {
        _unread.Remove(name);
        return _json.TryGetProperty(name, out var v) ? v : throw Wrong($"field '{name}' is missing");
    }

    public string Text(string name) => Get(name) is { ValueKind: JsonValueKind.String } v && v.GetString() is { Length: > 0 } s
        ? s : throw Wrong($"field '{name}' must be text");

    public string? TextOrNull(string name) => Has(name) ? Text(name) : null;

    public decimal Number(string name) => AsNumber(Get(name), name);

    public decimal Number(string name, decimal otherwise) => Has(name) ? Number(name) : otherwise;

    public int Int(string name) => Number(name) is var n && n == Math.Truncate(n) ? (int)n : throw Wrong($"field '{name}' must be a whole number");

    public int Int(string name, int otherwise) => Has(name) ? Int(name) : otherwise;

    public bool Flag(string name) => Has(name) && Get(name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw Wrong($"field '{name}' must be true or false"),
    };

    public T Word<T>(string name) where T : struct, Enum => AsWord<T>(Text(name), name);

    public T Word<T>(string name, T otherwise) where T : struct, Enum => Has(name) ? Word<T>(name) : otherwise;

    public Node Child(string name) => new(Get(name), $"{Where}, {name}");

    public IReadOnlyList<Node> Children(string name) => !Has(name) ? Array.Empty<Node>()
        : List(name).Select((e, i) => new Node(e, $"{Where}, {name} {i + 1}")).ToArray();

    public IReadOnlyList<string> Texts(string name) => !Has(name) ? Array.Empty<string>()
        : List(name).Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! : throw Wrong($"field '{name}' must list texts")).ToArray();

    public IReadOnlyList<decimal> Numbers(string name)
    {
        var v = Get(name);
        return v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(e => AsNumber(e, name)).ToArray() : new[] { AsNumber(v, name) };
    }

    public Hex Hex(string name) => AsHex(Get(name), name);

    public IReadOnlyList<Hex> Hexes(string name) => List(name).Select(e => AsHex(e, name)).ToArray();

    /// <summary>An object whose keys are data: scores, ground changes.</summary>
    public IReadOnlyList<(string Key, T Value)> Map<T>(string name, Func<Node, string, T> read) => Has(name) ? Child(name).All(read) : Array.Empty<(string, T)>();

    /// <summary>Everything in it, when it is itself such an object.</summary>
    public IReadOnlyList<(string Key, T Value)> All<T>(Func<Node, string, T> read) => _unread.OrderBy(k => k, StringComparer.Ordinal).ToArray().Select(k => (k, read(this, k))).ToArray();

    public void End()
    {
        if (_unread.Count > 0) throw Wrong($"unknown field '{string.Join("', '", _unread.OrderBy(n => n, StringComparer.Ordinal))}'");
    }

    IEnumerable<JsonElement> List(string name) => Get(name) is { ValueKind: JsonValueKind.Array } v
        ? v.EnumerateArray() : throw Wrong($"field '{name}' must be a list");

    decimal AsNumber(JsonElement e, string name) => e.ValueKind == JsonValueKind.Number && e.TryGetDecimal(out var d)
        ? d : throw Wrong($"field '{name}' must be a number");

    Hex AsHex(JsonElement e, string name) => e.ValueKind == JsonValueKind.Array && e.GetArrayLength() == 2
        ? new Hex((int)AsNumber(e[0], name), (int)AsNumber(e[1], name)) : throw Wrong($"field '{name}' must be [q, r]");

    T AsWord<T>(string text, string name) where T : struct, Enum =>
        Enum.GetNames<T>().FirstOrDefault(n => string.Equals(n, text, StringComparison.OrdinalIgnoreCase)) is { } found
            ? Enum.Parse<T>(found)
            : throw Wrong($"field '{name}': '{text}' is not one of {string.Join(", ", Enum.GetNames<T>())}");
}
