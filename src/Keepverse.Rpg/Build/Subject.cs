namespace Keepverse.Rpg;

/// <summary>One status on an actor.</summary>
/// <param name="Amount">Damage of a tick, percent of a charge, or what a Ward still absorbs.</param>
/// <param name="Turns">Activations of the bearer left.</param>
/// <param name="Until">The round whose end removes it, for statuses counted in rounds.</param>
/// <param name="Fresh">Gained in the activation now running, which therefore does not count.</param>
/// <param name="By">The fighter who caused it, or -1.</param>
/// <param name="Immune">Not the status itself but the time it cannot be gained.</param>
public sealed record Status(string Id, int Stacks, decimal Amount, int Turns, int Until, bool Fresh, int By, bool Immune = false);

/// <summary>What the contributors read: a build, and what a battle does to it right now.</summary>
public sealed record Subject(Build Build, IReadOnlyList<Status> Statuses, IReadOnlyList<string> Twists)
{
    /// <summary>What it bore lies on the ground.</summary>
    public bool Down { get; init; }

    public static Subject AtCamp(Build build) => new(build, Array.Empty<Status>(), Array.Empty<string>());
}
