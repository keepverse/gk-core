namespace Keepverse.Rpg.Tests;

/// <summary>A hero of any level, grown the way its player would: the three presets, and five who put every point in
/// one attribute.</summary>
sealed record GrownHero(string Name, string Species, IReadOnlyDictionary<string, int> Scores, IReadOnlyList<string> Nodes, Item[] Gear, int Level)
{
    /// <param name="Start">Scores at creation, in the order might, finesse, wits, vigour, command.</param>
    /// <param name="Points">Where the two points of each level go, by first letter.</param>
    /// <param name="Nodes">One for each level, from the second.</param>
    /// <param name="Gear">A base and the affixes it gathers.</param>
    sealed record Path(string Species, int[] Start, string Points, string Nodes, string Weapon, string Armour, string Charm);

    const string Letters = "mfwvc";

    static readonly Dictionary<string, Path> Paths = new()
    {
        ["Ram"] = new("korrin", new[] { 4, 1, 1, 3, 1 }, "mm mv mm vc wv mf mf mw cc", "heavy-hands follow-through thick-blood ram-the-wall breakwater answer-back drilled tempered kindling-mind",
            "hook-axe keen heavy-handed leeching", "plate stout plated captains", "drum stout keen brisk"),
        ["Kiln"] = new("ashling", new[] { 3, 1, 4, 1, 1 }, "ww ff wv wv wv wv wv wv mc", "kindling-mind wide-weather flashpoint thick-blood far-weather answer-back tempered true-aim drilled",
            "ember-staff smouldering keen forking", "coat stout leeching plated", "lens keen smouldering stout"),
        ["Captain"] = new("fenner", new[] { 1, 3, 1, 1, 4 }, "cc cv cc fv fv fc fv cf cv", "drilled quick-march one-will true-aim crossed-lines soft-step thick-blood open-season answer-back",
            "long-bow keen farcast leeching", "coat captains stout brisk", "drum stout captains keen"),
        ["Might"] = Single("korrin", 'm', "heavy-hands follow-through thick-blood ram-the-wall drilled true-aim kindling-mind",
            "hook-axe keen leeching heavy-handed", "plate stout plated leeching", "drum stout keen"),
        ["Finesse"] = Single("fenner", 'f', "true-aim soft-step thick-blood open-season drilled heavy-hands kindling-mind",
            "long-bow keen leeching farcast", "coat stout leeching brisk", "drum stout keen brisk"),
        ["Wits"] = Single("ashling", 'w', "kindling-mind wide-weather flashpoint thick-blood true-aim drilled heavy-hands",
            "ember-staff smouldering leeching keen", "coat stout leeching", "lens stout keen smouldering"),
        ["Vigour"] = Single("korrin", 'v', "thick-blood answer-back bone-to-blade heavy-hands drilled true-aim kindling-mind",
            "hook-axe keen leeching", "plate stout leeching", "drum stout keen"),
        ["Command"] = Single("fenner", 'c', "drilled quick-march one-will thick-blood true-aim heavy-hands kindling-mind",
            "long-bow keen leeching", "coat captains stout leeching", "drum captains stout keen"),
    };

    static Path Single(string species, char attribute, string nodes, string weapon, string armour, string charm) =>
        new(species, Letters.Select(l => l == attribute ? 6 : 1).ToArray(), string.Join(' ', Enumerable.Repeat(new string(attribute, 2), 9)), nodes, weapon, armour, charm);

    public static GrownHero Of(string path, int level)
    {
        var p = Paths[path];
        var scores = (int[])p.Start.Clone();
        foreach (var point in string.Concat(p.Points.Split(' ').Take(level - 1))) scores[Letters.IndexOf(point)]++;
        return new(path, "species." + p.Species, Pack.Scores(scores[0], scores[1], scores[2], scores[3], scores[4]),
            p.Nodes.Split(' ').Take(level - 1).Select(n => "node." + n).ToArray(), Worn(p, level), level);
    }

    /// <summary>A plain start, a first affix from level 2, a charm from 4, and wrought pieces as they become common.</summary>
    static Item[] Worn(Path p, int level)
    {
        var affixes = level < 2 ? 0 : level < 6 ? 1 : level < 8 ? 2 : 3;
        Item Piece(string worn) => worn.Split(' ') is var w ? Pack.Item("base." + w[0], level, w.Skip(1).Take(affixes).Select(a => "affix." + a).ToArray()) : null!;
        // Everyone is given a coat at creation and finds their own kind later.
        var armour = Piece(p.Armour) is var a && level < 3 ? a with { Base = "base.coat" } : a;
        return level < 4 ? new[] { Piece(p.Weapon), armour } : new[] { Piece(p.Weapon), armour, Piece(p.Charm) };
    }

    /// <summary>A run at this hero's level, with a board drawn from the seed.</summary>
    public RunState Run(ulong seed)
    {
        var c = Pack.Content;
        var xp = Enumerable.Range(1, Level - 1).Sum(n => c.Tuning.LevelXp + c.Tuning.LevelXpStep * (n - 1));
        var run = new RunState
        {
            Seed = seed, Stacks = Pack.StacksOf(Species).Select(s => s with { Xp = xp }).ToArray(), Won = 9, Best = Level, Spoils = new Spoils(new[] { Gear[0] with { Id = "spare" } }), People = new[] { new Person(RunState.HeroId, Name, Species) { Scores = Scores, Worn = Gear, Xp = xp, Nodes = Nodes } }, };
        return new Run(Pack.Rules).TakeDrop(run, "spare").Run;
    }
}
