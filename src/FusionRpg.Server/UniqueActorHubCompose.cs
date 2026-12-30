using FusionRpg.Contracts;
using FusionRpg.Core.ActorSurface;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Effects.Atoms.Power;
using FusionRpg.Core.Power;
using FusionRpg.Core.Progression;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using FusionRpg.Data;

namespace FusionRpg.Server;

/// <summary>
/// Sole Server Hot compose entry for UniqueActor sheet/derived — ActorHub only, FULL durable fan-in
/// (progression + aptitude + equip atoms + passive tree). Status (<c>l2b.derived</c>) stays
/// Injector-only (Hot session). "BattleStatComposer stays locked-separate" (ADR 2026-09-07) is
/// HISTORICAL — that ADR exception was overturned 2026-09-12 as a SOLID/DRY defect
/// (`decisions.md` "ActorHub sole Hot compose gate"), and battle-hub-fuse (T6, 2026-09-13) deleted
/// `BattleStatComposer` entirely: `BattleHubCompose` composes through this SAME `ActorHub`/
/// `DerivedComposer` every other surface uses. Battle is fused, not merely "no longer locked-separate."
/// Injector tree hydrate (T13, 2026-09-13): CLOSED via HTTP fan-in, not a local
/// PassiveTreeTuningHub configure — see <see cref="TreeBoundAtoms"/>'s own doc comment.
/// </summary>
public static class UniqueActorHubCompose
{
    public static (ActorHub Hub, StatContext Ctx) Build(RpgStore store, UniqueActorDto actor) =>
        Build(store, actor, sharedPowerIndex: null, sharedProfile: null);

    /// <summary>Single-provider/single-profile overload used by <see cref="ActorSheetProjection"/> so a
    /// projection opens the power index and reads the creature profile once, not once per helper.</summary>
    internal static (ActorHub Hub, StatContext Ctx) Build(
        RpgStore store, UniqueActorDto actor,
        Power.ServerPowerIndexProvider? sharedPowerIndex,
        FusionRpg.Contracts.CreatureProfileDto? sharedProfile)
    {
        var level = (int)Math.Max(1, actor.Level);
        // Q1 (2026-12-30): the unified character's numbers are the twelve absolute attributes, not
        // aptitude share/Θ. Read-or-seed its canonical row, then drive baseline + the absolute Hub
        // subsystem from it.
        var rules = CharacterAttributeRulesHub.Rules;
        var attributeState = store.EnsureUniqueActorAttributes(actor.InstanceId, rules)
            ?? CharacterAttributeSheetEngine.Create(actor.InstanceId, level, rules);
        var maxHp = Math.Max(1, rules.MaxHp(attributeState.Score("Vigor")));
        var baseline = new EntityBaseline
        {
            Hp = Math.Max(1, attributeState.HpCurrent),
            MaxHp = maxHp,
            Atk = attributeState.Score("Might")
        };

        var factory = new StatContextFactory();
        var ctx = string.Equals(actor.Side, "zombie", StringComparison.OrdinalIgnoreCase)
            ? factory.ForZombie(actor.InstanceId, baseline, actor.TypeId, playerId: actor.PlayerId)
            : factory.ForPlant(actor.InstanceId, baseline, actor.TypeId, playerId: actor.PlayerId);

        var powerIndex = sharedPowerIndex
            ?? new Power.ServerPowerIndexProvider(store, PowerTuningHub.Tuning);
        var profile = sharedProfile ?? store.GetCreatureProfile(actor.InstanceId);

        var specimenId = actor.InstanceId;
        IReadOnlyList<BoundDerivedAtom> BoundAtoms(StatContext _)
        {
            var list = new List<BoundDerivedAtom>();
            list.AddRange(EquippedBoundAtoms.DerivedFromStore(store, specimenId));
            list.AddRange(TreeBoundAtoms.ForPlayer(store, powerIndex, actor.PlayerId));
            return list;
        }

        // species-progression `species-layer-delivery` step 6.2 (SP6.8) — the interim join above
        // (SP0.5 / SP3.6: a hand-rolled BoundAtoms fold that could not even carry a LadderMicro row,
        // only ever LayerValue.Fixed) is REMOVED. The sheet now registers the SAME
        // `rpg.species-layer` subsystem every other compose path uses, through
        // ActorHubBootstrap.CreateDefault's own opt-in seam — 1a + 1b of the specimen's OWNER empire
        // (never its side, never 2b), the SAME RpgStore.SpeciesLayersForSpecimen call SP6.7's
        // world-turn/web-squad wiring uses. Ledger-only, no preview fallback: a non-fuser's species
        // has no 1b row, and SpeciesLayersForSpecimen's own contract still emits 1a alone in that
        // case (unlike the previous interim join, gated on the ledger roll's own presence, which
        // composed NOTHING for a non-fuser — 1a's own presence was never conditioned on having
        // fused, so this is a widening, not a narrowing, and is exactly what module 6's own "1a
        // always accompanies a levelled species" rule expects).
        var speciesId = profile?.SpeciesId;
        IReadOnlyList<Core.Creatures.Layers.ProjectedLayerRow>? SpeciesLayers(StatContext _)
        {
            if (string.IsNullOrWhiteSpace(speciesId)) return Array.Empty<Core.Creatures.Layers.ProjectedLayerRow>();
            var ownerEmpire = store.SpecimenOwnerEmpire(specimenId)?.Empire ?? store.HumanEmpireOf(actor.PlayerId);
            return store.SpeciesLayersForSpecimen(
                new FusionRpg.Core.Saves.EmpireRef(new FusionRpg.Core.Saves.SaveId(actor.PlayerId), ownerEmpire),
                speciesId);
        }

        // channelmods-hub: star/loyalty reach the sheet through the SAME producer battle uses
        // (StarLoyaltyBonus), so the two cannot drift. Read once — a specimen's star and its
        // contract loyalty are durable per-actor values, and Build runs per sheet/derived read.
        var loyalty = store.GetContract(specimenId)?.Loyalty ?? 0;
        StarLoyaltyContribution StarLoyalty(StatContext _) =>
            new(profile?.Star ?? 0, loyalty, level);

        // The unified actor path is absolute-attribute only: register no AptitudeSubsystem (no
        // share/Θ read), keep ResourceBaseline for the pools but let AbsoluteAttributesSubsystem own
        // the hp pool from the owner's HP rule (20 + 2×Vigor).
        var hub = ActorHubBootstrap.CreateDefault(
            powerIndex: powerIndex,
            aptitudeTuning: null,
            aptitudeAllocation: null,
            boundDerivedAtoms: BoundAtoms,
            seedResourceBaseline: true,
            resourceBaselineIncludesHp: false,
            starLoyalty: StarLoyalty,
            speciesLayers: SpeciesLayers);
        hub.Register(new AbsoluteAttributesSubsystem(_ => attributeState, _ => level, rules));
        // Q4 (owner decision 2026-12-30): traits are read-time Hub contributors from the profile's
        // TraitIds, never deploy-gated. Deploy's creature-trait bindings are not read by
        // EquippedBoundAtoms anymore (single trait source, no double count); battle's
        // BattleTraitSubsystem uses the same source ids trait:{id}.
        hub.Register(new BattleTraitSubsystem(
            TraitAtomSource.Shipped(),
            _ => (IReadOnlyList<string>?)profile?.TraitIds ?? Array.Empty<string>()));

        return (hub, ctx);
    }
}
