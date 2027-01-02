namespace Keepverse.World;

/// <summary>Something a player wants done on the land.</summary>
/// <param name="Key">Names this one order: sent twice, it is carried out once.</param>
/// <param name="Who">The legion that is to do it.</param>
/// <param name="To">A hex, or -1.</param>
/// <param name="With">Another piece, or the name of a use.</param>
public sealed record Order(string Key, string What, string Who = "", int To = -1, string With = "");

/// <summary>One system of the land. It brings what can be ordered and what time does by it; it sees the world, and never
/// another system.</summary>
public interface IWorldPart
{
    string Id { get; }

    /// <summary>What can be ordered, by name. An order carries out what it wants through the door, or says why not and leaves
    /// everything as it was.</summary>
    IReadOnlyDictionary<string, Func<Door, Piece, Order, string?>> Orders => new Dictionary<string, Func<Door, Piece, Order, string?>>();

    /// <summary>Somebody leaves the camp: what people there have heard lately.</summary>
    void Camp(Door door, RandomStream draw) { }

    /// <summary>Something happened just now. Parts answer in the order they were joined.</summary>
    void Answer(Door door, Happening told) { }

    /// <summary>The day is over for the player: what was begun goes on.</summary>
    void Evening(Door door, string because) { }

    /// <summary>Its law: what one night makes of the land.</summary>
    void Night(Door door, RandomStream draw) { }

    void Morning(Door door, string because) { }
}

/// <summary>The rules of the land. It turns one <see cref="World"/> into the next and keeps nothing itself.</summary>
public sealed class Land
{
    public const string EndOfDay = "end";

    readonly IReadOnlyList<IWorldPart> _parts;
    readonly IReadOnlyDictionary<string, Func<Door, Piece, Order, string?>> _orders;

    /// <param name="more">Systems beside those every land has.</param>
    public Land(WorldContent content, params IWorldPart[] more)
    {
        Content = content;
        _parts = new IWorldPart[] { new March(content), new Things(content), new Deeds(content), new Warden(content), new Fortunes(content), new Meeting(content), new Signs(content) }.Concat(more).ToArray();
        if (_parts.GroupBy(p => p.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ArgumentException($"the part '{twice.Key}' is brought twice");
        var orders = new Dictionary<string, Func<Door, Piece, Order, string?>>(StringComparer.Ordinal);
        foreach (var (name, order) in _parts.SelectMany(p => p.Orders))
            if (name == EndOfDay || !orders.TryAdd(name, order)) throw new ArgumentException($"the order '{name}' is brought twice");
        _orders = orders;
    }

    public WorldContent Content { get; }

    public static LandGround GroundAt(WorldContent c, World w, int hex) => w.Grounds.TryGetValue(hex, out var now) ? c[now.Ground] : c[w.Page.SignAt(hex)];

    /// <summary>A legion sets foot on the land, with what the people of the camp know.</summary>
    public World Enter(World w, Piece legion, string because)
    {
        var door = new Door(Content, w);
        // People tell what they know once a day, however often somebody goes in and out.
        if (w.Notes.GetValueOrDefault("told") != w.Day)
        {
            foreach (var p in _parts) p.Camp(door, RandomStream.Of(w.Page.Seed, FormattableString.Invariant($"{w.Page.Land}/{p.Id}/camp/{w.Day}")));
            door.Through(Hand.Sim, because, new Change.Note("told", w.Day));
        }
        door.Through(Hand.Player, because, new Change.Put(legion with { At = w.Page.Camp }));
        Look(door);
        return door.World;
    }

    /// <summary>It goes home, and is on the land no more.</summary>
    public World Leave(World w, string legion, string because)
    {
        var door = new Door(Content, w);
        door.Through(Hand.Player, because, new Change.Take(legion));
        return door.World;
    }

    public WorldStep Send(World w, Order order) => Carry(w, order, _parts);

    WorldStep Carry(World w, Order order, IReadOnlyList<IWorldPart>? listening)
    {
        var text = FormattableString.Invariant($"{order.What}/{order.Who}/{order.To}/{order.With}");
        if (w.Orders.FirstOrDefault(o => o.Key == order.Key) is { } known)
            return known.Order == text ? new(w, Array.Empty<Happening>()) : No(w, "That order has been given already, and it was another one.");
        var door = new Door(Content, w, listening);
        if (order.What == EndOfDay) Pass(door, order.Key);
        else
        {
            if (!_orders.TryGetValue(order.What, out var carry)) return No(w, $"Nobody knows how to '{order.What}'.");
            if (w.Find(order.Who) is not { Kind: Kinds.Legion } who) return No(w, "That legion is not here.");
            if (carry(door, who, order) is { } why) return No(w, why);
        }
        door.Remember(new(order.Key, text, w.Day));
        return new(door.World, door.Told);
    }

    /// <summary>So many days go by with nobody giving an order. Ten at once are ten times one.</summary>
    public WorldStep Days(World w, int days, string because = "time")
    {
        var door = new Door(Content, w, _parts);
        for (var i = 0; i < days; i++) Pass(door, because);
        return new(door.World, door.Told);
    }

    /// <param name="laws">Without them only the player's own goes on: what the land will do is for nobody to foresee.</param>
    void Pass(Door door, string because, bool laws = true)
    {
        foreach (var p in _parts) p.Evening(door, because);
        door.Dusk();
        if (laws) foreach (var p in _parts) p.Night(door, RandomStream.Of(door.World.Page.Seed, FormattableString.Invariant($"{door.World.Page.Land}/{p.Id}/{door.World.Day}")));
        door.Dawn();
        foreach (var s in door.World.Memory.Pieces.Where(s => s.Hearsay && s.Piece.Kind != Kinds.Omen && door.World.Day - s.Day > Content.Tuning.Told).ToArray()) door.Forget(s.Piece.Id);
        foreach (var p in _parts) p.Morning(door, because);
        Look(door);
        foreach (var s in door.Missed) door.Tell("gone", s.Piece.At, s.Piece.Id, null, Hand.Sim, because, ("bodies", s.Piece[Marching.Bodies]));
    }

    /// <summary>What a fight left. Whoever lost falls back: a legion towards the camp, a wild one away from who beat it.</summary>
    public World Fought(World w, string because, string legion, int ours, IReadOnlyList<(string Wild, int Left)> theirs, bool won)
    {
        var door = new Door(Content, w, _parts);
        door.Through(Hand.Player, because, theirs.Select(t => t.Left > 0 ? (Change)new Change.Count(t.Wild, Marching.Bodies, t.Left) : new Change.Take(t.Wild)).Prepend(new Change.Count(legion, Marching.Bodies, ours)).ToArray());
        var left = theirs.Where(t => t.Left > 0).Select(t => t.Wild).ToArray();
        foreach (var wild in left) door.Tell("fought", door.World.Find(wild)!.At, wild, legion, Hand.Player, because);
        // Whoever fought knows how many are left, also when they have to run now.
        Look(door);
        foreach (var beaten in won ? left : new[] { legion }) Meeting.FallBack(door, Content, because, beaten, legion);
        Look(door);
        return door.World;
    }

    void Look(Door door) => door.See(Sight.Of(Content, door.World));

    public Belief Believed(World w) => new(Content, w);

    /// <summary>What an order would lead to as far as anyone can know. It is the order itself, carried out on a copy of what is
    /// believed, so it can tell nothing that was not seen.</summary>
    public WorldStep Foresee(World w, Order order) => Carry(Believed(w).Imagined(), order, null);

    /// <summary>The same with the days that follow, until nobody is on the way any more.</summary>
    public WorldStep ForeseeWhole(World w, Order order, int most = 30)
    {
        var step = Foresee(w, order);
        var told = step.Told.ToList();
        for (var i = 0; step.Refusal is null && i < most && step.World.Of(Kinds.Legion).Any(l => l[Marching.Goal] > 0); i++)
        {
            var door = new Door(Content, step.World);
            Pass(door, "foreseen", laws: false);
            step = new(door.World, door.Told);
            told.AddRange(step.Told);
        }
        return step with { Told = told };
    }

    static WorldStep No(World w, string why) => new(w, Array.Empty<Happening>(), why);
}
