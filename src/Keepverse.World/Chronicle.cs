namespace Keepverse.World;

/// <summary>What a kind of fact is made of. Whoever writes facts declares theirs, so that a reader knows what to expect.</summary>
/// <param name="Numbers">What is counted in it, by name; a fact has all of them.</param>
/// <param name="Words">What is named in it, by name; a fact has all of them.</param>
public sealed record FactKind(string Id, IReadOnlyList<string> Numbers, IReadOnlyList<string> Words)
{
    /// <summary>A number that makes a fact worth telling when it has never been so high, or so low.</summary>
    public IReadOnlyList<Record> Records { get; init; } = Array.Empty<Record>();

    /// <summary>A word that is worth telling when it comes up three times in a row, or more.</summary>
    public string? Streak { get; init; }

    /// <param name="Name">What the fact is then: "longest", "narrowest".</param>
    /// <param name="When">Only among facts whose streak word is this one.</param>
    public sealed record Record(string Name, string Number, bool Highest, string? When = null);
}

/// <summary>One thing that happened. It holds no sentence: any teller, in any language, can tell it its own way.</summary>
/// <param name="Number">Its place in the order of things. Order goes by this, never by a clock.</param>
/// <param name="Key">Made from what caused it, so that the same cause never leaves two facts.</param>
/// <param name="Who">Ids of those it is about; the first is who did it.</param>
/// <param name="KnownTo">Who could know it. <see cref="Chronicle.Everyone"/> for what nobody could miss.</param>
/// <param name="Notable">Why it is worth telling, worked out when it was written.</param>
public sealed record Fact(int Number, string Key, int Day, string Place, string Kind, IReadOnlyList<string> Who, IReadOnlyDictionary<string, int> Numbers,
    IReadOnlyDictionary<string, string> Words, string? Because, IReadOnlyList<string> KnownTo, IReadOnlyList<string> Notable);

/// <summary>What happened, once and for good. It is only ever added to. What is not written down when it happens can never
/// be told later.</summary>
public sealed record Chronicle
{
    public const string Everyone = "everyone";

    public IReadOnlyList<Fact> Facts { get; init; } = Array.Empty<Fact>();

    /// <summary>The chronicle with one fact more, or as it was when this has been written already.</summary>
    public Chronicle Write(FactKind kind, string key, int day, string place, IReadOnlyList<string> who, IReadOnlyDictionary<string, int> numbers,
        IReadOnlyDictionary<string, string> words, IReadOnlyList<string> knownTo, string? because = null)
    {
        if (Facts.Any(f => f.Key == key)) return this;
        if (!kind.Numbers.OrderBy(n => n).SequenceEqual(numbers.Keys.OrderBy(n => n)) || !kind.Words.OrderBy(w => w).SequenceEqual(words.Keys.OrderBy(w => w)))
            throw new ArgumentException($"a '{kind.Id}' has the numbers {string.Join(", ", kind.Numbers)} and the words {string.Join(", ", kind.Words)}");
        if (who.Count == 0) throw new ArgumentException($"'{key}' is about nobody");
        var fact = new Fact(Facts.Count + 1, key, day, place, kind.Id, who.ToArray(), new SortedDictionary<string, int>(numbers.ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal),
            new SortedDictionary<string, string>(words.ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal), because, knownTo.ToArray(), Array.Empty<string>());
        return this with { Facts = Facts.Append(fact with { Notable = Notable(kind, fact).ToArray() }).ToArray() };
    }

    /// <summary>The one way to read it. Whoever asks for somebody gets what that one could know, and no more.</summary>
    /// <param name="since">Facts after this number.</param>
    public IEnumerable<Fact> Read(int since = 0, string? about = null, string? place = null, IReadOnlyCollection<string>? kinds = null, string? knownTo = null) => Facts.Where(f =>
        f.Number > since && (about is null || f.Who.Contains(about)) && (place is null || f.Place == place) && (kinds is null || kinds.Contains(f.Kind))
        && (knownTo is null || f.KnownTo.Contains(knownTo) || f.KnownTo.Contains(Everyone)));

    IEnumerable<string> Notable(FactKind kind, Fact fact)
    {
        // Among its own: the same kind of thing done by the same one.
        var before = Facts.Where(f => f.Kind == kind.Id && f.Who[0] == fact.Who[0]).ToArray();
        // The first time with somebody, not the first time at all: everyone met for the first time is worth a line.
        if (!before.Any(f => f.Who.Skip(1).SequenceEqual(fact.Who.Skip(1)))) yield return "first";
        foreach (var r in kind.Records)
        {
            if (r.When is not null && (kind.Streak is not { } word || fact.Words[word] != r.When)) continue;
            var rivals = before.Where(f => r.When is null || f.Words[kind.Streak!] == r.When).Select(f => f.Numbers[r.Number]).ToArray();
            // One of something is no record.
            if (rivals.Length > 0 && rivals.All(n => r.Highest ? fact.Numbers[r.Number] > n : fact.Numbers[r.Number] < n)) yield return r.Name;
        }
        if (kind.Streak is { } streak && 1 + before.Reverse().TakeWhile(f => f.Words[streak] == fact.Words[streak]).Count() is var times and >= 3) yield return $"{fact.Words[streak]}-{times}";
    }
}
