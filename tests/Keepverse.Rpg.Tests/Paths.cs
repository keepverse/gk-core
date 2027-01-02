namespace Keepverse.Rpg.Tests;

/// <summary>A hero of any level, grown the way its player would: the three presets, and five who put every point in
/// one attribute.</summary>
sealed record GrownHero(string Name, string Species, IReadOnlyDictionary<string, int> Scores, IReadOnlyList<string> Nodes, Item[] Gear, int Level)
{
    /// <param name="Start">Scores at creation beside 1 in everything.</param>
    /// <param name="Points">Where the points they buy go, over and over.</param>
    /// <param name="Nodes">One for each level, from the second.</param>
    /// <param name="Gear">A base and the affixes it gathers.</param>
    sealed record Path(string Species, string Start, string Points, string Nodes, string Weapon, string Armour, string Charm);

    static readonly Dictionary<string, Path> Paths = new()
    {
        ["Ram"] = new("korrin", "might 4, onslaught 4, bulwark 4, fortitude 4", "might vigor onslaught ferocity agility retribution", "heavy-hands follow-through thick-blood ram-the-wall breakwater answer-back drilled tempered kindling-mind",
            "hook-axe keen heavy-handed leeching", "plate stout plated captains", "drum stout keen brisk"),
        ["Kiln"] = new("ashling", "ferocity 5, might 3, precision 4, vigor 4", "ferocity vigor precision agility might retribution", "kindling-mind wide-weather flashpoint thick-blood far-weather answer-back tempered true-aim drilled",
            "ember-staff smouldering keen forking", "coat stout leeching plated", "lens keen smouldering stout"),
        ["Captain"] = new("fenner", "precision 4, agility 3, focus 3, composure 4, pierce 3", "retribution precision agility vigor pierce", "drilled quick-march one-will true-aim crossed-lines soft-step thick-blood open-season answer-back",
            "long-bow keen farcast leeching", "coat captains stout brisk", "drum stout captains keen"),
        ["Might"] = Single("korrin", "might", "heavy-hands follow-through thick-blood ram-the-wall drilled true-aim kindling-mind",
            "hook-axe keen leeching heavy-handed", "plate stout plated leeching", "drum stout keen"),
        ["Agility"] = Single("fenner", "agility", "true-aim soft-step thick-blood open-season drilled heavy-hands kindling-mind",
            "long-bow keen leeching farcast", "coat stout leeching brisk", "drum stout keen brisk"),
        ["Ferocity"] = Single("ashling", "ferocity", "kindling-mind wide-weather flashpoint thick-blood true-aim drilled heavy-hands",
            "ember-staff smouldering leeching keen", "coat stout leeching", "lens stout keen smouldering"),
        ["Vigor"] = Single("korrin", "vigor", "thick-blood answer-back bone-to-blade heavy-hands drilled true-aim kindling-mind",
            "hook-axe keen leeching", "plate stout leeching", "drum stout keen"),
        ["Retribution"] = Single("fenner", "retribution", "drilled quick-march one-will thick-blood true-aim heavy-hands kindling-mind",
            "long-bow keen leeching", "coat captains stout leeching", "drum captains stout keen"),
    };

    static Path Single(string species, string attribute, string nodes, string weapon, string armour, string charm) => new(species, $"{attribute} 13", attribute, nodes, weapon, armour, charm);

    public static GrownHero Of(string path, int level)
    {
        var (p, c) = (Paths[path], Pack.Content);
        var (scores, points) = (Pack.Scores(p.Start).ToDictionary(x => x.Key, x => x.Value), p.Points.Split(' '));
        for (var i = 0; i < c.Tuning.PointsAt(Levels.At(c, level)) - c.Tuning.CreationPoints; i++) scores[points[i % points.Length]]++;
        return new(path, "species." + p.Species, scores, p.Nodes.Split(' ').Take(level - 1).Select(n => "node." + n).ToArray(), Worn(p, level), level);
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
        var xp = Levels.At(Pack.Content, Level);
        var run = new RunState
        {
            Seed = seed, Stacks = Pack.StacksOf(Species).Select(s => s with { Xp = xp }).ToArray(), Won = 9, Best = Level, Spoils = new Spoils(new[] { Gear[0] with { Id = "spare" } }), People = new[] { new Person(RunState.HeroId, Name, Species) { Scores = Scores, Worn = Gear, Xp = xp, Nodes = Nodes, Paid = Nodes } }, };
        return new Run(Pack.Rules).TakeDrop(run, "spare").Run;
    }
}
