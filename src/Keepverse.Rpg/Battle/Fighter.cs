using System.Collections.Concurrent;

namespace Keepverse.Rpg;

/// <param name="Ready">The time when it can be used again.</param>
/// <param name="Falls">Or: how many bodies have to fall first.</param>
public readonly record struct Cooldown(string Skill, int Ready, int Falls);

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
        // Who comes with nothing said about it comes full.
        _fills = build.Known.Of<Fills>(PoolPart.Name) ?? new Fills(new SortedDictionary<string, Fill>(rules.Content.Pools.All.ToDictionary(p => p.Id, p => Stats.Most(p) is var most ? new Fill(most, most) : null!), StringComparer.Ordinal));
        StartBodies = Stats.StartBodies;
    }

    Fighter(Fighter f)
    {
        (_rules, _field, _twists, _resolved, _stats, Id, Name, Build) = (f._rules, f._field, f._twists, f._resolved, f._stats, f.Id, f.Name, f.Build);
        (At, Hp, Left, Down, StartBodies, Statuses, Cooldowns, Begun, Held, Acted, Work, Since, Tug, _owed, _fills, _guards, Suffered, GotUp, Veiled) = (f.At, f.Hp, f.Left, f.Down, f.StartBodies, f.Statuses, f.Cooldowns, f.Begun, f.Held, f.Acted, f.Work, f.Since, f.Tug, f._owed, f._fills, f._guards, f.Suffered, f.GotUp, f.Veiled);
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

    /// <summary>Its turn has started; holding must not start it twice.</summary>
    internal bool Begun { get; set; }
    public bool Held { get; internal set; }
    /// <summary>It has had a turn in this battle.</summary>
    internal bool Acted { get; set; }

    /// <summary>What is left to do before its next turn, as it was at <see cref="Since"/>. The faster it is, the sooner that is done.</summary>
    internal decimal Work { get; private set; }
    /// <summary>From when on it works towards its next turn. That may still lie ahead, for one that is frozen.</summary>
    internal int Since { get; private set; }

    /// <summary>How much it gets done while one unit of time goes by.</summary>
    decimal Pace => _rules.Content.Tuning.Clock is var t ? Math.Max(t.Slowest, Stats.Pace) / t.Speed : 1;
    /// <summary>How long so much takes it.</summary>
    internal int Takes(decimal work) => (int)Math.Ceiling(work / Pace);
    /// <summary>When it has its next turn, if nothing changes.</summary>
    internal int Next => Since + Takes(Work);
    internal void Plan(decimal work, int since) => (Work, Since) = (work, since);
    /// <summary>Nothing gets done until then.</summary>
    internal void Halt(int now, int until)
    {
        Settle(now);
        Since = Math.Max(Since, until);
    }

    /// <summary>What was done until now was done at the speed it had; from here on another may hold.</summary>
    void Settle(int now)
    {
        if (now <= Since) return;
        (Work, Since) = (Math.Max(0, Work - (now - Since) * Pace), now);
    }

    /// <summary>Each turn adds what its control lacks; when it reaches a full turn, that turn is its own. No dice, so the
    /// player sees it coming.</summary>
    public decimal Tug { get; internal set; }
    /// <summary>It will do as it likes in its next turn.</summary>
    public bool Astray => StrayAfter(0);
    /// <summary>The same, so many turns later, if nothing changes.</summary>
    public bool StrayAfter(int turns) => Stats.Slack is var slack and > 0 && (Tug + slack * turns) % 100 + slack >= 100;

    /// <summary>Health it lost since somebody of its side last acted.</summary>
    internal int Suffered { get; set; }
    IReadOnlyList<(string Rule, int Used, int Ready)> _guards = Array.Empty<(string, int, int)>();
    /// <summary>How often others stepped in for it in this fight, and from when on they may again.</summary>
    internal (int Used, int Ready) Guarded(string rule) => _guards.Where(g => g.Rule == rule).Select(g => (g.Used, g.Ready)).FirstOrDefault();
    internal void Guard(string rule, int used, int ready) => _guards = _guards.Where(g => g.Rule != rule).Append((rule, used, ready)).ToArray();

    /// <summary>What chance owes it, for each thing that failed or fills.</summary>
    IReadOnlyList<Owed> _owed = Array.Empty<Owed>();
    internal decimal Owes(string what)
    {
        foreach (var o in _owed)
            if (o.What == what) return o.Much;
        return 0;
    }
    internal void Owe(string what, decimal much) => _owed = _owed.Where(o => o.What != what).Append(new Owed(what, much)).ToArray();

    public Hex Hex => _field.Hexes[At];
    /// <summary>Dead to the last body.</summary>
    public bool Fell => Hp <= 0;
    /// <summary>It has fallen in this fight and was helped up. That happens once.</summary>
    internal bool GotUp { get; set; }
    /// <summary>It went over the rim alive.</summary>
    public bool Left { get; internal set; }
    /// <summary>It bears something that it could put down.</summary>
    public bool Carries => Stats.Share("pack") > 0;
    /// <summary>What it bore lies somewhere now and weighs on it no longer.</summary>
    public bool Down { get; private set; }
    internal void Unload(int now)
    {
        Settle(now);
        (Down, _stats) = (true, null);
    }
    /// <summary>It goes over everything. What holds it to the ground is stronger than its wings.</summary>
    public bool Flies => Stats.Is("Flying") && !Stats.Is("Grounded");
    /// <summary>The other side does not know that it is there.</summary>
    public bool Hidden => Stats.Is("Hidden");
    /// <summary>In what one side sees of a fight: it is out of this picture.</summary>
    internal bool Veiled { get; set; }
    /// <summary>It is there, seen or not: a fight is not over while it is.</summary>
    internal bool Stands => !Fell && !Left;
    /// <summary>It stands on the field.</summary>
    public bool Alive => Stands && !Veiled;
    public int MaxHp => Stats.BodyHp * StartBodies;
    public int Bodies => (Hp + Stats.BodyHp - 1) / Stats.BodyHp;

    /// <summary>Its bodies that can get at what stands of the other. A throw still lands when whoever threw has fallen since, so it
    /// is never none.</summary>
    public int Reaching(Fighter other) => (int)Math.Max(1, Math.Min(Bodies, (long)other.Stats.Crowd * other.Bodies));

    /// <summary>How many times one body's blow it lands on the other: by how many of its own reach it, and how many of the
    /// other each of them strikes at once.</summary>
    public decimal Blows(Fighter other) => Reaching(other) is var reach && Stats.Sweep > 1 ? reach * Math.Clamp((decimal)other.Bodies / reach, 1, Stats.Sweep) : reach;
    /// <summary>What can be healed: whoever stands in front may be hurt, the others are whole or dead.</summary>
    public int Wound => Bodies * Stats.BodyHp - Hp;
    public int Ward => Statuses.Where(s => _rules.Content.Statuses[s.Id].Absorbs).Sum(s => (int)s.Amount);

    Fills? _fills;
    /// <summary>What one of its bodies has left of each pool but its health.</summary>
    public Fills Fills => _fills!;
    /// <summary>The statuses it has for having little of something.</summary>
    string Lacking(Fills? fills) => fills is null ? "" : string.Concat(_rules.Content.Pools.All.Select(p => fills.By.TryGetValue(p.Id, out var f) && p.StatusAt(f.Left, f.Most) is { } s ? s + " " : ""));
    internal void SetFills(Fills fills, int now)
    {
        var changed = Lacking(fills) != Lacking(_fills);
        if (changed) Settle(now);
        _fills = fills;
        if (changed) _stats = null;
    }

    public Stats Stats => _stats ??= _resolved.GetOrAdd((Down ? "down " : "") + Lacking(_fills) + string.Join(" ", Giving(Statuses)), _ => _rules.Stats(new Subject(Build, Statuses, _twists) { Down = Down, Left = _fills }));

    /// <summary>The statuses that change what the fighter is, not only what happens to it.</summary>
    IEnumerable<(string, int)> Giving(IReadOnlyList<Status> statuses) => statuses.Where(s => s.Stacks > 0 && _rules.Content.Statuses[s.Id].Gifts.Count > 0).Select(s => (s.Id, s.Stacks));

    internal void SetStatuses(IReadOnlyList<Status> statuses, int now)
    {
        var changed = !Giving(statuses).SequenceEqual(Giving(Statuses));
        if (changed) Settle(now);
        Statuses = statuses;
        if (changed) _stats = null;
    }
}
