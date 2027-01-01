using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What every content record has: an id, a name and one line of text for the player.</summary>
public abstract record Entry(string Id, string Name, string Text)
{
    /// <summary>What no other record of its kind does. A record that cannot say it should not exist.</summary>
    public string Only { get; internal set; } = "";
}

public sealed record PointGift(string Channel, Op Op, double Amount, TagSet For);

public sealed record AttributeEntry(string Id, string Name, string Text, IReadOnlyList<PointGift> PerPoint) : Entry(Id, Name, Text);

public sealed record SpeciesEntry(string Id, string Name, string Text, string Troop, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

public sealed record SkillEntry(string Id, string Name, string Text, Slot Slot, IReadOnlyList<string> Tags, Shape Shape, int Range, int Radius,
    decimal Coef, int Cooldown, int Push, int Pull, int Chains, int Stacks, decimal Ward, decimal Heal, decimal Order, bool Cleanses,
    string? Status, Need Need) : Entry(Id, Name, Text);

/// <param name="Turns">Activations of the bearer it lasts; for a counted status, one is lost each.</param>
/// <param name="Rounds">Or: round ends it outlives.</param>
public sealed record StatusEntry(string Id, string Name, string Text, TagSet Tag, bool Bad, int Turns, int Rounds, int Max, Stacking Stacking,
    decimal StartTick, decimal HexTick, decimal HitMore, decimal HitMoreMax, int FreezeAt, bool Absorbs, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

public sealed record ElementEntry(string Id, string Name, string Text, string? Status, IReadOnlyDictionary<string, string> Changes,
    string? Conducts, decimal ConductShare) : Entry(Id, Name, Text);

public sealed record GroundEntry(string Id, string Name, string Text, bool Plain, bool BlocksMove, bool BlocksSight, bool Breaks, decimal Cover, int CoverFrom,
    TagSet Tag, int Cost, int Slides, string? Grants, decimal GrantShare, string? Clears, int Lasts, string? SpreadsTo) : Entry(Id, Name, Text);

/// <summary>How a unit weighs what it could do.</summary>
public sealed record Mind(string About, decimal Damage, decimal Kill, decimal Hero, decimal Status, decimal Heal, decimal Friends, int Keep);

public sealed record UnitEntry(string Id, string Name, string Text, decimal Hp, decimal Power, decimal Armour, int Move, int Speed, int Range, decimal Cost, int From,
    bool Champion, bool Support, IReadOnlyList<string> Strike, IReadOnlyList<string> Skills, IReadOnlyList<GiftSpec> Gifts, Mind Mind) : Entry(Id, Name, Text)
{
    public bool Melee => Range == 1;
}

public sealed record BaseEntry(string Id, string Name, string Text, GearSlot Slot, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

public sealed record AffixEntry(string Id, string Name, string Text, IReadOnlyList<GearSlot> Slots, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

public sealed record FabledEntry(string Id, string Name, string Text, string Base, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text);

/// <param name="Arm">The attribute it belongs to; none for a bridge between two arms.</param>
public sealed record NodeEntry(string Id, string Name, string Text, string? Arm, int X, int Y, IReadOnlyList<string> Links, Need Need, IReadOnlyList<GiftSpec> Gifts) : Entry(Id, Name, Text)
{
    /// <summary>The free middle of the tree, as a link.</summary>
    public const string Centre = "centre";
}

public sealed record ClosingRing(int Round, string Ground);

public sealed record LateStack(int Round, decimal Budget);

/// <param name="ToAll">Its gifts reach everyone, not only the enemy.</param>
/// <param name="Mirror">The elite gets the hero's tree nodes.</param>
public sealed record TwistEntry(string Id, string Name, string Text, bool ToAll, IReadOnlyList<GiftSpec> Gifts, ClosingRing? Ring, LateStack? Late, bool Mirror) : Entry(Id, Name, Text);

public sealed record PresetEntry(string Id, string Name, string Text, string Species, string Weapon, IReadOnlyDictionary<string, int> Scores) : Entry(Id, Name, Text);
