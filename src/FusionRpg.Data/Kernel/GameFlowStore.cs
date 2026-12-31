using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.GameFlow;

namespace FusionRpg.Data.Kernel;

/// <summary>Commit options for one game-flow batch (blueprint `GameFlowCommitOptions`).</summary>
public sealed class GameFlowCommitOptions
{
    /// <summary>Idempotency key; a retry with the same requestId returns the stored receipt.</summary>
    public required string RequestId { get; init; }

    /// <summary>Optional caller-provided canonical intent hash; defaults to commands + owner.</summary>
    public string? IntentHash { get; init; }

    /// <summary>
    /// Optional optimistic-concurrency guard for the primary record of the batch
    /// (keyed `kind:id` in <see cref="ExpectedRevisionKey"/>): when set, its put
    /// uses this expected revision instead of the loaded one, so a stale caller
    /// loses the kernel CAS with a persisted `stale_revision` receipt (D2).
    /// </summary>
    public string? ExpectedRevisionKey { get; init; }
    public long? ExpectedRevision { get; init; }
}

/// <summary>
/// Game-Flow persistence host over the W2 DataKernel (blueprint
/// `DataEngineGameFlow`): apply FSM commands in memory, then write every
/// changed record plus outbox events in one kernel transaction with
/// idempotency, expectedRevision CAS and a durable receipt. Refused commands
/// write nothing and return the FSM refusal.
/// </summary>
public sealed class GameFlowStore
{
    public const string Owner = "game-flow";

    public const string CampaignKind = "campaign";
    public const string ChatSessionKind = "chatSession";
    public const string MapInstanceKind = "mapInstance";
    public const string AuthorityBindingKind = "authorityBinding";
    public const string EncounterKind = "encounter";
    public const string PartyKind = "party";
    public const string WorldMapKind = "worldMap";

    readonly DataKernel _kernel;

    public GameFlowStore(DataKernel kernel)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        foreach (var definition in KindDefinitions())
        {
            if (_kernel.ListKinds().All(k => k.Kind != definition.Kind))
                _kernel.RegisterKind(definition);
        }
    }

    public static IReadOnlyList<KindDefinition> KindDefinitions() =>
    [
        new(CampaignKind, Owner, 1, (data, _) => GameFlowKindValidators.ValidateCampaign(data)),
        new(ChatSessionKind, Owner, 1, (data, _) => GameFlowKindValidators.ValidateChatSession(data)),
        new(MapInstanceKind, Owner, 1, (data, _) => GameFlowKindValidators.ValidateMapInstance(data)),
        new(AuthorityBindingKind, Owner, 1, (data, _) => GameFlowKindValidators.ValidateAuthorityBinding(data)),
        new(PartyKind, Owner, 1, (data, _) => GameFlowKindValidators.ValidateParty(data)),
        new(EncounterKind, Owner, 1, (data, _) => GameFlowKindValidators.ValidateEncounter(data)),
        new(WorldMapKind, Owner, 1, (data, _) => GameFlowKindValidators.ValidateWorldMap(data)),
    ];

    public GameFlowState GetState() => LoadState().State;

    /// <summary>State plus kernel record revisions (`kind:id`) for occurrence-specific requestIds.</summary>
    public (GameFlowState State, IReadOnlyDictionary<string, long> Revisions) GetStateWithRevisions()
    {
        var loaded = LoadState();
        var revisions = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (key, revision) in loaded.Revisions)
        {
            var separator = key.IndexOf('\0');
            if (separator < 0) continue;
            revisions[$"{key[..separator]}:{key[(separator + 1)..]}"] = revision;
        }
        return (loaded.State, revisions);
    }

    public GameFlowCommitResult ApplyCommands(IReadOnlyList<GameFlowCommand> commands, GameFlowCommitOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.RequestId))
            return Refused(new GameFlowRefusal("invalid_request", "requestId must be a non-empty string"), null);
        if (commands is null || commands.Count == 0)
            return Refused(new GameFlowRefusal(GameFlowRefusalCodes.InvalidCommand, "commands must be a non-empty array"), null);

        string intentHash;
        try
        {
            intentHash = options.IntentHash ?? CanonicalJson.ComputeIntentHash(new JsonObject
            {
                ["owner"] = Owner,
                ["commands"] = CommandsNode(commands),
            });
        }
        catch (Exception ex)
        {
            return Refused(new GameFlowRefusal("invalid_payload", $"Commands are not canonicalizable: {ex.Message}"), null);
        }

        var existing = _kernel.GetReceipt(Owner, options.RequestId);
        if (existing is not null)
        {
            if (existing.IntentHash != intentHash)
            {
                return new GameFlowCommitResult.Refused(
                    new GameFlowRefusal("idempotency_conflict", "requestId was already used with a different command batch"),
                    existing);
            }
            if (!existing.Accepted)
            {
                return new GameFlowCommitResult.Refused(
                    existing.Refusal is null
                        ? new GameFlowRefusal("invalid_request", "Stored refusal receipt has no refusal detail")
                        : new GameFlowRefusal(existing.Refusal.Code, existing.Refusal.Message, existing.Refusal.Details),
                    existing);
            }
            return new GameFlowCommitResult.Committed("replayed", existing, [], LoadState().State);
        }

        var loaded = LoadState();
        var nextState = loaded.State;
        var events = new List<GameFlowEvent>();
        foreach (var command in commands)
        {
            var result = GameFlowReducer.ApplyCommand(nextState, command);
            if (result is CommandResult.Refused refused) return Refused(refused.Refusal, null);
            var accepted = (CommandResult.Accepted)result;
            nextState = accepted.NextState;
            events.AddRange(accepted.Events);
        }

        var operations = new List<KernelOperation>();
        void PutNode(string kind, string id, JsonNode? before, JsonNode? after, IReadOnlyList<RecordRef> refs)
        {
            if (CanonicalJson.Serialize(before) == CanonicalJson.Serialize(after)) return;
            var loadedRevision = loaded.Revisions.GetValueOrDefault(RecordKey(kind, id), 0);
            // Caller-supplied optimistic concurrency (gateway ExpectedRevision):
            // applies only when the record already exists — a create carrying an
            // expectedRevision is a create-if-absent by the kernel's own rule
            // (expected 0), and blueprint envelopes default to no guard.
            var expected = options.ExpectedRevision is { } wanted
                && options.ExpectedRevisionKey == $"{kind}:{id}"
                && loaded.Revisions.ContainsKey(RecordKey(kind, id))
                ? wanted
                : loadedRevision;
            operations.Add(new PutOperation(
                kind, id, 1, after?.DeepCloneCompat(),
                expected,
                refs));
        }

        var beforeNodes = NodesOf(loaded.State);
        var afterNodes = NodesOf(nextState);
        foreach (var (kind, id) in afterNodes.Keys)
        {
            var after = afterNodes[(kind, id)];
            beforeNodes.TryGetValue((kind, id), out var before);
            PutNode(kind, id, before, after, RefsFor(kind, after));
        }

        if (operations.Count == 0)
            return Refused(new GameFlowRefusal(GameFlowRefusalCodes.InvalidCommand, "command batch produced no state change"), null);

        var outbox = events.Select(evt => new OutboxEventInput($"game-flow.{evt.Type}", GameFlowSerialization.EventNode(evt))).ToList();
        var commitResult = _kernel.Commit(new CommitRequest(Owner, options.RequestId, intentHash, operations, outbox));
        return commitResult switch
        {
            CommitResult.Committed committed => new GameFlowCommitResult.Committed(
                "committed", committed.Receipt, events, nextState),
            CommitResult.Replayed replayed => new GameFlowCommitResult.Committed(
                "replayed", replayed.Receipt, Array.Empty<GameFlowEvent>(), LoadState().State),
            CommitResult.Refused refused => new GameFlowCommitResult.Refused(
                refused.RefusalDetail is null
                    ? new GameFlowRefusal("invalid_request", "kernel refused without detail")
                    : new GameFlowRefusal(refused.RefusalDetail.Code, refused.RefusalDetail.Message, refused.RefusalDetail.Details),
                refused.Receipt),
            _ => Refused(new GameFlowRefusal("invalid_request", "unknown kernel result"), null),
        };
    }

    public GameFlowCommitResult ApplyCommand(GameFlowCommand command, GameFlowCommitOptions options) =>
        ApplyCommands([command], options);

    public ChatSessionNode? GetChatSession(string chatSessionId) =>
        GetState().ChatSessions.GetValueOrDefault(chatSessionId);

    public MapInstanceNode? GetMapInstance(string mapInstanceId) =>
        GetState().MapInstances.GetValueOrDefault(mapInstanceId);

    public PartyNode? GetParty(string partyId) => GetState().Parties.GetValueOrDefault(partyId);

    public PartyNode? GetPartyForChat(string chatSessionId) =>
        GetState().Parties.Values.FirstOrDefault(party => party.ChatSessionId == chatSessionId);

    public Receipt? GetReceipt(string requestId) =>
        string.IsNullOrWhiteSpace(requestId) ? null : _kernel.GetReceipt(Owner, requestId);

    static GameFlowCommitResult Refused(GameFlowRefusal refusal, Receipt? receipt) =>
        new GameFlowCommitResult.Refused(refusal, receipt);

    static string RecordKey(string kind, string id) => kind + "\0" + id;

    static JsonArray CommandsNode(IReadOnlyList<GameFlowCommand> commands)
    {
        var arr = new JsonArray();
        foreach (var command in commands) arr.Add(GameFlowSerialization.CommandNode(command));
        return arr;
    }

    sealed record LoadedState(GameFlowState State, Dictionary<string, long> Revisions);

    LoadedState LoadState()
    {
        var campaigns = new Dictionary<string, CampaignNode>(StringComparer.Ordinal);
        var sessions = new Dictionary<string, ChatSessionNode>(StringComparer.Ordinal);
        var maps = new Dictionary<string, MapInstanceNode>(StringComparer.Ordinal);
        var worldMaps = new Dictionary<string, WorldMapNode>(StringComparer.Ordinal);
        var parties = new Dictionary<string, PartyNode>(StringComparer.Ordinal);
        var encounters = new Dictionary<string, EncounterNode>(StringComparer.Ordinal);
        var authorities = new Dictionary<string, AuthorityBinding>(StringComparer.Ordinal);
        var revisions = new Dictionary<string, long>(StringComparer.Ordinal);

        void ReadKind(string kind, Action<JsonObject, string> add)
        {
            RecordCursor? after = null;
            while (true)
            {
                var page = _kernel.ListRecords(new ListRecordsOptions { Kind = kind, Owner = Owner, Limit = 1000, After = after });
                foreach (var record in page)
                {
                    if (record.Data is JsonObject node) add(node, record.Id);
                    revisions[RecordKey(kind, record.Id)] = record.Revision;
                }
                if (page.Count < 1000) break;
                var last = page[^1];
                after = new RecordCursor(last.Kind, last.Id);
            }
        }

        ReadKind(CampaignKind, (node, id) => campaigns[id] = GameFlowSerialization.ToCampaign(node) with { Id = id });
        ReadKind(ChatSessionKind, (node, id) =>
        {
            var session = GameFlowSerialization.ToChatSession(node);
            sessions[id] = session with
            {
                Id = id,
                CharacterIds = session.CharacterIds.Distinct(StringComparer.Ordinal).ToArray(),
                ActiveMapInstanceId = session.ActiveMapInstanceId,
            };
        });
        ReadKind(MapInstanceKind, (node, id) => maps[id] = GameFlowSerialization.ToMapInstance(node) with { Id = id });
        ReadKind(WorldMapKind, (node, id) =>
        {
            var worldMap = GameFlowSerialization.ToWorldMap(node);
            worldMaps[id] = worldMap with { Id = id, Nodes = worldMap.Nodes.ToArray() };
        });
        ReadKind(EncounterKind, (node, id) => encounters[id] = GameFlowSerialization.ToEncounter(node) with { Id = id });
        ReadKind(PartyKind, (node, id) =>
        {
            var party = GameFlowSerialization.ToParty(node);
            parties[id] = party with
            {
                Id = id,
                Revision = party.Revision,
                Members = party.Members.Select(m => m with { }).ToArray(),
            };
        });
        ReadKind(AuthorityBindingKind, (node, id) =>
            authorities[id] = GameFlowSerialization.ToAuthorityBinding(node) with { ChatSessionId = id });

        return new LoadedState(
            new GameFlowState(campaigns, sessions, maps, worldMaps, parties, encounters, authorities),
            revisions);
    }

    static Dictionary<(string Kind, string Id), JsonObject> NodesOf(GameFlowState state)
    {
        var nodes = new Dictionary<(string, string), JsonObject>();
        foreach (var (id, node) in state.Campaigns) nodes[(CampaignKind, id)] = GameFlowSerialization.CampaignNode(node);
        foreach (var (id, node) in state.ChatSessions) nodes[(ChatSessionKind, id)] = GameFlowSerialization.ChatSessionNode(node);
        foreach (var (id, node) in state.MapInstances) nodes[(MapInstanceKind, id)] = GameFlowSerialization.MapInstanceNode(node);
        foreach (var (id, node) in state.WorldMaps) nodes[(WorldMapKind, id)] = GameFlowSerialization.WorldMapNode(node);
        foreach (var (id, node) in state.Parties) nodes[(PartyKind, id)] = GameFlowSerialization.PartyNode(node);
        foreach (var (id, node) in state.Encounters) nodes[(EncounterKind, id)] = GameFlowSerialization.EncounterNode(node);
        foreach (var (id, node) in state.Authorities) nodes[(AuthorityBindingKind, id)] = GameFlowSerialization.AuthorityBinding(node);
        return nodes;
    }

    static IReadOnlyList<RecordRef> RefsFor(string kind, JsonObject node) => kind switch
    {
        CampaignKind => [],
        ChatSessionKind => ChatSessionRefs(node),
        MapInstanceKind => [new RecordRef("campaign", CampaignKind, Str(node, "campaignId") ?? "")],
        WorldMapKind =>
        [
            new RecordRef("campaign", CampaignKind, Str(node, "campaignId") ?? ""),
            new RecordRef("chatSession", ChatSessionKind, Str(node, "chatSessionId") ?? ""),
        ],
        EncounterKind => EncounterRefs(node),
        PartyKind => PartyRefs(node),
        AuthorityBindingKind => [new RecordRef("chatSession", ChatSessionKind, Str(node, "chatSessionId") ?? "")],
        _ => [],
    };

    static IReadOnlyList<RecordRef> ChatSessionRefs(JsonObject node)
    {
        var refs = new List<RecordRef> { new("campaign", CampaignKind, Str(node, "campaignId") ?? "") };
        if (node["characterIds"] is JsonArray ids)
            foreach (var id in ids) if (id is not null) refs.Add(new RecordRef("character", "character", id.GetValue<string>()));
        if (Str(node, "activeMapInstanceId") is { } active)
            refs.Add(new RecordRef("activeMapInstance", MapInstanceKind, active));
        return refs;
    }

    static IReadOnlyList<RecordRef> EncounterRefs(JsonObject node)
    {
        var refs = new List<RecordRef> { new("campaign", CampaignKind, Str(node, "campaignId") ?? "") };
        if (Str(node, "chatSessionId") is { } chat) refs.Add(new RecordRef("chatSession", ChatSessionKind, chat));
        if (Str(node, "mapInstanceId") is { } map) refs.Add(new RecordRef("mapInstance", MapInstanceKind, map));
        return refs;
    }

    static IReadOnlyList<RecordRef> PartyRefs(JsonObject node)
    {
        var refs = new List<RecordRef> { new("campaign", CampaignKind, Str(node, "campaignId") ?? "") };
        if (Str(node, "chatSessionId") is { } chat) refs.Add(new RecordRef("chatSession", ChatSessionKind, chat));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (node["members"] is JsonArray members)
        {
            foreach (var member in members)
            {
                if (member is not JsonObject obj) continue;
                var characterId = Str(obj, "characterId");
                if (characterId is null || !seen.Add(characterId)) continue;
                refs.Add(new RecordRef("character", "character", characterId));
            }
        }
        return refs;
    }

    static string? Str(JsonObject node, string field) => node[field]?.GetValue<string>();
}

/// <summary>Batch commit result (blueprint `GameFlowCommitResult`).</summary>
public abstract record GameFlowCommitResult
{
    public sealed record Committed(string Status, Receipt Receipt, IReadOnlyList<GameFlowEvent> Events, GameFlowState State) : GameFlowCommitResult;
    public sealed record Refused(GameFlowRefusal Refusal, Receipt? Receipt) : GameFlowCommitResult;
}

internal static class JsonCloneCompat
{
    public static JsonNode? DeepCloneCompat(this JsonNode? node) =>
        node is null ? null : JsonNode.Parse(node.ToJsonString());
}
