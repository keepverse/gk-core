namespace Keepverse.World;

/// <summary>What a ground is to somebody who walks over the land. Its name and what it does in a fight are the game's.</summary>
/// <param name="Cost">The effort of entering it; null when nobody can.</param>
/// <param name="Hides">It cannot be looked through.</param>
/// <param name="Sign">How a page writes it.</param>
/// <param name="Tracks">Whoever crosses it can be followed.</param>
/// <param name="Holds">A creature that goes over it is held there for a day, and it is spent.</param>
/// <param name="Changes">What a deed makes of it, by the deed's id.</param>
/// <param name="Gives">What a deed leaves to carry away, by the deed's id.</param>
/// <param name="After">What time makes of it, once something has laid it there; a land as it was forged stays.</param>
/// <param name="Spreads">How it takes the ground beside it.</param>
public sealed record LandGround(string Id, int? Cost, bool Hides, char Sign, bool Tracks, bool Holds, IReadOnlyDictionary<string, string> Changes, IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Gives, Later? After, Spread? Spreads);

/// <param name="Over">The grounds that catch.</param>
/// <param name="Chance">In a hundred, for each night and each hex it touches.</param>
/// <param name="Wet">The same while it rains.</param>
public sealed record Spread(IReadOnlyList<string> Over, string To, int Chance, int Wet);

/// <summary>Something that comes about when the weather has held for so long.</summary>
/// <param name="Chance">In a hundred, for each night it could.</param>
/// <param name="Rest">So many days it does not come again.</param>
/// <param name="Warns">So many days before, everybody knows.</param>
/// <param name="Harms">Two of these never follow each other closely.</param>
/// <param name="Ground">What it begins in, and <paramref name="Beside"/> which.</param>
/// <param name="Lays">What it makes of that hex; the rest is for the laws of that ground.</param>
/// <param name="Stays">It is foretold only when that weather will hold until it comes, so rain never makes a warning of fire a lie.</param>
/// <param name="Within">How far around that hex it makes the same of the same ground.</param>
/// <param name="Puts">Or the thing it puts there. One rule does one of the two.</param>
/// <param name="Shows">Everybody sees it come.</param>
public sealed record RuleEntry(string Id, string Name, string Text, string Weather, int Days, int Chance, int Rest, int Warns, bool Harms, string Ground, string? Beside, string? Lays, int Within, string? Puts, bool Shows, bool Stays) : Entry(Id, Name, Text);

/// <summary>Something a legion can do to the land beside it.</summary>
/// <param name="From">What gives the power to do it, in words of the game: one of them is enough. None: anyone can.</param>
/// <param name="Shared">The effort is for one body alone; the more there are, the less it takes, and never more than a day.</param>
public sealed record DeedEntry(string Id, string Name, string Text, int Effort, IReadOnlyList<string> From, bool Shared) : Entry(Id, Name, Text)
{
    /// <summary>What it costs a legion of so many.</summary>
    public int Price(int bodies, int day) => Shared ? Math.Clamp((Effort + bodies - 1) / Math.Max(1, bodies), 1, day) : Effort;
}

/// <summary>Something that stands on the land and gives, opens, holds or remembers. What it does is in its states.</summary>
public sealed record ThingEntry(string Id, string Name, string Text, string Start, IReadOnlyDictionary<string, ThingState> States) : Entry(Id, Name, Text);

/// <param name="Uses">What somebody can do with it while it is like this.</param>
/// <param name="After">What time makes of it.</param>
/// <param name="Finds">Which wild creatures may take it, and what becomes of them.</param>
public sealed record ThingState(string Name, string Text, IReadOnlyList<Use> Uses, Later? After, Finds? Finds);

/// <summary>A fortune: what it takes to come by it, and what it makes of one of them.</summary>
/// <param name="By">Kinds of creature, by id.</param>
/// <param name="Draws">From so many hexes off they come to it, on a day that is theirs to spend.</param>
/// <param name="Within">They spend a day no more than so many hexes from it.</param>
/// <param name="Chance">In a hundred, for each such day.</param>
/// <param name="To">What the thing is then.</param>
/// <param name="Makes">What one of them has from then on, by an id of the game.</param>
/// <param name="Leaves">What that one leaves behind when it falls.</param>
public sealed record Finds(IReadOnlyList<string> By, int Draws, int Within, int Chance, string To, string Makes, IReadOnlyDictionary<string, int> Leaves);

/// <param name="With">What it takes: a deed, by id, or any other word for what everybody can do.</param>
/// <param name="Gives">What can be carried away, by id.</param>
/// <param name="Sees">How far one sees from it, over everything that hides.</param>
/// <param name="Lays">What it does to the ground around it.</param>
public sealed record Use(string With, string To, int Effort, IReadOnlyDictionary<string, int> Gives, int Sees, Lays? Lays);

/// <param name="Over">The grounds it changes.</param>
/// <param name="Within">How many hexes around the thing.</param>
public sealed record Lays(IReadOnlyList<string> Over, string To, int Within);

/// <param name="To">What it is then; nothing when it is there no more.</param>
public sealed record Later(int Days, string? To);

/// <summary>A kind of land. It speaks in words; <see cref="WorldTuning"/> says what they mean in numbers.</summary>
/// <param name="Zones">The strength of each part of it, from the camp outwards.</param>
/// <param name="Spare">How many ways there are beside those that are needed.</param>
/// <param name="Gates">How many of the ways between its parts are grown over.</param>
/// <param name="Names">What its parts may be called.</param>
public sealed record LandEntry(string Id, string Name, string Text, int Wide, int High, IReadOnlyList<string> Zones, string Spare, string Ridges, string Gates, string Brush, string Water,
    string Stone, IReadOnlyList<Stand> Wild, IReadOnlyList<Stand> Things, IReadOnlyList<string> Names) : Entry(Id, Name, Text);

/// <summary>Somewhere a camp can stand. Around a land's the land lies open; any other is somebody's hold.</summary>
/// <param name="Opens">What has to be done before anybody knows a road there; nothing for the first.</param>
/// <param name="Kitchen">Whoever has nothing left is fed there, up to so many percent of their fill.</param>
/// <param name="Peddler">Somebody with a cart is there on any day.</param>
public sealed record PlaceEntry(string Id, string Name, string Text, string? Land, WayIn? Opens, int Kitchen, bool Peddler) : Entry(Id, Name, Text);

/// <summary>A kind of road.</summary>
/// <param name="Days">How long one of them is, at the least and at the most.</param>
/// <param name="Finds">Percent of a day's food that is found beside it.</param>
/// <param name="Great">There is one of it in every web, without water and shorter than any way round.</param>
public sealed record RoadEntry(string Id, string Name, string Text, (int Least, int Most) Days, string Ground, bool Water, int Finds, bool Great) : Entry(Id, Name, Text);

/// <summary>The roads to a place are known to whoever has seen so many parts of a land.</summary>
public sealed record WayIn(string Land, int Parts);

/// <param name="Zone">How deep in the land: 0 is the camp's own part.</param>
/// <param name="Near">It stands where one comes by, not where one has to look for it.</param>
/// <param name="Beside">The ground it stands next to.</param>
/// <param name="Later">Nobody of them is there at first: they come when the land has become what they like, and go when it is so no more.</param>
public sealed record Stand(string What, int Zone, bool Near, string? Beside, bool Later);
