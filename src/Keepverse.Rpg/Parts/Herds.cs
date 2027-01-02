using Keepverse.World;

namespace Keepverse.Rpg;

/// <summary>How wild creatures live on the land. They keep to a home, sleep where their kind sleeps and go to drink every so many
/// days, so whoever knows the habit knows where they will be. What is left alone grows, and an empty place does not stay empty.</summary>
public sealed class Herds : IWorldPart
{
    /// <summary>What a wild legion on the land counts beside its bodies.</summary>
    public const string Full = "full", Level = "level", Stacks = "stacks", Home = "home", Round = "round";
    /// <summary>The day until which it sits in a pit.</summary>
    public const string Held = "held";

    readonly RpgRules _rules;
    readonly RpgContent _content;
    readonly WorldContent _world;

    public Herds(RpgRules rules, WorldContent world) => (_rules, _content, _world) = (rules, rules.Content, world);

    public string Id => "herds";

    /// <summary>How many live in a place of that strength, for a hero of this level. Who comes along is not asked.</summary>
    public IReadOnlyDictionary<string, int> Census(string what, string strength, int hero, RandomStream draw)
    {
        var (species, rule) = (_content.Species[what], LandPart.Rule(_content, strength));
        var (level, bodies) = WildMaker.Census(_content, species, rule, hero, draw);
        return new Dictionary<string, int> { [Marching.Bodies] = bodies, [Full] = bodies, [Level] = level, [Stacks] = rule.Wild.Stacks, [Round] = draw.Below(species.Wild!.Rounds.Count) };
    }

    /// <summary>The hero's level when somebody was last on the land.</summary>
    const string Known = "hero";

    public void Night(Door door, RandomStream draw)
    {
        if (door.World.Of(Kinds.Legion).Select(l => l[Level]).DefaultIfEmpty(0).Max() is var level and > 0 && door.World.Notes.GetValueOrDefault(Known) != level) door.Through(Hand.Sim, Id, new World.Change.Note(Known, level));
        foreach (var p in door.World.Of(Kinds.Wild).ToArray())
        {
            if (p[Home] == 0) door.Through(Hand.Sim, Id, new World.Change.Count(p.Id, Home, p.At + 1));
            Roam(door, door.World.Find(p.Id)!, RandomStream.Of(door.World.Page.Seed, FormattableString.Invariant($"{Id}/{p.Id}/{door.World.Day}")));
            // Whoever has gone on in the meantime grows no more here.
            if ((door.World.Day + 1) % 7 == 0 && door.World.Find(p.Id) is { } still && still[Marching.Bodies] < still[Full]) door.Through(Hand.Sim, Id, new World.Change.Count(p.Id, Marching.Bodies, Math.Min(still[Full], still[Marching.Bodies] + Math.Max(1, still[Marching.Bodies] / 10))));
        }
        MoveOn(door);
        Arrive(door);
    }

    /// <summary>Which part of its rounds a day has a legion at.</summary>
    public static Haunt Today(WildRule wild, Piece p, int day) => wild.Rounds[(day + p[Round]) % wild.Rounds.Count];

    void Roam(Door door, Piece p, RandomStream draw)
    {
        if (p[Held] > door.World.Day) return;
        var (w, grid, wild) = (door.World, door.World.Page.Grid, _content.Species[p.What].Wild!);
        LandGround Ground(int h) => Land.GroundAt(_world, w, h);
        // Who flies crosses everything alike, and comes down only where one can stand.
        var flies = Flies(_rules, p);
        bool Stand(int h) => Ground(h).Cost is not null && w.Pieces.All(o => o.At != h || o.Id == p.Id || !o.Stands);
        int? Cost(int h) => flies ? 1 : Stand(h) ? Felt(_world, w, h) : null;
        var home = p[Home] - 1;
        var near = Ways.From(grid, home, 400, h => h == p.At ? Ground(h).Cost ?? 1 : Cost(h));
        // Whose sleeping place is gone, burnt or cut, looks for the nearest other one and stays there.
        if (wild.Rounds.Contains(Haunt.Sleep) && !Enumerable.Range(0, grid.Count).Any(h => near.Reaches(h) && near.CostOf(h) <= wild.Range && Ground(h).Id == wild.SleepsIn)
            && Enumerable.Range(0, grid.Count).Where(h => near.Reaches(h) && Ground(h).Id == wild.SleepsIn).OrderBy(near.CostOf).ThenBy(h => h).Cast<int?>().FirstOrDefault() is { } other)
        {
            door.Through(Hand.Sim, Id, new World.Change.Count(p.Id, Home, other + 1));
            home = other;
            near = Ways.From(grid, home, 400, h => h == p.At ? Ground(h).Cost : Cost(h));
        }
        var around = Enumerable.Range(0, grid.Count).Where(h => near.Reaches(h) && Stand(h) && Ground(h).Id != wild.DrinksAt).ToArray();
        // Who only came for what the land had become goes on when that is over, unless somebody of ours is looking.
        if (_world.Lands[w.Page.Land].Wild.Any(s => s.Later && s.What == p.What) && !Enumerable.Range(0, grid.Count).Any(h => near.Reaches(h) && Ground(h).Id == wild.SleepsIn) && !Sight.Of(_world, w).Contains(p.At))
        {
            door.Through(Hand.Sim, Id, new World.Change.Take(p.Id));
            return;
        }
        int? goal = Today(wild, p, w.Day + 1) switch
        {
            // Nobody forgets to drink, or to come home. On any other day they go for what they smell.
            Haunt.Sleep or Haunt.Far when Fortunes.Near(_world, w, p) is { } bait && Stand(bait.At) => bait.At,
            // To the nearest water, always the same.
            Haunt.Drink => around.Where(h => Enumerable.Range(0, 6).Select(d => grid.Neighbour(h, d)).Any(n => n >= 0 && Ground(n).Id == wild.DrinksAt)).OrderBy(near.CostOf).ThenBy(h => h).Cast<int?>().FirstOrDefault(),
            Haunt.Sleep => draw.Pick(around.Where(h => Ground(h).Id == wild.SleepsIn && near.CostOf(h) <= wild.Range).DefaultIfEmpty(home).ToArray()),
            Haunt.Far => draw.Pick(around.Where(h => near.CostOf(h) <= wild.Range && near.CostOf(h) * 2 > wild.Range).DefaultIfEmpty(home).ToArray()),
            _ => home,
        };
        if (goal is not { } to || to == p.At) return;
        var ways = Ways.From(grid, p.At, 400, Cost);
        if (!ways.Reaches(to)) return;
        var walked = ways.To(to).TakeWhile(h => ways.CostOf(h) <= wild.Roams).ToArray();
        while (walked.Length > 0 && !Stand(walked[^1])) walked = walked[..^1];
        if (!flies) walked = UpToPit(_world, w, walked);
        if (walked.Length == 0) return;
        var there = walked[^1];
        door.Through(Hand.Sim, Id, new World.Change.Move(p.Id, there));
        if (!flies) Tread(door, grid, p, walked, Id);
        door.Tell("roamed", there, p.Id, null, Hand.Sim, Id);
        if (!flies) Hold(door, _world, p.Id, Id);
    }

    /// <summary>What a hex costs a creature that looks at it: nobody sees a pit from above.</summary>
    internal static int? Felt(WorldContent c, World.World w, int hex) => Land.GroundAt(c, w, hex) is { Holds: false } ground ? ground.Cost : c.Plain.Cost;

    internal static bool Flies(RpgRules rules, Piece p) => rules.Stats(Build.Stack(rules.Content, p.What, Math.Max(1, p[Level]), 1, Side.Enemy)).Is("Flying");

    /// <summary>A way ends in the first pit on it.</summary>
    internal static int[] UpToPit(WorldContent c, World.World w, int[] way) => Array.FindIndex(way, h => Land.GroundAt(c, w, h).Holds) is var n and >= 0 ? way[..(n + 1)] : way;

    /// <summary>Whoever has gone into a pit sits there all the next day, and the pit is spent.</summary>
    internal static void Hold(Door door, WorldContent c, string who, string because)
    {
        var p = door.World.Find(who)!;
        if (!Land.GroundAt(c, door.World, p.At).Holds) return;
        door.Through(Hand.Sim, because, new World.Change.Ground(p.At, c.Plain.Id), new World.Change.Count(who, Held, door.World.Day + 1));
        door.Tell("held", p.At, who, null, Hand.Sim, because, (Marching.Bodies, p[Marching.Bodies]));
    }

    /// <summary>Whoever reads the ground can follow them, hex by hex, and see how many they were.</summary>
    internal static void Tread(Door door, Grid grid, Piece p, IReadOnlyList<int> walked, string because)
    {
        foreach (var (from, on) in walked.Prepend(p.At).Zip(walked))
            door.Tell(Signs.Trod, from, p.Id, null, Hand.Sim, because, (Marching.Way, grid.Hexes[from].DirectionTo(grid.Hexes[on])), (Marching.Bodies, p[Marching.Bodies]));
    }

    /// <summary>A legion the hero has outgrown is worth nobody's while. Some night it goes, if nobody looks, and another comes.</summary>
    void MoveOn(Door door)
    {
        var (w, hero, sight) = (door.World, Math.Max(1, door.World.Notes.GetValueOrDefault(Known)), Sight.Of(_world, door.World));
        foreach (var p in w.Of(Kinds.Wild).Where(p => p.State is null && !sight.Contains(p.At)).ToArray())
            if (p[Level] + _content.Tuning.Outgrown <= Math.Max(1, hero + LandPart.Rule(_content, StrengthAt(w, p[Home] > 0 ? p[Home] - 1 : p.At)).Levels)
                && RandomStream.Of(w.Page.Seed, FormattableString.Invariant($"{Id}/on/{p.Id}/{w.Day}")).Chance(20)) door.Through(Hand.Sim, Id, new World.Change.Take(p.Id));
    }

    /// <summary>Some settle right behind the tents, where nobody is expected: they are like those of the first part after it.</summary>
    string StrengthAt(World.World w, int hex) => w.Page.ZoneAt(hex) is { Depth: > 0 } zone ? zone.Strength : _world.Lands[w.Page.Land].Zones[1];

    /// <summary>Where the land has room for a legion and there is none, one comes in some night, from where nobody looks.</summary>
    void Arrive(Door door)
    {
        var (w, land) = (door.World, _world.Lands[door.World.Page.Land]);
        var hero = Math.Max(1, w.Notes.GetValueOrDefault(Known));
        for (var i = 0; i < land.Wild.Count; i++)
        {
            var place = FormattableString.Invariant($"wild-{i + 1}");
            if (w.Pieces.Any(p => p.Id == place || p.Id.StartsWith(place + ".", StringComparison.Ordinal)) ) continue;
            // A draw of its own, so that one empty place has no say in who comes to another.
            var draw = RandomStream.Of(w.Page.Seed, FormattableString.Invariant($"{Id}/{place}/{w.Day}"));
            // A land that has become what somebody likes does not wait long for them.
            if (!draw.Chance(land.Wild[i].Later ? 40 : 30)) continue;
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

    /// <summary>A land is never silent for long: when nobody has known of any creature for some days, somebody on the road tells of the nearest.</summary>
    public void Morning(Door door, string because)
    {
        var w = door.World;
        if (w.Of(Kinds.Legion).FirstOrDefault() is not { } us || w.Memory.Pieces.Any(s => s.Piece.Kind == Kinds.Wild && w.Day - s.Day < 3)) return;
        if (w.Of(Kinds.Wild).OrderBy(p => w.Page.Grid.Distance(p.At, us.At)).ThenBy(p => p.Id, StringComparer.Ordinal).FirstOrDefault() is not { } near) return;
        About(door, near, RandomStream.Of(w.Page.Seed, FormattableString.Invariant($"{Id}/road/{w.Day}")));
        door.Tell("heard", door.World.Memory.Pieces.First(s => s.Piece.Id == near.Id).Piece.At, near.Id, null, Hand.Player, because);
    }

    void About(Door door, Piece p, RandomStream draw)
    {
        var (w, grid) = (door.World, door.World.Page.Grid);
        var sight = Sight.Of(_world, w);
        // Nobody is told to be where everybody can see that there is nobody.
        var about = Enumerable.Range(0, grid.Count).Where(h => grid.Distance(h, p.At) is 1 or 2 && !sight.Contains(h) && Land.GroundAt(_world, w, h).Cost is not null).DefaultIfEmpty(p.At).ToArray();
        door.Hear(new(p with { At = draw.Pick(about) }, w.Day));
    }

    /// <summary>People come by the camp and tell what they saw, more or less where it was.</summary>
    public void Camp(Door door, RandomStream draw)
    {
        var w = door.World;
        var stale = w.Of(Kinds.Wild).Where(p => w.Memory.Pieces.FirstOrDefault(s => s.Piece.Id == p.Id) is not { } s || w.Day - s.Day >= 3).ToArray();
        foreach (var p in draw.Pick(stale, 2)) About(door, p, draw);
    }
}
