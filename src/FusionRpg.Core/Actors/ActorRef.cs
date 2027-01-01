using FusionRpg.Core.Battle;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Items.Consumables;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;

namespace FusionRpg.Core.Actors;

/// <summary>
/// Who an actor is. This is all a caller hands over: a saved id, or an authored definition that only the
/// generators in this assembly make. It has no place for items, nodes, auras, statuses or numbers.
/// </summary>
public sealed record ActorRef
{
    internal ActorRef(string? savedId, ActorDefinition? definition) => (SavedId, Definition) = (savedId, definition);

    public string? SavedId { get; }
    public ActorDefinition? Definition { get; }

    public static ActorRef Saved(string actorId) => string.IsNullOrWhiteSpace(actorId)
        ? throw new ArgumentException("a saved actor is named by its id", nameof(actorId))
        : new ActorRef(actorId, null);

    internal static ActorRef Authored(ActorDefinition definition) =>
        new(null, definition ?? throw new ArgumentNullException(nameof(definition)));
}

/// <summary>An actor that content or a generator wrote: a wave creature, a boss, a structure.</summary>
public sealed record ActorDefinition
{
    public string SpeciesId { get; init; } = "";
    public int TypeId { get; init; }
    public int Level { get; init; } = 1;
    /// <summary>The power index, when it is not the level.</summary>
    public int? Theta { get; init; }
    public ElementTypeId? ElementPrimary { get; init; }
    public ElementTypeId? ElementSecondary { get; init; }
    public IReadOnlyList<string> TraitIds { get; init; } = Array.Empty<string>();
    public long Hp { get; init; }
    public long Atk { get; init; }
    public long Defense { get; init; }
    public long AttackIntervalMs { get; init; }
    public IReadOnlyList<string> ActionIds { get; init; } = Array.Empty<string>();
    /// <summary>The aptitude points a generated build spends.</summary>
    public AptitudeAllocation Build { get; init; } = AptitudeAllocation.Empty;
    /// <summary>The enemy commander whose pattern shapes this actor.</summary>
    public CommanderPattern? LedBy { get; init; }
    /// <summary>Extra lines of an authored stat block.</summary>
    public IReadOnlyList<BoundDerivedAtom> Lines { get; init; } = Array.Empty<BoundDerivedAtom>();

    /// <summary>A creature of a species at a level, with that level's base numbers.</summary>
    internal static ActorDefinition Creature(CreatureSpeciesDef species, int level) => new ActorDefinition
    {
        SpeciesId = species.SpeciesId, TypeId = species.CreatureTypeId,
        ElementPrimary = species.ElementPrimary, ElementSecondary = species.ElementSecondary,
        TraitIds = species.TraitPool, AttackIntervalMs = species.AttackIntervalMs,
    }.At(level);

    internal ActorDefinition At(int level) => this with
    {
        Level = level, Hp = BattleRuleset.BaseHp(level), Atk = BattleRuleset.BaseAtk(level), Defense = BattleRuleset.BaseDefense(level),
    };
}

/// <summary>An enemy commander's pattern and the index its points are budgeted at.</summary>
public sealed record CommanderPattern(string PatternId, long Theta);

/// <summary>What a running fight changes about an actor. Only the battle code in this assembly fills it; one
/// contributor reads it.</summary>
public sealed record BattleMoment
{
    public static readonly BattleMoment None = new();

    /// <summary>Saved actors on the same side, whose shared auras reach this one.</summary>
    public IReadOnlyList<string> Allies { get; internal init; } = Array.Empty<string>();
    public int Injuries { get; internal init; }
    public IReadOnlyList<DraughtMod> Draughts { get; internal init; } = Array.Empty<DraughtMod>();
    public IReadOnlyList<LiveLine> Live { get; internal init; } = Array.Empty<LiveLine>();
}

/// <summary>A change that lasts while its source does. Increased and More are fractions: 0.2 is 20%.</summary>
public readonly record struct LiveLine(string Source, string Channel, ModifierOp Op, double Amount);
