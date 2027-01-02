using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>What lies on both sides of the scale.</summary>
/// <param name="Goods">Given.</param>
/// <param name="Items">Spare gear given.</param>
/// <param name="Buys">Gear taken from the cart.</param>
/// <param name="Bodies">People taken along, by species.</param>
public sealed record Deal(Pack Goods, IReadOnlyList<string> Items, IReadOnlyList<string> Buys, Pack Bodies);

/// <summary>Who comes to barter, what they want, and what a thing is worth to them. Every worth is in thousandths.</summary>
internal sealed class Peddlers
{
    readonly BandPart _part;
    readonly RpgRules _rules;
    readonly Func<RunState, StackChange, RunState> _tell;

    public Peddlers(BandPart part, GameTable table) => (_part, _rules, _tell) = (part, table.Rules, table.Tell);

    PeddlerTuning T => _part.Tuning.Peddler;
    RpgContent C => _rules.Content;
    const int Whole = 1000;

    /// <summary>Somebody stands in camp with a cart.</summary>
    public bool Here(BandState state) => state.Fights >= T.Every;

    public BandState Tidied(RunState run, BandState state)
    {
        var next = state.Peddler ?? Coming(run, 1, null);
        if (Here(state) && next.Gear is null) next = Stocked(run, next);
        return ReferenceEquals(next, state.Peddler) ? state : state with { Peddler = next };
    }

    /// <summary>Whoever was here goes, and it is known who comes next.</summary>
    public BandState Left(RunState run, BandState state) => Here(state) && state.Peddler is { } gone ? state with { Fights = 0, Peddler = Coming(run, gone.Number + 1, gone.Name) } : state;

    Peddler Coming(RunState run, int number, string? before)
    {
        var draw = RandomStream.Of(run.Seed, FormattableString.Invariant($"peddler/{number}"));
        var name = draw.Pick(T.Names.Where(n => n != before).ToArray());
        var goods = draw.Pick(C.Goods.All, T.Kinds * 2).Select(g => g.Id).ToArray();
        return new(number, name, goods.Take(T.Kinds).ToArray(), goods.Skip(T.Kinds).ToArray(), draw.Between(T.Step), Packs.Empty);
    }

    /// <summary>The cart is packed for whom they meet: gear of the hero's level, and nothing that would give them nothing.</summary>
    Peddler Stocked(RunState run, Peddler p)
    {
        var (draw, level, prizes, slots) = (RandomStream.Of(run.Seed, FormattableString.Invariant($"peddler/{p.Number}/cart")), run.Level(C), new DropMaker(_rules, run), Enum.GetValues<GearSlot>());
        var gear = Enumerable.Range(0, T.Gear).Select(n => prizes.Make(new[] { slots[n % slots.Length] }, level, prizes.Roll(level, draw) == Rarity.Plain ? Rarity.Plain : Rarity.Wrought, _ => FormattableString.Invariant($"p{p.Number}-{n + 1}"), draw)).ToArray();
        var people = draw.Pick(C.Species.All.Where(s => s.Foe is { Champion: false } f && f.From <= level).ToArray(), T.Peoples).Select(s => new Hire(s.Id, draw.Between(T.Bodies))).ToArray();
        return p with { Gear = gear, People = people };
    }

    // ---- worth

    public int WorthOf(Item i) => At(i.Level, _part.Tuning.GearWorth[i.Rarity]);
    int At(int level, decimal worth) => (int)(worth * (100 + _part.Tuning.PerLevel * (level - 1)) / 100);

    public int Want(Peddler p, string good) => p.Craves.Contains(good) ? T.Craved : p.Enough.Contains(good) ? T.Enough : 100;

    /// <summary>What they give for the next unit of a good when they have had so many.</summary>
    public long Next(Peddler p, string good, int had)
    {
        long share = Whole;
        for (var step = had / p.Step; step > 0 && share > T.Least * Whole / 100; step--) share = Math.Max(T.Least * Whole / 100, share * T.Tires / 100);
        return C.Goods[good].Worth * (long)Want(p, good) * share / 100;
    }

    public long Worth(Peddler p, string good, int n) => Enumerable.Range(p.Given.GetValueOrDefault(good), n).Sum(had => Next(p, good, had));
    public long Worth(Item i) => (long)WorthOf(i) * Whole;
    public long Asks(Item i) => Asks(WorthOf(i));
    /// <summary>For one body, which is of the hero's level like all who march.</summary>
    public long Asks(RunState run, string species) => Asks(At(run.Level(C), C.Species[species].Cost * _part.Tuning.BodyWorth));
    long Asks(int worth) => (long)worth * Whole * T.Asks / 100;

    public long Gives(RunState run, Peddler p, Deal d) => d.Goods.Sum(g => Worth(p, g.Key, g.Value)) + d.Items.Sum(id => Worth(run.Bag.First(i => i.Id == id)));
    public long Asks(RunState run, Peddler p, Deal d) => d.Buys.Sum(id => Asks(p.Gear!.First(i => i.Id == id))) + d.Bodies.Sum(b => b.Value * Asks(run, b.Key));

    /// <summary>The least to add from what is carried, or to take back, for the scale to stand level. Goods go before gear, for
    /// gear is not so easily had again. None when it is level as it is, or cannot be.</summary>
    public (Pack Add, Pack Back)? Even(RunState run, Peddler p, Deal d)
    {
        var missing = Asks(run, p, d) - Gives(run, p, d);
        // What the next unit onto the scale is worth, or what the last one on it was.
        long Put(string good, int on) => Next(p, good, p.Given.GetValueOrDefault(good) + on);
        var (on, items) = (d.Goods.ToDictionary(g => g.Key, g => g.Value), d.Items.ToList());
        if (missing <= 0)
        {
            while (true)
            {
                var goods = on.Where(g => g.Value > 0).Select(g => (Id: g.Key, Worth: Put(g.Key, g.Value - 1)));
                var back = goods.Concat(items.Select(id => (Id: id, Worth: Worth(run.Bag.First(i => i.Id == id))))).Where(x => x.Worth <= -missing).OrderByDescending(x => x.Worth).ThenBy(x => x.Id, StringComparer.Ordinal).FirstOrDefault();
                if (back.Id is null) break;
                missing += back.Worth;
                if (!items.Remove(back.Id)) on[back.Id]--;
            }
            var less = d.Goods.Plus(Packs.Of(d.Items.Select(id => (id, 1)))).Minus(Packs.Of(on.Select(g => (g.Key, g.Value)).Concat(items.Select(id => (id, 1)))));
            return less.Count == 0 ? null : (Packs.Empty, less);
        }
        var added = new List<(string Id, long Worth)>();
        foreach (var gear in new[] { false, true })
            while (missing > 0)
            {
                var open = gear ? run.Bag.Where(i => !items.Contains(i.Id)).Select(i => (i.Id, Worth: Worth(i)))
                    : run.Goods.Where(g => g.Value > on.GetValueOrDefault(g.Key)).Select(g => (Id: g.Key, Worth: Put(g.Key, on.GetValueOrDefault(g.Key))));
                // The dearest that is not too much; when all are, the cheapest.
                var all = open.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
                if (all.Length == 0) break;
                var one = all.Any(x => x.Worth <= missing) ? all.Where(x => x.Worth <= missing).MaxBy(x => x.Worth) : all.MinBy(x => x.Worth);
                missing -= one.Worth;
                added.Add(one);
                if (gear) items.Add(one.Id); else on[one.Id] = on.GetValueOrDefault(one.Id) + 1;
            }
        if (missing > 0) return null;
        // The last piece may have made an earlier one needless. Of one good only the last unit can go, for that one is worth least.
        for (var i = added.Count - 1; i >= 0; i--)
            if (added[i].Worth <= -missing && added.FindLastIndex(x => x.Id == added[i].Id) == i)
            {
                missing += added[i].Worth;
                added.RemoveAt(i);
            }
        return (Packs.Of(added.Select(x => (x.Id, 1))), Packs.Empty);
    }

    // ---- a barter

    /// <summary>Why there is no such barter, whatever the scale says.</summary>
    public string? Refuse(RunState run, BandState state, Deal d)
    {
        if (run.Battle is not null) return "Finish the battle first.";
        if (!Here(state) || state.Peddler is not { Gear: { } gear, People: { } people } p) return state.Peddler is { } next ? FormattableString.Invariant($"Nobody is here to barter with. {next.Name} comes after {T.Every - state.Fights} more {(T.Every - state.Fights == 1 ? "fight" : "fights")}.") : "Nobody is here to barter with.";
        if (run.Out is not null) return $"{p.Name} waits in the camp. Go back there first.";
        foreach (var (good, n) in d.Goods)
            if (run.Goods.GetValueOrDefault(good) is var have && n > have) return C.Goods.Find(good) is { } g ? FormattableString.Invariant($"You carry {have} {g.Name}, not {n}.") : "There is no such good.";
        if (d.Items.Distinct().Count() < d.Items.Count || d.Items.Any(id => run.Bag.All(i => i.Id != id))) return "That is not among your spare gear.";
        if (d.Buys.Distinct().Count() < d.Buys.Count || d.Buys.Any(id => gear.All(i => i.Id != id))) return $"{p.Name} has no such thing.";
        foreach (var (species, n) in d.Bodies)
            if (people.Where(h => h.Species == species).Sum(h => h.Bodies) is var come && n > come) return come == 0 ? "Nobody of that kind is here." : FormattableString.Invariant($"Only {come} {C.Species[species].Name} would come.");
        if (d.Buys.Count + d.Bodies.Count == 0) return "You take nothing for it.";
        var marching = run.Stacks.Where(s => s.Legion is null).ToArray();
        return marching.Length + d.Bodies.Keys.Count(k => marching.All(s => s.Species != k)) > C.Tuning.Starts.Stacks.Count ? "There is no place for another stack in the line." : null;
    }

    public RunStep Barter(RunState run, Deal d)
    {
        var state = BandState.Of(run) ?? BandState.New;
        if (Refuse(run, state, d) is { } why) return Burdens.No(run, why);
        var (p, asks, gives) = (state.Peddler!, Asks(run, state.Peddler!, d), Gives(run, state.Peddler!, d));
        return gives < asks ? Burdens.No(run, FormattableString.Invariant($"{p.Name} asks for {Told(asks, up: true)}, and what you give is worth {Told(gives)}.")) : Burdens.Done(Bartered(run, state, d));
    }

    /// <summary>In whole numbers and tenths, never told too well for the player.</summary>
    public static decimal Told(long worth, bool up = false) => (up ? Math.Ceiling(worth / 100m) : Math.Floor(worth / 100m)) / 10;

    /// <summary>The run after it, without asking whether the scale is level. What is given too much is gone.</summary>
    public RunState Bartered(RunState run, BandState state, Deal d)
    {
        var p = state.Peddler!;
        (run, _) = Burdens.Give(run, d.Goods.Plus(Packs.Of(d.Items.Select(id => (id, 1)))));
        run = Burdens.Take(run, Packs.Empty, p.Gear!.Where(i => d.Buys.Contains(i.Id)));
        run = (state with { Peddler = p with { Given = p.Given.Plus(d.Goods), Gear = p.Gear!.Where(i => !d.Buys.Contains(i.Id)).ToArray(),
            People = p.People!.Select(h => h with { Bodies = h.Bodies - d.Bodies.GetValueOrDefault(h.Species) }).Where(h => h.Bodies > 0).ToArray() } }).In(run);
        return d.Bodies.Aggregate(run, (at, b) => Hired(at, b.Key, b.Value));
    }

    /// <summary>They fall in with their own kind, or stand as a stack of their own.</summary>
    RunState Hired(RunState run, string species, int bodies)
    {
        if (run.Stacks.FirstOrDefault(s => s.Legion is null && s.Species == species) is { } kin)
            return _tell(run with { Stacks = run.Stacks.Select(s => s == kin ? s with { Bodies = s.Bodies + bodies } : s).ToArray() }, new(StackChange.Came, kin.Id, null, bodies, kin.Bodies + bodies));
        run = run.WithStack(species, bodies);
        return _tell(run, new(StackChange.Came, run.Stacks[^1].Id, null, bodies, bodies));
    }
}
