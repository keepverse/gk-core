using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>Parsed map observation (blueprint `ParsedObservation`).</summary>
public sealed record ParsedObservation(
    string? MapRef = null,
    string? SourceObjectRef = null,
    string? MonsterId = null,
    string? BiomeHint = null,
    string? ZoneHint = null,
    IReadOnlyList<string>? TerrainTags = null);

/// <summary>Validated encounter request (blueprint `ParsedEncounterRequest`).</summary>
public sealed record ParsedEncounterRequest(
    string RequestId,
    string SourceKind,
    string FsmCampaignId,
    string PartyId,
    IReadOnlyList<string> ActiveCharacterIds,
    bool HadMapObservation,
    string? SourceRef = null,
    string? SourceObjectRef = null,
    string? SeedRef = null,
    string? Intent = null,
    string? BiomeHint = null,
    string? ZoneHint = null,
    DangerTier? DangerTierHint = null,
    string? EngineHint = null,
    JsonNode? DefinitionRefRaw = null,
    string? DefinitionHint = null,
    int? PartyLevel = null,
    ParsedObservation? Observation = null,
    IReadOnlyList<ContentPackPin>? ContentPackPins = null);

/// <summary>
/// Encounter request validation/extraction (blueprint `encounter-request.ts`
/// adapted to the typed contract request).
/// </summary>
public static class EncounterRequestParser
{
    public static readonly IReadOnlyList<string> SourceKinds =
        new[] { "map_instance", "event_trigger", "visual_novel", "chat_session", "standalone" };

    static ReadResult<ParsedEncounterRequest> Refuse(string code, string message, Dictionary<string, JsonNode?>? details = null) =>
        ReadResult<ParsedEncounterRequest>.Refused(new Refusal(code, message, details));

    public static LevelRange? ParseLevelRange(JsonNode? node)
    {
        if (node is not JsonObject obj) return null;
        var min = ContentGuards.FiniteNumber(obj["min"]);
        var max = ContentGuards.FiniteNumber(obj["max"]);
        if (min is null || max is null || min < 1 || max < 1
            || min.Value != Math.Truncate(min.Value) || max.Value != Math.Truncate(max.Value) || min > max)
        {
            return null;
        }
        return new LevelRange((int)min.Value, (int)max.Value);
    }

    public static ReadResult<ParsedEncounterRequest> ParseEncounterRequest(ForgeEncounterResolutionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.RequestId))
            return Refuse("invalid_encounter_request", "EncounterResolutionRequest.requestId is required.");
        if (!SourceKinds.Contains(request.SourceKind, StringComparer.Ordinal))
        {
            return Refuse("invalid_encounter_request",
                $"EncounterResolutionRequest.sourceKind must be one of {string.Join(", ", SourceKinds)}.");
        }
        if (string.IsNullOrWhiteSpace(request.FsmSnapshot.CampaignId))
        {
            return Refuse("invalid_encounter_request",
                "EncounterResolutionRequest.fsmSnapshot must be a FsmSnapshot with a non-empty campaignId.");
        }
        if (request.SeedRef is not null && string.IsNullOrWhiteSpace(request.SeedRef))
            return Refuse("invalid_seed_ref", "EncounterResolutionRequest.seedRef must be a non-empty string.");

        var partyId = string.IsNullOrWhiteSpace(request.Party.PartyId) ? "party:unknown" : request.Party.PartyId;
        var activeCharacterIds = new List<string>();
        foreach (var member in request.Party.Members)
        {
            if (!member.Active) continue;
            if (string.IsNullOrWhiteSpace(member.CharacterId))
                return Refuse("invalid_encounter_request", "Each active party member must have a non-empty characterId.");
            if (!activeCharacterIds.Contains(member.CharacterId)) activeCharacterIds.Add(member.CharacterId);
        }
        if (activeCharacterIds.Count == 0)
        {
            return Refuse("no_active_party_members",
                $"Party \"{partyId}\" has no active members; activate at least one party member before resolving an encounter.",
                new Dictionary<string, JsonNode?> { ["partyId"] = JsonValue.Create(partyId) });
        }

        if (request.PartyLevel is < 1)
            return Refuse("invalid_party_level", "partyLevel must be a positive integer when provided.");

        var hints = request.Hints;
        if (hints?.Intent is not null && !ContentVocab.IsEncounterIntent(hints.Intent))
        {
            return Refuse("invalid_encounter_intent",
                $"Encounter intent \"{hints.Intent}\" must be hunt, travel, ambush or story.");
        }
        if (hints?.DangerTierHint is not null && DangerTiers.NameOf(hints.DangerTierHint.Value) is null)
        {
            return Refuse("invalid_danger_tier",
                $"dangerTierHint \"{hints.DangerTierHint}\" is not a valid danger tier.");
        }
        var engineHint = hints?.EngineHint ?? request.EngineHint;
        if (engineHint is not null && !ContentVocab.IsEncounterEngine(engineHint))
            return Refuse("invalid_engine_hint", "engineHint must be rpg or vcmi when provided.");
        if (request.DefinitionHint is not null && string.IsNullOrWhiteSpace(request.DefinitionHint))
            return Refuse("invalid_encounter_definition", "definitionHint must be a non-empty string when provided.");

        ParsedObservation? observation = null;
        var hadMapObservation = request.MapObservation is not null;
        if (request.MapObservation is { } obs)
        {
            // Missing mapRef auto-fills downstream (policy-fallback audit), matching
            // blueprint encounter-request tolerance for partial observations.
            if (!string.IsNullOrWhiteSpace(obs.Source) && obs.Source is not ("vcmi" or "content" or "fixture"))
            {
                return Refuse("invalid_map_observation", "mapObservation.source must be vcmi, content or fixture.");
            }
            var so = obs.SourceObject;
            var terrain = obs.Terrain;
            observation = new ParsedObservation(
                MapRef: string.IsNullOrWhiteSpace(obs.MapRef) ? null : obs.MapRef,
                SourceObjectRef: string.IsNullOrWhiteSpace(so?.ObjectRef) ? null : so!.ObjectRef,
                MonsterId: string.IsNullOrWhiteSpace(so?.MonsterId) ? null : so!.MonsterId,
                BiomeHint: (string.IsNullOrWhiteSpace(so?.BiomeHint) ? null : so!.BiomeHint)
                    ?? (string.IsNullOrWhiteSpace(terrain?.BiomeHint) ? null : terrain!.BiomeHint),
                ZoneHint: string.IsNullOrWhiteSpace(so?.ZoneHint) ? null : so!.ZoneHint,
                TerrainTags: terrain?.Tags);
        }

        return ReadResult<ParsedEncounterRequest>.Success(new ParsedEncounterRequest(
            request.RequestId,
            request.SourceKind,
            request.FsmSnapshot.CampaignId,
            partyId,
            activeCharacterIds,
            hadMapObservation,
            SourceRef: string.IsNullOrWhiteSpace(request.SourceRef) ? null : request.SourceRef,
            SourceObjectRef: string.IsNullOrWhiteSpace(request.SourceObjectRef) ? null : request.SourceObjectRef,
            SeedRef: string.IsNullOrWhiteSpace(request.SeedRef) ? null : request.SeedRef,
            Intent: hints?.Intent,
            BiomeHint: string.IsNullOrWhiteSpace(hints?.BiomeHint) ? null : hints!.BiomeHint,
            ZoneHint: string.IsNullOrWhiteSpace(hints?.ZoneHint) ? null : hints!.ZoneHint,
            DangerTierHint: hints?.DangerTierHint,
            EngineHint: engineHint,
            DefinitionRefRaw: request.DefinitionRef is null ? null : RefNode(request.DefinitionRef),
            DefinitionHint: string.IsNullOrWhiteSpace(request.DefinitionHint) ? null : request.DefinitionHint,
            PartyLevel: request.PartyLevel,
            Observation: observation,
            ContentPackPins: request.ContentPackPins));
    }

    static JsonObject RefNode(ContentRef r)
    {
        var node = new JsonObject { ["kind"] = r.Kind, ["id"] = r.Id, ["version"] = r.Version };
        if (r.Digest is not null) node["digest"] = r.Digest;
        return node;
    }
}
