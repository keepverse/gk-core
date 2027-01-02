namespace Keepverse.Rpg;

/// <summary>Where a skill may be aimed, and which hexes it then covers.</summary>
internal static class Aim
{
    public static IEnumerable<int> Targets(BattleState s, Fighter f, Ability a)
    {
        switch (a.Skill.Shape)
        {
            case Shape.Single or Shape.Foe:
                return s.Living.Where(o => o.Side != f.Side && Reaches(s, f.At, o.At, a)).Select(o => o.At);
            case Shape.Dash:
                return s.Living.Where(o => o.Side != f.Side && DashPath(s, f, a, o.At) is not null).Select(o => o.At);
            case Shape.Arc:
                return Hexes(s, i => i != f.At && Reaches(s, f.At, i, a) && !s.Grounds[i].BlocksMove);
            case Shape.Line:
                return Hexes(s, i => f.Hex.StraightTo(s.Field.Hexes[i]) >= 0 && Reaches(s, f.At, i, a) && !s.Grounds[i].BlocksMove);
            case Shape.Charge:
                // It takes a run-up: nobody lowers the head at someone who stands beside them.
                return s.Living.Where(o => o.Side != f.Side && ChargePath(s, f.At, f.Hex.StraightTo(o.Hex), a).Skip(1).Contains(o.At)).Select(o => o.At);
            case Shape.Leap:
                return Hexes(s, i => s.At(i) is null && !s.Grounds[i].BlocksMove && f.Hex.DistanceTo(s.Field.Hexes[i]) <= a.Range);
            case Shape.Friend:
                // Nobody takes their own place.
                var apart = a.Skill.Status is { } status && s.Content.Statuses[status].Redirects;
                return s.Living.Where(o => o.Side == f.Side && f.Hex.DistanceTo(o.Hex) <= a.Range && !(apart && o.Id == f.Id)).Select(o => o.At);
            case Shape.Fallen:
                return s.All.Where(o => o.Side == f.Side && o.Fell && !o.Left && !o.GotUp && o.Build.Unique && o.StartBodies > 0 && f.Hex.DistanceTo(o.Hex) <= a.Range && s.At(o.At) is null).Select(o => o.At).Distinct();
            case Shape.Anyone:
                return s.Living.Where(o => o.Id != f.Id && f.Hex.DistanceTo(o.Hex) <= a.Range && !Fixed(f, o, a)).Select(o => o.At);
            case Shape.Walk:
                return Paths.Of(s, f, a.Range).Reachable;
            case Shape.Ground:
                return Hexes(s, i => i != f.At && Reaches(s, f.At, i, a) && !s.Grounds[i].BlocksMove && s.Grounds[i].Id != a.Skill.Makes);
            case Shape.Order:
                return Followers(s, f).SelectMany(t => s.Living.Where(o => o.Side != f.Side && Answer(s, f, t, o) is not null)).Select(o => o.At).Distinct();
            default:
                return Array.Empty<int>();
        }
    }

    /// <summary>Nothing moves this one, or the one who would have to change places with it.</summary>
    public static bool Fixed(Fighter f, Fighter other, Ability a) => other.Stats.Is("Rooted") || a.Skill.Swaps && f.Stats.Is("Rooted");

    /// <summary>In range, and in sight when the skill is ranged.</summary>
    public static bool Reaches(BattleState s, int from, int to, Ability a) =>
        s.Field.Hexes[from].DistanceTo(s.Field.Hexes[to]) <= a.Range && (!a.Ranged || s.Field.Clear(from, to, i => s.Grounds[i].BlocksSight));

    /// <summary>Every hex the skill covers when aimed there, in the order they are hit.</summary>
    public static IReadOnlyList<int> Area(BattleState s, int from, int at, Ability a)
    {
        var (origin, target) = (s.Field.Hexes[from], s.Field.Hexes[at]);
        if (a.Skill.Marks is { } marks) return Area(s, from, at, s.All.First(f => f.Alive && f.At == from).Stats.Ability(marks));
        switch (a.Skill.Shape)
        {
            case Shape.Arc:
                var ring = Ring(origin, origin.DistanceTo(target));
                var middle = ring.IndexOf(target);
                var arc = new List<Hex> { target };
                for (var i = 1; i <= a.Radius && arc.Count < ring.Count; i++)
                {
                    arc.Add(ring[(middle + i) % ring.Count]);
                    if (arc.Count < ring.Count) arc.Add(ring[(middle - i + ring.Count) % ring.Count]);
                }
                return arc.Select(s.Field.IndexOf).Where(i => i >= 0).ToArray();
            case Shape.Line:
                var direction = Hex.Directions[origin.DirectionTo(target)];
                var line = Enumerable.Range(1, origin.DistanceTo(target)).Select(i => s.Field.IndexOf(origin + direction * i));
                return line.Concat(Within(s, target, a.Radius)).Where(i => i != from).Distinct().ToArray();
            case Shape.Charge:
                return ChargePath(s, from, origin.StraightTo(target), a);
            case Shape.Burst:
                return Within(s, target, a.Radius).ToArray();
            default:
                return new[] { at };
        }
    }

    /// <summary>The hexes a dash enters before it hits, or null when the way is not free.</summary>
    public static IReadOnlyList<int>? DashPath(BattleState s, Fighter f, Ability a, int at)
    {
        var target = s.Field.Hexes[at];
        var direction = f.Hex.StraightTo(target);
        var distance = f.Hex.DistanceTo(target);
        if (direction < 0 || distance > a.Range) return null;
        var path = Enumerable.Range(1, distance - 1).Select(i => s.Field.IndexOf(f.Hex + Hex.Directions[direction] * i)).ToArray();
        var flies = f.Flies;
        bool Free(int i) => s.At(i) is null && !s.Grounds[i].BlocksMove;
        return path.Length == 0 || (flies ? Free(path[^1]) : path.All(Free)) ? path : null;
    }

    /// <summary>The hexes of a charge that way: to the end of its run, or to the first thing that does not move out of the
    /// way, which is the last of them.</summary>
    public static IReadOnlyList<int> ChargePath(BattleState s, int from, int direction, Ability a)
    {
        var path = new List<int>();
        for (var (hex, n) = (from, 0); direction >= 0 && n < a.Range && (hex = s.Field.Neighbour(hex, direction)) >= 0; n++)
        {
            path.Add(hex);
            if (s.Grounds[hex].BlocksMove) break;
        }
        return path;
    }

    /// <summary>Nothing will come of it: whoever lowered the head was moved away from there.</summary>
    public static bool Lost(BattleState s, Mark m) => m.From >= 0 && s.All[m.Owner].At != m.From && s.All[m.Owner].Stats.Ability(m.Skill).Skill.Shape == Shape.Charge;

    /// <summary>Where a mark will land as the field is now: stone may have fallen into the way of a charge, or out of it.</summary>
    public static IReadOnlyList<int> Covered(BattleState s, Mark m) => s.All[m.Owner].Stats.Ability(m.Skill) is { Skill.Shape: Shape.Charge } a
        ? ChargePath(s, m.From, s.Field.Hexes[m.From].StraightTo(s.Field.Hexes[m.Hexes[0]]), a) : m.Hexes;

    /// <summary>Who carries out this fighter's orders.</summary>
    public static IEnumerable<Fighter> Followers(BattleState s, Fighter f) => f.Stats.Is("SelfOrder") ? new[] { f }
        : s.Living.Where(o => o.Side == f.Side && o.IsManagedBy(f));

    /// <summary>The way a follower takes before it can Strike the target: empty when it need not move, null when it cannot.</summary>
    public static IReadOnlyList<int>? Answer(BattleState s, Fighter leader, Fighter follower, Fighter target)
    {
        if (follower.Stats.Strike is not { } id) return null;
        var strike = follower.Stats.Ability(id);
        if (Reaches(s, follower.At, target.At, strike)) return Array.Empty<int>();
        var march = follower.Id == leader.Id ? 0 : Rounding.HalfUp(leader.Stats.Share("march"));
        if (march == 0) return null;
        var paths = Paths.Of(s, follower);
        return paths.Reachable.Select(paths.To).Where(p => p.Count <= march && Reaches(s, p[^1], target.At, strike)).OrderBy(p => p.Count).FirstOrDefault();
    }

    static IEnumerable<int> Hexes(BattleState s, Func<int, bool> fits) => Enumerable.Range(0, s.Field.Count).Where(fits);

    static IEnumerable<int> Within(BattleState s, Hex centre, int radius) => Hexes(s, i => s.Field.Hexes[i].DistanceTo(centre) <= radius).OrderBy(i => s.Field.Hexes[i].DistanceTo(centre)).ThenBy(i => i);

    static List<Hex> Ring(Hex centre, int radius)
    {
        var ring = new List<Hex>();
        var h = centre + Hex.Directions[4] * radius;
        for (var d = 0; d < 6; d++)
            for (var i = 0; i < radius; i++)
            {
                ring.Add(h);
                h += Hex.Directions[d];
            }
        return ring;
    }
}
