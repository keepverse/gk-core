using System.Text.Json.Serialization;

namespace Keepverse.World;

/// <summary>A land as it was forged. It never changes: what happens on it lies on top, in the <see cref="World"/>.</summary>
/// <param name="Land">The record it was forged from.</param>
/// <param name="Forge">Which forge made it; a later one may make another land of the same seed.</param>
/// <param name="Rows">The ground, one letter a hex.</param>
/// <param name="Parts">Which zone a hex belongs to, one letter a hex: 'a' is the first.</param>
public sealed record Page(string Land, int Forge, [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] ulong Seed,
    IReadOnlyList<string> Rows, IReadOnlyList<string> Parts, IReadOnlyList<Zone> Zones, int Camp)
{
    static readonly Dictionary<(int, int), Grid> Grids = new();

    [JsonIgnore] public int Wide => Rows[0].Length;
    [JsonIgnore] public int High => Rows.Count;

    /// <summary>One of each size is made and shared.</summary>
    [JsonIgnore] public Grid Grid => GridOf(Wide, High);

    public static Grid GridOf(int wide, int high)
    {
        lock (Grids) return Grids.TryGetValue((wide, high), out var known) ? known : Grids[(wide, high)] = Grid.Page(wide, high);
    }

    public char SignAt(int hex) => Rows[hex / Wide][hex % Wide];
    public int PartAt(int hex) => Parts[hex / Wide][hex % Wide] - 'a';
    public Zone ZoneAt(int hex) => Zones[PartAt(hex)];
}

/// <summary>A part of the land with a name of its own.</summary>
/// <param name="Depth">How many parts lie between it and the camp's, which is 0.</param>
/// <param name="Strength">How strong what lives there is, in the land's own word.</param>
public sealed record Zone(string Name, int Depth, string Strength, int Centre);
