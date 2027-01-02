using Keepverse.Actor;
using Keepverse.Rpg;

namespace Keepverse.Band;

/// <param name="Takes">What it takes from this one, in words; nothing when it costs nothing.</param>
public sealed record LevelView(string Id, string Name, int UpTo, IReadOnlyList<string> Takes);
/// <param name="Has">What all bodies hold together.</param>
public sealed record RoomView(decimal Used, decimal Has);
/// <param name="ByHand">So many of them because the player put them there.</param>
/// <param name="Gear">A piece of spare gear, not a good.</param>
public sealed record CarriedView(string Id, string Name, int N, int ByHand, bool Gear);
/// <param name="Id">"hero", or the id of a commander or a stack.</param>
/// <param name="Kind">The species.</param>
/// <param name="Named">It is one person, not a stack.</param>
/// <param name="Lent">So many more go into a fight, because something worn lends them, and they carry as well; less than nothing for those it sends home.</param>
/// <param name="Share">Percent full: of its load or its slots, whichever is more.</param>
/// <param name="Next">The level it comes to after this one; none at the last.</param>
/// <param name="Pools">What one of its bodies has left of what it spends.</param>
/// <param name="Eats">Rations all its bodies need in a day, of food, and <paramref name="Drinks"/> of water.</param>
public sealed record BackView(string Id, string Kind, string Name, bool Named, int Bodies, int Lent, int Share, LevelView Level, LevelView? Next, RoomView Load, RoomView Slots, IReadOnlyList<CarriedView> Pack, IReadOnlyList<PoolView> Pools, decimal Eats, decimal Drinks);

/// <param name="Each">How many of it one of its bodies holds when full.</param>
public sealed record HolderView(string Back, string Name, decimal Each);
/// <summary>Somebody in the camp waits for this good.</summary>
/// <param name="N">So many of it are promised.</param>
/// <param name="Short">So many of those are still needed.</param>
/// <param name="Days">Days until the first of those who wait stops.</param>
public sealed record PromiseView(int N, int Short, int Days);

/// <summary>Something that can be carried: a good, had or not, or a piece of spare gear.</summary>
/// <param name="N">On backs now.</param>
/// <param name="Best">Everyone in the line, whoever holds most of it first.</param>
/// <param name="Item">None for a good.</param>
public sealed record WareView(string Id, string Name, string Text, int N, int Weight, int PerSlot, IReadOnlyList<string> Tags, IReadOnlyList<HolderView> Best, ItemView? Item, PromiseView? Promise = null);

/// <param name="Item">The piece itself, when it is gear, also when it is the band's no longer.</param>
public sealed record ThingView(string Id, string Name, int N, ItemView? Item = null);
/// <param name="From">"spoils" of the last fight, or "yours" before.</param>
/// <param name="ByHand">The player put it there, so it stays. Anything else is picked up as soon as there is room.</param>
public sealed record LyingView(string Id, string Name, int N, string From, bool ByHand, bool Gear, ItemView? Item = null);
/// <param name="Taken">From the backs of the beaten.</param>
/// <param name="Parts">From their bodies.</param>
/// <param name="Stolen">Carried off by an enemy, whoever won.</param>
/// <param name="Lost">Left behind on a field that was lost.</param>
/// <param name="Gone">With those who left.</param>
public sealed record BroughtView(bool Won, IReadOnlyList<ThingView> Taken, IReadOnlyList<ThingView> Parts, IReadOnlyList<ThingView> Stolen, IReadOnlyList<ThingView> Lost, IReadOnlyList<ThingView> Gone);

/// <param name="Fights">That must end before they come; 0 while they are here.</param>
/// <param name="Craves">Goods they give most for.</param>
/// <param name="Enough">Goods they give little for.</param>
/// <param name="Step">After so many units of one good, they give less for the next.</param>
public sealed record PeddlerView(string Name, int Fights, IReadOnlyList<GoodName> Craves, IReadOnlyList<GoodName> Enough, int Step);
public sealed record GoodName(string Id, string Name);

/// <param name="Nights">After so many it is not there any more.</param>
public sealed record SpoilsView(string Id, string Name, int N, int Nights);
/// <summary>What is always in sight: how long food and water last, and how fresh they are.</summary>
/// <param name="Food">Days until the first on which they go short, with the little they find wherever they are.</param>
/// <param name="Water">The same away from any water.</param>
/// <param name="Eats">Rations all who march need in a day, of food, and <paramref name="Drinks"/> of water.</param>
/// <param name="Fresh">Percent that the weariest has left of what marching takes.</param>
/// <param name="Weariest">Who that is.</param>
/// <param name="Fed">Percent that the hungriest has left.</param>
/// <param name="Soon">Food that does not keep, what goes bad first before the rest.</param>
/// <param name="Spoilt">What went bad in the last night, or in all those that went by at once.</param>
public sealed record StoresView(decimal Food, decimal Water, decimal Eats, decimal Drinks, int Fresh, string Weariest, int Fed, IReadOnlyList<SpoilsView> Soon, IReadOnlyList<ThingView> Spoilt);

/// <summary>The line of march: who carries what, and what it costs them.</summary>
/// <param name="Peddler">Who is here, or comes next.</param>
/// <param name="After">Who comes after the one who is here; none while nobody is.</param>
public sealed record BurdenView(IReadOnlyList<BackView> Line, IReadOnlyList<WareView> Goods, IReadOnlyList<WareView> Gear, IReadOnlyList<LyingView> Ground, IReadOnlyList<LevelView> Levels, BroughtView? Last, PeddlerView Peddler, PeddlerView? After, StoresView Stores);

/// <param name="All">It is all there is of it.</param>
public sealed record PayView(string Id, string Name, int N, bool All);
/// <param name="Ways">What they would take for it, each way in full: a few that can be paid out of what is carried, and none when nothing can.</param>
/// <param name="Changes">What wearing it would change.</param>
public sealed record ForSaleView(ItemView Item, IReadOnlyList<IReadOnlyList<PayView>> Ways, IReadOnlyList<ChangeView> Changes);
/// <param name="Ways">The same, for one of them.</param>
public sealed record PeopleView(string Kind, string Name, string Text, int Bodies, IReadOnlyList<IReadOnlyList<PayView>> Ways);
/// <param name="Days">How many days all of it would feed the band, or keep it in water once it is filled.</param>
/// <param name="Ways">The same, for one of it.</param>
public sealed record FoodView(string Id, string Name, string Text, int N, decimal Days, IReadOnlyList<IReadOnlyList<PayView>> Ways);
/// <param name="Why">Of "craved", "enough" and "tiring"; nothing when it is a good like any other.</param>
/// <param name="Share">How much they give for the next unit, as percent of the best thing that is carried.</param>
/// <param name="Given">Units they took already.</param>
/// <param name="Until">Units left before they give less.</param>
public sealed record YoursView(string Id, string Name, int Have, IReadOnlyList<string> Why, int Share, int Given, int Until, PromiseView? Promise = null);
/// <param name="Share">As of a good.</param>
public sealed record SpareView(ItemView Item, int Share);
/// <param name="After">Who comes after the one who is here; none while nobody is.</param>
/// <param name="Here">They are in camp now. What you carry has its price before that too.</param>
/// <param name="Food">What they sell of what everybody needs.</param>
public sealed record MarketView(PeddlerView Peddler, PeddlerView? After, bool Here, IReadOnlyList<ForSaleView> Gear, IReadOnlyList<PeopleView> People, IReadOnlyList<FoodView> Food, IReadOnlyList<YoursView> Yours, IReadOnlyList<SpareView> Spare);

/// <param name="Why">Of "craved", "enough" and "tiring": the last when they give less for some of them than for the first.</param>
/// <param name="Promise">It is promised to somebody. Of what is given, only when fewer than that would be left.</param>
public sealed record LineView(string Id, string Name, int N, IReadOnlyList<string> Why, PromiseView? Promise = null);
/// <param name="Add">The least to add from what you carry.</param>
/// <param name="Back">The most to take back while the scale still holds.</param>
public sealed record EvenView(IReadOnlyList<ThingView> Add, IReadOnlyList<ThingView> Back);
/// <param name="Stand">"far" off, "nearly", "level", or "over" when they would agree and some of it could stay.</param>
/// <param name="Tips">How far and to which side, in percent of the heavier one: less than nothing to theirs, more to yours.</param>
/// <param name="Even">None when nothing has to change, or nothing would help.</param>
/// <param name="Ground">What would lie there afterwards.</param>
public sealed record ScaleView(IReadOnlyList<LineView> Give, IReadOnlyList<LineView> Take, string Stand, int Tips, EvenView? Even, IReadOnlyList<LyingView> Ground)
{
    /// <summary>They would agree.</summary>
    public bool Level => Stand is "level" or "over";
}
/// <summary>A barter before it is made: the scale, and both pages as they would be.</summary>
public sealed record BarterView(ScaleView Scale, MarketView Market, BurdenView Burden);

/// <summary>All backs taken together, as if they were one.</summary>
public sealed record WholeView(int Share, LevelView Level);
/// <summary>What the people of one contract carry, and what it would make of the band.</summary>
/// <param name="Goods">Each with how the peddler would take it on top of what is carried already.</param>
/// <param name="Share">What they would give for all of it, as percent of the best of the contracts.</param>
/// <param name="Line">Everyone with all of it packed.</param>
/// <param name="Left">What would stay behind, of this or of the band's own.</param>
/// <param name="Home">How they would come home with all of it, if the fight itself cost nothing.</param>
public sealed record HaulView(string Contract, IReadOnlyList<LineView> Goods, int Share, IReadOnlyList<BackView> Line, WholeView Band, IReadOnlyList<ThingView> Left, StoresView Home);
/// <summary>What there is to win on the board, for whoever draws the contracts to lay beside them.</summary>
/// <param name="Peddler">Who is there next once a contract is taken: whoever is here now goes when the fight begins.</param>
/// <param name="Band">As it is now.</param>
public sealed record HaulsView(PeddlerView Peddler, WholeView Band, IReadOnlyList<LevelView> Levels, IReadOnlyList<HaulView> Contracts, StoresView Stores);

/// <summary>Every page of the band, read from a run.</summary>
internal sealed class BandPages
{
    readonly BandPart _part;
    readonly Burdens _burdens;
    readonly Peddlers _peddlers;
    readonly Nights _nights;
    readonly GameTable _table;

    public BandPages(BandPart part, GameTable table, Burdens burdens, Peddlers peddlers, Nights nights) => (_part, _table, _burdens, _peddlers, _nights) = (part, table, burdens, peddlers, nights);

    RpgContent C => _table.Rules.Content;
    BandTuning T => _part.Tuning;

    (RunState Run, BandState State) Of(RunState run) => _burdens.Tidied(run) is var right ? (right, BandState.Of(right)!) : default;

    string NameOf(RunState run, string id, int n) => C.Goods.Find(id)?.Called(n) ?? (run.Bag.FirstOrDefault(i => i.Id == id) is { } item ? NameOf(run, item) : id);
    ItemView? LookOf(RunState run, Heap h) => h.Item is { } item ? _table.Look(run, item) : null;
    string NameOf(RunState run, Item item) => _table.Look(run, item).Name;

    public BurdenView Burden(RunState given)
    {
        var (run, state) = Of(given);
        var items = run.Bag.DistinctBy(i => i.Id).Select(i => (Item: i, View: _table.Look(run, i))).ToArray();
        var names = items.ToDictionary(i => i.Item.Id, i => i.View.Name, StringComparer.Ordinal);
        var (goods, gear) = (C.Goods.All.Select(g => (Ware: Burdens.WareOf(g), g.Text, Item: (ItemView?)null)).ToArray(), items.Select(i => (Ware: _burdens.WareOf(i.Item, state), Text: C.Bases[i.Item.Base].Text, Item: (ItemView?)i.View)).ToArray());
        var wares = goods.Concat(gear).Select(x => x.Ware).ToArray();
        string Name(string id) => names.GetValueOrDefault(id) ?? C.Goods[id].Name;
        var (line, promised) = (Backs(run, wares), _peddlers.Promised(run));
        WareView Ware(Ware w, string text, ItemView? item) => new(w.Id, Name(w.Id), text, state.Backs.Values.Sum(b => b.Pack.GetValueOrDefault(w.Id)), w.Weight, w.PerSlot, w.Tags.Tags,
            line.OrderByDescending(x => x.Back.Each(w.Id)).Select(x => new HolderView(x.Back.Id, x.Build.Name, Math.Round(x.Back.Each(w.Id) / 1000m, 1))).ToArray(), item, Promise(promised, w.Id, run.Goods.GetValueOrDefault(w.Id)));

        return new(Line(run, state, line, names), goods.Select(g => Ware(g.Ware, g.Text, g.Item)).ToArray(), gear.Select(g => Ware(g.Ware, g.Text, g.Item)).ToArray(),
            Lying(run, state), Levels(), state.Last is { } last ? Brought(run, last) : null, Peddler(run, state), After(run, state), Stores(run, state));
    }

    (Build Build, Back Back)[] Backs(RunState run, IReadOnlyList<Ware> wares) => Burdens.Marching(_table.Rules, run).Select(b => (b, _burdens.BackOf(b.Id!, b, wares))).ToArray();

    /// <param name="gear">What each piece of spare gear is called.</param>
    IReadOnlyList<BackView> Line(RunState run, BandState state, IEnumerable<(Build Build, Back Back)> line, IReadOnlyDictionary<string, string> gear) => line.Select(x =>
    {
        var (b, back, bare) = (x.Build, x.Back, _table.Rules.StatsWithout(x.Build, BandPart.Name));
        var (burden, hand) = (state.Backs.GetValueOrDefault(back.Id) ?? new Burden(T.Levels.All[0].Id, 0, Packs.Empty), state.ByHand.GetValueOrDefault(back.Id));
        var (used, at, bodies) = (back.Used(burden.Pack), T.Levels[burden.Level], run.Stacks.FirstOrDefault(s => s.Id == back.Id)?.Bodies ?? back.Bodies);
        var next = T.Levels.All.FirstOrDefault(l => l.UpTo > at.UpTo);
        return new BackView(back.Id, b.Species, b.Unique || bodies != 1 ? b.Name : C.Species[b.Species].One, b.Unique, bodies, back.Bodies - bodies, burden.Share, Level(at, bare), next is null ? null : Level(next, bare),
            new(used.Weight / (decimal)Bulk.Hundredths, back.Has.Weight / (decimal)Bulk.Hundredths), new(Math.Round(used.Room / (decimal)Bulk.Slot, 2), Math.Round(back.Has.Room / (decimal)Bulk.Slot, 2)),
            burden.Pack.Select(p => new CarriedView(p.Key, gear.GetValueOrDefault(p.Key) ?? C.Goods[p.Key].Called(p.Value), p.Value, hand?.GetValueOrDefault(p.Key) ?? 0, gear.ContainsKey(p.Key))).ToArray(), PoolPart.View(C, b.Known),
            Rations((long)bodies * bare.Amount(BandPart.Eats)), Rations((long)bodies * bare.Amount(BandPart.Drinks)));
    }).ToArray();

    static decimal Rations(long hundredths) => hundredths / (decimal)Larder.Ration;

    WholeView Whole(BandState state, IEnumerable<(Build Build, Back Back)> line) =>
        Back.Share(line.Select(x => (x.Back, state.Backs.GetValueOrDefault(x.Back.Id)?.Pack ?? Packs.Empty)).ToArray()) is var share ? new(share, Level(T.At(share), null)) : null!;

    /// <summary>For every contract on the board, what its people carry, what that would fetch, and the band with all of it on.</summary>
    public HaulsView Hauls(RunState given)
    {
        var (run, state) = Of(given);
        var (names, away) = (run.Bag.DistinctBy(i => i.Id).ToDictionary(i => i.Id, i => NameOf(run, i), StringComparer.Ordinal), _burdens.SetOut(run, state));
        var (p, promised) = (away.Peddler!, _peddlers.Promised(run));
        (Build Build, Back Back)[] Laden(RunState at, BandState s) => Backs(at, at.Goods.Keys.Select(g => Burdens.WareOf(C.Goods[g])).Concat(at.Bag.DistinctBy(i => i.Id).Select(i => _burdens.WareOf(i, s))).ToArray());
        int Had(string good) => run.Goods.GetValueOrDefault(good);
        var brings = run.Offers.ToDictionary(o => o.Id, o => Burdens.Carried(o.Fight).Sum(g => _peddlers.Worth(p, g.Key, g.Value, Had(g.Key))));
        HaulView Haul(Offer o)
        {
            var goods = Burdens.Carried(o.Fight);
            var after = _burdens.Bringing(run, state, goods);
            var then = BandState.Of(after)!;
            var line = Laden(after, then);
            return new(o.Id, goods.Select(g => Good(p, g.Key, g.Value, Had(g.Key)) with { Promise = Promise(promised, g.Key, Had(g.Key)) }).ToArray(), brings[o.Id].Share(brings.Values.Max()), Line(after, then, line, names), Whole(then, line),
                then.Ground.Select(h => new ThingView(h.Id, NameOf(run, h.Id, h.N), h.N)).ToArray(), Of(_table.Foreseen(after, NightSpent.Contract)) is var home ? Stores(home.Run, home.State) : null!);
        }
        return new(Peddler(run, away), Whole(state, Laden(run, state)), Levels(), run.Offers.Select(Haul).ToArray(), Stores(run, state));
    }

    internal StoresView Stores(RunState run, BandState state)
    {
        var leaders = run.Leaders(_table.Rules);
        var line = leaders.Concat(run.March(_table.Rules, leaders)).ToArray();
        (int Percent, string Who) Least(NeedTuning need) => line.Select(b => (Percent: b.Known.Of<Fills>(PoolPart.Name)?.By.GetValueOrDefault(need.Pool) is { Most: > 0 } f ? 100 * f.Left / f.Most : 100, b.Name)).MinBy(x => x.Percent);
        var (larder, weary) = (state.Larder ?? Larder.Empty, Least(T.Water));
        var (food, water, eats, drinks) = _nights.Lasts(run, state);
        return new(food, water, Rations(eats), Rations(drinks), weary.Percent, weary.Who, Least(T.Food).Percent,
            larder.Ages.SelectMany(a => a.Value.Select((n, age) => new SpoilsView(a.Key, C.Goods[a.Key].Called(n), n, a.Value.Count - age))).Where(x => x.N > 0).OrderBy(x => x.Nights).ToArray(), larder.Spoilt.Select(x => new ThingView(x.Key, C.Goods[x.Key].Called(x.Value), x.Value)).ToArray());
    }

    /// <param name="after">So many others of it that they take first.</param>
    LineView Good(Peddler p, string id, int n, int after = 0) => new(id, C.Goods[id].Called(n), n, _peddlers.Why(p, id, n, after));

    /// <param name="have">How many of it are, or would be, the band's.</param>
    static PromiseView? Promise(IReadOnlyDictionary<string, (int N, int Days)> promised, string good, int have) =>
        promised.TryGetValue(good, out var p) ? new(p.N, Math.Max(0, p.N - have), p.Days) : null;

    IReadOnlyList<LevelView> Levels() => T.Levels.All.Select(l => Level(l, null)).ToArray();

    /// <summary>Who bears most of what it can, and what that is to anybody.</summary>
    internal (int Share, LevelView Level) Heaviest(BandState state) => state.Backs.Values.DefaultIfEmpty(new(T.Levels.All[0].Id, 0, Packs.Empty)).MaxBy(b => b.Share) is { } most ? (most.Share, Level(T.Levels[most.Level], null)) : default;

    /// <param name="bare">Whom it would weigh on; none for what the level does to anyone.</param>
    LevelView Level(BurdenLevel level, Stats? bare) => new(level.Id, level.Name, level.UpTo, level.Gifts.Select(g => Says(g, bare)).OfType<string>().ToArray());

    /// <summary>What a gift of a level takes, or nothing when this one never had it.</summary>
    string? Says(Contribution gift, Stats? bare) => gift.Gives switch
    {
        Gift.Number { Op: Op.More, Amount: <= -100 } n => bare is null || Burdens.Robs(gift, bare) ? $"no {C.NameOf(n.Channel).ToLowerInvariant()}" : null,
        Gift.Number n => GiftText.NumberText(C, n.Channel, n.Op, n.Amount, n.For),
        Gift.Tag { Value: "Grounded" } => bare is null || Burdens.Robs(gift, bare) ? "cannot fly" : null,
        _ => null,
    };

    IReadOnlyList<LyingView> Lying(RunState run, BandState state) => state.Ground.Select(h => new LyingView(h.Id, h.Item is { } i ? NameOf(run, i) : C.Goods[h.Id].Called(h.N), h.N, h.From!, h.ByHand, h.Item is not null, LookOf(run, h))).ToArray();

    BroughtView Brought(RunState run, Brought b)
    {
        IReadOnlyList<ThingView> Goods(Pack pack) => pack.Select(x => new ThingView(x.Key, C.Goods[x.Key].Called(x.Value), x.Value)).ToArray();
        IReadOnlyList<ThingView> Heaps(IReadOnlyList<Heap> all) => all.Select(h => new ThingView(h.Id, h.Item is { } i ? NameOf(run, i) : C.Goods[h.Id].Called(h.N), h.N, LookOf(run, h))).ToArray();
        return new(b.Won, Goods(b.Taken), Goods(b.Parts), Heaps(b.Stolen ?? Array.Empty<Heap>()), Heaps(b.Lost), Heaps(b.Gone));
    }

    PeddlerView Peddler(RunState run, BandState state) => Peddler(state, _peddlers.Here(run, state));

    PeddlerView Peddler(BandState state, bool here)
    {
        var (p, t) = (state.Peddler!, T.Peddler);
        IReadOnlyList<GoodName> Names(IReadOnlyList<string> ids) => ids.Select(id => new GoodName(id, C.Goods[id].Name)).ToArray();
        return new(p.Name, here ? 0 : Math.Max(0, t.Every - state.Fights), Names(p.Craves), Names(p.Enough), p.Step);
    }

    /// <summary>How long so many of it last all who march.</summary>
    decimal DaysOf(RunState run, GoodEntry good, int n) => good.Feeds > 0 ? Days(run, Nights.Food, (long)n * good.Feeds * Larder.Ration) : Days(run, Nights.Water, (long)n * C.Goods[good.Holds ?? good.Id].Waters * Larder.Ration);
    decimal Days(RunState run, Want want, long stock) => Nights.Needs(_table.Rules, run, want) is var needs and > 0 ? Math.Floor(10m * stock / needs) / 10 : 0;

    PeddlerView? After(RunState run, BandState state) => _peddlers.Here(run, state) ? Peddler(_peddlers.Left(run, state), here: false) : null;

    public MarketView Market(RunState given)
    {
        var (run, state) = Of(given);
        var (p, promised) = (state.Peddler!, _peddlers.Promised(run));
        // Against the best thing that is carried, a good or a piece of gear, everything else has its place.
        var best = run.Goods.Keys.Select(g => _peddlers.Next(p, g, Given(g))).Concat(run.Bag.Select(i => _peddlers.Worth(p, i))).DefaultIfEmpty().Max();
        return new(Peddler(run, state), After(run, state), _peddlers.Here(run, state), (p.Gear ?? Array.Empty<Item>()).Select(i => new ForSaleView(_table.Look(run, i), Ways(_peddlers.Asks(i)), _table.Wearing(run, i))).ToArray(),
            (p.People ?? Array.Empty<Hire>()).Select(h => (h.Bodies, Kind: C.Species[h.Species])).Select(h => new PeopleView(h.Kind.Id, h.Bodies == 1 ? h.Kind.One : h.Kind.Name, h.Kind.Text, h.Bodies, Ways(_peddlers.Asks(h.Kind.Id)))).ToArray(),
            (p.Food ?? Packs.Empty).Select(f => (Good: C.Goods[f.Key], N: f.Value)).Select(f => new FoodView(f.Good.Id, f.Good.Called(f.N), f.Good.Text, f.N, DaysOf(run, f.Good, f.N), Ways(_peddlers.Asks(f.Good)))).ToArray(),
            run.Goods.Where(g => !C.Goods[g.Key].Common).Select(g => Yours(g.Key, g.Value)).ToArray(), run.Bag.Select(i => new SpareView(_table.Look(run, i), _peddlers.Worth(p, i).Share(best))).ToArray());

        int Given(string good) => p.Given.GetValueOrDefault(good);
        YoursView Yours(string good, int have) => new(good, C.Goods[good].Called(have), have, _peddlers.Why(p, good, 1), _peddlers.Next(p, good, Given(good)).Share(best), Given(good), p.Step - Given(good) % p.Step, Promise(promised, good, have));
        IReadOnlyList<IReadOnlyList<PayView>> Ways(Amount asks) => _peddlers.Ways(run, state, asks)
            .Select(way => (IReadOnlyList<PayView>)way.Select(x => new PayView(x.Key, NameOf(run, x.Key, x.Value), x.Value, run.Goods.GetValueOrDefault(x.Key) == x.Value)).ToArray()).ToArray();
    }

    /// <summary>From so many percent of what they ask, the two sides are nearly level.</summary>
    const int Nearly = 75;

    /// <summary>The scale with this on it, level or not. Null when it is no barter at all, whatever the scale says.</summary>
    public BarterView? Barter(RunState given, Deal d)
    {
        var (run, state) = Of(given);
        if (_peddlers.Refuse(run, state, d) is not null) return null;
        var p = state.Peddler!;
        var none = Array.Empty<string>();
        var promised = _peddlers.Promised(run);
        // Laid on by hand: whoever would break their word by it is told before the handshake.
        var give = d.Goods.Select(g => Good(p, g.Key, g.Value) with { Promise = Promise(promised, g.Key, run.Goods.GetValueOrDefault(g.Key) - g.Value) is { Short: > 0 } owed ? owed : null }).Concat(d.Items.Select(id => run.Bag.First(i => i.Id == id)).Select(i => new LineView(i.Id, NameOf(run, i), 1, none))).ToArray();
        var take = d.Buys.Select(id => p.Gear!.First(i => i.Id == id)).Select(i => new LineView(i.Id, NameOf(run, i), 1, none))
            .Concat(d.Food.Select(f => new LineView(f.Key, C.Goods[f.Key].Called(f.Value), f.Value, none)))
            .Concat(d.Bodies.Select(b => new LineView(b.Key, b.Value == 1 ? C.Species[b.Key].One : C.Species[b.Key].Name, b.Value, none))).ToArray();
        var (gives, asks) = (_peddlers.Gives(run, p, d), _peddlers.Asks(p, d));
        IReadOnlyList<ThingView> Things(Pack pack) => pack.Select(x => new ThingView(x.Key, NameOf(run, x.Key, x.Value), x.Value)).ToArray();
        var even = _peddlers.Even(run, state, _peddlers.Left(run, state).Peddler!, d) is { } e ? new EvenView(Things(e.Add), Things(e.Back)) : null;
        var after = _burdens.Tidied(_peddlers.Bartered(run, state, d).Run);
        var burden = Burden(after);
        var (stand, tips) = gives >= asks ? (even?.Back.Count > 0 ? "over" : "level", (gives - asks).Share(gives)) : (gives < asks.Percent(Nearly) ? "far" : "nearly", -(asks - gives).Share(asks));
        return new(new(give, take, stand, tips, even, burden.Ground), Market(after), burden);
    }
}
