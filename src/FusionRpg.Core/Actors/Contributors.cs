using System.Text.Json;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Battle.Ai;
using FusionRpg.Core.Battle.Timeline;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.Effects.Atoms.Power;
using FusionRpg.Core.Expeditions;
using FusionRpg.Core.Items.Consumables;
using FusionRpg.Core.PassiveTree.Resolve;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using FusionRpg.Core.Status;
using Keepverse.Actor;
using static FusionRpg.Core.Actors.ActorChannels;

namespace FusionRpg.Core.Actors;

/// <summary>An actor as the contributors see it: one saved record or one definition, and the fight it is in.
/// Only the host makes one, so nothing outside can feed a contributor.</summary>
sealed record ActorSubject(SavedActor? Saved, ActorDefinition? Authored, IReadOnlyList<SavedActor> Allies, BattleMoment Moment)
{
    ActorDefinition Body => Authored ?? throw new InvalidOperationException("an actor is saved or authored");

    public string SpeciesId => Saved?.SpeciesId ?? Body.SpeciesId;
    public int TypeId => Saved?.TypeId ?? Body.TypeId;
    public int Level => Saved?.Level ?? Body.Level;
    public int Theta => Saved?.Level ?? Body.Theta ?? Body.Level;
    public IReadOnlyList<string> TraitIds => Saved?.TraitIds ?? Body.TraitIds;
    public IReadOnlyList<string> ActionIds => Saved?.ActionIds ?? Body.ActionIds;
    public long AttackIntervalMs => Saved?.AttackIntervalMs ?? Body.AttackIntervalMs;
    public ElementTypeId? ElementPrimary => Saved is { } s ? s.ElementPrimary : Body.ElementPrimary;
    public ElementTypeId? ElementSecondary => Saved is { } s ? s.ElementSecondary : Body.ElementSecondary;
    public long OwnAtk => Saved?.Attributes.Score("Might") ?? Body.Atk;
    public long OwnDefense => Saved?.Attributes.Score("Fortitude") ?? Body.Defense;
}

abstract class Giver : IContributor<ActorSubject>
{
    protected readonly ActorChannels Channels;
    protected Giver(ActorChannels channels) => Channels = channels;

    public abstract string Id { get; }
    public abstract Contributed From(ActorSubject who);

    protected static Contribution Give(string source, Gift gift) => new(source, gift, Need.None);
    protected static Contribution Give(string source, string channel, double flat) => Give(source, Flat(channel, flat));
    protected IEnumerable<Contribution> Give(IEnumerable<DerivedModifier> lines) => lines.Select(l => Give(l.SourceId, Channels.Line(l)));
    protected IEnumerable<Contribution> Give(IEnumerable<BoundDerivedAtom> lines) => lines.Select(l => Give(l.SourceId, Channels.Line(l.Channel, l.Op, l.Amount)));

    /// <summary>The gifts of worn or innate content. Increases in <c>stat.modify</c> are per-mille.</summary>
    protected IEnumerable<Contribution> Give(IEnumerable<EquippedAtomInput> atoms) => atoms.Select(a => Give(a.SourceId, Read(a)));

    Gift Read(EquippedAtomInput input)
    {
        var atom = input.Atom;
        if (atom.KindId is not ("stat.derived" or "stat.modify"))
            return new Gift.Refused(atom.AtomId, $"'{atom.KindId}' is an effect, not a number of the wearer");
        var pars = CostFunction.Read(atom.ParamsJson);
        if (!pars.TryGetValue("channel", out var ch) || ch.ValueKind != JsonValueKind.String
            || !pars.TryGetValue("amount", out var am) || am.ValueKind != JsonValueKind.Number)
            return new Gift.Refused(atom.AtomId, "the line names no single channel and amount");
        var (channel, amount) = (ch.GetString()!, am.GetDouble());
        var opText = pars.TryGetValue("op", out var op) && op.ValueKind == JsonValueKind.String ? op.GetString()!.ToLowerInvariant() : "";
        if (atom.KindId == "stat.derived")
            return BoundDerivedAtom.TryParseOp(opText, out var derived)
                ? Channels.Line(channel, derived, amount)
                : new Gift.Refused(atom.AtomId, $"'{opText}' is not an operation of this kind");
        return opText switch
        {
            "flat" => Primary(channel, Op.Flat, amount),
            "increased" => Primary(channel, Op.Increased, amount / 10),
            "more" => Primary(channel, Op.More, amount / 10),
            _ => new Gift.Refused(atom.AtomId, $"'{opText}' is not an operation of this kind"),
        };
    }
}

/// <summary>What the level alone gives: the power index and the pools that grow with it.</summary>
sealed class LevelGiver : Giver
{
    public LevelGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "level";

    public override Contributed From(ActorSubject who)
    {
        var theta = Math.Max(1, who.Theta);
        var gifts = new List<Contribution>
        {
            Give(ContributionSourceIds.Progression, DerivedStatChannels.ProgressionPower, who.Theta),
            Give(ContributionSourceIds.Progression, DerivedStatChannels.ProgressionRealm, StatusPolicy.ProgressionPowerStubDefault),
        };
        foreach (var id in DerivedStatChannels.ResourceIds.Where(id => id != "hp"))
        {
            gifts.Add(Give(ContributionSourceIds.ResourceBaseline, DerivedStatChannels.ResourceMax(id), BattleRuleset.BaseResourceMax(theta, id, 0)));
            gifts.Add(Give(ContributionSourceIds.ResourceBaseline, DerivedStatChannels.ResourceRegen(id), BattleRuleset.BaseResourceRegen(theta, id)));
        }
        return Contributed.Of(gifts, "no level");
    }
}

/// <summary>The actor's own build: a saved character's attribute scores, or an authored stat block with the
/// points its generator spent.</summary>
sealed class AttributesGiver : Giver
{
    public AttributesGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "attributes";

    public override Contributed From(ActorSubject who)
    {
        var gifts = (who.Saved is { } saved ? Scores(saved) : StatBlock(who, who.Authored!)).ToList();
        var divisors = BattleTuningHub.Tuning;
        foreach (var (element, divisor) in new[] { (who.ElementPrimary, (long)divisors.PrimaryAffinityDivisor), (who.ElementSecondary, divisors.SecondaryAffinityDivisor) })
        {
            if (element is not { } e) continue;
            gifts.Add(Give(ContributionSourceIds.BattleBaseline, $"combat.power.{e.ToElementId()}", who.OwnAtk / divisor));
            gifts.Add(Give(ContributionSourceIds.BattleBaseline, $"combat.defense.{e.ToElementId()}", who.OwnDefense / divisor));
        }
        return Contributed.Of(gifts, "no build");
    }

    static IEnumerable<Contribution> Scores(SavedActor who)
    {
        var rules = CharacterAttributeRulesHub.Rules;
        var contest = CharacterAttributeContest.ContestLevel(who.Level, 0);
        Contribution Of(string attribute, string channel, double value) => Give(ContributionSourceIds.Attribute(attribute), channel, value);
        int Score(string attribute) => who.Attributes.Score(attribute);

        yield return Of("Vigor", MaxHp, Math.Max(1, rules.MaxHp(Score("Vigor"))));
        yield return Of("Agility", DerivedStatChannels.CombatDodgeOmni, CharacterAttributeContest.Dodge(rules, contest, Score("Agility")));
        yield return Of("Composure", DerivedStatChannels.CombatCritResistOmni, CharacterAttributeContest.CritResist(rules, contest, Score("Composure")));
        yield return Of("Precision", DerivedStatChannels.CombatAccuracyOmni, CharacterAttributeContest.Accuracy(rules, contest, Score("Precision")));
        yield return Of("Ferocity", DerivedStatChannels.CombatCritRateOmni, CharacterAttributeContest.CritRate(rules, contest, Score("Ferocity")));
        foreach (var (attribute, channels) in PerPoint)
            foreach (var channel in channels)
                yield return Of(attribute, channel, Score(attribute));
    }

    /// <summary>Scores worth one point of a number each.</summary>
    static readonly (string Attribute, string[] Channels)[] PerPoint =
    {
        ("Might", new[] { DerivedStatChannels.CombatPowerOmni }),
        ("Fortitude", new[] { DerivedStatChannels.CombatDefenseOmni }),
        ("Onslaught", new[] { DerivedStatChannels.CombatBlockBreakOmni, DerivedStatChannels.CombatParryBreakOmni, DerivedStatChannels.CombatReflectResistDamageOmni }),
        ("Pierce", new[] { DerivedStatChannels.CombatPenetrationOmni, DerivedStatChannels.CombatShieldPenOmni }),
        ("Focus", new[] { DerivedStatChannels.ResourceMax("qi"), DerivedStatChannels.SkillCooldown(DerivedStatChannels.ActionCategoryAttack),
            DerivedStatChannels.SkillCooldown(DerivedStatChannels.ActionCategorySupport), DerivedStatChannels.SkillCooldown(DerivedStatChannels.ActionCategoryStatus) }),
        ("Bulwark", new[] { DerivedStatChannels.CombatParryRateOmni, DerivedStatChannels.CombatParryStrengthOmni, DerivedStatChannels.CombatBlockRateOmni, DerivedStatChannels.CombatBlockStrengthOmni }),
        ("Retribution", new[] { DerivedStatChannels.CombatReflectRateOmni, DerivedStatChannels.CombatReflectDamageOmni }),
        ("Ferocity", new[] { DerivedStatChannels.CombatCritDamageOmni }),
    };

    IEnumerable<Contribution> StatBlock(ActorSubject who, ActorDefinition body)
    {
        var theta = who.Theta;
        var gifts = new List<Contribution>();
        void Base(string channel, double value) => gifts.Add(Give(ContributionSourceIds.BattleBaseline, channel, value));
        Base(MaxHp, body.Hp);
        Base(DerivedStatChannels.CombatDefenseOmni, body.Defense);
        Base(DerivedStatChannels.CombatAccuracyOmni, BattleRuleset.BaseAccuracy(theta));
        Base(DerivedStatChannels.CombatDodgeOmni, BattleRuleset.BaseDodge(theta));
        Base(DerivedStatChannels.CombatCritRateOmni, BattleRuleset.BaseCritRate(theta));
        Base(DerivedStatChannels.CombatCritResistOmni, BattleRuleset.BaseCritResist(theta));
        gifts.AddRange(Give(body.Lines));

        var build = body.Build;
        if (body.LedBy is { } led)
        {
            var commander = new ZombossCommanderAllocation(led.PatternId);
            commander.Refresh(AllocationScope.Commander, led.Theta, AptitudeTuningHub.Tuning);
            build += commander.Resolve(new StatContext());
        }
        if (build.GrandTotal() > 0)
            gifts.AddRange(Give(AptitudeResolver.Resolve(build, AptitudeTuningHub.Tuning, new PowerLadder(PowerTuningHub.Tuning), theta, Channels.Registry)));
        return gifts;
    }
}

/// <summary>Worn items: their own lines, socketed inserts, combinations and titles.</summary>
sealed class ItemsGiver : Giver
{
    public ItemsGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "items";

    public override Contributed From(ActorSubject who) => who.Saved is null
        ? Contributed.Nothing("an authored actor wears nothing")
        : Contributed.Of(Give(who.Saved.Items.Where(i => !i.IsInnate)), "wears nothing");
}

/// <summary>Open nodes of the passive tree.</summary>
sealed class TreeGiver : Giver
{
    public TreeGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "tree";

    public override Contributed From(ActorSubject who) => who.Saved is null
        ? Contributed.Nothing("an authored actor has no passive tree")
        : Contributed.Of(who.Saved.Tree.Select(l => Give(l.Source, Read(l))), "owns no open node");

    Gift Read(TreeLine line) => line.KindId switch
    {
        "stat.modify" => Primary(line.Channel, line.Op, line.Amount),
        "stat.derived" when line.DerivedOp is { } op => Channels.Line(line.Channel, op, line.Amount),
        _ => new Gift.Refused(line.KindId, "a node's triggered effect has no runner in a fight"),
    };
}

/// <summary>What the species gives: tempo, elements, innate magnitudes and progression layers.</summary>
sealed class SpeciesGiver : Giver
{
    public SpeciesGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "species";

    public override Contributed From(ActorSubject who)
    {
        var speed = SpeciesTempoProjection.SpeedFor(who.AttackIntervalMs, BattleTuningHub.Tuning.SpeciesTempoReferenceIntervalMs, DerivedStatPolicy.TurnDefaultSpeed);
        var gifts = new List<Contribution> { Give(ContributionSourceIds.BattleBaseline, DerivedTurnChannels.Speed, speed - Channels.Define(DerivedTurnChannels.Speed).DefaultValue) };
        foreach (var element in new[] { who.ElementPrimary, who.ElementSecondary })
            if (element is { } e) gifts.Add(Give(ContributionSourceIds.BattleBaseline, new Gift.Tag("element:" + e.ToElementId())));
        if (who.Saved is { } saved)
        {
            gifts.AddRange(Give(saved.Items.Where(i => i.IsInnate)));
            if (saved.SpeciesLayers.Count > 0)
                gifts.AddRange(Give(SpeciesLayerProjector.Resolve(saved.SpeciesLayers, new PowerLadder(PowerTuningHub.Tuning).Value(who.Theta))));
        }
        return Contributed.Of(gifts, "no species");
    }
}

sealed class TraitsGiver : Giver
{
    public const string Tag = "trait:";
    public TraitsGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "traits";

    public override Contributed From(ActorSubject who) =>
        Contributed.Of(who.TraitIds.Distinct(StringComparer.Ordinal).SelectMany(Of), "has no trait");

    static IEnumerable<Contribution> Of(string id)
    {
        var source = ContributionSourceIds.Trait(id);
        return TraitBattleCatalog.IsKnown(id)
            ? TraitAtomSource.Current.ModsFor(id).Select(m => Give(source, m.ChannelId, m.Amount)).Prepend(Give(source, new Gift.Tag(Tag + id)))
            : new[] { Give(source, new Gift.Refused(id, "no rule of a fight knows this trait")) };
    }
}

/// <summary>The stars and the loyalty of a contracted creature.</summary>
sealed class BondGiver : Giver
{
    public BondGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "bond";

    public override Contributed From(ActorSubject who)
    {
        if (who.Saved is not { } saved) return Contributed.Nothing("an authored actor has no contract");
        var level = Math.Max(1, saved.Level);
        IEnumerable<Contribution> Of(string source, StarLoyaltyBonus.ChannelBonus? bonus) => bonus is not { } b
            ? Array.Empty<Contribution>()
            : new[]
            {
                Give(ContributionSourceIds.Grant(source), DerivedStatChannels.CombatPowerOmni, b.Power),
                Give(ContributionSourceIds.Grant(source), DerivedStatChannels.CombatDefenseOmni, b.Defense),
            };
        return Contributed.Of(
            Of($"star:{saved.Star}", StarLoyaltyBonus.Star(saved.Star, level)).Concat(Of($"loyalty:{saved.Loyalty}", StarLoyaltyBonus.Loyalty(saved.Loyalty, level))),
            "has no star and no loyalty bonus");
    }
}

/// <summary>The actor's own auras, and the auras allies share with their side.</summary>
sealed class AurasGiver : Giver
{
    public AurasGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "auras";

    public override Contributed From(ActorSubject who)
    {
        var own = who.Saved is { } saved ? Of(saved, _ => true) : Array.Empty<BoundDerivedAtom>();
        return Contributed.Of(Give(own.Concat(who.Allies.SelectMany(a => Of(a, AuraContentCatalog.ReachesAllies)))), "no aura reaches it");
    }

    static IEnumerable<BoundDerivedAtom> Of(SavedActor owner, Func<string, bool> reaches)
    {
        var auras = owner.Auras.Where(a => reaches(a.AuraId)).ToList();
        return auras.Count == 0
            ? Array.Empty<BoundDerivedAtom>()
            : AuraContributionReader.BoundAtomsFor(owner.Level, owner.Attributes, auras.Select(a => a.AuraId), AuraTuningHub.Tuning,
                auras.Where(a => a.Channels.Count > 0).ToDictionary(a => a.AuraId, a => a.Channels, StringComparer.Ordinal));
    }
}

/// <summary>The actions it may take. None means the basic attack alone.</summary>
sealed class ActionsGiver : Giver
{
    public ActionsGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "actions";

    public override Contributed From(ActorSubject who) =>
        Contributed.Of(who.ActionIds.Select(id => Give("action:" + id, new Gift.Action(id))), "only the basic attack");
}

/// <summary>The state of the fight it stands in: injuries, draughts, and what statuses and effects change.</summary>
sealed class BattleGiver : Giver
{
    public BattleGiver(ActorChannels channels) : base(channels) { }
    public override string Id => "battle";

    public override Contributed From(ActorSubject who) => Contributed.Of(
        Give(ExpeditionResolver.InjuryDerivedModifiers(who.Saved?.Id ?? who.SpeciesId, who.Moment.Injuries, who.OwnAtk))
            .Concat(Give(DraughtProjection.ToDerivedModifiers(who.Moment.Draughts)))
            .Concat(who.Moment.Live.Select(l => Give(l.Source, Read(l)))),
        "no fight changes it");

    Gift Read(LiveLine line)
    {
        if (!Array.Exists(StatChannels.All, c => c == line.Channel))
            return Channels.Line(line.Channel, line.Op switch
            {
                ModifierOp.Flat => DerivedModifierOp.Flat,
                ModifierOp.Increased => DerivedModifierOp.Increased,
                _ => DerivedModifierOp.Replace,
            }, line.Amount);
        return line.Op switch
        {
            ModifierOp.Flat => Primary(line.Channel, Op.Flat, line.Amount),
            ModifierOp.Increased => Primary(line.Channel, Op.Increased, line.Amount * 100),
            ModifierOp.More => Primary(line.Channel, Op.More, line.Amount * 100),
            _ => new Gift.Refused($"{line.Op} {line.Channel}", "nothing in a fight may overrule every other gift"),
        };
    }
}
