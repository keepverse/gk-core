namespace Keepverse.Rpg.Tests;

/// <summary>The three presets, grown the way their players would, and five who put every point in one
/// attribute.</summary>
sealed record GrownHero(string Name, string Species, IReadOnlyDictionary<string, int> Scores, string Nodes, Item[] Gear, int Level)
{
    public static GrownHero Of(string path, int level) => (path, level) switch
    {
        ("Ram", 1) => new(path, "species.korrin", Pack.Scores(4, 1, 1, 3, 1), "", Start("hook-axe"), 1),
        ("Ram", 3) => new(path, "species.korrin", Pack.Scores(7, 1, 1, 4, 1), "heavy-hands follow-through", new[] { I("hook-axe", 3, "keen"), I("coat", 3, "stout") }, 3),
        ("Ram", 5) => new(path, "species.korrin", Pack.Scores(9, 1, 1, 5, 2), "heavy-hands follow-through ram-the-wall thick-blood",
            new[] { I("hook-axe", 5, "keen"), I("plate", 5, "stout") }, 5),
        ("Ram", 6) => new(path, "species.korrin", Pack.Scores(9, 1, 2, 6, 2), "heavy-hands follow-through ram-the-wall breakwater thick-blood",
            new[] { I("hook-axe", 6, "keen"), I("plate", 6, "stout") }, 6),
        ("Ram", 10) => new(path, "species.korrin", Pack.Scores(12, 3, 3, 6, 4), "heavy-hands follow-through ram-the-wall breakwater thick-blood answer-back tempered kindling-mind drilled",
            new[] { I("hook-axe", 10, "keen", "heavy-handed", "leeching"), I("plate", 10, "stout", "plated", "captains"), I("drum", 10, "stout", "keen", "brisk") }, 10),
        ("Kiln", 1) => new(path, "species.ashling", Pack.Scores(3, 1, 4, 1, 1), "", Start("ember-staff"), 1),
        ("Kiln", 3) => new(path, "species.ashling", Pack.Scores(3, 3, 6, 1, 1), "kindling-mind wide-weather", new[] { I("ember-staff", 3, "smouldering"), I("coat", 3, "stout") }, 3),
        ("Kiln", 5) => new(path, "species.ashling", Pack.Scores(3, 3, 8, 3, 1), "kindling-mind wide-weather flashpoint thick-blood",
            new[] { I("ember-staff", 5, "keen", "smouldering"), I("coat", 5, "stout"), I("lens", 5) }, 5),
        ("Kiln", 6) => new(path, "species.ashling", Pack.Scores(3, 3, 9, 4, 1), "kindling-mind wide-weather flashpoint far-weather thick-blood",
            new[] { I("ember-staff", 6, "keen", "smouldering"), I("coat", 6, "stout"), I("lens", 6) }, 6),
        ("Kiln", 10) => new(path, "species.ashling", Pack.Scores(4, 3, 12, 7, 2), "kindling-mind wide-weather flashpoint far-weather tempered thick-blood answer-back true-aim drilled",
            new[] { I("ember-staff", 10, "keen", "smouldering", "forking"), I("coat", 10, "stout", "leeching", "plated"), I("lens", 10, "keen", "smouldering", "stout") }, 10),
        ("Captain", 1) => new(path, "species.fenner", Pack.Scores(1, 3, 1, 1, 4), "", Start("long-bow"), 1),
        ("Captain", 3) => new(path, "species.fenner", Pack.Scores(1, 3, 1, 2, 7), "drilled quick-march", new[] { I("long-bow", 3, "keen"), I("coat", 3, "captains") }, 3),
        ("Captain", 5) => new(path, "species.fenner", Pack.Scores(1, 4, 1, 3, 9), "drilled quick-march one-will true-aim",
            new[] { I("long-bow", 5, "keen"), I("coat", 5, "captains", "stout"), I("drum", 5) }, 5),
        ("Captain", 10) => new(path, "species.fenner", Pack.Scores(1, 8, 1, 6, 12), "drilled quick-march one-will crossed-lines true-aim soft-step open-season thick-blood answer-back",
            new[] { I("long-bow", 10, "keen", "farcast", "leeching"), I("coat", 10, "captains", "stout", "brisk"), I("drum", 10, "captains", "stout", "keen") }, 10),
        // Every point in one attribute, those of creation included, and the nodes and gear that go with it.
        ("Might", _) => Single(path, level, "species.korrin", 0, "heavy-hands follow-through ram-the-wall thick-blood", "drilled true-aim kindling-mind",
            "hook-axe keen leeching heavy-handed", "plate stout plated leeching", "drum stout keen"),
        ("Finesse", _) => Single(path, level, "species.fenner", 1, "true-aim soft-step open-season thick-blood", "drilled heavy-hands kindling-mind",
            "long-bow keen leeching farcast", "coat stout leeching brisk", "drum stout keen brisk"),
        ("Wits", _) => Single(path, level, "species.ashling", 2, "kindling-mind wide-weather flashpoint thick-blood", "true-aim drilled heavy-hands",
            "ember-staff smouldering leeching keen", "coat stout leeching", "lens stout keen smouldering"),
        ("Vigour", _) => Single(path, level, "species.korrin", 3, "thick-blood answer-back bone-to-blade heavy-hands", "drilled true-aim kindling-mind",
            "hook-axe keen leeching", "plate stout leeching", "drum stout keen"),
        ("Command", _) => Single(path, level, "species.fenner", 4, "drilled quick-march one-will thick-blood", "true-aim heavy-hands kindling-mind",
            "long-bow keen leeching", "coat captains stout leeching", "drum captains stout keen"),
        _ => throw new ArgumentException($"{path} {level}"),
    };

    /// <summary>At level 5 each item has its first affix, at 10 all of them; gear drops in the same way for everyone.</summary>
    static GrownHero Single(string path, int level, string species, int attribute, string nodes, string later, params string[] gear)
    {
        var scores = new[] { 1, 1, 1, 1, 1 };
        scores[attribute] += 5 + 2 * (level - 1);
        var items = gear.Select(g => g.Split(' ')).Select(g => I(g[0], level, g.Skip(1).Take(level < 10 ? 1 : 3).ToArray())).ToArray();
        return new(path, species, Pack.Scores(scores[0], scores[1], scores[2], scores[3], scores[4]), level < 10 ? nodes : nodes + " " + later, items, level);
    }

    static Item[] Start(string weapon) => new[] { I(weapon, 1), I("coat", 1) };

    static Item I(string item, int level, params string[] affixes) => Pack.Item("base." + item, level, affixes.Select(a => "affix." + a).ToArray());

    /// <summary>A run at this hero's level, with a board drawn from the seed.</summary>
    public RunState Run(ulong seed)
    {
        var c = Pack.Content;
        var xp = Enumerable.Range(1, Level - 1).Sum(n => c.Tuning.LevelXp + c.Tuning.LevelXpStep * (n - 1));
        var run = new RunState
        {
            Seed = seed, Name = Name, Species = Species, Scores = Scores, Worn = Gear, Xp = xp, Won = 9, Best = Level,
            Nodes = Nodes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => "node." + n).ToArray(), Spoils = new Spoils(new[] { Gear[0] with { Id = "spare" } }),
        };
        return new Run(Pack.Rules).TakeDrop(run, "spare").Run;
    }
}
