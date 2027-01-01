using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Content;
using FusionRpg.Core.GameFlow;
using FusionRpg.Data;
using FusionRpg.Data.Kernel;

namespace FusionRpg.Server;

/// <summary>
/// W10 host adapter over the canonical creation/sheet owners: resolves the
/// canonical character creation plan through CharacterCreationEngine/CharacterPresetHub,
/// materializes it through the single canonical RpgStore.CreateUnifiedCharacter
/// (idempotent by requestId), reads a bounded character projection, and applies
/// canonical absolute-attribute sheet allocation through the store CAS.
/// </summary>
public sealed class CharacterGatewayService : CharacterCreationCommandPort, CharacterProjectionReadPort, CharacterSheetCommandPort, CharacterSheetHistoryReadPort, CharacterInventoryReadPort
{
    readonly RpgStore _store;
    readonly GameFlowStore? _flow;
    readonly long? _defaultPlayerId;
    readonly CharacterProvenanceStorePort? _provenance;
    readonly CharacterCarriedInventoryStore? _inventory;

    public CharacterGatewayService(
        RpgStore store, GameFlowStore? flow = null, long? defaultPlayerId = null,
        CharacterProvenanceStorePort? provenance = null, CharacterCarriedInventoryStore? inventory = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _flow = flow;
        _defaultPlayerId = defaultPlayerId;
        _provenance = provenance;
        _inventory = inventory;
    }

    static Refusal Refuse(string code, string message) => new(code, message);

    public Task<MutationResult<CreatedCharacterView>> CreateCharacterAsync(
        ResolvedCharacterPreset preset, OperationContext context) =>
        CreateCharacterCoreAsync(new CreateCharacterArgs(preset), context);

    public Task<MutationResult<CreatedCharacterView>> CreateCharacterAsync(
        CreateCharacterArgs args, OperationContext context)
    {
        if (args is null)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("invalid_request", "create_character requires args")));
        return CreateCharacterCoreAsync(args, context);
    }

    Task<MutationResult<CreatedCharacterView>> CreateCharacterCoreAsync(
        CreateCharacterArgs args, OperationContext context)
    {
        var preset = args.Preset;
        if (preset is null)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("invalid_request", "create_character requires a resolved preset")));
        var displayName = (preset.DisplayName ?? "").Trim();
        if (displayName.Length == 0)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("invalid_name", "character displayName is required")));
        if (displayName.Length > 80)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("invalid_name", "displayName must be at most 80 characters")));
        JsonObject? startingGearResolution = null;
        var gearGrants = new List<(string ItemId, int Quantity, ContentRef? ItemRef)>();
        JsonObject? sheetEnvelope = null;
        JsonObject? itemBook = null;
        if (args.RulesetDefinition is JsonObject definition)
        {
            var definitionIssues = RulesetContentCore.ValidateDefinition(definition);
            if (definitionIssues.Count > 0)
                return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                    Refuse("invalid_payload", "ruleset definition invalid: " + definitionIssues.ToJsonString())));
            itemBook = args.ItemBookCatalog is null
                ? RulesetContentCore.BuildItemBook(definition["items"])
                : RulesetContentCore.BuildItemBook(args.ItemBookCatalog);
            sheetEnvelope = RulesetContentCore.CreateSheetEnvelope(definition, null);
            if (sheetEnvelope is null || RulesetContentCore.ReadSheetEnvelope(definition, sheetEnvelope) is null)
                return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                    Refuse("invalid_payload", "ruleset sheet envelope cannot be created")));
            if (args.StartingGear is not null)
            {
                if (_inventory is null)
                    return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                        Refuse("domain_port_unavailable", "carried inventory store is required to grant starting gear")));
                var resolved = RulesetContentCore.ResolveStartingGear(definition, itemBook, args.StartingGear);
                if (!(resolved["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var gearOk) && gearOk))
                {
                    var reason = resolved["reason"] is JsonValue rv && rv.TryGetValue<string>(out var rs) ? rs : "invalid_payload";
                    var detail = resolved["detail"] is JsonValue dv && dv.TryGetValue<string>(out var ds) ? ds : "starting gear refused";
                    return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(Refuse(reason, detail)));
                }
                startingGearResolution = resolved;
                if (resolved["adds"] is JsonArray resolvedAdds)
                    foreach (var addNode in resolvedAdds.OfType<JsonObject>())
                    {
                        var itemId = addNode["item"] is JsonValue iv && iv.TryGetValue<string>(out var iid) ? iid
                            : (addNode["name"] is JsonValue nv && nv.TryGetValue<string>(out var nm) ? nm : "");
                        var count = addNode["count"] is JsonValue qv && qv.TryGetValue<double>(out var qd) ? (int)Math.Max(1, qd) : 1;
                        if (addNode.ContainsKey("rolled")) continue;
                        if (itemId.Trim().Length == 0)
                            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                                Refuse("invalid_payload", "starting gear add is missing an item id")));
                        gearGrants.Add((itemId.Trim(), count, new ContentRef("item", itemId.Trim(), "1", null)));
                    }
            }
        }
        else if (args.StartingGear is not null)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("invalid_payload", "startingGear requires rulesetDefinition")));
        if (!CharacterAttributeRulesHub.IsConfigured)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("rules_unconfigured", "character attribute rules are not configured")));
        var rules = CharacterAttributeRulesHub.Rules;
        var targetLevel = Math.Max(1, preset.Level);
        if (targetLevel > rules.NewbieLevelCap)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("invalid_level", $"level must be 1..{rules.NewbieLevelCap}")));
        var catalog = CharacterPresetHub.IsConfigured ? CharacterPresetHub.Catalog : null;
        string? presetId = null;
        if (catalog is not null)
        {
            var match = catalog.Presets.FirstOrDefault(p => p.Kind == "pc" && p.StartingLevel == targetLevel && p.Default)
                ?? catalog.Presets.FirstOrDefault(p => p.Kind == "pc" && p.StartingLevel == targetLevel);
            if (match is null)
                return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                    Refuse("unknown_preset", $"no canonical pc preset for level {targetLevel}")));
            presetId = match.PresetId;
        }
        else if (targetLevel != 1)
        {
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse("presets_unavailable", "character preset catalog is required for level > 1")));
        }
        var resolvedPlan = CharacterCreationEngine.Resolve(
            new CharacterCreationSpec(presetId, displayName, "pc", null, "plant", 0, context.RequestId),
            rules, catalog);
        if (!resolvedPlan.Accepted || resolvedPlan.Plan is null)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse(resolvedPlan.Code ?? "create_failed", resolvedPlan.Message ?? "character creation failed")));
        var plan = resolvedPlan.Plan;
        long playerId;
        try
        {
            playerId = _defaultPlayerId ?? _store.GetCurrentPlayerId();
        }
        catch
        {
            playerId = 0;
        }
        var outcome = _store.CreateUnifiedCharacter(playerId, plan, context.RequestId);
        if (!outcome.Ok || outcome.Actor is null)
            return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                Refuse(outcome.RefusalCode ?? "create_failed", outcome.RefusalMessage ?? "character creation failed")));
        var actor = outcome.Actor;
        var provenanceSnapshot = new CharacterProvenanceSnapshot(
            preset.PresetRef, preset.ContentDigest, preset.AutoFilled, preset.SelectedContentRefs);
        if (_provenance is not null)
        {
            var saved = _provenance.SaveAsync(actor.InstanceId, provenanceSnapshot, context).GetAwaiter().GetResult();
            if (!saved.Ok)
                return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                    saved.Refusal ?? Refuse("provenance_failed", "character provenance could not be persisted")));
        }
        if (gearGrants.Count > 0)
        {
            var granted = _inventory!.GrantItemsOnce(
                actor.InstanceId, $"create_character:{context.RequestId}", gearGrants, "startingGear");
            if (!granted.Ok)
                return Task.FromResult(MutationResult<CreatedCharacterView>.Refused(
                    granted.Refusal ?? Refuse("invalid_request", "starting gear grant refused")));
        }
        var view = new CreatedCharacterView(
            CharacterId: actor.InstanceId,
            DisplayName: outcome.Replayed && !string.IsNullOrWhiteSpace(actor.DisplayName) ? actor.DisplayName : displayName,
            Level: (int)Math.Max(1, actor.Level),
            PartyId: null,
            ContentRef: preset.PresetRef,
            ContentDigest: preset.ContentDigest,
            AutoFilled: preset.AutoFilled,
            SelectedContentRefs: preset.SelectedContentRefs,
            SheetEnvelope: sheetEnvelope,
            StartingGear: startingGearResolution,
            ItemBook: itemBook);
        var receipt = new ReceiptRef(
            $"rc:create_character:{actor.InstanceId}:{context.RequestId}",
            context.RequestId,
            preset.ContentDigest ?? "",
            null);
        var result = outcome.Replayed
            ? MutationResult<CreatedCharacterView>.Replayed(view, receipt)
            : MutationResult<CreatedCharacterView>.Committed(view, receipt);
        return Task.FromResult(result);
    }

    (string? ChatSessionId, Refusal? Refusal) ResolveChatSession(OperationContext context, string? queryChatId)
    {
        var sessionId = string.IsNullOrWhiteSpace(context.ChatSessionId) ? null : context.ChatSessionId!.Trim();
        var queryChat = string.IsNullOrWhiteSpace(queryChatId) ? null : queryChatId!.Trim();
        var contextChat = string.IsNullOrWhiteSpace(context.ChatId) ? null : context.ChatId!.Trim();
        if (queryChat is not null && contextChat is not null && queryChat != contextChat)
            return (null, Refuse("scope_mismatch", $"chatId \"{queryChat}\" does not match context chatId \"{contextChat}\" (fail closed)"));
        var wantedChat = queryChat ?? contextChat;
        ChatSessionNode? session = null;
        if (_flow is not null)
        {
            if (sessionId is not null)
            {
                session = _flow.GetChatSession(sessionId);
                if (session is null)
                    return (null, Refuse("chat_session_not_found", $"Chat session \"{sessionId}\" not found"));
                if (wantedChat is not null && session.ChatRef.ChatId != wantedChat)
                    return (null, Refuse("scope_mismatch", $"chatId \"{wantedChat}\" does not match chat session chatId \"{session.ChatRef.ChatId}\" (fail closed)"));
            }
            else if (wantedChat is not null)
            {
                var matches = _flow.GetState().ChatSessions.Values.Where(s => s.ChatRef.ChatId == wantedChat).ToList();
                if (matches.Count == 0)
                    return (null, Refuse("chat_session_not_found", $"No chat session for chat \"{wantedChat}\""));
                if (matches.Count > 1)
                    return (null, Refuse("scope_mismatch", $"Chat \"{wantedChat}\" belongs to multiple chat sessions (fail closed)"));
                session = matches[0];
                sessionId = session.Id;
            }
            if (session is not null && !string.IsNullOrWhiteSpace(context.CampaignId) && session.CampaignId != context.CampaignId)
                return (null, Refuse("scope_mismatch", $"context campaignId \"{context.CampaignId}\" does not match chat session campaignId \"{session.CampaignId}\" (fail closed)"));
        }
        return (sessionId, null);
    }

    bool ActorBelongsToSession(string actorId, string sessionId)
    {
        if (_flow is null) return true;
        var session = _flow.GetChatSession(sessionId);
        if (session is null) return false;
        if (session.CharacterIds.Contains(actorId)) return true;
        var party = _flow.GetPartyForChat(sessionId);
        if (party is null) return false;
        return party.LeaderCharacterId == actorId || party.Members.Any(m => m.CharacterId == actorId);
    }

    (string? ActorId, Refusal? Refusal) ResolveActorId(string? explicitId, OperationContext context, string? queryChatId)
    {
        var (sessionId, sessionRefusal) = ResolveChatSession(context, queryChatId);
        if (sessionRefusal is not null) return (null, sessionRefusal);
        var actorId = explicitId?.Trim();
        if (!string.IsNullOrEmpty(actorId))
        {
            if (_store.GetUniqueActor(actorId) is null)
                return (null, Refuse("character_not_found", $"Character \"{actorId}\" not found"));
            if (sessionId is not null && _flow is not null && !ActorBelongsToSession(actorId, sessionId))
                return (null, Refuse("scope_mismatch", $"character \"{actorId}\" is not in chat session \"{sessionId}\" (fail closed)"));
            return (actorId, null);
        }
        if (_flow is not null && !string.IsNullOrWhiteSpace(sessionId))
        {
            var party = _flow.GetPartyForChat(sessionId);
            actorId = party?.LeaderCharacterId
                ?? party?.Members.FirstOrDefault(m => m.Active)?.CharacterId
                ?? party?.Members.FirstOrDefault()?.CharacterId;
        }
        return (string.IsNullOrEmpty(actorId) ? null : actorId, null);
    }

    static CharacterSheetSummary SummaryOf(CharacterAttributeState state) =>
        new(state.Revision, new Dictionary<string, int>(state.Scores, StringComparer.Ordinal),
            state.UnspentPoints, state.HpCurrent, state.HpMax);

    public Task<ReadResult<CharacterProjectionView>> ReadCharacterProjectionAsync(
        CharacterProjectionQuery query, OperationContext context)
    {
        var (actorId, scopeRefusal) = ResolveActorId(query.CharacterId, context, query.ChatId);
        if (scopeRefusal is not null)
            return Task.FromResult(ReadResult<CharacterProjectionView>.Refused(scopeRefusal));
        if (string.IsNullOrEmpty(actorId))
            return Task.FromResult(ReadResult<CharacterProjectionView>.Refused(
                Refuse("character_not_found", "No character id or chat party member available for projection")));
        var actor = _store.GetUniqueActor(actorId);
        if (actor is null)
            return Task.FromResult(ReadResult<CharacterProjectionView>.Refused(
                Refuse("character_not_found", $"Character \"{actorId}\" not found")));
        var attrs = _store.GetUniqueActorAttributes(actorId);
        var provenance = _provenance?.ReadAsync(actorId).GetAwaiter().GetResult();
        var view = new CharacterProjectionView(
            CharacterId: actor.InstanceId,
            Revision: attrs?.Revision ?? 1,
            DisplayName: string.IsNullOrWhiteSpace(actor.DisplayName) ? actor.InstanceId : actor.DisplayName!,
            Level: (int)Math.Max(1, actor.Level),
            ContentDigest: provenance?.ContentDigest,
            AutoFilled: provenance?.AutoFilled,
            Sheet: attrs is null ? null : SummaryOf(attrs),
            SelectedContentRefs: provenance?.SelectedContentRefs,
            ContentRef: provenance?.ContentRef);
        return Task.FromResult(ReadResult<CharacterProjectionView>.Success(view));
    }

    public Task<MutationResult<CharacterSheetView>> AllocateAttributeAsync(
        AllocateCharacterAttributeArgs args, OperationContext context)
    {
        if (args is null || string.IsNullOrWhiteSpace(args.AttributeId))
            return Task.FromResult(MutationResult<CharacterSheetView>.Refused(Refuse("invalid_request", "attributeId is required")));
        var (actorId, scopeRefusal) = ResolveActorId(args.CharacterId, context, null);
        if (scopeRefusal is not null)
        {
            // Preserve the canonical store's allocation refusal code for a missing actor.
            var normalized = scopeRefusal.Code == "character_not_found"
                ? Refuse("not_found", scopeRefusal.Message) : scopeRefusal;
            return Task.FromResult(MutationResult<CharacterSheetView>.Refused(normalized));
        }
        if (string.IsNullOrEmpty(actorId))
            return Task.FromResult(MutationResult<CharacterSheetView>.Refused(Refuse("character_not_found", "No character id or chat party member available for allocation")));
        if (!CharacterAttributeRulesHub.IsConfigured)
            return Task.FromResult(MutationResult<CharacterSheetView>.Refused(Refuse("rules_unconfigured", "character attribute rules are not configured")));
        var result = _store.AllocateUniqueActorAttribute(
            actorId, args.AttributeId, args.Points, args.ExpectedRevision, CharacterAttributeRulesHub.Rules,
            context.RequestId);
        if (!result.Accepted || result.State is null)
            return Task.FromResult(MutationResult<CharacterSheetView>.Refused(
                Refuse(result.Code, result.Message), ReceiptFor(result.State, actorId, context)));
        var state = result.State;
        var view = new CharacterSheetView(
            actorId, state.Revision, new Dictionary<string, int>(state.Scores, StringComparer.Ordinal),
            state.UnspentPoints, state.HpCurrent, state.HpMax);
        return Task.FromResult(MutationResult<CharacterSheetView>.Committed(
            view, ReceiptFor(state, actorId, context)!));
    }

    public Task<ReadResult<CharacterSheetHistoryView>> ReadHistoryAsync(
        CharacterSheetHistoryQuery query, OperationContext context)
    {
        var (actorId, scopeRefusal) = ResolveActorId(query?.CharacterId, context, query?.ChatId);
        if (scopeRefusal is not null)
            return Task.FromResult(ReadResult<CharacterSheetHistoryView>.Refused(scopeRefusal));
        if (string.IsNullOrEmpty(actorId))
            return Task.FromResult(ReadResult<CharacterSheetHistoryView>.Refused(
                Refuse("character_not_found", "No character id or chat party member available for history")));
        if (_store.GetUniqueActor(actorId) is null)
            return Task.FromResult(ReadResult<CharacterSheetHistoryView>.Refused(
                Refuse("character_not_found", $"Character \"{actorId}\" not found")));
        var rows = _store.ListUniqueActorAttributeHistory(actorId)
            .Select(r => new CharacterSheetHistoryEntry(
                r.Revision, new Dictionary<string, int>(r.Scores, StringComparer.Ordinal),
                r.UnspentPoints, r.HpCurrent, r.HpMax, r.RequestId))
            .ToList();
        return Task.FromResult(ReadResult<CharacterSheetHistoryView>.Success(
            new CharacterSheetHistoryView(actorId, rows)));
    }

    public Task<ReadResult<CharacterInventoryView>> ReadInventoryAsync(
        CharacterProjectionQuery query, OperationContext context)
    {
        var (actorId, scopeRefusal) = ResolveActorId(query?.CharacterId, context, query?.ChatId);
        if (scopeRefusal is not null)
            return Task.FromResult(ReadResult<CharacterInventoryView>.Refused(scopeRefusal));
        if (string.IsNullOrEmpty(actorId))
            return Task.FromResult(ReadResult<CharacterInventoryView>.Refused(
                Refuse("character_not_found", "No character id or chat party member available for inventory")));
        if (_inventory is null)
            return Task.FromResult(ReadResult<CharacterInventoryView>.Refused(
                Refuse("domain_port_unavailable", "carried inventory store is not composed")));
        var projection = _inventory.ReadProjection(actorId);
        var items = new List<CharacterInventoryItemView>();
        if (projection["stacks"] is JsonArray stacks)
            foreach (var node in stacks.OfType<JsonObject>())
            {
                ContentRef? itemRef = null;
                if (node["itemRef"] is JsonObject r)
                {
                    string S(string k) => r[k] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";
                    itemRef = new ContentRef(S("kind"), S("id"), S("version"),
                        r["digest"] is JsonValue dv && dv.TryGetValue<string>(out var d) ? d : null);
                }
                items.Add(new CharacterInventoryItemView(
                    node["id"] is JsonValue iv && iv.TryGetValue<string>(out var id) ? id : "",
                    node["name"] is JsonValue nv && nv.TryGetValue<string>(out var name) ? name : "",
                    node["quantity"] is JsonValue qv && qv.TryGetValue<int>(out var qi) ? qi
                        : (node["quantity"] is JsonValue qd && qd.TryGetValue<double>(out var qv2) ? (int)qv2 : 1),
                    itemRef));
            }
        Dictionary<string, double>? coins = null;
        if (projection["coins"] is JsonObject c)
            coins = c.ToDictionary(p => p.Key, p => p.Value is JsonValue v && v.TryGetValue<double>(out var d) ? d : 0, StringComparer.Ordinal);
        var revision = projection["revision"] is JsonValue rv && rv.TryGetValue<int>(out var ri) ? ri
            : (projection["revision"] is JsonValue rl && rl.TryGetValue<long>(out var rll) ? (int)rll : 0);
        return Task.FromResult(ReadResult<CharacterInventoryView>.Success(
            new CharacterInventoryView(actorId, revision, items, coins)));
    }

    static ReceiptRef? ReceiptFor(CharacterAttributeState? state, string actorId, OperationContext context)
    {
        if (state is null) return null;
        return new ReceiptRef(
            $"rc:allocate_attribute:{actorId}:{context.RequestId}",
            context.RequestId,
            $"sheet:{state.Revision}",
            null);
    }
}
