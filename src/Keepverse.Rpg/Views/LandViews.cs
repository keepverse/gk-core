namespace Keepverse.Rpg;

/// <summary>The land as the player knows it, and nothing behind that.</summary>
/// <param name="Wide">Hexes in a row; row by row they make the lists below.</param>
/// <param name="Threatened">Hexes that may burn tonight, as far as anyone can see.</param>
/// <param name="Legend">Which ground each letter of <paramref name="Rows"/> stands for. A space is a hex nobody has seen.</param>
/// <param name="Ages">How many days ago each hex was last seen: 0 for today, -1 for never.</param>
public sealed record MapView(HeroBrief Hero, string Name, string Text, int Day, int Wide, IReadOnlyDictionary<char, string> Legend, IReadOnlyList<string> Rows, IReadOnlyList<int> Ages, Hex Camp,
    IReadOnlyList<PlaceName> Names, IReadOnlyList<LegionView> Legions, IReadOnlyList<Hex> Threatened, SkyView Sky, IReadOnlyList<OmenView> Omens, IReadOnlyList<HeardView> Heard, IReadOnlyList<DeedView> Deeds, IReadOnlyList<LandPiece> Pieces, IReadOnlyList<TrackView> Tracks, IReadOnlyDictionary<string, int> Costs, IReadOnlyDictionary<string, Word> Words, IReadOnlyList<GoodView> Goods, FightNews? News);

/// <summary>How the last fight out there went, until something else is done.</summary>
public sealed record FightNews(bool Won, int Xp, bool Levelled, IReadOnlyList<GoodView> Parts);

/// <summary>The lands there are. One goes out to the one the camp stands in, and to no other.</summary>
public sealed record LandsView(HeroBrief Hero, int Day, IReadOnlyList<LandBrief> Lands);

/// <param name="Closed">Why nobody can go out there now; null for the land the camp stands in.</param>
/// <param name="Seen">How many of its parts somebody has been in, out of <paramref name="Parts"/>.</param>
/// <param name="Ago">Days since anybody was there; null for never.</param>
/// <param name="Kinds">Creatures that are known to live there.</param>
public sealed record LandBrief(string Id, string Name, string Text, string? Closed, int Seen, int Parts, int? Ago, IReadOnlyList<string> Kinds);

/// <summary>What people told today of the time nobody was out there.</summary>
/// <param name="Name">What came about: a rule, or what a fortune made of somebody.</param>
/// <param name="Who">Of a fortune: who came by it, and by which <paramref name="Thing"/>.</param>
public sealed record HeardView(string Name, string? Who, string? Thing, string Place, int Ago);

/// <param name="Now">"dry" or "wet".</param>
/// <param name="Since">How many days it has been so.</param>
/// <param name="Changes">In how many days it changes; null while nobody can tell yet.</param>
public sealed record SkyView(string Now, int Since, int? Changes);

/// <summary>Something that is going to begin, and can still be stopped: whoever changes the ground there has stopped it.</summary>
/// <param name="In">In how many days.</param>
/// <param name="Lays">What it will make of that ground.</param>
public sealed record OmenView(string Rule, string Name, string Text, Hex At, int In, string Lays);

/// <summary>Something a legion can do to a hex beside it.</summary>
/// <param name="Can">This legion can. If not, <paramref name="From"/> names skills that would let it.</param>
/// <param name="Makes">What becomes of each ground it does anything to.</param>
public sealed record DeedView(string Id, string Name, string Text, int Effort, bool Can, IReadOnlyDictionary<string, string> Makes, IReadOnlyList<string> From);

/// <param name="Makes">The ground that will be there.</param>
/// <param name="Threatened">Hexes that may burn tonight, then.</param>
/// <param name="Gives">What can be carried away from it.</param>
public sealed record DeedPreview(int Effort, string Makes, IReadOnlyList<Hex> Threatened, IReadOnlyList<GoodView> Gives);

/// <summary>What a fight would begin like.</summary>
/// <param name="Resting">They are found resting, because somebody crept up on them.</param>
/// <param name="Field">What lies on the field, besides open ground.</param>
public sealed record MeetPreview(bool Resting, IReadOnlyList<FieldGround> Field, IReadOnlyList<AlsoThere> Beside);

/// <summary>A herd of another kind that stands right beside them, and will be in it.</summary>
public sealed record AlsoThere(string Id, string What, int Bodies);
public sealed record FieldGround(string Ground, string Name, int Count);

/// <summary>What using a thing would do.</summary>
/// <param name="Unseen">How many hexes it would show that nobody has ever seen.</param>
public sealed record UsePreview(int Effort, IReadOnlyList<Becomes> Changes, IReadOnlyList<Hex> Threatened, int Unseen);
public sealed record Becomes(Hex At, string Ground);

/// <param name="Seen">Somebody has been where the name is written; otherwise it is only told of.</param>
public sealed record PlaceName(string Name, Hex At, bool Seen);

/// <param name="Effort">What is left of today's, and what it has every morning.</param>
/// <param name="Goal">Where it is on its way to.</param>
/// <param name="NoticedAt">How many hexes off wild creatures notice it, as it goes now.</param>
public sealed record LegionView(string Id, string Name, string Species, Hex At, EffortLeft Effort, bool Creeps, Hex? Goal, bool AtCamp, int NoticedAt, IReadOnlyList<MarchingStack> Stacks);
public sealed record EffortLeft(int Now, int Max);
public sealed record MarchingStack(string Kind, string Name, int Bodies);

/// <summary>What somebody left on the ground in passing.</summary>
/// <param name="To">The next hex they went to.</param>
/// <param name="Age">Days since they passed: 0 is last night.</param>
/// <param name="What">Their species.</param>
/// <param name="Bodies">How many they were.</param>
public sealed record TrackView(Hex At, Hex To, int Age, string What, string Name, int Bodies);

/// <param name="Kind">"wild" or "thing".</param>
/// <param name="What">Its record: a species, or a thing.</param>
/// <param name="Ago">Days since it was seen like this.</param>
/// <param name="Hearsay">Nobody has seen it; somebody told.</param>
/// <param name="Mood">How a wild legion would meet this one, as far as anybody can tell: eager, open, wary or hostile.</param>
/// <param name="State">How a thing is now.</param>
/// <param name="Asks">They would come along today, each for so many souls; null when they would not.</param>
/// <param name="Bound">What keeps them today, "pit" or "prey" (who eats them, or whom they eat): they neither run nor come at anybody, and are found resting.</param>
/// <param name="Home">Where they live, once their kind has been watched long enough.</param>
public sealed record LandPiece(string Id, string Kind, string What, string Name, string Text, Hex At, int Ago, bool Hearsay, int Bodies, int Level, string? Mood, string? State, IReadOnlyList<UseView> Uses, FortuneView? Fortune, int? Asks, Hex? Home, string? Bound);

/// <param name="Bodies">How many would come along, out of <paramref name="Of"/>.</param>
/// <param name="Left">Souls that are left then.</param>
public sealed record WelcomePreview(int Bodies, int Of, int Souls, int Left);

/// <summary>Of a thing: what it would make of a creature that stays near it. Of a wild legion: what it has made of one of them.</summary>
/// <param name="Name">What people call that one.</param>
/// <param name="Trait">What it has, and its text.</param>
/// <param name="By">Who can come by it: they come from <paramref name="Draws"/> hexes off, and take it staying no more than <paramref name="Within"/> hexes off, with what chance a day.</param>
/// <param name="Leaves">What it leaves behind when it falls.</param>
public sealed record FortuneView(string? Name, string Trait, string Text, IReadOnlyList<string> By, int Draws, int Within, int Chance, IReadOnlyList<GoodView> Leaves);
/// <param name="Sees">How far one sees from it, or 0.</param>
/// <param name="Deed">The name of the deed it takes, when it takes one; its price is then the deed's.</param>
public sealed record UseView(string With, string? Deed, int Effort, IReadOnlyList<GoodView> Gives, int Sees);

/// <summary>What happened after an order, in order. <paramref name="At"/> is where.</summary>
public sealed record ToldView(string What, int Day, Hex At, string Who, string? Whom, IReadOnlyDictionary<string, int> Numbers);
/// <param name="Place">Where the player is now: on the land still, or in a fight somebody has forced on them.</param>
public sealed record MapReport(IReadOnlyList<ToldView> Told, MapView Map, string Place);

/// <summary>A way, as far as anyone knows it.</summary>
/// <param name="Nights">Where the legion would be at the end of each day before it arrives.</param>
/// <param name="Effort">What is spent in all.</param>
/// <param name="Left">The effort it has when it is there and can be ordered again.</param>
public sealed record WayPreview(IReadOnlyList<Hex> Path, IReadOnlyList<Hex> Nights, int Effort, int Left);
