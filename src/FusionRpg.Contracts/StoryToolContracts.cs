namespace FusionRpg.Contracts;

/// <summary>
/// Story-tool contracts (blueprint `tools.ts`): high-level intent only.
/// Rule parameters, stats, threat/XP/loot values and seeds are resolved
/// server-side — never supplied by the model. Read tools take no scope IDs:
/// the host derives scope from <see cref="ToolExecutionContext"/>.
/// </summary>
public abstract record StoryToolArgs;

public sealed record ManagePartyToolArgs(string Action, string? Member = null, int? Slot = null) : StoryToolArgs;

public sealed record ProposeEncounterToolArgs(string? Intent = null, string? Hint = null) : StoryToolArgs;

public sealed record GetFsmSnapshotToolArgs : StoryToolArgs;
public sealed record GetPartyToolArgs : StoryToolArgs;
public sealed record GetMapKnowledgeToolArgs : StoryToolArgs;

public sealed record GetCharacterProjectionToolArgs(string? CharacterId = null) : StoryToolArgs;

public sealed record AllocateAttributeToolArgs(
    string? CharacterId,
    string AttributeId,
    int Points,
    int? ExpectedRevision = null) : StoryToolArgs;

/// <summary>Blueprint tools.ts create_character args (CharacterCreationPreset fields).</summary>
public sealed record CreateCharacterToolArgs(
    string? Name = null,
    string? DisplayName = null,
    string? Concept = null,
    string? AncestryHint = null,
    string? ClassHint = null,
    string? Tone = null) : StoryToolArgs;

public sealed record GetStoryEventArgs(string EventId) : StoryToolArgs;

public sealed record ListEventDefinitionsArgs(string? PresetId = null) : StoryToolArgs;

public sealed record ProposeEventTriggerArgs(string EventId, string? TriggerId = null) : StoryToolArgs;

[System.Text.Json.Serialization.JsonConverter(typeof(DefeatOutcomeJsonConverter))]
public enum DefeatOutcome { RespawnHero, SuspendMap, EndSession }

/// <summary>Blueprint wire strings respawn_hero|suspend_map|end_session (blueprint tools.ts).</summary>
public sealed class DefeatOutcomeJsonConverter : System.Text.Json.Serialization.JsonConverter<DefeatOutcome>
{
    public override DefeatOutcome Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        if (reader.TokenType != System.Text.Json.JsonTokenType.String) throw new System.Text.Json.JsonException("DefeatOutcome must be a string");
        var raw = reader.GetString()?.Trim().ToLowerInvariant();
        return raw switch
        {
            "respawn_hero" or "respawnhero" => DefeatOutcome.RespawnHero,
            "suspend_map" or "suspendmap" => DefeatOutcome.SuspendMap,
            "end_session" or "endsession" => DefeatOutcome.EndSession,
            _ => throw new System.Text.Json.JsonException($"DefeatOutcome \"{reader.GetString()}\" must be respawn_hero|suspend_map|end_session"),
        };
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, DefeatOutcome value, System.Text.Json.JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            DefeatOutcome.RespawnHero => "respawn_hero",
            DefeatOutcome.SuspendMap => "suspend_map",
            _ => "end_session",
        });
}

public sealed record ProposeDefeatOutcomeArgs(string DefeatEventId, DefeatOutcome Outcome, string? Reason = null) : StoryToolArgs;

/// <summary>Blueprint ProposeWorldPatchArgs: closed authoring ops; scope is host-derived.</summary>
public sealed record ProposeWorldPatchToolArgs(System.Text.Json.Nodes.JsonNode? Ops = null) : StoryToolArgs;

/// <summary>World-preset creation tool args (blueprint `create_world_preset: WorldPreset`).</summary>
public sealed record CreateWorldPresetToolArgs(WorldPreset Preset) : StoryToolArgs;

/// <summary>Content listing tool args (blueprint `list_content_options: ContentListQuery`).</summary>
public sealed record ListContentOptionsToolArgs(ContentListQuery Query) : StoryToolArgs;

public sealed record StoryToolCall(string ToolName, StoryToolArgs Args);

/// <summary>Host-derived execution scope (blueprint `ToolExecutionContext`): payloads never carry scope.</summary>
public sealed record ToolExecutionContext(
    string RequestId,
    OperationSource Source,
    string? ChatId = null,
    string? ChatSessionId = null,
    string? CampaignId = null,
    string? MapInstanceId = null,
    string? EncounterId = null,
    string? SeedRef = null)
{
    public ActionGatewayContext ToGatewayContext() => new(
        RequestId, ChatId, ChatSessionId, CampaignId, MapInstanceId, EncounterId, SeedRef);
}

/// <summary>
/// Tool execution result (blueprint `StoryToolCallResult`): a read value, a
/// gateway receipt for a propose, or a named refusal.
/// </summary>
public abstract record StoryToolCallResult
{
    public sealed record Value(System.Text.Json.Nodes.JsonNode? Payload) : StoryToolCallResult;
    public sealed record Proposed(ReceiptRef Receipt) : StoryToolCallResult;
    public sealed record Refused(Refusal Refusal) : StoryToolCallResult;
}

/// <summary>LLM-facing tool boundary: propose-only writes, reads via host scope.</summary>
public interface StoryToolGatewayPort
{
    Task<StoryToolCallResult> ExecuteAsync(StoryToolCall call, ToolExecutionContext context);
}
