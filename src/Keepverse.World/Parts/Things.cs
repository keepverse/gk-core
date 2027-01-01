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
        if (who[Marching.Effort] < use.Effort) return "They are too tired for that today. End the day first.";
        door.Through(Hand.Player, order.Key, new Change.Turn(id, use.To), new Change.Count(who.Id, Marching.Effort, who[Marching.Effort] - use.Effort));
        door.Tell("used", thing.At, who.Id, id, Hand.Player, order.Key, use.Gives.Select(g => (g.Key, g.Value)).ToArray());
        door.See(Sight.Of(_content, door.World));
        return null;
    }

    public void Night(Door door, RandomStream draw)
    {
        foreach (var t in door.World.Of(Kinds.Thing).ToArray())
            if (_content.Things[t.What].States[t.State!].After is { } after && door.World.Day + 1 - t.Since >= after.Days) door.Through(Hand.Sim, Id, new Change.Turn(t.Id, after.To));
    }
}
