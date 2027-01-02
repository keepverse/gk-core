namespace Keepverse.World;

/// <summary>Chance in the world: some things change whoever finds them. A wild legion that stays close to one may take it, and is
/// not like its kind from then on. It is a roll of the land, the thing, the legion and the day, and of nothing else: no fight,
/// won or lost, has a part in it. Whoever gets there first has it.</summary>
public sealed class Fortunes : IWorldPart
{
    /// <summary>So many legions of one land may have had a fortune at once.</summary>
    const int Most = 2;

    readonly WorldContent _content;

    public Fortunes(WorldContent content) => _content = content;

    public string Id => "fortunes";

    public void Night(Door door, RandomStream draw)
    {
        foreach (var thing in door.World.Of(Kinds.Thing).Where(t => Of(t) is not null).ToArray())
        {
            var (finds, grid, w) = (Of(thing)!, door.World.Page.Grid, door.World);
            if (w.Of(Kinds.Wild).Count(p => p.State is not null) >= Most) return;
            bool Takes(Piece p) => RandomStream.Of(w.Page.Seed, FormattableString.Invariant($"{Id}/{thing.Id}/{p.Id}/{w.Day}")).Chance(finds.Chance);
            if (w.Of(Kinds.Wild).Where(p => p.State is null && finds.By.Contains(p.What) && grid.Distance(p.At, thing.At) <= finds.Within)
                .OrderBy(p => grid.Distance(p.At, thing.At)).ThenBy(p => p.Id, StringComparer.Ordinal).FirstOrDefault(Takes) is not { } finder) continue;
            door.Through(Hand.Sim, Id, new Change.Turn(thing.Id, finds.To), new Change.Turn(finder.Id, finds.Makes));
            door.Tell("found", thing.At, finder.Id, thing.Id, Hand.Sim, Id);
        }
    }

    /// <summary>The nearest thing on the land that draws such a creature from where it is.</summary>
    public static Piece? Near(WorldContent c, World w, Piece wild) => wild.State is not null ? null : w.Of(Kinds.Thing)
        .Where(t => c.Things[t.What].States[t.State!].Finds is { } f && f.By.Contains(wild.What) && w.Page.Grid.Distance(t.At, wild.At) <= f.Draws)
        .OrderBy(t => w.Page.Grid.Distance(t.At, wild.At)).ThenBy(t => t.Id, StringComparer.Ordinal).FirstOrDefault();

    Finds? Of(Piece thing) => _content.Things[thing.What].States[thing.State!].Finds;

    /// <summary>Such things are talked about.</summary>
    public void Camp(Door door, RandomStream draw)
    {
        foreach (var t in door.World.Of(Kinds.Thing).Where(t => Of(t) is not null && door.World.Memory.Pieces.All(s => s.Piece.Id != t.Id)).ToArray())
            if (draw.Chance(50)) door.Hear(new(t, door.World.Day));
    }
}
