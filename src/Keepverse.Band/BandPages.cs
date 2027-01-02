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
/// <param name="Share">Percent full: of its load or its slots, whichever is more.</param>
/// <param name="Next">The level it comes to after this one; none at the last.</param>
public sealed record BackView(string Id, string Kind, string Name, bool Named, int Bodies, int Share, LevelView Level, LevelView? Next, RoomView Load, RoomView Slots, IReadOnlyList<CarriedView> Pack);

/// <param name="Each">How many of it one of its bodies holds when full.</param>
public sealed record HolderView(string Back, string Name, decimal Each);
/// <summary>Something that can be carried: a good, had or not, or a piece of spare gear.</summary>
/// <param name="N">On backs now.</param>
/// <param name="Worth">Of a good, to somebody who neither craves it nor has enough; of a spare piece, what a peddler gives for it.</param>
/// <param name="Best">Everyone in the line, whoever holds most of it first.</param>
/// <param name="Item">None for a good.</param>
public sealed record WareView(string Id, string Name, string Text, int N, int Weight, int PerSlot, decimal Worth, IReadOnlyList<string> Tags, IReadOnlyList<HolderView> Best, ItemView? Item);

/// <param name="Item">The piece itself, when it is gear, also when it is the band's no longer.</param>
public sealed record ThingView(string Id, string Name, int N, ItemView? Item = null);
/// <param name="From">"spoils" of the last fight, or "yours" before.</param>
/// <param name="ByHand">The player put it there, so it stays. Anything else is picked up as soon as there is room.</param>
public sealed record LyingView(string Id, string Name, int N, string From, bool ByHand, bool Gear, ItemView? Item = null);
/// <param name="Taken">From the backs of the beaten.</param>
/// <param name="Parts">From their bodies.</param>
/// <param name="Lost">On the field: spoiled, or left there.</param>
/// <param name="Gone">With those who left.</param>
public sealed record BroughtView(bool Won, IReadOnlyList<ThingView> Taken, IReadOnlyList<ThingView> Parts, IReadOnlyList<ThingView> Lost, IReadOnlyList<ThingView> Gone);

/// <param name="Fights">That must end before they come; 0 while they are here.</param>
/// <param name="Craves">Goods they give <paramref name="Craved"/> percent for.</param>
/// <param name="Enough">Goods they give only <paramref name="Had"/> percent for.</param>
/// <param name="Step">After so many units of one good, they give a tenth less for the next.</param>
public sealed record PeddlerView(string Name, int Fights, IReadOnlyList<GoodName> Craves, int Craved, IReadOnlyList<GoodName> Enough, int Had, int Step);
public sealed record GoodName(string Id, string Name);

/// <summary>The line of march: who carries what, and what it costs them.</summary>
public sealed record BurdenView(IReadOnlyList<BackView> Line, IReadOnlyList<WareView> Goods, IReadOnlyList<WareView> Gear, IReadOnlyList<LyingView> Ground, IReadOnlyList<LevelView> Levels, BroughtView? Last, PeddlerView Peddler);

/// <param name="Changes">What wearing it would change.</param>
public sealed record ForSaleView(ItemView Item, decimal Asks, IReadOnlyList<ChangeView> Changes);
/// <param name="Asks">For one of them.</param>
public sealed record PeopleView(string Kind, string Name, string Text, int Bodies, decimal Asks);
/// <param name="Want">Percent of its worth they give at first.</param>
/// <param name="Why">"craved", "enough" or "plain".</param>
/// <param name="Next">For the next unit.</param>
/// <param name="Given">Units they took already.</param>
/// <param name="Until">Units left before they give less.</param>
public sealed record YoursView(string Id, string Name, int Have, int Want, string Why, decimal Next, int Given, int Until);
/// <param name="Worth">What they give for it.</param>
public sealed record SpareView(ItemView Item, decimal Worth);
/// <param name="Here">They are in camp now. What you carry has its price before that too.</param>
public sealed record MarketView(PeddlerView Peddler, bool Here, IReadOnlyList<ForSaleView> Gear, IReadOnlyList<PeopleView> People, IReadOnlyList<YoursView> Yours, IReadOnlyList<SpareView> Spare);

/// <param name="Why">Of "craved", "enough", "tiring": the last when some of them were worth less than the first.</param>
public sealed record LineView(string Id, string Name, int N, decimal Worth, IReadOnlyList<string> Why);
/// <param name="Add">The least to add from what you carry.</param>
/// <param name="Back">The most to take back while the scale still holds.</param>
public sealed record EvenView(IReadOnlyList<ThingView> Add, IReadOnlyList<ThingView> Back);
/// <param name="Level">They would agree.</param>
/// <param name="Even">None when nothing has to change, or nothing would help.</param>
/// <param name="Ground">What would lie there afterwards.</param>
public sealed record ScaleView(IReadOnlyList<LineView> Give, IReadOnlyList<LineView> Take, decimal Gives, decimal Asks, bool Level, EvenView? Even, IReadOnlyList<LyingView> Ground);
/// <summary>A barter before it is made: the scale, and both pages as they would be.</summary>
public sealed record BarterView(ScaleView Scale, MarketView Market, BurdenView Burden);

/// <summary>Both pages, read from a run.</summary>
internal sealed class BandPages
{
    readonly BandPart _part;
    readonly Burdens _burdens;
    readonly Peddlers _peddlers;
    readonly GameTable _table;

    public BandPages(BandPart part, GameTable table, Burdens burdens, Peddlers peddlers) => (_part, _table, _burdens, _peddlers) = (part, table, burdens, peddlers);

    RpgContent C => _table.Rules.Content;
    BandTuning T => _part.Tuning;

    (RunState Run, BandState State) Of(RunState run) => _burdens.Tidied(run) is var right ? (right, BandState.Of(right)!) : default;

    string NameOf(RunState run, string id) => C.Goods.Find(id)?.Name ?? (run.Bag.FirstOrDefault(i => i.Id == id) is { } item ? NameOf(run, item) : id);
    ItemView? LookOf(RunState run, Heap h) => h.Item is { } item ? _table.Look(run, item) : null;
    string NameOf(RunState run, Item item) => _table.Look(run, item).Name;

    public BurdenView Burden(RunState given)
    {
        var (run, state) = Of(given);
        var items = run.Bag.DistinctBy(i => i.Id).Select(i => (Item: i, View: _table.Look(run, i))).ToArray();
        var names = items.ToDictionary(i => i.Item.Id, i => i.View.Name, StringComparer.Ordinal);
        var (goods, gear) = (C.Goods.All.Select(g => (Ware: Burdens.WareOf(g), g.Text, Item: (ItemView?)null)).ToArray(), items.Select(i => (Ware: _burdens.WareOf(i.Item), Text: C.Bases[i.Item.Base].Text, Item: (ItemView?)i.View)).ToArray());
        var wares = goods.Concat(gear).Select(x => x.Ware).ToArray();
        string Name(string id) => names.GetValueOrDefault(id) ?? C.Goods[id].Name;
        var line = Burdens.Marching(_table.Rules, run).Select(b => (Build: b, Bare: _table.Rules.StatsWithout(b, BandPart.Name), Back: _burdens.BackOf(b.Id!, b, wares))).ToArray();

        BackView View(Build b, Stats bare, Back back)
        {
            var (burden, hand) = (state.Backs.GetValueOrDefault(back.Id) ?? new Burden(T.Levels.All[0].Id, 0, Packs.Empty), state.ByHand.GetValueOrDefault(back.Id));
            var (used, at) = (back.Used(burden.Pack), T.Levels[burden.Level]);
            var next = T.Levels.All.FirstOrDefault(l => l.UpTo > at.UpTo);
            return new(back.Id, b.Species, b.Unique || back.Bodies != 1 ? b.Name : C.Species[b.Species].One, b.Unique, back.Bodies, burden.Share, Level(at, bare), next is null ? null : Level(next, bare),
                new(used.Weight / (decimal)Bulk.Hundredths, back.Has.Weight / (decimal)Bulk.Hundredths), new(Math.Round(used.Room / (decimal)Bulk.Slot, 2), Math.Round(back.Has.Room / (decimal)Bulk.Slot, 2)),
                burden.Pack.Select(x => new CarriedView(x.Key, Name(x.Key), x.Value, hand?.GetValueOrDefault(x.Key) ?? 0, names.ContainsKey(x.Key))).ToArray());
        }
        WareView Ware(Ware w, string text, ItemView? item) => new(w.Id, Name(w.Id), text, state.Backs.Values.Sum(b => b.Pack.GetValueOrDefault(w.Id)), w.Weight, w.PerSlot, item is null ? w.Worth : Peddlers.Told(_peddlers.Worth(run.Bag.First(i => i.Id == w.Id))), w.Tags.Tags,
            line.OrderByDescending(x => x.Back.Each(w.Id)).Select(x => new HolderView(x.Back.Id, x.Build.Name, Math.Round(x.Back.Each(w.Id) / 1000m, 1))).ToArray(), item);

        return new(line.Select(x => View(x.Build, x.Bare, x.Back)).ToArray(), goods.Select(g => Ware(g.Ware, g.Text, g.Item)).ToArray(), gear.Select(g => Ware(g.Ware, g.Text, g.Item)).ToArray(),
            Lying(run, state), T.Levels.All.Select(l => Level(l, null)).ToArray(), state.Last is { } last ? Brought(run, last) : null, Peddler(state));
    }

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

    IReadOnlyList<LyingView> Lying(RunState run, BandState state) => state.Ground.Select(h => new LyingView(h.Id, h.Item is { } i ? NameOf(run, i) : C.Goods[h.Id].Name, h.N, h.From!, h.ByHand, h.Item is not null, LookOf(run, h))).ToArray();

    BroughtView Brought(RunState run, Brought b)
    {
        IReadOnlyList<ThingView> Goods(Pack pack) => pack.Select(x => new ThingView(x.Key, C.Goods[x.Key].Name, x.Value)).ToArray();
        IReadOnlyList<ThingView> Heaps(IReadOnlyList<Heap> all) => all.Select(h => new ThingView(h.Id, h.Item is { } i ? NameOf(run, i) : C.Goods[h.Id].Name, h.N, LookOf(run, h))).ToArray();
        return new(b.Won, Goods(b.Taken), Goods(b.Parts), Heaps(b.Lost), Heaps(b.Gone));
    }

    PeddlerView Peddler(BandState state)
    {
        var (p, t) = (state.Peddler!, T.Peddler);
        IReadOnlyList<GoodName> Names(IReadOnlyList<string> ids) => ids.Select(id => new GoodName(id, C.Goods[id].Name)).ToArray();
        return new(p.Name, Math.Max(0, t.Every - state.Fights), Names(p.Craves), t.Craved, Names(p.Enough), t.Enough, p.Step);
    }

    public MarketView Market(RunState given)
    {
        var (run, state) = Of(given);
        var p = state.Peddler!;
        return new(Peddler(state), _peddlers.Here(state), (p.Gear ?? Array.Empty<Item>()).Select(i => new ForSaleView(_table.Look(run, i), Peddlers.Told(_peddlers.Asks(i), up: true), _table.Wearing(run, i))).ToArray(),
            (p.People ?? Array.Empty<Hire>()).Select(h => (h.Bodies, Kind: C.Species[h.Species])).Select(h => new PeopleView(h.Kind.Id, h.Bodies == 1 ? h.Kind.One : h.Kind.Name, h.Kind.Text, h.Bodies, Peddlers.Told(_peddlers.Asks(h.Kind.Id), up: true))).ToArray(),
            run.Goods.Select(g => Yours(p, g.Key, g.Value)).ToArray(), run.Bag.Select(i => new SpareView(_table.Look(run, i), Peddlers.Told(_peddlers.Worth(i)))).ToArray());
    }

    YoursView Yours(Peddler p, string good, int have)
    {
        var (given, want) = (p.Given.GetValueOrDefault(good), _peddlers.Want(p, good));
        return new(good, C.Goods[good].Name, have, want, Why(p, good), Peddlers.Told(_peddlers.Next(p, good, given)), given, p.Step - given % p.Step);
    }

    static string Why(Peddler p, string good) => p.Craves.Contains(good) ? "craved" : p.Enough.Contains(good) ? "enough" : "plain";

    /// <summary>The scale with this on it, level or not. Null when it is no barter at all, whatever the scale says.</summary>
    public BarterView? Barter(RunState given, Deal d)
    {
        var (run, state) = Of(given);
        if (_peddlers.Refuse(run, state, d) is not null) return null;
        var p = state.Peddler!;
        LineView Good(string id, int n)
        {
            var why = new[] { Why(p, id) }.Where(w => w != "plain").ToList();
            if (_peddlers.Next(p, id, p.Given.GetValueOrDefault(id) + n - 1) < _peddlers.Next(p, id, 0)) why.Add("tiring");
            return new(id, C.Goods[id].Name, n, Peddlers.Told(_peddlers.Worth(p, id, n)), why);
        }
        var none = Array.Empty<string>();
        var give = d.Goods.Select(g => Good(g.Key, g.Value)).Concat(d.Items.Select(id => run.Bag.First(i => i.Id == id)).Select(i => new LineView(i.Id, NameOf(run, i), 1, Peddlers.Told(_peddlers.Worth(i)), none))).ToArray();
        var take = d.Buys.Select(id => p.Gear!.First(i => i.Id == id)).Select(i => new LineView(i.Id, NameOf(run, i), 1, Peddlers.Told(_peddlers.Asks(i), up: true), none))
            .Concat(d.Bodies.Select(b => new LineView(b.Key, b.Value == 1 ? C.Species[b.Key].One : C.Species[b.Key].Name, b.Value, Peddlers.Told(b.Value * _peddlers.Asks(b.Key), up: true), none))).ToArray();
        var (gives, asks) = (_peddlers.Gives(run, p, d), _peddlers.Asks(p, d));
        IReadOnlyList<ThingView> Things(Pack pack) => pack.Select(x => new ThingView(x.Key, NameOf(run, x.Key), x.Value)).ToArray();
        var even = _peddlers.Even(run, p, d) is { } e ? new EvenView(Things(e.Add), Things(e.Back)) : null;
        var after = _burdens.Tidied(_peddlers.Bartered(run, state, d).Run);
        var burden = Burden(after);
        return new(new(give, take, Peddlers.Told(gives), Peddlers.Told(asks, up: true), gives >= asks, even, burden.Ground), Market(after), burden);
    }
}
