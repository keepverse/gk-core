namespace FusionRpg.Contracts;

/// <summary>
/// Shared value contracts for cross-module boundaries, ported 1:1 from the
/// Studio blueprint `rpg-contracts/src/primitives.ts` (schema v1) under
/// ADR-0065 wave 1. Pure shapes only: no I/O, no canonical state. Concrete
/// owners map their own DTOs to these at adapter boundaries.
/// </summary>
public static class EngineContractSchema
{
    public const int Version = 1;
}

/// <summary>Versioned content document reference; version + digest pin resolution/replay.</summary>
public sealed record ContentRef(string Kind, string Id, string Version, string? Digest = null);

/// <summary>Pack pin: canonical compiled-content digest for replay/audit.</summary>
public sealed record ContentPackPin(string Id, string Version, string Digest, string? Integrity = null);

/// <summary>A named refusal with a fix-hint message; codes are stable machine-readable ids.</summary>
public sealed record Refusal(string Code, string Message, IReadOnlyDictionary<string, System.Text.Json.Nodes.JsonNode?>? Details = null);

/// <summary>
/// Profile/runtime provenance pinned on rules results and receipts. The
/// idempotency scope of a mutation includes these fields (blueprint ADR-0009).
/// </summary>
public sealed record RuntimeProfilePin(
    string RulesetId,
    string ProfileVersion,
    string ProfileDigest,
    string RuntimeVersion,
    IReadOnlyList<ContentPackPin>? ContentPins = null);

/// <summary>Receipt identity; result status lives on <see cref="MutationResult{T}"/>.</summary>
public sealed record ReceiptRef(
    string ReceiptId,
    string RequestId,
    string IntentHash,
    RuntimeProfilePin? Profile = null);

[System.Text.Json.Serialization.JsonConverter(typeof(AutoFillStrategyJsonConverter))]
public enum AutoFillStrategy
{
    ContentDefault,
    RulesDefault,
    PartyScaling,
    SeededChoice,
    PolicyFallback,
}

/// <summary>Blueprint wire strings for <see cref="AutoFillStrategy"/> (`content-default`, ...).</summary>
public sealed class AutoFillStrategyJsonConverter : System.Text.Json.Serialization.JsonConverter<AutoFillStrategy>
{
    static readonly Dictionary<string, AutoFillStrategy> FromWire = new(StringComparer.Ordinal)
    {
        ["content-default"] = AutoFillStrategy.ContentDefault,
        ["rules-default"] = AutoFillStrategy.RulesDefault,
        ["party-scaling"] = AutoFillStrategy.PartyScaling,
        ["seeded-choice"] = AutoFillStrategy.SeededChoice,
        ["policy-fallback"] = AutoFillStrategy.PolicyFallback,
    };

    public override AutoFillStrategy Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        if (reader.TokenType != System.Text.Json.JsonTokenType.String)
            throw new System.Text.Json.JsonException("AutoFillStrategy must be a blueprint wire string");
        var raw = reader.GetString();
        if (raw is null || !FromWire.TryGetValue(raw, out var strategy))
            throw new System.Text.Json.JsonException($"Unknown AutoFillStrategy \"{raw}\"");
        return strategy;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, AutoFillStrategy value, System.Text.Json.JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            AutoFillStrategy.ContentDefault => "content-default",
            AutoFillStrategy.RulesDefault => "rules-default",
            AutoFillStrategy.PartyScaling => "party-scaling",
            AutoFillStrategy.SeededChoice => "seeded-choice",
            _ => "policy-fallback",
        });
}

/// <summary>How a missing value was filled by a resolver; the value stays in the resolved object.</summary>
public sealed record AutoFilledField(
    string Path,
    AutoFillStrategy Strategy,
    ContentRef? SourceRef = null,
    string? Digest = null);

/// <summary>Position on the source map (map-native coordinates).</summary>
public readonly record struct GridPosition(int X, int Y, int? Z = null);

/// <summary>
/// Deterministic RNG boundary (blueprint `DeterministicRandomPort`): outcome
/// derives from a server-owned seed plus stable keys; callers never supply
/// client-side seeds. Implementations are the SHA-keyed stateless family
/// (D7 ratified) for simulation gears.
/// </summary>
public interface DeterministicRandomPort
{
    /// <summary>Deterministic value in [0, 1).</summary>
    double Roll01(string @namespace, string key);
}

public enum OperationSource
{
    GmMachine,
    Event,
    Tool,
    Vcmi,
    Fixture,
}

/// <summary>Optional scope refs shared by operation/context DTOs.</summary>
public sealed record OperationScopeRefs(
    string? ChatId = null,
    string? ChatSessionId = null,
    string? CampaignId = null,
    string? MapInstanceId = null,
    string? EncounterId = null);

/// <summary>
/// Request-scoped context carried from the Director into domain/resolver
/// ports. `RequestId` is owned here (single owner); envelopes/calls/proposals
/// do not carry a second copy. Scope refs are flat on this object, matching
/// the blueprint (`OperationContext extends OperationScopeRefs`); when a
/// paired command payload also carries scope refs, a mismatch fails closed.
/// Refs and server-derived values only; no rule parameters.
/// </summary>
public sealed record OperationContext(
    string RequestId,
    OperationSource Source,
    string? ChatId = null,
    string? ChatSessionId = null,
    string? CampaignId = null,
    string? MapInstanceId = null,
    string? EncounterId = null,
    string? SeedRef = null);
