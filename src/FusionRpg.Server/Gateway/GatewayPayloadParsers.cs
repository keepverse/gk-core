using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Server.Gateway;

/// <summary>
/// Strict payload parsers for the T6.4 HTTP routes, mirroring the blueprint
/// `gm-machine/src/action-payloads-outcomes.ts` Shape/expectKeys contract:
/// required/unknown fields are refused with code `invalid_payload` and
/// `{path, issue}` details before any typed value reaches the gateway.
/// </summary>
public static class GatewayPayloadParsers
{
    static readonly string[] EncounterOutcomes = { "victory", "defeat", "retreat", "surrender", "flee", "abandoned" };

    sealed class PayloadFailure : Exception
    {
        public Refusal Refusal { get; }
        public PayloadFailure(Refusal refusal) : base(refusal.Message) => Refusal = refusal;
    }

    static PayloadFailure Fail(string path, string issue) =>
        new(new Refusal("invalid_payload", $"{path}: {issue}",
            new Dictionary<string, JsonNode?>
            {
                ["path"] = JsonValue.Create(path),
                ["issue"] = JsonValue.Create(issue),
            }));

    public static bool TryParseCombatResult(JsonElement body, out CombatResultApplyRequest? request, out Refusal? refusal)
    {
        try
        {
            request = ParseCombatResult(body);
            refusal = null;
            return true;
        }
        catch (PayloadFailure failure)
        {
            request = null;
            refusal = failure.Refusal;
            return false;
        }
    }

    public static bool TryParseRewards(JsonElement body, out RewardApplyRequest? request, out Refusal? refusal)
    {
        try
        {
            request = ParseRewards(body);
            refusal = null;
            return true;
        }
        catch (PayloadFailure failure)
        {
            request = null;
            refusal = failure.Refusal;
            return false;
        }
    }

    static CombatResultApplyRequest ParseCombatResult(JsonElement body)
    {
        ExpectKeys(body, "payload", new[] { "encounterId", "campaignId", "outcome", "specDigest", "combatants" }, new[] { "resultRef" });
        var encounterId = ReqString(body, "encounterId", "payload");
        var campaignId = ReqString(body, "campaignId", "payload");
        var outcome = ReqEnum(body, "outcome", "payload", new[] { "ended", "abandoned" });
        var specDigest = ReqString(body, "specDigest", "payload");
        var resultRef = OptString(body, "resultRef", "payload");
        var combatantsEl = ReqProperty(body, "combatants", "payload");
        if (combatantsEl.ValueKind != JsonValueKind.Array) throw Fail("payload.combatants", "must be an array");
        var combatants = new List<CombatantResultChange>();
        var index = 0;
        foreach (var item in combatantsEl.EnumerateArray())
        {
            var itemPath = $"payload.combatants[{index}]";
            ExpectKeys(item, itemPath, new[] { "characterId", "expectedRevision", "changes" }, new[] { "combatantId" });
            var characterId = ReqString(item, "characterId", itemPath);
            var combatantId = OptString(item, "combatantId", itemPath);
            var expectedRevision = ReqInt(item, "expectedRevision", itemPath, min: 0);
            var changesEl = ReqProperty(item, "changes", itemPath);
            if (changesEl.ValueKind != JsonValueKind.Array) throw Fail($"{itemPath}.changes", "must be an array");
            var changes = new List<JsonObject>();
            var changeIndex = 0;
            foreach (var change in changesEl.EnumerateArray())
            {
                if (change.ValueKind != JsonValueKind.Object)
                    throw Fail($"{itemPath}.changes[{changeIndex}]", "must be an object");
                changes.Add(JsonNode.Parse(change.GetRawText())!.AsObject());
                changeIndex++;
            }
            combatants.Add(new CombatantResultChange(characterId, expectedRevision, changes, combatantId));
            index++;
        }
        return new CombatResultApplyRequest(encounterId, campaignId, outcome, specDigest, combatants, resultRef);
    }

    static RewardApplyRequest ParseRewards(JsonElement body)
    {
        ExpectKeys(body, "payload", new[] { "encounterId", "outcome", "resolution" }, Array.Empty<string>());
        var encounterId = ReqString(body, "encounterId", "payload");
        var outcome = ReqEnum(body, "outcome", "payload", EncounterOutcomes);
        var resolutionEl = ReqProperty(body, "resolution", "payload");
        var resolutionPath = "payload.resolution";
        ExpectKeys(resolutionEl, resolutionPath,
            new[] { "outcome", "grants", "rolls", "rewardDigest", "autoFilled" }, new[] { "resultPolicyRef" });
        var resolutionOutcome = ReqEnum(resolutionEl, "outcome", resolutionPath, EncounterOutcomes);
        if (resolutionOutcome != outcome) throw Fail($"{resolutionPath}.outcome", "must match payload.outcome");

        var grantsEl = ReqProperty(resolutionEl, "grants", resolutionPath);
        if (grantsEl.ValueKind != JsonValueKind.Array) throw Fail($"{resolutionPath}.grants", "must be an array");
        var grants = new List<RewardGrant>();
        var grantIndex = 0;
        foreach (var grantEl in grantsEl.EnumerateArray())
        {
            var grantPath = $"{resolutionPath}.grants[{grantIndex}]";
            if (grantEl.ValueKind != JsonValueKind.Object) throw Fail(grantPath, "must be an object");
            var kind = ReqEnum(grantEl, "kind", grantPath, new[] { "xp", "currency", "item", "flag" });
            switch (kind)
            {
                case "xp":
                {
                    ExpectKeys(grantEl, grantPath, new[] { "kind", "target", "amount" }, new[] { "targetId" });
                    var target = ReqEnum(grantEl, "target", grantPath, new[] { "party", "character" });
                    var targetId = OptString(grantEl, "targetId", grantPath);
                    var amount = ReqNumber(grantEl, "amount", grantPath, min: 0);
                    grants.Add(new RewardGrant("xp", target, Amount: ToInt(amount), TargetId: targetId));
                    break;
                }
                case "currency":
                {
                    ExpectKeys(grantEl, grantPath, new[] { "kind", "target", "amount" }, new[] { "targetId", "currencyRef" });
                    var target = ReqEnum(grantEl, "target", grantPath, new[] { "party", "character" });
                    var targetId = OptString(grantEl, "targetId", grantPath);
                    var amount = ReqNumber(grantEl, "amount", grantPath, min: 0);
                    var currencyRef = OptContentRef(grantEl, "currencyRef", grantPath);
                    grants.Add(new RewardGrant("currency", target, Amount: ToInt(amount), CurrencyRef: currencyRef, TargetId: targetId));
                    break;
                }
                case "item":
                {
                    ExpectKeys(grantEl, grantPath, new[] { "kind", "target", "itemRef", "quantity" }, new[] { "targetId" });
                    var target = ReqEnum(grantEl, "target", grantPath, new[] { "party", "character" });
                    var targetId = OptString(grantEl, "targetId", grantPath);
                    var itemRef = ContentRefAt(grantEl, "itemRef", grantPath);
                    var quantity = ReqInt(grantEl, "quantity", grantPath, min: 1);
                    grants.Add(new RewardGrant("item", target, ItemRef: itemRef, Quantity: quantity, TargetId: targetId));
                    break;
                }
                default:
                {
                    ExpectKeys(grantEl, grantPath, new[] { "kind", "target", "key", "value" }, new[] { "targetId" });
                    var target = ReqEnum(grantEl, "target", grantPath, new[] { "party", "character", "campaign" });
                    var targetId = OptString(grantEl, "targetId", grantPath);
                    var key = ReqString(grantEl, "key", grantPath);
                    var valueEl = ReqProperty(grantEl, "value", grantPath);
                    EnsureJsonValue(valueEl, $"{grantPath}.value", 0);
                    var valueNode = valueEl.ValueKind == JsonValueKind.Null ? null : JsonNode.Parse(valueEl.GetRawText());
                    grants.Add(new RewardGrant("flag", target, Key: key, Value: valueNode, TargetId: targetId));
                    break;
                }
            }
            grantIndex++;
        }

        var rollsEl = ReqProperty(resolutionEl, "rolls", resolutionPath);
        if (rollsEl.ValueKind != JsonValueKind.Array) throw Fail($"{resolutionPath}.rolls", "must be an array");
        var rolls = new List<RollRecord>();
        var rollIndex = 0;
        foreach (var rollEl in rollsEl.EnumerateArray())
        {
            var rollPath = $"{resolutionPath}.rolls[{rollIndex}]";
            ExpectKeys(rollEl, rollPath, new[] { "namespace", "key", "value" }, new[] { "tableRef", "digest" });
            var ns = ReqString(rollEl, "namespace", rollPath);
            var key = ReqString(rollEl, "key", rollPath);
            var value = ReqNumber(rollEl, "value", rollPath);
            var tableRef = OptContentRef(rollEl, "tableRef", rollPath);
            var digest = OptString(rollEl, "digest", rollPath);
            rolls.Add(new RollRecord(ns, key, value, tableRef, digest));
            rollIndex++;
        }

        var autoFilledEl = ReqProperty(resolutionEl, "autoFilled", resolutionPath);
        if (autoFilledEl.ValueKind != JsonValueKind.Array) throw Fail($"{resolutionPath}.autoFilled", "must be an array");
        var autoFilled = new List<AutoFilledField>();
        var autoIndex = 0;
        foreach (var fieldEl in autoFilledEl.EnumerateArray())
        {
            var fieldPath = $"{resolutionPath}.autoFilled[{autoIndex}]";
            ExpectKeys(fieldEl, fieldPath, new[] { "path", "strategy" }, new[] { "sourceRef", "digest" });
            var path = ReqString(fieldEl, "path", fieldPath);
            var strategyRaw = ReqEnum(fieldEl, "strategy", fieldPath,
                new[] { "content-default", "rules-default", "party-scaling", "seeded-choice", "policy-fallback" });
            var strategy = strategyRaw switch
            {
                "content-default" => AutoFillStrategy.ContentDefault,
                "rules-default" => AutoFillStrategy.RulesDefault,
                "party-scaling" => AutoFillStrategy.PartyScaling,
                "seeded-choice" => AutoFillStrategy.SeededChoice,
                _ => AutoFillStrategy.PolicyFallback,
            };
            var sourceRef = OptContentRef(fieldEl, "sourceRef", fieldPath);
            var digest = OptString(fieldEl, "digest", fieldPath);
            autoFilled.Add(new AutoFilledField(path, strategy, sourceRef, digest));
            autoIndex++;
        }

        var resultPolicyRef = OptContentRef(resolutionEl, "resultPolicyRef", resolutionPath);
        var rewardDigest = ReqString(resolutionEl, "rewardDigest", resolutionPath);
        var resolution = new RewardResolution(
            resolutionOutcome, grants, rolls, rewardDigest, autoFilled, resultPolicyRef);
        return new RewardApplyRequest(encounterId, outcome, resolution);
    }

    static void ExpectKeys(JsonElement element, string path, string[] required, string[] optional)
    {
        if (element.ValueKind != JsonValueKind.Object) throw Fail(path, "must be an object");
        foreach (var key in required)
        {
            if (!element.TryGetProperty(key, out _)) throw Fail($"{path}.{key}", "missing required field");
        }
        foreach (var property in element.EnumerateObject())
        {
            if (!required.Contains(property.Name, StringComparer.Ordinal)
                && !optional.Contains(property.Name, StringComparer.Ordinal))
            {
                throw Fail($"{path}.{property.Name}", "unknown field");
            }
        }
    }

    static JsonElement ReqProperty(JsonElement obj, string key, string path)
    {
        if (!obj.TryGetProperty(key, out var value)) throw Fail($"{path}.{key}", "missing required field");
        return value;
    }

    static string ReqString(JsonElement obj, string key, string path)
    {
        var value = ReqProperty(obj, key, path);
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw Fail($"{path}.{key}", "must be a non-empty string");
        return value.GetString()!;
    }

    static string? OptString(JsonElement obj, string key, string path)
    {
        if (!obj.TryGetProperty(key, out var value)) return null;
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw Fail($"{path}.{key}", "must be a non-empty string");
        return value.GetString();
    }

    static string ReqEnum(JsonElement obj, string key, string path, string[] allowed)
    {
        var value = ReqString(obj, key, path);
        if (!allowed.Contains(value, StringComparer.Ordinal))
            throw Fail($"{path}.{key}", $"must be one of {string.Join(", ", allowed)}");
        return value;
    }

    static int ReqInt(JsonElement obj, string key, string path, int min)
    {
        var value = ReqProperty(obj, key, path);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) || number < min)
            throw Fail($"{path}.{key}", $"must be an integer >= {min}");
        return number;
    }

    static double ReqNumber(JsonElement obj, string key, string path, double? min = null)
    {
        var value = ReqProperty(obj, key, path);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number)
            || double.IsNaN(number) || double.IsInfinity(number) || (min is not null && number < min))
        {
            throw Fail($"{path}.{key}", min is null ? "must be a finite number" : $"must be a number >= {min}");
        }
        return number;
    }

    static ContentRef? OptContentRef(JsonElement obj, string key, string path) =>
        !obj.TryGetProperty(key, out _) ? null : ContentRefAt(obj, key, path);

    static ContentRef ContentRefAt(JsonElement obj, string key, string path)
    {
        var refPath = $"{path}.{key}";
        var value = ReqProperty(obj, key, path);
        ExpectKeys(value, refPath, new[] { "kind", "id", "version" }, new[] { "digest" });
        return new ContentRef(
            ReqString(value, "kind", refPath),
            ReqString(value, "id", refPath),
            ReqString(value, "version", refPath),
            OptString(value, "digest", refPath));
    }

    static void EnsureJsonValue(JsonElement value, string path, int depth)
    {
        if (depth > 64) throw Fail(path, "JSON value exceeds maximum depth");
        switch (value.ValueKind)
        {
            case JsonValueKind.Number:
                if (!value.TryGetDouble(out var number) || double.IsNaN(number) || double.IsInfinity(number))
                    throw Fail(path, "number must be finite");
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray()) EnsureJsonValue(item, path, depth + 1);
                break;
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject())
                    EnsureJsonValue(property.Value, $"{path}.{property.Name}", depth + 1);
                break;
        }
    }

    static int ToInt(double value) =>
        value >= int.MaxValue ? int.MaxValue : value <= int.MinValue ? int.MinValue : checked((int)Math.Round(value));
}
