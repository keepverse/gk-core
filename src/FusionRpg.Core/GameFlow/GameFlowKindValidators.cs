using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.GameFlow;

/// <summary>
/// Kind payload validators, ported 1:1 from blueprint `kinds.ts`
/// (issue strings preserved verbatim; `clock.minutes` becomes `clock.turn`
/// under D1(a)). These run inside the W2 DataKernel at commit time.
/// </summary>
public static class GameFlowKindValidators
{
    static bool NonEmpty(string? value) => !string.IsNullOrWhiteSpace(value);
    static bool OptionalString(string? value) => value is null || value.GetType() == typeof(string);
    static bool IsRecord(JsonNode? node) => node is JsonObject;

    public static IReadOnlyList<string> ValidateCampaign(JsonNode? data)
    {
        if (data is not JsonObject obj) return new[] { "campaign payload must be an object" };
        var issues = new List<string>();
        if (!NonEmpty(Str(obj, "id"))) issues.Add("id must be a non-empty string");
        if (Str(obj, "state") is not ("created" or "active" or "suspended" or "ended"))
            issues.Add("state must be created|active|suspended|ended");
        if (!OptionalString(StrOrNull(obj, "title"))) issues.Add("title must be a string when provided");
        if (obj["clock"] is not null)
        {
            if (obj["clock"] is not JsonObject clock) issues.Add("clock must be an object when provided");
            else if (SimulationSnapshotKind.AsInteger(clock["turn"]) is null || SimulationSnapshotKind.AsInteger(clock["turn"]) < 0)
                issues.Add("clock.turn must be an integer >= 0");
        }
        return issues;
    }

    public static IReadOnlyList<string> ValidateChatSession(JsonNode? data)
    {
        if (data is not JsonObject obj) return new[] { "chatSession payload must be an object" };
        var issues = new List<string>();
        if (!NonEmpty(Str(obj, "id"))) issues.Add("id must be a non-empty string");
        if (!NonEmpty(Str(obj, "campaignId"))) issues.Add("campaignId must be a non-empty string");
        if (Str(obj, "state") is not ("in_story" or "handoff_pending" or "suspended_while_map_active" or "closed"))
            issues.Add("state must be in_story|handoff_pending|suspended_while_map_active|closed");
        if (obj["chatRef"] is not JsonObject chatRef || !NonEmpty(Str(chatRef, "chatId")))
            issues.Add("chatRef.chatId must be a non-empty string");
        else if (!OptionalString(StrOrNull(chatRef, "branchId")))
            issues.Add("chatRef.branchId must be a string when provided");
        if (obj["characterIds"] is not JsonArray ids || ids.Any(id => !NonEmpty(id?.GetValue<string>())))
            issues.Add("characterIds must be an array of non-empty strings");
        else if (ids.Select(id => id!.GetValue<string>()).Distinct(StringComparer.Ordinal).Count() != ids.Count)
            issues.Add("characterIds must not contain duplicates");
        if (obj["activeMapInstanceId"] is not null && !NonEmpty(obj["activeMapInstanceId"]!.GetValue<string>()))
            issues.Add("activeMapInstanceId must be null or a non-empty string");
        return issues;
    }

    public static IReadOnlyList<string> ValidateMapInstance(JsonNode? data)
    {
        if (data is not JsonObject obj) return new[] { "mapInstance payload must be an object" };
        var issues = new List<string>();
        if (!NonEmpty(Str(obj, "id"))) issues.Add("id must be a non-empty string");
        if (!NonEmpty(Str(obj, "campaignId"))) issues.Add("campaignId must be a non-empty string");
        if (Str(obj, "state") is not ("defined" or "preparing" or "running_vcmi" or "suspended" or "completed" or "abandoned"))
            issues.Add("state must be defined|preparing|running_vcmi|suspended|completed|abandoned");
        if (!NonEmpty(Str(obj, "mapRef"))) issues.Add("mapRef must be a non-empty string");
        foreach (var field in new[] { "worldRef", "saveRef", "heroTemplateRef" })
            if (!OptionalString(StrOrNull(obj, field))) issues.Add($"{field} must be a string when provided");
        if (obj["runtime"] is not null)
        {
            if (obj["runtime"] is not JsonObject runtime)
                issues.Add("runtime must be an object when provided");
            else
            {
                if (!NonEmpty(Str(runtime, "sessionId"))) issues.Add("runtime.sessionId must be a non-empty string");
                if (runtime["pid"] is not null && (SimulationSnapshotKind.AsInteger(runtime["pid"]) is null || SimulationSnapshotKind.AsInteger(runtime["pid"]) < 0))
                    issues.Add("runtime.pid must be an integer >= 0 when provided");
                if (!OptionalString(StrOrNull(runtime, "startedAt")))
                    issues.Add("runtime.startedAt must be a string when provided");
                if (!NonEmpty(Str(runtime, "heartbeatAt"))) issues.Add("runtime.heartbeatAt must be a non-empty string");
            }
        }
        return issues;
    }

    public static IReadOnlyList<string> ValidateWorldMap(JsonNode? data)
    {
        if (data is not JsonObject obj) return new[] { "worldMap payload must be an object" };
        var issues = new List<string>();
        if (!NonEmpty(Str(obj, "id"))) issues.Add("id must be a non-empty string");
        if (!NonEmpty(Str(obj, "campaignId"))) issues.Add("campaignId must be a non-empty string");
        if (!NonEmpty(Str(obj, "chatSessionId"))) issues.Add("chatSessionId must be a non-empty string");
        if (!NonEmpty(Str(obj, "source"))) issues.Add("source must be a non-empty string");
        if (obj["sourceRevision"] is not null && (SimulationSnapshotKind.AsInteger(obj["sourceRevision"]) is null || SimulationSnapshotKind.AsInteger(obj["sourceRevision"]) < 0))
            issues.Add("sourceRevision must be an integer >= 0 when provided");
        if (!OptionalString(StrOrNull(obj, "syncedAt"))) issues.Add("syncedAt must be a string when provided");
        if (!NonEmpty(Str(obj, "startingNodeId"))) issues.Add("startingNodeId must be a non-empty string");
        if (!NonEmpty(Str(obj, "currentNodeId"))) issues.Add("currentNodeId must be a non-empty string");
        if (obj["nodes"] is not JsonArray nodes || nodes.Count == 0)
        {
            issues.Add("nodes must be a non-empty array");
        }
        else
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < nodes.Count; index++)
            {
                if (nodes[index] is not JsonObject node) { issues.Add($"nodes[{index}] must be an object"); continue; }
                if (!NonEmpty(Str(node, "id"))) { issues.Add($"nodes[{index}].id must be a non-empty string"); continue; }
                if (!ids.Add(Str(node, "id")!)) issues.Add($"nodes[{index}].id must be unique");
                foreach (var field in new[] { "name", "kind", "parentId" })
                    if (!OptionalString(StrOrNull(node, field))) issues.Add($"nodes[{index}].{field} must be a string when provided");
                if (node["links"] is not null)
                {
                    if (node["links"] is not JsonArray links || links.Any(l => !NonEmpty(l?.GetValue<string>())))
                        issues.Add($"nodes[{index}].links must be an array of non-empty strings");
                    else if (links.Select(l => l!.GetValue<string>()).Distinct(StringComparer.Ordinal).Count() != links.Count)
                        issues.Add($"nodes[{index}].links must not contain duplicates");
                }
            }
            if (NonEmpty(Str(obj, "startingNodeId")) && !ids.Contains(Str(obj, "startingNodeId")))
                issues.Add("startingNodeId must reference a node");
            if (NonEmpty(Str(obj, "currentNodeId")) && !ids.Contains(Str(obj, "currentNodeId")))
                issues.Add("currentNodeId must reference a node");
        }
        return issues;
    }

    public static IReadOnlyList<string> ValidateAuthorityBinding(JsonNode? data)
    {
        if (data is not JsonObject obj) return new[] { "authorityBinding payload must be an object" };
        var issues = new List<string>();
        if (!NonEmpty(Str(obj, "chatSessionId"))) issues.Add("chatSessionId must be a non-empty string");
        if (obj["holder"] is not JsonObject holder || Str(holder, "kind") is not ("marinara" or "mapInstance" or "encounter" or "suspended" or "none"))
            issues.Add("holder.kind must be marinara|mapInstance|encounter|suspended|none");
        else if (Str(holder, "kind") == "mapInstance" && !NonEmpty(Str(holder, "mapInstanceId")))
            issues.Add("holder.mapInstanceId must be a non-empty string for mapInstance");
        else if (Str(holder, "kind") == "encounter" && !NonEmpty(Str(holder, "encounterId")))
            issues.Add("holder.encounterId must be a non-empty string for encounter");
        return issues;
    }

    public static IReadOnlyList<string> ValidateParty(JsonNode? data)
    {
        if (data is not JsonObject obj) return new[] { "party payload must be an object" };
        var issues = new List<string>();
        if (!NonEmpty(Str(obj, "id"))) issues.Add("id must be a non-empty string");
        if (!NonEmpty(Str(obj, "campaignId"))) issues.Add("campaignId must be a non-empty string");
        if (!OptionalString(StrOrNull(obj, "chatSessionId"))) issues.Add("chatSessionId must be a string when provided");
        if (SimulationSnapshotKind.AsInteger(obj["revision"]) is null || SimulationSnapshotKind.AsInteger(obj["revision"]) < 1)
            issues.Add("revision must be an integer >= 1");
        if (!OptionalString(StrOrNull(obj, "leaderCharacterId"))) issues.Add("leaderCharacterId must be a string when provided");
        if (obj["members"] is not JsonArray members)
        {
            issues.Add("members must be an array");
        }
        else
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < members.Count; index++)
            {
                if (members[index] is not JsonObject member) { issues.Add($"members[{index}] must be an object"); continue; }
                var characterId = Str(member, "characterId");
                if (!NonEmpty(characterId)) issues.Add($"members[{index}].characterId must be a non-empty string");
                else if (!ids.Add(characterId!)) issues.Add($"members[{index}].characterId must be unique");
                if (Str(member, "role") is not ("protagonist" or "companion" or "npcAlly"))
                    issues.Add($"members[{index}].role must be protagonist|companion|npcAlly");
                if (member["active"]?.GetValueKindPublic() != System.Text.Json.JsonValueKind.True
                    && member["active"]?.GetValueKindPublic() != System.Text.Json.JsonValueKind.False)
                    issues.Add($"members[{index}].active must be boolean");
                if (Str(member, "control") is not ("player" or "ai"))
                    issues.Add($"members[{index}].control must be player|ai");
                if (Str(member, "status") is not ("available" or "resting" or "downed" or "unavailable"))
                    issues.Add($"members[{index}].status must be available|resting|downed|unavailable");
            }
            if (NonEmpty(Str(obj, "leaderCharacterId")) && !ids.Contains(Str(obj, "leaderCharacterId")))
                issues.Add("leaderCharacterId must reference a party member");
            if (obj["formationSlots"] is not null)
            {
                if (obj["formationSlots"] is not JsonArray slots || slots.Count > 12)
                {
                    issues.Add("formationSlots must be an array of at most 12 entries");
                }
                else
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    for (var index = 0; index < slots.Count; index++)
                    {
                        var slot = slots[index];
                        if (slot is null) continue;
                        var slotId = slot.GetValue<string>();
                        if (!NonEmpty(slotId)) issues.Add($"formationSlots[{index}] must be a member id or null");
                        else if (!seen.Add(slotId)) issues.Add($"formationSlots[{index}] must be unique");
                        if (NonEmpty(slotId) && !ids.Contains(slotId)) issues.Add($"formationSlots[{index}] must reference a party member");
                    }
                }
            }
        }
        return issues;
    }

    public static IReadOnlyList<string> ValidateEncounter(JsonNode? data)
    {
        if (data is not JsonObject obj) return new[] { "encounter payload must be an object" };
        var issues = new List<string>();
        if (!NonEmpty(Str(obj, "id"))) issues.Add("id must be a non-empty string");
        if (!NonEmpty(Str(obj, "campaignId"))) issues.Add("campaignId must be a non-empty string");
        if (!NonEmpty(Str(obj, "chatSessionId"))) issues.Add("chatSessionId must be a non-empty string");
        if (!OptionalString(StrOrNull(obj, "mapInstanceId"))) issues.Add("mapInstanceId must be a string when provided");
        if (Str(obj, "sourceKind") is not ("visual_novel" or "event_trigger" or "map_instance" or "chat_session" or "standalone"))
            issues.Add("sourceKind must be visual_novel|event_trigger|map_instance|chat_session|standalone");
        if (!OptionalString(StrOrNull(obj, "sourceRef"))) issues.Add("sourceRef must be a string when provided");
        if (Str(obj, "state") is not ("active" or "ended" or "abandoned"))
            issues.Add("state must be active|ended|abandoned");
        if (obj["returnHolder"] is not JsonObject holder || Str(holder, "kind") is not ("marinara" or "mapInstance"))
        {
            issues.Add("returnHolder.kind must be marinara|mapInstance");
        }
        else if (Str(holder, "kind") == "mapInstance")
        {
            if (!NonEmpty(Str(holder, "mapInstanceId")))
                issues.Add("returnHolder.mapInstanceId must be a non-empty string for mapInstance");
            if (!NonEmpty(Str(obj, "mapInstanceId")))
                issues.Add("mapInstanceId must be a non-empty string for mapInstance returnHolder");
            else if (Str(holder, "mapInstanceId") is not null && Str(obj, "mapInstanceId") != Str(holder, "mapInstanceId"))
                issues.Add("mapInstanceId must equal returnHolder.mapInstanceId");
            if (Str(obj, "sourceKind") != "map_instance")
                issues.Add("sourceKind must be map_instance when returnHolder is mapInstance");
        }
        else
        {
            if (obj["mapInstanceId"] is not null)
                issues.Add("mapInstanceId must be absent when returnHolder is marinara");
            if (Str(obj, "sourceKind") == "map_instance")
                issues.Add("sourceKind must not be map_instance when returnHolder is marinara");
        }
        if (!OptionalString(StrOrNull(obj, "specDigest"))) issues.Add("specDigest must be a string when provided");
        if (!OptionalString(StrOrNull(obj, "resultRef"))) issues.Add("resultRef must be a string when provided");
        return issues;
    }

    static string? Str(JsonObject node, string field) => node[field]?.GetValue<string>();
    static string? StrOrNull(JsonObject node, string field) => node[field] is null ? null : node[field]!.GetValue<string>();
}

internal static class JsonValueKindCompat
{
    public static System.Text.Json.JsonValueKind GetValueKindPublic(this System.Text.Json.Nodes.JsonNode? node) =>
        FusionRpg.Contracts.CanonicalJson.KindOfPublic(node);
}
