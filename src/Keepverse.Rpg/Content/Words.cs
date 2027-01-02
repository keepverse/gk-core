namespace Keepverse.Rpg;

/// <summary>The words the rules of the game itself bring.</summary>
public static class Words
{
    public const string TroopPrefix = "troop:";

    /// <summary>A tag gift with a scope becomes a number on this channel: "Strike gains Fire".</summary>
    public const string GainsPrefix = "gains:";

    /// <summary>So many percent of a blow's element, or of the one the gift is for, are this one instead.</summary>
    public const string ConvertsPrefix = "converts:";

    /// <summary>A number the player is told of in the words of its record, for alone it says nothing.</summary>
    internal static bool IsTold(string channel) => channel.StartsWith(GainsPrefix, StringComparison.Ordinal) || channel.StartsWith(ConvertsPrefix, StringComparison.Ordinal);

    public static readonly Vocabulary Core = new(
        new ChannelWord[]
        {
            new("hp", 1), new("armour"), new("power"), new("damage"), new("taken", double.NegativeInfinity), new("range"), new("radius"), new("push"), new("pushed", double.NegativeInfinity),
            new("chains"), new("cooldown"), new("status"), new("move"), new("speed", double.NegativeInfinity), new("bodies"), new("mains"), new("pincer"),
            new("stacks", 1), // most of a status it can hold, scoped by the status's tag
            new("cost", 1),   // move cost of a ground, scoped by the ground's tag
            new("shelter"),   // % less damage from hits for friends beside it
            new("momentum"),  // % more damage per hex travelled this activation
            new("shared"),    // % of damage taken that goes to friends instead
            new("spill"),     // % of Ward and healing received that also reaches the troops
            new("march"),     // hexes the troops may move before answering an order
            new("brawn"),     // % of max health added to a hit as flat damage
            new("flees"),     // % of its starting health below which it runs for the rim
            new("crowd", 1),  // how many bodies can get at each of its own
            new("sweep", 1),  // how many bodies of a stack one of its own strikes at once
            new("pack"),      // how full its back is, in percent: what it can put down in a fight
            new("dodge", Listed: true), new("accuracy", Listed: true),            // not being where a blow lands, and landing it all the same
            new("block", Listed: true), new("blockBreak", Listed: true),       // stopping part of a blow, and not letting it
            new("reflect", Listed: true), new("reflectResist", Listed: true), // making a blow cost its striker, and not paying
            new("guards", Listed: true),              // how much oftener others step in for it in a fight
            new("shield", Listed: true),              // % more of whatever Ward it is given
            new("toughness", Listed: true), new("sunder", Listed: true), // wearing a Ward down slower, and faster
            new("taunt", Listed: true),               // % more that hurting it is worth to whoever chooses for themselves
            new("resistance", Listed: true), new("breach", Listed: true), // suffering less of an element, and getting through that; scoped by it
            new("steadfast", Listed: true), new("recovery", Listed: true), // how weakly what ails it takes hold, and how soon that passes; scoped by the tag of the status
            new("leech", Listed: true),               // % of the health its blows take that comes to it
            new("crit", Listed: true), new("critResist", Listed: true),           // striking home, and not letting it
            new("critDamage", Listed: true), new("critDamageResist", Listed: true), // how much worse that is, in percent of the blow
            new("thrift", Listed: true),              // % more that can be done with what a pool holds, scoped by the pool and the skill
            new("penetration", Listed: true),                       // makes armour thinner
            new("control"),   // % of the player's will it carries out: how hard it strikes, and how often it does as it likes
        },
        tags: new[] { "Strike", "Melee", "Ranged", "Iron", "Element", "Area", "Travel", "Guard", "Order", "Impact", "Tick", "Main", "Quick", "Water", "Precise" },
        actorTags: new[]
        {
            "Flying", "Rooted",
            "Grounded",  // does not fly, whatever else it is
            "Crossfire", // pincer works for its ranged hits
            "Evasive",   // provokes no parting blows
            "Reeling",   // cannot answer: no parting blow, brace or riposte
            "SelfOrder", // carries out its own orders
            "Blind",     // steps in for nobody: it does not see the blow coming
            "Hidden",    // the other side does not know that it is there
            "Stilled",   // its cooldowns only move when a body falls
        })
    { Moments = Moment.Core, Effects = Effects.Core, Conditions = Conditions.Core, Steps = BlowSteps.Core };

    /// <summary>A blow with any element counts as this too. Which elements there are only the pack says.</summary>
    public const string Element = "Element";

    public static readonly IReadOnlyList<string> Places = new[]
    {
        "self", "other", "aroundOther", "hex",
        "lone", // the nearest enemy who started as one body, or else the nearest
    };
}

/// <summary>When a trigger can answer, in the words of the game itself.</summary>
public static class Moment
{
    public const string Hit = "Hit", HitTaken = "HitTaken", Impact = "Impact", Pushed = "Pushed", BodyFell = "BodyFell", EnemyAdjacent = "EnemyAdjacent", HexLeft = "HexLeft",
        ActivationStart = "ActivationStart", ActivationEnd = "ActivationEnd", RoundEnd = "RoundEnd", Evaded = "Evaded", StruckHome = "StruckHome",
        Begins = "Begins", Acts = "Acts", Touched = "Touched", GroundTurned = "GroundTurned", Broken = "Broken", Found = "Found";

    internal static readonly IReadOnlyList<string> Core = new[] { Hit, HitTaken, Impact, Pushed, BodyFell, EnemyAdjacent, HexLeft, ActivationStart, ActivationEnd, RoundEnd, Evaded, StruckHome, Begins, Acts, Touched, Broken, GroundTurned, Found };
}

public enum Limit { Activation, Round, None }

public enum Slot { Main, Quick }

/// <summary>What a skill is aimed at, and how it gets there.</summary>
public enum Shape
{
    Single, Arc, Line, Dash, Leap, Friend, Order, Burst, Charge,
    Foe,    // an enemy, without a blow
    Anyone, // whoever else stands in range, friend or enemy
    Walk,   // a hex it can walk to beside its Move
    Ground, // a hex, whoever stands there
    Fallen, // somebody of its own with a name who lies there
}

public enum Stacking { Separate, Stronger, Count }

public enum GearSlot { Weapon, Armour, Charm }

public enum Rarity { Plain, Wrought, Fabled }

public enum Side { Warband, Enemy }
