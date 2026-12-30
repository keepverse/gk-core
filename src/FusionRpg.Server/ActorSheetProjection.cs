using FusionRpg.Contracts;
using FusionRpg.Core.ActorSurface;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Effects.Atoms.Power;
using FusionRpg.Core.Items;
using FusionRpg.Core.PassiveTree.State;
using FusionRpg.Core.Power;
using FusionRpg.Core.Progression;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using FusionRpg.Data;

namespace FusionRpg.Server;

/// <summary>
/// Read projection for the unified unique character: assembles <see cref="ActorSheetDto"/> from the
/// one compose gate (<see cref="UniqueActorHubCompose.Build"/>) plus the existing shared pricing
/// helpers. It never folds channels itself: Derived/Primary come from the Hub snapshot/bag, Standing
/// uses the shared <c>ActorPowerCache</c> over membership-filtered contributions, and pools/live
/// state are read-only projections. Extracted from UniqueActorHubCompose (AE-2.3) to separate the
/// read model from the compose entry point.
/// </summary>
public static class ActorSheetProjection
{
    public static ActorSheetDto ProjectSheet(
        RpgStore store, UniqueActorDto actor, IActorLiveStateStore? liveState = null)
    {
        // One ServerPowerIndexProvider + one profile read for this whole projection (AC-2.3.2);
        // the compose entry receives the same instances rather than opening its own.
        var powerIndex = new Power.ServerPowerIndexProvider(store, PowerTuningHub.Tuning);
        var profile = store.GetCreatureProfile(actor.InstanceId);
        var (hub, ctx) = UniqueActorHubCompose.Build(store, actor, powerIndex, profile);
        var primaryFinal = hub.Stats.Resolve(ctx);
        var (snapshot, contributions) = hub.ResolveDerivedWithContributions(ctx);
        var projectionRules = CharacterAttributeRulesHub.Rules;
        var projectionAttributes = store.EnsureUniqueActorAttributes(actor.InstanceId, projectionRules)
            ?? CharacterAttributeSheetEngine.Create(actor.InstanceId, (int)Math.Max(1, actor.Level), projectionRules);
        var speciesName = profile != null
            && CreatureSpeciesCatalog.IsConfigured
            && CreatureSpeciesCatalog.IsKnown(profile.SpeciesId)
            ? CreatureSpeciesCatalog.Get(profile.SpeciesId).Name
            : null;
        // One declaring site for "nickname, else the species name" — commander-roster EP3.2's roster
        // reader calls the same helper, so a creature cannot be named two ways.
        var displayName = FusionRpg.Core.Creatures.CreatureDisplayName.For(profile?.Nickname, profile?.SpeciesId)
            ?? (string.IsNullOrWhiteSpace(actor.DisplayName) ? speciesName : actor.DisplayName!);
        if (string.IsNullOrWhiteSpace(displayName)) displayName = actor.InstanceId;
        var roleLabel = string.Equals(actor.Side, "zombie", StringComparison.OrdinalIgnoreCase) ? "Zombie" : "Plant";
        var xpToNext = CharacterXpTuningHub.Tuning.XpToNext((int)actor.Level);
        var standing = ProjectStanding(store, actor, powerIndex, contributions);
        var resourcePools = ProjectResourcePools(store, actor, snapshot, ctx, powerIndex, projectionAttributes);
        var (liveStatuses, shieldLayers, shieldSummary) = ProjectHotLive(liveState, actor.InstanceId);
        var traits = ProjectTraits(profile);
        var auras = ProjectAuras(store, actor.InstanceId);
        var attributes = ProjectAttributes(projectionAttributes, projectionRules, actor.Level);
        var hpPool = resourcePools.FirstOrDefault(p => p.ResourceId == "hp");
        var hpCurrent = (int)Math.Max(0, hpPool?.Current ?? projectionAttributes.HpCurrent);
        var hpMax = (int)Math.Max(1, hpPool?.Max ?? projectionAttributes.HpMax);
        var equipment = ProjectEquipment(store, actor, contributions);
        var actions = new ActorActionsSectionDto
        {
            ActionLoadout = ActorActionLoadout.EquippedActionIdsFor(actor.InstanceId, store),
            HeldActionIds = ActorActionLoadout.HeldActionIdsFor(actor.InstanceId, store),
        };
        var paths = ProjectPaths(store, actor, profile, speciesName);
        var roles = ProjectRoles(store, actor, roleLabel);
        var identity = new ActorIdentitySectionDto
        {
            InstanceId = actor.InstanceId,
            DisplayName = displayName,
            SpeciesId = profile?.SpeciesId,
            SpeciesName = speciesName,
            Rarity = profile?.Rarity,
            Rank = profile?.Rank,
            RankDisplayName = profile?.RankDisplayName,
            Variant = profile?.Variant,
            Origin = profile?.Origin,
            Star = profile?.Star ?? 0,
            Promoted = profile?.Promoted ?? false,
            ElementPrimary = profile?.ElementPrimary,
            ElementSecondary = profile?.ElementSecondary,
            Traits = traits,
        };

        IReadOnlyList<DerivedStatSurfaceEntry> surfaceEntries = Array.Empty<DerivedStatSurfaceEntry>();
        try { surfaceEntries = DerivedStatSurfaceCatalogHub.Catalog.Entries; }
        catch (InvalidOperationException) { /* catalog optional until host configures */ }

        var registry = hub.Composer.Registry;
        var derived = snapshot.Channels
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv =>
            {
                registry.TryResolveChannel(kv.Key, out var def);
                var compose = def?.Compose.ToString() ?? "";
                var display = kv.Key;
                var reading = "";
                string? surfaceUnit = null;
                var surface = FindSurface(surfaceEntries, kv.Key);
                if (surface is not null)
                {
                    display = surface.DisplayName.Resolve("en");
                    reading = surface.Reading.Resolve("en");
                    surfaceUnit = surface.UnitClass.ToString();
                    if (string.IsNullOrEmpty(compose))
                        compose = surface.Compose.ToString();
                }

                var contribRows = contributions.ContributionsFor(kv.Key).ToList();
                var contribPairs = contribRows
                    .Select(c => (c.SourceId, c.Value))
                    .ToList();

                return new ActorSheetChannelDto
                {
                    ChannelId = kv.Key,
                    DisplayName = display,
                    Reading = reading,
                    ComposeKind = compose,
                    // D6: Value stays double (exempt); shield long elsewhere.
                    Value = kv.Value,
                    UnitClass = DerivedSheetChannelMeta.ResolveUnitClass(def, surfaceUnit),
                    DefaultValue = def?.DefaultValue ?? 0,
                    Cap = def?.Cap,
                    RenderState = DerivedSheetChannelMeta.ResolveRenderState(
                        kv.Key, def, kv.Value, contribPairs),
                    Contributions = contribRows
                        .Select(c => new ActorContributionDto
                        {
                            SourceId = c.SourceId,
                            Label = ContributionSourceIds.FictionLabel(c.SourceId),
                            Op = c.Op.ToString(),
                            Value = c.Value
                        })
                        .ToList()
                };
            })
            .ToList();

        var primary = primaryFinal.Contributions
            .Select(m =>
            {
                var sid = ContributionSourceIds.Primary(m.SourceKind, m.SourceId);
                return new ActorContributionDto
                {
                    SourceId = sid,
                    Label = ContributionSourceIds.FictionLabel(sid),
                    Op = m.Op.ToString(),
                    Value = m.Value
                };
            })
            .ToList();

        return new ActorSheetDto
        {
            InstanceId = actor.InstanceId,
            PlayerId = actor.PlayerId,
            Side = actor.Side,
            TypeId = actor.TypeId,
            DisplayName = displayName,
            SpeciesId = profile?.SpeciesId,
            SpeciesName = speciesName,
            Phase = actor.Phase,
            RoleLabel = roleLabel,
            Level = actor.Level,
            Xp = actor.Xp,
            XpToNext = xpToNext,
            ElementTyping = profile == null ? null : new ActorElementTypingDto
            {
                Primary = profile.ElementPrimary,
                Secondary = profile.ElementSecondary
            },
            Standing = standing,
            Derived = derived,
            Primary = primary,
            LiveStatuses = liveStatuses,
            ResourcePools = resourcePools,
            ShieldSummary = shieldSummary,
            ShieldLayers = shieldLayers,
            Traits = traits,
            Auras = auras,
            Rarity = profile?.Rarity,
            Rank = profile?.Rank,
            RankDisplayName = profile?.RankDisplayName,
            Variant = profile?.Variant,
            Origin = profile?.Origin,
            Star = profile?.Star ?? 0,
            Promoted = profile?.Promoted ?? false,
            HpCurrent = hpCurrent,
            HpMax = hpMax,
            UnspentAttributePoints = attributes.UnspentPoints,
            Revision = projectionAttributes.Revision,
            Identity = identity,
            Progression = new ActorProgressionSectionDto
            {
                Level = actor.Level,
                Xp = actor.Xp,
                XpToNext = xpToNext,
                HpCurrent = hpCurrent,
                HpMax = hpMax,
                UnspentAttributePoints = attributes.UnspentPoints,
            },
            Attributes = attributes,
            Equipment = equipment,
            Actions = actions,
            Paths = paths,
            Roles = roles,
        };
    }

    static ActorAttributesSectionDto ProjectAttributes(
        CharacterAttributeState state, CharacterAttributeRules rules, long level)
    {
        var lvl = (int)Math.Max(1, level);
        return new ActorAttributesSectionDto
        {
            BaseScore = rules.BaseScore,
            CreationPoints = rules.CreationPoints,
            PointsPerLevel = rules.PointsPerLevel,
            TotalPoints = rules.CreationPoints + rules.PointsPerLevel * Math.Max(0, lvl - 1),
            UnspentPoints = state.UnspentPoints,
            Scores = CharacterAttributeIds.All.ToDictionary(
                id => id, id => state.Score(id), StringComparer.Ordinal),
        };
    }

    static ActorEquipmentSectionDto ProjectEquipment(
        RpgStore store, UniqueActorDto actor, DerivedContributionBag contributions)
    {
        var assignments = store.ListAssignments(actor.InstanceId);
        var slots = assignments.Select(a => new ActorEquipmentSlotDto
        {
            Slot = ItemRoles.Id(a.Role),
            RefKind = a.RefKind,
            RefId = a.RefId,
            ItemInstanceId = string.Equals(a.RefKind, EquipRefKinds.Rolled, StringComparison.Ordinal)
                ? a.RefId
                : null,
            ContainerId = ResolveEquipContainerId(store, a.RefKind, a.RefId),
        }).ToList();

        var mods = new List<ActorEquipmentModDto>();
        foreach (var channel in contributions.Channels.OrderBy(c => c, StringComparer.Ordinal))
        {
            foreach (var c in contributions.ContributionsFor(channel))
            {
                if (!(c.SourceId.StartsWith("equip:", StringComparison.Ordinal)
                    || c.SourceId.StartsWith("insert:", StringComparison.Ordinal)
                    || c.SourceId.StartsWith("combo:", StringComparison.Ordinal))) continue;
                mods.Add(new ActorEquipmentModDto
                {
                    ChannelId = channel,
                    SourceId = c.SourceId,
                    Label = ContributionSourceIds.FictionLabel(c.SourceId),
                    Op = c.Op.ToString(),
                    Value = c.Value,
                });
            }
        }

        return new ActorEquipmentSectionDto
        {
            Slots = slots,
            ModsJson = store.GetUniqueEquipment(actor.InstanceId)?.ModsJson ?? "{}",
            Mods = mods,
            Loadout = slots.Select(s => s.Slot).ToList(),
        };
    }

    static string? ResolveEquipContainerId(RpgStore store, string refKind, string refId)
    {
        if (string.IsNullOrWhiteSpace(refId)) return null;
        if (string.Equals(refKind, EquipRefKinds.Rolled, StringComparison.Ordinal))
            return store.GetInstance(refId)?.ContainerId;
        return store.GetContainer(refId) is not null ? refId : store.GetInstance(refId)?.ContainerId;
    }

    static ActorPathsSectionDto ProjectPaths(
        RpgStore store, UniqueActorDto actor, CreatureProfileDto? profile, string? speciesName)
    {
        var records = store.ListTreeCatalogTrees()
            .GroupBy(t => t.TreeId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var classified = store.LoadAndClassifyTreeState(
            AllocationScope.Commander, AptitudeEndpoints.ScopeKey(actor.PlayerId));
        var live = TreeStateReconciler.LiveOnly(classified);
        var selfSpent = TreeNodeSet.SelfSpent(live);
        var trees = selfSpent
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv =>
            {
                records.TryGetValue(kv.Key, out var record);
                return new ActorPathTreeDto
                {
                    TreeId = kv.Key,
                    Name = record?.Name,
                    Category = record?.Category.ToString() ?? "",
                    OwnedNodeCount = (int)kv.Value.NodeCount,
                    SoulLevels = kv.Value.SoulLevels,
                };
            })
            .ToList();
        return new ActorPathsSectionDto
        {
            SpeciesId = profile?.SpeciesId,
            SpeciesName = speciesName,
            Rank = profile?.Rank,
            RankDisplayName = profile?.RankDisplayName,
            Trees = trees,
        };
    }

    static ActorRolesSectionDto ProjectRoles(RpgStore store, UniqueActorDto actor, string roleLabel)
    {
        var empire = store.RoleEmpireOf(actor.InstanceId);
        var labels = new List<string>();
        if (empire is not null) labels.Add("commander");
        // Durable context facts only: lawn (ActiveBound/Deploying) and Studio session binding.
        if (string.Equals(actor.Phase, UniqueActorPhases.ActiveBound, StringComparison.Ordinal)
            || string.Equals(actor.Phase, UniqueActorPhases.Deploying, StringComparison.Ordinal))
            labels.Add("lawn");
        if (store.ListStudioSessionIdsForActor(actor.InstanceId).Count > 0) labels.Add("studio");
        return new ActorRolesSectionDto
        {
            RoleLabel = roleLabel,
            IsCommander = empire is not null,
            CommanderEmpireId = empire?.Empire.Value,
            ContextLabels = labels,
        };
    }

    /// <summary>Q2 / AE-2.8: actor aura rows from authored data + durable active state + the actor's
    /// 5-slot loadout, with authored upkeep and the owning toggle gate id.</summary>
    static IReadOnlyList<ActorAuraRowDto> ProjectAuras(RpgStore store, string instanceId)
    {
        if (!AuraContentCatalog.IsConfigured) return Array.Empty<ActorAuraRowDto>();
        var active = (store.GetUniqueActorAuraState(instanceId)?.ActiveAuraIds
            ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
        var equipped = (store.GetLoadout(new OwnerScope(OwnerKind.Entity, instanceId))
            ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
        var gateId = $"POST /api/actors/{instanceId}/auras/enable|disable";
        return AuraContentCatalog.All.Select(row =>
        {
            var isEquipped = equipped.Contains(row.AuraId);
            var isActive = active.Contains(row.AuraId);
            var state = isActive ? "active" : isEquipped ? "equipped-inactive" : "locked";
            return new ActorAuraRowDto
            {
                AuraId = row.AuraId,
                AptitudeId = row.AptitudeId,
                DisplayName = row.DisplayName,
                Icon = row.Icon,
                Reading = row.Reading,
                AttributeId = row.AttributeId,
                Slot = row.Slot,
                MaxActive = row.MaxActive,
                ExclusiveGroup = row.ExclusiveGroup,
                ScopeWhere = row.Scope.Where,
                ScopeRelation = row.Scope.Relation,
                GrantChannels = row.GrantChannels,
                ContestChannels = row.ContestChannels,
                IsReversed = row.IsReversed,
                Upkeep = row.Upkeep.Select(u => new ActorAuraUpkeepDto
                {
                    ResourceId = u.ResourceId,
                    AmountMin = u.AmountMin,
                    AmountMax = u.AmountMax,
                    When = u.When,
                }).ToList(),
                PerScoreMilli = row.Scaling.PerScoreMilli,
                Equipped = isEquipped,
                Active = isActive,
                State = state,
                OwningGateId = gateId,
            };
        }).ToList();
    }

    /// <summary>Q4 / AE-2.2: read-time trait rows come from the profile's own TraitIds and the same
    /// TraitAtomSource battle reads, so display/text/contributions cannot drift from Derived/Standing.</summary>
    static IReadOnlyList<ActorTraitDto> ProjectTraits(CreatureProfileDto? profile)
    {
        if (profile?.TraitIds is not { Count: > 0 } traitIds) return Array.Empty<ActorTraitDto>();
        var source = TraitAtomSource.Shipped();
        var rows = new List<ActorTraitDto>();
        foreach (var traitId in traitIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal))
        {
            if (!CreatureTraitCatalog.IsKnown(traitId)) continue;
            var def = CreatureTraitCatalog.Get(traitId);
            var sourceId = ContributionSourceIds.Trait(traitId);
            var contributions = source.ModsFor(traitId)
                .Select(mod => new ActorContributionDto
                {
                    SourceId = sourceId,
                    Label = ContributionSourceIds.FictionLabel(sourceId),
                    Op = DerivedModifierOp.Flat.ToString(),
                    Value = mod.Amount,
                })
                .ToList();
            rows.Add(new ActorTraitDto
            {
                TraitId = traitId,
                DisplayName = def.Name,
                Reading = def.Blurb,
                Contributions = contributions,
            });
        }
        return rows;
    }

    /// <summary>
    /// Hot bag → liveStatuses + shieldLayers + shieldSummary (S1/S2). No bag entry = cold honesty.
    /// Summary elementId = front drain-order layer; stacks = layer count; null when no layers.
    /// </summary>
    static (
        IReadOnlyList<ActorStatusGlyphDto> LiveStatuses,
        IReadOnlyList<ActorShieldLayerDto> ShieldLayers,
        ActorShieldSummaryDto? ShieldSummary)
        ProjectHotLive(IActorLiveStateStore? liveState, string instanceId)
    {
        var bag = liveState?.Get(instanceId);
        if (bag is null)
        {
            return (
                Array.Empty<ActorStatusGlyphDto>(),
                Array.Empty<ActorShieldLayerDto>(),
                null);
        }

        var statuses = bag.LiveStatuses ?? Array.Empty<ActorStatusGlyphDto>();
        var layers = bag.ShieldLayers ?? Array.Empty<ActorShieldLayerDto>();
        if (layers.Count == 0)
            return (statuses, Array.Empty<ActorShieldLayerDto>(), null);

        long sumCurrent = 0, sumMax = 0;
        for (var i = 0; i < layers.Count; i++)
        {
            sumCurrent += layers[i].Current;
            sumMax += layers[i].Max;
        }

        // Q3 / S2: omit glance when empty layers or totals ≤ 0.
        if (sumCurrent <= 0)
            return (statuses, layers, null);

        var front = layers[0];
        return (
            statuses,
            layers,
            new ActorShieldSummaryDto
            {
                ElementId = front.ElementId,
                Current = sumCurrent,
                Max = sumMax,
                Stacks = layers.Count
            });
    }

    /// <summary>
    /// standing-compose (T9) — Standing = <see cref="PowerVector"/> from every Hub combat writer
    /// <see cref="CombatPowerMembership"/> includes, not equip+tree atoms alone (the former
    /// HF-standing gap: aptitude, star/loyalty, and any future non-atom Hub writer were completely
    /// unpriced). No second composer, no private aptitude re-fold: <paramref name="contributions"/>
    /// is the SAME <see cref="DerivedContributionBag"/> <see cref="ProjectSheet"/> already resolved
    /// off the SAME Hub this method's caller built — this reads it, never recomputes it.
    ///
    /// <para><b>Residual, not a naive Hub-snapshot price.</b> Pricing every included channel's Hub
    /// TOTAL would double-count equip/tree (already priced below as real <c>AtomRow</c>s / synthetics)
    /// and would still exclude nothing extra, so instead: keep equip/tree exactly as they were, and
    /// for every membership-included channel, synthesize ONE atom per contribution whose SourceId is
    /// NOT already carried by an equip (<c>equip:</c>) or tree (<c>tree.</c>) atom — this is exactly
    /// "the Hub total minus what equip/tree already contributed," computed per-contribution rather
    /// than as a subtraction, so it can never go negative or hide a sign error. `progression.*` (Θ)
    /// and resource pools are excluded by <see cref="CombatPowerMembership.Includes"/> itself before
    /// any SourceId is even inspected — Θ genuinely cannot reach Standing through this path.</para>
    /// </summary>
    static ActorStandingDto ProjectStanding(
        RpgStore store, UniqueActorDto actor, IPowerIndexProvider powerIndex,
        DerivedContributionBag contributions)
    {
        var bound = new List<BoundDerivedAtom>();
        bound.AddRange(EquippedBoundAtoms.DerivedFromStore(store, actor.InstanceId));
        bound.AddRange(TreeBoundAtoms.ForPlayer(store, powerIndex, actor.PlayerId));

        // P1 CP2/CP2B: skip every contribution whose source is ALREADY carried as a real bound atom
        // above (equip/insert/combo/species-magnitude/aura/tree). The old two-prefix skip let the
        // new species-magnitude and aura labels re-add the same contribution as a residual synthetic,
        // double-pricing Standing; collecting carried sources is general and cannot drift again.
        var carriedSources = new HashSet<string>(bound.Select(b => b.SourceId), StringComparer.Ordinal);
        foreach (var channel in contributions.Channels)
        {
            if (!CombatPowerMembership.Includes(channel)) continue;
            foreach (var c in contributions.ContributionsFor(channel))
            {
                if (carriedSources.Contains(c.SourceId)) continue;
                bound.Add(new BoundDerivedAtom(channel, c.Op, c.Value, c.SourceId));
            }
        }

        // Equip/tree atoms are NOT pre-filtered above -- an equipped item or tree node can target a
        // non-combat channel (e.g. resource.max.hp), and Standing must not price that, so every atom
        // (equip, tree, and the residual synthetics alike) goes through the same membership filter
        // here, once, per the spec's own locked algorithm.
        var atoms = CombatPowerMembership.Filter(bound, b => b.Channel)
            .Select(SyntheticStatDerived)
            .ToList();

        var vector = ActorPowerCache.Compose(atoms);
        return new ActorStandingDto
        {
            Offense = vector.Offense,
            Survivability = vector.Survivability,
            Control = vector.Control,
            Utility = vector.Utility,
            Economy = vector.Economy
        };
    }

    /// <summary>
    /// Cold UniqueActor pools: Max from Hub (<see cref="ResourceBaselineSubsystem"/> + gear/tree).
    /// Current from persisted subset or at-rest full. LiveStatuses/shield stay Hot-only.
    /// BattleRuleset floor is a last-resort guard only if Hub max is still 0 (should not happen
    /// when seedResourceBaseline is registered).
    /// </summary>
    static IReadOnlyList<ActorResourcePoolDto> ProjectResourcePools(
        RpgStore store,
        UniqueActorDto actor,
        ActorDerivedSnapshot snapshot,
        StatContext ctx,
        IPowerIndexProvider powerIndex,
        CharacterAttributeState attributeState)
    {
        var level = (int)Math.Max(1, actor.Level);
        var theta = Math.Max(1, powerIndex.ActorIndex(ctx));
        var baseHp = BattleRuleset.BaseHp(level);
        var persisted = store.GetUniqueActorPersistedPools(actor.InstanceId);
        var pools = new List<ActorResourcePoolDto>(DerivedStatChannels.ResourceIds.Count);

        foreach (var id in DerivedStatChannels.ResourceIds)
        {
            var max = ResourceChannelReader.Max(snapshot, id);
            if (max <= 0)
                max = BattleRuleset.BaseResourceMax(theta, id, baseHp); // overflow guard — Hub seed is SSOT
            long current;
            if (id == "hp")
                current = Math.Clamp(attributeState.HpCurrent, 0, Math.Max(0, max));
            else if (persisted.TryGetValue(id, out var stored))
                current = Math.Clamp(stored, 0, Math.Max(0, max));
            else
                current = max; // at-rest refill for ids not in the cross-delve persist subset
            pools.Add(new ActorResourcePoolDto
            {
                ResourceId = id,
                Current = current,
                Max = max
            });
        }

        return pools;
    }

    static AtomRow SyntheticStatDerived(BoundDerivedAtom bound) =>
        new()
        {
            AtomId = $"sheet.standing.{bound.SourceId}",
            KindId = "stat.derived",
            FamilyId = "sheet.standing",
            Variant = bound.Channel.Replace('.', '-'),
            Tier = 1,
            Name = bound.SourceId,
            ParamsJson =
                $"{{\"channel\":\"{bound.Channel}\",\"op\":\"flat\",\"amount\":{bound.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}",
            Enabled = true
        };

    static DerivedStatSurfaceEntry? FindSurface(IReadOnlyList<DerivedStatSurfaceEntry> entries, string channelId)
    {
        DerivedStatSurfaceEntry? best = null;
        var bestLen = -1;
        foreach (var e in entries)
        {
            var matches = string.Equals(channelId, e.Family, StringComparison.Ordinal)
                || channelId.StartsWith(e.Family + ".", StringComparison.Ordinal);
            if (matches && e.Family.Length > bestLen)
            {
                best = e;
                bestLen = e.Family.Length;
            }
        }
        return best;
    }
}
