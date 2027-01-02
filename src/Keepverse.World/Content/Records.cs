namespace Keepverse.World;

/// <summary>What a ground is to somebody who walks over the land. Its name and what it does in a fight are the game's.</summary>
/// <param name="Cost">The effort of entering it; null when nobody can.</param>
/// <param name="Hides">It cannot be looked through.</param>
/// <param name="Sign">How a page writes it.</param>
public sealed record LandGround(string Id, int? Cost, bool Hides, char Sign);

/// <summary>Something that stands on the land and gives, opens, holds or remembers. What it does is in its states.</summary>
public sealed record ThingEntry(string Id, string Name, string Text, string Start, IReadOnlyDictionary<string, ThingState> States) : Entry(Id, Name, Text);

/// <param name="Uses">What somebody can do with it while it is like this.</param>
/// <param name="After">What time makes of it.</param>
public sealed record ThingState(string Name, string Text, IReadOnlyList<Use> Uses, Later? After);

/// <param name="With">What it takes: the name of something a legion can do.</param>
/// <param name="Gives">What can be carried away, by id.</param>
/// <param name="Sees">How far one sees from it, over everything that hides.</param>
public sealed record Use(string With, string To, int Effort, IReadOnlyDictionary<string, int> Gives, int Sees);

public sealed record Later(int Days, string To);

/// <summary>A kind of land. It speaks in words; <see cref="WorldTuning"/> says what they mean in numbers.</summary>
/// <param name="Zones">The strength of each part of it, from the camp outwards.</param>
/// <param name="Spare">How many ways there are beside those that are needed.</param>
/// <param name="Names">What its parts may be called.</param>
public sealed record LandEntry(string Id, string Name, string Text, int Wide, int High, IReadOnlyList<string> Zones, string Spare, string Ridges, string Brush, string Water,
    string Stone, IReadOnlyList<Stand> Wild, IReadOnlyList<Stand> Things, IReadOnlyList<string> Names) : Entry(Id, Name, Text);

/// <param name="Zone">How deep in the land: 0 is the camp's own part.</param>
/// <param name="Near">It stands where one comes by, not where one has to look for it.</param>
public sealed record Stand(string What, int Zone, bool Near);
