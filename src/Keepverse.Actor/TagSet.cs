namespace Keepverse.Actor;

/// <summary>An unordered set of tags. As a scope it means "has all of these", so the empty set matches
/// everything; that is why it is spelled <see cref="Any"/> and never left out.</summary>
public sealed class TagSet : IEquatable<TagSet>
{
    public static readonly TagSet Any = new(Array.Empty<string>());

    readonly string[] _tags;

    TagSet(string[] tags) => _tags = tags;

    public static TagSet Of(params string[] tags) => From(tags);

    public static TagSet From(IEnumerable<string> tags)
    {
        var sorted = tags.Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToArray();
        if (sorted.Any(string.IsNullOrWhiteSpace)) throw new ActorRuleException("a tag cannot be blank");
        return sorted.Length == 0 ? Any : new TagSet(sorted);
    }

    public IReadOnlyList<string> Tags => _tags;

    public bool Has(string tag) => Array.BinarySearch(_tags, tag, StringComparer.Ordinal) >= 0;

    /// <summary>True when something carrying <paramref name="tags"/> is inside this scope.</summary>
    public bool Covers(TagSet tags) => _tags.All(tags.Has);

    public bool Equals(TagSet? other) => other is not null && _tags.SequenceEqual(other._tags, StringComparer.Ordinal);
    public override bool Equals(object? obj) => Equals(obj as TagSet);
    public override int GetHashCode() => _tags.Aggregate(17, (h, t) => unchecked(h * 31 + StringComparer.Ordinal.GetHashCode(t)));
    public override string ToString() => _tags.Length == 0 ? "any" : string.Join(" ", _tags);
}
