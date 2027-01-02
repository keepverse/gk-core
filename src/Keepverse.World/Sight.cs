namespace Keepverse.World;

/// <summary>What can be seen from where legions stand. Brush and stone hide what is behind them, never themselves.</summary>
public static class Sight
{
    public static IReadOnlySet<int> Of(WorldContent c, World w)
    {
        var seen = new SortedSet<int>();
        foreach (var l in w.Of(Kinds.Legion)) seen.UnionWith(From(c, w, l.At, l[Marching.Creeps] > 0 ? c.Tuning.CreepSight : c.Tuning.Sight));
        return seen;
    }

    public static IEnumerable<int> From(WorldContent c, World w, int at, int far)
    {
        var grid = w.Page.Grid;
        return Enumerable.Range(0, grid.Count).Where(h => grid.Distance(at, h) <= far && grid.Clear(at, h, i => Land.GroundAt(c, w, i).Hides));
    }
}

/// <summary>The land as the player has reason to think it is. Screens, previews and plans read this and nothing else.</summary>
public sealed class Belief
{
    readonly WorldContent _content;
    readonly World _world;
    readonly Lazy<IReadOnlySet<int>> _sight;
    readonly Lazy<int?[]> _costs;

    internal Belief(WorldContent content, World world) => (_content, _world, _sight, _costs) = (content, world, new(() => Sight.Of(content, world)), new(Costs));

    public int Day => _world.Day;
    public Grid Grid => _world.Page.Grid;
    public int Camp => _world.Page.Camp;
    public IEnumerable<Piece> Legions => _world.Of(Kinds.Legion);
    public IReadOnlyList<Sighting> Pieces => _world.Memory.Pieces;
    public bool InSight(int hex) => _sight.Value.Contains(hex);

    /// <summary>The day a hex was last seen, or 0.</summary>
    public int SeenOn(int hex) => _world.Memory.Days[hex];

    /// <summary>Null where nobody has been.</summary>
    public LandGround? GroundAt(int hex) => SeenOn(hex) == 0 ? null : _world.Memory.Grounds.TryGetValue(hex, out var then) ? _content[then] : Land.GroundAt(_content, _world, hex);

    /// <summary>Zones known by name, each with the hex where its name is written: its middle, also when nobody has seen it.</summary>
    public IEnumerable<(Zone Zone, bool Seen)> Names => _world.Memory.Names.Select(n => _world.Page.Zones[n]).Select(z => (z, SeenOn(z.Centre) > 0));

    /// <summary>What it costs to enter a hex, as far as anyone knows: the unknown is taken for open.</summary>
    public int? CostAt(int hex) => _costs.Value[hex];

    int?[] Costs()
    {
        var costs = Enumerable.Range(0, Grid.Count).Select(h => (GroundAt(h) ?? _content.Plain).Cost).ToArray();
        foreach (var s in _world.Memory.Pieces.Where(s => s.Piece.Kind == Kinds.Wild)) costs[s.Piece.At] = null;
        return costs;
    }

    /// <summary>A world that holds this and no more. What nobody has seen is open and empty in it.</summary>
    public World Imagined()
    {
        var page = _world.Page;
        var rows = Enumerable.Range(0, page.High).Select(r => new string(Enumerable.Range(0, page.Wide).Select(c => (GroundAt(r * page.Wide + c) ?? _content.Plain).Sign).ToArray())).ToArray();
        return _world with
        {
            Page = page with { Rows = rows }, Grounds = new Dictionary<int, string>(), Orders = Array.Empty<Done>(),
            Pieces = Legions.Concat(Pieces.Where(s => _content[rows[s.Piece.At / page.Wide][s.Piece.At % page.Wide]].Cost is not null).Select(s => s.Piece)).ToArray(),
            Memory = _world.Memory with { Grounds = new Dictionary<int, string>(), Pieces = Pieces.Select(s => s with { Hearsay = false }).ToArray() },
        };
    }
}
