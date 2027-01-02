namespace Keepverse.World;

/// <summary>Walking and creeping. A way that is longer than a day goes on by itself each evening, until it ends or something
/// new comes in sight.</summary>
internal sealed class March : IWorldPart
{
    readonly WorldContent _content;

    public March(WorldContent content) => _content = content;

    public string Id => "march";

    public IReadOnlyDictionary<string, Func<Door, Piece, Order, string?>> Orders => new Dictionary<string, Func<Door, Piece, Order, string?>>
    {
        ["go"] = Go, ["creep"] = (door, who, order) => Creep(door, who, order, 1), ["rise"] = (door, who, order) => Creep(door, who, order, 0), ["halt"] = Halt,
    };

    string? Go(Door door, Piece who, Order order)
    {
        var belief = new Belief(_content, door.World);
        if (order.To < 0 || order.To >= belief.Grid.Count) return "That is beyond the edge of the land.";
        if (order.To == who.At) return "They are there already.";
        // Whoever goes to somebody goes up to them.
        var to = order.To;
        if (belief.Pieces.Any(s => s.Piece.Kind == Kinds.Wild && s.Piece.At == to))
        {
            if (belief.Grid.Distance(who.At, to) == 1) return "They stand beside them already.";
            var near = All(belief, who);
            var beside = Enumerable.Range(0, 6).Select(d => belief.Grid.Neighbour(to, d)).Where(h => h >= 0 && near.Reaches(h)).OrderBy(near.CostOf).ThenBy(h => h).ToArray();
            if (beside.Length == 0) return "No way leads there that anyone knows of.";
            to = beside[0];
        }
        if (belief.CostAt(to) is null) return "Nobody can stand there.";
        var ways = All(belief, who);
        if (!ways.Reaches(to)) return "No way leads there that anyone knows of.";
        door.Through(Hand.Player, order.Key, new Change.Count(who.Id, Marching.Goal, to + 1), new Change.Count(who.Id, Marching.Rest, ways.CostOf(to)));
        Walk(door, who.Id, order.Key);
        return null;
    }

    static string? Halt(Door door, Piece who, Order order)
    {
        if (who[Marching.Goal] == 0) return "They are not on their way anywhere.";
        door.Through(Hand.Player, order.Key, new Change.Count(who.Id, Marching.Goal, 0));
        return null;
    }

    string? Creep(Door door, Piece who, Order order, int creeps)
    {
        if (who[Marching.Creeps] == creeps) return creeps > 0 ? "They creep already." : "They walk upright already.";
        if (creeps > 0 && who[Marching.Effort] < _content.Tuning.Crouch) return "They are too tired for that today. End the day first.";
        door.Through(Hand.Player, order.Key, new Change.Count(who.Id, Marching.Creeps, creeps), new Change.Count(who.Id, Marching.Effort, who[Marching.Effort] - creeps * _content.Tuning.Crouch));
        Look(door, who.Id, order.Key);
        return null;
    }

    public void Evening(Door door, string because)
    {
        foreach (var l in door.World.Of(Kinds.Legion).Where(l => l[Marching.Goal] > 0).ToArray()) Walk(door, l.Id, because);
    }

    public void Morning(Door door, string because)
    {
        foreach (var l in door.World.Of(Kinds.Legion).ToArray()) door.Through(Hand.Player, because, new Change.Count(l.Id, Marching.Effort, l[Marching.Day]));
    }

    /// <summary>Step by step, each planned anew from what is known by then.</summary>
    void Walk(Door door, string id, string because)
    {
        while (door.World.Find(id) is { } who && who[Marching.Goal] is > 0 and var goal)
        {
            void Stop() => door.Through(Hand.Player, because, new Change.Count(id, Marching.Goal, 0));
            var belief = new Belief(_content, door.World);
            var ways = All(belief, who);
            if (who.At == goal - 1 || !ways.Reaches(goal - 1)) { if (who.At != goal - 1) door.Tell("barred", who.At, id, null, Hand.Player, because); Stop(); return; }
            // The way they chose is not there. Whether another one is worth it is not for them to say.
            if (ways.CostOf(goal - 1) > who[Marching.Rest] + _content.Tuning.Detour) { door.Tell("longer", who.At, id, null, Hand.Player, because, ("effort", ways.CostOf(goal - 1))); Stop(); return; }
            var next = ways.To(goal - 1)[0];
            var plain = Land.GroundAt(_content, door.World, next).Cost!.Value;
            var cost = Price(plain, who);
            if (who[Marching.Effort] < cost) return;
            door.Through(Hand.Player, because, new Change.Move(id, next), new Change.Count(id, Marching.Effort, who[Marching.Effort] - cost), new Change.Count(id, Marching.Rest, Math.Max(0, who[Marching.Rest] - plain)));
            var fresh = door.See(Sight.Of(_content, door.World));
            door.Tell("moved", next, id, null, Hand.Player, because, ("effort", cost));
            var seen = News(door, id, because, fresh);
            // Somebody may have answered: who is held up goes no further today.
            if (door.World.Find(id) is not { } now || now[Marching.Goal] == 0) return;
            if (seen is null || next == goal - 1) continue;
            Stop();
            door.Tell("stopped", goal - 1, id, seen.Id, Hand.Player, because);
        }
    }

    /// <summary>What came in sight that is new.</summary>
    Piece? Look(Door door, string id, string because) => News(door, id, because, door.See(Sight.Of(_content, door.World)));

    static Piece? News(Door door, string id, string because, IReadOnlyList<Piece> fresh)
    {
        var news = fresh.Where(p => p.Kind is Kinds.Wild or Kinds.Thing).ToArray();
        foreach (var p in news) door.Tell("sighted", p.At, id, p.Id, Hand.Player, because);
        // Nobody where somebody was: worth a word, for it may be why one came.
        foreach (var s in door.Missed) door.Tell("gone", s.Piece.At, s.Piece.Id, null, Hand.Player, because, ("bodies", s.Piece[Marching.Bodies]));
        // Tracks are worth a word, and no reason to stop: one may follow them or not.
        if (news.Length == 0 && fresh.Where(p => p.Kind == Kinds.Sign).OrderByDescending(p => p.Since).FirstOrDefault() is { } track) door.Tell("tracks", track.At, id, track.Id, Hand.Player, because);
        return news.FirstOrDefault();
    }

    int Price(int cost, Piece who) => cost * (who[Marching.Creeps] > 0 ? _content.Tuning.CreepCost : 1);

    /// <summary>The cheapest ways over what is believed, however many days they take.</summary>
    static Ways All(Belief b, Piece who) => Ways.From(b.Grid, who.At, 400, b.CostAt);
}
