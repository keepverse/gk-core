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
    /// <summary>It changes nothing, and can be given also when the tale has stopped.</summary>
    public bool Ever { get; init; }

    /// <summary>What a preview tells: the run before, the step, and what was given. Without it a preview only says whether the
    /// command is refused.</summary>
    public Func<RunState, RunStep, JsonElement, object?>? Shows { get; init; }

    /// <summary>A preview that is more than the step: also for what cannot be done yet. Null goes on to the step.</summary>
    public Func<RunState, JsonElement, GameAnswer?>? Foresees { get; init; }

    /// <summary>The run as far as anybody can foresee it, for a command whose own outcome nobody can: any page asked for beside a preview is
    /// read from this. It is made by the same rules on a copy.</summary>
    public Func<RunState, JsonElement, RunState>? Expects { get; init; }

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

    /// <summary>Who of the beaten is not dead after all. It is asked before anybody counts the dead.</summary>
    IReadOnlyList<Alive> Spares(RunState before, FightStory story) => Array.Empty<Alive>();

    /// <summary>Any fight is over and settled. Every part hears of it and may add its own to the run.</summary>
    /// <param name="before">The run as it stood on the field.</param>
    RunState Ended(RunState before, FightStory story, RunState after) => after;

    /// <summary>A night is over for the player's band. It is asked once for every night, in order, by whoever let the day pass; a part
    /// changes what is its own, and never lets a day pass from in here.</summary>
    RunState Night(RunState run, NightSpent night) => run;

    /// <summary>As many days go by as a contract takes. Whoever keeps the world lets it go on, tells of each night, and gives the run
    /// back; null from everybody else.</summary>
    RunState? Days(RunState run, string where) => null;

    /// <summary>How many days that is; null from everybody else.</summary>
    int? Takes => null;

    /// <summary>What whoever is in the camp should hear before setting out.</summary>
    IEnumerable<string> Warns(RunState run) => Array.Empty<string>();

    /// <summary>The places and roads of the world, as they are known now. Null from everybody but whoever keeps it.</summary>
    IWeb? Web(RunState run) => null;

    /// <summary>The nights those days have, as far as the band goes. Null from everybody but whoever keeps the world.</summary>
    IReadOnlyList<NightSpent>? Nights(RunState run, string where) => null;

    /// <summary>A stack of the player split, joined, fell, went away or came. Whoever keeps something by the id of a stack moves
    /// it along here.</summary>
    RunState Heard(RunState run, StackChange change) => run;

    /// <summary>A nameless body of this kind becomes somebody, who rests in camp and stands last among the people. Null from a part that has nothing to say about it.</summary>
    /// <param name="from">Where they come from, as it is told ever after.</param>
    RunState? Names(RunState run, string species, string from) => null;

    /// <summary>Somebody with a name has joined the player's people.</summary>
    RunState Joined(RunState run, string who) => run;

    /// <summary>Somebody with a name went a day without food.</summary>
    RunState Starved(RunState run, string who) => run;

    /// <summary>Somebody with a name is about to march beside the hero. Why they will not, or null.</summary>
    string? Objects(RunState run, string who) => null;

    /// <summary>Newcomers would spoil what this stack has in common, so they stand apart as long as there is a place.</summary>
    bool Apart(RunState run, string stack) => false;

    /// <summary>Somebody with a name is about to be given away for good. Why they must stay, or null.</summary>
    string? Keeps(RunState run, string who) => null;

    /// <summary>Puts right what this part answers for, whoever changed the run. It is asked after every command that was not refused,
    /// in a preview too, and when a save is opened. Where nothing is wrong it gives back the very same run.</summary>
    RunState Tidied(RunState run) => run;

    /// <summary>Bodies want to march with the hero. Null from a part that has nothing to say about it.</summary>
    RunStep? Welcome(RunState run, string species, int bodies) => null;

    /// <summary>Goods that somebody waits for from the player, as far as this part knows of it.</summary>
    IEnumerable<Pledged> Awaits(RunState run) => Array.Empty<Pledged>();

    /// <summary>What an id of this part's records is called, or null when it is none of them.</summary>
    string? Named(string id) => null;

    /// <summary>A save was opened. Throws <see cref="ContentException"/> when what this part keeps in it can no longer be.</summary>
    RunState Opened(RunState run) => run;
}

/// <summary>So many of a good that somebody waits for.</summary>
/// <param name="Days">Days until they stop waiting.</param>
public sealed record Pledged(string Good, int N, int Days);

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

/// <summary>How the band spent a night.</summary>
/// <param name="Day">The day that ended with it.</param>
/// <param name="Where"><see cref="Land"/>, <see cref="Camp"/>, <see cref="Contract"/> or <see cref="Road"/>. On the road nobody has a camp, so
/// everybody walks.</param>
/// <param name="Water">There was water where they slept.</param>
/// <param name="Rested">They had not marched that day.</param>
public sealed record NightSpent(int Day, string Where, bool Water, bool Rested)
{
    public const string Land = "land", Camp = "camp", Contract = "contract", Road = "road";

    /// <summary>How much of a whole day's march they have in their legs, in percent.</summary>
    public int Marched { get; init; }

    /// <summary>The ground they walked over, by id, where it is one all day long.</summary>
    public string? Ground { get; init; }

    /// <summary>Percent of a day's food they found, where the way itself says so.</summary>
    public int? Finds { get; init; }

    /// <summary>It came right after another one, and nobody could do anything between the two.</summary>
    public bool Follows { get; init; }

    /// <summary>One of several nights in a row away from the land. To a contract they march on the first day and back on the last; between
    /// those they are there.</summary>
    /// <param name="n">Which of them it is, from 1.</param>
    /// <param name="before">What they had marched already when they set out.</param>
    public static NightSpent Of(int day, int n, int of, string where, int before = 0) => new(day, where, Water: true, Rested: where == Camp && (n > 1 || before == 0))
    { Marched = where == Contract && (n == 1 || n == of) ? 100 : n == 1 ? before : 0, Follows = n > 1 };
}

/// <summary>What a part may use of the game it is in. Whatever it asks here it asks of every part, and learns from none who answered.</summary>
public sealed class GameTable
{
    readonly Func<RunState, Fight, RunStep> _begin;
    readonly Func<IReadOnlyList<IGamePart>> _parts;

    /// <param name="parts">Everybody at the table, once they have all sat down.</param>
    public GameTable(RpgRules rules, Func<RunState, Fight, RunStep> begin, Func<IReadOnlyList<IGamePart>> parts) => (Rules, _begin, _parts) = (rules, begin, parts);

    public RpgRules Rules { get; }

    /// <summary>Pages say who somebody is in one way.</summary>
    internal CampPages Pages { get; init; } = null!;

    internal Run Runs { get; init; } = null!;

    /// <summary>A fight with somebody who roams over that ground, as strong as a contract for whoever marches now.</summary>
    /// <param name="number">Of whom; the same number is the same people.</param>
    public Fight Roaming(RunState run, string ground, int number) => OfferMaker.Roaming(Rules, run, ground, number);

    /// <summary>The run after a fight that was no contract: what it taught, and what the bodies of the beaten give.</summary>
    public RunState Paid(RunState run) => WildMaker.Paid(Rules.Content, run, FightStory.Of(Rules, run)).Run;

    /// <summary>Starts any fight for the player.</summary>
    public RunStep Begin(RunState run, Fight fight) => _begin(run, fight);

    /// <summary>Lets every part hear of a change to a stack; gives back the run they made of it.</summary>
    public RunState Tell(RunState run, StackChange change) => _parts().Aggregate(run, (now, part) => part.Heard(now, change));

    /// <summary>A nameless body becomes somebody, whoever can give names; null when nobody can.</summary>
    public RunState? Names(RunState run, string species, string from) => _parts().Select(p => p.Names(run, species, from)).FirstOrDefault(r => r is not null);

    /// <summary>Lets every part know of somebody with a name who is new among the player's people.</summary>
    public RunState Joined(RunState run, string who) => _parts().Aggregate(run, (now, part) => part.Joined(now, who));

    /// <summary>Lets every part know of somebody with a name who had nothing to eat; for whoever feeds them.</summary>
    public RunState Starved(RunState run, string who) => _parts().Aggregate(run, (now, part) => part.Starved(now, who));

    /// <summary>Lets every part hear that a night is over, and it is the next day; for whoever lets a day pass.</summary>
    public RunState Night(RunState run, NightSpent night) => _parts().Aggregate(run, (now, part) => now.Over is null ? part.Night(now, night) : now) with { Day = night.Day + 1 };

    /// <summary>The places and roads of the world; null where nobody keeps one.</summary>
    public IWeb? Web(RunState run) => _parts().Select(p => p.Web(run)).FirstOrDefault(w => w is not null);

    /// <summary>The camp is struck. The board stays behind.</summary>
    public RunState SetOut(RunState run) => run with { Out = NightSpent.Road, Offers = Array.Empty<Offer>(), News = null };

    /// <summary>The camp stands again, and where there is land around it somebody hangs up a new board.</summary>
    /// <param name="days">So many they were on the way.</param>
    public RunState Arrive(RunState run, RoadKnown road, string place, int days)
    {
        var (there, told) = (Web(run)!.Place(place), ChroniclePart.Of(run));
        run = run with
        {
            At = place, Out = null, Contract = run.Contract + 1,
            Kept = run.Kept.With(ChroniclePart.Name, told.Write(ChroniclePart.Arrived, FormattableString.Invariant($"arrived/{run.Day}"), run.Day, there.Name, new[] { RunState.HeroId, place },
                new Dictionary<string, int> { ["days"] = days, ["first"] = there.Been ? 0 : 1 }, new Dictionary<string, string> { ["from"] = run.At!, ["road"] = road.Kind }, new[] { World.Chronicle.Everyone })),
        };
        return there.Land ? Runs.Board(run) : run;
    }

    /// <summary>How many days a contract takes, when nobody who keeps the world says.</summary>
    const int Unwatched = 3;

    /// <summary>How many days a contract takes.</summary>
    public int Takes => _parts().Select(p => p.Takes).FirstOrDefault(days => days is not null) ?? Unwatched;

    /// <summary>What to hear before setting out, from every part.</summary>
    public IReadOnlyList<string> Warnings(RunState run) => _parts().SelectMany(p => p.Warns(run)).ToArray();

    /// <summary>Lets as many days go by as a contract takes, and the world goes on meanwhile.</summary>
    /// <param name="where">How they are spent: a word of <see cref="NightSpent"/>.</param>
    public RunState Days(RunState run, string where) => _parts().Select(p => p.Days(run, where)).FirstOrDefault(r => r is not null)
        ?? Foreseen(run, where);

    /// <summary>The same for the band alone: what the nights will make of it, when nothing else happens. What the world does meanwhile is for nobody
    /// to know.</summary>
    public RunState Foreseen(RunState run, string where) => (_parts().Select(p => p.Nights(run, where)).FirstOrDefault(n => n is not null) ?? Enumerable.Range(1, Takes).Select(n => NightSpent.Of(run.Day + n - 1, n, Takes, where))).Aggregate(run, Night);

    /// <summary>Why somebody with a name will not march, whoever knows of it; null when nobody does.</summary>
    public string? Objects(RunState run, string who) => _parts().Select(p => p.Objects(run, who)).FirstOrDefault(why => why is not null);

    /// <summary>Whether newcomers would spoil what this stack has in common.</summary>
    public bool Apart(RunState run, string stack) => _parts().Any(p => p.Apart(run, stack));

    /// <summary>Why somebody with a name cannot be given away, whoever knows of it; null when nobody does.</summary>
    public string? Keeps(RunState run, string who) => _parts().Select(p => p.Keeps(run, who)).FirstOrDefault(why => why is not null);

    /// <summary>All the goods somebody waits for, whoever knows of it.</summary>
    public IReadOnlyList<Pledged> Awaited(RunState run) => _parts().SelectMany(p => p.Awaits(run)).ToArray();

    /// <summary>Takes bodies in beside the hero, whoever sends them, or says why there is no room.</summary>
    public RunStep Welcome(RunState run, string species, int bodies) => _parts().Select(p => p.Welcome(run, species, bodies)).FirstOrDefault(step => step is not null) ?? RunStep.To(run.WithStack(species, bodies));

    /// <summary>An item as a page shows it to this hero.</summary>
    public ItemView Look(RunState run, Item item) => Pages.Item(item, run.Hero.Scores);

    /// <summary>What wearing it would change.</summary>
    public IReadOnlyList<ChangeView> Wearing(RunState run, Item item) => Pages.Wearing(run, Pages.Sheet(run), item);
}

/// <summary>Reads what a command was given.</summary>
public static class Given
{
    public static T As<T>(JsonElement give) => give.ValueKind == JsonValueKind.Object ? give.Deserialize<T>(Game.Json) ?? throw new JsonException("nothing was given") : throw new JsonException("nothing was given");

    public static string Text(JsonElement give, string field) => give.ValueKind == JsonValueKind.Object && give.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String
        ? v.GetString()! : throw new JsonException($"'{field}' is missing");
}
