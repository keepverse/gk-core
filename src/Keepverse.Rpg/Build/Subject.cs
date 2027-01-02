namespace Keepverse.Rpg;

/// <summary>One status on an actor.</summary>
/// <param name="Amount">Damage of a tick, percent of a charge, or what a Ward still absorbs.</param>
/// <param name="Ends">The time on the clock of the battle when it ends, or its first stack does; 0 when something else ends it.</param>
/// <param name="By">The fighter who caused it, or -1.</param>
/// <param name="Immune">Not the status itself but the time it cannot be gained.</param>
public sealed record Status(string Id, int Stacks, decimal Amount, int Ends, int By, bool Immune = false);

/// <summary>What the contributors read: a build, and what a battle does to it right now.</summary>
public sealed record Subject(Build Build, IReadOnlyList<Status> Statuses, IReadOnlyList<string> Twists)
{
    /// <summary>What it bore lies on the ground.</summary>
    public bool Down { get; init; }
    /// <summary>What it has left of each pool right now, where that is no longer what it came with.</summary>
    public Fills? Left { get; init; }

    public static Subject AtCamp(Build build) => new(build, Array.Empty<Status>(), Array.Empty<string>());
}
