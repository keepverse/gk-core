using System.Collections.Concurrent;

namespace Keepverse.Rpg;

public readonly record struct Cooldown(string Skill, int Left, bool Fresh);

/// <summary>One actor on the board: its build, and what the battle has done to it. Readable by all, changed
/// only by the resolver on its own copy.</summary>
public sealed class Fighter
{
    readonly RpgRules _rules;
    readonly Grid _field;
    readonly IReadOnlyList<string> _twists;
    // Trials by enemy minds meet the same few sets of statuses again and again, so copies share what was resolved.
    readonly ConcurrentDictionary<string, Stats> _resolved;
    Stats? _stats;

    internal Fighter(RpgRules rules, Grid field, int id, string name, Build build, int at, IReadOnlyList<string> twists)
    {
        (_rules, _field, Id, Name, Build, At, _twists) = (rules, field, id, name, build, at, twists);
        _resolved = new();
        Hp = Stats.MaxHp;
        StartBodies = Stats.StartBodies;
    }

    Fighter(Fighter f)
    {
        (_rules, _field, _twists, _resolved, _stats, Id, Name, Build) = (f._rules, f._field, f._twists, f._resolved, f._stats, f.Id, f.Name, f.Build);
        (At, Hp, Left, Down, StartBodies, Statuses, Cooldowns, Begun, Held, Tug) = (f.At, f.Hp, f.Left, f.Down, f.StartBodies, f.Statuses, f.Cooldowns, f.Begun, f.Held, f.Tug);
    }

    internal Fighter Copy() => new(this);

    public int Id { get; }
    public string Name { get; }
    public Build Build { get; }
    public Side Side => Build.Side;

    /// <summary>It started as one body: nobody beside it shares a blow.</summary>
    public bool Lone => StartBodies == 1;

    /// <summary>The gifts for troops of <paramref name="other"/> reach it.</summary>
    public bool IsManagedBy(Fighter other) => ReferenceEquals(Build.Manager, other.Build);

    /// <summary>Hex number. A fallen fighter keeps the last one.</summary>
    public int At { get; internal set; }
    public int Hp { get; internal set; }
    public int StartBodies { get; }
    public IReadOnlyList<Status> Statuses { get; private set; } = Array.Empty<Status>();
    public IReadOnlyList<Cooldown> Cooldowns { get; internal set; } = Array.Empty<Cooldown>();

    /// <summary>Its activation this round has started; holding must not start it twice.</summary>
    internal bool Begun { get; set; }
    public bool Held { get; internal set; }

    /// <summary>Each turn adds what its control lacks; when it reaches a full turn, that turn is its own. No dice, so the
    /// player sees it coming.</summary>
    public decimal Tug { get; internal set; }
    /// <summary>It will do as it likes in its next turn.</summary>
    public bool Astray => StrayAfter(0);
    /// <summary>The same, so many turns later, if nothing changes.</summary>
    public bool StrayAfter(int turns) => Stats.Slack is var slack and > 0 && (Tug + slack * turns) % 100 + slack >= 100;

    public Hex Hex => _field.Hexes[At];
    /// <summary>Dead to the last body.</summary>
    public bool Fell => Hp <= 0;
    /// <summary>It went over the rim alive.</summary>
    public bool Left { get; internal set; }
    /// <summary>It bears something that it could put down.</summary>
    public bool Carries => Stats.Share("pack") > 0;
    /// <summary>What it bore lies somewhere now and weighs on it no longer.</summary>
    public bool Down { get; private set; }
    internal void Unload() => (Down, _stats) = (true, null);
    /// <summary>It goes over everything. What holds it to the ground is stronger than its wings.</summary>
    public bool Flies => Stats.Is("Flying") && !Stats.Is("Grounded");
    /// <summary>It stands on the field.</summary>
    public bool Alive => !Fell && !Left;
    public int MaxHp => Stats.BodyHp * StartBodies;
    public int Bodies => (Hp + Stats.BodyHp - 1) / Stats.BodyHp;

    /// <summary>Its bodies that can get at what stands of the other. A throw still lands when whoever threw has fallen since, so it
    /// is never none.</summary>
    public int Reaching(Fighter other) => (int)Math.Max(1, Math.Min(Bodies, (long)other.Stats.Crowd * other.Bodies));

    /// <summary>How many times one body's blow it lands on the other: by how many of its own reach it, and how many of the
    /// other each of them strikes at once.</summary>
    public decimal Blows(Fighter other) => Reaching(other) is var reach && Stats.Sweep > 1 ? Stats.Headcount(reach) * Math.Clamp((decimal)other.Bodies / reach, 1, Stats.Sweep) : Stats.Headcount(reach);
    /// <summary>What can be healed: whoever stands in front may be hurt, the others are whole or dead.</summary>
    public int Wound => Bodies * Stats.BodyHp - Hp;
    internal decimal LeastShare => _rules.Content.Tuning.LeastShare;
    public int Ward => Statuses.Where(s => _rules.Content.Statuses[s.Id].Absorbs).Sum(s => (int)s.Amount);

    public Stats Stats => _stats ??= _resolved.GetOrAdd((Down ? "down " : "") + string.Join(" ", Giving(Statuses)), _ => _rules.Stats(new Subject(Build, Statuses, _twists) { Down = Down }));

    /// <summary>The statuses that change what the fighter is, not only what happens to it.</summary>
    IEnumerable<(string, int)> Giving(IReadOnlyList<Status> statuses) => statuses.Where(s => s.Stacks > 0 && _rules.Content.Statuses[s.Id].Gifts.Count > 0).Select(s => (s.Id, s.Stacks));

    public int CooldownOf(string skill)
    {
        foreach (var c in Cooldowns)
            if (c.Skill == skill) return c.Left;
        return 0;
    }

    internal void SetStatuses(IReadOnlyList<Status> statuses)
    {
        var changed = !Giving(statuses).SequenceEqual(Giving(Statuses));
        Statuses = statuses;
        if (changed) _stats = null;
    }
}
