namespace Keepverse.World;

/// <summary>One legion goes at another. The land knows only that they met and what it cost; who wins is settled elsewhere.</summary>
internal sealed class Meeting : IWorldPart
{
    readonly WorldContent _content;

    public Meeting(WorldContent content) => _content = content;

    public string Id => "meeting";

    public IReadOnlyDictionary<string, Func<Door, Piece, Order, string?>> Orders => new Dictionary<string, Func<Door, Piece, Order, string?>> { ["meet"] = Meet };

    string? Meet(Door door, Piece who, Order order)
    {
        if (door.World.Memory.Pieces.FirstOrDefault(s => s.Piece.Id == order.With)?.Piece is not { Kind: Kinds.Wild } seen) return "Nobody knows of them.";
        if (door.World.Page.Grid.Distance(who.At, seen.At) != 1) return "They are too far away. Walk up to them first.";
        var cost = _content.Tuning.Fight;
        if (who[Marching.Effort] < cost) return "They are too tired for a fight today. End the day first.";
        door.Through(Hand.Player, order.Key, new Change.Count(who.Id, Marching.Effort, who[Marching.Effort] - cost), new Change.Count(who.Id, Marching.Goal, 0));
        door.Tell("met", seen.At, who.Id, seen.Id, Hand.Player, order.Key);
        return null;
    }

    /// <summary>A legion goes the way home, and is done for the day. A wild one goes where it is farthest from who beat it.</summary>
    internal static void FallBack(Door door, WorldContent c, string because, string? who, string legion)
    {
        if (who is null || door.World.Find(who) is not { } beaten) return;
        var (grid, w, winner) = (door.World.Page.Grid, door.World, door.World.Find(legion)!);
        int? Cost(int h) => w.Pieces.Any(p => p.At == h && p.Id != who && p.Kind != Kinds.Thing) ? null : Land.GroundAt(c, w, h).Cost;
        if (beaten.Kind == Kinds.Legion)
        {
            var home = Ways.From(grid, beaten.At, 400, Cost);
            if (beaten.At != w.Page.Camp && home.Reaches(w.Page.Camp)) door.Through(Hand.Player, because, new Change.Move(who, home.To(w.Page.Camp).Take(c.Tuning.FallBack).Last()));
            door.Through(Hand.Player, because, new Change.Count(who, Marching.Effort, 0));
            return;
        }
        var steps = grid.Steps(beaten.At, h => Cost(h) is not null);
        var away = Enumerable.Range(0, grid.Count).Where(h => steps[h] >= 0 && steps[h] <= c.Tuning.FallBack).OrderByDescending(h => grid.Distance(h, winner.At)).ThenBy(h => steps[h]).ThenBy(h => h).First();
        if (away != beaten.At) door.Through(Hand.Player, because, new Change.Move(who, away));
    }
}
