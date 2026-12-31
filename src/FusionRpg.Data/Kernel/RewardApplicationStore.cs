using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// Canonical reward application adapter (T6.4, blueprint `RewardApplyPort`):
/// durably records the resolved reward grant set in the W2 kernel under kind
/// `rewardApplication` (owner `rpg`), keyed by encounter + rewardDigest so
/// replay returns the stored result. The resolution is produced by the W5
/// `RewardResolver` (same reason-grant contract); sheet-level XP/currency/item
/// mutation stays with the character/progression lane (recorded deviation —
/// grants are recorded canonically, never silently dropped).
/// </summary>
public sealed class RewardApplicationStore : RewardApplyPort
{
    public const string Owner = "rpg";
    public const string KindName = "rewardApplication";
    public const int SchemaVersion = 1;

    static readonly HashSet<string> Outcomes = new(StringComparer.Ordinal)
        { "victory", "defeat", "retreat", "surrender", "flee", "abandoned" };

    readonly GameFlowStore _flow;
    readonly DataKernel _kernel;

    public RewardApplicationStore(GameFlowStore flow, DataKernel kernel)
    {
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        if (_kernel.ListKinds().All(k => k.Kind != KindName))
        {
            _kernel.RegisterKind(new KindDefinition(
                KindName, Owner, SchemaVersion, (data, _) => ValidatePayload(data)));
        }
    }

    public Task<MutationResult<RewardApplyResult>> ApplyRewardsAsync(
        RewardApplyRequest request, OperationContext context) =>
        Task.FromResult(Apply(request, context));

    MutationResult<RewardApplyResult> Apply(RewardApplyRequest? request, OperationContext? context)
    {
        if (context is null || string.IsNullOrWhiteSpace(context.RequestId))
            return Refused(new Refusal("invalid_request", "requestId must be a non-empty string"));
        if (request is null)
            return Refused(new Refusal("invalid_payload", "apply_rewards payload is required"));
        if (ValidateRequest(request) is { } issue)
            return Refused(issue);
        if (context.EncounterId != request.EncounterId)
            return Refused(new Refusal("scope_mismatch",
                $"payload encounterId \"{request.EncounterId}\" does not match context encounterId \"{context.EncounterId ?? "(missing)"}\" (fail closed)"));

        var state = _flow.GetState();
        if (!state.Encounters.TryGetValue(request.EncounterId, out var encounter))
        {
            return Refused(new Refusal("encounter_not_found",
                $"Encounter \"{request.EncounterId}\" not found",
                Details(("encounterId", request.EncounterId))));
        }
        if (context.CampaignId is not null && encounter.CampaignId != context.CampaignId)
        {
            return Refused(new Refusal("scope_mismatch",
                $"context campaignId \"{context.CampaignId}\" does not match encounter campaignId \"{encounter.CampaignId}\" (fail closed)"));
        }
        if (context.ChatSessionId is not null && encounter.ChatSessionId is not null
            && context.ChatSessionId != encounter.ChatSessionId)
        {
            return Refused(new Refusal("scope_mismatch",
                $"context chatSessionId \"{context.ChatSessionId}\" does not match encounter chatSessionId \"{encounter.ChatSessionId}\" (fail closed)"));
        }
        if (encounter.State == EncounterState.Active)
        {
            return Refused(new Refusal("encounter_active",
                $"Encounter \"{request.EncounterId}\" is still active; apply rewards after the encounter ends",
                Details(("encounterId", request.EncounterId))));
        }

        var digest = request.Resolution.RewardDigest;
        var recordId = $"{request.EncounterId}:{digest}";
        var existingOther = _kernel.ListRecords(new ListRecordsOptions { Kind = KindName })
            .FirstOrDefault(record => record.Id != recordId && StoredEncounterId(record.Data) == request.EncounterId);
        if (existingOther is not null)
        {
            return Refused(new Refusal("reward_already_applied",
                $"Encounter \"{request.EncounterId}\" already has a reward application with digest \"{StoredDigest(existingOther.Data) ?? "(unknown)"}\"",
                Details(("encounterId", request.EncounterId), ("rewardDigest", StoredDigest(existingOther.Data)))));
        }
        var payload = BuildPayload(request);
        // Deterministic request id + record key by encounter+digest: a second
        // apply of the same resolution replays the stored receipt/result.
        var kernelRequestId = $"rewardApplication:{request.EncounterId}:{digest}";
        // ExpectedRevision 0: same deterministic requestId + identical payload
        // replays the stored receipt; a conflicting payload is refused as
        // idempotency_conflict instead of overwriting the application record.
        var commit = _kernel.Commit(new CommitRequest(
            Owner,
            kernelRequestId,
            CanonicalJson.ComputeIntentHash(payload),
            new KernelOperation[]
            {
                new PutOperation(KindName, recordId, SchemaVersion, payload, 0),
            }));

        switch (commit)
        {
            case CommitResult.Committed committed:
                return MutationResult<RewardApplyResult>.Committed(
                    new RewardApplyResult(true, digest), ToRef(committed.Receipt));
            case CommitResult.Replayed replayed:
                var storedDigest = StoredDigest(_kernel.GetRecord(KindName, recordId)?.Data) ?? digest;
                return MutationResult<RewardApplyResult>.Replayed(
                    new RewardApplyResult(true, storedDigest), ToRef(replayed.Receipt));
            case CommitResult.Refused kernelRefused:
                return MutationResult<RewardApplyResult>.Refused(
                    kernelRefused.RefusalDetail ?? new Refusal("invalid_request", "kernel refused"),
                    kernelRefused.Receipt is null ? null : ToRef(kernelRefused.Receipt));
            default:
                return Refused(new Refusal("invalid_request", "unknown kernel commit result"));
        }
    }

    static Refusal? ValidateRequest(RewardApplyRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.EncounterId))
            return new Refusal("invalid_payload", "apply_rewards requires a non-empty encounterId");
        if (!Outcomes.Contains(request.Outcome))
            return new Refusal("invalid_payload", $"apply_rewards outcome \"{request.Outcome}\" is invalid");
        if (request.Resolution is null)
            return new Refusal("invalid_payload", "apply_rewards resolution is required");
        var issues = ValidateResolution(request.Resolution);
        if (request.Resolution.Outcome != request.Outcome)
            issues.Add("resolution.outcome must match payload.outcome");
        return issues.Count == 0
            ? null
            : new Refusal("invalid_payload", string.Join("; ", issues));
    }

    static List<string> ValidateResolution(RewardResolution resolution)
    {
        var issues = new List<string>();
        if (!Outcomes.Contains(resolution.Outcome))
            issues.Add("resolution.outcome is invalid");
        if (string.IsNullOrWhiteSpace(resolution.RewardDigest))
            issues.Add("resolution.rewardDigest must be non-empty");
        if (resolution.Grants is null)
        {
            issues.Add("resolution.grants must be an array");
        }
        else
        {
            for (var i = 0; i < resolution.Grants.Count; i++)
            {
                var grant = resolution.Grants[i];
                if (grant is null)
                {
                    issues.Add($"resolution.grants[{i}] must be an object");
                    continue;
                }
                if (grant.TargetId is not null && string.IsNullOrWhiteSpace(grant.TargetId))
                    issues.Add($"resolution.grants[{i}].targetId must be non-empty when present");
                switch (grant.Kind)
                {
                    case "xp":
                        if (grant.Target is not ("party" or "character"))
                            issues.Add($"resolution.grants[{i}].target must be party|character");
                        if (grant.Amount is null or < 0)
                            issues.Add($"resolution.grants[{i}].amount must be a non-negative number");
                        break;
                    case "currency":
                        if (grant.Target is not ("party" or "character"))
                            issues.Add($"resolution.grants[{i}].target must be party|character");
                        if (grant.Amount is null or < 0)
                            issues.Add($"resolution.grants[{i}].amount must be a non-negative number");
                        if (grant.CurrencyRef is not null && !ValidRef(grant.CurrencyRef))
                            issues.Add($"resolution.grants[{i}].currencyRef is invalid");
                        break;
                    case "item":
                        if (grant.Target is not ("party" or "character"))
                            issues.Add($"resolution.grants[{i}].target must be party|character");
                        if (grant.ItemRef is null || !ValidRef(grant.ItemRef))
                            issues.Add($"resolution.grants[{i}].itemRef is required");
                        if (grant.Quantity is null or < 1)
                            issues.Add($"resolution.grants[{i}].quantity must be a positive integer");
                        break;
                    case "flag":
                        if (grant.Target is not ("party" or "character" or "campaign"))
                            issues.Add($"resolution.grants[{i}].target must be party|character|campaign");
                        if (string.IsNullOrWhiteSpace(grant.Key))
                            issues.Add($"resolution.grants[{i}].key must be non-empty");
                        break;
                    default:
                        issues.Add($"resolution.grants[{i}].kind \"{grant.Kind}\" is invalid");
                        break;
                }
            }
        }
        if (resolution.Rolls is null)
        {
            issues.Add("resolution.rolls must be an array");
        }
        else
        {
            for (var i = 0; i < resolution.Rolls.Count; i++)
            {
                var roll = resolution.Rolls[i];
                if (roll is null)
                {
                    issues.Add($"resolution.rolls[{i}] must be an object");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(roll.Namespace) || string.IsNullOrWhiteSpace(roll.Key))
                    issues.Add($"resolution.rolls[{i}] requires namespace and key");
                if (double.IsNaN(roll.Value) || double.IsInfinity(roll.Value))
                    issues.Add($"resolution.rolls[{i}].value must be finite");
                if (roll.TableRef is not null && !ValidRef(roll.TableRef))
                    issues.Add($"resolution.rolls[{i}].tableRef is invalid");
                if (roll.Digest is not null && string.IsNullOrWhiteSpace(roll.Digest))
                    issues.Add($"resolution.rolls[{i}].digest must be non-empty when present");
            }
        }
        if (resolution.AutoFilled is null)
        {
            issues.Add("resolution.autoFilled must be an array");
        }
        else
        {
            for (var i = 0; i < resolution.AutoFilled.Count; i++)
            {
                var field = resolution.AutoFilled[i];
                if (field is null || string.IsNullOrWhiteSpace(field.Path))
                    issues.Add($"resolution.autoFilled[{i}].path must be non-empty");
                else if (field.SourceRef is not null && !ValidRef(field.SourceRef))
                    issues.Add($"resolution.autoFilled[{i}].sourceRef is invalid");
            }
        }
        if (resolution.ResultPolicyRef is not null && !ValidRef(resolution.ResultPolicyRef))
            issues.Add("resolution.resultPolicyRef is invalid");
        return issues;
    }

    static bool ValidRef(ContentRef? r) =>
        r is not null && !string.IsNullOrWhiteSpace(r.Kind)
        && !string.IsNullOrWhiteSpace(r.Id) && !string.IsNullOrWhiteSpace(r.Version);

    static JsonObject BuildPayload(RewardApplyRequest request)
    {
        var payload = new JsonObject
        {
            ["encounterId"] = request.EncounterId,
            ["outcome"] = request.Outcome,
            ["applied"] = true,
            ["rewardDigest"] = request.Resolution.RewardDigest,
            ["resolution"] = ResolutionNode(request.Resolution),
        };
        return payload;
    }

    static JsonObject ResolutionNode(RewardResolution resolution)
    {
        var grants = new JsonArray();
        if (resolution.Grants is not null)
        {
            foreach (var grant in resolution.Grants)
            {
                if (grant is null) continue;
                var grantNode = new JsonObject { ["kind"] = grant.Kind, ["target"] = grant.Target };
                if (grant.TargetId is not null) grantNode["targetId"] = grant.TargetId;
                if (grant.Kind is "xp" or "currency" && grant.Amount is { } amount) grantNode["amount"] = amount;
                if (grant.CurrencyRef is not null) grantNode["currencyRef"] = RefNode(grant.CurrencyRef);
                if (grant.ItemRef is not null) grantNode["itemRef"] = RefNode(grant.ItemRef);
                if (grant.Kind == "item" && grant.Quantity is { } quantity) grantNode["quantity"] = quantity;
                if (grant.Kind == "flag")
                {
                    grantNode["key"] = grant.Key;
                    grantNode["value"] = FusionRpg.Contracts.CanonicalJson.DeepClone(grant.Value);
                }
                grants.Add(grantNode);
            }
        }
        var rolls = new JsonArray();
        if (resolution.Rolls is not null)
        {
            foreach (var roll in resolution.Rolls)
            {
                if (roll is null) continue;
                var rollNode = new JsonObject
                {
                    ["namespace"] = roll.Namespace,
                    ["key"] = roll.Key,
                    ["value"] = roll.Value,
                };
                if (roll.TableRef is not null) rollNode["tableRef"] = RefNode(roll.TableRef);
                if (roll.Digest is not null) rollNode["digest"] = roll.Digest;
                rolls.Add(rollNode);
            }
        }
        var autoFilled = new JsonArray();
        if (resolution.AutoFilled is not null)
        {
            foreach (var field in resolution.AutoFilled)
            {
                if (field is null) continue;
                var fieldNode = new JsonObject
                {
                    ["path"] = field.Path,
                    ["strategy"] = StrategyName(field.Strategy),
                };
                if (field.SourceRef is not null) fieldNode["sourceRef"] = RefNode(field.SourceRef);
                if (field.Digest is not null) fieldNode["digest"] = field.Digest;
                autoFilled.Add(fieldNode);
            }
        }
        var resolutionNode = new JsonObject
        {
            ["outcome"] = resolution.Outcome,
            ["grants"] = grants,
            ["rolls"] = rolls,
            ["rewardDigest"] = resolution.RewardDigest,
            ["autoFilled"] = autoFilled,
        };
        if (resolution.ResultPolicyRef is not null) resolutionNode["resultPolicyRef"] = RefNode(resolution.ResultPolicyRef);
        return resolutionNode;
    }

    static JsonObject RefNode(ContentRef r)
    {
        var node = new JsonObject { ["kind"] = r.Kind, ["id"] = r.Id, ["version"] = r.Version };
        if (r.Digest is not null) node["digest"] = r.Digest;
        return node;
    }

    static string StrategyName(AutoFillStrategy strategy) => strategy switch
    {
        AutoFillStrategy.ContentDefault => "content-default",
        AutoFillStrategy.RulesDefault => "rules-default",
        AutoFillStrategy.PartyScaling => "party-scaling",
        AutoFillStrategy.SeededChoice => "seeded-choice",
        _ => "policy-fallback",
    };

    static string? StoredEncounterId(JsonNode? data)
    {
        if (data is not JsonObject o) return null;
        return ContractString(o["encounterId"]);
    }

    static string? StoredDigest(JsonNode? data)
    {
        if (data is not JsonObject o) return null;
        var node = o["rewardDigest"];
        return node is not null && ContractedKind(node) == System.Text.Json.JsonValueKind.String
            ? node.GetValue<string>() : null;
    }

    static IReadOnlyList<string> ValidatePayload(JsonNode? data)
    {
        var issues = new List<string>();
        if (data is not JsonObject o)
        {
            issues.Add("reward application payload must be an object");
            return issues;
        }
        if (string.IsNullOrWhiteSpace(ContractString(o["encounterId"]))) issues.Add("encounterId must be a non-empty string");
        if (ContractString(o["outcome"]) is not { } outcome || !Outcomes.Contains(outcome)) issues.Add("outcome is invalid");
        if (ContractedKind(o["applied"]) != System.Text.Json.JsonValueKind.True) issues.Add("applied must be true");
        if (string.IsNullOrWhiteSpace(ContractString(o["rewardDigest"]))) issues.Add("rewardDigest must be a non-empty string");
        if (o["resolution"] is not JsonObject resolution)
        {
            issues.Add("resolution must be an object");
            return issues;
        }
        if (ContractString(resolution["outcome"]) != ContractString(o["outcome"]))
            issues.Add("resolution.outcome must match outcome");
        if (ContractString(resolution["rewardDigest"]) != ContractString(o["rewardDigest"]))
            issues.Add("resolution.rewardDigest must match rewardDigest");
        if (resolution["grants"] is not JsonArray) issues.Add("resolution.grants must be an array");
        if (resolution["rolls"] is not JsonArray) issues.Add("resolution.rolls must be an array");
        if (resolution["autoFilled"] is not JsonArray) issues.Add("resolution.autoFilled must be an array");
        return issues;
    }

    static string? ContractString(JsonNode? node) =>
        node is not null && ContractedKind(node) == System.Text.Json.JsonValueKind.String
            ? node.GetValue<string>() : null;

    static System.Text.Json.JsonValueKind ContractedKind(JsonNode? node) =>
        node is null ? System.Text.Json.JsonValueKind.Null
            : FusionRpg.Contracts.CanonicalJson.KindOfPublic(node);

    static Dictionary<string, JsonNode?> Details(params (string Key, string? Value)[] pairs)
    {
        var map = new Dictionary<string, JsonNode?>();
        foreach (var (key, value) in pairs) map[key] = value is null ? null : JsonValue.Create(value);
        return map;
    }

    static ReceiptRef ToRef(Receipt receipt) =>
        new(receipt.ReceiptId, receipt.RequestId, receipt.IntentHash, receipt.Profile);

    static MutationResult<RewardApplyResult> Refused(Refusal refusal) =>
        MutationResult<RewardApplyResult>.Refused(refusal, null);
}
