using System.Text.Json;
using Keepverse.World;

namespace Keepverse.Rpg;

/// <summary>The land outside the camp. It joins the world, which knows no hero and no fight, to both: a legion walks with the
/// hero's numbers, whoever it meets is fought on the ground they stand on, and what is found goes into the bags.</summary>
public sealed class LandPart : IGamePart
{
    public const string Name = "map";

    /// <summary>The one legion there is until the player can split it.</summary>
    const string Ours = "legion-1";

    internal static readonly FactKind Saw = new("saw", new[] { "bodies" }, new[] { "what", "trait" });
    static readonly FactKind Ate = new("eaten", new[] { "bodies" }, new[] { "what", "by" });
    static readonly FactKind Took = new("took", new[] { "count" }, new[] { "good", "thing" }), Did = new("did", new[] { "effort" }, new[] { "deed", "ground" }), Omen = new("omen", new[] { "days" }, new[] { "what" }), Rumour = new("heard", new[] { "ago" }, new[] { "what" }), Met = new("met", new[] { "bodies" }, new[] { "what", "did" }), Spoils = new("spoils", new[] { "count" }, new[] { "good", "what" }), Joined = new("joined", new[] { "bodies" }, new[] { "what" }), Fortune = new("fortune", Array.Empty<string>(), new[] { "what", "thing", "trait" }), Went = new("went", Array.Empty<string>(), new[] { "land", "way" });

    /// <summary>What a save keeps of it.</summary>
    /// <param name="World">The land the camp stands in, once somebody has gone out to it.</param>
    /// <param name="Spent">The day the legion last came home, and what effort it had left: the same day it has no more.</param>
    /// <param name="Parts">What the last fight out there gave, until something else is done.</param>
    public sealed record Kept(World.World? World, DayLeft? Spent = null, IReadOnlyDictionary<string, int>? Parts = null)
    {
        /// <summary>Lands the camp is not in now, by id. Each stands on the day it was left, and catches up when the camp comes back.</summary>
        public IReadOnlyList<World.World> Elsewhere { get; init; } = Array.Empty<World.World>();

        public World.World? Of(string land) => World?.Page.Land == land ? World : Elsewhere.FirstOrDefault(w => w.Page.Land == land);
    }
    public sealed record DayLeft(int Day, int Effort);

    readonly RpgRules _rules;
    readonly RpgContent _content;
    readonly WorldContent _world;
    readonly Land _land;
    readonly Herds _herds;
    readonly Moods _moods;
    readonly CampPages _pages;
    readonly Func<RunState, Fight, RunStep> _begin;
    readonly Func<RunState, string, int, RunStep> _welcome;
    readonly GameTable _table;

    LandPart(GameTable table, WorldContent world)
    {
        (_rules, _content, _world, _pages, _begin, _welcome, _table) = (table.Rules, table.Rules.Content, world, table.Pages, table.Begin, table.Welcome, table);
        _land = new Land(world, _herds = new Herds(_rules, world), _moods = new Moods(_rules, world));
        foreach (var g in world.Grounds) _ = _content.Grounds[g.Id];
        // Fire and frost do to the land what they do to a field.
        foreach (var (g, deed, to) in world.Grounds.SelectMany(g => g.Changes.Select(x => (g, world.Deeds[x.Key], x.Value))))
            foreach (var element in deed.From.Select(_content.Elements.Find).OfType<ElementEntry>())
                if (element.Changes.GetValueOrDefault(g.Id) is { } there && there != to) throw new ContentException($"grounds.json, {g.Id}: '{deed.Id}' makes '{to}' of it, and {element.Id} in a fight '{there}'");
        foreach (var good in world.Things.All.SelectMany(t => t.States.Values).SelectMany(s => s.Uses).SelectMany(u => u.Gives.Keys).Concat(world.Grounds.SelectMany(g => g.Gives.Values).SelectMany(x => x.Keys))) _ = _content.Goods[good];
        foreach (var f in Fortunes)
        {
            _ = _content.Traits[f.Makes];
            foreach (var good in f.Leaves.Keys) _ = _content.Goods[good];
            foreach (var s in f.By) if (_content.Species[s].Wild is null) throw new ContentException($"things.json: '{s}' is not wild");
        }
        foreach (var l in world.Lands.All)
        {
            foreach (var s in l.Wild) if (_content.Species[s.What].Wild is null) throw new ContentException($"lands.json, {l.Id}: '{s.What}' is not wild");
            foreach (var z in l.Zones.Skip(1)) _ = Rule(_content, z);
        }
    }

    /// <summary>For a host to hand to the game.</summary>
    public static Func<GameTable, IGamePart> With(WorldContent world) => table => new LandPart(table, world);

    /// <summary>The land's words of strength are those of the contract board.</summary>
    internal static OfferRule Rule(RpgContent c, string strength) => c.Tuning.Offers.FirstOrDefault(o => o.Id == strength) ?? throw new ContentException($"lands.json: tuning.json has no strength '{strength}'");

    public string Id => Name;

    public IEnumerable<Page> Pages => new Page[] { new(Name, run => Of(run) is { } w && run.Out == Name ? new(View(run, w)) : new(null, "Nobody of yours is out there.")), new("lands", run => new(AllLands(run))) };

    public IEnumerable<Command> Commands => new[]
    {
        new("land.enter", Enter), new("land.leave", Leave),
        Ordered("land.go", (w, who, give) => new Order("", "go", who, At(w, give, "to"))) with { Foresees = ForeseeWay },
        Ordered("land.creep", (_, who, give) => new Order("", Given.As<On>(give).Creeps ? "creep" : "rise", who)),
        Ordered("land.halt", (_, who, _) => new Order("", "halt", who)),
        Ordered("land.use", (_, who, give) => new Order("", "use", who, -1, $"{Given.Text(give, "thing")}/{Given.Text(give, "with")}")) with { Foresees = ForeseeUse },
        Ordered("land.do", Deed) with { Foresees = ForeseeDeed },
        Ordered("land.end", (_, _, _) => new Order("", Land.EndOfDay)) with { Expects = (run, _) => Of(run) is { } w ? _table.Night(run, Night(w, _land.Foresee(Ready(run, w), new("foreseen", Land.EndOfDay)))) : run },
        new Command("land.welcome", Welcome) { Foresees = ForeseeWelcome, Gives = step => new MapReport(Array.Empty<ToldView>(), View(step.Run, Of(step.Run)!), step.Run.Place) },
        new Command("land.meet", Meet) { Foresees = ForeseeMeet },
    };

    public string? Named(string id) => _world.Things.Find(id)?.Name ?? _world.Deeds.Find(id)?.Name ?? _world.Rules.Find(id)?.Name ?? _world.Lands.Find(id)?.Name ?? _world.Places.Find(id)?.Name ?? _world.Roads.Find(id)?.Name;

    sealed record On(bool Creeps);

    static World.World? Of(RunState run) => run.Kept.Of<Kept>(Name)?.World;
    static RunState With(RunState run, World.World w, DayLeft? spent = null, IReadOnlyDictionary<string, int>? parts = null) => run with { Kept = run.Kept.With(Name, new Kept(w, spent, parts) { Elsewhere = run.Kept.Of<Kept>(Name)?.Elsewhere ?? Array.Empty<World.World>() }) };

    public RunState Opened(RunState run)
    {
        if (run.Kept.Of<Kept>(Name) is not { } kept) return run;
        foreach (var land in kept.Elsewhere.Append(kept.World).OfType<World.World>())
        {
            _ = _world.Lands[land.Page.Land];
            foreach (var p in land.Pieces.Where(p => p.Kind == Kinds.Thing)) _ = _world.Things[p.What];
        }
        return run with { Kept = run.Kept.With(Name, kept) };
    }

    // ---- where the camp stands

    /// <summary>What is known of the places and roads, asked through the run.</summary>
    sealed record Ways(LandPart Of, RunState Run) : IWeb
    {
        WorldContent C => Of._world;
        IReadOnlyList<World.Road> All => World.Web.Of(C, Run.Seed).Roads;

        public IReadOnlyList<string> Places => C.Places.All.Select(p => p.Id).ToArray();
        public IReadOnlyList<string> RoadsFrom(string place) => All.Where(r => r.A == place || r.B == place).Select(r => r.Id).ToArray();
        public RoadKnown Road(string road) => All.FirstOrDefault(r => r.Id == road) is { Kind: var k } r ? new(r.Id, k.Id, k.Name, k.Text, r.A, r.B, r.Days, k.Ground, k.Water, k.Finds) : throw new ContentException($"there is no road '{road}'");

        public PlaceKnown Place(string place)
        {
            var p = C.Places[place];
            var been = place == Run.At || ChroniclePart.Of(Run).Facts.Any(f => f.Kind == ChroniclePart.Arrived.Id && (f.Who[1] == place || f.Words["from"] == place));
            var seen = p.Opens is { } way && !been ? Of.PartsSeen(Run.Kept.Of<Kept>(Name)?.Of(way.Land)) : int.MaxValue;
            return new(p.Id, p.Name, p.Text, p.Land is not null, seen < p.Opens?.Parts ? $"Nobody knows the way there yet. Whoever has seen {p.Opens.Parts} parts of {C.Lands[p.Opens.Land].Name} finds it; you have seen {seen}." : null, been, p.Kitchen, p.Peddler);
        }
    }

    public IWeb Web(RunState run) => new Ways(this, run);

    /// <summary>The land around the camp; none in a hold and on the road.</summary>
    LandEntry? Around(RunState run) => run.Out != NightSpent.Road && run.At is { } at && _world.Places[at].Land is { } land ? _world.Lands[land] : null;

    /// <summary>The land the camp stands in lives with it from day to day. One that is left waits as it is, and one that somebody comes back to has
    /// lived all those days.</summary>
    public RunState Tidied(RunState run)
    {
        if (run.People.Count == 0) return run;
        var kept = run.Kept.Of<Kept>(Name);
        // A tale from before there were roads stands where it was last.
        if (run.At is null) run = run with { At = (_world.Places.All.FirstOrDefault(p => p.Land is { } l && l == kept?.World?.Page.Land) ?? _world.Places.All[0]).Id, Day = Math.Max(run.Day, kept?.World?.Day ?? 1) };
        var land = Around(run)?.Id;
        if (run.Battle is not null || kept is null || kept.World?.Page.Land == land) return run;
        var back = kept.Elsewhere.FirstOrDefault(w => w.Page.Land == land);
        if (kept.World is null && back is null) return run;
        var rest = kept.Elsewhere.Where(w => w != back).Append(kept.World).OfType<World.World>().OrderBy(w => w.Page.Land, StringComparer.Ordinal).ToArray();
        run = run with { Kept = run.Kept.With(Name, new Kept(back) { Elsewhere = rest }) };
        return back is null ? run : Lived(run, back, run.Day);
    }

    /// <summary>The same land on a later day. Each night is heard of before the next one begins, so that ten at once are ten times one.</summary>
    RunState Lived(RunState run, World.World w, int until)
    {
        for (; w.Day < until; w = Of(run)!)
            if (_land.Days(w, 1, "away") is var step) run = Heard(With(run, step.World, run.Kept.Of<Kept>(Name)?.Spent), step);
        return run;
    }

    // ---- going out and coming home

    RunStep Enter(RunState run, JsonElement give)
    {
        if (run.Place != "camp") return RunStep.No(run, Run.OnTheRoad(run) ?? "Finish what you are at first.");
        run = Tidied(run);
        if (Around(run) is not { } land) return RunStep.No(run, $"There is no open land around {_world.Places[run.At!].Name}. A road leads to some.");
        var (kept, level, day) = (run.Kept.Of<Kept>(Name), run.Might(_content).Level, _world.Tuning.Effort);
        if (Of(run) is null)
        {
            // Each land is drawn from a seed of its own, and has lived since the first day, so it does not matter when somebody first comes or where they
            // were before.
            var seed = land == _world.Lands.All[0] ? run.Seed : RandomStream.Of(run.Seed, $"land/{land.Id}").Next();
            var forged = new World.Forge(_world, (what, strength, draw) => _herds.Census(what, strength, level, draw)).Make(land.Id, seed).World;
            run = Lived(With(run, forged), forged, run.Day);
        }
        var w = Of(run)!;
        // Home and out again on one day is still one day.
        var effort = kept?.Spent is { } spent && spent.Day == w.Day ? spent.Effort : day;
        w = _land.Enter(w, new(Ours, Kinds.Legion, run.Hero.Species, 0, new Dictionary<string, int> { [Marching.Effort] = effort, [Marching.Day] = day, [Marching.Bodies] = Bodies(run), [Herds.Level] = level }), "enter");
        return RunStep.To(Gone(News(With(run, w) with { Out = Name, News = null }, w), w, "out"));
    }

    int PartsSeen(World.World? w) => w is null ? 0 : _land.Believed(w).Names.Count(n => n.Seen);

    LandsView AllLands(RunState run)
    {
        var (kept, here, web) = (run.Kept.Of<Kept>(Name), Around(run), Web(run));
        return new(_pages.Brief(run), run.Day, _world.Lands.All.Select(l => (Land: l, World: kept?.Of(l.Id), Place: web.Place(_world.Places.All.First(p => p.Land == l.Id).Id))).Select(x => new LandBrief(x.Land.Id, x.Land.Name, x.Land.Text,
            x.Land == here ? null : x.Place.Closed ?? "The camp is not there. A road leads to it.", PartsSeen(x.World), x.Land.Zones.Count, x.World is null ? null : run.Day - x.World.Day,
            x.World is null ? Array.Empty<string>() : x.World.Memory.Pieces.Where(s => s.Piece.Kind == Kinds.Wild).Select(s => s.Piece.What).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray())).ToArray());
    }

    RunStep Leave(RunState run, JsonElement give)
    {
        if (run.Place != Name || Of(run) is not { } w || w.Find(Ours) is not { } us) return RunStep.No(run, "Nobody of yours is out there.");
        if (us.At != w.Page.Camp) return RunStep.No(run, "The camp is not here. Walk back to it first.");
        w = _land.Leave(w, Ours, "leave");
        return RunStep.To(Gone(With(run, w, new(w.Day, us[Marching.Effort])) with { Out = null }, w, "home"));
    }

    RunState Gone(RunState run, World.World w, string way) => Tell(run, w, Went, FormattableString.Invariant($"went/{way}/{w.Day}/{ChroniclePart.Of(run).Facts.Count}"), w.Page.Camp, new[] { "hero" }, new(), new() { ["land"] = w.Page.Land, ["way"] = way }, way);

    static IEnumerable<Stack> With(RunState run) => run.Stacks.Where(s => s.Legion is null);
    static int Bodies(RunState run) => run.People.Count(p => p.Legion is null) + With(run).Sum(s => s.Bodies);

    /// <summary>The legion on the land can do what those who march can do now: a skill learnt or an axe changed on the road counts at once.</summary>
    World.World Ready(RunState run, World.World w)
    {
        if (w.Find(Ours) is not { } us) return w;
        var leaders = run.Leaders(_rules);
        // What a skill is, in the words a deed asks for: its tags, its shape and its own name.
        var can = leaders.Concat(run.March(_rules, leaders)).Select(_rules.Stats).SelectMany(s => s.Actor.Actions.Select(s.Ability)).SelectMany(a => a.Tags.Tags.Append(a.Skill.Shape.ToString()).Append(a.Id)).ToHashSet(StringComparer.Ordinal);
        var numbers = _world.Deeds.All.Where(d => d.From.Count > 0).Select(d => (Number: d.Id, Value: d.From.Any(can.Contains) ? 1 : 0))
            .Append((Number: Marching.Bodies, Value: Bodies(run))).Append((Number: Herds.Level, Value: run.Might(_content).Level)).Append((Number: Moods.Worth, Value: WorthOf(run))).Where(n => us[n.Number] != n.Value).ToArray();
        if (numbers.Length == 0) return w;
        var door = new Door(_world, w);
        door.Through(Hand.Player, "ready", numbers.Select(n => new World.Change.Count(Ours, n.Number, n.Value)).ToArray());
        return door.World;
    }

    /// <summary>Everyone with a name stands for half of what is ordinary at their level; the stacks for what they cost.</summary>
    int WorthOf(RunState run) => (int)run.Might(_content).Bodies;

    // ---- orders

    Command Ordered(string id, Func<World.World, string, JsonElement, Order> read) => new(id, (run, give) =>
    {
        if (run.Place != Name || Of(run) is not { } w) return RunStep.No(run, "Nobody of yours is out there.");
        var step = _land.Send(Ready(run, w), Keyed(w, give, read(w, Who(give), give)));
        if (step.Refusal is { } why) return RunStep.No(run, why);
        var after = Heard(With(run, step.World) with { News = null }, step);
        if (step.World.Day > w.Day) after = _table.Night(after, Night(w, step));
        // Somebody went for them on the way: that is a fight now, and no order.
        var set = step.Told.FirstOrDefault(t => t.What is "attacked" or "cornered");
        return (set is null ? RunStep.To(after) : Clash(after, step.World, set.Whom!, set.Who, resting: false)) with { Told = step.Told };
    })
    {
        // What creatures do is told only where somebody of ours can see it.
        Gives = step => Of(step.Run)! is var w && _land.Believed(w) is var b ? new MapReport(step.Told.OfType<Happening>().Where(h => h.What != Signs.Trod && (h.By is not (Hand.Sim or Hand.Gm) || Omens.Known(h) || h.What == "came" && w.Memory.Pieces.Any(s => s.Piece.Id == h.Who) || b.InSight(h.At))).Select(h => Told(w, h)).ToArray(), View(step.Run, w), step.Run.Place) : null,
    };

    static string Who(JsonElement give) => give.ValueKind == JsonValueKind.Object && give.TryGetProperty("legion", out var v) && v.GetString() is { } who ? who : Ours;

    /// <summary>Whoever sends an order may name it, so that it is carried out once however often it arrives.</summary>
    static Order Keyed(World.World w, JsonElement give, Order order) => order with
    {
        Key = give.ValueKind == JsonValueKind.Object && give.TryGetProperty("key", out var v) && v.GetString() is { Length: > 0 } key ? key : FormattableString.Invariant($"{w.Day}/{w.Orders.Count(o => o.Day == w.Day)}"),
    };

    static int At(World.World w, JsonElement give, string field) => w.Page.Grid.IndexOf(Given.As<Dictionary<string, JsonElement>>(give).TryGetValue(field, out var hex) ? hex.Deserialize<Hex>(Game.Json) : throw new JsonException($"'{field}' is missing"));

    static Order Deed(World.World w, string who, JsonElement give) => new("", "do", who, At(w, give, "to"), Given.Text(give, "deed"));

    GameAnswer? ForeseeDeed(RunState run, JsonElement give)
    {
        if (run.Place != Name || Of(run) is not { } w) return new(null, "Nobody of yours is out there.");
        var (order, at) = (Deed(w, Who(give), give) with { Key = "foreseen" }, At(w, give, "to"));
        var seen = _land.Foresee(Ready(run, w), order);
        return seen.Refusal is { } why ? new(null, why) : new(new DeedPreview(seen.Told[0].Numbers["effort"], Land.GroundAt(_world, seen.World, at).Id, Threatened(seen.World), seen.Told.Where(t => t.What == "used").SelectMany(t => t.Numbers).Select(g => Good(g.Key, g.Value)).ToArray()));
    }

    /// <summary>What using a thing would cost and change, or why it cannot be.</summary>
    GameAnswer? ForeseeUse(RunState run, JsonElement give)
    {
        if (run.Place != Name || Of(run) is not { } w) return new(null, "Nobody of yours is out there.");
        var (us, before) = (Who(give), Ready(run, w));
        var seen = _land.Foresee(before, new("foreseen", "use", us, -1, $"{Given.Text(give, "thing")}/{Given.Text(give, "with")}"));
        return seen.Refusal is { } why ? new(null, why) : new(new UsePreview(before.Find(us)![Marching.Effort] - seen.World.Find(us)![Marching.Effort],
            seen.Told.Where(t => t.What == "changed").Select(t => new Becomes(w.Page.Grid.Hexes[t.At], Land.GroundAt(_world, seen.World, t.At).Id)).ToArray(), Threatened(seen.World),
            seen.World.Memory.Days.Zip(w.Memory.Days).Count(d => d.First > 0 && d.Second == 0)));
    }

    IReadOnlyList<Hex> Threatened(World.World w) => Deeds.Threatened(_world, _land.Believed(w)).Select(h => w.Page.Grid.Hexes[h]).ToArray();

    GameAnswer? ForeseeWay(RunState run, JsonElement give)
    {
        if (run.Place != Name || Of(run) is not { } w) return new(null, "Nobody of yours is out there.");
        var who = Who(give);
        var seen = _land.ForeseeWhole(w, new("foreseen", "go", who, At(w, give, "to")));
        if (seen.Refusal is { } why) return new(null, why);
        var steps = seen.Told.Where(t => t.What == "moved" && t.Who == who).ToArray();
        Hex Place(int h) => w.Page.Grid.Hexes[h];
        var nights = steps.GroupBy(t => t.Day).OrderBy(g => g.Key).Select(g => Place(g.Last().At)).SkipLast(1).ToList();
        if (steps.Length > 0 && steps[0].Day > w.Day) nights.Insert(0, Place(w.Find(who)!.At));
        return new(new WayPreview(steps.Select(t => Place(t.At)).ToArray(), nights, steps.Sum(t => t.Numbers["effort"]), seen.World.Find(who)![Marching.Effort]));
    }

    /// <summary>What the land tells goes into the bags and into the chronicle.</summary>
    RunState Heard(RunState run, WorldStep step)
    {
        foreach (var h in step.Told)
        {
            // Of several days at once, each thing is written down on its own.
            var on = step.World with { Day = h.Day };
            switch (h.What)
            {
                case "used":
                    run = run.Carrying(h.Numbers);
                    foreach (var (good, n) in h.Numbers)
                        run = Tell(run, on, Took, $"{h.Because}/{h.Whom}/{good}", h.At, new[] { h.Who, h.Whom! }, new() { ["count"] = n }, new() { ["good"] = good, ["thing"] = on.Find(h.Whom!)?.What ?? h.Whom! }, h.Because);
                    break;
                case "changed" when h.By == Hand.Player && h.Whom!.StartsWith("deed.", StringComparison.Ordinal):
                    run = Tell(run, on, Did, $"{h.Because}/{h.At}", h.At, new[] { h.Who }, new() { ["effort"] = h.Numbers["effort"] }, new() { ["deed"] = h.Whom!, ["ground"] = Land.GroundAt(_world, step.World, h.At).Id }, h.Because);
                    break;
                // What was foretold is known to all; what came of it is a fact whether anybody saw it or not.
                case "foretold" or "came" or "averted":
                    run = Tell(run, on, Omen, $"{h.What}/{h.Who}", h.At, new[] { h.Whom! }, new() { ["days"] = h.Numbers.GetValueOrDefault("days") }, new() { ["what"] = h.What }, h.Because, Omens.Known(h) || step.World.Memory.Pieces.Any(s => s.Piece.Id == h.Who) || _land.Believed(step.World).InSight(h.At));
                    break;
                case "found" when step.World.Find(h.Who) is { State: { } trait } finder:
                    run = Tell(run, on, Fortune, $"found/{on.Page.Land}/{h.Whom}", h.At, new[] { h.Who, h.Whom! }, new(), new() { ["what"] = finder.What, ["thing"] = step.World.Find(h.Whom!)!.What, ["trait"] = trait }, h.Because, _land.Believed(step.World).InSight(h.At));
                    break;
                // Who only looked up is not worth a line.
                case "fled" or "attacked" or "cornered" or "held" or "shook" when step.World.Find(h.Who) is { } herd:
                    run = Tell(run, on, Met, FormattableString.Invariant($"met/{on.Page.Land}/{h.Who}/{h.Day}/{h.What}"), h.At, new[] { h.Who, Ours }, new() { ["bodies"] = herd[Marching.Bodies] }, new() { ["what"] = herd.What, ["did"] = h.What }, h.Because, h.What != "held" || _land.Believed(step.World).InSight(h.At));
                    break;
                case "eaten" when (step.World.Find(h.Who), step.World.Find(h.Whom!)) is ({ } prey, { } by):
                    run = Tell(run, on, Ate, FormattableString.Invariant($"eaten/{on.Page.Land}/{h.Who}/{h.Day}"), h.At, new[] { h.Who, by.Id }, new() { ["bodies"] = h.Numbers[Marching.Bodies] }, new() { ["what"] = prey.What, ["by"] = by.What }, h.Because, _land.Believed(step.World).InSight(h.At));
                    break;
            }
        }
        // Whoever is in sight is watched, whether they have just come into it or not.
        foreach (var p in step.World.Memory.Pieces.Where(s => s.Piece.Kind == Kinds.Wild && s.Day == step.World.Day && !s.Hearsay).Select(s => s.Piece))
            run = Tell(run, step.World, Saw, FormattableString.Invariant($"saw/{step.World.Page.Land}/{p.Id}/{step.World.Day}"), p.At, new[] { Ours, p.Id }, new() { ["bodies"] = p[Marching.Bodies] }, new() { ["what"] = p.What, ["trait"] = p.State ?? "" }, "sight");
        return run;
    }

    static RunState Tell(RunState run, World.World w, FactKind kind, string key, int at, IReadOnlyList<string> who, Dictionary<string, int> numbers, Dictionary<string, string> words, string because, bool known = true) =>
        run with { Kept = run.Kept.With(ChroniclePart.Name, ChroniclePart.Of(run).Write(kind, key, w.Day, w.Page.ZoneAt(at).Name, who, numbers, words, known ? new[] { Chronicle.Everyone } : Array.Empty<string>(), because)) };

    /// <summary>So many of them as were asked for, or as can be paid.</summary>
    (Piece? Wild, int Bodies, int Souls, string? Why) Comers(RunState run, World.World w, JsonElement give)
    {
        if (w.Memory.Pieces.FirstOrDefault(s => s.Piece.Id == Given.Text(give, "whom") && s.Day == w.Day && !s.Hearsay)?.Piece is not { Kind: Kinds.Wild } seen || w.Find(seen.Id) is not { } p) return (null, 0, 0, "Nobody sees them now.");
        if (_moods.Unwilling(p, w.Day) is { } why) return (p, 0, 0, why);
        if (w.Page.Grid.Distance(w.Find(Ours)!.At, p.At) > 1) return (p, 0, 0, "They would come along. Walk up to them first.");
        var asks = _moods.Asks(p, WorthOf(run));
        var bodies = give.TryGetProperty("bodies", out var n) && n.TryGetInt32(out var so) ? so : Math.Clamp(Purse.Of(run) / asks, 1, p[Marching.Bodies]);
        if (bodies < 1 || bodies > p[Marching.Bodies]) return (p, 0, 0, $"There are {p[Marching.Bodies]} of them.");
        return (p, bodies, bodies * asks, Purse.Short(run, bodies * asks));
    }

    GameAnswer? ForeseeWelcome(RunState run, JsonElement give)
    {
        if (run.Place != Name || Of(run) is not { } w) return new(null, "Nobody of yours is out there.");
        var (wild, bodies, souls, why) = Comers(run, w, give);
        return why is not null ? new(null, why) : _welcome(run, wild!.What, bodies).Refusal is { } full ? new(null, full) : new(new WelcomePreview(bodies, wild[Marching.Bodies], souls, Purse.Of(run) - souls));
    }

    /// <summary>Those who would come along are taken in on the day they were willing, for what they ask. Whoever is not paid for stays.</summary>
    RunStep Welcome(RunState run, JsonElement give)
    {
        if (run.Place != Name || Of(run) is not { } w) return RunStep.No(run, "Nobody of yours is out there.");
        var (p, bodies, souls, no) = Comers(run, w, give);
        if (no is not null) return RunStep.No(run, no);
        var step = _welcome(run, p!.What, bodies);
        if (step.Refusal is { } why) return RunStep.No(run, why);
        var door = new Door(_world, w);
        if (bodies == p[Marching.Bodies]) door.Through(Hand.Player, "welcome", new World.Change.Take(p.Id));
        else door.Through(Hand.Player, "welcome", new World.Change.Count(p.Id, Marching.Bodies, p[Marching.Bodies] - bodies), new World.Change.Count(p.Id, Moods.Willing, 0));
        door.See(Sight.Of(_world, door.World));
        var paid = Purse.Pays(step.Run, souls);
        return RunStep.To(Tell(With(paid, Ready(paid, door.World)), w, Joined, FormattableString.Invariant($"joined/{w.Page.Land}/{p.Id}/{w.Day}"), p.At, new[] { Ours, p.Id }, new() { ["bodies"] = bodies }, new() { ["what"] = p.What }, "welcome"));
    }

    // ---- a fight, and what is left of it

    static Order Meeting(World.World w, JsonElement give) => Keyed(w, give, new("", "meet", Who(give), -1, Given.Text(give, "whom")));

    RunStep Meet(RunState run, JsonElement give)
    {
        if (run.Place != Name || Of(run) is not { } w) return RunStep.No(run, "Nobody of yours is out there.");
        var order = Meeting(w, give);
        var step = _land.Send(w, order);
        if (step.Refusal is { } why) return RunStep.No(run, why);
        // Whoever creeps up finds them resting; whoever walks up is met.
        return Clash(run, step.World, order.Who, order.With, resting: Resting(step.World, order));
    }

    /// <summary>Whoever creeps up on them finds them so, and whoever comes while they have eyes for something else.</summary>
    bool Resting(World.World w, Order order) => w.Find(order.Who)![Marching.Creeps] > 0 || Herds.Bound(_content, w, w.Find(order.With)!) is not null;

    /// <summary>The field it would be fought on, as far as anybody can see it, and whether they would be found resting.</summary>
    GameAnswer? ForeseeMeet(RunState run, JsonElement give)
    {
        if (run.Place != Name || Of(run) is not { } w) return new(null, "Nobody of yours is out there.");
        var (order, seen) = (Meeting(w, give), _land.Foresee(w, Meeting(w, give)));
        if (seen.Refusal is { } why) return new(null, why);
        var resting = Resting(seen.World, order);
        var field = FightOf(seen.World, order.Who, order.With, resting).Ground;
        return new(new MeetPreview(resting, field.GroupBy(g => g.Ground).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => new FieldGround(g.Key, _content.Grounds[g.Key].Name, g.Count())).ToArray(),
            // Who is there and was not seen is told by the fight.
            InIt(seen.World, seen.World.Find(order.With)!).Skip(1).Where(p => w.Memory.Pieces.Any(s => s.Piece.Id == p.Id && s.Day == w.Day && !s.Hearsay)).Select(p => new AlsoThere(p.Id, p.What, p[Marching.Bodies])).ToArray()));
    }

    /// <summary>Whoever is met, and a herd of another kind that stands right beside them: whoever leads one to the other has both
    /// in one fight.</summary>
    static IReadOnlyList<Piece> InIt(World.World w, Piece met) => w.Of(Kinds.Wild).Where(p => p.What != met.What && w.Page.Grid.Distance(p.At, met.At) == 1).OrderBy(p => p.Id, StringComparer.Ordinal).Take(1).Prepend(met).ToArray();

    /// <summary>A fight on the ground they met on, whoever went for whom.</summary>
    RunStep Clash(RunState run, World.World w, string legion, string wildId, bool resting) => _begin(With(run, w) with { News = null }, FightOf(w, legion, wildId, resting));

    Fight FightOf(World.World w, string legion, string wildId, bool resting)
    {
        var (us, wild) = (w.Find(legion)!, w.Find(wildId)!);
        var draw = RandomStream.Of(w.Page.Seed, FormattableString.Invariant($"meet/{wild.Id}/{w.Day}"));
        var opening = _content.Openings.All.FirstOrDefault(o => o.Hold is not null == resting) ?? _content.Openings.All[0];
        var herds = InIt(w, wild).Select(p => (new Herd(p.Id, p.What, p[Herds.Level], p[Marching.Bodies], p.State), p[Herds.Stacks])).ToArray();
        var place = w.Page.ZoneAt(wild.At).Name;
        return WildMaker.Make(_content, draw, herds, opening, foes => LandField.Around(_content, _world, w, wild.At, us.At, opening, foes), resting ? _world.Tuning.Nearer : 0) with
        { From = Name, Title = FormattableString.Invariant($"{string.Join(" and ", herds.Select(h => _content.Species[h.Item1.Species].Called(h.Item1.Bodies)))} at {place}"), Day = w.Day, Where = place };
    }

    public RunStep Settle(RunState run)
    {
        var (w, story) = (Of(run)!, FightStory.Of(_rules, run));
        var herds = InIt(w, w.Find(story.Fight.About!)!);
        var (after, parts) = WildMaker.Paid(_content, run, story);
        var because = FormattableString.Invariant($"fight/{w.Day}/{story.Fight.About}");
        // With the one that was not like them falls what had made it so.
        foreach (var (id, fortune) in herds.Where(h => h.State is not null && story.Remains.Any(r => r.Species == h.What && WildMaker.Felled(r))).Select(h => (h.Id, h.State!)))
        {
            var leaves = Fortunes.First(f => f.Makes == fortune).Leaves;
            (after, parts) = (after.Carrying(leaves), parts.Concat(leaves).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value)));
            var door = new Door(_world, w);
            door.Through(Hand.Player, because, new World.Change.Turn(id, null));
            w = door.World;
        }
        w = _land.Fought(w, because, Ours, story.Remains.Where(r => r.Side == Side.Warband).Sum(r => r.Bodies), herds.Select(h => (h.Id, story.Remains.Where(r => r.Side == Side.Enemy && r.Species == h.What).Sum(r => r.Bodies))).ToArray(), story.Won);
        after = With(after, w, null, parts);
        foreach (var (good, n) in parts)
            after = Tell(after, w, Spoils, $"{because}/{good}", w.Find(Ours)!.At, new[] { "hero" }, new() { ["count"] = n }, new() { ["good"] = good, ["what"] = _content.Goods[good].From ?? story.Fight.Foes[0].Species }, because);
        return RunStep.To(after) with { Goes = Name };
    }

    /// <summary>Where the legion slept, and how the day before had been.</summary>
    NightSpent Night(World.World before, WorldStep step)
    {
        var (us, grid) = (step.World.Find(Ours)!, step.World.Page.Grid);
        var water = Enumerable.Range(0, 6).Select(d => grid.Neighbour(us.At, d)).Append(us.At).Any(h => h >= 0 && Land.GroundAt(_world, step.World, h).Id == _world.Tuning.Stream);
        var camps = us.At == step.World.Page.Camp;
        var (left, day) = before.Find(Ours) is { } then ? (then[Marching.Effort] - step.Told.Where(t => t.What == "moved" && t.Who == Ours).Sum(t => t.Numbers["effort"]), then[Marching.Day]) : (0, 0);
        return new(before.Day, camps ? NightSpent.Camp : NightSpent.Land, water || camps, left == day) { Marched = Marched(left, day) };
    }

    static int Marched(int left, int day) => day == 0 ? 0 : Math.Clamp(100 * (day - left) / day, 0, 100);

    public IReadOnlyList<NightSpent> Nights(RunState run, string where)
    {
        // Who came home today has that day's way behind them already.
        var (day, away, spent) = (run.Day, _world.Tuning.Away, run.Kept.Of<Kept>(Name)?.Spent);
        var before = spent?.Day == day ? Marched(spent.Effort, _world.Tuning.Effort) : 0;
        return Enumerable.Range(1, away).Select(n => NightSpent.Of(day + n - 1, n, away, where, before)).ToArray();
    }

    /// <summary>A contract takes days, and the land does not wait for anybody.</summary>
    public int? Takes => _world.Tuning.Away;

    public RunState Days(RunState run, string where)
    {
        var nights = Nights(run, where);
        if (Of(run) is { } w) run = Lived(run, w, run.Day + nights.Count);
        return nights.Aggregate(run, _table.Night);
    }

    /// <summary>What people in the camp tell of the days the band was away: the last three things worth it.</summary>
    static RunState News(RunState run, World.World w)
    {
        var facts = ChroniclePart.Of(run).Facts;
        var home = facts.LastOrDefault(f => f.Kind == Went.Id && f.Words["way"] == "home")?.Number ?? 0;
        foreach (var f in facts.Where(f => f.Number > home && (f.Kind == Fortune.Id || f.Kind == Omen.Id && f.Words["what"] == "came")).TakeLast(3).ToArray())
            run = run with { Kept = run.Kept.With(ChroniclePart.Name, ChroniclePart.Of(run).Write(Rumour, $"heard/{f.Number}", w.Day, f.Place, f.Who, new Dictionary<string, int> { ["ago"] = w.Day - f.Day }, new Dictionary<string, string> { ["what"] = f.Kind }, new[] { Chronicle.Everyone }, f.Key)) };
        return run;
    }

    // ---- the page

    ToldView Told(World.World w, Happening h) => new(h.What, h.Day, w.Page.Grid.Hexes[h.At], h.Who, h.Whom, h.Numbers);

    MapView View(RunState run, World.World w)
    {
        var (b, c, grid) = (_land.Believed(w), _content, w.Page.Grid);
        var (land, us) = (_world.Lands[w.Page.Land], Ready(run, w).Find(Ours));
        Hex Place(int h) => grid.Hexes[h];
        var hexes = Enumerable.Range(0, grid.Count).ToArray();
        return new(_pages.Brief(run), land.Name, land.Text, w.Day, w.Page.Wide, _world.Grounds.ToDictionary(g => g.Sign, g => g.Id),
            hexes.Chunk(w.Page.Wide).Select(row => new string(row.Select(h => b.GroundAt(h)?.Sign ?? ' ').ToArray())).ToArray(),
            hexes.Select(h => b.SeenOn(h) == 0 ? -1 : w.Day - b.SeenOn(h)).ToArray(), Place(b.Camp),
            b.Names.Select(n => new PlaceName(n.Zone.Name, Place(n.Zone.Centre), n.Seen)).ToArray(),
            b.Legions.Select(l => new LegionView(l.Id, run.Hero.Name, run.Hero.Species, Place(l.At), new(l[Marching.Effort], l[Marching.Day]), l[Marching.Creeps] > 0, l[Marching.Goal] is > 0 and var goal ? Place(goal - 1) : null, l.At == b.Camp, _moods.NoticedAt(l),
                run.People.Where(p => p.Legion is null && p.Id != RunState.HeroId).Select(p => new MarchingStack(p.Species, p.Name, 1)).Concat(With(run).Select(s => new MarchingStack(s.Species, c.Species[s.Species].Name, s.Bodies))).ToArray())).ToArray(),
            Threatened(w), Sky(w),
            b.Pieces.Where(s => s.Piece.Kind == Kinds.Omen).Select(s => (Of: s.Piece, Rule: _world.Rules[s.Piece.What])).Select(o => new OmenView(o.Rule.Id, o.Rule.Name, o.Rule.Text, Place(o.Of.At), o.Of[Warden.Due] - w.Day, o.Rule.Lays ?? "")).ToArray(),
            ChroniclePart.Of(run).Facts.Where(f => f.Kind == Rumour.Id && f.Day == w.Day).Select(f => Told(f, ChroniclePart.Of(run).Facts.First(x => x.Key == f.Because))).ToArray(),
            _world.Deeds.All.Select(d => new DeedView(d.Id, d.Name, d.Text, us is null ? d.Effort : d.Price(us[Marching.Bodies], us[Marching.Day]), us is not null && (d.From.Count == 0 || us[d.Id] > 0),
                _world.Grounds.Where(g => g.Changes.ContainsKey(d.Id)).ToDictionary(g => g.Id, g => g.Changes[d.Id]), Givers(d))).ToArray(),
            b.Pieces.Where(s => s.Piece.Kind is Kinds.Wild or Kinds.Thing).Select(s => Piece(run, s, w.Day, Place(s.Piece.At), s.Day == w.Day && !s.Hearsay && w.Find(s.Piece.Id) is { } now && now[Moods.Willing] == w.Day ? _moods.Asks(now, WorthOf(run)) : null)).ToArray(),
            // A tale may hold tracks that lost their kind, from before they said it themselves.
            b.Pieces.Where(s => s.Piece.Kind == Kinds.Sign && w.Day - s.Piece.Since < _world.Tuning.SignDays && _content.Species.Has(s.Piece.What)).Select(s => new TrackView(Place(s.Piece.At), Place(s.Piece.At) + Hex.Directions[s.Piece[Marching.Way]], w.Day - s.Piece.Since, s.Piece.What, _content.Species[s.Piece.What].Name, s.Piece[Marching.Bodies])).ToArray(),
            new Dictionary<string, int> { ["fight"] = _world.Tuning.Fight, ["creep"] = _world.Tuning.CreepCost, ["crouch"] = _world.Tuning.Crouch },
            _world.Grounds.ToDictionary(g => g.Id, g => c.WordOf(g.Id)!),
            run.Goods.Select(g => Good(g.Key, g.Value)).ToArray(),
            run.News is { } news && run.Kept.Of<Kept>(Name)?.Parts is { } parts ? new FightNews(news.Won, news.Xp, news.Levelled, parts.Select(g => Good(g.Key, g.Value)).ToArray()) : null);
    }

    /// <summary>On how many days somebody has seen creatures of that kind.</summary>
    internal static int Watched(RunState run, string species) => ChroniclePart.Of(run).Read(kinds: new[] { Saw.Id }).Where(f => f.Words["what"] == species).Select(f => f.Day).Distinct().Count();

    HeardView Told(World.Fact rumour, World.Fact of) => of.Kind == Fortune.Id
        ? new(_content.Traits[of.Words["trait"]].Name, _content.Species[of.Words["what"]].One, _world.Things[of.Words["thing"]].Name, of.Place, rumour.Numbers["ago"])
        : new(_world.Rules[of.Who[0]].Name, null, null, of.Place, rumour.Numbers["ago"]);

    IEnumerable<Finds> Fortunes => _world.Things.All.SelectMany(t => t.States.Values).Select(s => s.Finds).OfType<Finds>();

    FortuneView FortuneOf(Finds f, string? name) => new(name, _content.Traits[f.Makes].Name, _content.Traits[f.Makes].Text, f.By.Select(s => _content.Species[s].Name).ToArray(), f.Draws, f.Within, f.Chance, f.Leaves.Select(g => Good(g.Key, g.Value)).ToArray());

    /// <summary>Whoever looks at the sky sees two days ahead.</summary>
    SkyView Sky(World.World w) => Weather.On(_world, w.Page, w.Day) is var now ? new(now.Word, now.Since, now.Left < 2 ? now.Left + 1 : null) : null!;

    /// <summary>What would give a deed to a legion that cannot do it: a few skills, by name.</summary>
    IReadOnlyList<string> Givers(DeedEntry d) => _content.Skills.All.Where(s => s.Tags.Append(s.Shape.ToString()).Append(s.Id).Any(d.From.Contains)).Take(3).Select(s => s.Name).ToArray();

    GoodView Good(string id, int n) => new(id, _content.Goods[id].Name, _content.Goods[id].Text, n, _content.Recipes.All.Where(r => r.Needs.ContainsKey(id)).Select(r => r.Name).ToArray());

    LandPiece Piece(RunState run, Sighting s, int day, Hex at, int? asks)
    {
        var (p, ago) = (s.Piece, day - s.Day);
        if (p.Kind == Kinds.Wild)
        {
            var species = _content.Species[p.What];
            return new(p.Id, p.Kind, p.What, species.Called(p[Marching.Bodies]), species.Text, at, ago, s.Hearsay, p[Marching.Bodies], p[Herds.Level], _moods.MoodOf(p, WorthOf(run)), null, Array.Empty<UseView>(),
                p.State is { } trait ? FortuneOf(Fortunes.First(f => f.Makes == trait), WildMaker.NameOf(_content, p.Id)) : null, asks, p[Herds.Home] > 0 && Watched(run, p.What) >= _content.Tuning.Watch ? Of(run)!.Page.Grid.Hexes[p[Herds.Home] - 1] : null,
                // Of whom they have eyes for, no more is told than anybody of ours can see.
                ago == 0 && !s.Hearsay ? Herds.Bound(_content, Of(run)! with { Pieces = Of(run)!.Memory.Pieces.Where(x => x.Day == day && !x.Hearsay).Select(x => x.Piece).ToArray() }, p) : null);
        }
        var (thing, state) = (_world.Things[p.What], _world.Things[p.What].States[p.State!]);
        return new(p.Id, p.Kind, p.What, thing.Name, $"{thing.Text} {state.Text}", at, ago, s.Hearsay, 0, 0, null, state.Name, state.Uses.Select(u => new UseView(u.With, _world.Deeds.Find(u.With)?.Name, u.Effort, u.Gives.Select(g => Good(g.Key, g.Value)).ToArray(), u.Sees)).ToArray(), state.Finds is { } finds ? FortuneOf(finds, null) : null, null, null, null);
    }
}

/// <summary>The field of a fight is the land it is fought on: the hexes around those who were met, turned so that the player
/// comes from where they came.</summary>
internal static class LandField
{
    public static IReadOnlyList<GroundAt> Around(RpgContent c, WorldContent world, World.World w, int centre, int from, OpeningEntry opening, IReadOnlyList<Foe> foes)
    {
        var (page, starts, field) = (w.Page.Grid, c.Tuning.Starts, Grid.Hexagon(c.Tuning.Board.Radius));
        var turns = (page.Hexes[centre].DirectionTo(page.Hexes[from]) - default(Hex).DirectionTo(starts.Hero) + 6) % 6;
        var free = opening.Melee.Concat(opening.Ranged).Append(starts.Hero).Concat(starts.Stacks).ToHashSet();
        var board = new Dictionary<int, string>();
        for (var i = 0; i < field.Count; i++)
        {
            var there = page.IndexOf(page.Hexes[centre] + Turned(field.Hexes[i], turns));
            var ground = there < 0 ? c.PlainGround : c.Grounds[Land.GroundAt(world, w, there).Id];
            if (!ground.Plain && !(free.Contains(field.Hexes[i]) && ground.BlocksMove)) board[i] = ground.Id;
        }
        // A ridge may lie right between the two: whoever met found a way through it.
        while (!BoardMaker.Connected(c, board, foes))
            board.Remove(board.Where(g => c.Grounds[g.Value].BlocksMove).Select(g => g.Key).OrderBy(i => field.Hexes[i].DistanceTo(default)).ThenBy(i => i).First());
        return board.OrderBy(g => g.Key).Select(g => new GroundAt(field.Hexes[g.Key], g.Value)).ToArray();
    }

    static Hex Turned(Hex h, int times)
    {
        for (var i = 0; i < times; i++) h = new(-h.R, h.Q + h.R);
        return h;
    }
}
