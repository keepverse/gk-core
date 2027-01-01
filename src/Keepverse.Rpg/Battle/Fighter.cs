namespace Keepverse.Rpg;

public readonly record struct Cooldown(string Skill, int Left, bool Fresh);

/// <summary>One actor on the board: its build, and what the battle has done to it. Readable by all, changed
/// only by the resolver on its own copy.</summary>
public sealed class Fighter
{
    readonly RpgRules _rules;
    readonly IReadOnlyList<string> _twists;
    Stats? _stats;

    internal Fighter(RpgRules rules, int id, Build build, int at, IReadOnlyList<string> twists)
    {
        (_rules, Id, Build, At, _twists) = (rules, id, build, at, twists);
        Hp = Stats.MaxHp;
        StartBodies = Stats.StartBodies;
    }

    Fighter(Fighter f)
    {
        (_rules, _twists, _stats, Id, Build) = (f._rules, f._twists, f._stats, f.Id, f.Build);
        (At, Hp, StartBodies, Statuses, Cooldowns, Begun, Held) = (f.At, f.Hp, f.StartBodies, f.Statuses, f.Cooldowns, f.Begun, f.Held);
    }

    internal Fighter Copy() => new(this);

    public int Id { get; }
    public string Name => Id switch { 0 => "hero", 1 => "troops", _ => "foe-" + (Id - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) };
    public Build Build { get; }
    public Side Side => Build.Side;

    /// <summary>Hex number. A fallen fighter keeps the last one.</summary>
    public int At { get; internal set; }
    public int Hp { get; internal set; }
    public int StartBodies { get; }
    public IReadOnlyList<Status> Statuses { get; private set; } = Array.Empty<Status>();
    public IReadOnlyList<Cooldown> Cooldowns { get; internal set; } = Array.Empty<Cooldown>();

    /// <summary>Its activation this round has started; holding must not start it twice.</summary>
    internal bool Begun { get; set; }
    public bool Held { get; internal set; }

    public Hex Hex => Field.Hexes[At];
    public bool Alive => Hp > 0;
    public int MaxHp => Stats.BodyHp * StartBodies;
    public int Bodies => (Hp + Stats.BodyHp - 1) / Stats.BodyHp;
    public int Ward => Statuses.Where(s => _rules.Content.Statuses[s.Id].Absorbs).Sum(s => (int)s.Amount);

    public Stats Stats => _stats ??= _rules.Stats(new Subject(Build, Statuses, _twists));

    public int CooldownOf(string skill)
    {
        foreach (var c in Cooldowns)
            if (c.Skill == skill) return c.Left;
        return 0;
    }

    internal void SetStatuses(IReadOnlyList<Status> statuses)
    {
        var changed = !statuses.Select(s => (s.Id, s.Stacks)).SequenceEqual(Statuses.Select(s => (s.Id, s.Stacks)));
        Statuses = statuses;
        if (changed) _stats = null;
    }
}
