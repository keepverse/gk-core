using System.Text.Json;

namespace Keepverse.Kernel;

/// <summary>Something is wrong with the content or a save; the message says where.</summary>
public sealed class ContentException : Exception
{
    public ContentException(string message) : base(message) { }
}

/// <summary>What every content record has: an id, a name and one line of text for the player.</summary>
public abstract record Entry(string Id, string Name, string Text)
{
    /// <summary>What no other record of its kind does. A record that cannot say it should not exist.</summary>
    public string Only { get; init; } = "";
}

/// <summary>Records of one kind, in file order. File order is the order random picks use.</summary>
public sealed class Book<T> where T : Entry
{
    readonly Dictionary<string, T> _byId;

    public Book(string kind, IReadOnlyList<T> all)
    {
        (Kind, All, _byId) = (kind, all, new Dictionary<string, T>(StringComparer.Ordinal));
        foreach (var e in all)
            if (!_byId.TryAdd(e.Id, e)) throw new ContentException($"{kind}, {e.Id}: the id is used twice");
    }

    public string Kind { get; }
    public IReadOnlyList<T> All { get; }
    public bool Has(string id) => _byId.ContainsKey(id);
    public T this[string id] => _byId.TryGetValue(id, out var e) ? e : throw new ContentException($"{Kind}: no record '{id}'");
    public T? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>Reads a list of records. An error names the file and the record, and a field nobody reads is an error.</summary>
    /// <param name="only">Every record must say what no other of its kind does.</param>
    public static Book<T> Read(string file, JsonElement root, Func<Node, T> read, bool only = false)
    {
        if (root.ValueKind != JsonValueKind.Array) throw new ContentException($"{file}: expected a list of records");
        return new Book<T>(file, root.EnumerateArray().Select((e, i) =>
        {
            var id = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : $"record {i + 1}";
            var node = new Node(e, $"{file}, {id}");
            var entry = read(node);
            if (only) entry = entry with { Only = node.Text("only") };
            node.End();
            return entry;
        }).ToArray());
    }
}
