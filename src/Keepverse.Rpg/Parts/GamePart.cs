using System.Text.Json;

namespace Keepverse.Rpg;

/// <summary>Something a player can look at.</summary>
/// <param name="Begins">It can be read before there is a hero.</param>
public sealed record Page(string Id, Func<RunState, GameAnswer> Read, bool Begins = false)
{
    /// <summary>The same page about someone or something else: it is asked for as "id/which".</summary>
    public Func<RunState, string, GameAnswer>? Of { get; init; }
}

/// <summary>Something a player can do. It is a function from one run to the next, so that a preview is the real call on
/// a run that is then thrown away.</summary>
/// <param name="Begins">It can be given before there is a hero.</param>
public sealed record Command(string Id, Func<RunState, JsonElement, RunStep> Do, bool Begins = false)
{
    /// <summary>What a preview tells: the run before, the step, and what was given. Without it a preview only says whether the
    /// command is refused.</summary>
    public Func<RunState, RunStep, JsonElement, object?>? Shows { get; init; }

    /// <summary>A preview that is more than the step: also for what cannot be done yet. Null goes on to the step.</summary>
    public Func<RunState, JsonElement, GameAnswer?>? Foresees { get; init; }

    /// <summary>What the sender gets back: where the player is now, unless it says more.</summary>
    public Func<RunStep, object?> Gives { init => Returns = (step, _) => value(step); }

    /// <summary>The same, when it depends on what was given.</summary>
    public Func<RunStep, JsonElement, object?> Returns { get; init; } = (step, _) => new NowAt(step.Goes ?? step.Run.Place);
}

/// <summary>One system of the game. It registers what it adds; no list and no switch names it.</summary>
public interface IGamePart
{
    string Id { get; }
    IEnumerable<Page> Pages => Array.Empty<Page>();
    IEnumerable<Command> Commands => Array.Empty<Command>();

    /// <summary>What comes of a fight this part has made, once the player walks off its field.</summary>
    RunStep Settle(RunState run) => throw new InvalidOperationException($"'{Id}' makes no fights");

    /// <summary>Any fight is over and settled. Every part hears of it and may add its own to the run.</summary>
    /// <param name="before">The run as it stood on the field.</param>
    RunState Ended(RunState before, FightStory story, RunState after) => after;

    /// <summary>A stack of the player split, joined, fell, went away or came. Whoever keeps something by the id of a stack moves
    /// it along here.</summary>
    RunState Heard(RunState run, StackChange change) => run;

    /// <summary>Time went by in camp, as much as a fight takes, and everyone rested.</summary>
    RunState Rested(RunState run) => run;

    /// <summary>Somebody with a name has joined the player's people.</summary>
    RunState Joined(RunState run, string who) => run;

    /// <summary>Somebody with a name is about to march beside the hero. Why they will not, or null.</summary>
    string? Objects(RunState run, string who) => null;

    /// <summary>Somebody with a name is about to be given away for good. Why they must stay, or null.</summary>
    string? Keeps(RunState run, string who) => null;

    /// <summary>Bodies want to march with the hero. Null from a part that has nothing to say about it.</summary>
    RunStep? Welcome(RunState run, string species, int bodies) => null;

    /// <summary>A save was opened. Throws <see cref="ContentException"/> when what this part keeps in it can no longer be.</summary>
    RunState Opened(RunState run) => run;
}

/// <summary>Something happened to a stack of the player. The run is already changed.</summary>
/// <param name="Stack">Whose it was; for <see cref="Came"/>, where they are now.</param>
/// <param name="To">The stack they are in now: the new one of a split, or the one they joined.</param>
/// <param name="Bodies">How many it was about.</param>
/// <param name="Of">Out of how many that were in <paramref name="Stack"/>.</param>
public sealed record StackChange(string Kind, string Stack, string? To, int Bodies, int Of)
{
    public const string Split = "split";
    public const string Joined = "joined";
    public const string Fell = "fell";
    /// <summary>Gone from the player for good, and alive.</summary>
    public const string Left = "left";
    public const string Came = "came";
}

/// <summary>What a part may use of the game it is in.</summary>
/// <param name="Begin">Starts any fight for the player.</param>
/// <param name="Welcome">Takes bodies in beside the hero, whoever sends them, or says why there is no room.</param>
/// <param name="Joined">Lets every part know of somebody with a name who is new among the player's people.</param>
/// <param name="Objects">Why somebody with a name will not march, whoever knows of it; null when nobody does.</param>
/// <param name="Keeps">Why somebody with a name cannot be given away, whoever knows of it; null when nobody does.</param>
/// <param name="Tell">Lets every part hear of a change to a stack; gives back the run they made of it.</param>
public sealed record GameTable(RpgRules Rules, Func<RunState, Fight, RunStep> Begin, Func<RunState, StackChange, RunState> Tell, Func<RunState, string, int, RunStep> Welcome, Func<RunState, string, string?> Objects, Func<RunState, string, RunState> Joined, Func<RunState, string, string?> Keeps)
{
    /// <summary>Pages say who somebody is in one way.</summary>
    internal CampPages Pages { get; init; } = null!;
}

/// <summary>Reads what a command was given.</summary>
public static class Given
{
    public static T As<T>(JsonElement give) => give.ValueKind == JsonValueKind.Object ? give.Deserialize<T>(Game.Json) ?? throw new JsonException("nothing was given") : throw new JsonException("nothing was given");

    public static string Text(JsonElement give, string field) => give.ValueKind == JsonValueKind.Object && give.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String
        ? v.GetString()! : throw new JsonException($"'{field}' is missing");
}
