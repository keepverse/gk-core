namespace Keepverse.Rpg;

/// <summary>Wild creatures of one strength.</summary>
/// <param name="Stacks">From how many sides they come.</param>
/// <param name="Worth">Percent of the body points a contract of this strength has.</param>
/// <param name="Share">Of what a warband is worth as it first sets out, in percent.</param>
/// <param name="Budget">Body points for those who lead them, from the level captains appear at.</param>
/// <param name="BudgetPerLevel">And as many for each level above the first.</param>
public sealed record WildStrength(int Stacks, int Worth, int Share, decimal Budget, decimal BudgetPerLevel);

/// <summary>How many a place feeds, before its strength is asked.</summary>
/// <param name="BudgetPerLevel">More body points for each level above the first.</param>
public sealed record WildTuning(decimal Budget, decimal BudgetPerLevel);

/// <param name="Share">Body points, in percent of what everybody who marches is worth together: a contract is written for a
/// warband, so a small and a large one both find an even fight. Captains are paid out of them.</param>
/// <param name="Levels">Above or below what they have learned.</param>
/// <param name="EliteFrom">The level captains appear at: that of every contract, unless this strength waits longer.</param>
public sealed record OfferRule(string Id, string Name, WildStrength Wild, int Share, int Levels, IReadOnlyList<int> Twists, bool EliteSure, Rarity Least, bool Mirrors, int EliteFrom);

public sealed record CountFrom(int From, int Count);

/// <summary>What fights teach.</summary>
/// <param name="First">Experience for each point of cost that falls, in a fight of the first level.</param>
/// <param name="PerLevel">And so much more for each level above it.</param>
/// <param name="PerTwist">Percent more for each twist.</param>
/// <param name="There">Percent of it that goes to everybody who was there, by head; the rest goes by what they did.</param>
/// <param name="Beneath">Percent less for each level somebody is above the fight.</param>
/// <param name="Passed">Percent that arrives of what is handed on to somebody else.</param>
public sealed record LearningTuning(int First, int PerLevel, int PerTwist, int There, int Beneath, int Passed);

/// <param name="StackWorth">Body points of one stack before another kind joins them.</param>
/// <param name="DearestShare">Percent of a contract's body points one body may cost that is dearer than a whole stack.</param>
/// <param name="EliteEvery">One more elite for so many commanders who march.</param>
/// <param name="MirrorCost">Body points an elite with the hero's own nodes is worth on top.</param>
public sealed record ContractTuning(decimal StackWorth, int DearestShare,
    IReadOnlyList<CountFrom> Actors, int EliteFrom, int EliteChance, int EliteEvery, int ChampionFrom, int ChampionChance, int MirrorFrom, decimal MirrorCost, int Drops, int DropsHeroFell, int FabledWin);

public sealed record DropTuning(int Fabled, int FabledPerLevel, int Wrought, int WroughtPerLevel, int SameWeapon,
    IReadOnlyDictionary<Rarity, int> Affixes, int Tiers, int LevelsPerTier);

/// <summary>What comes of a stack that does not fully obey.</summary>
/// <param name="Least">Control never falls below it, so that a stack stays worth looking at.</param>
/// <param name="Late">Below this it acts after everyone who obeys.</param>
/// <param name="Wild">Below this it strikes the nearest body, a friend's too, when it goes its own way.</param>
/// <param name="Leaderless">The status of those whose manager has fallen.</param>
/// <summary>What bearing up under whatever ails somebody takes of them.</summary>
/// <param name="Toll">Of that pool, each time something takes hold.</param>
public sealed record AfflictionTuning(string Pool, int Toll);

/// <summary>How time passes in a battle. Everything that lasts is counted in it, so it means the same for the quick and the slow.</summary>
/// <param name="Round">How long a round is. What burns, grows and closes in does so at its end.</param>
/// <param name="Speed">The speed at which everything takes exactly as long as it says; twice as fast is half as long.</param>
/// <param name="Slowest">Nobody is slower, whatever weighs on them.</param>
/// <param name="First">What goes by before anybody's first turn.</param>
/// <param name="Move">What walking takes.</param>
/// <param name="Main">What a Main takes, unless the skill says otherwise. One that somebody has beside the first takes nothing more.</param>
/// <param name="Least">What a turn takes in which less was done.</param>
/// <param name="Hold">How long somebody waits who holds.</param>
/// <param name="Late">How much later than others who are hardly led get to act.</param>
public sealed record ClockTuning(int Round, int Speed, int Slowest, int First, int Move, int Main, int Least, int Hold, int Late);

public sealed record ControlTuning(int Least, int Late, int Wild, string Leaderless);

/// <summary>Packs on the ground.</summary>
/// <param name="Status">Of an enemy that has taken one.</param>
/// <param name="Near">What it is worth to a mind to be a turn away, as a part of being there; every turn more is that part again.</param>
public sealed record PileTuning(string Status, decimal Near);

/// <summary>Where the warband stands at first.</summary>
public sealed record StartTuning(Hex Hero, IReadOnlyList<Hex> Commanders, IReadOnlyList<Hex> Stacks)
{
    /// <summary>Where those with a name stand, the hero first.</summary>
    public IReadOnlyList<Hex> Leaders { get; } = Commanders.Prepend(Hero).ToArray();
}

/// <param name="Radius">Of the field of a contract.</param>
public sealed record BoardTuning(int Radius, string Stone, (int Least, int Most) Stones, int StoneWithin, IReadOnlyList<string> Grounds,
    (int Least, int Most) First, (int Least, int Most) Second, int SecondWithin, int Tries);

/// <summary>Every number a balance pass may change, outside the records.</summary>
public sealed class Tuning
{
    public IReadOnlyCollection<string> Scores { get; private init; } = Array.Empty<string>();
    /// <summary>Systems this pack cannot do without.</summary>
    public IReadOnlyList<string> Needs { get; private init; } = Array.Empty<string>();
    internal Vocabulary Vocabulary { get; private init; } = Vocabulary.None;
    public IReadOnlyDictionary<string, IReadOnlyList<decimal>> Curves { get; private init; } = new Dictionary<string, IReadOnlyList<decimal>>();
    /// <summary>The curve every body grows by, whatever its species and its side. Gear follows it too, or a weapon would
    /// one day be worse than a bare hand.</summary>
    public const string LevelCurve = "level";
    public IReadOnlyDictionary<string, double> Base { get; private set; } = null!;
    /// <summary>What anyone with a growth of their own can learn.</summary>
    public IReadOnlyList<string> Learn { get; private set; } = null!;
    /// <summary>Souls for taking points or nodes back, times how often it was done before.</summary>
    /// <summary>Builds somebody can keep by name.</summary>
    public int SavedBuilds { get; private set; }
    public int AgainPrice { get; private set; }
    /// <summary>How many learned skills one person takes into a fight.</summary>
    public int SkillPlaces { get; private set; }
    public string StartArmour { get; private set; } = "";
    /// <summary>The species a new warband may bring a stack of.</summary>
    public IReadOnlyList<string> StartStacks { get; private set; } = null!;
    /// <summary>What a new warband is worth in the prices of its species, the hero with it: a cheap hero brings more bodies.</summary>
    public decimal StartWorth { get; private set; }
    /// <summary>What an elite costs on top of a body of its species.</summary>
    public decimal EliteCost { get; private set; }
    /// <summary>How many levels an elite is above those around it.</summary>
    public int EliteLevels { get; private set; }
    /// <summary>Percent of its points an elite spends on something its kind may not care for.</summary>
    public int Leaning { get; private set; }
    public IReadOnlyList<string> EliteNames { get; private set; } = null!;
    /// <summary>What whoever comes after one of them is called, {0} being the name of the first.</summary>
    public IReadOnlyList<string> EliteHeirs { get; private set; } = null!;
    /// <summary>On so many days a kind of creature has to be seen before anybody can say how it lives.</summary>
    public int Watch { get; private set; }
    /// <summary>So many levels behind what it would be if it came today, a wild legion moves on.</summary>
    public int Outgrown { get; private set; }
    /// <summary>What people call a creature that is not like its kind.</summary>
    public IReadOnlyList<string> WildNames { get; private set; } = null!;
    public decimal PartingBlow { get; private set; }
    public decimal ImpactCoef { get; private set; }
    public int ImpactSteps { get; private set; }
    public int PushHexes { get; private set; }
    public string ImpactStatus { get; private set; } = "";
    public int MainCooldown { get; private set; }
    public int QuickCooldown { get; private set; }
    public int Rounds { get; private set; }
    public int ChainReach { get; private set; }
    /// <summary>How many answers deep a chain may go.</summary>
    public int ChainDepth { get; private set; }
    public ClockTuning Clock { get; private set; } = null!;
    public AfflictionTuning? Affliction { get; private set; }
    public decimal MindOwnLoss { get; private set; }
    public decimal MindDistance { get; private set; }
    public decimal MindAlone { get; private set; }
    /// <summary>What a mind counts a blow for that lands only if nobody steps aside.</summary>
    public decimal MindPrepared { get; private set; }
    /// <summary>What the other side could do next counts for this much of what is done now, when a Quick is weighed.</summary>
    public decimal MindOutlook { get; private set; }
    /// <summary>So many of its next turns a mind looks into for what it can still pay.</summary>
    public int MindTurns { get; private set; }
    /// <summary>What a turn later brings counts for this much of what the turn before brings.</summary>
    public decimal MindAhead { get; private set; }
    public int LevelXp { get; private set; }
    public int LevelXpStep { get; private set; }
    /// <summary>Experience one point of an attribute costs: the same for the first and for the thousandth.</summary>
    public int PointXp { get; private set; }
    /// <summary>Nodes that people of the world have had for each level above the first. The player's pay for theirs.</summary>
    public int NodesPerLevel { get; private set; }
    /// <summary>How much more one point makes somebody worth, in percent, when warbands are weighed against each other.</summary>
    public int PointWorth { get; private set; }
    /// <summary>Points everybody is born with, whoever they are.</summary>
    public int CreationPoints { get; private set; }
    public int CreationMax { get; private set; }
    public LearningTuning Learning { get; private set; } = null!;

    /// <summary>Points for attributes somebody who has learned so much has had to spend.</summary>
    public int PointsAt(int xp) => CreationPoints + xp / PointXp;
    public WildTuning Wild { get; private set; } = null!;
    public ContractTuning Contract { get; private set; } = null!;
    public IReadOnlyList<OfferRule> Offers { get; private set; } = null!;
    public DropTuning Drop { get; private set; } = null!;
    public ControlTuning Control { get; private set; } = null!;
    public PileTuning Piles { get; private set; } = null!;
    public StartTuning Starts { get; private set; } = null!;
    public BoardTuning Board { get; private set; } = null!;

    /// <summary>1 + a·k + b·k², where k counts levels above the first.</summary>
    public decimal Curve(string id, int level)
    {
        var c = Curves[id];
        decimal k = level - 1;
        return c[0] + c[1] * k + c[2] * k * k;
    }

    internal static Tuning Read(Node n, IReadOnlyCollection<string> scores, Vocabulary words)
    {
        var t = new Tuning
        {
            Scores = scores, Vocabulary = words, Needs = n.Texts("needs"),
            Curves = n.Map("curves", (c, k) => c.Numbers(k) is { Count: 3 } v ? v : throw c.Wrong($"curve '{k}' needs three numbers")).ToDictionary(x => x.Key, x => x.Value),
        };
        t.ReadActors(n);
        t.ReadBattle(n);
        t.ReadRun(n);
        n.End();
        return t;
    }

    void ReadActors(Node n)
    {
        if (!Curves.ContainsKey(LevelCurve)) throw n.Wrong($"curves: '{LevelCurve}' is missing");
        Base = n.Map("base", (c, k) => Vocabulary.HasChannel(k) ? (double)c.Number(k) : throw c.Wrong($"unknown channel '{k}'")).ToDictionary(x => x.Key, x => x.Value);
        (Learn, SkillPlaces, AgainPrice, SavedBuilds) = (n.Texts("learn"), n.Int("skillPlaces"), n.Int("againPrice"), n.Int("savedBuilds"));
        var start = n.Child("start");
        (StartArmour, StartStacks, StartWorth) = (start.Text("armour"), start.Texts("stacks"), start.Number("worth"));
        start.End();
        var elite = n.Child("elite");
        (EliteCost, EliteLevels, EliteNames, EliteHeirs, Leaning) = (elite.Number("cost"), elite.Int("levels"), elite.Texts("names"), elite.Texts("heirs"), elite.Int("leaning"));
        elite.End();
        var wild = n.Child("wild");
        (WildNames, Watch, Outgrown, Wild) = (wild.Texts("names"), wild.Int("watch"), wild.Int("outgrown"), new(wild.Number("budget"), wild.Number("budgetPerLevel")));
        wild.End();
    }

    void ReadBattle(Node n)
    {
        var hit = n.Child("hit");
        PartingBlow = hit.Number("partingBlow");
        hit.End();
        var push = n.Child("push");
        (ImpactCoef, ImpactSteps, PushHexes, ImpactStatus) = (push.Number("impactCoef"), push.Int("impactSteps"), push.Int("maxHexes"), push.Text("status"));
        push.End();
        var cooldown = n.Child("cooldown");
        (MainCooldown, QuickCooldown) = (cooldown.Int("main"), cooldown.Int("quick"));
        cooldown.End();
        (Rounds, ChainReach, ChainDepth) = (n.Int("rounds"), n.Int("chainReach"), n.Int("chainDepth"));
        var mind = n.Child("mind");
        (MindOwnLoss, MindDistance, MindAlone, MindPrepared, MindOutlook) = (mind.Number("ownLoss"), mind.Number("distance"), mind.Number("alone"), mind.Number("prepared"), mind.Number("outlook"));
        (MindTurns, MindAhead) = (mind.Int("turns"), mind.Number("ahead"));
        mind.End();
        var piles = n.Child("piles");
        Piles = End(piles, new PileTuning(piles.Text("status"), piles.Number("near")));
        if (n.Has("affliction")) { var a = n.Child("affliction"); Affliction = End(a, new AfflictionTuning(a.Text("pool"), a.Int("toll"))); }
        var clock = n.Child("clock");
        Clock = End(clock, new ClockTuning(clock.Int("round"), clock.Int("speed"), clock.Int("slowest"), clock.Int("first"), clock.Int("move"), clock.Int("main"), clock.Int("least"), clock.Int("hold"), clock.Int("late")));
        var control = n.Child("control");
        Control = End(control, new ControlTuning(control.Int("least"), control.Int("late"), control.Int("wild"), control.Text("leaderless")));
        var s = n.Child("starts");
        Starts = End(s, new StartTuning(s.Hex("hero"), s.Hexes("commanders"), s.Hexes("stacks")));
    }

    void ReadRun(Node n)
    {
        var level = n.Child("level");
        (LevelXp, LevelXpStep) = (level.Int("xp"), level.Int("xpStep"));
        level.End();
        var point = n.Child("point");
        (PointXp, PointWorth) = (point.Int("xp"), point.Int("worth"));
        point.End();
        if (LevelXp < 1 || LevelXpStep < 0 || PointXp < 1) throw n.Wrong("levels and points cost experience");
        NodesPerLevel = n.Int("nodesOfOthers");
        var l = n.Child("learning");
        Learning = End(l, new LearningTuning(l.Int("first"), l.Int("perLevel"), l.Int("perTwist"), l.Int("there"), l.Int("beneath"), l.Int("passed")));
        var creation = n.Child("creation");
        (CreationPoints, CreationMax) = (creation.Int("points"), creation.Int("max"));
        creation.End();
        var c = n.Child("contract");
        Contract = End(c, new ContractTuning(c.Number("stackWorth"), c.Int("dearestShare"),
            c.Children("actors").Select(a => End(a, new CountFrom(a.Int("from"), a.Int("count")))).ToArray(), c.Int("eliteFrom"), c.Int("eliteChance"), c.Int("eliteEvery"),
            c.Int("championFrom"), c.Int("championChance"), c.Int("mirrorFrom"), c.Number("mirrorCost"), c.Int("drops"), c.Int("dropsHeroFell"), c.Int("fabledWin")));
        Offers = n.Children("offers").Select(o => End(o, new OfferRule(o.Text("id"), o.Text("name"), End(o.Child("wild"), w => new WildStrength(w.Int("stacks"), w.Int("worth"), w.Int("share"), w.Number("budget"), w.Number("budgetPerLevel"))), o.Int("share"), o.Int("levels"), o.Has("twists") ? Ints(o, "twists") : Array.Empty<int>(),
            o.Flag("eliteSure"), o.Word<Rarity>("least"), o.Flag("mirrors"), o.Has("eliteFrom") ? o.Int("eliteFrom") : Contract.EliteFrom))).ToArray();
        var d = n.Child("drop");
        Drop = End(d, new DropTuning(d.Int("fabled"), d.Int("fabledPerLevel"), d.Int("wrought"), d.Int("wroughtPerLevel"), d.Int("sameWeapon"),
            d.Map("affixes", (x, k) => x.Int(k)).ToDictionary(x => Enum.Parse<Rarity>(x.Key, ignoreCase: true), x => x.Value), d.Int("tiers"), d.Int("levelsPerTier")));
        var b = n.Child("board");
        Board = End(b, new BoardTuning(b.Int("radius"), b.Text("stone"), Pair(b, "stones"), b.Int("stoneWithin"), b.Texts("grounds"), Pair(b, "first"), Pair(b, "second"), b.Int("secondWithin"), b.Int("tries")));
    }

    static IReadOnlyList<int> Ints(Node n, string name) => n.Numbers(name).Select(x => (int)x).ToArray();

    static (int, int) Pair(Node n, string name) => Ints(n, name) is { Count: 2 } v ? (v[0], v[1]) : throw n.Wrong($"field '{name}' must be [least, most]");

    static T End<T>(Node n, T value)
    {
        n.End();
        return value;
    }

    static T End<T>(Node n, Func<Node, T> read) => End(n, read(n));
}
