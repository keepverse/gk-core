namespace Keepverse.World;

/// <summary>Things of the land: what can be done with them, and what time makes of them.</summary>
internal sealed class Things : IWorldPart
{
    readonly WorldContent _content;

    public Things(WorldContent content) => _content = content;

    public string Id => "things";

    public IReadOnlyDictionary<string, Func<Door, Piece, Order, string?>> Orders => new Dictionary<string, Func<Door, Piece, Order, string?>> { ["use"] = Use };

    /// <param name="order">`With` is the thing and the use: "thing-3/hand".</param>
    string? Use(Door door, Piece who, Order order)
    {
        var (id, with) = order.With.Split('/') is { Length: 2 } two ? (two[0], two[1]) : (order.With, "");
        if (door.World.Memory.Pieces.FirstOrDefault(s => s.Piece.Id == id)?.Piece is not { Kind: Kinds.Thing } seen) return "Nobody knows of such a thing.";
        if (door.World.Page.Grid.Distance(who.At, seen.At) > 1) return "It is too far away. Walk up to it first.";
        var thing = door.World.Find(id)!;
        if (_content.Things[thing.What].States[thing.State!].Uses.FirstOrDefault(u => u.With == with) is not { } use) return "Nothing comes of that.";
        var deed = _content.Deeds.Find(use.With);
        if (deed is { From.Count: > 0 } && who[deed.Id] == 0) return "Nobody in this legion can do that.";
        var price = deed?.Price(who[Marching.Bodies], who[Marching.Day]) ?? use.Effort;
        if (who[Marching.Effort] < price) return "They are too tired for that today. End the day first.";
        if (use.To != thing.State) door.Through(Hand.Player, order.Key, new Change.Turn(id, use.To));
        door.Through(Hand.Player, order.Key, new Change.Count(who.Id, Marching.Effort, who[Marching.Effort] - price));
        if (use.Lays is { } lays)
            foreach (var h in Enumerable.Range(0, door.World.Page.Grid.Count).Where(h => door.World.Page.Grid.Distance(thing.At, h) <= lays.Within && lays.Over.Contains(Land.GroundAt(_content, door.World, h).Id)).ToArray())
            {
                if (_content[lays.To].Cost is null && door.World.Pieces.Any(p => p.At == h && p.Stands)) continue;
                door.Through(Hand.Player, order.Key, new Change.Ground(h, lays.To));
                door.Tell("changed", h, who.Id, id, Hand.Player, order.Key, ("effort", 0));
            }
        door.Tell("used", thing.At, who.Id, id, Hand.Player, order.Key, use.Gives.Select(g => (g.Key, g.Value)).ToArray());
        var sight = Sight.Of(_content, door.World).ToHashSet();
        if (use.Sees > 0) sight.UnionWith(Enumerable.Range(0, door.World.Page.Grid.Count).Where(h => door.World.Page.Grid.Distance(thing.At, h) <= use.Sees));
        foreach (var p in door.See(sight).Where(p => p.Kind is Kinds.Wild or Kinds.Thing)) door.Tell("sighted", p.At, who.Id, p.Id, Hand.Player, order.Key);
        return null;
    }

    public void Night(Door door, RandomStream draw)
    {
        foreach (var t in door.World.Of(Kinds.Thing).ToArray())
            if (_content.Things[t.What].States[t.State!].After is { } after && door.World.Day + 1 - t.Since >= after.Days) door.Through(Hand.Sim, Id, after.To is { } to ? new Change.Turn(t.Id, to) : new Change.Take(t.Id));
    }
}
