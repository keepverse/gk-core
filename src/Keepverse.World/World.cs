namespace Keepverse.World;

/// <summary>Something that stands on the land: a legion, a wild legion, a thing.</summary>
/// <param name="Kind">What sort it is; <see cref="Kinds"/>.</param>
/// <param name="What">Its record, in the land's content or the game's.</param>
/// <param name="Numbers">What is counted of it. Whoever brings a kind names its numbers.</param>
/// <param name="State">Of a thing: the state it is in. Of a wild legion: what a fortune made of one of them.</param>
/// <param name="Since">The day that state began.</param>
public sealed record Piece(string Id, string Kind, string What, int At, IReadOnlyDictionary<string, int> Numbers, string? State = null, int Since = 0)
{
    public int this[string number] => Numbers.GetValueOrDefault(number);

    /// <summary>It is somebody, and in the way of others.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Stands => Kind is Kinds.Legion or Kinds.Wild;

    internal Piece With(string number, int value) => this with { Numbers = new SortedDictionary<string, int>(Numbers.ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal) { [number] = value } };
}

public static class Kinds
{
    /// <summary>A <see cref="Sign"/> is what somebody left on the ground; it is in nobody's way.</summary>
    public const string Legion = "legion", Wild = "wild", Thing = "thing", Sign = "sign";

    /// <summary>A place where something is going to begin, and the rule it comes by.</summary>
    public const string Omen = "omen";
}

/// <summary>The numbers every legion on the land has.</summary>
public static class Marching
{
    /// <summary>What is left of today's effort, and what it has every morning.</summary>
    public const string Effort = "effort", Day = "day";
    /// <summary>1 when it creeps.</summary>
    public const string Creeps = "creeps";
    /// <summary>One more than the hex it is on its way to, or 0.</summary>
    public const string Goal = "goal";
    /// <summary>What the rest of that way should cost, as it looked when it was chosen.</summary>
    public const string Rest = "rest";
    public const string Bodies = "bodies";
    /// <summary>Of a track: the direction they went on in, as <see cref="Hex.Directions"/> counts them.</summary>
    public const string Way = "way";
}

/// <summary>Something seen, as it was then.</summary>
/// <param name="Hearsay">Nobody of ours has seen it; somebody told.</param>
public sealed record Sighting(Piece Piece, int Day, bool Hearsay = false);

/// <summary>What the player has seen of the land, which is all that screens, previews and plans may read.</summary>
/// <param name="Days">For every hex the day it was last seen, 0 for never.</param>
/// <param name="Grounds">The ground as it was when it was seen, where it has changed since.</param>
/// <param name="Names">Zones whose name is known, by number.</param>
public sealed record Memory(IReadOnlyList<int> Days, IReadOnlyDictionary<int, string> Grounds, IReadOnlyList<Sighting> Pieces, IReadOnlyList<int> Names);

/// <summary>An order that was carried out.</summary>
public sealed record Done(string Key, string Order, int Day);

/// <summary>Ground that is not what was forged there.</summary>
/// <param name="Since">The day it was laid.</param>
public sealed record Laid(string Ground, int Since);

/// <summary>The land as it is: forged once, changed by what happened, on a day. It is never changed itself; every step gives
/// a new one.</summary>
public sealed record World(Page Page, int Day, IReadOnlyDictionary<int, Laid> Grounds, IReadOnlyList<Piece> Pieces, Memory Memory, IReadOnlyList<Done> Orders)
{
    /// <summary>What systems remember between one night and another, each under names of its own.</summary>
    public IReadOnlyDictionary<string, int> Notes { get; init; } = new Dictionary<string, int>();

    public Piece? Find(string id) => Pieces.FirstOrDefault(p => p.Id == id);
    public IEnumerable<Piece> Of(string kind) => Pieces.Where(p => p.Kind == kind);
}

/// <summary>What happened, for whoever wants to show it, tell it or answer it.</summary>
/// <param name="What">"moved", "sighted", "used": the word its maker gave it.</param>
/// <param name="Because">What caused it: an order's key, a law's name.</param>
public sealed record Happening(string What, int Day, int At, string Who, string? Whom, Hand By, string Because, IReadOnlyDictionary<string, int> Numbers);

/// <summary>What came of an order or of time.</summary>
/// <param name="Refusal">Why nothing did, for the player.</param>
public sealed record WorldStep(World World, IReadOnlyList<Happening> Told, string? Refusal = null);
