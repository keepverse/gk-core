using System.Text.Json;
using System.Text.Json.Serialization;

namespace Keepverse.Rpg;

/// <summary>An answer, or the reason there is none. Exactly one is set, except for a preview that has nothing to show.</summary>
public sealed record GameAnswer(object? Value, string? Refusal = null);

/// <summary>The run to keep and what to send back. A refused command leaves the run as it was.</summary>
public sealed record GameReply(RunState? Run, object? Result, string? Refusal = null);

/// <summary>The whole game behind the client's port: pages to read, commands to preview and send.</summary>
public sealed class Game
{
    /// <summary>Writes every page, preview and result as the client's port types.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        Converters = { new EventWriter() },
    };

    readonly RpgRules _rules;
    readonly Run _run;
    readonly CampPages _pages;
    readonly Func<ulong> _newSeed;

    /// <param name="newSeed">Where a new run's seed comes from; the rules never make one up.</param>
    public Game(RpgContent content, Func<ulong> newSeed)
    {
        _rules = new RpgRules(content);
        _run = new Run(_rules);
        _pages = new CampPages(_rules, _run);
        _newSeed = newSeed;
    }

    public RpgRules Rules => _rules;

    public string Save(RunState run) => Rpg.Save.Write(run);

    public RunState Load(string save) => Rpg.Save.Read(_rules, save);

    /// <summary>The title page lists every save, so the host that keeps them names them.</summary>
    public TitleView Title(IEnumerable<(string Id, RunState Run)> saves, int lost = 0) => _pages.Title(saves, lost);

    /// <summary>Any page of one run.</summary>
    public GameAnswer Read(RunState? run, string page) => page switch
    {
        "creation" => new(_pages.Creation()),
        _ when run is null => new(null, "There is no hero yet."),
        "camp" => new(_pages.Camp(run)),
        "contracts" => new(_pages.Contracts(run)),
        "battle" => run.Battle is { } log ? new(BattlePages.View(run.Live!, log.Fight, run.Taken)) : new(null, "There is no battle."),
        "drop" => run.Spoils is null ? new(null, "There is nothing to take.") : new(_pages.Drop(run)),
        "hero" => new(_pages.Hero(run)),
        "tree" => new(_pages.Tree(run)),
        _ => new(null, $"There is no page '{page}'."),
    };

    /// <summary>What the command would change. It runs the command itself and throws the new run away.</summary>
    public GameAnswer Preview(RunState? run, string command, JsonElement give)
    {
        try
        {
            if (command == "hero.create")
            {
                var d = Give<HeroDraft>(give);
                var name = string.IsNullOrWhiteSpace(d.Name) ? "?" : d.Name;
                return _run.RefuseDraft(name, d.Species, d.Weapon, StackOf(d), d.Attributes) is { } why ? new(null, why) : new(_pages.Sheet(_run.Draft(0, name, d.Species, d.Weapon, StackOf(d), d.Attributes)).Numbers);
            }
            if (run is null) return new(null, "There is no hero yet.");
            if (command == "drop.take")
            {
                var id = Text(give, "item");
                return run.Spoils?.Items.FirstOrDefault(i => i.Id == id) is { } item ? new(Changes(run, run with { Worn = _run.WornWith(run, item) })) : new(null, "That item is not on offer.");
            }
            if (command == "tree.open" && _rules.Content.Nodes.Find(Text(give, "node")) is { } node && !run.Nodes.Contains(node.Id)) return new(NodeAlone(run, node));
            var step = Step(run, command, give);
            if (step.Refusal is not null) return new(null, step.Refusal);
            return command switch
            {
                "battle.act" => new(BattlePages.Preview(run.Live!, new BattleStep(step.Run.Live!, step.Events), Give<BattleCommand>(give))),
                "gear.wear" or "gear.remove" or "attribute.raise" => new(Changes(run, step.Run)),
                _ => new(null),
            };
        }
        catch (JsonException e) { return new(null, Unreadable(e)); }
    }

    public GameReply Send(RunState? run, string command, JsonElement give)
    {
        try
        {
            if (run is null && command != "hero.create") return new(null, null, "There is no hero yet.");
            var step = Step(run, command, give);
            if (step.Refusal is not null) return new(run, null, step.Refusal);
            return new(step.Run, command switch
            {
                "battle.act" => new BattleReport(step.Events, BattlePages.View(step.Run.Live!, step.Run.Battle!.Fight, step.Run.Taken)),
                "gear.wear" or "gear.remove" or "attribute.raise" or "attribute.reset" => _pages.Hero(step.Run),
                "tree.open" or "tree.reset" => _pages.Tree(step.Run),
                _ => new NowAt(step.Run.Place),
            });
        }
        catch (JsonException e) { return new(run, null, Unreadable(e)); }
    }

    RunStep Step(RunState? run, string command, JsonElement give) => command switch
    {
        "hero.create" => Give<HeroDraft>(give) is var d ? _run.Create(_newSeed(), d.Name, d.Species, d.Weapon, StackOf(d), d.Attributes) : throw new JsonException(),
        "save.open" => RunStep.To(run!),
        "contract.take" => _run.Take(run!, Text(give, "contract")),
        "battle.act" => _run.Act(run!, Give<BattleCommand>(give)),
        "battle.leave" => _run.Leave(run!),
        "drop.take" => _run.TakeDrop(run!, Text(give, "item")),
        "gear.wear" => _run.Wear(run!, Text(give, "item")),
        "gear.remove" => Enum.TryParse<GearSlot>(Text(give, "slot"), out var slot) ? _run.Remove(run!, slot) : RunStep.No(run, "There is no such slot."),
        "attribute.raise" => _run.Raise(run!, Text(give, "attribute")),
        "attribute.reset" => _run.ResetAttributes(run!),
        "tree.open" => _run.OpenNode(run!, Text(give, "node")),
        "tree.reset" => _run.ResetNodes(run!),
        _ => RunStep.No(run, $"There is no command '{command}'."),
    };

    string StackOf(HeroDraft d) => d.Stack ?? _rules.Content.Tuning.StartStacks[0];

    IReadOnlyList<ChangeView> Changes(RunState before, RunState after) => _pages.Sheet(before).To(_pages.Sheet(after));

    /// <summary>What a node does for this hero, also while it is out of reach: a plan needs to see past the next step.
    /// A need not met yet counts as met on both sides, so only the node shows.</summary>
    IReadOnlyList<ChangeView> NodeAlone(RunState run, NodeEntry node)
    {
        var scores = run.Scores.ToDictionary(s => s.Key, s => Math.Max(s.Value, (int)Math.Ceiling(node.Need.Scores.GetValueOrDefault(s.Key))), StringComparer.Ordinal);
        var ready = run with { Scores = scores };
        return Changes(ready, ready with { Nodes = run.Nodes.Append(node.Id).ToArray() });
    }

    static T Give<T>(JsonElement give) => give.ValueKind == JsonValueKind.Object ? give.Deserialize<T>(Json) ?? throw new JsonException("nothing was given") : throw new JsonException("nothing was given");

    static string Text(JsonElement give, string field) => give.ValueKind == JsonValueKind.Object && give.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String
        ? v.GetString()! : throw new JsonException($"'{field}' is missing");

    static string Unreadable(JsonException e) => $"That command cannot be read: {e.Message}";

    /// <summary>A list of events holds many shapes; each is written as what it is.</summary>
    sealed class EventWriter : JsonConverter<BattleEvent>
    {
        public override bool CanConvert(Type type) => type == typeof(BattleEvent);
        public override BattleEvent Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, BattleEvent value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, value.GetType(), options);
    }
}
