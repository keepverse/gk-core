using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>A battle set up by hand. The hero stands at (0,0) and acts first; troops are away unless placed.</summary>
sealed class Scene
{
    readonly List<Placed> _foes = new();
    readonly Dictionary<Hex, string> _ground = new();
    readonly List<Arrival> _late = new();
    readonly List<string> _twists = new();
    readonly Build _hero;
    Hex _heroAt = new(0, 0);
    Hex? _troopAt;
    string? _opening;

    public Scene(Build? hero = null) => _hero = hero ?? Small.Hero();

    /// <summary>For pages, which ask what the fight is called.</summary>
    public static readonly Fight Any = new("test", "", 1, 4, Array.Empty<Foe>(), null, Array.Empty<string>(), Array.Empty<GroundAt>(), "");

    public BattleState State { get; private set; } = null!;
    public IReadOnlyList<BattleEvent> Events { get; private set; } = Array.Empty<BattleEvent>();
    public List<BattleCommand> Commands { get; } = new();

    public Scene At(int q, int r) { _heroAt = new(q, r); return this; }
    public Scene Troops(int q, int r) { _troopAt = new(q, r); return this; }
    public Scene Foe(string unit, int q, int r, int bodies = 1) => Foe(Small.Foe(unit, bodies), q, r);
    public Scene Foe(Build build, int q, int r) { _foes.Add(new($"foe-{_foes.Count + 1}", build, new(q, r))); return this; }
    public Scene Ground(string id, params (int Q, int R)[] at) { foreach (var (q, r) in at) _ground[new(q, r)] = "ground." + id; return this; }
    public Scene Twist(string id) { _twists.Add("twist." + id); return this; }
    public Scene Late(int round, string unit, int q, int r) { _late.Add(new(round, "foe-late", Small.Foe(unit), new(q, r))); return this; }

    public Scene Opening(string id) { _opening = "opening." + id; return this; }

    public Scene Start()
    {
        var troop = Small.Troop(_hero);
        var warband = new List<Placed> { new("hero", _hero, _heroAt), new("troops", _troopAt is null ? troop with { Bodies = 0 } : troop, _troopAt ?? _heroAt) };
        var step = Battle.Start(Small.Rules, new BattleSetup(4, warband, _foes, _ground, _twists, _late, _opening));
        (State, Events) = (step.State, step.Events);
        return this;
    }

    public Scene Do(BattleCommand c)
    {
        if (State is null) Start();
        var step = Battle.Apply(State!, c);
        Assert.Null(step.Refusal);
        Commands.Add(c);
        (State, Events) = (step.State, step.Events);
        return this;
    }

    public Scene Use(string skill, int q, int r) => Do(BattleCommand.Use("skill." + skill, new(q, r)));
    public Scene Move(int q, int r) => Do(BattleCommand.Move(new(q, r)));
    public Scene End() => Do(BattleCommand.End);

    public Fighter Hero => State.Fighters[0];
    public Fighter Troop => State.Fighters[1];
    /// <summary>The first foe is 1.</summary>
    public Fighter this[int foe] => State.Fighters[foe + 1];
    public string GroundAt(int q, int r) => State.GroundAt(State.Field.IndexOf(new(q, r))).Name;
    public int Stacks(Fighter f, string status) => f.Statuses.Where(s => s.Id == "status." + status && !s.Immune).Sum(s => s.Stacks);
}
