using Keepverse.Rpg;

namespace Keepverse.Legion;

/// <summary>A legion that was split off. Until there is a map it rests in camp.</summary>
public sealed record Legion(string Id, string Name);

/// <summary>Bodies of one species that are gone, or that came.</summary>
public sealed record Count(string Species, int Bodies)
{
    /// <summary>What they have learned, when they come.</summary>
    public int Xp { get; init; }
}

/// <summary>What the legion keeps about someone who fell beside the hero: they are back from this contract on.</summary>
public sealed record Recovering(int Until, int Fights)
{
    /// <summary>Fights they will still miss; none when they are well.</summary>
    public static int Of(RunState run, Person p) => p.Kept.Of<Recovering>(LegionPart.Name) is { } r ? Math.Clamp(r.Until - run.Contract, 0, r.Fights) : 0;
}

/// <summary>What the last fight did to the player's people.</summary>
/// <param name="Fell">Dead, and dead for good.</param>
/// <param name="Down">Ids of the commanders who fell. They live, and rest.</param>
/// <param name="Left">Alive, and gone: too little of them was led.</param>
/// <param name="Yielded">Beaten enemies who would march with the winner. They wait until the next fight.</param>
public sealed record Aftermath(IReadOnlyList<Count> Fell, IReadOnlyList<string> Down, IReadOnlyList<Count> Left, Count? Yielded);

/// <summary>What the legion part keeps in a save. The stacks themselves are the run's.</summary>
/// <param name="Founded">How many were ever split off, for the id of the next.</param>
public sealed record LegionState(IReadOnlyList<Legion> Others, int Founded, Aftermath? After)
{
    public static readonly LegionState None = new(Array.Empty<Legion>(), 0, null);
    public static LegionState Of(RunState run) => run.Kept.Of<LegionState>(LegionPart.Name) ?? None;
    public RunState In(RunState run) => run with { Kept = run.Kept.With(LegionPart.Name, this) };
}
