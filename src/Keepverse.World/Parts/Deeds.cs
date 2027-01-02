namespace Keepverse.World;

/// <summary>What a legion does to the ground beside it, and what the ground does by itself afterwards: it spreads, it melts, it
/// grows back.</summary>
public sealed class Deeds : IWorldPart
{
    readonly WorldContent _content;

    public Deeds(WorldContent content) => _content = content;

    public string Id => "deeds";

    public IReadOnlyDictionary<string, Func<Door, Piece, Order, string?>> Orders => new Dictionary<string, Func<Door, Piece, Order, string?>> { ["do"] = Do };

    /// <param name="order">`With` is the deed, `To` the hex. A legion that can do it has its id among its numbers.</param>
    string? Do(Door door, Piece who, Order order)
    {
        var (w, grid) = (door.World, door.World.Page.Grid);
        if (_content.Deeds.Find(order.With) is not { } deed) return "Nobody knows how to do that.";
        if (order.To < 0 || order.To >= grid.Count) return "That is beyond the edge of the land.";
        if (grid.Distance(who.At, order.To) > 1) return "It is too far away. Walk up to it first.";
        if (deed.From.Count > 0 && who[deed.Id] == 0) return "Nobody in this legion can do that.";
        var was = Land.GroundAt(_content, w, order.To);
        if (!was.Changes.TryGetValue(deed.Id, out var to)) return "Nothing would come of it there.";
        if (_content[to].Cost is null && w.Pieces.Any(p => p.At == order.To && p.Stands)) return "Somebody stands there.";
        var price = deed.Price(who[Marching.Bodies], who[Marching.Day]);
        if (who[Marching.Effort] < price) return "They are too tired for that today. End the day first.";
        door.Through(Hand.Player, order.Key, new Change.Ground(order.To, to), new Change.Count(who.Id, Marching.Effort, who[Marching.Effort] - price));
        door.Tell("changed", order.To, who.Id, deed.Id, Hand.Player, order.Key, ("effort", price));
        if (was.Gives.TryGetValue(deed.Id, out var gives)) door.Tell("used", order.To, who.Id, was.Id, Hand.Player, order.Key, gives.Select(g => (g.Key, g.Value)).ToArray());
        foreach (var p in door.See(Sight.Of(_content, door.World)).Where(p => p.Kind is Kinds.Wild or Kinds.Thing)) door.Tell("sighted", p.At, who.Id, p.Id, Hand.Player, order.Key);
        return null;
    }

    public void Night(Door door, RandomStream draw)
    {
        var (w, grid) = (door.World, door.World.Page.Grid);
        LandGround At(int h) => Land.GroundAt(_content, w, h);
        var wet = Weather.On(_content, w.Page, w.Day).Word == Weather.Wet;
        // All of it is read before any of it changes, so that nothing runs on through what it has just taken.
        var taken = new SortedDictionary<int, string>();
        foreach (var (hex, _) in w.Grounds)
            if (At(hex).Spreads is { } spread)
                foreach (var n in Enumerable.Range(0, 6).Select(d => grid.Neighbour(hex, d)).Where(n => n >= 0 && spread.Over.Contains(At(n).Id)))
                    if (draw.Chance(wet ? spread.Wet : spread.Chance) && w.Pieces.All(p => p.At != n || !p.Stands)) taken.TryAdd(n, spread.To);
        foreach (var (hex, laid) in w.Grounds)
            if (_content[laid.Ground].After is { } after && w.Day + 1 - laid.Since >= after.Days) taken.TryAdd(hex, after.To!);
        foreach (var (hex, to) in taken)
        {
            if (_content[to].Cost is null && w.Pieces.Any(p => p.At == hex && p.Stands)) continue;
            door.Through(Hand.Sim, Id, new Change.Ground(hex, to));
            door.Tell("changed", hex, to, null, Hand.Sim, Id);
        }
    }

    /// <summary>Where it may burn tonight, as far as anyone can see: what is beside something that spreads, and would catch.</summary>
    public static IEnumerable<int> Threatened(WorldContent c, Belief b) => Enumerable.Range(0, b.Grid.Count)
        .Where(h => b.InSight(h) && b.GroundAt(h)?.Spreads is not null)
        .SelectMany(h => Enumerable.Range(0, 6).Select(d => b.Grid.Neighbour(h, d)).Where(n => n >= 0 && b.GroundAt(h)!.Spreads!.Over.Contains(b.GroundAt(n)?.Id ?? "")))
        .Distinct().OrderBy(h => h);
}
