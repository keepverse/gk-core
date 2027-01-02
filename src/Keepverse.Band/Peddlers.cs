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
    readonly Func<RunState, string, int, RunStep> _welcome;

    public Peddlers(BandPart part, GameTable table) => (_part, _rules, _welcome) = (part, table.Rules, table.Welcome);

    PeddlerTuning T => _part.Tuning.Peddler;
    RpgContent C => _rules.Content;
    public const int Whole = 1000;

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
        var (draw, level, prizes, slots) = (RandomStream.Of(run.Seed, FormattableString.Invariant($"peddler/{p.Number}/cart")), run.Hero.Level(C), new DropMaker(_rules, run), Enum.GetValues<GearSlot>());
        var gear = Enumerable.Range(0, T.Gear).Select(n => prizes.Make(new[] { slots[n % slots.Length] }, level, prizes.Roll(level, draw) == Rarity.Plain ? Rarity.Plain : Rarity.Wrought, _ => FormattableString.Invariant($"p{p.Number}-{n + 1}"), draw)).ToArray();
        var people = draw.Pick(C.Species.All.Where(s => s.Foe is { Champion: false } f && f.From <= level && s.Tier < T.BelowTier).ToArray(), T.Peoples).Select(s => new Hire(s.Id, draw.Between(T.Bodies))).ToArray();
        return p with { Gear = gear, People = people };
    }

    // ---- worth

    public int WorthOf(Item i) => _part.Tuning is var t ? t.GearWorth[i.Rarity] * (100 + t.GearPerLevel * (i.Level - 1)) / 100 : 0;
    public static int WorthOf(BandTuning t, SpeciesEntry s) => (int)(s.Cost * t.BodyWorth);

    public int Want(Peddler p, string good) => p.Craves.Contains(good) ? T.Craved : p.Enough.Contains(good) ? T.Enough : 100;

    /// <summary>What they give for the next unit of a good when they have had so many.</summary>
    public long Next(Peddler p, string good, int had)
    {
        long share = Whole;
        for (var step = had / p.Step; step > 0 && share > T.Least * Whole / 100; step--) share = Math.Max(T.Least * Whole / 100, share * T.Tires / 100);
        return C.Goods[good].Worth * (long)Want(p, good) * share / 100;
    }

    /// <param name="after">So many others of it that they take first.</param>
    public long Worth(Peddler p, string good, int n, int after = 0) => Enumerable.Range(p.Given.GetValueOrDefault(good) + after, n).Sum(had => Next(p, good, had));
    /// <summary>What they give for a spare piece, which is only a part of what it is worth.</summary>
    public long Worth(Item i) => (long)WorthOf(i) * Whole * T.Takes / 100;
    /// <summary>What it is worth to keep it.</summary>
    public long Keep(Item i, BandState state) => state.Fresh?.Contains(i.Id) == true ? (long)WorthOf(i) * Whole : Worth(i);
    /// <summary>The same of a good: what it fetches elsewhere, and more when whoever comes next craves it.</summary>
    long Keep(string good, Peddler next) => C.Goods[good].Worth * (long)Math.Max(100, Want(next, good)) * Whole / 100;
    public long Asks(Item i) => Asks(WorthOf(i));
    /// <summary>For one body. Whoever is new knows nothing yet, so the hero's level makes none of them dearer.</summary>
    public long Asks(string species) => Asks(WorthOf(_part.Tuning, C.Species[species]));
    long Asks(int worth) => (long)worth * Whole * T.Asks / 100;

    public long Gives(RunState run, Peddler p, Deal d) => d.Goods.Sum(g => Worth(p, g.Key, g.Value)) + d.Items.Sum(id => Worth(run.Bag.First(i => i.Id == id)));
    public long Asks(Peddler p, Deal d) => d.Buys.Sum(id => Asks(p.Gear!.First(i => i.Id == id))) + d.Bodies.Sum(b => b.Value * Asks(b.Key));

    /// <summary>One unit of a good, or one piece of gear, that may go onto the scale or come off it.</summary>
    /// <param name="Worth">What they give for it here, and <paramref name="Keep"/> what it is worth to keep it.</param>
    /// <param name="Waste">They have enough of what the next one craves: it goes only when nothing else will do.</param>
    sealed record Bit(string Id, long Worth, long Keep, bool Waste, bool Gear)
    {
        /// <summary>How much is lost by giving it, for what it weighs here.</summary>
        public decimal Loss => (decimal)Keep / Math.Max(1, Worth);
    }

    /// <summary>What to add from what is carried for the scale to stand level, so that the least is lost by it; or the most that can be taken
    /// back, what loses most first. None when it is level as it is, or cannot be.</summary>
    /// <param name="next">Who comes after the one who is here.</param>
    public (Pack Add, Pack Back)? Even(RunState run, BandState state, Peddler next, Deal d)
    {
        var p = state.Peddler!;
        var (missing, on, items) = (Asks(p, d) - Gives(run, p, d), d.Goods.ToDictionary(g => g.Key, g => g.Value), d.Items.ToHashSet());
        Bit Unit(string good, int at) => new(good, Next(p, good, p.Given.GetValueOrDefault(good) + at), Keep(good, next), Want(p, good) < 100 && Want(next, good) > 100, false);
        Bit Piece(Item i) => new(i.Id, Worth(i), Keep(i, state), false, true);
        void Put(Bit b, int way) { if (!b.Gear) on[b.Id] = on.GetValueOrDefault(b.Id) + way; else if (way > 0) items.Add(b.Id); else items.Remove(b.Id); }

        if (missing <= 0)
        {
            var back = new List<Bit>();
            while (on.Where(g => g.Value > 0).Select(g => Unit(g.Key, g.Value - 1)).Concat(run.Bag.Where(i => items.Contains(i.Id)).Select(Piece)).Where(b => b.Worth <= -missing)
                .OrderByDescending(b => b.Waste).ThenByDescending(b => b.Loss).ThenByDescending(b => b.Worth).ThenBy(b => b.Id, StringComparer.Ordinal).FirstOrDefault() is { } idle)
            {
                back.Add(idle);
                missing += idle.Worth;
                Put(idle, -1);
            }
            return back.Count == 0 ? null : (Packs.Empty, Packs.Of(back.Select(b => (b.Id, 1))));
        }

        var (added, tried) = (new List<Bit>(), new HashSet<string>(StringComparer.Ordinal));
        IReadOnlyList<Bit>? best = null;
        while (run.Goods.Where(g => g.Value > on.GetValueOrDefault(g.Key)).Select(g => Unit(g.Key, on.GetValueOrDefault(g.Key))).Concat(run.Bag.Where(i => !items.Contains(i.Id)).Select(Piece)).Where(b => !tried.Contains(b.Id))
            .OrderBy(b => b.Waste).ThenBy(b => b.Loss).ThenBy(b => b.Gear).ThenByDescending(b => b.Gear ? 100 : Want(p, b.Id)).ThenBy(b => b.Id, StringComparer.Ordinal).FirstOrDefault() is { } one && !(one.Waste && best is not null))
            if (one.Worth < missing)
            {
                added.Add(one);
                missing -= one.Worth;
                Put(one, 1);
            }
            else
            {
                // With this it would be level. Something that is worth less may do as well, so the others are tried too.
                tried.Add(one.Id);
                var all = Needed(added.Append(one), one.Worth - missing);
                if (best is null || all.Sum(b => b.Keep) < best.Sum(b => b.Keep)) best = all;
            }
        return best is null ? null : (Packs.Of(best.Select(b => (b.Id, 1))), Packs.Empty);
    }

    /// <summary>The last piece may have made an earlier one needless. Of one good only the last unit can go, for that one is worth least.</summary>
    static IReadOnlyList<Bit> Needed(IEnumerable<Bit> added, long over)
    {
        var all = added.ToList();
        while (all.GroupBy(b => b.Id).Select(g => g.Last()).Where(b => b.Worth <= over).MaxBy(b => b.Keep) is { } idle)
        {
            all.RemoveAt(all.FindLastIndex(b => b.Id == idle.Id));
            over -= idle.Worth;
        }
        return all;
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
        return d.Buys.Count + d.Bodies.Count == 0 ? "You take nothing for it." : Bartered(run, state, d).Refusal;
    }

    public RunStep Barter(RunState run, Deal d)
    {
        var state = BandState.Of(run) ?? BandState.New;
        if (Refuse(run, state, d) is { } why) return Burdens.No(run, why);
        var (p, asks, gives) = (state.Peddler!, Asks(state.Peddler!, d), Gives(run, state.Peddler!, d));
        return gives < asks ? Burdens.No(run, FormattableString.Invariant($"{p.Name} asks for {Told(asks, up: true)}, and what you give is worth {Told(gives)}.")) : Bartered(run, state, d);
    }

    /// <summary>In whole numbers and tenths, never told too well for the player.</summary>
    public static decimal Told(long worth, bool up = false) => (up ? Math.Ceiling(worth / 100m) : Math.Floor(worth / 100m)) / 10;

    /// <summary>The run after it, without asking whether the scale is level. What is given too much is gone, and people need a place.</summary>
    public RunStep Bartered(RunState run, BandState state, Deal d)
    {
        var p = state.Peddler!;
        (run, _) = Burdens.Give(run, d.Goods.Plus(Packs.Of(d.Items.Select(id => (id, 1)))));
        run = Burdens.Take(run, Packs.Empty, p.Gear!.Where(i => d.Buys.Contains(i.Id)));
        run = (state with { Fresh = d.Buys.Count > 0 ? (state.Fresh ?? Array.Empty<string>()).Concat(d.Buys).ToArray() : state.Fresh, Peddler = p with { Given = p.Given.Plus(d.Goods), Gear = p.Gear!.Where(i => !d.Buys.Contains(i.Id)).ToArray(),
            People = p.People!.Select(h => h with { Bodies = h.Bodies - d.Bodies.GetValueOrDefault(h.Species) }).Where(h => h.Bodies > 0).ToArray() } }).In(run);
        return d.Bodies.Aggregate(Burdens.Done(run), (at, b) => at.Refusal is null ? _welcome(at.Run, b.Key, b.Value) : at);
    }
}
