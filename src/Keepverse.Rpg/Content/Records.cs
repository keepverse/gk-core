using Keepverse.Actor;

namespace Keepverse.Rpg;

public sealed record PointGift(string Channel, Op Op, double Amount, TagSet For);

/// <param name="Posture">The way of fighting it belongs to. It is a word to sort by and no rule reads it: how somebody fights is only where their points lie.</param>
public sealed record AttributeEntry(string Id, string Name, string Text, string Posture, IReadOnlyList<PointGift> PerPoint) : Entry(Id, Name, Text);

/// <summary>Something a body has so much of, spends and gets back. Everybody has every pool there is.</summary>
/// <param name="Tag">What a gift to this pool and no other is limited to.</param>
/// <param name="Most">How much one body can have before anything is added. None where a number of the body that was there before says it.</param>
/// <param name="Back">What a night gives back of it.</param>
/// <param name="InFight">What one round's time gives back in a fight. It is not for each turn of its own: speed may buy more of those.</param>
/// <param name="Empty">The status of whoever has nothing left, in place of the one for little.</param>
/// <param name="Is">The channel of that other number.</param>
public sealed record PoolEntry(string Id, string Name, string Text, TagSet Tag, int Most, int Back, int InFight, LowRule? Low, string? Empty, string? Is) : Entry(Id, Name, Text)
{
    /// <summary>One number for all pools each. A gift says which of them it is for, and is for every one when it does not.</summary>
    public const string MostChannel = "most", BackChannel = "back", InFightChannel = "inFight";

    /// <summary>The status it gives to whoever has so much left, or none.</summary>
    public string? StatusAt(int left, int most) => most <= 0 ? null : left <= 0 ? Empty ?? Low?.Status : Low is { } low && 100L * left < (long)low.Below * most ? low.Status : null;

    public IEnumerable<string> Statuses => new[] { Low?.Status, Empty }.OfType<string>();
}

/// <param name="Below">Percent of the most.</param>
public sealed record LowRule(int Below, string Status);

/// <param name="Makes">The ground it leaves on the hex it is aimed at.</param>
/// <param name="Marks">The skill that lands there when its owner acts again.</param>
/// <param name="Swaps">Its owner and the one it is aimed at change places.</param>
/// <param name="Stands">Nobody moves in this turn once they have used it.</param>
/// <param name="Follows">It can only follow the Main of the same turn.</param>
/// <param name="Time">What it takes on the clock, when that is not what its slot takes.</param>
/// <param name="Blind">It strikes whoever stands there, friend or not.</param>
/// <param name="Prepared">It is shown where it will land, and lands there when its owner acts again, whoever stands there then.</param>
public sealed record SkillEntry(string Id, string Name, string Text, Slot Slot, IReadOnlyList<string> Tags, Shape Shape, int Range, int Radius,
    decimal Coef, int Cooldown, int Push, int Pull, int Chains, int Stacks, decimal Ward, decimal Heal, decimal Order, bool Cleanses, bool Prepared,
    string? Status, string? Makes, string? Marks, bool Swaps, bool Stands, bool Follows, Need Need, bool Blind = false, int Time = 0) : Entry(Id, Name, Text)
{
    /// <summary>What one body gives for it, by pool; less than nothing is what it gets. It is paid when it is done, whatever comes of it.</summary>
    public IReadOnlyDictionary<string, int> Costs { get; init; } = new Dictionary<string, int>();
    /// <summary>Percent of their health with which somebody fallen gets up again. It happens once in a fight to each.</summary>
    public decimal Raises { get; init; }
    /// <summary>Percent of the health it takes that comes to whoever does it.</summary>
    public decimal Leech { get; init; }
    /// <summary>Whoever pays with their health may die of it. Otherwise nobody gives their last.</summary>
    public bool Deadly { get; init; }
    /// <summary>Whoever they are, they know it.</summary>
    public bool Everybody { get; init; }
}

/// <param name="Rounds">How long it lasts, from the moment it is given; a counted status loses one stack each time.</param>
/// <param name="EndsAt">Or: moments of the bearer that end it. What is for one turn ends when that is over; who hides is seen when it acts.</param>
/// <param name="UntilTurn">Or: it lasts until whoever gave it acts again.</param>
/// <param name="Redirects">Hits on the bearer land on whoever gave it, while they stand side by side.</param>
public sealed record StatusEntry(string Id, string Name, string Text, TagSet Tag, bool Bad, decimal Rounds, int Max, Stacking Stacking,
    decimal StartTick, decimal HexTick, decimal HitMore, decimal HitMoreMax, int FreezeAt, bool Absorbs, IReadOnlyList<string> EndsAt, bool UntilTurn, bool Redirects, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text)
{
    /// <summary>Of what absorbs: the outermost is worn first. What is born with somebody lies under what a skill gives.</summary>
    public int Layer { get; init; }
    /// <summary>It is held until its bearer lets go, and meanwhile they do nothing else.</summary>
    public StanceRule? Stance { get; init; }
}

/// <summary>What holding on costs, and what letting go is worth.</summary>
/// <param name="Pool">What pays for it. When there is none left it breaks.</param>
/// <param name="Stops">Percent of a blow it stops.</param>
/// <param name="Against">A number of the striker that wears it: at <paramref name="Half"/> it stops half as much.</param>
/// <param name="Drain">What stopping as much as the whole health of its bearer would take of the pool. Small blows take little, so many of them do not break it sooner than one.</param>
/// <param name="EachRound">What the time of a round takes, or two who wait for each other would wait for ever.</param>
/// <param name="Riposte">Percent harder the blow on letting go is for each point that was spent, and never more than <paramref name="Most"/>.</param>
public sealed record StanceRule(string Pool, decimal Stops, string? Against, decimal Half, int Drain, int EachRound, decimal Riposte, decimal Most);

public sealed record ElementEntry(string Id, string Name, string Text, string? Status, IReadOnlyDictionary<string, string> Changes,
    string? Conducts, decimal ConductShare) : Entry(Id, Name, Text)
{
    /// <summary>It is no element at all, but what is said of a blow without one.</summary>
    public bool Plain { get; init; }
    /// <summary>The roots it is mixed of, by weight. A root has none.</summary>
    public IReadOnlyDictionary<string, decimal> Parts { get; init; } = new Dictionary<string, decimal>();
    /// <summary>Roots it is strong against. They are weak against it.</summary>
    public IReadOnlyList<string> Strong { get; init; } = Array.Empty<string>();
}

/// <param name="Root">None for plain steel.</param>
/// <param name="Weight">Of the whole blow, in parts of 1.</param>
public sealed record BlowPart(TagSet Tags, string? Root, decimal Weight);

/// <param name="Cover">Percent less from ranged hits that come from <paramref name="CoverFrom"/> hexes away or further; below nothing, more.</param>
public sealed record GroundEntry(string Id, string Name, string Text, bool Plain, bool BlocksMove, bool BlocksSight, bool Breaks, decimal Cover, int CoverFrom,
    TagSet Tag, int Cost, int Slides, string? Grants, decimal GrantShare, string? Clears, int Lasts, string? SpreadsTo) : Entry(Id, Name, Text);

/// <summary>How a species weighs what it could do, when nobody orders it.</summary>
/// <param name="Lone">For hurting a stack of one body.</param>
/// <param name="Packs">For ending its turn on a full pack of the other side.</param>
public sealed record Mind(string About, decimal Damage, decimal Kill, decimal Lone, decimal Status, decimal Heal, decimal Friends, int Keep, decimal Packs);

/// <summary>The blow a body is born with. A weapon in hand takes its place.</summary>
public sealed record Blow(decimal Power, int Range, IReadOnlyList<string> Tags);

/// <summary>How a species is drawn as an enemy of a contract. One without this never is.</summary>
/// <param name="Chance">Percent of the contracts it may turn up in at all.</param>
public sealed record FoeRule(int From, bool Champion, bool Support, int Chance);

/// <summary>It lives on its own out there.</summary>
/// <param name="Habit">What the compendium says of its days.</param>
/// <param name="Least">It is never met in fewer bodies, unless the others are dead.</param>
/// <param name="Mood">How it meets strangers of its own strength.</param>
/// <param name="SleepsIn">The ground they lie down in.</param>
/// <param name="DrinksAt">The ground they go to when they are thirsty, and stand beside.</param>
/// <param name="Rounds">Where each of their days has them, over and over.</param>
/// <param name="Range">How far from home they go, in effort.</param>
/// <param name="Roams">What they walk in one night, in effort.</param>
/// <param name="From">The level of the hero from which on they come.</param>
/// <param name="Most">There are never more of them in one place, however strong it is.</param>
/// <param name="Hunts">How it lives, for the few that live on the others.</param>
public sealed record WildRule(string Habit, int Least, IReadOnlyList<string> Grounds, string Mood, string SleepsIn, string DrinksAt, IReadOnlyList<Haunt> Rounds, int Range, int Roams, int From = 1, int Most = int.MaxValue, Hunting? Hunts = null);

/// <param name="Eats">The kinds it goes for, and takes from when it lies beside them.</param>
/// <param name="Takes">So many bodies it eats in a night, at most.</param>
/// <param name="Through">Ground that stops everybody else, and what is left of it where this one has gone through.</param>
/// <param name="Effort">What a hex of that costs it.</param>
public sealed record Hunting(IReadOnlyList<string> Eats, int Takes, IReadOnlyDictionary<string, string> Through, int Effort);

/// <summary>Where a day has wild creatures: lying where their kind lies, at the nearest water, at home, anywhere within their range, or beside whoever they live on.</summary>
public enum Haunt { Sleep, Drink, Home, Far, Hunt }

/// <summary>A kind of actor. Anyone of it may lead a warband or stand in a stack; what a body brings is the same.</summary>
/// <param name="One">The name of a single one.</param>
/// <param name="Tier">How much of a threat one of them is, from 1, a nuisance, to 10, a calamity.</param>
/// <param name="Rarity">How hard one of them is to call, and nothing about strength.</param>
/// <param name="Share">How one of them spends its points: each attribute's part of <see cref="WholeShare"/>.</param>
/// <param name="Skills">What it can do without learning.</param>
/// <param name="Traits">Those one of them may have for itself.</param>
public sealed record SpeciesEntry(string Id, string Name, string One, string Text, decimal Hp, decimal Armour, int Move, int Speed, Blow Blow, IReadOnlyDictionary<string, int> Share, decimal Cost, int Tier, Roster.Rung Rarity,
    FoeRule? Foe, WildRule? Wild, IReadOnlyList<string> Skills, IReadOnlyList<string> Traits, IReadOnlyList<GiftSpec> Gifts, Mind Mind) : Entry(Id, Name, Text)
{
    public const int WholeShare = 1000;

    /// <summary>What its body is made of: nothing in particular, or one element, or two.</summary>
    public IReadOnlyList<string> Elements { get; init; } = Array.Empty<string>();

    public bool Melee => Blow.Range == 1;

    /// <summary>What so many of them are called.</summary>
    public string Called(int bodies) => bodies == 1 ? One : Name;
}

/// <summary>What one actor can have and its kind has not.</summary>
public sealed record TraitEntry(string Id, string Name, string Text, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

/// <param name="Made">It is made by hand, so nobody ever finds one.</param>
public sealed record BaseEntry(string Id, string Name, string Text, GearSlot Slot, bool Made, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

/// <summary>Something that can be carried. One unit is what one fallen body gives.</summary>
/// <param name="From">The species it comes from, and from nobody else.</param>
/// <param name="Asks">How one has to fall to leave it, in tags of the last blow and statuses it had then: one of them will do. None: any way does.</param>
/// <param name="Spoils">The same, for what leaves nothing of it.</param>
/// <param name="PerSlot">How many go into one slot.</param>
/// <param name="Worth">What one is worth to somebody who neither craves it nor has enough of it.</param>
/// <param name="Tags">What it is like to carry.</param>
/// <param name="One">What a single one is called.</param>
public sealed record GoodEntry(string Id, string Name, string One, string Text, string? From, IReadOnlyList<string> Asks, IReadOnlyList<string> Spoils, int Weight, int PerSlot, int Worth, TagSet Tags) : Entry(Id, Name, Text)
{
    /// <summary>What so many of it are called.</summary>
    public string Called(int n) => n == 1 ? One : Name;

    /// <summary>Rations of food, or of water, in one of it.</summary>
    public int Feeds { get; init; }
    public int Waters { get; init; }
    /// <summary>So many nights it keeps; 0 for what never goes bad.</summary>
    public int Keeps { get; init; }
    /// <summary>The good that comes in it: it is left when that is used up, and filled again where there is water.</summary>
    public string? Holds { get; init; }
    /// <summary>What comes off a body of several kinds, and how much of it off each.</summary>
    public IReadOnlyDictionary<string, int> Off { get; init; } = new Dictionary<string, int>();

    /// <summary>Everybody needs it. So it is never money, or nobody would carry anything else.</summary>
    public bool Common => Feeds > 0 || Waters > 0 || Holds is not null;

    public bool Of(string species) => From == species || Off.ContainsKey(species);

    /// <summary>How much of it somebody who fell like that leaves.</summary>
    public int LeftBy(Fallen f) => Of(f.Species) && (Asks.Count == 0 || Asks.Any(f.Tags.Contains)) && !Spoils.Any(f.Tags.Contains) ? Off.GetValueOrDefault(f.Species, 1) : 0;
}

/// <param name="After">The recipe whose work it goes on with: what that made is used up in it.</param>
public sealed record RecipeEntry(string Id, string Name, string Text, string Makes, IReadOnlyDictionary<string, int> Needs, string? After) : Entry(Id, Name, Text);

public sealed record AffixEntry(string Id, string Name, string Text, IReadOnlyList<GearSlot> Slots, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

public sealed record FabledEntry(string Id, string Name, string Text, string Base, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

/// <param name="Arm">The attribute it belongs to; none for a bridge between two arms.</param>
/// <param name="Asks">What it costs, in goods from the creatures and places it is about.</param>
public sealed record NodeEntry(string Id, string Name, string Text, string? Arm, int X, int Y, IReadOnlyList<string> Links, Need Need, IReadOnlyDictionary<string, int> Asks, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text)
{
    /// <summary>The free middle of the tree, as a link.</summary>
    public const string Centre = "centre";
}

public sealed record ClosingRing(int Round, string Ground);

public sealed record LateStack(int Round, decimal Budget);

/// <param name="ToAll">Its gifts reach everyone, not only the enemy.</param>
/// <param name="Mirror">The elite gets the hero's scores and tree nodes.</param>
public sealed record TwistEntry(string Id, string Name, string Text, bool ToAll, IReadOnlyList<GiftSpec> Gifts, ClosingRing? Ring, LateStack? Late, bool Mirror) : Entry(Id, Name, Text);

/// <summary>Enemies stay where they are until someone comes near, one of them is hurt, or a round starts.</summary>
/// <param name="Call">What the player sees when they set out.</param>
public sealed record HoldRule(int Near, int Round, string Call);

/// <summary>How the enemy meets you: where it stands at first, and whether it waits.</summary>
/// <param name="From">The lowest contract it is drawn for.</param>
/// <param name="Cover">The ground laid under its shooters.</param>
public sealed record OpeningEntry(string Id, string Name, string Text, int From, IReadOnlyList<Hex> Melee, IReadOnlyList<Hex> Ranged, string? Cover, HoldRule? Hold) : Entry(Id, Name, Text)
{
    public IReadOnlyList<Hex> StartsOf(SpeciesEntry species) => species.Melee ? Melee : Ranged;
}

public sealed record PresetEntry(string Id, string Name, string Text, string Species, string Weapon, string Stack, IReadOnlyDictionary<string, int> Scores) : Entry(Id, Name, Text);
