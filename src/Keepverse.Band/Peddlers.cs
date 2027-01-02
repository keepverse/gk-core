using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>What lies on both sides of the scale.</summary>
/// <param name="Goods">Given.</param>
/// <param name="Items">Spare gear given.</param>
/// <param name="Buys">Gear taken from the cart.</param>
/// <param name="Bodies">People taken along, by species.</param>
public sealed record Deal(Pack Goods, IReadOnlyList<string> Items, IReadOnlyList<string> Buys, Pack Bodies)
{
    /// <summary>Food taken from the cart, and what water comes in.</summary>
    public Pack Food { get; init; } = Packs.Empty;
}

/// <summary>Who comes to barter, what they want, and what a thing is worth to them.</summary>
internal sealed class Peddlers
{
    readonly BandPart _part;
    readonly RpgRules _rules;
    readonly GameTable _table;

    public Peddlers(BandPart part, GameTable table) => (_part, _rules, _table) = (part, table.Rules, table);

    PeddlerTuning T => _part.Tuning.Peddler;
    RpgContent C => _rules.Content;

    /// <summary>Somebody stands in camp with a cart. Nobody does on the road, and in some places always.</summary>
    public bool Here(RunState run, BandState state) => run.Out != NightSpent.Road && (Comes(state) || run.At is { } at && _table.Web(run)?.Place(at).Peddler == true);

    bool Comes(BandState state) => state.Fights >= T.Every;

    public BandState Tidied(RunState run, BandState state)
    {
        var next = state.Peddler ?? Coming(run, 1, null);
        if (Here(run, state) && next.Gear is null) next = Stocked(run, next);
        return ReferenceEquals(next, state.Peddler) ? state : state with { Peddler = next };
    }

    /// <summary>Whoever was here goes, and it is known who comes next.</summary>
    public BandState Left(RunState run, BandState state) => Here(run, state) && state.Peddler is { } gone ? state with { Fights = Comes(state) ? 0 : state.Fights, Peddler = Coming(run, gone.Number + 1, gone.Name) } : state;

    Peddler Coming(RunState run, int number, string? before)
    {
        var draw = RandomStream.Of(run.Seed, FormattableString.Invariant($"peddler/{number}"));
        var name = draw.Pick(T.Names.Where(n => n != before).ToArray());
        var goods = draw.Pick(C.Goods.All.Where(g => !g.Common).ToArray(), T.Kinds * 2).Select(g => g.Id).ToArray();
        return new(number, name, goods.Take(T.Kinds).ToArray(), goods.Skip(T.Kinds).ToArray(), draw.Between(T.Step), Packs.Empty);
    }

    /// <summary>The cart is packed for whom they meet: gear of the hero's level, and nothing that would give them nothing.</summary>
    Peddler Stocked(RunState run, Peddler p)
    {
        var (draw, level, prizes, slots) = (RandomStream.Of(run.Seed, FormattableString.Invariant($"peddler/{p.Number}/cart")), run.Hero.Level(C), new DropMaker(_rules, run), Enum.GetValues<GearSlot>());
        var gear = Enumerable.Range(0, T.Gear).Select(n => prizes.Make(new[] { slots[n % slots.Length] }, level, prizes.Roll(level, draw) == Rarity.Plain ? Rarity.Plain : Rarity.Wrought, _ => FormattableString.Invariant($"p{p.Number}-{n + 1}"), draw)).ToArray();
        var people = draw.Pick(C.Species.All.Where(s => s.Foe is { Champion: false } f && f.From <= level && s.Tier < T.BelowTier).ToArray(), T.Peoples).Select(s => new Hire(s.Id, draw.Between(T.Bodies))).ToArray();
        // For a band of their size. Whoever buys more than that wants to sell it.
        var food = Packs.Of(T.Sells.Select(s => (s.Key, Nights.Units(_rules, run, C.Goods[s.Key].Feeds > 0 ? Nights.Food : Nights.Water, s.Key, draw.Between(s.Value)))));
        return p with { Gear = gear, People = people, Food = food };
    }

    // ---- promises

    /// <summary>What is promised of each good, and the days until the first of those who wait stops.</summary>
    public IReadOnlyDictionary<string, (int N, int Days)> Promised(RunState run) =>
        _table.Awaited(run).GroupBy(w => w.Good).ToDictionary(g => g.Key, g => (g.Sum(w => w.N), g.Min(w => w.Days)), StringComparer.Ordinal);

    // ---- worth

    /// <summary>What went into a piece that was made, all steps of it; null for one that was found.</summary>
    public Pack? Parts(Item i)
    {
        var all = new List<(string, int)>();
        for (var recipe = C.Recipes.All.FirstOrDefault(r => r.Makes == i.Base); recipe is not null; recipe = recipe.After is { } first ? C.Recipes[first] : null)
            all.AddRange(recipe.Needs.Select(n => (n.Key, n.Value)));
        return all.Count == 0 ? null : Packs.Of(all);
    }

    /// <summary>Worth is effort: a made piece counts at least what its recipe asked.</summary>
    public Amount WorthOf(Item i)
    {
        var t = _part.Tuning;
        var found = Amount.Of(t.GearWorth[i.Rarity] * (100 + t.GearPerLevel * (i.Level - 1)) / 100);
        return Parts(i) is { } parts ? Amounts.Max(found, parts.Sum(g => Amount.Of(C.Goods[g.Key].Worth) * g.Value)) : found;
    }
    public static Amount WorthOf(BandTuning t, SpeciesEntry s) => Amount.Of((int)(s.Cost * t.BodyWorth));

    int Want(Peddler p, string good) => p.Craves.Contains(good) ? T.Craved : p.Enough.Contains(good) ? T.Enough : 100;
    const string Craved = "craved", Enough = "enough", Tiring = "tiring";

    /// <summary>What they give for the next unit of a good when they have had so many.</summary>
    public Amount Next(Peddler p, string good, int had)
    {
        // Nobody can pay with what everybody needs.
        if (C.Goods[good].Common) return default;
        const int whole = 1000;
        long share = whole;
        for (var step = had / p.Step; step > 0 && share > T.Least * whole / 100; step--) share = Math.Max(T.Least * whole / 100, share * T.Tires / 100);
        return Amount.Of(C.Goods[good].Worth).PerMille(share).Percent(Want(p, good));
    }

    /// <param name="after">So many others of it that they take first.</param>
    public Amount Worth(Peddler p, string good, int n, int after = 0) => Enumerable.Range(p.Given.GetValueOrDefault(good) + after, n).Sum(had => Next(p, good, had));
    /// <summary>What a peddler gives for a spare piece at most, which is only a part of what it is worth.</summary>
    Amount Spared(Item i) => WorthOf(i).Percent(Parts(i) is null ? T.Takes : T.TakesMade);
    /// <summary>What they give for a spare piece. For a made one never more than they would give for its parts, so that making and
    /// selling gains nothing.</summary>
    /// <param name="before">What they take before it, which tires them of its parts.</param>
    public Amount Worth(Peddler p, Item i, Pack? before = null) => Parts(i) is not { } parts ? Spared(i)
        : Amounts.Min(Spared(i), parts.Sum(g => Worth(p, g.Key, g.Value, before?.GetValueOrDefault(g.Key) ?? 0)));
    /// <summary>What the made pieces among these fetch, one after the other, once the goods are on the scale.</summary>
    Amount Made(RunState run, Peddler p, IEnumerable<string> items, Pack goods)
    {
        var sum = default(Amount);
        foreach (var piece in items.OrderBy(id => id, StringComparer.Ordinal).Select(id => run.Bag.First(i => i.Id == id)))
            if (Parts(piece) is { } parts)
            {
                sum += Worth(p, piece, goods);
                goods = goods.Plus(parts);
            }
        return sum;
    }
    /// <summary>What it is worth to keep it.</summary>
    public Amount Keep(Item i, BandState state) => state.Fresh?.Contains(i.Id) == true ? WorthOf(i) : Spared(i);
    /// <summary>The same of a good: what it fetches elsewhere, and more when whoever comes next craves it.</summary>
    Amount Keep(string good, Peddler next) => Amount.Of(C.Goods[good].Worth).Percent(Math.Max(100, Want(next, good)));
    public Amount Asks(Item i) => WorthOf(i).Percent(T.Asks);
    /// <summary>For one body. Whoever is new knows nothing yet, so the hero's level makes none of them dearer.</summary>
    public Amount Asks(string species) => WorthOf(_part.Tuning, C.Species[species]).Percent(T.Asks);

    public Amount Gives(RunState run, Peddler p, Deal d) => d.Goods.Sum(g => Worth(p, g.Key, g.Value))
        + d.Items.Select(id => run.Bag.First(i => i.Id == id)).Where(i => Parts(i) is null).Sum(Spared) + Made(run, p, d.Items, d.Goods);
    public Amount Asks(GoodEntry good) => Amount.Of(good.Worth).Percent(T.Asks);
    public Amount Asks(Peddler p, Deal d) => d.Food.Sum(f => Asks(C.Goods[f.Key]) * f.Value) + d.Buys.Sum(id => Asks(p.Gear!.First(i => i.Id == id))) + d.Bodies.Sum(b => Asks(b.Key) * b.Value);

    /// <summary>Why they give as much as they do for so many of a good: of "craved", "enough" and "tiring".</summary>
    /// <param name="after">So many others of it that they take first.</param>
    public IReadOnlyList<string> Why(Peddler p, string good, int n, int after = 0)
    {
        var why = new List<string>();
        if (Want(p, good) != 100) why.Add(Want(p, good) > 100 ? Craved : Enough);
        if (Next(p, good, p.Given.GetValueOrDefault(good) + after + n - 1) < Next(p, good, 0)) why.Add(Tiring);
        return why;
    }

    /// <summary>What they would take for it, in kind: a few ways to pay for it out of what is carried. Each begins with another good, those
    /// they crave first, and goes as far as that one goes before it asks for the next; spare gear comes last. Empty when all of it would not do.</summary>
    public IReadOnlyList<Pack> Ways(RunState run, BandState state, Amount asks)
    {
        var (p, promised) = (state.Peddler!, Promised(run));
        // What somebody waits for is not offered up.
        var goods = run.Goods.Where(g => !C.Goods[g.Key].Common).Select(g => (Id: g.Key, N: g.Value - promised.GetValueOrDefault(g.Key).N)).Where(g => g.N > 0).Select(g => (g.Id, g.N, All: Worth(p, g.Id, g.N))).OrderByDescending(g => Want(p, g.Id)).ThenByDescending(g => g.All).ThenBy(g => g.Id, StringComparer.Ordinal).ToArray();
        var gear = run.Bag.DistinctBy(i => i.Id).OrderBy(i => state.Fresh?.Contains(i.Id) == true).ThenByDescending(i => Worth(p, i)).ToArray();
        Pack? Way(int first)
        {
            var (way, left) = (new List<(string, int)>(), asks);
            foreach (var g in goods.Skip(first).Take(1).Concat(goods.Where((_, n) => n != first)))
                for (var n = 0; n < g.N && left > default(Amount); n++) { way.Add((g.Id, 1)); left -= Next(p, g.Id, p.Given.GetValueOrDefault(g.Id) + n); }
            var (on, pieces) = (Packs.Of(way), new List<string>());
            foreach (var i in gear)
                if (left > default(Amount))
                {
                    way.Add((i.Id, 1));
                    left -= Parts(i) is null ? Spared(i) : Made(run, p, pieces.Append(i.Id), on) - Made(run, p, pieces, on);
                    pieces.Add(i.Id);
                }
            return left > default(Amount) ? null : Packs.Of(way);
        }
        // Whoever can pay with one good alone is told that before anything that is made up of several.
        var ways = Enumerable.Range(0, Math.Max(1, goods.Length)).Select(Way).OfType<Pack>().ToArray();
        return ways.Where((w, n) => !ways.Take(n).Any(w.Same)).OrderBy(w => w.Count > 1).Take(MostWays).ToArray();
    }
    const int MostWays = 3;

    /// <summary>One unit of a good, or one piece of gear, that may go onto the scale or come off it.</summary>
    /// <param name="Worth">What they give for it here, and <paramref name="Keep"/> what it is worth to keep it.</param>
    /// <param name="Waste">They have enough of what the next one craves: it goes only when nothing else will do.</param>
    sealed record Bit(string Id, Amount Worth, Amount Keep, bool Waste, bool Gear)
    {
        /// <summary>How much is lost by giving it, for what it weighs here.</summary>
        public decimal Loss => Keep.Against(Worth);
    }

    /// <summary>What to add from what is carried for the scale to stand level, so that the least is lost by it; or the most that can be taken
    /// back, what loses most first. None when it is level as it is, or cannot be.</summary>
    /// <param name="next">Who comes after the one who is here.</param>
    public (Pack Add, Pack Back)? Even(RunState run, BandState state, Peddler next, Deal d)
    {
        var p = state.Peddler!;
        var (missing, on, items) = (Asks(p, d) - Gives(run, p, d), d.Goods.ToDictionary(g => g.Key, g => g.Value), d.Items.ToHashSet());
        var promised = Promised(run);
        // The unit that would leave fewer than are promised.
        bool Owed(Bit b) => !b.Gear && promised.ContainsKey(b.Id) && run.Goods.GetValueOrDefault(b.Id) - on.GetValueOrDefault(b.Id) < promised.GetValueOrDefault(b.Id).N;
        // What one more or one less changes on the scale. A made piece on it fetches less when more of its parts lie beside it.
        Amount Pieces(IEnumerable<string> ids, string? good = null, int n = 0)
        {
            var goods = on.Where(g => g.Key != good).Select(g => (g.Key, g.Value));
            return Made(run, p, ids, Packs.Of(good is null ? goods : goods.Append((good, n))));
        }
        Bit Unit(string good, int at) => new(good, Next(p, good, p.Given.GetValueOrDefault(good) + at) + Pieces(items, good, at + 1) - Pieces(items, good, at), Keep(good, next), Want(p, good) < 100 && Want(next, good) > 100, false);
        Bit Piece(Item i) => new(i.Id, Parts(i) is null ? Spared(i) : Pieces(items.Append(i.Id).Distinct()) - Pieces(items.Where(id => id != i.Id)), Keep(i, state), false, true);
        var asks = Asks(p, d);
        bool Suffices(IReadOnlyList<Bit> bits) => Gives(run, p, d with { Goods = d.Goods.Plus(Packs.Of(bits.Where(b => !b.Gear).Select(b => (b.Id, 1)))), Items = d.Items.Concat(bits.Where(b => b.Gear).Select(b => b.Id)).ToArray() }) >= asks;
        void Put(Bit b, int way) { if (!b.Gear) on[b.Id] = on.GetValueOrDefault(b.Id) + way; else if (way > 0) items.Add(b.Id); else items.Remove(b.Id); }

        if (missing <= default(Amount))
        {
            var back = new List<Bit>();
            while (on.Where(g => g.Value > 0).Select(g => Unit(g.Key, g.Value - 1)).Concat(run.Bag.Where(i => items.Contains(i.Id)).Select(Piece)).Where(b => missing + b.Worth <= default(Amount))
                .OrderByDescending(Owed).ThenByDescending(b => b.Waste).ThenByDescending(b => b.Loss).ThenByDescending(b => b.Worth).ThenBy(b => b.Id, StringComparer.Ordinal).FirstOrDefault() is { } idle)
            {
                back.Add(idle);
                missing += idle.Worth;
                Put(idle, -1);
            }
            return back.Count == 0 ? null : (Packs.Empty, Packs.Of(back.Select(b => (b.Id, 1))));
        }

        var (added, tried) = (new List<Bit>(), new HashSet<string>(StringComparer.Ordinal));
        // What somebody waits for never goes onto the scale by itself.
        var free = run.Goods.Where(g => !C.Goods[g.Key].Common).ToDictionary(g => g.Key, g => g.Value - promised.GetValueOrDefault(g.Key).N, StringComparer.Ordinal);
        IReadOnlyList<Bit>? best = null;
        while (free.Where(g => g.Value > on.GetValueOrDefault(g.Key)).Select(g => Unit(g.Key, on.GetValueOrDefault(g.Key))).Concat(run.Bag.Where(i => !items.Contains(i.Id)).Select(Piece)).Where(b => !tried.Contains(b.Id))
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
                var all = Needed(added.Append(one), Suffices);
                if (best is null || all.Sum(b => b.Keep) < best.Sum(b => b.Keep)) best = all;
            }
        return best is null ? null : (Packs.Of(best.Select(b => (b.Id, 1))), Packs.Empty);
    }

    /// <summary>The last piece may have made an earlier one needless. Of one good only the last unit can go, for that one is worth least.</summary>
    static IReadOnlyList<Bit> Needed(IEnumerable<Bit> added, Func<IReadOnlyList<Bit>, bool> suffices)
    {
        var all = added.ToList();
        List<Bit> Without(Bit bit)
        {
            var rest = all.ToList();
            rest.RemoveAt(rest.FindLastIndex(b => b.Id == bit.Id));
            return rest;
        }
        while (all.GroupBy(b => b.Id).Select(g => g.Last()).Where(b => suffices(Without(b))).MaxBy(b => b.Keep) is { } idle) all = Without(idle);
        return all;
    }

    // ---- a barter

    /// <summary>Why there is no such barter, whatever the scale says.</summary>
    public string? Refuse(RunState run, BandState state, Deal d)
    {
        if (run.Battle is not null) return "Finish the battle first.";
        if (Run.OnTheRoad(run) is { } road) return road;
        if (!Here(run, state) || state.Peddler is not { Gear: { } gear, People: { } people } p) return state.Peddler is { } next ? FormattableString.Invariant($"Nobody is here to barter with. {next.Name} comes after {T.Every - state.Fights} more {(T.Every - state.Fights == 1 ? "fight" : "fights")}.") : "Nobody is here to barter with.";
        if (run.Out is not null) return $"{p.Name} waits in the camp. Go back there first.";
        foreach (var (good, n) in d.Goods)
            if (run.Goods.GetValueOrDefault(good) is var have && n > have) return C.Goods.Find(good) is { } g ? FormattableString.Invariant($"You carry {have} {g.Name}, not {n}.") : "There is no such good.";
        if (d.Goods.Keys.Any(g => C.Goods[g].Common)) return $"{p.Name} takes no food and no water. Everybody has to bring their own.";
        if (d.Items.Distinct().Count() < d.Items.Count || d.Items.Any(id => run.Bag.All(i => i.Id != id))) return "That is not among your spare gear.";
        if (d.Buys.Distinct().Count() < d.Buys.Count || d.Buys.Any(id => gear.All(i => i.Id != id))) return $"{p.Name} has no such thing.";
        foreach (var (species, n) in d.Bodies)
            if (people.Where(h => h.Species == species).Sum(h => h.Bodies) is var come && n > come) return come == 0 ? "Nobody of that kind is here." : FormattableString.Invariant($"Only {come} {C.Species[species].Name} would come.");
        foreach (var (good, n) in d.Food)
            if (p.Food?.GetValueOrDefault(good) is var have && n > (have ?? 0)) return have is null or 0 ? $"{p.Name} has no such thing." : FormattableString.Invariant($"{p.Name} has only {have} {C.Goods[good].Called(have.Value)}.");
        return d.Buys.Count + d.Bodies.Count + d.Food.Count == 0 ? "You take nothing for it." : Bartered(run, state, d).Refusal;
    }

    public RunStep Barter(RunState run, Deal d)
    {
        var state = BandState.Of(run) ?? BandState.New;
        if (Refuse(run, state, d) is { } why) return Burdens.No(run, why);
        var p = state.Peddler!;
        return Gives(run, p, d) < Asks(p, d) ? Burdens.No(run, $"{p.Name} wants more for it than that.") : Bartered(run, state, d);
    }

    /// <summary>The run after it, without asking whether the scale is level. What is given too much is gone, and people need a place.</summary>
    public RunStep Bartered(RunState run, BandState state, Deal d)
    {
        var p = state.Peddler!;
        // Whoever takes a made piece has had its parts.
        var had = d.Items.Select(id => Parts(run.Bag.First(i => i.Id == id))).OfType<Pack>().Aggregate(d.Goods, Packs.Plus);
        (run, _) = Burdens.Give(run, d.Goods.Plus(Packs.Of(d.Items.Select(id => (id, 1)))));
        run = Burdens.Take(run, d.Food, p.Gear!.Where(i => d.Buys.Contains(i.Id)));
        run = (state with { Fresh = d.Buys.Count > 0 ? (state.Fresh ?? Array.Empty<string>()).Concat(d.Buys).ToArray() : state.Fresh, Peddler = p with { Given = p.Given.Plus(had), Gear = p.Gear!.Where(i => !d.Buys.Contains(i.Id)).ToArray(),
            People = p.People!.Select(h => h with { Bodies = h.Bodies - d.Bodies.GetValueOrDefault(h.Species) }).Where(h => h.Bodies > 0).ToArray(), Food = p.Food?.Minus(d.Food) } }).In(run);
        return d.Bodies.Aggregate(Burdens.Done(run), (at, b) => at.Refusal is null ? _table.Welcome(at.Run, b.Key, b.Value) : at);
    }
}
