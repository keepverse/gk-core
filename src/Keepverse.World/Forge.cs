namespace Keepverse.World;

/// <summary>A land and how it came out.</summary>
/// <param name="Tries">How often it was forged until it passed.</param>
/// <param name="Failed">What was wrong with those before, and with this one if it passed none of its tries.</param>
public sealed record Forged(World World, int Tries, IReadOnlyList<string> Failed);

/// <summary>Makes a land out of a record and a seed. It works in passes, each with a stream of its own, so that one pass can
/// change without moving what another draws.</summary>
public sealed class Forge
{
    /// <summary>Goes up when the same seed gives another land.</summary>
    public const int Version = 1;
    public const int Most = 5;

    /// <summary>From no one place may more of the land be seen than so many hexes in a hundred.</summary>
    const int TooWide = 45;

    readonly WorldContent _content;
    readonly Func<string, string, RandomStream, IReadOnlyDictionary<string, int>> _census;

    /// <param name="census">How many of a kind live in a place of that strength; only the game knows what its creatures are worth.</param>
    public Forge(WorldContent content, Func<string, string, RandomStream, IReadOnlyDictionary<string, int>> census) => (_content, _census) = (content, census);

    public Forged Make(string land, ulong seed)
    {
        var failed = new List<string>();
        for (var t = 1; ; t++)
        {
            var world = Once(_content.Lands[land], seed, t);
            var wrong = Check(world);
            if (wrong is null) return new(world, t, failed);
            failed.Add(wrong);
            if (t == Most) return new(world, t, failed);
        }
    }

    World Once(LandEntry land, ulong seed, int attempt)
    {
        RandomStream Draw(string pass) => RandomStream.Of(seed, FormattableString.Invariant($"forge/{land.Id}/{pass}/{attempt}"));
        var t = _content.Tuning;
        var grid = Page.GridOf(land.Wide, land.High);
        var ground = new char[grid.Count];
        Array.Fill(ground, _content.Plain.Sign);
        int Column(int h) => h % land.Wide;
        int Row(int h) => h / land.Wide;
        int FromRim(int h) => Math.Min(Math.Min(Column(h), land.Wide - 1 - Column(h)), Math.Min(Row(h), land.High - 1 - Row(h)));

        // 1. The camp on one of the short sides, and the other middles as far from each other as they get.
        var draw = Draw("middles");
        var left = draw.Chance(50);
        var middles = new List<int> { draw.Between((land.High / 4, land.High * 3 / 4)) * land.Wide + (left ? 3 : land.Wide - 4) };
        var inside = Enumerable.Range(0, grid.Count).Where(h => FromRim(h) >= 2).ToArray();
        while (middles.Count < land.Zones.Count)
            middles.Add(draw.Pick(inside, 24).OrderByDescending(h => middles.Min(m => grid.Distance(m, h))).First());

        // 2. Each grows over the ground beside it, some steps quicker than others, until all is taken.
        draw = Draw("parts");
        var pace = Enumerable.Range(0, grid.Count).Select(_ => draw.Between((2, 6))).ToArray();
        var part = Grow(grid, middles, pace);

        // 3. Which parts are joined: a way to each, the nearer ones first, and a few more.
        draw = Draw("links");
        var borders = new Dictionary<(int, int), List<int>>();
        for (var h = 0; h < grid.Count; h++)
            foreach (var n in Around(grid, h).Where(n => part[n] > part[h]))
                (borders.TryGetValue((part[h], part[n]), out var all) ? all : borders[(part[h], part[n])] = new List<int>()).Add(h);
        var pairs = borders.Where(b => b.Value.Count >= 4).Select(b => b.Key).OrderBy(p => p).ToArray();
        var links = Tree(draw, land.Zones.Count, pairs);
        links.UnionWith(pairs.Where(p => !links.Contains(p) && draw.Chance(t.Means("spare", land.Spare))));
        var depth = Depth(land.Zones.Count, links);

        // 4. A ridge or a stream along every border, and a gap in it where two parts are joined.
        draw = Draw("ridges");
        var (stone, water, brush) = (_content[t.Ridge].Sign, _content[t.Stream].Sign, _content[t.Thicket].Sign);
        foreach (var ((a, b), hexes) in borders.OrderBy(x => x.Key))
        {
            var wall = draw.Chance(t.Means("ridges", land.Ridges)) ? stone : water;
            foreach (var h in hexes.Distinct()) ground[h] = wall;
        }
        draw = Draw("gaps");
        var kept = new HashSet<int>(grid.Hexes.Select((_, h) => h).Where(h => grid.Distance(h, middles[0]) <= 2));
        var gate = Draw("gates");
        var grown = new HashSet<int>();
        foreach (var link in links.OrderBy(x => x))
        {
            var gap = draw.Pick(borders[link].Distinct().Where(h => FromRim(h) >= 1).DefaultIfEmpty(borders[link][0]).ToArray());
            foreach (var h in Enumerable.Range(0, grid.Count).Where(h => grid.Distance(h, gap) <= 1)) kept.Add(h);
            // Only the border itself is grown over, and never the first way out of the camp's part.
            if (gate.Chance(t.Means("gates", land.Gates)) && link != links.Where(l => l.Item1 == 0).OrderBy(l => l).FirstOrDefault())
                grown.UnionWith(borders.Values.SelectMany(b => b).Where(h => grid.Distance(h, gap) <= 1));
        }

        // 5. What grows and lies inside.
        foreach (var (pass, sign, word, kind) in new[] { ("brush", brush, land.Brush, "brush"), ("water", water, land.Water, "water"), ("stone", stone, land.Stone, "stone") })
        {
            draw = Draw(pass);
            // So many hexes in a hundred, in patches.
            for (var left2 = grid.Count * t.Means(kind, word) / 100; left2 > 0;)
            {
                var patch = Patch(grid, draw, draw.Between(sign == stone ? (1, 3) : (3, 9)), h => ground[h] == _content.Plain.Sign && !kept.Contains(h));
                if (patch.Count == 0) break;
                foreach (var h in patch) ground[h] = sign;
                left2 -= patch.Count;
            }
        }
        foreach (var h in kept) ground[h] = grown.Contains(h) ? _content[t.Gate].Sign : _content.Plain.Sign;
        foreach (var h in Enumerable.Range(0, grid.Count).Where(h => grid.Distance(h, middles[0]) <= 2)) ground[h] = _content.Plain.Sign;

        // 6. What nobody can reach, not even by working their way through, is part of the ridge.
        bool Opens(int h) => _content[ground[h]] is var g && (g.Cost is not null || g.Id == t.Gate);
        var walk = grid.Steps(middles[0], Opens);
        for (var h = 0; h < grid.Count; h++) if (walk[h] < 0) ground[h] = stone;

        // 7. Where too much can be seen from one place, a thicket grows into the view.
        draw = Draw("views");
        for (var n = 0; n < 8; n++)
        {
            var widest = Widest(grid, ground, n);
            if (widest.View * 100 < grid.Count * (TooWide - 8)) break;
            var start = draw.Pick(Enumerable.Range(0, grid.Count).Where(h => grid.Distance(h, widest.Hex) is >= 2 and <= 5 && !kept.Contains(h) && ground[h] == _content.Plain.Sign).DefaultIfEmpty(widest.Hex).ToArray());
            foreach (var h in Patch(grid, draw, 5, h => grid.Distance(h, start) <= 2 && !kept.Contains(h) && ground[h] == _content.Plain.Sign)) ground[h] = brush;
        }

        // 8. Who lives there, and what can be found.
        var names = Draw("names").Pick(land.Names, land.Zones.Count);
        var zones = middles.Select((m, i) => new Zone(names[i], depth[i], land.Zones[Math.Min(depth[i], land.Zones.Count - 1)], m)).ToArray();
        var pieces = new List<Piece>();
        var far = Ways.From(grid, middles[0], 400, h => Opens(h) ? _content[ground[h]].Cost ?? 1 : null);
        foreach (var (kind, stand, n) in land.Wild.Select((s, i) => (Kinds.Wild, s, i)).Concat(land.Things.Select((s, i) => (Kinds.Thing, s, i))).Where(x => !x.s.Later))
        {
            draw = Draw(FormattableString.Invariant($"{kind}/{n}"));
            // A part that deep, or the nearest to it. Things go first where there is none yet, so that every name leads to something.
            var of = pieces.Where(p => p.Kind == kind).ToArray();
            var zone = Enumerable.Range(0, zones.Length).Where(z => zones[z].Depth == 0 == (stand.Zone == 0))
                .OrderBy(z => of.Count(p => part[p.At] == z)).ThenBy(z => Math.Abs(zones[z].Depth - stand.Zone)).ThenBy(z => links.Count(l => l.Item1 == z || l.Item2 == z)).ThenBy(z => z).First();
            var spots = Enumerable.Range(0, grid.Count).Where(h => part[h] == zone && walk[h] > 4 && _content[ground[h]].Cost is not null && ground[h] != water && pieces.All(p => grid.Distance(p.At, h) >= 3)).ToArray();
            if (stand.Beside is { } beside && spots.Where(h => Around(grid, h).Any(x => _content[ground[x]].Id == beside)).ToArray() is { Length: > 0 } next) spots = next;
            if (spots.Length == 0) continue;
            // Creatures keep away from where one comes in; things are what a place is known for.
            var at = stand.Near ? draw.Pick(spots.OrderBy(far.CostOf).ThenBy(h => h).Take(8).ToArray()) : kind == Kinds.Thing ? draw.Pick(spots.OrderBy(h => grid.Distance(h, middles[zone])).ThenBy(h => h).Take(5).ToArray())
                : draw.Pick(spots, 6).OrderByDescending(far.CostOf).First();
            pieces.Add(kind == Kinds.Wild ? new(FormattableString.Invariant($"wild-{n + 1}"), kind, stand.What, at, _census(stand.What, zones[zone].Strength, draw))
                : new(FormattableString.Invariant($"thing-{n + 1}"), kind, stand.What, at, new Dictionary<string, int>(), _content.Things[stand.What].Start, 1));
        }

        // 9. Some parts are known by name before anyone has been there.
        var known = Draw("names/known").Pick(Enumerable.Range(1, zones.Length - 1).ToArray(), t.Landmarks).Append(0).OrderBy(z => z).ToArray();
        IReadOnlyList<string> Lines(Func<int, char> of) => Enumerable.Range(0, land.High).Select(r => new string(Enumerable.Range(r * land.Wide, land.Wide).Select(of).ToArray())).ToArray();
        return new(new Page(land.Id, Version, seed, Lines(h => ground[h]), Lines(h => (char)('a' + part[h])), zones, middles[0]), 1,
            new Dictionary<int, Laid>(), pieces, new Memory(new int[grid.Count], new Dictionary<int, string>(), Array.Empty<Sighting>(), known), Array.Empty<Done>());
    }

    /// <summary>What makes a land not worth walking, or null.</summary>
    string? Check(World w)
    {
        var (page, grid) = (w.Page, w.Page.Grid);
        var land = _content.Lands[page.Land];
        var open = Enumerable.Range(0, grid.Count).Where(h => Land.GroundAt(_content, w, h).Cost is not null).ToArray();
        if (w.Pieces.Count < land.Wild.Concat(land.Things).Count(s => !s.Later)) return "something found no place";
        if (open.Length * 100 < grid.Count * 60) return "too little to walk on";
        if (page.Zones.Any(z => open.Count(h => page.ZoneAt(h) == z) < 24)) return "a part is too small";
        if (page.Zones.Max(z => z.Depth) < 2) return "everything lies beside the camp";
        foreach (var z in page.Zones.Where(z => z.Depth > 0))
            // Whoever goes to the end of a way finds something there.
            if (w.Pieces.All(p => page.ZoneAt(p.At) != z) && Ends(page, grid, w, z)) return "a dead end holds nothing";
        return Widest(grid, Enumerable.Range(0, grid.Count).Select(page.SignAt).ToArray(), 0).View * 100 > grid.Count * TooWide ? "too much can be seen from one place" : null;
    }

    /// <summary>The place with the widest view, looked for in every seventh hex.</summary>
    (int View, int Hex) Widest(Grid grid, char[] ground, int from)
    {
        var hides = ground.Select(g => _content[g].Hides).ToArray();
        Func<int, bool> blocks = i => hides[i];
        var widest = (View: 0, Hex: 0);
        for (var h = from % 7; h < grid.Count; h += 7)
        {
            if (_content[ground[h]].Cost is null) continue;
            var view = 0;
            for (var to = 0; to < grid.Count; to++) if (grid.Clear(h, to, blocks)) view++;
            if (view > widest.View) widest = (view, h);
        }
        return widest;
    }

    /// <summary>A part with one neighbour that can be walked to.</summary>
    bool Ends(Page page, Grid grid, World w, Zone z) => Enumerable.Range(0, grid.Count).Where(h => page.ZoneAt(h) == z && Land.GroundAt(_content, w, h).Cost is not null)
        .SelectMany(h => Around(grid, h)).Where(n => page.ZoneAt(n) != z && Land.GroundAt(_content, w, n).Cost is not null).Select(n => page.ZoneAt(n).Name).Distinct().Count() <= 1;

    static IEnumerable<int> Around(Grid grid, int h) => Enumerable.Range(0, 6).Select(d => grid.Neighbour(h, d)).Where(n => n >= 0);

    /// <summary>Which of the starts each hex is nearest to, when every hex takes its own time to cross.</summary>
    static int[] Grow(Grid grid, IReadOnlyList<int> starts, IReadOnlyList<int> pace)
    {
        var owner = new int[grid.Count];
        Array.Fill(owner, -1);
        var waiting = new SortedSet<(int When, int Hex, int Who)>(starts.Select((s, i) => (0, s, i)));
        while (waiting.Count > 0)
        {
            var (when, hex, who) = waiting.Min;
            waiting.Remove((when, hex, who));
            if (owner[hex] >= 0) continue;
            owner[hex] = who;
            foreach (var n in Around(grid, hex).Where(n => owner[n] < 0)) waiting.Add((when + pace[n], n, who));
        }
        return owner;
    }

    /// <summary>A way from the first to every other, never through more than it takes.</summary>
    static HashSet<(int, int)> Tree(RandomStream draw, int count, IReadOnlyList<(int A, int B)> pairs)
    {
        var (joined, links) = (new HashSet<int> { 0 }, new HashSet<(int, int)>());
        while (joined.Count < count)
        {
            var next = pairs.Where(p => joined.Contains(p.A) != joined.Contains(p.B)).ToArray();
            if (next.Length == 0) break;
            var link = draw.Pick(next);
            links.Add(link);
            joined.Add(link.A);
            joined.Add(link.B);
        }
        return links;
    }

    static int[] Depth(int count, IReadOnlySet<(int A, int B)> links)
    {
        var depth = new int[count];
        Array.Fill(depth, count - 1);
        depth[0] = 0;
        for (var i = 0; i < count; i++)
            foreach (var (a, b) in links) (depth[a], depth[b]) = (Math.Min(depth[a], depth[b] + 1), Math.Min(depth[b], depth[a] + 1));
        return depth;
    }

    static IReadOnlyList<int> Patch(Grid grid, RandomStream draw, int size, Func<int, bool> free)
    {
        var (patch, next) = (new List<int>(), Enumerable.Range(0, grid.Count).Where(free).ToArray());
        while (patch.Count < size && next.Length > 0)
        {
            patch.Add(draw.Pick(next));
            next = patch.SelectMany(h => Around(grid, h)).Where(h => free(h) && !patch.Contains(h)).Distinct().OrderBy(h => h).ToArray();
        }
        return patch;
    }
}
