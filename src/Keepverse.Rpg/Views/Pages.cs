namespace Keepverse.Rpg;

// The pages of the client, field for field. The client's port is the contract; names here follow it.

/// <summary>A worn piece, as far as it can be seen.</summary>
public sealed record PieceView(string Base, string? Fabled);
public sealed record OutfitView(
    [property: System.Text.Json.Serialization.JsonPropertyName("Weapon")] PieceView? Weapon,
    [property: System.Text.Json.Serialization.JsonPropertyName("Armour")] PieceView? Armour,
    [property: System.Text.Json.Serialization.JsonPropertyName("Charm")] PieceView? Charm);

/// <param name="Save">The id the host keeps this hero under.</param>
/// <param name="Place">The page one is on when nothing else is open: the camp, or the land.</param>
public sealed record HeroBrief(string Name, string Species, int Level, int Xp, int XpToNext, int Points, int Nodes, OutfitView Worn, string? Save, string Place);
public sealed record ItemView(string Id, string Base, string Name, string Slot, string Rarity, int Level, IReadOnlyList<GiftView> Gifts, string? Fabled)
{
    /// <summary>The name of whoever wore it and is dead.</summary>
    public string? Once { get; init; }
}
public sealed record AttributeView(string Id, string Name, int Score, string Gives)
{
    public string Posture { get; init; } = "";
}
public sealed record NamedKind(string Kind, string Name, string Text, IReadOnlyList<OwnSkill> Skills);
/// <summary>A skill a species is born with, beside its Strike.</summary>
public sealed record OwnSkill(string Id, string Name, string Slot, string Text);

/// <param name="Over">Why nothing can happen in it any more; null while it goes on.</param>
public sealed record SaveView(string Id, HeroBrief Hero, string Note, string? Over);
/// <param name="Lost">Saves that are there but cannot be read any more.</param>
public sealed record TitleView(IReadOnlyList<SaveView> Saves, bool CanStartNew, int Lost);

/// <summary>The blow one is born with, for whoever takes no weapon.</summary>
public sealed record BlowView(decimal Power, int Range, IReadOnlyList<string> Tags);
/// <param name="Bodies">How many of each stack on offer would march with one of this species.</param>
public sealed record SpeciesView(string Id, string Name, string Gift, BlowView Blow, IReadOnlyDictionary<string, int> Bodies, IReadOnlyList<OwnSkill> Skills);
/// <param name="Weapon">None to fight with what the species is born with.</param>
/// <param name="Stack">The species whose bodies march along; the first on offer when the page does not say.</param>
public sealed record HeroDraft(string Name, string Species, string? Weapon, IReadOnlyDictionary<string, int> Attributes, string? Stack = null);
public sealed record PresetView(string Id, string Name, string Text, HeroDraft Draft);
/// <param name="Stacks">Who may march along.</param>
public sealed record CreationView(IReadOnlyList<SpeciesView> Species, IReadOnlyList<NamedKind> Stacks, IReadOnlyList<AttributeView> Attributes, int Points, int Maximum,
    IReadOnlyList<ItemView> Weapons, IReadOnlyList<PresetView> Presets);

public sealed record TroopView(string Kind, string Name, int Bodies);
/// <param name="News">How the last contract ended, until the next one is taken.</param>
/// <param name="At">Where the camp stands, or stood last; none where nobody keeps a world.</param>
public sealed record CampView(HeroBrief Hero, IReadOnlyList<TroopView> Troops, IReadOnlyList<string> Notes, News? News, IReadOnlyList<string> Warnings, int Day, PlaceKnown? At);

/// <param name="Late">The round it enters; none when it is there from the start.</param>
/// <param name="Facts">What an elite is beyond its species, and what anyone carries.</param>
public sealed record FoeView(string Kind, string Name, int Bodies, bool Elite, int? Late, IReadOnlyList<Fact> Facts);
public sealed record OpeningView(string Id, string Name, string Text);
public sealed record TwistView(string Id, string Name, string Text);
/// <param name="Words">For its grounds.</param>
/// <param name="Changes">What wearing the promised item would change on this hero now.</param>
public sealed record ContractView(string Id, string Offer, int Level, string Title, IReadOnlyList<FoeView> Foes, IReadOnlyList<string> Grounds,
    IReadOnlyList<TwistView> Twists, ItemView Promised, int Xp, IReadOnlyDictionary<string, Word> Words, IReadOnlyList<ChangeView> Changes, OpeningView Opening, int Days);

public sealed record DropItem(ItemView Item, IReadOnlyList<ChangeView> Changes);
/// <param name="Cost">What it cost that the hero fell, as a sentence; none when the hero stood.</param>
/// <param name="Home">What one of the player's dead wore, won back in this fight: it is no choice, and in the bag already.</param>
public sealed record DropView(IReadOnlyList<DropItem> Items, int Xp, bool Levelled, string? Cost, IReadOnlyList<ItemView> Home);

public sealed record HeroSkill(string Id, string Name, string Slot, IReadOnlyList<string> Tags, string Text, bool Open, string Needs, IReadOnlyList<NeedView> Missing)
{
    /// <summary>It comes along into a fight. What one is born with and what gear teaches always does.</summary>
    public bool Carried { get; init; }
    /// <summary>It takes one of the places.</summary>
    public bool Places { get; init; }
}
public sealed record WornView(
    [property: System.Text.Json.Serialization.JsonPropertyName("Weapon")] ItemView? Weapon,
    [property: System.Text.Json.Serialization.JsonPropertyName("Armour")] ItemView? Armour,
    [property: System.Text.Json.Serialization.JsonPropertyName("Charm")] ItemView? Charm);
/// <summary>What one body of somebody has left of a pool that can run low.</summary>
/// <param name="Status">What that makes of them; none while they have enough.</param>
/// <param name="Takes">The same in numbers.</param>
public sealed record PoolView(string Id, string Name, int Left, int Most, Word? Status, IReadOnlyList<string> Takes);
public sealed record HeroView(HeroBrief Hero, IReadOnlyList<AttributeView> Attributes, IReadOnlyList<NumberView> Numbers, IReadOnlyList<HeroSkill> Skills,
    WornView Worn, IReadOnlyList<ItemView> Bag, IReadOnlyList<GiftView> Locked)
{
    /// <summary>How many learned skills come along into a fight.</summary>
    public int SkillPlaces { get; init; }
    /// <summary>Souls for taking all points or all nodes back now.</summary>
    public int AgainPrice { get; init; }
    public IReadOnlyList<PoolView> Pools { get; init; } = Array.Empty<PoolView>();
}

public sealed record NodeView(string Id, string Name, string Text, int X, int Y, string State, string Needs, string? Arm, IReadOnlyList<NeedView> Missing)
{
    /// <summary>What it still costs, and how much of that there is.</summary>
    public IReadOnlyList<RecipeNeed> Asks { get; init; } = Array.Empty<RecipeNeed>();
}
public sealed record TreeView(int Points, int Most, IReadOnlyList<NodeView> Nodes, IReadOnlyList<IReadOnlyList<string>> Links);

/// <summary>Where the player stands after a command.</summary>
public sealed record NowAt(string Place);
