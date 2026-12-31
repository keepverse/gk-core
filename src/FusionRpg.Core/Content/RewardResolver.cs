using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Deterministic reward resolution (blueprint `reward-resolver.ts`): grants
/// for `victory` only; canonical application belongs to W6/W8 apply ports.
/// </summary>
public static class RewardResolver
{
    static JsonObject RefNode(ContentRef r)
    {
        var node = new JsonObject { ["kind"] = r.Kind, ["id"] = r.Id, ["version"] = r.Version };
        if (r.Digest is not null) node["digest"] = r.Digest;
        return node;
    }

    static double NonNegNumber(JsonNode? value) =>
        ContentGuards.FiniteNumber(value) is { } d && d >= 0 ? d : 0;

    public static ReadResult<RewardResolution> ResolveRewardContent(
        ContentStore store, ForgeRewardResolutionRequest request)
    {
        ReadResult<RewardResolution> Refuse(string code, string message, Dictionary<string, JsonNode?>? details = null) =>
            ReadResult<RewardResolution>.Refused(new Refusal(code, message, details));

        if (string.IsNullOrWhiteSpace(request.RequestId))
            return Refuse("invalid_reward_request", "RewardResolutionRequest.requestId is required.");
        if (string.IsNullOrWhiteSpace(request.EncounterId))
            return Refuse("invalid_reward_request", "RewardResolutionRequest.encounterId is required.");
        if (string.IsNullOrWhiteSpace(request.SpecDigest))
            return Refuse("invalid_reward_request", "RewardResolutionRequest.specDigest is required.");
        if (!ContentVocab.IsEncounterOutcome(request.Outcome))
        {
            return Refuse("invalid_outcome",
                $"Reward outcome \"{request.Outcome}\" is not a valid encounter outcome.");
        }
        if (request.SeedRef is not null && string.IsNullOrWhiteSpace(request.SeedRef))
            return Refuse("invalid_reward_request", "RewardResolutionRequest.seedRef must be a non-empty string.");

        var pinned = ContentStore.ResolvePinnedSnapshot(store, request.ContentPackPins);
        if (!pinned.Ok) return ReadResult<RewardResolution>.Refused(pinned.Refusal!);
        var (snapshot, pin) = pinned.Value!;
        var lookup = new SnapshotLookup(snapshot);
        var autoFilled = new List<AutoFilledField>();

        if (request.PartyLevel is < 1)
            return Refuse("invalid_party_level", "partyLevel must be a positive integer when provided.");

        var policyResult = SelectResultPolicy(lookup, snapshot, request.Outcome, request.ResultPolicyRef, autoFilled);
        if (!policyResult.Ok) return ReadResult<RewardResolution>.Refused(policyResult.Refusal!);
        var (policyDoc, policyRef) = policyResult.Value!;
        var policyData = SnapshotLookup.DocData(policyDoc);

        string RewardDigest(IReadOnlyList<RewardGrant> grants, IReadOnlyList<RollRecord> rolls) =>
            ContentDigest.DigestJson(new JsonObject
            {
                ["encounterId"] = request.EncounterId,
                ["outcome"] = request.Outcome,
                ["specDigest"] = request.SpecDigest,
                ["grants"] = LootResolver.GrantsNode(grants.ToArray()),
                ["rolls"] = LootResolver.RollsNode(rolls.ToArray()),
                ["resultPolicyRef"] = RefNode(policyRef),
            });

        if (request.Outcome != "victory")
        {
            return ReadResult<RewardResolution>.Success(new RewardResolution(
                request.Outcome,
                Array.Empty<RewardGrant>(),
                Array.Empty<RollRecord>(),
                RewardDigest(Array.Empty<RewardGrant>(), Array.Empty<RollRecord>()),
                autoFilled,
                policyRef));
        }

        var seedRef = !string.IsNullOrWhiteSpace(request.SeedRef)
            ? request.SeedRef!
            : ForgeRandom.DeriveSeedRef(new string?[] { request.EncounterId, request.RequestId });
        if (string.IsNullOrWhiteSpace(request.SeedRef))
            autoFilled.Add(new AutoFilledField("seedRef", AutoFillStrategy.SeededChoice));

        int effectiveLevel;
        if (request.PartyLevel is null)
        {
            effectiveLevel = 1;
            autoFilled.Add(new AutoFilledField("partyLevel", AutoFillStrategy.RulesDefault));
        }
        else
        {
            effectiveLevel = request.PartyLevel.Value;
        }
        var activeCount = request.Party.Members.Count(m => m.Active);

        var grants = new List<RewardGrant>();
        var rolls = new List<RollRecord>();

        var xpAmount = Math.Max(0, (int)Math.Round(
            NonNegNumber(policyData["baseXp"])
            + NonNegNumber(policyData["xpPerPartyMember"]) * activeCount
            + NonNegNumber(policyData["xpPerLevel"]) * Math.Max(0, effectiveLevel - 1)));
        if (xpAmount > 0)
            grants.Add(new RewardGrant("xp", "party", Amount: xpAmount));

        var currencyResolved = lookup.Local(policyData["currencyRef"], new[] { "currency" },
            $"result policy {policyDoc.Id} currencyRef");
        if (!currencyResolved.Ok) return ReadResult<RewardResolution>.Refused(currencyResolved.Refusal!);
        var currencyValid = lookup.Validate(currencyResolved.Value!.Doc, $"Currency {currencyResolved.Value.Doc.Id}");
        if (!currencyValid.Ok) return ReadResult<RewardResolution>.Refused(currencyValid.Refusal!);

        var currencyAmount = Math.Max(0, (int)Math.Round(
            NonNegNumber(policyData["currency"]) + NonNegNumber(policyData["currencyPerPartyMember"]) * activeCount));
        if (currencyAmount > 0)
        {
            grants.Add(new RewardGrant("currency", "party", Amount: currencyAmount,
                CurrencyRef: currencyResolved.Value.Ref));
        }

        if (policyData["guaranteedItems"] is JsonArray guaranteed)
        {
            foreach (var rawItem in guaranteed)
            {
                if (rawItem is not JsonObject item || !ContentGuards.IsPositiveInteger(item["quantity"]))
                {
                    return Refuse("invalid_content_document",
                        $"Result policy {policyDoc.Id} has a malformed guaranteedItems entry.");
                }
                var itemResolved = lookup.Local(item["itemRef"], new[] { "item" },
                    $"result policy {policyDoc.Id} guaranteedItems");
                if (!itemResolved.Ok) return ReadResult<RewardResolution>.Refused(itemResolved.Refusal!);
                var itemValid = lookup.Validate(itemResolved.Value!.Doc, $"Item {itemResolved.Value.Doc.Id}");
                if (!itemValid.Ok) return ReadResult<RewardResolution>.Refused(itemValid.Refusal!);
                grants.Add(new RewardGrant("item", "party",
                    ItemRef: itemResolved.Value.Ref,
                    Quantity: (int)ContentGuards.FiniteNumber(item["quantity"])!.Value));
            }
        }

        var lootRefsResult = ResolveRewardLootRefs(lookup, request.LootTableRefs, policyData, policyDoc);
        if (!lootRefsResult.Ok) return ReadResult<RewardResolution>.Refused(lootRefsResult.Refusal!);
        if (lootRefsResult.Value!.Count > 0)
        {
            var loot = LootResolver.ResolveLootContent(store, new LootResolutionRequest(
                request.RequestId,
                string.IsNullOrWhiteSpace(request.Party.CampaignId) ? "campaign:unknown" : request.Party.CampaignId,
                lootRefsResult.Value,
                "victory",
                SeedRef: seedRef,
                DefeatedRefs: request.DefeatedRefs,
                ContentPackPins: new[] { pin }));
            if (!loot.Ok) return ReadResult<RewardResolution>.Refused(loot.Refusal!);
            grants.AddRange(loot.Value!.Grants);
            rolls.AddRange(loot.Value.Rolls);
        }

        if (policyData["flags"] is JsonArray flags)
        {
            foreach (var rawFlag in flags)
            {
                if (rawFlag is not JsonObject flag
                    || string.IsNullOrWhiteSpace(ContentGuards.Str(flag, "key"))
                    || !ContentGuards.IsJsonValue(flag["value"]))
                {
                    return Refuse("invalid_content_document",
                        $"Result policy {policyDoc.Id} has a malformed flag entry.");
                }
                var targetRaw = ContentGuards.Str(flag, "target");
                var target = targetRaw is ("character" or "campaign") ? targetRaw : "party";
                grants.Add(new RewardGrant("flag", target,
                    Key: ContentGuards.Str(flag, "key"),
                    Value: CanonicalJson.DeepClone(flag["value"])));
            }
        }

        return ReadResult<RewardResolution>.Success(new RewardResolution(
            "victory", grants, rolls, RewardDigest(grants, rolls), autoFilled, policyRef));
    }

    static ReadResult<(StoredDocument Doc, ContentRef Ref)> SelectResultPolicy(
        SnapshotLookup lookup, ContentPackSnapshot snapshot, string outcome,
        ContentRef? forcedRef, List<AutoFilledField> autoFilled)
    {
        if (forcedRef is not null)
        {
            var forced = lookup.Forced(RefNode(forcedRef), new[] { "resultPolicy" },
                contextLabel: "resultPolicyRef", notFoundCode: "unknown_result_policy", kindCode: "invalid_result_policy");
            if (!forced.Ok) return ReadResult<(StoredDocument, ContentRef)>.Refused(forced.Refusal!);
            var valid = lookup.Validate(forced.Value!.Doc, $"Result policy {forced.Value.Doc.Id}");
            return valid.Ok
                ? ReadResult<(StoredDocument, ContentRef)>.Success((valid.Value!, forced.Value.Ref))
                : ReadResult<(StoredDocument, ContentRef)>.Refused(valid.Refusal!);
        }

        var policies = lookup.DocsOfKind("resultPolicy");
        if (policies.Count == 0)
        {
            return ReadResult<(StoredDocument, ContentRef)>.Refused(new Refusal(
                "no_result_policies", "The active content pack contains no result policies."));
        }
        var preferredId = outcome == "victory"
            ? "resultPolicy:standard_victory"
            : outcome == "defeat"
                ? "resultPolicy:standard_defeat"
                : "resultPolicy:no_reward";
        var byOutcome = policies.FirstOrDefault(d => ContentGuards.Str(SnapshotLookup.DocData(d), "outcome") == outcome);
        var preferred = policies.FirstOrDefault(d => d.Id == preferredId);
        var chosen = byOutcome ?? preferred
            ?? policies.FirstOrDefault(d => SnapshotLookup.DocData(d)["outcome"] is null)
            ?? policies[0];
        var validChosen = lookup.Validate(chosen, $"Result policy {chosen.Id}");
        if (!validChosen.Ok) return ReadResult<(StoredDocument, ContentRef)>.Refused(validChosen.Refusal!);
        var chosenRef = ContentModel.SnapshotRef(snapshot, chosen);
        autoFilled.Add(new AutoFilledField(
            "resultPolicyRef",
            preferred == chosen || byOutcome == chosen ? AutoFillStrategy.ContentDefault : AutoFillStrategy.PolicyFallback,
            chosenRef, chosen.Digest));
        return ReadResult<(StoredDocument, ContentRef)>.Success((chosen, chosenRef));
    }

    static ReadResult<IReadOnlyList<ContentRef>> ResolveRewardLootRefs(
        SnapshotLookup lookup, IReadOnlyList<ContentRef>? overrideRefs,
        JsonObject policyData, StoredDocument policyDoc)
    {
        if (overrideRefs is not null)
        {
            var refs = new List<ContentRef>();
            foreach (var raw in overrideRefs)
            {
                var resolved = lookup.Forced(RefNode(raw), new[] { "lootTable" },
                    contextLabel: "lootTableRefs", notFoundCode: "unknown_loot_table");
                if (!resolved.Ok) return ReadResult<IReadOnlyList<ContentRef>>.Refused(resolved.Refusal!);
                var valid = lookup.Validate(resolved.Value!.Doc, $"Loot table {resolved.Value.Doc.Id}");
                if (!valid.Ok) return ReadResult<IReadOnlyList<ContentRef>>.Refused(valid.Refusal!);
                refs.Add(resolved.Value.Ref);
            }
            return ReadResult<IReadOnlyList<ContentRef>>.Success(refs);
        }

        if (policyData["lootTableRefs"] is not JsonArray rawRefs)
        {
            return ReadResult<IReadOnlyList<ContentRef>>.Refused(new Refusal(
                "invalid_content_document",
                $"Result policy {policyDoc.Id} must define a lootTableRefs array."));
        }
        var resultRefs = new List<ContentRef>();
        foreach (var raw in rawRefs)
        {
            var resolved = lookup.Local(raw, new[] { "lootTable" }, $"result policy {policyDoc.Id} lootTableRefs");
            if (!resolved.Ok) return ReadResult<IReadOnlyList<ContentRef>>.Refused(resolved.Refusal!);
            var valid = lookup.Validate(resolved.Value!.Doc, $"Loot table {resolved.Value.Doc.Id}");
            if (!valid.Ok) return ReadResult<IReadOnlyList<ContentRef>>.Refused(valid.Refusal!);
            if (resultRefs.All(r => r.Id != resolved.Value.Ref.Id)) resultRefs.Add(resolved.Value.Ref);
        }
        return ReadResult<IReadOnlyList<ContentRef>>.Success(resultRefs);
    }
}
