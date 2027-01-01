namespace Keepverse.Rpg;

/// <summary>Every word content may use. The loader refuses anything else, so a typo cannot become a gift
/// that silently does nothing.</summary>
public static class Words
{
    public const string TroopPrefix = "troop:";

    /// <summary>A tag gift with a scope becomes a number on this channel: "Strike gains Fire".</summary>
    public const string GainsPrefix = "gains:";

    internal static readonly IReadOnlyList<string> OwnChannels = new[]
    {
        "hp", "armour", "power", "damage", "taken", "range", "radius", "push", "pushed", "chains", "cooldown", "status",
        "move", "speed", "bodies", "mains", "pincer",
        "stacks",   // most of a status it can hold, scoped by the status's tag
        "cost",     // move cost of a ground, scoped by the ground's tag
        "shelter",  // % less damage from hits for friends beside it
        "momentum", // % more damage per hex travelled this activation
        "shared",   // % of damage taken that goes to friends instead
        "spill",    // % of Ward and healing received that also reaches the troops
        "march",    // hexes the troops may move before answering an order
        "brawn",    // % of max health added to a hit as flat damage
    };

    public static readonly IReadOnlyList<string> ActionTags = new[]
    {
        "Strike", "Melee", "Ranged", "Iron", "Fire", "Frost", "Storm", "Element", "Area", "Travel", "Guard", "Order",
        "Impact", "Tick", "Main", "Quick", "Water",
    };

    public static readonly IReadOnlyList<string> ActorTags = new[]
    {
        "Flying", "Rooted",
        "Crossfire", // pincer works for its ranged hits
        "Evasive",   // provokes no parting blows
        "Reeling",   // cannot answer: no parting blow, brace or riposte
        "SelfOrder", // carries out its own orders
        "Stilled",   // its cooldowns only move when a body falls
    };

    /// <summary>These elements also count as "Element".</summary>
    public static readonly IReadOnlyList<string> Elements = new[] { "Fire", "Frost", "Storm" };

    public static readonly IReadOnlyList<string> Channels = OwnChannels
        .Concat(OwnChannels.Select(c => TroopPrefix + c))
        .Concat(ActionTags.Select(t => GainsPrefix + t)).ToArray();

    public static readonly IReadOnlyList<string> Places = new[]
    {
        "self", "other", "aroundOther", "hex",
        "lone", // the nearest enemy who started as one body, or else the nearest
    };
}

/// <summary>When a trigger can fire.</summary>
public enum Moment { Hit, HitTaken, Impact, Pushed, BodyFell, EnemyAdjacent, HexLeft, ActivationStart, ActivationEnd }

/// <summary>What a trigger can do.</summary>
public enum Effect { Strike, Heal, ApplyStatus, CopyStatus, SpendStatus, MakeGround, RegainMain, DelayedHit }

public enum Limit { Activation, Round, None }

public enum Slot { Main, Quick }

public enum Shape { Single, Arc, Line, Dash, Leap, Friend, Order, Burst }

public enum Stacking { Separate, Stronger, Count }

public enum GearSlot { Weapon, Armour, Charm }

public enum Rarity { Plain, Wrought, Fabled }

public enum Side { Warband, Enemy }

public sealed class ContentException : Exception
{
    public ContentException(string message) : base(message) { }
}
