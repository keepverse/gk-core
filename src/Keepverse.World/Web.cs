namespace Keepverse.World;

/// <summary>One road between two places.</summary>
public sealed record Road(string Id, RoadEntry Kind, string A, string B, int Days);

/// <summary>Which roads join the places of one tale, and how long each is. Every place can be reached by roads with water, and one
/// great road without any is shorter than the way round it.</summary>
public sealed class Web
{
    /// <summary>So many roads meet at a place, one with another, as far as there are places for them.</summary>
    const int Ends = 3;
    const int Tries = 1000;

    static Web? _last;

    readonly WorldContent _content;
    readonly ulong _seed;

    Web(WorldContent content, ulong seed, IReadOnlyList<Road> roads) => (_content, _seed, Roads) = (content, seed, roads);

    public IReadOnlyList<Road> Roads { get; }

    /// <summary>The same for the same seed. The last one is remembered, for a page asks for it many times.</summary>
    public static Web Of(WorldContent content, ulong seed)
    {
        if (_last is { } known && known._seed == seed && known._content == content) return known;
        for (var t = 1; t <= Tries; t++)
            if (Once(content, RandomStream.Of(seed, FormattableString.Invariant($"web/{t}"))) is { } roads) return _last = new(content, seed, roads);
        throw new ContentException("roads.json: with these the great road is never shorter than the way round it");
    }

    static IReadOnlyList<Road>? Once(WorldContent content, RandomStream draw)
    {
        var (places, wet, dry) = (content.Places.All.Select(p => p.Id).ToArray(), content.Roads.All.Where(r => r.Water).ToArray(), content.Roads.All.Single(r => r.Great));
        if (wet.Length == 0) throw new ContentException("roads.json: none of them has water");
        var (roads, left) = (new List<Road>(), (from a in Enumerable.Range(0, places.Length) from b in Enumerable.Range(a + 1, places.Length - a - 1) select (A: places[a], B: places[b])).ToList());
        void Join((string A, string B) ends, RoadEntry kind)
        {
            left.Remove(ends);
            roads.Add(new(FormattableString.Invariant($"road-{roads.Count + 1}"), kind, ends.A, ends.B, draw.Between(kind.Days)));
        }
        // First every place is joined to those before it by a road with water, then as many more as there shall be.
        var joined = new HashSet<string> { places[0] };
        while (joined.Count < places.Length)
        {
            var ends = draw.Pick(left.Where(x => joined.Contains(x.A) != joined.Contains(x.B)).ToArray());
            Join(ends, draw.Pick(wet));
            joined.UnionWith(new[] { ends.A, ends.B });
        }
        var others = content.Roads.All.Where(r => !r.Great).ToArray();
        for (var more = Math.Min(left.Count, places.Length * Ends / 2 - roads.Count); more > 1; more--) Join(draw.Pick(left), draw.Pick(others));
        if (left.Count == 0) return null;
        var cut = draw.Pick(left);
        var round = Days(roads, cut.A, cut.B);
        Join(cut, dry);
        return roads[^1].Days < round ? roads : null;
    }

    /// <summary>The fewest days from one place to another.</summary>
    public static int Days(IReadOnlyList<Road> roads, string from, string to)
    {
        var (near, done) = (new Dictionary<string, int>(StringComparer.Ordinal) { [from] = 0 }, new HashSet<string>(StringComparer.Ordinal));
        while (near.Where(x => !done.Contains(x.Key)).OrderBy(x => x.Value).Select(x => x.Key).FirstOrDefault() is { } at)
        {
            if (at == to) return near[at];
            done.Add(at);
            foreach (var (next, days) in roads.Where(r => r.A == at || r.B == at).Select(r => (r.A == at ? r.B : r.A, r.Days)))
                near[next] = Math.Min(near.GetValueOrDefault(next, int.MaxValue), near[at] + days);
        }
        return int.MaxValue;
    }
}
