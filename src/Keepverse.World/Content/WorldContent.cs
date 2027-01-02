using System.Text.Json;

namespace Keepverse.World;

/// <summary>The numbers of the land.</summary>
public sealed class WorldTuning
{
    /// <summary>What a legion can do in one day.</summary>
    public int Effort { get; }
    /// <summary>A fight costs this much of it.</summary>
    public int Fight { get; }
    public int Sight { get; }
    public int CreepSight { get; }
    /// <summary>Creeping costs so many times the effort.</summary>
    public int CreepCost { get; }
    /// <summary>Getting down costs so much, and getting up nothing.</summary>
    public int Crouch { get; }
    /// <summary>A way that turns out so much dearer than it looked is not simply walked.</summary>
    public int Detour { get; }
    /// <summary>A beaten legion falls back so many steps.</summary>
    public int FallBack { get; }
    /// <summary>Of a land never entered, so many parts are known by name.</summary>
    public int Landmarks { get; }
    /// <summary>So many days a track can be read.</summary>
    public int SignDays { get; }
    /// <summary>So many days a contract keeps the band away.</summary>
    public int Away { get; }
    /// <summary>So many hexes closer an ambush begins.</summary>
    public int Nearer { get; }
    /// <summary>So many days after it was told, nobody believes a thing any more that nobody has gone to see.</summary>
    public int Told { get; }
    /// <summary>So many days at least lie between one harm and the next.</summary>
    public int HarmGap { get; }
    /// <summary>The grounds a land is forged of beside the plain one.</summary>
    public string Ridge { get; }
    public string Stream { get; }
    public string Thicket { get; }
    /// <summary>What grows over a way.</summary>
    public string Gate { get; }
    readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> _words;

    internal WorldTuning(Node n)
    {
        (Effort, Fight, Sight, CreepSight, CreepCost) = (n.Int("effort"), n.Int("fight"), n.Int("sight"), n.Int("creepSight"), n.Int("creepCost"));
        (Crouch, Detour) = (n.Int("crouch"), n.Int("detour"));
        (FallBack, Landmarks, SignDays, HarmGap, Away, Nearer, Told) = (n.Int("fallBack"), n.Int("landmarks"), n.Int("signDays"), n.Int("harmGap"), n.Int("away"), n.Int("nearer"), n.Int("told"));
        (Ridge, Stream, Thicket, Gate) = (n.Text("ridge"), n.Text("stream"), n.Text("thicket"), n.Text("gate"));
        _words = n.Map("words", (all, kind) => (IReadOnlyDictionary<string, int>)Read(all.Child(kind))).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        n.End();

        static Dictionary<string, int> Read(Node of) => of.All((c, k) => c.Int(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
    }

    /// <summary>What a word of a land's record stands for: "much" brush.</summary>
    public int Means(string kind, string word) => _words.TryGetValue(kind, out var of) && of.TryGetValue(word, out var n) ? n
        : throw new ContentException($"tuning.json: '{word}' says nothing about {kind}");
}

/// <summary>Everything the land is made of, read strictly from a folder.</summary>
public sealed class WorldContent
{
    public static readonly IReadOnlyList<string> Files = new[] { "tuning", "deeds", "grounds", "things", "rules", "lands", "places", "roads" };

    public WorldTuning Tuning { get; }
    public IReadOnlyList<LandGround> Grounds { get; }
    public Book<DeedEntry> Deeds { get; }
    public Book<ThingEntry> Things { get; }
    public Book<RuleEntry> Rules { get; }
    public Book<LandEntry> Lands { get; }
    public Book<PlaceEntry> Places { get; }
    public Book<RoadEntry> Roads { get; }

    readonly IReadOnlyDictionary<string, LandGround> _byId;
    readonly IReadOnlyDictionary<char, LandGround> _bySign;

    public static WorldContent Load(string folder) => Parse(Files.ToDictionary(f => f,
        f => Path.Combine(folder, f + ".json") is var path && File.Exists(path) ? File.ReadAllText(path) : throw new ContentException($"{path}: the file is missing")));

    public static WorldContent Parse(IReadOnlyDictionary<string, string> files) => new(files);

    WorldContent(IReadOnlyDictionary<string, string> files)
    {
        JsonElement Root(string file)
        {
            try { return JsonDocument.Parse(files[file]).RootElement; }
            catch (JsonException e) { throw new ContentException($"{file}.json: {e.Message}"); }
        }
        Tuning = new(new Node(Root("tuning"), "tuning.json"));
        Deeds = Book<DeedEntry>.Read("deeds.json", Root("deeds"), n => new(n.Text("id"), n.Text("name"), n.Text("text"), n.Int("effort"), n.Texts("from"), n.Flag("shared")), only: true);
        Grounds = Root("grounds").EnumerateArray().Select((e, i) => Ground(new Node(e, $"grounds.json, {i + 1}"))).ToArray();
        (_byId, _bySign) = (Grounds.ToDictionary(g => g.Id, StringComparer.Ordinal), Grounds.ToDictionary(g => g.Sign));
        Things = Book<ThingEntry>.Read("things.json", Root("things"), Thing, only: true);
        Rules = Book<RuleEntry>.Read("rules.json", Root("rules"), Rule, only: true);
        Lands = Book<LandEntry>.Read("lands.json", Root("lands"), Land, only: true);
        foreach (var g in new[] { Tuning.Ridge, Tuning.Stream, Tuning.Thicket, Tuning.Gate }) _ = this[g];
        foreach (var g in Grounds)
        {
            foreach (var (deed, to) in g.Changes) (_, _) = (Deeds[deed], this[to]);
            foreach (var deed in g.Gives.Keys) if (!g.Changes.ContainsKey(deed)) throw new ContentException($"grounds.json, {g.Id}: '{deed}' does nothing there and gives nothing");
            if (g.After is { } after) _ = this[after.To ?? throw new ContentException($"grounds.json, {g.Id}: there is always some ground")];
            if (g.Spreads is { } s) foreach (var over in s.Over.Append(s.To)) _ = this[over];
        }
        foreach (var use in Things.All.SelectMany(t => t.States.Values).SelectMany(s => s.Uses))
        {
            if (use.With.StartsWith("deed.", StringComparison.Ordinal)) _ = Deeds[use.With];
            if (use.Lays is { } lays) foreach (var g in lays.Over.Append(lays.To)) _ = this[g];
        }
        // Nobody is ever shut in: whoever has time gets through.
        if (!this[Tuning.Gate].Changes.Keys.Any(d => Deeds[d].From.Count == 0)) throw new ContentException("tuning.json, gate: there is nothing everybody can do about it");
        foreach (var l in Lands.All)
            foreach (var s in l.Things)
            {
                _ = Things[s.What];
                if (s.Beside is { } ground) _ = this[ground];
            }
        Places = Book<PlaceEntry>.Read("places.json", Root("places"), Place, only: true);
        Roads = Book<RoadEntry>.Read("roads.json", Root("roads"), Road, only: true);
        if (Places.All.Count == 0 || Places.All[0] is not { Land: not null, Opens: null }) throw new ContentException("places.json: a tale begins at the first, on a land everybody knows the way to");
        if (Lands.All.FirstOrDefault(l => Places.All.Count(p => p.Land == l.Id) != 1) is { } lost) throw new ContentException($"places.json: '{lost.Id}' lies around one of them, and no more");
        if (Roads.All.Count(r => r.Great) != 1 || Roads.All.Any(r => r.Great && r.Water)) throw new ContentException("roads.json: one of them is the great one, and it has no water");
        _ = Web.Of(this, 0);
    }

    public LandGround this[string ground] => _byId.TryGetValue(ground, out var g) ? g : throw new ContentException($"grounds.json: no ground '{ground}'");
    public LandGround this[char sign] => _bySign.TryGetValue(sign, out var g) ? g : throw new ContentException($"grounds.json: no ground is written '{sign}'");

    /// <summary>What is under everything, and what nobody has seen is taken for.</summary>
    public LandGround Plain => Grounds[0];

    static LandGround Ground(Node n)
    {
        var g = new LandGround(n.Text("id"), n.Has("cost") ? n.Int("cost") : null, n.Flag("hides"), n.Text("sign") is { Length: 1 } s ? s[0] : throw n.Wrong("'sign' must be one letter"), n.Flag("tracks"), n.Flag("holds"),
            n.Map("on", (c, k) => c.Text(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal),
            n.Map("gives", (c, k) => (IReadOnlyDictionary<string, int>)c.Map(k, (g, good) => g.Int(good)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), n.Has("after") ? After(n.Child("after")) : null, n.Has("spreads") ? Spreads(n.Child("spreads")) : null);
        n.End();
        return g;
    }

    static Spread Spreads(Node n)
    {
        var s = new Spread(n.Texts("over"), n.Text("to"), n.Int("chance"), n.Int("wet", n.Int("chance")));
        n.End();
        return s;
    }

    static ThingEntry Thing(Node n)
    {
        var states = n.Map("states", (all, name) => State(name, all.Child(name))).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        var t = new ThingEntry(n.Text("id"), n.Text("name"), n.Text("text"), n.Text("start"), states);
        foreach (var to in states.Values.SelectMany(s => s.Uses.Select(u => u.To).Append(s.After?.To).Append(s.Finds?.To).OfType<string>()).Append(t.Start))
            if (!states.ContainsKey(to)) throw n.Wrong($"there is no state '{to}'");
        if (states.Values.All(s => s.Uses.Count == 0)) throw n.Wrong("nobody can do anything with it");
        return t;
    }

    static ThingState State(string name, Node n)
    {
        var s = new ThingState(n.Text("name"), n.Text("text"), n.Children("on").Select(u =>
        {
            var use = new Use(u.Text("with"), u.Text("to"), u.Int("effort", 0), u.Map("gives", (c, k) => c.Int(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), u.Int("sees", 0), u.Has("lays") ? LaysOf(u.Child("lays")) : null);
            if (use.Gives.Count == 0 && use.Sees == 0 && use.Lays is null && use.To == name) throw u.Wrong("nothing comes of it");
            u.End();
            return use;
        }).ToArray(), n.Has("after") ? After(n.Child("after")) : null, n.Has("finds") ? FindsOf(n.Child("finds")) : null);
        n.End();
        return s;
    }

    RuleEntry Rule(Node n)
    {
        var w = n.Child("when");
        var (weather, days) = (w.Text("weather"), w.Int("days"));
        w.End();
        if (weather is not (Weather.Dry or Weather.Wet)) throw n.Wrong($"there is no '{weather}' weather");
        var r = new RuleEntry(n.Text("id"), n.Text("name"), n.Text("text"), weather, days, n.Int("chance"), n.Int("rest"), n.Int("warns"), n.Flag("harms"), this[n.Text("ground")].Id, n.TextOrNull("beside"), n.TextOrNull("lays"), n.Int("within", 0), n.TextOrNull("puts"), n.Flag("shows"), n.Flag("stays"));
        if (r.Beside is { } beside) _ = this[beside];
        if (r.Lays is { } lays) _ = this[lays];
        if (r.Puts is { } puts) _ = Things[puts];
        if (r.Lays is null == r.Puts is null) throw n.Wrong("it either lays a ground or puts a thing");
        return r.Harms && r.Warns < 2 ? throw n.Wrong("harm is announced two days before, or more") : r;
    }

    static Finds FindsOf(Node n)
    {
        var f = new Finds(n.Texts("by"), n.Int("draws", 0), n.Int("within"), n.Int("chance"), n.Text("to"), n.Text("makes"), n.Map("leaves", (c, k) => c.Int(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));
        n.End();
        return f;
    }

    static Lays LaysOf(Node n)
    {
        var l = new Lays(n.Texts("over"), n.Text("to"), n.Int("within"));
        n.End();
        return l;
    }

    static Later After(Node n)
    {
        var l = new Later(n.Int("days"), n.TextOrNull("to"));
        n.End();
        return l;
    }

    static WayIn Way(Node n)
    {
        var w = new WayIn(n.Text("land"), n.Int("parts"));
        n.End();
        return w;
    }

    PlaceEntry Place(Node n)
    {
        var land = n.TextOrNull("land") is { } id ? Lands[id] : null;
        var p = new PlaceEntry(n.Text("id"), land?.Name ?? n.Text("name"), land?.Text ?? n.Text("text"), land?.Id, n.Has("opens") ? Way(n.Child("opens")) : null, n.Int("kitchen", 0), n.Flag("peddler"));
        return p.Opens is { } way && way.Parts > Lands[way.Land].Zones.Count ? throw n.Wrong($"{way.Land} has no {way.Parts} parts") : p;
    }

    RoadEntry Road(Node n)
    {
        var r = new RoadEntry(n.Text("id"), n.Text("name"), n.Text("text"), n.Numbers("days") is { Count: 2 } days ? ((int)days[0], (int)days[1]) : throw n.Wrong("'days' are the fewest and the most"), this[n.Text("ground")].Id, n.Flag("water"), n.Int("finds"), n.Flag("great"));
        return r.Days.Least < 1 || r.Days.Most < r.Days.Least ? throw n.Wrong("'days' begin at 1, and the fewest come first") : r;
    }

    LandEntry Land(Node n)
    {
        IReadOnlyList<Stand> Stands(string field) => n.Children(field).Select(s => { var x = new Stand(s.Text("what"), s.Int("zone"), s.Flag("near"), s.TextOrNull("beside"), s.Flag("later")); s.End(); return x; }).ToArray();
        var l = new LandEntry(n.Text("id"), n.Text("name"), n.Text("text"), n.Int("wide"), n.Int("high"), n.Texts("zones"), n.Text("spare"), n.Text("ridges"), n.Text("gates"), n.Text("brush"), n.Text("water"), n.Text("stone"),
            Stands("wild"), Stands("things"), n.Texts("names"));
        if (l.Zones.Count < 3) throw n.Wrong("a land has three parts or more");
        if (l.Names.Count < l.Zones.Count) throw n.Wrong("there are fewer names than parts");
        foreach (var (kind, word) in new[] { ("spare", l.Spare), ("ridges", l.Ridges), ("gates", l.Gates), ("brush", l.Brush), ("water", l.Water), ("stone", l.Stone) }) _ = Tuning.Means(kind, word);
        foreach (var s in l.Wild.Concat(l.Things))
            if (s.Zone < 0 || s.Zone >= l.Zones.Count) throw n.Wrong($"there is no part {s.Zone}");
        return l;
    }
}
