using Keepverse.World;

namespace Keepverse.Rpg;

/// <summary>How wild creatures live on the land. They keep to a home, sleep where their kind sleeps and go to drink every so many
/// days, so whoever knows the habit knows where they will be. What is left alone grows, and an empty place does not stay empty.</summary>
public sealed class Herds : IWorldPart
{
    /// <summary>What a wild legion on the land counts beside its bodies.</summary>
    public const string Full = "full", Level = "level", Stacks = "stacks", Home = "home", Thirst = "thirst";

    readonly RpgContent _content;
    readonly WorldContent _world;

    public Herds(RpgContent content, WorldContent world) => (_content, _world) = (content, world);

    public string Id => "herds";

    /// <summary>How many live in a place of that strength, for a hero of this level. Who comes along is not asked.</summary>
    public IReadOnlyDictionary<string, int> Census(string what, string strength, int hero, RandomStream draw)
    {
        var (species, rule) = (_content.Species[what], LandPart.Rule(_content, strength));
        var (level, bodies) = WildMaker.Census(_content, species, rule, hero, draw);
        return new Dictionary<string, int> { [Marching.Bodies] = bodies, [Full] = bodies, [Level] = level, [Stacks] = rule.Wild.Stacks, [Thirst] = draw.Below(species.Wild!.DrinksEvery) };
    }

    public void Night(Door door, RandomStream draw)
    {
        foreach (var p in door.World.Of(Kinds.Wild).ToArray())
        {
            if (p[Home] == 0) door.Through(Hand.Sim, Id, new World.Change.Count(p.Id, Home, p.At + 1));
            Roam(door, door.World.Find(p.Id)!, RandomStream.Of(door.World.Page.Seed, FormattableString.Invariant($"{Id}/{p.Id}/{door.World.Day}")));
            if ((door.World.Day + 1) % 7 == 0 && p[Marching.Bodies] < p[Full]) door.Through(Hand.Sim, Id, new World.Change.Count(p.Id, Marching.Bodies, Math.Min(p[Full], p[Marching.Bodies] + Math.Max(1, p[Marching.Bodies] / 10))));
        }
        Arrive(door, draw);
    }

    void Roam(Door door, Piece p, RandomStream draw)
    {
        var (w, grid, wild) = (door.World, door.World.Page.Grid, _content.Species[p.What].Wild!);
        LandGround Ground(int h) => Land.GroundAt(_world, w, h);
        int? Cost(int h) => w.Pieces.Any(o => o.At == h && o.Id != p.Id && o.Stands) ? null : Ground(h).Cost;
        var home = p[Home] - 1;
        var near = Ways.From(grid, home, 400, h => h == p.At ? Ground(h).Cost : Cost(h));
        // Whose sleeping place is gone, burnt or cut, looks for the nearest other one and stays there.
        if (!Enumerable.Range(0, grid.Count).Any(h => near.Reaches(h) && near.CostOf(h) <= wild.Range && Ground(h).Id == wild.SleepsIn)
            && Enumerable.Range(0, grid.Count).Where(h => near.Reaches(h) && Ground(h).Id == wild.SleepsIn).OrderBy(near.CostOf).ThenBy(h => h).Cast<int?>().FirstOrDefault() is { } other)
        {
            door.Through(Hand.Sim, Id, new World.Change.Count(p.Id, Home, other + 1));
            home = other;
            near = Ways.From(grid, home, 400, h => h == p.At ? Ground(h).Cost : Cost(h));
        }
        var around = Enumerable.Range(0, grid.Count).Where(h => near.Reaches(h) && Ground(h).Id != wild.DrinksAt).ToArray();
        var thirsty = (w.Day + 1 + p[Thirst]) % wild.DrinksEvery == 0;
        // To the nearest water, always the same; otherwise to one of the places where they can lie down.
        int? goal = thirsty
            ? around.Where(h => Enumerable.Range(0, 6).Select(d => grid.Neighbour(h, d)).Any(n => n >= 0 && Ground(n).Id == wild.DrinksAt)).OrderBy(near.CostOf).ThenBy(h => h).Cast<int?>().FirstOrDefault()
            : around.Where(h => Ground(h).Id == wild.SleepsIn && near.CostOf(h) <= wild.Range).DefaultIfEmpty(home).ToArray() is var beds ? draw.Pick(beds) : home;
        if (goal is not { } to || to == p.At) return;
        var ways = Ways.From(grid, p.At, 400, Cost);
        if (!ways.Reaches(to)) return;
        var walked = ways.To(to).TakeWhile(h => ways.CostOf(h) <= wild.Roams).ToArray();
        if (walked.Length == 0) return;
        var there = walked[^1];
        door.Through(Hand.Sim, Id, new World.Change.Move(p.Id, there));
        Tread(door, grid, p, walked, Id);
        door.Tell("roamed", there, p.Id, null, Hand.Sim, Id);
    }

    /// <summary>Whoever reads the ground can follow them, hex by hex, and see how many they were.</summary>
    internal static void Tread(Door door, Grid grid, Piece p, IReadOnlyList<int> walked, string because)
    {
        foreach (var (from, on) in walked.Prepend(p.At).Zip(walked))
            door.Tell(Signs.Trod, from, p.Id, null, Hand.Sim, because, (Marching.Way, grid.Hexes[from].DirectionTo(grid.Hexes[on])), (Marching.Bodies, p[Marching.Bodies]));
    }

    /// <summary>Where the land has room for a legion and there is none, one comes in some night, from where nobody looks.</summary>
    void Arrive(Door door, RandomStream draw)
    {
        var (w, land) = (door.World, _world.Lands[door.World.Page.Land]);
        var hero = w.Of(Kinds.Legion).Select(l => l[Level]).DefaultIfEmpty(1).Max();
        for (var i = 0; i < land.Wild.Count; i++)
        {
            var place = FormattableString.Invariant($"wild-{i + 1}");
            if (w.Pieces.Any(p => p.Id == place || p.Id.StartsWith(place + ".", StringComparison.Ordinal)) || !draw.Chance(20)) continue;
            var (what, grid) = (land.Wild[i].What, w.Page.Grid);
            var sight = Sight.Of(_world, w);
            var zones = w.Page.Zones.Where(z => z.Depth >= Math.Min(land.Wild[i].Zone, w.Page.Zones.Max(x => x.Depth))).ToArray();
            var spots = Enumerable.Range(0, grid.Count).Where(h => zones.Contains(w.Page.ZoneAt(h)) && Land.GroundAt(_world, w, h).Id == _content.Species[what].Wild!.SleepsIn && !sight.Contains(h)
                && w.Pieces.All(p => grid.Distance(p.At, h) >= 4)).ToArray();
            if (spots.Length == 0) continue;
            var at = draw.Pick(spots);
            door.Through(Hand.Sim, Id, new World.Change.Put(new(FormattableString.Invariant($"{place}.{w.Day}"), Kinds.Wild, what, at, Census(what, w.Page.ZoneAt(at).Strength, hero, draw))));
            w = door.World;
        }
    }

    /// <summary>People come by the camp and tell what they saw, more or less where it was.</summary>
    public void Camp(Door door, RandomStream draw)
    {
        var (w, grid) = (door.World, door.World.Page.Grid);
        var stale = w.Of(Kinds.Wild).Where(p => w.Memory.Pieces.FirstOrDefault(s => s.Piece.Id == p.Id) is not { } s || w.Day - s.Day >= 3).ToArray();
        foreach (var p in draw.Pick(stale, 2))
        {
            var about = Enumerable.Range(0, grid.Count).Where(h => grid.Distance(h, p.At) is 1 or 2 && Land.GroundAt(_world, w, h).Cost is not null).DefaultIfEmpty(p.At).ToArray();
            door.Hear(new(p with { At = draw.Pick(about) }, w.Day));
        }
    }
}
