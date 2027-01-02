namespace Keepverse.World;

/// <summary>Who changes the land. Each may change only what is its own.</summary>
public enum Hand { Player, Sim, Gm, Story }

/// <summary>One change. These few are all there are: laws, orders and rules say what they want in them.</summary>
public abstract record Change
{
    public sealed record Ground(int At, string To) : Change;
    public sealed record Put(Piece Piece) : Change;
    public sealed record Take(string Id) : Change;
    public sealed record Move(string Id, int To) : Change;
    public sealed record Count(string Id, string Number, int To) : Change;
    /// <param name="State">Of a thing one of its states; of a wild legion what one of them has, or nothing.</param>
    public sealed record Turn(string Id, string? State) : Change;
    public sealed record Note(string Name, int Value) : Change;
}

/// <summary>The one way into the land. Nothing changes a <see cref="World"/> but what comes through here, and each change
/// has a hand and a cause.</summary>
public sealed class Door
{
    /// <summary>A happening may be answered, and the answer again, and no further.</summary>
    const int Deepest = 3;

    readonly WorldContent _content;
    readonly List<Happening> _told = new();
    readonly IReadOnlyList<IWorldPart> _listening;
    int _depth;

    /// <param name="listening">Who hears what happens, in the order they answer. Nobody does when something is only imagined.</param>
    public Door(WorldContent content, World world, IReadOnlyList<IWorldPart>? listening = null) => (_content, World, _listening) = (content, world, listening ?? Array.Empty<IWorldPart>());

    public World World { get; private set; }

    /// <summary>Who was believed to be somewhere until the last look, which found nobody there.</summary>
    public IReadOnlyList<Sighting> Missed { get; private set; } = Array.Empty<Sighting>();

    public IReadOnlyList<Happening> Told => _told;

    public void Through(Hand hand, string because, params Change[] changes)
    {
        foreach (var c in changes) World = Carry(hand, because, c);
    }

    /// <summary>Says that something happened that is more than the change itself.</summary>
    public void Tell(string what, int at, string who, string? whom, Hand by, string because, params (string Name, int Value)[] numbers)
    {
        var told = new Happening(what, World.Day, at, who, whom, by, because, numbers.ToDictionary(n => n.Name, n => n.Value, StringComparer.Ordinal));
        _told.Add(told);
        if (_depth == Deepest) return;
        _depth++;
        foreach (var part in _listening) part.Answer(this, told);
        _depth--;
    }

    World Carry(Hand hand, string because, Change change)
    {
        Exception Wrong(string why) => new InvalidOperationException($"{hand}, {because}: {change}: {why}");
        Piece Known(string id) => World.Find(id) ?? throw Wrong("there is no such piece");
        int Open(int hex) => hex < 0 || hex >= World.Page.Grid.Count ? throw Wrong("that is off the page") : Land.GroundAt(_content, World, hex).Cost is null ? throw Wrong("nobody can stand there") : hex;
        World Change(Piece with) => World with { Pieces = World.Pieces.Select(p => p.Id == with.Id ? with : p).ToArray() };

        var of = change switch { Change.Put p => p.Piece.Kind, Change.Take t => Known(t.Id).Kind, Change.Move m => Known(m.Id).Kind, Change.Count c => Known(c.Id).Kind, Change.Turn t => Known(t.Id).Kind, Change.Note _ => "note", _ => "ground" };
        if (!May(hand, of)) throw Wrong($"{of} is not for this hand");
        switch (change)
        {
            case Change.Ground g:
                var was = Land.GroundAt(_content, World, g.At);
                if (_content[g.To].Cost is null && World.Pieces.Any(p => p.At == g.At && p.Stands)) throw Wrong("somebody stands there");
                var memory = World.Memory;
                // Who does not look does not know: they still believe what they saw.
                if (memory.Days[g.At] > 0 && !memory.Grounds.ContainsKey(g.At)) memory = memory with { Grounds = With(memory.Grounds, g.At, was.Id) };
                return World with { Grounds = With(World.Grounds, g.At, new Laid(_content[g.To].Id, Today)), Memory = memory };
            case Change.Put p:
                if (World.Find(p.Piece.Id) is not null) throw Wrong("there is one already");
                Open(p.Piece.At);
                return World with { Pieces = World.Pieces.Append(p.Piece).ToArray() };
            case Change.Take t:
                // What the player took away nobody believes to be there still.
                if (hand == Hand.Player) Forget(t.Id);
                return World with { Pieces = World.Pieces.Where(x => x.Id != t.Id).ToArray() };
            case Change.Move m:
                return Change(Known(m.Id) with { At = Open(m.To) });
            case Change.Count c:
                return Change(Known(c.Id).With(c.Number, c.To));
            case Change.Note n:
                return World with { Notes = new SortedDictionary<string, int>(World.Notes.ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal) { [n.Name] = n.Value } };
            case Change.Turn t:
                var thing = Known(t.Id);
                if (thing.Kind == Kinds.Thing && (t.State is not { } state || !_content.Things[thing.What].States.ContainsKey(state))) throw Wrong("it is never like that");
                return Change(thing with { State = t.State, Since = Today });
            default:
                throw Wrong("nobody carries that out");
        }
    }

    /// <summary>Only the player moves and spends what is theirs; time and the game master do the rest.</summary>
    static bool May(Hand hand, string kind) => hand switch
    {
        Hand.Player => true,
        Hand.Sim or Hand.Gm => kind != Kinds.Legion,
        _ => false,
    };

    /// <summary>Somebody looks: what they see is known from now on, and where something was and is not, it is forgotten.</summary>
    /// <returns>Pieces nobody had seen there before. Whoever was known to stand there and does not is in <see cref="Missed"/>.</returns>
    public IReadOnlyList<Piece> See(IReadOnlySet<int> hexes)
    {
        var m = World.Memory;
        var days = m.Days.ToArray();
        foreach (var h in hexes) days[h] = World.Day;
        var there = World.Pieces.Where(p => p.Kind != Kinds.Legion && hexes.Contains(p.At)).ToArray();
        var known = m.Pieces.ToDictionary(s => s.Piece.Id, StringComparer.Ordinal);
        Missed = m.Pieces.Where(s => s.Piece.Kind == Kinds.Wild && hexes.Contains(s.Piece.At) && there.All(p => p.Id != s.Piece.Id)).ToArray();
        var fresh = there.Where(p => !known.TryGetValue(p.Id, out var s) || s.Hearsay || s.Piece.At != p.At).ToArray();
        World = World with
        {
            Memory = new(days, m.Grounds.Where(g => !hexes.Contains(g.Key)).ToDictionary(g => g.Key, g => g.Value),
                m.Pieces.Where(s => !hexes.Contains(s.Piece.At) && there.All(p => p.Id != s.Piece.Id)).Concat(there.Select(p => new Sighting(p, World.Day))).OrderBy(s => s.Piece.Id, StringComparer.Ordinal).ToArray(),
                m.Names.Union(hexes.Select(World.Page.PartAt)).OrderBy(n => n).ToArray()),
        };
        return fresh;
    }

    /// <summary>Somebody tells of a piece. It is believed until somebody looks; what has been seen since is not unlearned.</summary>
    public void Hear(Sighting told) => World = World with
    {
        Memory = World.Memory with { Pieces = World.Memory.Pieces.Where(s => s.Piece.Id != told.Piece.Id).Append(told with { Hearsay = true }).OrderBy(s => s.Piece.Id, StringComparer.Ordinal).ToArray() },
    };

    /// <summary>What is over is not looked for any more.</summary>
    internal void Forget(string id) => World = World with { Memory = World.Memory with { Pieces = World.Memory.Pieces.Where(s => s.Piece.Id != id).ToArray() } };

    internal void Remember(Done order) => World = World with { Orders = World.Orders.Where(o => o.Day >= World.Day - 1).Append(order).ToArray() };

    bool _night;

    /// <summary>What happens at night is there from the next morning on.</summary>
    int Today => _night ? World.Day + 1 : World.Day;

    internal void Dusk() => _night = true;
    internal void Dawn() => (_night, World) = (false, World with { Day = World.Day + 1 });

    static IReadOnlyDictionary<int, T> With<T>(IReadOnlyDictionary<int, T> all, int hex, T ground) =>
        new SortedDictionary<int, T>(all.ToDictionary(x => x.Key, x => x.Value)) { [hex] = ground };
}
