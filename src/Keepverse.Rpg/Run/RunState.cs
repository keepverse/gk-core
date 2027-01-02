using System.Text.Json.Serialization;

namespace Keepverse.Rpg;

/// <summary>A battle as a save keeps it: how it started, and what the player ordered.</summary>
/// <param name="Down">Who put their pack down before it began, by the names they have on the field.</param>
public sealed record BattleLog(Fight Fight, IReadOnlyList<BattleCommand> Commands, IReadOnlyList<string>? Down = null);

/// <summary>Drops waiting for a choice.</summary>
/// <param name="Forgone">Prizes that are not there because the hero fell.</param>
public sealed record Spoils(IReadOnlyList<Item> Items, int Forgone = 0)
{
    /// <summary>What one of the player's dead wore, won back in this fight. It is in the bag already.</summary>
    public IReadOnlyList<Item> Home { get; init; } = Array.Empty<Item>();
}

/// <summary>How the last fight ended.</summary>
/// <param name="Xp">What the hero learned in it.</param>
public sealed record News(bool Won, int Xp, bool Levelled)
{
    /// <summary>What everybody learned in it.</summary>
    public IReadOnlyList<Lesson> Lessons { get; init; } = Array.Empty<Lesson>();

    internal static News Of(RpgContent c, RunState before, RunState after, bool won, IReadOnlyList<Lesson> lessons) =>
        new(won, after.Hero.Xp - before.Hero.Xp, after.Hero.Level(c) > before.Hero.Level(c)) { Lessons = lessons };
}

/// <summary>A captain the last board showed, and how it would have met the hero.</summary>
public sealed record Captain(string Species, string Opening);

/// <summary>Nameless bodies of one species that belong to the player.</summary>
/// <param name="Id">Its own for as long as it lasts, and never given again.</param>
/// <param name="Legion">Where it stands: none with the hero, or the id of a legion that was split off.</param>
/// <param name="Leader">Who leads it: none for the hero.</param>
public sealed record Stack(string Id, string Species, int Bodies, string? Legion = null, string? Leader = null)
{
    /// <summary>What its bodies have learned, on the average: whoever is new among them knows little.</summary>
    public int Xp { get; init; }

    public int Level(RpgContent c) => Levels.Of(c, Xp);

    /// <summary>With so many more, who have learned so much.</summary>
    public Stack Joined(int bodies, int xp) => this with { Bodies = Bodies + bodies, Xp = (int)(((long)Xp * Bodies + (long)xp * bodies) / (Bodies + bodies)) };
}

/// <param name="Level">What they have learned, on the average.</param>
/// <param name="Bodies">How many bodies of that level, at a cost of 1, would fight as well.</param>
public readonly record struct Might(int Level, decimal Bodies);

/// <summary>One player's whole game. Commands turn it into a new one; it is never changed.</summary>
public sealed record RunState
{
    public const int CurrentVersion = 9;

    public int Version { get; init; } = CurrentVersion;
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public ulong Seed { get; init; }

    /// <summary>The stream for one thing drawn in the time of one contract.</summary>
    public RandomStream Draw(string what, string forWhom = "") => RandomStream.Of(Seed, FormattableString.Invariant($"{what}/{Contract}/{forWhom}"));
    /// <summary>Everyone with a name, the hero first.</summary>
    public IReadOnlyList<Person> People { get; init; } = Array.Empty<Person>();
    [JsonIgnore]
    public Person Hero => People[0];
    public Person? Find(string who) => People.FirstOrDefault(p => p.Id == who);
    /// <summary>Everyone with a name who is dead, as they were at the end.</summary>
    public IReadOnlyList<Person> Dead { get; init; } = Array.Empty<Person>();
    public RunState With(string who, Func<Person, Person> change) => this with { People = People.Select(p => p.Id == who ? change(p) : p).ToArray() };
    public IReadOnlyList<Item> Bag { get; init; } = Array.Empty<Item>();
    /// <summary>Everyone without a name, wherever they stand, in the order of their places.</summary>
    public IReadOnlyList<Stack> Stacks { get; init; } = Array.Empty<Stack>();
    /// <summary>How many people there ever were beside the hero, for the id of the next.</summary>
    public int Named { get; init; }
    /// <summary>How many stacks there ever were, for the id of the next.</summary>
    public int Born { get; init; }

    public const string HeroId = "hero";

    /// <summary>Who the player is among these people. Heroes may be many, the player is one: only their death stops a tale.</summary>
    public string Player { get; init; } = HeroId;
    public static string StackId(int born) => FormattableString.Invariant($"stack-{born}");

    /// <summary>With one more stack beside those there are.</summary>
    public RunState WithStack(string species, int bodies, string? legion = null, int xp = 0) =>
        this with { Born = Born + 1, Stacks = Stacks.Append(new Stack(StackId(Born + 1), species, bodies, legion) { Xp = xp }).ToArray() };
    /// <summary>Parts of creatures and whatever else can be carried, by id.</summary>
    public IReadOnlyDictionary<string, int> Goods { get; init; } = new Dictionary<string, int>();
    /// <summary>To whom everybody else hands on what they learn in a fight.</summary>
    public string? Pupil { get; init; }
    public int Won { get; init; }
    /// <summary>The highest contract won.</summary>
    public int Best { get; init; }
    /// <summary>Counts boards of offers; every random stream is numbered by it.</summary>
    public int Contract { get; init; } = 1;
    public IReadOnlyList<Offer> Offers { get; init; } = Array.Empty<Offer>();
    /// <summary>Of the last board drawn, so that the next one is different.</summary>
    public IReadOnlyList<Captain> Captains { get; init; } = Array.Empty<Captain>();
    /// <summary>Names of captains who fell, and do not come back while there are others.</summary>
    public IReadOnlyList<string> Fallen { get; init; } = Array.Empty<string>();
    /// <summary>Fabled items shown to this hero, by id, since all that could be were last seen.</summary>
    public IReadOnlyList<string> Seen { get; init; } = Array.Empty<string>();
    /// <summary>The contract being carried out.</summary>
    public Offer? Taken { get; init; }
    public BattleLog? Battle { get; init; }
    public Spoils? Spoils { get; init; }
    public News? News { get; init; }

    /// <summary>What the dead wore and nobody brought home. Enemies carry it, until one of them is beaten.</summary>
    public IReadOnlyList<Item> Lost { get; init; } = Array.Empty<Item>();

    /// <summary>Why this tale is at its end: it can be read, and nothing more can be done in it.</summary>
    public string? Over { get; init; }

    /// <summary>What parts of the game keep in a save, each under its own id.</summary>
    public Kept Kept { get; init; } = Kept.Nothing;

    /// <summary>The battle now, so that a command need not replay it. Never saved: the log is the truth.</summary>
    [JsonIgnore]
    public BattleState? Live { get; init; }

    /// <summary>What the host keeps this run under, for pages to pass on.</summary>
    [JsonIgnore]
    public string? Save { get; init; }

    public string Place => Battle is not null ? "battle" : Spoils is not null ? "drop" : Out ?? "camp";

    /// <summary>The one calendar of the whole tale. It goes by nights, wherever they are spent.</summary>
    public int Day { get; init; } = 1;

    /// <summary>The place the camp stands at, and on the road the one it stood at last. None where nobody keeps a world.</summary>
    public string? At { get; init; }

    /// <summary>Where the player is when not at camp: the page of the part that led them out.</summary>
    public string? Out { get; init; }

    /// <summary>This run with more to carry.</summary>
    public RunState Carrying(IEnumerable<KeyValuePair<string, int>> goods) => this with
    {
        Goods = new SortedDictionary<string, int>(Goods.Concat(goods).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value)), StringComparer.Ordinal),
    };

    public Build HeroBuild(RpgRules rules) => BuildOf(rules, Hero);

    public Build BuildOf(RpgRules rules, Person p) => p.Build(rules.Content) with { Known = Known(rules, p.Id) };

    /// <summary>What everybody who marches is worth together, as enemies are measured: a level, and so many bodies of that level.</summary>
    public Might Might(RpgContent c)
    {
        var t = c.Tuning;
        decimal Strong(decimal points) => 1 + t.PointWorth * points / 100;
        int Points(int xp) => t.PointsAt(xp) - t.CreationPoints;
        // Somebody with a name has gear, nodes and skills beside what a body of their kind is.
        var band = People.Where(p => p.Legion is null).Select(p => (Cost: c.Species[p.Species].Cost + t.EliteCost, Points: Points(p.Xp), Gear: p.Worn.Count == 0 ? 1 : t.Curve(Tuning.LevelCurve, (int)p.Worn.Average(i => i.Level))))
            .Concat(Stacks.Where(s => s.Legion is null && s.Bodies > 0).Select(s => (Cost: s.Bodies * c.Species[s.Species].Cost, Points: Points(s.Xp), Gear: 1m))).ToArray();
        var level = Levels.Of(c, (int)(band.Sum(x => x.Cost * x.Points) / band.Sum(x => x.Cost)) * t.PointXp);
        var of = Strong(Points(Levels.At(c, level)));
        // Who strikes twice as hard and stands twice as long is worth four.
        return new(level, band.Sum(x => x.Cost * x.Gear * (Strong(x.Points) / of) * (Strong(x.Points) / of)));
    }

    /// <summary>Who leads a stack now: whoever was named for it, as long as they march, and otherwise the hero.</summary>
    public string LeaderOf(Stack s) => s.Leader is { } who && People.Any(p => p.Id == who && p.Legion is null) ? who : HeroId;

    /// <summary>Those with a name who march, the hero first.</summary>
    public IReadOnlyList<Build> Leaders(RpgRules rules) => People.Where(p => p.Legion is null).Select(p => BuildOf(rules, p)).ToArray();

    /// <summary>The stacks that march, each under one of <paramref name="leaders"/>.</summary>
    public IReadOnlyList<Build> March(RpgRules rules, IReadOnlyList<Build> leaders) => Stacks.Where(s => s.Legion is null)
        .Select(s => BuildOf(rules, s, leaders.FirstOrDefault(l => l.Id == s.Leader) ?? leaders[0])).ToArray();

    Build BuildOf(RpgRules rules, Stack s, Build? leader) => Build.Stack(rules.Content, s.Species, s.Level(rules.Content), s.Bodies, Side.Warband, leader, s.Xp) with { Id = s.Id, Known = Known(rules, s.Id) };

    /// <summary>All of them, those too who rest or went elsewhere: whoever has a name, then the stacks. A stack that is not with the hero has
    /// nobody above it.</summary>
    public IReadOnlyList<Build> Everyone(RpgRules rules)
    {
        var leaders = Leaders(rules);
        return leaders.Concat(People.Where(p => p.Legion is not null).Select(p => BuildOf(rules, p))).Concat(March(rules, leaders)).Concat(Stacks.Where(s => s.Legion is not null).Select(s => BuildOf(rules, s, null))).ToArray();
    }

    Kept Known(RpgRules rules, string who) => rules.Content.Parts.Aggregate(Kept.Nothing, (known, part) => part.Knows(rules, this, who) is { } what ? known.With(part.Id, what) : known);

    /// <summary>This warband in that fight.</summary>
    /// <param name="down">Those who put their packs down first.</param>
    public BattleSetup Meet(RpgRules rules, Fight fight, IReadOnlyList<string>? down = null)
    {
        var leaders = Leaders(rules);
        return fight.Setup(rules.Content, leaders, March(rules, leaders)) with
        {
            Down = down,
            // The same fight from the same place in the story falls the same way, however often a save is opened.
            Seed = Draw("fight", FormattableString.Invariant($"{fight.Title}/{Hero.Xp}")).Next(),
        };
    }
}

/// <summary>Levels sum up how much somebody has learned, each asking for more than the last, and give nothing. One ladder for everybody,
/// without an end.</summary>
public static class Levels
{
    /// <summary>The experience a level begins at.</summary>
    public static int At(RpgContent c, int level) => Enumerable.Range(1, level - 1).Sum(n => ToNext(c, n));

    public static int ToNext(RpgContent c, int level) => c.Tuning.LevelXp + c.Tuning.LevelXpStep * (level - 1);

    public static int Of(RpgContent c, int xp)
    {
        var level = 1;
        while (ToNext(c, level) is var next && xp >= next) (xp, level) = (xp - next, level + 1);
        return level;
    }

    /// <summary>Experience gathered since the last level.</summary>
    public static int Within(RpgContent c, int xp)
    {
        for (var level = 1; ToNext(c, level) is var next && xp >= next; level++) xp -= next;
        return xp;
    }
}
