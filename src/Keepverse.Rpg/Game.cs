using System.Text.Json;
using System.Text.Json.Serialization;

namespace Keepverse.Rpg;

/// <summary>An answer, or the reason there is none. Exactly one is set, except for a preview that has nothing to show.</summary>
public sealed record GameAnswer(object? Value, string? Refusal = null);

/// <summary>The run to keep and what to send back. A refused command leaves the run as it was.</summary>
public sealed record GameReply(RunState? Run, object? Result, string? Refusal = null);

/// <summary>The whole game behind the client's port: pages to read, commands to preview and send. It is the sum of its
/// parts and knows none of them by name.</summary>
public sealed class Game
{
    /// <summary>Writes every page, preview and result as the client's port types.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        Converters = { new EventWriter() },
    };

    readonly CampPages _pages;
    readonly IReadOnlyList<IGamePart> _parts;
    readonly GameTable _table;
    readonly IReadOnlyDictionary<string, Page> _readable;
    readonly IReadOnlyDictionary<string, Command> _commands;

    /// <param name="newSeed">Where a new run's seed comes from; the rules never make one up.</param>
    /// <param name="more">Parts beside those every game has.</param>
    public Game(RpgContent content, Func<ulong> newSeed, params Func<GameTable, IGamePart>[] more)
    {
        Rules = new RpgRules(content);
        var run = new Run(Rules);
        _pages = new CampPages(Rules, run);
        var table = _table = new GameTable(Rules, run.Begin, () => _parts!) { Pages = _pages, Runs = run };
        _parts = new IGamePart[] { new HeroPart(content, run, _pages, newSeed, table), new BuildsPart(table), new ContractPart(run, _pages, table), new BattlePart(run, Settle), new PoolPart(table), new CompendiumPart(Rules, _pages), new ChroniclePart(Named) }.Concat(more.Select(make => make(table))).ToArray();
        _ = Once("part", _parts, p => p.Id, _ => "");
        _readable = Once("page", _parts.SelectMany(p => p.Pages.Select(x => (p, x))), x => x.x.Id, x => x.p.Id).ToDictionary(x => x.Key, x => x.Value.x);
        _commands = Once("command", _parts.SelectMany(p => p.Commands.Select(x => (p, x))), x => x.x.Id, x => x.p.Id).ToDictionary(x => x.Key, x => x.Value.x);
    }

    string? Named(string id) => _parts.Select(p => p.Named(id)).FirstOrDefault(n => n is not null);

    /// <summary>A name has one owner; two parts that bring the same one are a mistake of whoever joined them.</summary>
    static Dictionary<string, T> Once<T>(string what, IEnumerable<T> all, Func<T, string> id, Func<T, string> owner)
    {
        var known = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var x in all)
            if (!known.TryAdd(id(x), x)) throw new ArgumentException($"{what} '{id(x)}' is brought twice: {owner(known[id(x)])} {owner(x)}".TrimEnd());
        return known;
    }

    /// <summary>The part that made the fight says what comes of it, then every part hears how it went.</summary>
    RunStep Settle(RunState run)
    {
        var maker = _parts.FirstOrDefault(p => p.Id == run.Battle!.Fight.From) ?? throw new ContentException($"save: nobody here settles a fight of '{run.Battle!.Fight.From}'");
        var step = maker.Settle(run);
        if (step.Refusal is not null) return step;
        var story = _parts.Aggregate(FightStory.Of(Rules, run), (told, part) => told.Sparing(part.Spares(run, told)));
        var after = _parts.Aggregate(step.Run, (now, part) => part.Ended(run, story, now));
        // A contract takes days. They go by once everybody has what came of it, for it is eaten on the way home.
        return step with { Run = maker.Id == Offer.Maker ? _table.Days(after, NightSpent.Contract) : after };
    }

    public RpgRules Rules { get; }

    public string Save(RunState run) => Rpg.Save.Write(run);

    public RunState Load(string save) => Tidied(_parts.Aggregate(Rpg.Save.Read(Rules, save), (run, part) => part.Opened(run)));

    RunState Tidied(RunState run) => _parts.Aggregate(run, (at, part) => part.Tidied(at));

    /// <summary>The command itself, and the run put right after it.</summary>
    RunStep Done(Command c, RunState run, JsonElement give) => c.Do(run, give) is var step && step.Refusal is null ? step with { Run = Tidied(step.Run) } : step;

    /// <summary>The title page lists every save, so the host that keeps them names them.</summary>
    public TitleView Title(IEnumerable<(string Id, RunState Run)> saves, int lost = 0) => _pages.Title(saves, lost);

    const string Nobody = "There is no hero yet.";

    /// <summary>Any page of one run.</summary>
    public GameAnswer Read(RunState? run, string page)
    {
        var (id, which) = page.IndexOf('/') is var cut and > 0 ? (page[..cut], page[(cut + 1)..]) : (page, null);
        if (!_readable.TryGetValue(id, out var p) || which is not null && p.Of is null) return new(null, $"There is no page '{page}'.");
        if (run is null && !p.Begins) return new(null, Nobody);
        return which is null ? p.Read(run ?? new RunState()) : p.Of!(run ?? new RunState(), which);
    }

    /// <summary>What the command would change. It runs the command itself and throws the new run away.</summary>
    /// <param name="page">Any page as it would be then, in place of what the command itself has to show: what one part does may
    /// matter most to another.</param>
    public GameAnswer Preview(RunState? run, string command, JsonElement give, string? page = null) => Given(run, command, (c, now) =>
    {
        if (page is not null) return Done(c, now, give) is var then && then.Refusal is null ? Read(c.Expects is { } expects ? Tidied(expects(now, give)) : then.Run, page) : new(null, then.Refusal);
        if (c.Foresees?.Invoke(now, give) is { } seen) return seen;
        var step = Done(c, now, give);
        return step.Refusal is not null ? new(null, step.Refusal) : new(c.Shows?.Invoke(now, step, give));
    }, why => new(null, why));

    public GameReply Send(RunState? run, string command, JsonElement give) => Given<GameReply>(run, command, (c, now) =>
    {
        var step = Done(c, now, give);
        return step.Refusal is not null ? new(run, null, step.Refusal) : new(step.Run, c.Returns(step, give));
    }, why => new(run, null, why));

    T Given<T>(RunState? run, string command, Func<Command, RunState, T> go, Func<string, T> refuse)
    {
        if (!_commands.TryGetValue(command, out var c)) return refuse($"There is no command '{command}'.");
        if (run is null && !c.Begins) return refuse(Nobody);
        if (run?.Over is { } end && !c.Begins && !c.Ever) return refuse(end);
        try { return go(c, run ?? new RunState()); }
        catch (JsonException e) { return refuse($"That command cannot be read: {e.Message}"); }
    }

    /// <summary>A list of events holds many shapes; each is written as what it is.</summary>
    sealed class EventWriter : JsonConverter<BattleEvent>
    {
        public override bool CanConvert(Type type) => type == typeof(BattleEvent);
        public override BattleEvent Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, BattleEvent value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, value.GetType(), options);
    }
}
