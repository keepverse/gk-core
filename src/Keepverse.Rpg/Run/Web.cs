namespace Keepverse.Rpg;

/// <summary>All that the band asks of the world between the places its camp can stand at. Whoever keeps the world answers it.</summary>
public interface IWeb
{
    /// <summary>By id, in their order.</summary>
    IReadOnlyList<string> Places { get; }

    /// <summary>The roads that leave a place, by id.</summary>
    IReadOnlyList<string> RoadsFrom(string place);

    RoadKnown Road(string road);

    PlaceKnown Place(string place);
}

/// <summary>A road, as anybody can tell it who has asked about it.</summary>
/// <param name="Kind">What sort of road it is, by id.</param>
/// <param name="From">One end of it, and <paramref name="To"/> the other.</param>
/// <param name="Ground">What it goes over, by id.</param>
/// <param name="Water">There is water beside it every night.</param>
/// <param name="Finds">Percent of a day's food that is found beside it.</param>
public sealed record RoadKnown(string Id, string Kind, string Name, string Text, string From, string To, int Days, string Ground, bool Water, int Finds)
{
    public string Other(string end) => end == From ? To : From;
}

/// <summary>What is known of a place.</summary>
/// <param name="Land">There is open land around it, and a board in the camp.</param>
/// <param name="Closed">Why nobody knows a road there yet; none when somebody does.</param>
/// <param name="Been">The camp has stood there.</param>
/// <param name="Kitchen">Whoever has nothing left is fed there, up to so many percent of their fill.</param>
/// <param name="Peddler">Somebody to barter with is there on any day.</param>
public sealed record PlaceKnown(string Id, string Name, string Text, bool Land, string? Closed, bool Been, int Kitchen, bool Peddler);
