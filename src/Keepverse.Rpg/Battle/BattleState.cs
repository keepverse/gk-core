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
            Round = Round, Now = Now, Acting = Acting, Spent = Spent, Seed = Seed, Rolled = Rolled, Outcome = Outcome, Arrivals = Arrivals, Marks = Marks, Moved = Moved, Mains = Mains, Quicks = Quicks, Travelled = Travelled, Followed = Followed, Waiting = Waiting, Piles = Piles,
        };
        Array.Copy(Grounds, c.Grounds, Grounds.Length);
        Array.Copy(GroundLeft, c.GroundLeft, GroundLeft.Length);
        c.All.EnsureCapacity(All.Count + Arrivals.Count);
        foreach (var f in All) c.All.Add(f.Copy());
        c.Done.AddRange(Done);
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
    /// <summary>Who has had a turn in this round, each time they had one.</summary>
    internal readonly List<int> Done = new();
    /// <summary>Limited things already done: by whom, what, and whether the round or the activation clears it.</summary>
    internal readonly List<(int Who, string What, bool Round)> Used = new();

    public IReadOnlyList<Fighter> Fighters => All;
    public int Round { get; internal set; }
    /// <summary>The time on the clock, from the first moment of the battle.</summary>
    public int Now { get; internal set; }
    internal int RoundEnds => Round * Content.Tuning.Clock.Round;
    /// <summary>Who has the turn, or -1 while time goes by.</summary>
    internal int Acting = -1;
    /// <summary>Where the chance of this fight comes from, and how often it was asked.</summary>
    internal ulong Seed;
    internal int Rolled;
    /// <summary>What the Mains of this turn have taken.</summary>
    internal int Spent;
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
    public Fighter? Current => Outcome == Outcome.None && Acting >= 0 ? All[Acting] : null;

    public GroundEntry GroundAt(int hex) => Grounds[hex];

    public IEnumerable<Fighter> Living => All.Where(f => f.Alive);

    public Fighter? At(int hex)
    {
        foreach (var f in All)
            if (f.Alive && f.At == hex) return f;
        return null;
    }

    /// <summary>What somebody holds, if they hold anything.</summary>
    public Status? StanceOf(Fighter f) => f.Statuses.FirstOrDefault(s => Content.Statuses[s.Id].Stance is not null);

    public bool Sees(Side side, Fighter f) => f.Side == side || !f.Hidden;

    /// <summary>The fight as one side knows it: whoever hides from it is not in it. Everything that side is told or thinks of starts from
    /// here, so nothing can give away who is hidden.</summary>
    public BattleState SeenBy(Side side)
    {
        if (!All.Any(f => f.Alive && !Sees(side, f))) return this;
        var c = Copy();
        (c.Before, c.Unmoved) = (Before, Unmoved);
        foreach (var f in c.All.Where(f => f.Alive && !Sees(side, f)).ToArray()) f.Veiled = true;
        c.Marks = c.Marks.Where(m => !c.All[m.Owner].Veiled).ToArray();
        return c;
    }

    /// <summary>The same, as whoever acts now knows it.</summary>
    internal BattleState SeenByActing() => Current is { } f ? SeenBy(f.Side) : this;

    public bool Adjacent(Fighter a, Fighter b) => a.Hex.DistanceTo(b.Hex) == 1;

    public IEnumerable<Fighter> Beside(Fighter f) => Living.Where(o => o.Id != f.Id && Adjacent(o, f));

    /// <summary>Who takes a hit meant for this one, and the status that says so.</summary>
    internal (Fighter Who, string? Why) InPlaceOf(Fighter meant) =>
        meant.Statuses.FirstOrDefault(s => Content.Statuses[s.Id].Redirects) is { } given && All[given.By] is { Alive: true } stands && Adjacent(stands, meant) ? (stands, given.Id) : (meant, null);

    /// <summary>When somebody gets to act, if nothing changes. Who is hardly led is late.</summary>
    public int When(Fighter f) => f.Next + Lag(f);
    /// <summary>How far somebody is behind those who are led, all the time and not more with every turn.</summary>
    internal int Lag(Fighter f) => f.Stats.Control < Content.Tuning.Control.Late ? Content.Tuning.Clock.Late : 0;
    /// <summary>Whose turn is next. Of two at once the player's own are first, and then whoever came first.</summary>
    internal Fighter Next() => Living.MinBy(f => (When(f), f.Side, f.Id))!;
    /// <summary>When the next status ends.</summary>
    internal int NextEnd() => Living.SelectMany(f => f.Statuses).Where(s => s.Ends > 0).Select(s => s.Ends).DefaultIfEmpty(int.MaxValue).Min();

    /// <summary>The turns that are coming until then, if everybody takes whole ones and nothing changes: who, when, and how many
    /// of their own come before it.</summary>
    internal IReadOnlyList<(Fighter Who, int At, int After)> Coming(int until)
    {
        var (t, all) = (Content.Tuning.Clock, new List<(Fighter Who, int At, int After)>());
        foreach (var f in Living)
        {
            var whole = Math.Max(1, f.Takes(t.Move + t.Main));
            var (at, n) = (f == Current ? Now + whole : Math.Max(Now, When(f)), 0);
            for (; at <= until; at += whole) all.Add((f, at, n++));
        }
        return all.OrderBy(x => x.At).ThenBy(x => x.Who.Side).ThenBy(x => x.Who.Id).ToArray();
    }

    /// <summary>How often a status that hurts at the end of a round still will.</summary>
    public int Ticks(Status s) => s.Ends == 0 ? 0 : s.Ends / Content.Tuning.Clock.Round - Now / Content.Tuning.Clock.Round;
    /// <summary>So long it lasts yet, in rounds, begun ones whole.</summary>
    internal int RoundsTo(int time) => time <= Now ? 0 : (time - Now + Content.Tuning.Clock.Round - 1) / Content.Tuning.Clock.Round;

    /// <summary>Rounds until a skill can be used again, or bodies that have to fall first.</summary>
    public int CooldownOf(Fighter f, string skill)
    {
        foreach (var c in f.Cooldowns)
            if (c.Skill == skill) return c.Falls > 0 ? c.Falls : RoundsTo(c.Ready);
        return 0;
    }
}
