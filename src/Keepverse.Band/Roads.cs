using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>How far along a road the band is.</summary>
/// <param name="To">The end they walk towards.</param>
/// <param name="Gone">Half days between them and the other end.</param>
/// <param name="Since">The day they set out.</param>
public sealed record Way(string Road, string To, int Gone, int Since)
{
    public static Way? Of(RunState run) => run.Out == NightSpent.Road ? run.Kept.Of<Way>(NightSpent.Road) : null;
    public RunState In(RunState run) => run with { Kept = run.Kept.With(NightSpent.Road, this) };
}

/// <param name="Arrives">They get where they want to; otherwise they are turned back, and <paramref name="Days"/> is when they are where they began.</param>
/// <param name="Stores">What they have left when they are there.</param>
/// <param name="Level">The heaviest that anybody bears on the way.</param>
/// <param name="Tired">The day on which somebody is first tired, from 1, and <paramref name="Who"/> that is; none when nobody is.</param>
/// <param name="Limps">The day on which somebody first has nothing left, and from then on they go half as far.</param>
/// <param name="Turned">The day on which half of them have nothing left and they have to turn back.</param>
/// <param name="Return">So many days they could go this way and still come back before anybody is empty or hungry.</param>
/// <param name="Lost">Who would not live to see it.</param>
public sealed record AheadView(int Days, bool Arrives, StoresView Stores, LevelView Level, int? Tired, string? Who, int? Limps, int? Turned, int Return, IReadOnlyList<string> Lost);

/// <summary>Something they may do now.</summary>
/// <param name="Order">The command that does it.</param>
/// <param name="To">The place at the end of it; where they are, for a day of rest.</param>
/// <param name="Days">How far it is, as long as nobody limps.</param>
/// <param name="No">Why it cannot be done now.</param>
/// <param name="Ahead">What it would make of them, when nothing else happens; none for what cannot be done.</param>
public sealed record ChoiceView(string Order, string Road, string? To, decimal Days, string? No, AheadView? Ahead);

/// <param name="Gone">Days behind them, and <paramref name="Left"/> ahead.</param>
/// <param name="Limps">Somebody has nothing left, so they go half as far in a day.</param>
/// <param name="Worn">Half of them have nothing left, so they can only go where it is nearest.</param>
public sealed record WayView(string Road, string From, string To, decimal Gone, decimal Left, bool Limps, bool Worn);

/// <param name="At">Where the camp stands, or stood last.</param>
/// <param name="Places">All there are. Of one that is closed nobody knows a road yet.</param>
/// <param name="Roads">All that anybody knows.</param>
/// <param name="Words">What the grounds of these roads are called.</param>
public sealed record RoadsView(int Day, PlaceKnown At, IReadOnlyList<PlaceKnown> Places, IReadOnlyList<RoadKnown> Roads, IReadOnlyDictionary<string, string> Words, WayView? Way, IReadOnlyList<ChoiceView> Choices, StoresView Stores);

/// <summary>What came of an order on the road.</summary>
/// <param name="Place">The page to look at now.</param>
/// <param name="Days">So many went by.</param>
/// <param name="Why">What ended them: "arrived", "tired", "worn", "food", "water", "over", or "day" when that was all they were asked for.</param>
/// <param name="Who">Of "tired" and "worn": somebody it is about.</param>
public sealed record RoadReport(string Place, int Days, string Why, string? Who, RoadsView Road);

/// <summary>The roads between the places the camp can stand at: how the band walks them, living out of its packs, and what it will have left at
/// the end. What a day takes is for the nights to say, and nothing is counted here again.</summary>
public sealed class RoadPart : IGamePart
{
    /// <summary>A day's way is two halves. Whoever drags somebody along makes one of them.</summary>
    const int Halves = 2, Half = 100 / Halves;

    readonly BandPart _part;
    readonly GameTable _table;
    readonly Burdens _burdens;
    readonly Nights _nights;
    readonly BandPages _pages;

    public RoadPart(BandPart part, GameTable table)
    {
        var peddlers = new Peddlers(part, table);
        (_part, _table, _burdens) = (part, table, new(part, table.Rules, peddlers));
        _pages = new(part, table, _burdens, peddlers, _nights = new(part, table, _burdens));
    }

    public string Id => NightSpent.Road;

    RpgContent C => _table.Rules.Content;
    PoolEntry Strength => C.Pools[_part.Tuning.Water.Pool];

    public IEnumerable<Page> Pages => new[] { new Page(Id, run => _table.Web(run) is null ? new(null, "There are no roads here.") : new(View(run))) };

    public IEnumerable<Command> Commands => new[]
    {
        new Command("road.take", (run, give) => Take(run, Given.Text(give, "road")))
        {
            Returns = (step, _) => Report(step), Shows = (before, _, give) => Ahead(SetOut(before, Given.Text(give, "road"))).View, Expects = (run, give) => Ahead(SetOut(run, Given.Text(give, "road"))).End,
        },
        Walks("road.on", run => Walk(run, 1)),
        Walks("road.go", run => Walk(run, int.MaxValue)),
        Walks("road.back", run => Way.Of(run) is null ? NoWay(run) : Bound(run, back: true) is { } why ? Burdens.No(run, why) : Told(Turned(run), 0, "day")),
        Walks("road.rest", run => Way.Of(run) is null ? NoWay(run) : Bound(run, back: null) is { } why ? Burdens.No(run, why) : Told(Night(run, 0, false), 1, "day")),
    };

    Command Walks(string id, Func<RunState, RunStep> what) => new(id, (run, _) => what(run)) { Returns = (step, _) => Report(step), Shows = (_, step, _) => Report(step) };

    /// <param name="Who">The id of somebody.</param>
    sealed record Stop(int Days, string Why, string? Who);
    static RunStep Told(RunState run, int days, string why, string? who = null) => Burdens.Done(run) with { Told = new[] { new Stop(days, why, who) } };
    RoadReport Report(RunStep step) => step.Told.OfType<Stop>().Single() is var s ? new(step.Run.Place, s.Days, s.Why, s.Who is { } who ? NameOf(step.Run, who) : null, View(step.Run)) : null!;

    RunStep NoWay(RunState run) => Burdens.No(run, run.At is { } at && _table.Web(run) is { } web ? $"The camp stands at {web.Place(at).Name}. Choose a road first." : "There are no roads here.");

    public RunState Opened(RunState run)
    {
        if (run.Kept.Of<Way>(Id) is not { } way) return run;
        if (run.Out == Id) _ = _table.Web(run)?.Road(way.Road);
        return way.In(run);
    }

    // ---- who is how tired

    IEnumerable<(string Id, int Bodies, Fill Left)> Everybody(RunState run) => run.People.Select(p => (p.Id, Bodies: 1)).Concat(run.Stacks.Select(s => (s.Id, s.Bodies)))
        .Select(x => (x.Id, x.Bodies, Left: PoolState.Of(run, x.Id)?.By.GetValueOrDefault(Strength.Id)!)).Where(x => x.Left is not null);

    bool Limps(RunState run) => Everybody(run).Any(x => x.Left.Left == 0);

    /// <summary>Half of the bodies, or more, have nothing left.</summary>
    bool Worn(RunState run) => Everybody(run).ToArray() is var all && all.Where(x => x.Left.Left == 0).Sum(x => x.Bodies) * 2 >= all.Sum(x => x.Bodies);

    string NameOf(RunState run, string who) => run.Find(who)?.Name ?? run.Dead.FirstOrDefault(p => p.Id == who)?.Name ?? C.Species[run.Stacks.First(s => s.Id == who).Species].Name;

    // ---- on the road

    (Way Way, RoadKnown Road, int Of) On(RunState run) => Way.Of(run) is { } way && _table.Web(run)!.Road(way.Road) is var road ? (way, road, road.Days * Halves) : throw new InvalidOperationException("they are on no road");

    static string Far(int halves) => (halves / (decimal)Halves) is var days && days == 1 ? "a day" : FormattableString.Invariant($"{days:0.#} days");

    /// <summary>Why they cannot do that: whoever is worn out goes only where it is nearest. That way is always open.</summary>
    /// <param name="back">None for staying where they are.</param>
    string? Bound(RunState run, bool? back)
    {
        if (!Worn(run)) return null;
        var (way, road, of) = On(run);
        var nearer = way.Gone * 2 < of;
        if (back == nearer) return null;
        return "Half of you have nothing left, and can only go where it is nearest: " + (nearer ? $"back to {_table.Web(run)!.Place(road.Other(way.To)).Name}, {Far(way.Gone)} behind you. Turn round." : $"on to {_table.Web(run)!.Place(way.To).Name}, {Far(of - way.Gone)} ahead. Walk on.");
    }

    RunState Turned(RunState run) => On(run) is var (way, road, of) ? (way with { To = road.Other(way.To), Gone = of - way.Gone }).In(run) : run;

    /// <summary>One day and its night, wherever on the road.</summary>
    RunState Night(RunState run, int halves, bool follows)
    {
        var (way, road, _) = On(run);
        return _table.Night((way with { Gone = way.Gone + halves }).In(run), new(run.Day, Id, road.Water, Rested: halves == 0) { Marched = halves * Half, Ground = road.Ground, Finds = road.Finds, Follows = follows });
    }

    /// <summary>A day's way. Nobody is left behind, so the weariest sets the pace, and whoever goes half as far tires half as much.</summary>
    RunState Day(RunState run, bool follows) => On(run) is var (way, _, of) ? Night(run, Math.Min(Limps(run) ? 1 : Halves, of - way.Gone), follows) : run;

    bool There(RunState run) => On(run) is var (way, _, of) && way.Gone == of;

    /// <summary>The camp is struck: what lay on the ground is left, and whoever came to barter goes too.</summary>
    RunState SetOut(RunState run, string road) => new Way(road, _table.Web(run)!.Road(road).Other(run.At!), 0, run.Day).In(_table.SetOut(_burdens.SetOut(run, BandState.Of(run)!).In(run)));

    RunStep Take(RunState run, string road)
    {
        if (run.Place != "camp") return Burdens.No(run, run.Out == Id ? "You are on a road already. Turn round, or go on to the end of it." : run.Out is not null ? "Come back to camp first." : "Finish what you are at first.");
        if (_table.Web(run) is not { } web || !web.RoadsFrom(run.At!).Contains(road)) return Burdens.No(run, "No such road leaves from here.");
        if (web.Place(web.Road(road).Other(run.At!)).Closed is { } closed) return Burdens.No(run, closed);
        return Worn(run) ? Burdens.No(run, "Half of you have nothing left. Rest in camp before you set out.") : Walk(SetOut(run, road), 1);
    }

    /// <summary>What is worth stopping for when it is new.</summary>
    /// <param name="Low">Who has too little left, and how little that is.</param>
    /// <param name="Food">Days it lasts, as far as it matters: two and more are enough.</param>
    sealed record Mark(IReadOnlyList<(string Who, string Status)> Low, bool Worn, int Food, int Water);

    Mark Marked(RunState run)
    {
        var (lasts, water) = (_nights.Lasts(run, BandState.Of(run)!), On(run).Road.Water);
        static int Short(decimal days) => (int)Math.Min(2, Math.Floor(days));
        return new(Everybody(run).Select(x => (x.Id, Status: Strength.StatusAt(x.Left.Left, x.Left.Most))).Where(x => x.Status is not null).Select(x => (x.Id, x.Status!)).ToArray(), Worn(run), Short(lasts.Food), water ? 2 : Short(lasts.Water));
    }

    /// <summary>Walks so many days at the most, until they are there or something has changed.</summary>
    RunStep Walk(RunState run, int most)
    {
        if (Way.Of(run) is null) return NoWay(run);
        if (Bound(run, back: false) is { } why) return Burdens.No(run, why);
        for (var (days, was) = (1, Marked(run)); ; days++)
        {
            run = Day(run, follows: days > 1);
            if (run.Over is not null) return Told(run, days, "over");
            if (There(run)) return On(run) is var (way, road, _) ? Told(_table.Arrive(run with { Kept = run.Kept.Without(Id) }, road, way.To, run.Day - way.Since), days, "arrived") : null!;
            var now = Marked(run);
            var who = now.Low.Except(was.Low).Select(x => x.Who).FirstOrDefault();
            var news = now.Worn && !was.Worn ? "worn" : now.Food < was.Food ? "food" : now.Water < was.Water ? "water" : who is not null ? "tired" : null;
            if (news is not null || days == most) return Told(run, days, news ?? "day", news is "worn" or "tired" ? who : null);
            was = now;
        }
    }

    // ---- what they will have left

    /// <summary>The whole way on a copy, day by day by the same rules. Whoever is worn out turns where they would have to.</summary>
    (AheadView View, RunState End) Ahead(RunState run)
    {
        var (before, (way, _, of)) = (run, On(run));
        // Half days that nobody was empty or hungrier after, out of as many as it takes to come back from the far end.
        var (fine, lasts, all) = (true, 0, 2 * of - way.Gone);
        int Fed(RunState at) => PoolState.Of(at).Who.Values.Sum(f => f.By.GetValueOrDefault(_part.Tuning.Food.Pool)?.Left ?? 0);
        RunState Counted(RunState was, RunState now, int halves)
        {
            if (fine && (fine = !Limps(now) && Fed(now) >= Fed(was))) lasts += halves;
            return now;
        }
        var (days, tired, who, limps, turned, heaviest) = (0, (int?)null, (string?)null, (int?)null, (int?)null, _pages.Heaviest(BandState.Of(run)!));
        do
        {
            if (Bound(run, back: false) is not null) (run, turned) = (Turned(run), turned ?? days);
            run = Counted(run, Day(run, follows: days++ > 0), Math.Min(Halves, On(run).Of - On(run).Way.Gone));
            if (_pages.Heaviest(BandState.Of(run)!) is var now && now.Share > heaviest.Share) heaviest = now;
            if (tired is null && Everybody(run).Where(x => Strength.StatusAt(x.Left.Left, x.Left.Most) is not null).Select(x => x.Id).FirstOrDefault() is { } first) (tired, who) = (days, NameOf(run, first));
            if (limps is null && Limps(run)) limps = days;
        }
        while (run.Over is null && !There(run));
        var place = On(run).Way.To;
        for (var on = run; fine && lasts < all;) on = Counted(on, Night(on, Halves, true), Halves);
        var packed = _burdens.Tidied(run);
        var end = packed with { Out = null, At = place, Kept = packed.Kept.Without(Id) };
        return (new(days, place == way.To && run.Over is null, _pages.Stores(end, BandState.Of(end)!), heaviest.Level, tired, who, limps, turned, Math.Clamp((lasts - way.Gone) / (2 * Halves), 0, (of - way.Gone + 1) / Halves), run.Dead.Skip(before.Dead.Count).Select(p => p.Name).ToArray()), end);
    }

    // ---- the page

    RoadsView View(RunState run)
    {
        var web = _table.Web(run)!;
        var places = web.Places.Select(web.Place).ToArray();
        var open = places.Where(p => p.Closed is null).Select(p => p.Id).ToHashSet();
        var roads = places.SelectMany(p => web.RoadsFrom(p.Id)).Distinct().Select(web.Road).Where(r => open.Contains(r.From) && open.Contains(r.To)).ToArray();
        ChoiceView Choice(string order, RoadKnown road, string to, int halves, string? no, Func<RunState> start) => new(order, road.Id, to, halves / (decimal)Halves, no, no is null ? Ahead(start()).View : null);
        WayView? along = null;
        ChoiceView[] choices;
        if (Way.Of(run) is not null)
        {
            var (way, road, of) = On(run);
            var (from, left) = (road.Other(way.To), of - way.Gone);
            along = new(road.Id, from, way.To, way.Gone / (decimal)Halves, left / (decimal)Halves, Limps(run), Worn(run));
            choices = new[] { Choice("road.on", road, way.To, left, Bound(run, false), () => run), Choice("road.back", road, from, way.Gone, Bound(run, true), () => Turned(run)), new ChoiceView("road.rest", road.Id, null, 1, Bound(run, null), null) };
        }
        else choices = roads.Where(r => r.From == run.At || r.To == run.At).Select(r => Choice("road.take", r, r.Other(run.At!), r.Days * Halves, Worn(run) ? "Half of you have nothing left. Rest in camp before you set out." : null, () => SetOut(run, r.Id))).ToArray();
        return new(run.Day, web.Place(run.At!), places, roads, roads.Select(r => r.Ground).Distinct().ToDictionary(g => g, g => C.Grounds[g].Name), along, choices, _pages.Stores(run, BandState.Of(run)!));
    }
}
