namespace Keepverse.Rpg;

/// <summary>What a player can tell the active actor: move, back, skill, hold, release, leave, down or end, or to decide for itself.</summary>
public sealed record BattleCommand(string Do, Hex? To = null, string? Skill = null, Hex? At = null)
{
    public static BattleCommand Move(Hex to) => new("move", To: to);
    public static BattleCommand Use(string skill, Hex at) => new("skill", Skill: skill, At: at);
    /// <summary>Takes back a move that came to nothing but the walking.</summary>
    public static readonly BattleCommand Back = new("back");
    public static readonly BattleCommand Hold = new("hold");
    public static readonly BattleCommand End = new("end");
    /// <summary>Lets go of a stance, with a blow when there is somebody to give it to.</summary>
    public static BattleCommand Release(Hex? at) => new("release", At: at);

    /// <summary>The rest of this turn as it thinks best.</summary>
    public static readonly BattleCommand Auto = new("auto");

    /// <summary>Over the rim, alive.</summary>
    public static readonly BattleCommand Leave = new("leave");

    /// <summary>Puts down what it bears, for the rest of its turn.</summary>
    public static readonly BattleCommand Down = new("down");
}

/// <summary>An actor standing somewhere when the battle starts.</summary>
/// <param name="Name">What events and pages call it.</param>
public sealed record Placed(string Name, Build Build, Hex At);

/// <summary>A stack that enters later.</summary>
public sealed record Arrival(int Round, string Name, Build Build, Hex At);

/// <summary>Everything a battle starts from. The same setup and commands always give the same battle.</summary>
/// <param name="Radius">Of the hexagon it is fought on.</param>
/// <param name="Opening">How the enemy meets the warband; without one it simply comes.</param>
/// <param name="Seed">Where its chance comes from.</param>
/// <param name="Down">Names of those who put their packs down before it starts.</param>
public sealed record BattleSetup(int Radius, IReadOnlyList<Placed> Warband, IReadOnlyList<Placed> Enemies, IReadOnlyDictionary<Hex, string> Ground,
    IReadOnlyList<string> Twists, IReadOnlyList<Arrival> Arrivals, string? Opening = null, IReadOnlyList<string>? Down = null, ulong Seed = 0);
