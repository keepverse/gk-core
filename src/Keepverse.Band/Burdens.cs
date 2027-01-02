using Keepverse.Actor;
using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>Everything that happens to what the band carries, as functions from one run to the next. Nothing is lost and nothing
/// appears: what leaves a back is on another, on the ground, or gone with somebody.</summary>
internal sealed class Burdens
{
    readonly BandPart _part;
    readonly RpgRules _rules;
    readonly Peddlers _peddlers;

    public Burdens(BandPart part, RpgRules rules, Peddlers peddlers) => (_part, _rules, _peddlers) = (part, rules, peddlers);

    BandTuning T => _part.Tuning;
    RpgContent C => _rules.Content;

    public const string Ground = "ground";

    internal static RunStep Done(RunState run) => new(run, Array.Empty<BattleEvent>());
    internal static RunStep No(RunState run, string why) => new(run, Array.Empty<BattleEvent>(), why);

    // ---- who marches, and what they hold

    /// <summary>Those who march, as they are before their packs weigh on them: the hero, the commanders, then the stacks in their
    /// order.</summary>
    public static IReadOnlyList<Build> Marching(RpgRules rules, RunState run)
    {
        static Build Bare(Build b) => b with { Known = b.Known.Without(BandPart.Name) };
        var leaders = run.Leaders(rules).Select(Bare).ToArray();
        return leaders.Concat(run.March(rules, leaders).Select(Bare)).ToArray();
    }

    public static Ware WareOf(GoodEntry g) => new(g.Id, g.Weight, g.PerSlot, Amount.Of(g.Worth), g.Tags);
    /// <summary>What was won or bought last counts with all it is worth, or it would be left for a lump of ore before anybody has looked at
    /// it. Older gear counts as what a peddler gives for it.</summary>
    public Ware WareOf(Item i, BandState state) => T.Spare[C.Bases[i.Base].Slot] is var spare ? new(i.Id, spare.Weight, spare.PerSlot, _peddlers.Keep(i, state), spare.Tags) : null!;

    /// <summary>A back's numbers, read from the actor without its burden. Its bodies are the hub's too: whoever is sent home carries
    /// nothing.</summary>
    public Back BackOf(string id, Build build, IEnumerable<Ware> wares)
    {
        var stats = _rules.StatsWithout(build, BandPart.Name);
        var takes = new Dictionary<string, Bulk>(StringComparer.Ordinal);
        foreach (var alike in wares.GroupBy(w => (w.Tags, w.Weight, w.PerSlot)))
        {
            var one = new Bulk(Math.Max(1, Rounding.HalfUp(Bulk.Hundredths * (decimal)stats.Actor.Number(BandPart.Heft, alike.Key.Tags, alike.Key.Weight))),
                Math.Max(1, Bulk.Slot / Math.Max(1, Rounding.HalfUp((decimal)stats.Actor.Number(BandPart.Fits, alike.Key.Tags, alike.Key.PerSlot)))));
            foreach (var w in alike) takes[w.Id] = one;
        }
        var has = new Bulk().Plus(new(Rounding.HalfUp(Bulk.Hundredths * (decimal)stats.Actor.Number(BandPart.Load)), Rounding.HalfUp(Bulk.Slot * (decimal)stats.Actor.Number(BandPart.Slots))), stats.StartBodies);
        var robbed = T.Levels.All.Select(l => l.Gifts.Count(g => Robs(g, stats))).ToArray();
        return new(id, stats.StartBodies, has, takes, robbed.Select((n, l) => n > (l == 0 ? 0 : robbed[l - 1])).ToArray());
    }

    /// <summary>It takes all of something this one has: what it gains by every hex it runs, or its wings.</summary>
    public static bool Robs(Contribution gift, Stats bare) => gift.Gives switch
    {
        Gift.Tag { Value: "Grounded" } => bare.Is("Flying"),
        Gift.Number { Op: Op.More, Amount: <= -100 } n => bare.Actor.Number(n.Channel, n.For) > 0,
        _ => false,
    };

    static Pack Spare(IEnumerable<Item> items) => Packs.Of(items.Select(i => (i.Id, 1)));

    /// <summary>All that has to be on somebody's back.</summary>
    static Pack Held(RunState run) => Packs.Of(run.Goods.Select(g => (g.Key, g.Value))).Plus(Spare(run.Bag));

    IReadOnlyDictionary<string, Ware> Wares(BandState state, IEnumerable<string> goods, IEnumerable<Item> items) =>
        goods.Select(id => WareOf(C.Goods[id])).Concat(items.DistinctBy(i => i.Id).Select(i => WareOf(i, state))).ToDictionary(w => w.Id, StringComparer.Ordinal);

    // ---- coming and going

    /// <summary>Things come to the band.</summary>
    internal static RunState Take(RunState run, Pack goods, IEnumerable<Item> items) => (goods.Count == 0 ? run : run.Carrying(goods)) with { Bag = run.Bag.Concat(items).ToArray() };

    /// <summary>They go, and this is what went.</summary>
    internal static (RunState Run, IReadOnlyList<Heap> Went) Give(RunState run, Pack all)
    {
        if (all.Count == 0) return (run, Array.Empty<Heap>());
        var (bag, went) = (run.Bag.ToList(), new List<Heap>());
        foreach (var (id, n) in all)
        {
            if (run.Goods.ContainsKey(id)) { went.Add(new(id, n)); continue; }
            for (var i = 0; i < n && bag.Find(x => x.Id == id) is { } item; i++) { bag.Remove(item); went.Add(new(id, 1, null, item)); }
        }
        return (run with { Goods = run.Goods.Minus(Packs.Of(went.Where(w => w.Item is null).Select(w => (w.Id, w.N)))), Bag = bag.Count == run.Bag.Count ? run.Bag : bag.ToArray() }, went);
    }

    /// <summary>Puts things down. What the last fight brought is the first to lie there as spoils; the rest was the band's own.</summary>
    static IReadOnlyList<Heap> Lay(BandState state, IEnumerable<Heap> things)
    {
        var ground = state.Ground.ToList();
        void Add(Heap h)
        {
            var at = h.Item is null ? ground.FindIndex(g => (g.Id, g.From, g.ByHand) == (h.Id, h.From, h.ByHand)) : -1;
            if (h.N > 0 && at >= 0) ground[at] = ground[at] with { N = ground[at].N + h.N };
            else if (h.N > 0) ground.Add(h);
        }
        foreach (var h in things)
        {
            var spoils = state.Last is not { } last || h.Item is not null ? 0
                : Math.Clamp(last.Taken.GetValueOrDefault(h.Id) + last.Parts.GetValueOrDefault(h.Id) - ground.Where(g => g.Id == h.Id && g.From == Heap.Spoils).Sum(g => g.N), 0, h.N);
            Add(h with { N = spoils, From = Heap.Spoils });
            Add(h with { N = h.N - spoils, From = Heap.Yours });
        }
        return ground;
    }

    /// <summary>Takes so many of one thing off the ground, the band's own first.</summary>
    static (RunState Run, BandState State) PickUp(RunState run, BandState state, string what, int n, Func<Heap, bool> which)
    {
        var ground = state.Ground.ToList();
        foreach (var h in state.Ground.Where(h => h.Id == what && which(h)).OrderByDescending(h => h.From, StringComparer.Ordinal))
            if (Math.Min(n, h.N) is var k and > 0)
            {
                n -= k;
                if (k == h.N) ground.Remove(h); else ground[ground.IndexOf(h)] = h with { N = h.N - k };
                run = h.Item is { } item ? Take(run, Packs.Empty, new[] { item }) : Take(run, Packs.Of(new[] { (what, k) }), Array.Empty<Item>());
            }
        return (run, state with { Ground = ground });
    }

    // ---- put right

    /// <summary>Packs everybody again with all there is, lays down what nobody can carry, gives the enemies on the board their packs
    /// and lets the peddler come. On the field only this: what lay on the ground is left behind, and so is the peddler.</summary>
    public RunState Tidied(RunState run)
    {
        var was = BandState.Of(run);
        if (run.Battle is not null) return SetOut(run, was ?? _peddlers.Tidied(run, BandState.New)) is var now && ReferenceEquals(now, was) ? run : now.In(run);

        var state = was ?? BandState.New;
        if (state.Larder is null) (run, state) = Provided(run, state);
        var counted = state.Larder!.Counted(C, id => run.Goods.GetValueOrDefault(id) + state.Ground.Where(h => h.Id == id).Sum(h => h.N));
        if (counted != state.Larder) state = state with { Larder = counted };
        // What lies there only because nobody could carry it may find a back now.
        var waits = state.Ground.Where(h => !h.ByHand).ToArray();
        var (lying, wares) = (Packs.Of(waits.Select(h => (h.Id, h.N))), Wares(state, run.Goods.Keys.Union(waits.Where(h => h.Item is null).Select(h => h.Id)), run.Bag.Concat(waits.Select(h => h.Item).OfType<Item>())));
        var backs = Marching(_rules, run).Select(b => BackOf(b.Id!, b, wares.Values)).ToArray();
        var packed = Packing.Of(backs, wares, Held(run).Plus(lying), state.ByHand, T.Levels.All.Select(l => l.UpTo).ToArray(), () => First(run, Held(run).Plus(lying)));
        foreach (var (id, n) in lying.Minus(packed.Left)) (run, state) = PickUp(run, state, id, n, h => !h.ByHand);
        if (packed.Left.Minus(lying) is { Count: > 0 } falls)
        {
            (run, var down) = Give(run, falls);
            state = state with { Ground = Lay(state, down) };
        }
        var burdens = backs.ToDictionary(b => b.Id, b => packed.Backs[b.Id] is var pack && b.Share(b.Used(pack)) is var share ? new Burden(T.At(share).Id, share, pack) : null!);
        if (!Same(burdens, state.Backs, (a, b) => (a.Level, a.Share) == (b.Level, b.Share) && a.Pack.Same(b.Pack))) state = state with { Backs = burdens };
        var byHand = packed.ByHand.Where(x => x.Value.Count > 0).ToDictionary(x => x.Key, x => x.Value);
        if (!Same(byHand, state.ByHand, Packs.Same)) state = state with { ByHand = byHand };

        if (run.Offers.Any(o => o.Fight.Foes.Any(f => f.Kept?.Of<Burden>(BandPart.Name) is null))) run = run with { Offers = run.Offers.Select(o => o with { Fight = Laden(run, o.Fight, o.Id) }).ToArray() };
        state = _peddlers.Tidied(run, state);
        return ReferenceEquals(state, was) ? run : state.In(run);
    }

    /// <summary>Nobody sets out without food and water. A band of an older tale is given its first when it is opened.</summary>
    (RunState, BandState) Provided(RunState run, BandState state) =>
        (Take(run, Packs.Of(new[] { (T.Food, Nights.Food), (T.Water, Nights.Water) }.Select(x => (x.Item1.Good, Nights.Units(_rules, run, x.Item2, x.Item1.Good, x.Item1.Start)))), Array.Empty<Item>()), state with { Larder = Larder.Empty });

    /// <summary>Food and water for the next days, which nobody leaves behind for a lump of ore. What goes bad soonest is eaten first, so it
    /// is packed first too.</summary>
    Pack First(RunState run, Pack all)
    {
        var first = new List<(string, int)>();
        foreach (var (need, want) in new[] { (T.Food, Nights.Food), (T.Water, Nights.Water) })
        {
            var left = Nights.Needs(_rules, run, want) * need.First;
            foreach (var g in all.Keys.Select(C.Goods.Find).OfType<GoodEntry>().Where(g => want.Gives(g) > 0 || g.Holds is { } inside && want.Gives(C.Goods[inside]) > 0).OrderBy(g => g.Holds is not null).ThenBy(g => g.Keeps == 0).ThenBy(g => g.Id, StringComparer.Ordinal))
            {
                var one = (long)want.Gives(C.Goods[g.Holds ?? g.Id]) * Larder.Ration;
                var n = (int)Math.Min(all[g.Id], Math.Max(0, (left + one - 1) / one));
                first.Add((g.Id, n));
                left -= n * one;
            }
        }
        return Packs.Of(first);
    }

    /// <summary>A fight begins: what lies on the ground is left behind, and so is the peddler.</summary>
    public BandState SetOut(RunState run, BandState state) => state is { Ground.Count: 0, Last: null, Fresh: null } && !_peddlers.Here(run, state) ? state
        : _peddlers.Left(run, state) with { Ground = Array.Empty<Heap>(), Last = null, Fresh = null };

    /// <summary>The run after a fight that cost nothing and brought these goods: whoever marches now carries them too, as the game packs
    /// them.</summary>
    public RunState Bringing(RunState run, BandState state, Pack goods) =>
        Tidied((SetOut(run, state) with { Last = Brought.Nothing with { Won = true, Taken = goods } }).In(Take(run, goods, Array.Empty<Item>())));

    static bool Same<T>(IReadOnlyDictionary<string, T> a, IReadOnlyDictionary<string, T> b, Func<T, T, bool> same) => a.Count == b.Count && a.All(x => b.TryGetValue(x.Key, out var other) && same(x.Value, other));

    /// <summary>The same fight with a pack on every back of the enemy: one or two goods for all of them, as full as the seed
    /// says. Their captain carries like anybody. All of it together is worth no more than goes with the strength of the contract,
    /// so that one large back full of something small is no windfall.</summary>
    /// <param name="id">What the seed knows that fight by.</param>
    internal Fight Laden(RunState run, Fight fight, string id)
    {
        var t = T.Foes;
        var draw = RandomStream.Of(run.Seed, $"carried/{id}");
        var goods = new List<GoodEntry>();
        for (var kinds = draw.Chance(t.TwoKinds) ? 2 : 1; goods.Count < kinds && goods.Count < t.Goods.Count;)
        {
            var open = t.Goods.Where(g => goods.All(x => x.Id != g.Key)).ToArray();
            var at = draw.Below(open.Sum(g => g.Value));
            goods.Add(C.Goods[open.First(g => (at -= g.Value) < 0).Key]);
        }
        // The fight itself says who will stand there.
        var setup = fight.Setup(C, Marching(_rules, run).Take(1).ToArray(), Array.Empty<Build>());
        var foes = fight.Late is { } late ? fight.Foes.Append(late.Foe).ToArray() : fight.Foes;
        var builds = setup.Enemies.Select(p => p.Build).Concat(setup.Arrivals.Select(a => a.Build)).Select(b => b with { Known = Kept.Nothing }).ToArray();
        // They eat as well, all of them the same, and have it with them before anything else.
        var (table, dishes) = (RandomStream.Of(run.Seed, $"rations/{id}"), t.Rations.SelectMany(g => Enumerable.Repeat(g.Key, g.Value)).ToArray());
        var (food, days) = (dishes.Length == 0 ? null : C.Goods[table.Pick(dishes)], table.Between(t.Days));
        var backs = builds.Select(b => BackOf("", b, goods.Concat(food is null ? Array.Empty<GoodEntry>() : new[] { food }).Select(WareOf))).ToArray();
        var (aims, full, packs) = (backs.Select(_ => draw.Between(t.Fills)).ToArray(), new Bulk[backs.Length], backs.Select(_ => new List<(string, int)>()).ToArray());
        var has = backs.Select((b, n) =>
        {
            var units = food is null ? 0 : Math.Min((int)(((long)b.Bodies * _rules.Stats(builds[n]).Amount(BandPart.Eats) * days + food.Feeds * Larder.Ration - 1) / (food.Feeds * Larder.Ration)), b.Fits(food.Id, new Bulk(), t.Fills.Most));
            if (units > 0) full[n] = full[n].Plus(b.Takes[food!.Id], units);
            return units;
        }).ToArray();
        var most = foes.Sum(f => f.Bodies * C.Species[f.Species].Cost + (f.Elite ? C.Tuning.EliteCost : 0)) * t.WorthPerPoint;
        decimal worth = 0;
        for (var more = true; more;)
        {
            more = false;
            // Each in turn, so the small backs have theirs before the large one ends the matter. Nobody who can carry goes without.
            for (var b = 0; b < backs.Length; b++)
                foreach (var g in goods)
                {
                    if (packs[b].Count > 0 && worth + g.Worth > most) continue;
                    // One body may hold so little of it that the aim lies between two units.
                    if (backs[b].Fits(g.Id, full[b], backs[b].Share(full[b]) < t.Fills.Least ? t.Fills.Most : aims[b]) == 0) continue;
                    full[b] = full[b].Plus(backs[b].Takes[g.Id], 1);
                    packs[b].Add((g.Id, 1));
                    worth += g.Worth;
                    more = true;
                }
        }
        var loaded = foes.Select((f, b) => backs[b].Share(full[b]) is var share ? f with { Kept = (f.Kept ?? Kept.Nothing).With(BandPart.Name, new Burden(T.At(share).Id, share, Packs.Of(packs[b].Append((food?.Id ?? "", has[b]))))) } : f).ToArray();
        return fight with { Foes = loaded.Take(fight.Foes.Count).ToArray(), Late = fight.Late is { } comes ? comes with { Foe = loaded[^1] } : null };
    }

    /// <summary>All that the enemies of a fight have on their backs, whoever comes late too.</summary>
    public static Pack Carried(Fight fight) => (fight.Late is { } late ? fight.Foes.Append(late.Foe) : fight.Foes).Select(f => f.Kept?.Of<Burden>(BandPart.Name)?.Pack ?? Packs.Empty).Aggregate(Packs.Empty, Packs.Plus);

    // ---- a fight is over

    /// <summary>Whoever won takes what lies on the field, of both sides; what an enemy carried off is lost. Whoever lost leaves all of
    /// it there. What is on its owner's back goes home with it. It does not matter who else has heard of the fight already: whoever
    /// has left since has taken along their pack, and it is not among the backs any more.
    /// A field where nobody fell was no fight: running away does not bring the peddler nearer.</summary>
    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        var state = BandState.Of(after) ?? BandState.New;
        var last = state.Last ?? Brought.Nothing;
        var parts = after.Goods.Plus(Packs.Of(last.Gone.Where(h => h.Item is null).Select(h => (h.Id, h.N)))).Minus(before.Goods);
        Pack Left(Lain p) => story.Won && p.Is == Whereabouts.Lying && p.Known.Of<Burden>(BandPart.Name) is { } burden ? burden.Pack : Packs.Empty;
        var (backs, stolen, missing) = (new Dictionary<string, Burden>(state.Backs, StringComparer.Ordinal), Packs.Empty, Packs.Empty);
        foreach (var p in story.Piles)
            if (p.Who is { } who && backs.TryGetValue(who, out var burden))
            {
                var off = burden.Pack.Minus(Left(p));
                if (p.Is == Whereabouts.Lying) missing = missing.Plus(off); else stolen = stolen.Plus(off);
                backs[who] = burden with { Pack = Left(p) };
            }
        var taken = story.Piles.Where(p => p.Side == Side.Enemy).Select(Left).Aggregate(Packs.Empty, Packs.Plus);
        (after, var lost) = Give(after, missing);
        (after, var carriedOff) = Give(after, stolen);
        return (state with { Backs = backs, Last = last with { Won = story.Won, Taken = taken, Parts = parts, Lost = lost, Stolen = carriedOff }, Fights = state.Fights + (story.Fallen.Count > 0 ? 1 : 0), Fresh = after.Spoils?.Items.Select(i => i.Id).ToArray() }).In(Take(after, taken, Array.Empty<Item>()));
    }

    /// <summary>Whoever goes for good takes along what it bears. What the player put on a back goes with the bodies.</summary>
    public RunState Heard(RunState run, StackChange change)
    {
        if (BandState.Of(run) is not { } state) return run;
        var hand = new Dictionary<string, Pack>(state.ByHand, StringComparer.Ordinal);
        var mine = (hand.GetValueOrDefault(change.Stack) ?? Packs.Empty).Part(change.Bodies, change.Of);
        void Move(string stack, Pack pack) => hand[stack] = pack;
        switch (change.Kind)
        {
            case StackChange.Split or StackChange.Joined when change.To is { } to:
                Move(change.Stack, hand.GetValueOrDefault(change.Stack, Packs.Empty).Minus(mine));
                Move(to, hand.GetValueOrDefault(to, Packs.Empty).Plus(mine));
                return (state with { ByHand = hand }).In(run);
            case StackChange.Left when state.Backs.GetValueOrDefault(change.Stack) is { } burden:
                (run, var gone) = Give(run, burden.Pack.Part(change.Bodies, change.Of));
                var last = state.Last ?? Brought.Nothing;
                return (state with { Backs = state.Backs.Where(b => b.Key != change.Stack || change.Bodies < change.Of).ToDictionary(b => b.Key, b => b.Value), Last = last with { Gone = last.Gone.Concat(gone).ToArray() } }).In(run);
            default: return run;
        }
    }

    // ---- what the player does

    /// <summary>Moves something by hand: from one back to another, to the ground, or from it. All of its kind then stays where it is.</summary>
    /// <param name="what">A good, or a piece of spare gear.</param>
    public RunStep Move(RunState run, string what, int n, string from, string to)
    {
        if (run.Battle is not null) return No(run, "Finish the battle first.");
        var state = BandState.Of(run) ?? BandState.New;
        foreach (var place in new[] { from, to })
            if (place != Ground && !state.Backs.ContainsKey(place)) return No(run, "There is nobody of that name in the line.");
        if (from == to) return No(run, "It is there already.");
        var there = from == Ground ? state.Ground.Where(h => h.Id == what).Sum(h => h.N) : state.Backs[from].Pack.GetValueOrDefault(what);
        if (there == 0) return No(run, "There is none of it there.");
        if (n < 1 || n > there) return No(run, there == 1 ? "There is only one." : $"Move from 1 to {there}.");

        var now = state.Backs.ToDictionary(b => b.Key, b => b.Value.Pack.GetValueOrDefault(what));
        if (from == Ground) (run, state) = PickUp(run, state, what, n, _ => true); else now[from] -= n;
        if (to == Ground)
        {
            (run, var down) = Give(run, Packs.Of(new[] { (what, n) }));
            state = state with { Ground = Lay(state, down) };
        }
        else
        {
            now[to] += n;
            // Only what was put there by hand is in the way; the rest makes room.
            var wares = Wares(state, run.Goods.Keys, run.Bag);
            var back = BackOf(to, Marching(_rules, run).First(b => b.Id == to), wares.Values);
            var fits = back.Fits(what, back.Used((state.ByHand.GetValueOrDefault(to) ?? Packs.Empty).Minus(Packs.Of(new[] { (what, int.MaxValue) }))), 100) - (now[to] - n);
            if (fits < n) return No(run, fits <= 0 ? "No more of it fits there." : $"Only {fits} more of it {(fits == 1 ? "fits" : "fit")} there.");
        }
        state = state with { Ground = Lay(state with { Ground = state.Ground.Where(h => h.Id != what).ToArray() }, state.Ground.Where(h => h.Id == what).Select(h => h with { ByHand = true })) };
        var hand = state.Backs.Keys.ToDictionary(id => id, id => (state.ByHand.GetValueOrDefault(id) ?? Packs.Empty).Minus(Packs.Of(new[] { (what, int.MaxValue) })).Plus(Packs.Of(new[] { (what, now[id]) })));
        return Done((state with { ByHand = hand }).In(run));
    }

    /// <summary>Forgets what was put anywhere by hand, on the ground too, and packs from the start.</summary>
    public RunStep Auto(RunState run)
    {
        if (run.Battle is not null) return No(run, "Finish the battle first.");
        var state = BandState.Of(run) ?? BandState.New;
        run = Take(run, Packs.Of(state.Ground.Where(h => h.Item is null).Select(h => (h.Id, h.N))), state.Ground.Select(h => h.Item).OfType<Item>());
        return Done((state with { Ground = Array.Empty<Heap>(), ByHand = BandState.New.ByHand }).In(run));
    }

    /// <summary>A fight of a save, whose packs are no longer text from here on.</summary>
    internal Fight Read(Fight f)
    {
        Foe Known(Foe foe) => foe.Kept?.Of<Burden>(BandPart.Name) is { } burden && T.Levels[burden.Level] is not null ? foe with { Kept = foe.Kept.With(BandPart.Name, burden) } : foe;
        return f with { Foes = f.Foes.Select(Known).ToArray(), Late = f.Late is { } late ? late with { Foe = Known(late.Foe) } : null };
    }

    /// <summary>A save was opened: every name in it must still mean something, and from here on it is no longer text.</summary>
    public RunState Opened(RunState run)
    {
        if (run.Offers.Count > 0) run = run with { Offers = run.Offers.Select(o => o with { Fight = Read(o.Fight) }).ToArray() };
        if (BandState.Of(run) is not { } state) return run;
        foreach (var b in state.Backs.Values) _ = T.Levels[b.Level];
        foreach (var h in state.Ground.Where(h => h.Item is null)) _ = C.Goods[h.Id];
        foreach (var i in state.Ground.Select(h => h.Item).Concat(state.Peddler?.Gear ?? Array.Empty<Item>()).OfType<Item>()) _ = C.Bases[i.Base];
        if (state.Peddler is { } p)
        {
            foreach (var g in p.Craves.Concat(p.Enough)) _ = C.Goods[g];
            foreach (var h in p.People ?? Array.Empty<Hire>()) _ = C.Species[h.Species];
        }
        return state.In(run);
    }
}
