using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>One JSON record to one typed record. <see cref="RpgContent"/> refuses leftover fields.</summary>
internal sealed class EntryReader
{
    readonly Tuning _tuning;

    public EntryReader(Tuning tuning) => _tuning = tuning;

    Vocabulary Known => _tuning.Vocabulary;

    public static AttributeEntry Attribute(Node n, Vocabulary words) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.Text("posture"), n.Children("perPoint").Select(p =>
    {
        var channel = p.Text("number");
        if (!words.HasChannel(channel)) throw p.Wrong($"unknown channel '{channel}'");
        var gift = new PointGift(channel, p.Word<Op>("op"), (double)p.Number("amount"), GiftSpec.Scope(p, "for", words));
        p.End();
        return gift;
    }).ToArray());

    public static PoolEntry Pool(Node n, Vocabulary words)
    {
        LowRule? low = null;
        string? empty = null;
        if (n.Has("low"))
        {
            var l = n.Child("low");
            low = new LowRule(l.Int("below") is var below and >= 1 and <= 100 ? below : throw l.Wrong("field 'below' must be from 1 to 100"), l.Text("status"));
            l.End();
        }
        if (n.Has("empty"))
        {
            var e = n.Child("empty");
            empty = e.Text("status");
            e.End();
        }
        int Least0(string field) => n.Int(field) is var v and >= 0 ? v : throw n.Wrong($"field '{field}' must be at least 0");
        // Health was a number of the body before there were pools.
        var there = n.IsText("most") ? n.Text("most") : null;
        if (there is not null && !words.HasChannel(there)) throw n.Wrong($"most: unknown channel '{there}'");
        return new(n.Text("id"), n.Text("name"), n.Text("text"), TagSet.Of(n.Text("tag")), there is null ? Least0("most") : 0, Least0("back"), Least0("inFight"), low, empty, there);
    }

    public SkillEntry Skill(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.Word<Slot>("slot"), GiftSpec.Tags(n, "tags", Known), n.Word<Shape>("shape"),
        n.Int("range"), n.Int("radius", 0), n.Number("coef", 0), n.Int("cooldown"), n.Int("push", 0), n.Int("pull", 0), n.Int("chains", 0), n.Int("stacks", 1),
        n.Number("ward", 0), n.Number("heal", 0), n.Number("order", 0), n.Flag("cleanses"), n.Flag("prepared"), n.TextOrNull("status"),
        n.TextOrNull("makes"), n.TextOrNull("marks"), n.Flag("swaps"), n.Flag("stands"), n.Flag("follows"), Need(n), n.Flag("blind"), n.Int("time", 0))
    {
        Costs = n.Map("costs", (c, k) => c.Int(k)).ToDictionary(x => x.Key, x => x.Value),
        Deadly = n.Flag("deadly"),
        Raises = n.Number("raises", 0),
        Leech = n.Number("leech", 0),
        Everybody = n.Flag("everybody"),
    };

    IReadOnlyList<string> EndsAt(Node n) => !n.Has("endsAt") ? Array.Empty<string>()
        : n.Texts("endsAt").Select(m => Known.Moments.Contains(m) ? m : throw n.Wrong($"'{m}' is not a moment: {string.Join(", ", Known.Moments)}")).ToArray();

    public StatusEntry Status(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), OneTag(n), n.Flag("bad"), n.Number("rounds", 0), n.Int("max"), n.Word<Stacking>("stacking"),
        n.Number("startTick", 0), n.Number("hexTick", 0), n.Number("hitMore", 0), n.Number("hitMoreMax", 0), n.Int("freezeAt", 0), n.Flag("absorbs"), EndsAt(n), n.Flag("untilTurn"), n.Flag("redirects"), Gifts(n)) { Stance = Stance(n), Layer = n.Int("layer", 0) };

    static StanceRule? Stance(Node n)
    {
        if (!n.Has("stance")) return null;
        var s = n.Child("stance");
        var rule = new StanceRule(s.Text("pool"), s.Number("stops"), s.TextOrNull("against"), s.Number("half", 1), s.Int("drain"), s.Int("eachRound"), s.Number("riposte"), s.Number("most"));
        s.End();
        return rule;
    }

    public static ElementEntry Element(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.TextOrNull("status"),
        n.Map("changes", (c, k) => c.Text(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), n.TextOrNull("conducts"), n.Number("conductShare", 0))
    {
        Plain = n.Flag("plain"), Parts = n.Map("parts", (c, k) => c.Number(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), Strong = n.Has("strong") ? n.Texts("strong") : Array.Empty<string>(),
    };

    public GroundEntry Ground(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.Flag("plain"), n.Flag("blocksMove"), n.Flag("blocksSight"), n.Flag("breaks"),
        n.Number("cover", 0), n.Int("coverFrom", 0), OneTag(n), n.Int("cost", 1), n.Int("slides", 0), n.TextOrNull("grants"), n.Number("grantShare", 0),
        n.TextOrNull("clears"), n.Int("lasts", 0), n.TextOrNull("spreadsTo"));

    public SpeciesEntry Species(Node n)
    {
        var m = n.Child("mind");
        var mind = new Mind(m.Text("about"), m.Number("damage"), m.Number("kill"), m.Number("lone"), m.Number("status"), m.Number("heal"), m.Number("friends"), m.Int("keep"), m.Number("packs", 0));
        m.End();
        var b = n.Child("blow");
        var blow = new Blow(b.Number("power"), b.Int("range"), GiftSpec.Tags(b, "tags", Known));
        b.End();
        var share = n.Map("share", (c, k) => _tuning.Scores.Contains(k) ? c.Int(k) : throw c.Wrong($"'{k}' is not an attribute")).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        if (share.Values.Sum() != SpeciesEntry.WholeShare) throw n.Wrong($"share: the parts add up to {share.Values.Sum()}, not {SpeciesEntry.WholeShare}");
        FoeRule? foe = null;
        if (n.Has("foe"))
        {
            var f = n.Child("foe");
            foe = new FoeRule(f.Int("from"), f.Flag("champion"), f.Flag("support"), f.Int("chance", 100));
            f.End();
        }
        WildRule? wild = null;
        if (n.Has("wild"))
        {
            var w = n.Child("wild");
            wild = new WildRule(w.Text("habit"), w.Int("least"), w.Texts("grounds"), w.Text("mood"), w.Text("sleepsIn"), w.Text("drinksAt"), w.Texts("rounds").Select(r => Enum.TryParse<Haunt>(r, ignoreCase: true, out var h) ? h : throw w.Wrong($"'{r}' is no part of a day")).ToArray() is { Length: > 0 } rounds ? rounds : throw w.Wrong("its days have no rounds"), w.Int("range"), w.Int("roams"), w.Int("from", 1), w.Int("most", int.MaxValue), w.Has("hunts") ? Hunts(w.Child("hunts")) : null);
            if (wild.Hunts is not null != wild.Rounds.Contains(Haunt.Hunt)) throw w.Wrong("who hunts has a day for it, and nobody else has");
            w.End();
        }
        return new(n.Text("id"), n.Text("name"), n.TextOrNull("one") ?? n.Text("name"), n.Text("text"), n.Number("hp"), n.Number("armour"), n.Int("move"), n.Int("speed"), blow, share,
            n.Number("cost"), n.Int("tier") is var tier and >= 1 and <= 10 ? tier : throw n.Wrong("field 'tier' must be from 1 to 10"), n.Word<Roster.Rung>("rarity"), foe, wild, n.Texts("skills"), n.Texts("traits"), Gifts(n), mind) { Elements = n.Has("elements") ? n.Texts("elements") : Array.Empty<string>() };
    }

    public TraitEntry Trait(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), Gifts(n));

    public BaseEntry Base(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.Word<GearSlot>("slot"), n.Flag("made"), Gifts(n));

    public GoodEntry Good(Node n) => new(n.Text("id"), n.Text("name"), n.TextOrNull("one") ?? n.Text("name"), n.Text("text"), n.TextOrNull("from"), n.Texts("asks"), n.Texts("spoils"), AtLeastOne(n, "weight"), AtLeastOne(n, "perSlot"), AtLeastOne(n, "worth"),
        n.Has("tags") ? GiftSpec.Scope(n, "tags", Known) : throw n.Wrong("field 'tags' is missing"))
    {
        Feeds = Maybe(n, "feeds"), Waters = Maybe(n, "waters"), Keeps = Maybe(n, "keeps"), Holds = n.TextOrNull("holds"), Off = n.Map("off", AtLeastOne).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal),
    };

    static Hunting Hunts(Node n)
    {
        var h = new Hunting(n.Texts("eats"), AtLeastOne(n, "takes"), n.Map("through", (c, k) => c.Text(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), AtLeastOne(n, "effort"));
        n.End();
        return h;
    }

    static int Maybe(Node n, string field) => n.Has(field) ? AtLeastOne(n, field) : 0;

    static int AtLeastOne(Node n, string field) => n.Int(field) is var v and >= 1 ? v : throw n.Wrong($"field '{field}' must be at least 1");

    public static RecipeEntry Recipe(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.Text("makes"), Price(n, "needs"), n.TextOrNull("after"));

    public AffixEntry Affix(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.Texts("slots").Select(s =>
        Enum.TryParse<GearSlot>(s, ignoreCase: true, out var slot) ? slot : throw n.Wrong($"unknown slot '{s}'")).ToArray(), Gifts(n));

    public FabledEntry Fabled(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.Text("base"), Gifts(n));

    public NodeEntry Node(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.TextOrNull("arm"), n.Int("x"), n.Int("y"), n.Texts("links"), Need(n), Price(n, "asks"), Gifts(n));

    /// <summary>A price in goods. Nothing that makes anybody stronger is free, so it cannot be empty.</summary>
    static IReadOnlyDictionary<string, int> Price(Node n, string field) => n.Map(field, (c, k) => AtLeastOne(c, k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal) is { Count: > 0 } price ? price : throw n.Wrong($"field '{field}' must name a price");

    public TwistEntry Twist(Node n)
    {
        ClosingRing? ring = null;
        LateStack? late = null;
        if (n.Has("ring"))
        {
            var r = n.Child("ring");
            ring = new ClosingRing(r.Int("round"), r.Text("ground"));
            r.End();
        }
        if (n.Has("late"))
        {
            var l = n.Child("late");
            late = new LateStack(l.Int("round"), l.Number("budget"));
            l.End();
        }
        var to = n.TextOrNull("to");
        if (to is not null and not "all" and not "enemy") throw n.Wrong($"unknown side '{to}'");
        return new(n.Text("id"), n.Text("name"), n.Text("text"), to == "all", Gifts(n), ring, late, n.Flag("mirror"));
    }

    public static OpeningEntry Opening(Node n)
    {
        HoldRule? hold = null;
        if (n.Has("hold"))
        {
            var h = n.Child("hold");
            hold = new HoldRule(h.Int("near"), h.Int("round"), h.Text("call"));
            h.End();
        }
        return new(n.Text("id"), n.Text("name"), n.Text("text"), n.Int("from"), n.Hexes("melee"), n.Hexes("ranged"), n.TextOrNull("cover"), hold);
    }

    public PresetEntry Preset(Node n) => new(n.Text("id"), n.Text("name"), n.Text("text"), n.Text("species"), n.Text("weapon"), n.Text("stack"),
        n.Map("scores", (c, k) => _tuning.Scores.Contains(k) ? c.Int(k) : throw c.Wrong($"'{k}' is not an attribute")).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));

    IReadOnlyList<GiftSpec> Gifts(Node n)
    {
        var id = n.Text("id");
        return n.Children("gifts").Select((g, i) => GiftSpec.Read(g, $"{id}/{i}", _tuning)).ToArray();
    }

    Need Need(Node n) => GiftSpec.ReadNeed(n, _tuning.Scores);

    TagSet OneTag(Node n) => n.TextOrNull("tag") is not { } tag ? TagSet.Any
        : Known.Tags.Contains(tag) ? TagSet.Of(tag) : throw n.Wrong($"unknown tag '{tag}'");
}
