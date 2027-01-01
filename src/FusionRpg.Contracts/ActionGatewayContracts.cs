namespace FusionRpg.Contracts;

/// <summary>
/// Closed action registry names (blueprint `ActionArgsMap` keys), ported
/// verbatim. The enum is the registry: adding an action means adding a name
/// here plus its args/result pair below — never a stringly-typed bypass.
/// </summary>
public enum ActionName
{
    CreateCharacter,
    AllocateCharacterAttribute,
    AttachCharacter,
    ManageParty,
    CreateWorldPreset,
    RequestEncounter,
    EndEncounter,
    ApplyCombatResult,
    ApplyRewards,
    ApplyMapOutcome,
    ProposeWorldPatch,
    ProposeDefeatOutcome,
}

public static class ActionNames
{
    public static string Of(ActionName action) => action switch
    {
        ActionName.CreateCharacter => "create_character",
        ActionName.AllocateCharacterAttribute => "allocate_character_attribute",
        ActionName.AttachCharacter => "attach_character",
        ActionName.ManageParty => "manage_party",
        ActionName.CreateWorldPreset => "create_world_preset",
        ActionName.RequestEncounter => "request_encounter",
        ActionName.EndEncounter => "end_encounter",
        ActionName.ApplyCombatResult => "apply_combat_result",
        ActionName.ApplyRewards => "apply_rewards",
        ActionName.ApplyMapOutcome => "apply_map_outcome",
        ActionName.ProposeWorldPatch => "propose_world_patch",
        _ => "propose_defeat_outcome",
    };

    public static bool TryParse(string? raw, out ActionName action)
    {
        action = raw switch
        {
            "create_character" => ActionName.CreateCharacter,
            "allocate_character_attribute" => ActionName.AllocateCharacterAttribute,
            "attach_character" => ActionName.AttachCharacter,
            "manage_party" => ActionName.ManageParty,
            "create_world_preset" => ActionName.CreateWorldPreset,
            "request_encounter" => ActionName.RequestEncounter,
            "end_encounter" => ActionName.EndEncounter,
            "apply_combat_result" => ActionName.ApplyCombatResult,
            "apply_rewards" => ActionName.ApplyRewards,
            "apply_map_outcome" => ActionName.ApplyMapOutcome,
            "propose_world_patch" => ActionName.ProposeWorldPatch,
            "propose_defeat_outcome" => ActionName.ProposeDefeatOutcome,
            _ => default,
        };
        return raw is not null && Enum.IsDefined(action) && Of(action) == raw;
    }
}

/// <summary>
/// Deferred registry entries: the action name exists (so the closed registry
/// compiles whole) but its domain port lands in the named wave. The gateway
/// refuses these by name — never a silent no-op success.
/// </summary>
public static class DeferredActions
{
    public static string? OwnerWaveOf(ActionName action) => null;
}

/// <summary>
/// Single typed action proposal (blueprint `ActionProposal<K>`): one payload
/// per registered action name. The payload type must match the result type's
/// registry partner (see <see cref="ActionProposal{TArgs,TResult}"/>).
/// </summary>
public abstract record ActionProposalBase
{
    public string ProposalId { get; init; } = "";
    public abstract ActionName Action { get; }
    public OperationSource Source { get; init; }
    public IReadOnlyList<ContentRef>? ContentRefs { get; init; }
    public long? ExpectedRevision { get; init; }
}

public sealed record ActionProposal<TArgs, TResult>(ActionName action) : ActionProposalBase
{
    public override ActionName Action { get; } = action;
    public TArgs? Payload { get; init; }
}

/// <summary>Gateway execution context (blueprint `ActionGatewayContext`): scope derives from OperationContext only.</summary>
public sealed record ActionGatewayContext(
    string RequestId,
    string? ChatId = null,
    string? ChatSessionId = null,
    string? CampaignId = null,
    string? MapInstanceId = null,
    string? EncounterId = null,
    string? SeedRef = null)
{
    public OperationContext ToOperationContext(OperationSource source) => new(
        RequestId,
        source,
        ChatId,
        ChatSessionId,
        CampaignId,
        MapInstanceId,
        EncounterId,
        SeedRef);
}

/// <summary>
/// Single execution boundary for proposals crossing into canonical domains
/// (blueprint `ActionGatewayPort`): validates and maps each action to its
/// domain command port; results are the domain's MutationResult unchanged.
/// </summary>
public interface ActionGatewayPort
{
    Task<MutationResult<TResult>> ExecuteAsync<TArgs, TResult>(ActionProposal<TArgs, TResult> proposal, ActionGatewayContext context);
}
