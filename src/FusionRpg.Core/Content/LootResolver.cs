using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Deterministic loot resolution (blueprint `loot-table.ts`): rewards only for
/// `victory`; roll records carry namespace/key/value/table ref/digest.
/// </summary>
public static class LootResolver
{
    static JsonObject RefNode(ContentRef r)
    {
        var node = new JsonObject { ["kind"] = r.Kind, ["id"] = r.Id, ["version"] = r.Version };
        if (r.Digest is not null) node["digest"] = r.Digest;
        return node;
    }

    static JsonObject RollNode(RollRecord roll)
    {
        var node = new JsonObject
        {
            ["namespace"] = roll.Namespace,
            ["key"] = roll.Key,
            ["value"] = roll.Value,
        };
        if (roll.TableRef is not null) node["tableRef"] = RefNode(roll.TableRef);
        if (roll.Digest is not null) node["digest"] = roll.Digest;
        return node;
    }

    static JsonObject GrantNode(RewardGrant grant)
    {
        var node = new JsonObject { ["kind"] = grant.Kind, ["target"] = grant.Target };
        if (grant.Amount is not null) node["amount"] = grant.Amount.Value;
        if (grant.CurrencyRef is not null) node["currencyRef"] = RefNode(grant.CurrencyRef);
        if (grant.ItemRef is not null) node["itemRef"] = RefNode(grant.ItemRef);
        if (grant.Quantity is not null) node["quantity"] = grant.Quantity.Value;
        if (grant.Key is not null) node["key"] = grant.Key;
        if (grant.Value is not null) node["value"] = CanonicalJson.DeepClone(grant.Value);
        if (grant.TargetId is not null) node["targetId"] = grant.TargetId;
        return node;
    }

    internal static JsonArray GrantsNode(IReadOnlyList<RewardGrant> grants)
    {
        var arr = new JsonArray();
        foreach (var grant in grants) arr.Add(GrantNode(grant));
        return arr;
    }

    internal static JsonArray RollsNode(IReadOnlyList<RollRecord> rolls)
    {
        var arr = new JsonArray();
        foreach (var roll in rolls) arr.Add(RollNode(roll));
        return arr;
    }

    public static ReadResult<LootResolution> ResolveLootContent(ContentStore store, LootResolutionRequest request)
    {
        ReadResult<LootResolution> Refuse(string code, string message, Dictionary<string, JsonNode?>? details = null) =>
            ReadResult<LootResolution>.Refused(new Refusal(code, message, details));

        if (string.IsNullOrWhiteSpace(request.RequestId))
            return Refuse("invalid_loot_request", "LootResolutionRequest.requestId is required.");
        if (string.IsNullOrWhiteSpace(request.CampaignId))
            return Refuse("invalid_loot_request", "LootResolutionRequest.campaignId is required.");
        if (!ContentVocab.IsEncounterOutcome(request.Outcome))
        {
            return Refuse("invalid_outcome",
                $"Loot outcome \"{request.Outcome}\" is not a valid encounter outcome.");
        }
        if (request.TableRefs is null)
        {
            return Refuse("invalid_loot_request",
                "LootResolutionRequest.tableRefs must be an array of lootTable content refs.");
        }
        if (request.SeedRef is not null && string.IsNullOrWhiteSpace(request.SeedRef))
            return Refuse("invalid_loot_request", "LootResolutionRequest.seedRef must be a non-empty string.");

        var pinned = ContentStore.ResolvePinnedSnapshot(store, request.ContentPackPins);
        if (!pinned.Ok) return ReadResult<LootResolution>.Refused(pinned.Refusal!);
        var (snapshot, _) = pinned.Value!;
        var lookup = new SnapshotLookup(snapshot);

        var tables = new List<(StoredDocument Doc, ContentRef Ref)>();
        foreach (var rawRef in request.TableRefs)
        {
            var resolved = lookup.Forced(RefNode(rawRef), new[] { "lootTable" },
                contextLabel: "lootTableRefs", notFoundCode: "unknown_loot_table");
            if (!resolved.Ok) return ReadResult<LootResolution>.Refused(resolved.Refusal!);
            var valid = lookup.Validate(resolved.Value!.Doc, $"Loot table {resolved.Value.Doc.Id}");
            if (!valid.Ok) return ReadResult<LootResolution>.Refused(valid.Refusal!);
            tables.Add((resolved.Value.Doc, resolved.Value.Ref));
        }

        JsonArray TableRefsNode()
        {
            var arr = new JsonArray();
            foreach (var table in tables) arr.Add(RefNode(table.Ref));
            return arr;
        }

        if (request.Outcome != "victory" || tables.Count == 0)
        {
            var emptyDigest = ContentDigest.DigestJson(new JsonObject
            {
                ["outcome"] = request.Outcome,
                ["tableRefs"] = TableRefsNode(),
                ["rolls"] = new JsonArray(),
                ["grants"] = new JsonArray(),
            });
            return ReadResult<LootResolution>.Success(new LootResolution(
                Array.Empty<RollRecord>(), Array.Empty<RewardGrant>(), emptyDigest));
        }

        var seedRef = !string.IsNullOrWhiteSpace(request.SeedRef)
            ? request.SeedRef!
            : ForgeRandom.DeriveSeedRef(new string?[] { request.CampaignId, request.RequestId });
        var rng = new HashDeterministicRandom(seedRef);
        var rolls = new List<RollRecord>();
        var grants = new List<RewardGrant>();

        foreach (var (tableDoc, tableRef) in tables)
        {
            var data = SnapshotLookup.DocData(tableDoc);
            if (data["entries"] is not JsonArray entries || entries.Count == 0)
            {
                return Refuse("invalid_loot_table",
                    $"Loot table {tableDoc.Id} has no entries.",
                    new Dictionary<string, JsonNode?> { ["tableId"] = JsonValue.Create(tableDoc.Id) });
            }
            var rollsPerResolution = ContentGuards.IsPositiveInteger(data["rollsPerResolution"])
                ? (int)ContentGuards.FiniteNumber(data["rollsPerResolution"])!.Value
                : 1;
            for (var rollIndex = 0; rollIndex < rollsPerResolution; rollIndex++)
            {
                var key = $"{request.CampaignId}|{tableDoc.Id}|pick:{rollIndex}";
                var roll = rng.Roll01("loot", key);
                rolls.Add(new RollRecord("loot", key, roll, tableRef, tableDoc.Digest));
                var picked = ForgeRandom.WeightedPick<JsonNode?>(
                    entries.ToArray(),
                    entry => entry is JsonObject eo
                        ? ContentGuards.FiniteNumber(eo["weight"]) ?? 0
                        : 0,
                    roll);
                if (picked is null || picked.Value.Item is not JsonObject pickedEntry)
                {
                    return Refuse("invalid_loot_table",
                        $"Loot table {tableDoc.Id} entries have no positive total weight.",
                        new Dictionary<string, JsonNode?> { ["tableId"] = JsonValue.Create(tableDoc.Id) });
                }
                var grant = BuildLootGrant(lookup, pickedEntry, tableRef, tableDoc, request.CampaignId, rollIndex, rng, rolls);
                if (!grant.Ok) return ReadResult<LootResolution>.Refused(grant.Refusal!);
                grants.Add(grant.Value!);
            }
        }

        var digest = ContentDigest.DigestJson(new JsonObject
        {
            ["outcome"] = request.Outcome,
            ["tableRefs"] = TableRefsNode(),
            ["rolls"] = RollsNode(rolls),
            ["grants"] = GrantsNode(grants),
        });
        return ReadResult<LootResolution>.Success(new LootResolution(rolls, grants, digest));
    }

    static ReadResult<RewardGrant> BuildLootGrant(
        SnapshotLookup lookup, JsonObject entry, ContentRef tableRef, StoredDocument tableDoc,
        string campaignId, int rollIndex, HashDeterministicRandom rng, List<RollRecord> rolls)
    {
        ReadResult<RewardGrant> Refuse(string code, string message) =>
            ReadResult<RewardGrant>.Refused(new Refusal(code, message));

        var kind = ContentGuards.Str(entry, "kind");
        if (kind == "item")
        {
            var itemResolved = lookup.Local(entry["itemRef"], new[] { "item" }, $"loot table {tableDoc.Id} itemRef");
            if (!itemResolved.Ok) return ReadResult<RewardGrant>.Refused(itemResolved.Refusal!);
            var itemValid = lookup.Validate(itemResolved.Value!.Doc, $"Item {itemResolved.Value.Doc.Id}");
            if (!itemValid.Ok) return ReadResult<RewardGrant>.Refused(itemValid.Refusal!);
            var quantity = ResolveAmount(entry["quantity"], 1, "loot.quantity",
                $"{campaignId}|{tableDoc.Id}|roll:{rollIndex}|quantity", rng, rolls, tableRef, tableDoc.Digest);
            if (!quantity.Ok) return ReadResult<RewardGrant>.Refused(quantity.Refusal!);
            return ReadResult<RewardGrant>.Success(new RewardGrant(
                "item", "party", ItemRef: itemResolved.Value.Ref, Quantity: Math.Max(1, quantity.Value)));
        }
        if (kind == "currency")
        {
            var currencyResolved = lookup.Local(entry["currencyRef"], new[] { "currency" }, $"loot table {tableDoc.Id} currencyRef");
            if (!currencyResolved.Ok) return ReadResult<RewardGrant>.Refused(currencyResolved.Refusal!);
            var currencyValid = lookup.Validate(currencyResolved.Value!.Doc, $"Currency {currencyResolved.Value.Doc.Id}");
            if (!currencyValid.Ok) return ReadResult<RewardGrant>.Refused(currencyValid.Refusal!);
            var amount = ResolveAmount(entry["amount"], 1, "loot.amount",
                $"{campaignId}|{tableDoc.Id}|roll:{rollIndex}|amount", rng, rolls, tableRef, tableDoc.Digest);
            if (!amount.Ok) return ReadResult<RewardGrant>.Refused(amount.Refusal!);
            return ReadResult<RewardGrant>.Success(new RewardGrant(
                "currency", "party", Amount: Math.Max(0, amount.Value), CurrencyRef: currencyResolved.Value.Ref));
        }
        if (kind == "flag")
        {
            var key = ContentGuards.Str(entry, "key");
            if (string.IsNullOrWhiteSpace(key))
                return Refuse("invalid_loot_table", $"Loot table {tableDoc.Id} flag entry needs a non-empty key.");
            var value = entry["value"] is not null && ContentGuards.IsJsonValue(entry["value"])
                ? CanonicalJson.DeepClone(entry["value"])
                : JsonValue.Create(true);
            return ReadResult<RewardGrant>.Success(new RewardGrant("flag", "party", Key: key, Value: value));
        }
        return Refuse("invalid_loot_table",
            $"Loot table {tableDoc.Id} has an unsupported entry kind \"{kind}\".");
    }

    static ReadResult<int> ResolveAmount(
        JsonNode? raw, int fallback, string ns, string key,
        HashDeterministicRandom rng, List<RollRecord> rolls, ContentRef tableRef, string tableDigest)
    {
        if (raw is null) return ReadResult<int>.Success(fallback);
        if (CanonicalJson.KindOfPublic(raw) == System.Text.Json.JsonValueKind.Number)
        {
            var number = ContentGuards.FiniteNumber(raw);
            if (number is null || number < 0)
            {
                return ReadResult<int>.Refused(new Refusal(
                    "invalid_loot_table",
                    $"Loot amount/quantity must be a non-negative number, got {raw.ToJsonString()}."));
            }
            return ReadResult<int>.Success((int)Math.Floor(number.Value));
        }
        if (raw is JsonObject range
            && ContentGuards.IsPositiveInteger(range["min"]) && ContentGuards.IsPositiveInteger(range["max"])
            && ContentGuards.FiniteNumber(range["min"]) <= ContentGuards.FiniteNumber(range["max"]))
        {
            var roll = rng.Roll01(ns, key);
            rolls.Add(new RollRecord(ns, key, roll, tableRef, tableDigest));
            return ReadResult<int>.Success(ForgeRandom.RollInt(
                (int)ContentGuards.FiniteNumber(range["min"])!.Value,
                (int)ContentGuards.FiniteNumber(range["max"])!.Value,
                roll));
        }
        return ReadResult<int>.Refused(new Refusal(
            "invalid_loot_table",
            "Loot amount/quantity must be a non-negative number or { min, max } positive integer range."));
    }
}
