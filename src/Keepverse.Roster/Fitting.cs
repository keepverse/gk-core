namespace Keepverse.Roster;

/// <summary>Something a stack has by number: gear for one place, or the path it was trained in. It is of use only when everybody has it.</summary>
/// <param name="Bodies">How many of them have it.</param>
public sealed record Fit(string Id, int Bodies)
{
    public bool Works(int bodies) => bodies > 0 && Bodies >= bodies;
    public int Missing(int bodies) => Math.Max(0, bodies - Bodies);

    /// <summary>Some go elsewhere. Who has none goes last: those who have it stay together as long as they can.</summary>
    /// <param name="of">Out of so many.</param>
    public (Fit Stays, Fit Goes) Part(int leaving, int of) => Math.Min(Bodies, of - leaving) is var stays ? (this with { Bodies = stays }, this with { Bodies = Bodies - stays }) : default;

    /// <summary>So many are left. Whoever fell took theirs along.</summary>
    public Fit Left(int bodies) => this with { Bodies = Math.Min(Bodies, bodies) };
}
