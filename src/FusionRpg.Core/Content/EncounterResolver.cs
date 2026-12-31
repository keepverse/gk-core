using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Deterministic encounter resolution (blueprint `encounter-resolver.ts`):
/// fills missing facts from profile/zone/biome content and a server-derived
/// seed; enemy groups follow the weighted decision tree over the zone pool.
/// </summary>
public static class EncounterResolver
{
    static JsonObject RefNode(ContentRef r)
    {
        var node = new JsonObject { ["kind"] = r.Kind, ["id"] = r.Id, ["version"] = r.Version };
        if (r.Digest is not null) node["digest"] = r.Digest;
        return node;
    }

    static JsonObject ParticipantNode(EncounterParticipantRef p)
    {
        var node = new JsonObject
        {
            ["participantId"] = p.ParticipantId,
            ["side"] = p.Side,
            ["sourceKind"] = p.SourceKind,
            ["sourceId"] = p.SourceId,
        };
        if (p.ContentRef is not null) node["contentRef"] = RefNode(p.ContentRef);
        if (p.Count is not null) node["count"] = p.Count.Value;
        return node;
    }

    static JsonObject AutoFilledNode(AutoFilledField entry)
    {
        var node = new JsonObject
        {
            ["path"] = entry.Path,
            ["strategy"] = entry.Strategy switch
            {
                AutoFillStrategy.ContentDefault => "content-default",
                AutoFillStrategy.RulesDefault => "rules-default",
                AutoFillStrategy.PartyScaling => "party-scaling",
                AutoFillStrategy.SeededChoice => "seeded-choice",
                _ => "policy-fallback",
            },
        };
        if (entry.SourceRef is not null) node["sourceRef"] = RefNode(entry.SourceRef);
        if (entry.Digest is not null) node["digest"] = entry.Digest;
        return node;
    }

    public static ReadResult<ForgeResolvedEncounterSpec> ResolveEncounterContent(
        ContentStore store, ForgeEncounterResolutionRequest request)
    {
        var parsed = EncounterRequestParser.ParseEncounterRequest(request);
        if (!parsed.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(parsed.Refusal!);
        var req = parsed.Value!;

        var pinned = ContentStore.ResolvePinnedSnapshot(store, req.ContentPackPins);
        if (!pinned.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(pinned.Refusal!);
        var (snapshot, pin) = pinned.Value!;
        var lookup = new SnapshotLookup(snapshot);
        var autoFilled = new List<AutoFilledField>();

        var seedRef = !string.IsNullOrWhiteSpace(req.SeedRef)
            ? req.SeedRef!
            : ForgeRandom.DeriveSeedRef(new string?[] { req.FsmCampaignId, req.RequestId });
        if (string.IsNullOrWhiteSpace(req.SeedRef))
            autoFilled.Add(new AutoFilledField("seedRef", AutoFillStrategy.SeededChoice));
        var rng = new HashDeterministicRandom(seedRef);

        if (req.HadMapObservation && req.Observation?.MapRef is null)
            autoFilled.Add(new AutoFilledField("mapObservation.mapRef", AutoFillStrategy.PolicyFallback));
        if (!req.HadMapObservation)
            autoFilled.Add(new AutoFilledField("mapObservation", AutoFillStrategy.PolicyFallback));

        var profile = EncounterZoneSelector.FindProfileForMap(lookup, req.Observation?.MapRef);
        if (!profile.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(profile.Refusal!);
        var (profileDoc, fallbackUsed) = profile.Value!;
        var profileValid = lookup.Validate(profileDoc, $"Map profile {profileDoc.Id}");
        if (!profileValid.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(profileValid.Refusal!);
        if (fallbackUsed)
        {
            autoFilled.Add(new AutoFilledField(
                "mapProfileRef", AutoFillStrategy.PolicyFallback,
                ContentModel.SnapshotRef(snapshot, profileDoc), profileDoc.Digest));
        }

        var zoneSel = EncounterZoneSelector.SelectZone(lookup, profileDoc, req, rng, autoFilled);
        if (!zoneSel.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(zoneSel.Refusal!);
        var zoneDoc = zoneSel.Value!;
        var zoneValid = lookup.Validate(zoneDoc, $"Encounter zone {zoneDoc.Id}");
        if (!zoneValid.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(zoneValid.Refusal!);
        var zoneData = SnapshotLookup.DocData(zoneDoc);

        var biomeResolved = lookup.Local(zoneData["biomeRef"], new[] { "biome" }, $"zone {zoneDoc.Id} biomeRef");
        if (!biomeResolved.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(biomeResolved.Refusal!);
        var biomeDoc = biomeResolved.Value!.Doc;
        var biomeValid = lookup.Validate(biomeDoc, $"Biome {biomeDoc.Id}");
        if (!biomeValid.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(biomeValid.Refusal!);
        var biomeData = SnapshotLookup.DocData(biomeDoc);

        var zoneRef = ContentModel.SnapshotRef(snapshot, zoneDoc);
        var biomeRef = ContentModel.SnapshotRef(snapshot, biomeDoc);

        DangerTier dangerTier;
        if (req.DangerTierHint is not null)
        {
            dangerTier = req.DangerTierHint.Value;
        }
        else if (ContentGuards.IsDangerTier(ContentGuards.Str(zoneData, "dangerTier"))
            && DangerTiers.TryParse(ContentGuards.Str(zoneData, "dangerTier"), out var zoneTier))
        {
            dangerTier = zoneTier;
            autoFilled.Add(new AutoFilledField(
                "dangerTier", AutoFillStrategy.ContentDefault, zoneRef, zoneDoc.Digest));
        }
        else if (ContentGuards.IsDangerTier(ContentGuards.Str(biomeData, "defaultDangerTier"))
            && DangerTiers.TryParse(ContentGuards.Str(biomeData, "defaultDangerTier"), out var biomeTier))
        {
            dangerTier = biomeTier;
            autoFilled.Add(new AutoFilledField(
                "dangerTier", AutoFillStrategy.ContentDefault, biomeRef, biomeDoc.Digest));
        }
        else
        {
            dangerTier = ContentVocab.DefaultDangerTier;
            autoFilled.Add(new AutoFilledField("dangerTier", AutoFillStrategy.PolicyFallback));
        }

        var zoneRange = EncounterRequestParser.ParseLevelRange(zoneData["levelRange"]);
        var levelRange = zoneRange ?? EncounterRequestParser.ParseLevelRange(biomeData["defaultLevelRange"]);
        LevelRange effectiveLevelRange;
        if (levelRange is not null)
        {
            effectiveLevelRange = levelRange;
            autoFilled.Add(new AutoFilledField(
                "levelRange",
                zoneRange is not null ? AutoFillStrategy.ContentDefault : AutoFillStrategy.PolicyFallback,
                zoneRange is not null ? zoneRef : biomeRef,
                zoneRange is not null ? zoneDoc.Digest : biomeDoc.Digest));
        }
        else
        {
            effectiveLevelRange = new LevelRange(1, 5);
            autoFilled.Add(new AutoFilledField("levelRange", AutoFillStrategy.RulesDefault));
        }

        var partySize = req.ActiveCharacterIds.Count;
        int partyLevel;
        if (req.PartyLevel is null)
        {
            partyLevel = 1;
            autoFilled.Add(new AutoFilledField("partyLevel", AutoFillStrategy.RulesDefault));
        }
        else
        {
            partyLevel = req.PartyLevel.Value;
        }
        var effectiveLevel = Math.Max(effectiveLevelRange.Min, Math.Min(effectiveLevelRange.Max, partyLevel));
        var threatBudget = EncounterGroup.ComputeThreatBudget(dangerTier, partySize, partyLevel);
        autoFilled.Add(new AutoFilledField("threatBudget", AutoFillStrategy.PartyScaling));

        var pool = EncounterGroup.ResolveMonsterPool(lookup, zoneDoc, zoneData);
        if (!pool.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(pool.Refusal!);
        var groupsResult = EncounterGroup.ChooseEnemyGroups(
            pool.Value!, threatBudget, effectiveLevel, partySize,
            DangerTiers.Rank(dangerTier), effectiveLevelRange, rng);
        if (!groupsResult.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(groupsResult.Refusal!);
        var (groups, spent) = groupsResult.Value!;

        var participants = new List<EncounterParticipantRef>();
        foreach (var characterId in req.ActiveCharacterIds)
        {
            participants.Add(new EncounterParticipantRef(
                $"party:{req.PartyId}:{characterId}", "party", "character", characterId,
                ContentRef: null, Count: 1));
        }
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            participants.Add(new EncounterParticipantRef(
                $"enemy:{i}:{group.Pool.Doc.Id}", "enemy", group.Pool.SourceKind, group.Pool.Doc.Id,
                group.Pool.Ref, group.Count));
        }

        var defSel = EncounterDefinitionSelector.SelectDefinition(lookup, snapshot, zoneDoc, biomeDoc, req, autoFilled);
        if (!defSel.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(defSel.Refusal!);
        var definitionDoc = defSel.Value!;
        var definitionData = SnapshotLookup.DocData(definitionDoc);
        var definitionRef = ContentModel.SnapshotRef(snapshot, definitionDoc);
        var requestedVcmi = req.EngineHint == "vcmi" || ContentGuards.Str(definitionData, "engine") == "vcmi";
        var engine = requestedVcmi ? "vcmi" : "rpg";

        var battlefieldResolved = EncounterDefinitionSelector.ResolveDefinitionRef(
            lookup, snapshot, "battlefieldTemplate",
            definitionData["battlefieldTemplateRef"], zoneData["battlefieldTemplateRef"], biomeData["battlefieldTemplateRef"],
            "battlefieldRef", autoFilled, "battlefieldTemplate:generic_field");
        if (!battlefieldResolved.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(battlefieldResolved.Refusal!);

        var policyResolved = EncounterDefinitionSelector.ResolveDefinitionRef(
            lookup, snapshot, "resultPolicy",
            definitionData["resultPolicyRef"], zoneData["resultPolicyRef"], null,
            "resultPolicyRef", autoFilled,
            EncounterDefinitionSelector.FindDefaultPolicyId(lookup, "victory"));
        if (!policyResolved.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(policyResolved.Refusal!);

        var lootResolved = EncounterDefinitionSelector.ResolveLootRefs(
            lookup, snapshot, definitionData["lootTableRefs"], zoneData["lootTableRefs"],
            autoFilled, "lootTable:common_cache");
        if (!lootResolved.Ok) return ReadResult<ForgeResolvedEncounterSpec>.Refused(lootResolved.Refusal!);

        var intent = req.Intent
            ?? (ContentVocab.IsEncounterIntent(ContentGuards.Str(definitionData, "intent"))
                ? ContentGuards.Str(definitionData, "intent")
                : null);

        var participantsNode = new JsonArray();
        foreach (var participant in participants) participantsNode.Add(ParticipantNode(participant));
        var lootNode = new JsonArray();
        foreach (var lootRef in lootResolved.Value!) lootNode.Add(RefNode(lootRef));
        var autoFilledNode = new JsonArray();
        foreach (var entry in autoFilled) autoFilledNode.Add(AutoFilledNode(entry));

        var specPayload = new JsonObject
        {
            ["definitionRef"] = RefNode(definitionRef),
            ["engine"] = engine,
            ["participants"] = participantsNode,
            ["battlefieldRef"] = RefNode(battlefieldResolved.Value!.Ref),
            ["resultPolicyRef"] = RefNode(policyResolved.Value!.Ref),
            ["lootTableRefs"] = lootNode,
            ["seedRef"] = seedRef,
            ["contentPackPins"] = new JsonArray
            {
                new JsonObject { ["id"] = pin.Id, ["version"] = pin.Version, ["digest"] = pin.Digest, ["integrity"] = pin.Integrity },
            },
            ["autoFilled"] = autoFilledNode,
            ["zoneRef"] = RefNode(zoneRef),
            ["biomeRef"] = RefNode(biomeRef),
            ["dangerTier"] = DangerTiers.NameOf(dangerTier),
            ["levelRange"] = new JsonObject { ["min"] = effectiveLevelRange.Min, ["max"] = effectiveLevelRange.Max },
            ["threatBudget"] = threatBudget,
            ["threatSpent"] = spent,
        };
        if (intent is not null) specPayload["intent"] = intent;
        var specDigest = ContentDigest.DigestJson(specPayload);

        return ReadResult<ForgeResolvedEncounterSpec>.Success(new ForgeResolvedEncounterSpec(
            engine,
            participants,
            seedRef,
            specDigest,
            autoFilled,
            new[] { pin },
            zoneRef,
            biomeRef,
            dangerTier,
            effectiveLevelRange,
            threatBudget,
            spent,
            DefinitionRef: definitionRef,
            BattlefieldRef: battlefieldResolved.Value!.Ref,
            ResultPolicyRef: policyResolved.Value!.Ref,
            LootTableRefs: lootResolved.Value,
            Intent: intent));
    }
}
