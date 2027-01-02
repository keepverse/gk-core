namespace Keepverse.Rpg;

public enum Outcome { None, Won, Lost }

/// <summary>Hexes that will be hit when their owner acts again.</summary>
/// <param name="From">Where its owner stood when it prepared this blow; -1 for a mark that needs no preparing.</param>
public sealed record Mark(int Owner, string Skill, IReadOnlyList<int> Hexes, int From = -1);

/// <summary>A battle at one moment. Callers treat it as a value: every command gives a new one.</summary>
public sealed class BattleState
{
    internal BattleState(RpgRules rules, int radius, IReadOnlyList<string> twists, OpeningEntry? opening = null) : this(rules, radius, Grid.Hexagon(radius), twists, opening) =>
        Array.Fill(Grounds, rules.Content.PlainGround);

    BattleState(RpgRules rules, int radius, Grid field, IReadOnlyList<string> twists, OpeningEntry? opening)
    {
        (Rules, Radius, Field, Twists, Opening) = (rules, radius, field, twists, opening);
        (Grounds, GroundLeft) = (new GroundEntry[Field.Count], new int[Field.Count]);
    }

    internal BattleState Copy()
    {
        var c = new BattleState(Rules, Radius, Field, Twists, Opening)
        {
            Round = Round, Turn = Turn, Outcome = Outcome, Arrivals = Arrivals, Marks = Marks, Moved = Moved, Mains = Mains, Quicks = Quicks, Travelled = Travelled, Followed = Followed, Waiting = Waiting, Piles = Piles,
        };
        Array.Copy(Grounds, c.Grounds, Grounds.Length);
        Array.Copy(GroundLeft, c.GroundLeft, GroundLeft.Length);
        c.All.EnsureCapacity(All.Count + Arrivals.Count);
        foreach (var f in All) c.All.Add(f.Copy());
        c.Strip.AddRange(Strip);
        c.Used.AddRange(Used);
        return c;
    }

    /// <summary>The field before anyone acted, and what happened until the player's first choice. Only the first state
    /// has it: a copy, and so every state after a command, does not.</summary>
    internal (BattleState From, IReadOnlyList<BattleEvent> Events)? Before { get; set; }

    /// <summary>The state before the move that led here, while that move can be taken back. A copy does not have it, so
    /// whatever is done next settles the move.</summary>
    internal BattleState? Unmoved { get; set; }

    public RpgRules Rules { get; }
    public RpgContent Content => Rules.Content;
    /// <summary>The field is a hexagon this far from its centre to its rim.</summary>
    public int Radius { get; }
    public Grid Field { get; }
    public IReadOnlyList<string> Twists { get; }
    public OpeningEntry? Opening { get; }

    /// <summary>The enemy still holds its ground.</summary>
    public bool Waiting { get; internal set; }

    /// <summary>The enemy waits for its opening; the player's own never do.</summary>
    internal bool Waits(Fighter f) => Waiting && f.Side == Side.Enemy;

    internal readonly List<Fighter> All = new();
    internal readonly GroundEntry[] Grounds;
    /// <summary>Round ends until a ground goes out; 0 means it never does.</summary>
    internal readonly int[] GroundLeft;
    internal readonly List<int> Strip = new();
    /// <summary>Limited things already done: by whom, what, and whether the round or the activation clears it.</summary>
    internal readonly List<(int Who, string What, bool Round)> Used = new();

    public IReadOnlyList<Fighter> Fighters => All;
    public int Round { get; internal set; }
    /// <summary>This round's order, by fighter id.</summary>
    public IReadOnlyList<int> Order => Strip;
    public int Turn { get; internal set; }
    public Outcome Outcome { get; internal set; }
    public IReadOnlyList<Arrival> Arrivals { get; internal set; } = Array.Empty<Arrival>();
    public IReadOnlyList<Mark> Marks { get; internal set; } = Array.Empty<Mark>();

    /// <summary>Packs that somebody put down or left, in that order, wherever they are now.</summary>
    public IReadOnlyList<Pile> Piles { get; internal set; } = Array.Empty<Pile>();
    /// <summary>What this one has of others.</summary>
    public IEnumerable<Pile> BorneBy(Fighter f) => Piles.Where(p => p.By == f.Id);
    /// <summary>It lies there, was the other side's, and is something for its kind. The player's people take nothing up in a fight.</summary>
    internal bool Wants(Fighter f, Pile p) => p.By is null && f.Side == Side.Enemy && All[p.Owner].Side != f.Side && Content.Species[f.Build.Species].Mind.Packs > 0;

    internal bool Moved;
    internal int Mains;
    internal int Quicks;
    internal int Travelled;
    /// <summary>A Main has been used in this activation.</summary>
    internal bool Followed;

    /// <summary>Who acts now, while the battle runs.</summary>
    public Fighter? Current => Outcome == Outcome.None && Turn < Strip.Count ? All[Strip[Turn]] : null;

    public GroundEntry GroundAt(int hex) => Grounds[hex];

    public IEnumerable<Fighter> Living => All.Where(f => f.Alive);

    public Fighter? At(int hex)
    {
        foreach (var f in All)
            if (f.Alive && f.At == hex) return f;
        return null;
    }

    public bool Adjacent(Fighter a, Fighter b) => a.Hex.DistanceTo(b.Hex) == 1;

    public IEnumerable<Fighter> Beside(Fighter f) => Living.Where(o => o.Id != f.Id && Adjacent(o, f));

    /// <summary>Who takes a hit meant for this one, and the status that says so.</summary>
    internal (Fighter Who, string? Why) InPlaceOf(Fighter meant) =>
        meant.Statuses.FirstOrDefault(s => Content.Statuses[s.Id].Redirects) is { } given && All[given.By] is { Alive: true } stands && Adjacent(stands, meant) ? (stands, given.Id) : (meant, null);

    /// <summary>The order a round starting now would have.</summary>
    public IReadOnlyList<int> NextOrder() => Living.OrderBy(f => f.Stats.Control < Content.Tuning.Control.Late).ThenByDescending(f => f.Stats.Speed).ThenBy(f => f.Side).ThenBy(f => f.Id).Select(f => f.Id).ToArray();
}
