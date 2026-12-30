using FusionRpg.Core.Characters;

namespace FusionRpg.Core.Stats.Derived.Subsystems;

/// <summary>
/// Canonical absolute-attribute contributor for the unified actor (owner decision Q1, 2026-12-30).
/// Reads the actor's twelve absolute scores + level from the canonical store closure and emits
/// flat derived contributions; it never reads aptitude share and never multiplies `P(Θ)`.
///
/// <para><b>All twelve mapped.</b> The reference Studio sheet subsystem wired only seven (Might,
/// Fortitude, Vigor, Precision, Agility, Ferocity, Composure); this canonical subsystem adds
/// Onslaught, Pierce, Bulwark, Retribution and Focus to their declared combat/utility channels so
/// no attribute is silent. Precision/Agility/Ferocity/Composure carry the slope-11 contest terms
/// (accuracy = parity + slope×contestLevel + Precision; dodge = slope×contestLevel + Agility;
/// critRate = slope×contestLevel + Ferocity; critResist = slope×contestLevel + parity + Composure).</para>
/// </summary>
public sealed class AbsoluteAttributesSubsystem : IActorStatSubsystem
{
    readonly Func<StatContext, CharacterAttributeState?> _state;
    readonly Func<StatContext, int> _level;
    readonly CharacterAttributeRules _rules;

    public AbsoluteAttributesSubsystem(
        Func<StatContext, CharacterAttributeState?> state,
        Func<StatContext, int> level,
        CharacterAttributeRules rules)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _level = level ?? throw new ArgumentNullException(nameof(level));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
    }

    public string SubsystemId => "character.absolute-attributes";
    public int Order => 110;

    /// <summary>Contest level: RPG level + 5 × cultivation stage index. Stage index is 0 until the
    /// cultivation seam supplies it; the formula lives here so W2A.3 can feed it from one place.</summary>
    public static int ContestLevel(int rpgLevel, int stageIndex = 0) =>
        CharacterAttributeContest.ContestLevel(rpgLevel, stageIndex);

    public void ContributeDerived(StatContext ctx, ICollection<DerivedModifier> mods)
    {
        var state = _state(ctx);
        if (state is null) return;
        var contestLevel = ContestLevel(_level(ctx));

        // Might — universal offence.
        Add(mods, "Might", DerivedStatChannels.CombatPowerOmni, state.Score("Might"));

        // Fortitude — mitigation / defense.
        Add(mods, "Fortitude", DerivedStatChannels.CombatDefenseOmni, state.Score("Fortitude"));

        // Vigor — HP pool (the owner's HP rule, not a raw score on resource.max.hp).
        Add(mods, "Vigor", DerivedStatChannels.ResourceMax("hp"), _rules.MaxHp(state.Score("Vigor")));

        // Onslaught — breaks guard + reflect.
        Add(mods, "Onslaught", DerivedStatChannels.CombatBlockBreakOmni, state.Score("Onslaught"));
        Add(mods, "Onslaught", DerivedStatChannels.CombatParryBreakOmni, state.Score("Onslaught"));
        Add(mods, "Onslaught", DerivedStatChannels.CombatReflectResistDamageOmni, state.Score("Onslaught"));

        // Agility — dodge (slope-11 level base + absolute score).
        Add(mods, "Agility", DerivedStatChannels.CombatDodgeOmni,
            CharacterAttributeContest.Dodge(_rules, contestLevel, state.Score("Agility")));

        // Composure — crit-denial.
        Add(mods, "Composure", DerivedStatChannels.CombatCritResistOmni,
            CharacterAttributeContest.CritResist(_rules, contestLevel, state.Score("Composure")));

        // Pierce — breaks mitigation + shield.
        Add(mods, "Pierce", DerivedStatChannels.CombatPenetrationOmni, state.Score("Pierce"));
        Add(mods, "Pierce", DerivedStatChannels.CombatShieldPenOmni, state.Score("Pierce"));

        // Focus — utility: qi, cooldowns (efficiency ratio channel awaits data-driven absolute
        // scaling in W6; no raw score is pushed into a SumIncreased 0..1 cap channel).
        Add(mods, "Focus", DerivedStatChannels.ResourceMax("qi"), state.Score("Focus"));
        Add(mods, "Focus", DerivedStatChannels.SkillCooldown(DerivedStatChannels.ActionCategoryAttack), state.Score("Focus"));
        Add(mods, "Focus", DerivedStatChannels.SkillCooldown(DerivedStatChannels.ActionCategorySupport), state.Score("Focus"));
        Add(mods, "Focus", DerivedStatChannels.SkillCooldown(DerivedStatChannels.ActionCategoryStatus), state.Score("Focus"));

        // Bulwark — guard: parry/block rate + strength.
        Add(mods, "Bulwark", DerivedStatChannels.CombatParryRateOmni, state.Score("Bulwark"));
        Add(mods, "Bulwark", DerivedStatChannels.CombatParryStrengthOmni, state.Score("Bulwark"));
        Add(mods, "Bulwark", DerivedStatChannels.CombatBlockRateOmni, state.Score("Bulwark"));
        Add(mods, "Bulwark", DerivedStatChannels.CombatBlockStrengthOmni, state.Score("Bulwark"));

        // Retribution — reflect.
        Add(mods, "Retribution", DerivedStatChannels.CombatReflectRateOmni, state.Score("Retribution"));
        Add(mods, "Retribution", DerivedStatChannels.CombatReflectDamageOmni, state.Score("Retribution"));

        // Precision — accuracy (slope-11 parity + level base + absolute score).
        Add(mods, "Precision", DerivedStatChannels.CombatAccuracyOmni,
            CharacterAttributeContest.Accuracy(_rules, contestLevel, state.Score("Precision")));

        // Ferocity — crit rate + crit damage.
        Add(mods, "Ferocity", DerivedStatChannels.CombatCritRateOmni,
            CharacterAttributeContest.CritRate(_rules, contestLevel, state.Score("Ferocity")));
        Add(mods, "Ferocity", DerivedStatChannels.CombatCritDamageOmni, state.Score("Ferocity"));
    }

    static void Add(ICollection<DerivedModifier> mods, string attributeId, string channel, double value) =>
        mods.Add(new DerivedModifier(
            channel, DerivedModifierOp.Flat, value,
            SourceId: ContributionSourceIds.Attribute(attributeId)));

    /// <summary>The declared channel set per attribute, exposed for the coverage test/audit.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ChannelMap { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["Might"] = new[] { DerivedStatChannels.CombatPowerOmni },
            ["Fortitude"] = new[] { DerivedStatChannels.CombatDefenseOmni },
            ["Vigor"] = new[] { DerivedStatChannels.ResourceMax("hp") },
            ["Onslaught"] = new[]
            {
                DerivedStatChannels.CombatBlockBreakOmni,
                DerivedStatChannels.CombatParryBreakOmni,
                DerivedStatChannels.CombatReflectResistDamageOmni,
            },
            ["Agility"] = new[] { DerivedStatChannels.CombatDodgeOmni },
            ["Composure"] = new[] { DerivedStatChannels.CombatCritResistOmni },
            ["Pierce"] = new[]
            {
                DerivedStatChannels.CombatPenetrationOmni,
                DerivedStatChannels.CombatShieldPenOmni,
            },
            ["Focus"] = new[]
            {
                DerivedStatChannels.ResourceMax("qi"),
                DerivedStatChannels.SkillCooldown(DerivedStatChannels.ActionCategoryAttack),
                DerivedStatChannels.SkillCooldown(DerivedStatChannels.ActionCategorySupport),
                DerivedStatChannels.SkillCooldown(DerivedStatChannels.ActionCategoryStatus),
            },
            ["Bulwark"] = new[]
            {
                DerivedStatChannels.CombatParryRateOmni,
                DerivedStatChannels.CombatParryStrengthOmni,
                DerivedStatChannels.CombatBlockRateOmni,
                DerivedStatChannels.CombatBlockStrengthOmni,
            },
            ["Retribution"] = new[]
            {
                DerivedStatChannels.CombatReflectRateOmni,
                DerivedStatChannels.CombatReflectDamageOmni,
            },
            ["Precision"] = new[] { DerivedStatChannels.CombatAccuracyOmni },
            ["Ferocity"] = new[]
            {
                DerivedStatChannels.CombatCritRateOmni,
                DerivedStatChannels.CombatCritDamageOmni,
            },
        };
}
